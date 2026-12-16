using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

// An operation belongs to an order line, independent of the circulating tray or cart.
public sealed class FactoryDispatch
{
    static readonly Regex displayCodes=new Regex(@"MO-([0-9]{3,})(?:-([0-9]{2,}))?");
    internal static string ExplainCodes(string text) => displayCodes.Replace(text??"",m=>
        "订单 "+m.Groups[1].Value.TrimStart('0')+(m.Groups[2].Success?" · 第 "+m.Groups[2].Value.TrimStart('0')+" 件":""));

    public sealed class Ticket
    {
        public readonly string Number;
        public readonly List<Job> Jobs=new List<Job>();
        public readonly double Arrival;
        public bool Urgent {get;internal set;}
        public int Delivered=>Jobs.Count(j=>j.Delivered);
        public string DisplayName=>ExplainCodes(Number);
        internal bool HasStarted;
        public Ticket(int serial,int count,double arrival,bool urgent)
        {
            Number="MO-"+serial.ToString("D3");
            Arrival=arrival;
            Urgent=urgent;
            for(int i=1;i<=count;i++)Jobs.Add(new Job{Code=Number+"-"+i.ToString("D2")});
        }
    }

    public sealed class Job
    {
        internal int Rank=int.MaxValue;
        public string Code {get;internal set;}
        public string DisplayName=>ExplainCodes(Code);
        internal bool EnteredStock,LeftStock;
        public FactoryMachineStation Station {get;internal set;}
        public FactoryCarryable Material {get;internal set;}
        public FactoryCarryable Tray {get;internal set;}
        public bool Committed {get;internal set;}
        public bool Finished {get;internal set;}
        public bool Delivered {get;internal set;}
        public bool Claimed {get;internal set;}
        public bool Suspended {get;internal set;}
        public bool Editable=>!Suspended && !Committed && !Finished && !Claimed;
        public string State=>Suspended?"巡检挂起":EnteredStock && !LeftStock?(Finished?"成品回库 · 待出库":"已入库 · 待出库"):Delivered?"已交付":Claimed?"已领取 · 待上架":Finished?"已加工 · 待领取":
            Committed?(!Station || Station.HasFault?"故障 · 等待退盘":Station.State==FactoryStationState.Processing?"加工中":"转运中"):
            Station && Station.HasFault?"故障 · 请改派":!Station?"待指定机床":Material?"已装夹 · 待送料":"待装夹";
    }

