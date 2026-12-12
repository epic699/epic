using System.Collections.Generic;
using System.Linq;

// An operation belongs to an order line, independent of the circulating tray or cart.
public sealed class FactoryDispatch
{
    public sealed class Ticket
    {
        public readonly string Number;
        public readonly List<Job> Jobs=new List<Job>();
        public readonly double Arrival;
        public readonly bool Urgent;
        public int Delivered=>Jobs.Count(j=>j.Claimed);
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
        public string Code {get;internal set;}
        public FactoryMachineStation Station {get;internal set;}
        public FactoryCarryable Material {get;internal set;}
        public FactoryCarryable Tray {get;internal set;}
        public bool Committed {get;internal set;}
        public bool Finished {get;internal set;}
        public bool Claimed {get;internal set;}
        public bool Editable=>!Committed && !Finished && !Claimed;
        public string State=>Claimed?"已领取":Finished?"已加工 · 待领取":
            Committed?(!Station || Station.HasFault?"故障 · 等待退盘":Station.State==FactoryStationState.Processing?"加工中":"转运中"):
            Station && Station.HasFault?"故障 · 请改派":!Station?"待指定机床":Material?"已装夹 · 待送料":"待装夹";
    }

    readonly FactoryProductionLine line;
    readonly List<Ticket> tickets=new List<Ticket>();
    readonly Dictionary<string,Job> byMaterial=new Dictionary<string,Job>();
    public IReadOnlyList<Ticket> Tickets=>tickets;
    // Urgency precedes assignment. Within a priority, prefer a job with a usable
    // manual assignment and preserve arrival order for equivalent jobs.
    public Job Next
    {
        get
        {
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
        tickets.Add(new Ticket(1,line.Target,0,false));
    }

    public Ticket Add(int quantity,bool urgent)
    {
        if(quantity<1 || quantity>100 || line.Failed || line.Finished || !line.UsesPalletOrder)return null;
        var ticket=new Ticket(tickets.Count+1,quantity,line.Simulation.Now,urgent);
        tickets.Add(ticket);
        line.Target+=quantity;
        line.Simulation.Order?.Append(quantity);
        line.Record("OrderAdded","OriginalComputer",ticket.Number,(urgent?"加急 ":"普通 ")+quantity+" 件");
        return ticket;
    }

    public Job Find(FactoryCarryable material)
        =>material && byMaterial.TryGetValue(material.ItemId,out var entry)?entry:null;

    public bool Assign(Job job,FactoryMachineStation station,string source="OriginalComputer")
    {
        if(job==null || !job.Editable || line.Failed || line.Finished || !station || station.HasFault
            || !line.AllStations.Contains(station) || !station.Supports(job.Material?job.Material.Operation:0)
            || !tickets.Any(t=>t.Jobs.Contains(job)))return false;
        if(job.Tray && station.PalletError(job.Tray,true)!=null)return false;
        var before=job.Station?job.Station.name:"未分配";
        job.Station=station;
        line.Record("AssignOperation",source,job.Code,before+" → "+station.name);
        return true;
    }

    internal void Bind(FactoryCarryable material,FactoryCarryable tray)
    {
        var job=Next;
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