    readonly FactoryProductionLine line;
    readonly List<Ticket> tickets=new List<Ticket>();
    readonly Dictionary<string,Job> byMaterial=new Dictionary<string,Job>();
    public IReadOnlyList<Ticket> Tickets=>tickets;
    public FactorySchedule.Rule ActiveRule {get;private set;}
    public void Priority(Ticket t)
    {
        if(!tickets.Contains(t)||!t.Jobs.Any(j=>j.Editable))return;
        var cmd=line.Commands.Submit("Priority","OriginalComputer",t.Number,null);
        if(!cmd.Accepted)return;
        t.Urgent=!t.Urgent;
        line.Commands.Complete(cmd,null);
        line.Record("Priority","OriginalComputer",t.Number,t.Urgent?"加急":"普通");
        dirty=true;
    }
    bool dirty;
    int nextTicket=2;
    int offlineMask;
    int OfflineMask()
    {
        int mask=0;
        foreach(var station in line.AllStations)if(station.HasFault)mask|=1<<station.id;
        return mask;
    }
    internal void CheckChanges()
    {
        if(ActiveRule==null || !line.Running || line.Paused || line.Failed || line.ControlError!=null)return;
        int mask=OfflineMask();
        if(!dirty && mask==offlineMask)return;
        var demo=line.RouteMode?FactoryRouteDemo.For(line):null;
        if(demo)demo.MarkChange();
        var tracked=tickets.SelectMany(t=>t.Jobs).Where(j=>j.Committed && !j.Finished).ToDictionary(j=>j,j=>j.Station);
        line.Record("ReplanSnapshot",ActiveRule.name,"Line","锁定 "+string.Join(",",tracked.Keys.Select(j=>j.Code))+" / 待排 "+string.Join(",",tickets.SelectMany(t=>t.Jobs).Where(j=>j.Editable).Select(j=>j.Code)));
        var timer=System.Diagnostics.Stopwatch.StartNew();
        offlineMask=mask;
        dirty=false;
        var input=FactorySchedulePanel.Snapshot(line);
        if(input.jobs.Length>100 || input.jobs.Any(j=>j.route.Any(o=>o.options.Length==0)))
        {
            line.Record("ScheduleWait",ActiveRule.name,"Line","超出现场上限或无兼容机床");
            return;
        }
        if(input.jobs.Length==0)return;
        var plan=demo && demo.Adaptive?demo.Replan(input):FactorySchedule.Run(input,ActiveRule);
        if(plan==null)
        {
            line.Record("ScheduleWait",ActiveRule.name,"Line","所有规则均无完整方案");
            return;
        }
        if(plan.waiting.Length>0)
        {
            line.Record("ScheduleWait",ActiveRule.name,"Line","无可用机床 "+string.Join(",",plan.waiting));
            return;
        }
        int n=Apply(plan);
        if(tracked.Any(p=>p.Key.Station!=p.Value))throw new System.InvalidOperationException("重排改动已交接任务");
        line.Record("ScheduleUpdate",ActiveRule.name,"Line",$"更新 {n} 件，检测到提交 {timer.Elapsed.TotalMilliseconds:F2} ms");
    }
    public void Manual()
    {
        ActiveRule=null;
        foreach(var t in tickets)foreach(var j in t.Jobs)j.Rank=int.MaxValue;
    }
    public int Apply(FactorySchedule.Result plan)
    {
        if(line.ControlError!=null||line.Failed||line.Finished||plan.waiting.Length!=0)return 0;
        var map=tickets.SelectMany(t=>t.Jobs).ToDictionary(j=>j.Code);
        Manual();
        ActiveRule=plan.rule;
        offlineMask=OfflineMask();
        dirty=false;
        int count=0;
        foreach(var bar in plan.bars)
        {
            if(bar.step!=1||!map.TryGetValue(bar.job,out var j)||!j.Editable)continue;
            var m=line.AllStations.FirstOrDefault(x=>x.id+1==bar.machine);
            if(!Assign(j,m,"Schedule/"+plan.rule.name))continue;
            j.Rank=count++;
            line.Record("ScheduleDecision",plan.rule.name,j.Code,UnityEngine.JsonUtility.ToJson(bar));
        }
        return count;
    }
    // Urgency precedes assignment. Within a priority, prefer a job with a usable
    // manual assignment and preserve arrival order for equivalent jobs.
    public Job Next
    {
        get
        {
            if(ActiveRule!=null)
            {
                var chosen=tickets.SelectMany(t=>t.Jobs).Where(j=>j.Editable && !j.Material &&
                    j.Rank<int.MaxValue && j.Station && !j.Station.HasFault).OrderBy(j=>j.Rank).FirstOrDefault();
                if(chosen!=null)return chosen;
            }
            Job best=null;
            int priority=-1;
            foreach(var ticket in tickets)
            foreach(var job in ticket.Jobs)
            {
                if(job.Material || !job.Editable)continue;
                int rank=(ticket.Urgent?2:0)+(job.Station && !job.Station.HasFault?1:0);
                if(rank<=priority)continue;
                best=job;
                priority=rank;
                if(rank==3)return best;
            }
            return best;
        }
    }
    public FactoryDispatch(FactoryProductionLine line)
    {
        this.line=line;
        line.FrameCompleted+=CheckChanges;
        tickets.Add(new Ticket(1,line.Target,0,false));
    }

    public Ticket Add(int quantity,bool urgent)
    {
        var receipt=line.Commands.Submit("AddOrder","OriginalComputer","Line",
            quantity<1 || quantity>100 || line.Finished || !line.UsesPalletOrder?"订单数量或当前状态不允许追加":null);
        if(!receipt.Accepted)return null;
        int target=line.Target+quantity;
        var ticket=new Ticket(nextTicket++,quantity,line.Simulation.Now,urgent);
        tickets.Add(ticket);
        dirty=true;
        line.Target+=quantity;
        line.Simulation.Order?.Append(quantity);
        if(!line.Commands.Complete(receipt,tickets.Contains(ticket) && ticket.Jobs.Count==quantity && line.Target==target &&
            (!line.IsPalletOrder || line.Simulation.Order.Target==target)?null:"追加后订单数量不一致"))return null;
        line.Record("OrderAdded","OriginalComputer",ticket.Number,(urgent?"加急 ":"普通 ")+quantity+" 件");
        return ticket;
    }

    public string DeleteBlocker(Ticket ticket)
    {
        if(ticket==null || !tickets.Contains(ticket))return "请选择要删除的订单";
        if(ticket.HasStarted)return "订单已开始装夹或加工，须保留生产记录";
        if(line.Finished)return "本轮已结束";
        if(line.ControlError!=null)return line.ControlError;
        var demo=FactoryRouteDemo.For(line);
        if(demo && demo.PreparingJob!=null &&
            (ticket.Jobs.Contains(demo.PreparingJob) || ticket.Jobs.Contains(Next)))
            return "该订单正在自动装夹";
        if(ticket.Jobs.Contains(Next) && UnityEngine.Object.FindAnyObjectByType<FactoryCarryInteraction>()?.Clamping==true)
            return "该订单正在装夹";
        return null;
    }

    public bool Delete(Ticket ticket,string source)
    {
        var receipt=line.Commands.Submit("DeleteOrder",source,ticket?.Number??"Order",DeleteBlocker(ticket));
        if(!receipt.Accepted)return false;
        int count=ticket.Jobs.Count;
        tickets.Remove(ticket);
        line.Target-=count;
        line.Simulation.Order?.RemoveUnprepared(count);
        dirty=true;
        line.Record("OrderDeleted",source,ticket.Number,"删除未装夹订单 "+count+" 件");
        bool verified=tickets.Sum(t=>t.Jobs.Count)==line.Target && (!line.IsPalletOrder || line.Simulation.Order.Target==line.Target);
        bool completed=line.Commands.Complete(receipt,verified?null:"删除后订单数量不一致");
        if(line.Running && line.PlacedOutput==line.Target)line.ConfirmDelivery();
        return completed;
    }

    public Job Find(FactoryCarryable material)
        =>material && byMaterial.TryGetValue(material.ItemId,out var entry)?entry:null;

    public bool Assign(Job job,FactoryMachineStation station,string source="OriginalComputer")
    {
        bool rejected=(line.RouteMode && !source.StartsWith("Schedule/")) || job==null || !job.Editable || line.Finished || !station || station.HasFault
            || !line.AllStations.Contains(station) || !line.Compatible(job,job.Material?job.Material.Operation:0,station)
            || !tickets.Any(t=>t.Jobs.Contains(job));
        string reason=rejected?"工单不可派工或机床不可用":job.Tray?station.PalletError(job.Tray,true):null;
        var receipt=line.Commands.Submit("AssignOperation",source,job?.Code??"Line",reason);
        if(!receipt.Accepted)return false;
        var before=job.Station?job.Station.name:"未分配";
        if(ActiveRule!=null && !source.StartsWith("Schedule/"))Manual();
        job.Station=station;
        if(!line.Commands.Complete(receipt,job.Station==station && !job.Station.HasFault?null:"派工回读不一致"))return false;
        line.Record("AssignOperation",source,job.Code,before+" → "+station.name);
        return true;
    }

    internal void Bind(FactoryCarryable material,FactoryCarryable tray)
    {
        var job=Next;
        tickets.First(t=>t.Jobs.Contains(job)).HasStarted=true;
        job.Material=material;
        job.Tray=tray;
        byMaterial.Add(material.ItemId,job);
        line.Record("OrderBound","Operator",job.Code,material.ItemId+" / "+tray.ItemId);
    }

    internal void Remove(FactoryCarryable material,bool claimed)
    {
        var job=Find(material);
        if(job==null)return;
        if(claimed){job.Claimed=true;job.Tray=null;return;}
        if(job.Committed || job.Finished)return;
        byMaterial.Remove(material.ItemId);
        job.Material=null;
        job.Tray=null;
    }
}
