using System;
using System.Collections;
using System.Linq;
using System.IO;
using UnityEngine;

// Opt-in operator automation. All warehouse/robot/CNC transitions use existing commands.
public sealed class FactoryRouteDemo : MonoBehaviour
{
    [Serializable] class Phase
    {
        public string job,stage;
        public double planned,actual,deviation;
    }
    readonly System.Collections.Generic.List<Phase> phases=new System.Collections.Generic.List<Phase>();
    // Consecutive boundaries on one tray's timeline. Different trays can overlap.
    [Serializable] public sealed class Interval
    {
        public string job,stage;
        public int step,machine,attempt;
        public double start,end;
    }
    readonly System.Collections.Generic.List<Interval> intervals=new();
    readonly System.Collections.Generic.Dictionary<string,Interval> active=new();
    int attempts;
    public int Attempts=>attempts;
    public int CompletedTransfers=>intervals.Count(i=>i.stage=="推车接盘");
    public double CartWait=>intervals.Where(i=>i.stage=="等待推车").Sum(i=>i.end-i.start);
    public void Transition(FactoryDispatch.Job job,string stage)
    {
        if(job==null || !active.TryGetValue(job.Code,out var leg))return;
        leg.end=line.Simulation.Now-started;
        intervals.Add(leg);
        if(stage==null)active.Remove(job.Code);
        else active[job.Code]=new Interval{job=job.Code,step=leg.step,machine=leg.machine,
            attempt=leg.attempt,stage=stage,start=leg.end};
    }
    FactorySchedule.Result initial;
    double started;
    void Measure(string job,string stage,double planned,double actual)
    {
        phases.Add(new Phase{job=job,stage=stage,planned=planned,actual=actual,deviation=actual-planned});
    }
    [Serializable] class Report
    {
        public bool finished;
        public int operations,delivered,peakParallel,yields,weakPullStops;
        public double transportSeconds,deviceWorkflowSeconds,simulationSeconds;
        public string status,rule;
        public string ruleSource,program,finalRule;
        public int reviews,attempts,completedTransfers;
        public double cartWait;
        public bool adaptive,scenarioChanged;
        public Interval[] intervals;
        public double predicted,deliverySeconds,utilization,delta;
        public Phase[] phases;
    }
    public bool Enabled {get;private set;}
    public bool Busy {get;private set;}
    public string Status {get;private set;}="联动演示待启动";
    public double TravelSeconds {get;private set;}
    public double WaitingSeconds {get;private set;}
    public int Operations {get;private set;}
    FactorySchedule.Rule[] automaticRules;
    public FactorySchedule.Review LastReview {get;private set;}
    public bool Adaptive=>automaticRules!=null;
    int reviews;
    public int ReviewCount=>reviews;
    public string Decision {get;private set;}
    bool changed;
    public void MarkChange()=>changed=true;
    FactoryProductionLine line;
    FactoryPalletTransfer work;
    FactoryWarehouseTransfer warehouse;
    FactoryCarryable cart;
    FactoryItemSocket bench;
    FactoryLoadingHoist hoist;
    void OnDestroy()=>hoist?.Dispose();
    bool delayed;
    double delayUntil;
    string error;
    public double ReleaseDelay=>Math.Max(0,delayUntil-(line?.Simulation?.Now??0));
    public static FactoryRouteDemo For(FactoryProductionLine owner)=>owner.GetComponent<FactoryRouteDemo>();
    void Awake(){line=GetComponent<FactoryProductionLine>();}
    public static int TypeOf(FactoryDispatch.Job j)=>int.Parse(j.Code.Substring(j.Code.LastIndexOf('-')+1))%3;
    public static string Product(FactoryDispatch.Job j)=>FactoryRoutes.For(j).name;
    public static void Mark(FactoryCarryable material,FactoryDispatch.Job job)
    {
        material.name=Product(job)+" "+job.Code;
        var block=new MaterialPropertyBlock();
        var color=new[]{new Color(.44f,.62f,.65f),new Color(.21f,.68f,.72f),new Color(.68f,.74f,.76f)}[TypeOf(job)];
        block.SetColor("_BaseColor",color);block.SetColor("_Color",color);
        if(!material.ProductVisual)foreach(var r in material.GetComponentsInChildren<Renderer>())r.SetPropertyBlock(block);
    }
    public static int Steps(FactoryDispatch.Job j)=>FactoryRoutes.For(j).steps.Length;
    public static double Seconds(FactoryDispatch.Job j,int step,FactoryMachineStation m)
        =>FactoryRoutes.For(j).steps[step].seconds+FactoryRoutes.Load().extraSeconds[m.id];
    public bool Compatible(FactoryDispatch.Job j,int step,FactoryMachineStation m)
        =>m.Supports(step) && Area(m)>0 && FactoryRoutes.For(j).steps[step].machines.Contains(m.id+1)
          && (!feedingInParallel || step!=0 || Area(m)==1);
    public int Area(FactoryMachineStation m)=>work.AreaOf(m);
    public bool RequiresRelay(FactoryMachineStation m)=>work.RequiresRelay(m);
    static float MotionTime(float length,float angle,float radius)
    {
        float sweep=radius*(angle+.375f*angle*angle);
        return Mathf.Max(.25f,length*1.5f/.9f,angle,Mathf.Sqrt(6*(length+sweep)/1.4f));
    }
    public double EstimateHandling(FactoryMachineStation station,int step)
    {
        var outlet=warehouse.GuidePoint(true,true);
        var source=step==0?outlet:work.GuidePoint(1,true);
        var dest=work.GuidePoint(Area(station),true);
        float lane=outlet.position.x+.45f;
        return MotionTime(Mathf.Abs(source.position.x-lane),0,.06f)
            +MotionTime(Mathf.Abs(source.position.z-dest.position.z),Quaternion.Angle(source.rotation,dest.rotation)*Mathf.Deg2Rad,.06f)
            +MotionTime(Mathf.Abs(dest.position.x-lane),0,.06f);
    }
    public void Delay()
    {
        if(!Busy)return;
        changed=true;
        delayUntil=line.Simulation.Now+20;
        line.Record("DemoDelay","Operator","operator-01","送料延迟 20 仿真秒");
    }
    public void PreparePreview()
    {
        if(!work)work=FindAnyObjectByType<FactoryPalletTransfer>();
        if(!warehouse)warehouse=FindAnyObjectByType<FactoryWarehouseTransfer>();
        if(!work || !warehouse)throw new InvalidOperationException("缺少交接台或仓储控制器");
        FactoryRoutes.Load();
    }
    internal FactoryDispatch.Job PreparingJob {get;private set;}
    public bool CanTakeOver=>line.Running && line.IsPalletOrder && !Enabled && line.CreatedCount==0 &&
        line.Dispatch.Tickets.SelectMany(t=>t.Jobs).All(j=>j.Editable && !j.Material && !j.Tray);

    public void StartDemo(FactorySchedule.Rule requested=null,FactorySchedule.Rule[] contenders=null)
    {
        if(Busy || Enabled)return;
        if(line.Finished || line.Failed)
        {Status="本轮已结束。请在底栏点「重新开始」，再启动全线自动。";return;}
        bool takeover=line.Running;
        if(takeover && (!CanTakeOver || line.faultsEnabled))
        {Status="本轮手动订单已装夹、投料或启用报警演练。请在底栏点「重新开始」，再启动全线自动。";return;}
        if(line.Paused || line.faults.AnyActive)
        {Status="请继续运行并解除报警，再启动全线自动。";return;}
        if(line.ControlError!=null){Status=line.ControlError;return;}
        work=FindAnyObjectByType<FactoryPalletTransfer>();
        warehouse=FindAnyObjectByType<FactoryWarehouseTransfer>();
        bench=FindAnyObjectByType<FactoryFixtureBench>()?.TraySocket;
        cart=warehouse?warehouse.TransportCart:null;
        var tray=bench?EmptyTray():null;
        if(!work || work.StepMode || !cart || !cart.CanPickUp || cart.HasCargo || !bench || bench.Occupant ||
            !tray || warehouse.Busy || warehouse.StoredCount>0 || warehouse.AtOutlet ||
            line.RegisteredItems.Values.Any(i=>i.IsHeld || i.IsStowed || i.IsTransferLocked))
        {
            Status="请清空推车、物品栏、装夹台和仓库，并退出分段模式。也可点底栏「重新开始」复位。";
            return;
        }
        try
        {
            var config=FactoryRoutes.Load();
            foreach(var product in config.products)
            for(int i=0;i<product.steps.Length;i++)
            {
                var step=product.steps[i];
                if(!line.AllStations.Any(m=>m.Supports(i) && step.machines.Contains(m.id+1) && Area(m)>0))
                {
                    Status=product.name+" 工序 "+(i+1)+" 无兼容机床，请修正配置";
                    return;
                }
            }
        }
        catch(Exception e){Status=e.Message;return;}
        var selected=contenders!=null?null:requested??line.Dispatch.ActiveRule;
        var rules=selected==null?contenders??FactorySchedulePanel.ArchivedRules():null;
        FactorySchedule.Result best;
        FactorySchedule.Review initialReview;
        try
        {
            var input=FactorySchedulePanel.Snapshot(line,true);
            initialReview=rules!=null?new FactorySchedule.Review(input,rules):null;
            best=initialReview!=null?initialReview.Winner:FactorySchedule.Run(input,selected);
            if(best==null || best.waiting.Length>0 || best.bars.Count==0)
            {Status="排产不完整，请检查可用机床和待派任务";return;}
        }
        catch(Exception e){Status="无法启动全线 · "+e.Message;return;}
        Enabled=true;
        if(!takeover)
        {
            line.SetFaultExercise(false);
            if(!line.StartOrder("RouteDemo")){Enabled=false;Status=line.LastCommandMessage;return;}
        }
        else line.Record("AutomaticTakeover","Schedule","Line",best.rule.name);
        LastReview=initialReview;
        initial=best;
        automaticRules=rules;
        reviews=Adaptive?1:0;
        Decision=$"{(Adaptive?"初次复评":"固定执行")} · {best.rule.name} · {best.rule.source} · 预计 {best.makespan:F1} s";
        if(Adaptive)line.Record("SeEvoReview",best.rule.name,"Line",Decision);
        started=line.Simulation.Now;
        line.Dispatch.Apply(best);
        line.Record("DemoRule","RouteDemo","Line",best.rule.name);
        hoist=new FactoryLoadingHoist(transform);
        Busy=true;
        StartCoroutine(Run());
    }

    public void PinRule()
    {
        automaticRules=null;
        changed=true;
        Decision="已人工指定规则，后续事件沿用指定规则重排";
    }
    public FactorySchedule.Result Replan(FactorySchedule.Instance input)
    {
        var outcome=LastReview=new FactorySchedule.Review(input,automaticRules);
        reviews++;
        var best=outcome.Winner;
        var text=best==null?"无完整方案":$"{line.Dispatch.ActiveRule.name} → {best.rule.name} · {outcome.Candidates.Count} 条候选 · 预计 {best.makespan:F1} s";
        Decision=$"第 {reviews} 次复评 · {text} · 已交接工件保持锁定";
        line.Record("SeEvoReview",best?.rule.name??"等待","Line",Decision);
        return best;
    }
    void Say(string text){Status=text;line.Record("DemoPhase","RouteDemo","Line",text);}
    bool Healthy=>line.Running && !line.Failed && line.ControlError==null;
    IEnumerator Wait(Func<bool> done,string text)
    {
        Say(text);
        double start=line.Simulation.Now;
        while(line.Running && !line.Failed && (line.Paused || line.ControlError!=null || !done()))
        {
            if(line.Simulation.Now-start>300 && Status==text)Say(text+" · 等待超时，请检查故障与占用，解除后继续");
            yield return null;
        }
        WaitingSeconds+=line.Simulation.Now-start;
        if(!Healthy)error="产线停止或通信中断";
    }
    public FactoryHoistLoad load=new FactoryHoistLoad();
    public bool Yielding {get;private set;}
    public int Stops {get;private set;}
    public int WeakPullStops {get;private set;}
    string totals;
    public string Telemetry=>totals??(load.Blocked?$"吸力不足 · 已制动   {load.Holding:F0} / {load.Required:F0} N":
        Yielding?"检测到占用 · 等待让行":load.Mass>0?
        $"{load.Mass:F1} kg   吸力 {load.Holding:F0} N   需求 {load.Required:F0} N":
        $"加工 {line.AllStations.Count(m=>m.State==FactoryStationState.Processing)} 台   峰值 {line.MaxParallelMachines} 台   避让 {Stops} 次");
    FactoryCarryable lifted;

    // Sweep the moving envelope to the next commanded position. Shared CNC
    // platforms and robot rails are separately reserved by FactoryPalletTransfer.
    bool Occupied(Transform mover,Vector3 delta)
    {
        bool driving=mover==cart.transform;
        var center=driving?mover.TransformPoint(cart.LocalBounds.center):mover.position;
        var half=driving?new Vector3(.88f,.73f,.88f):new Vector3(.40f,.25f,.40f);
        if(!driving && mover==hoist.Magnet)center+=Vector3.right*.32f;
        half+=new Vector3(Mathf.Abs(delta.x),Mathf.Abs(delta.y),Mathf.Abs(delta.z))*.5f;
        foreach(var c in Physics.OverlapBox(center+delta*.5f,half,Quaternion.identity,~0,QueryTriggerInteraction.Ignore))
        {
            if(c is CharacterController)return true;
            if(!c.attachedRigidbody && !c.GetComponentInParent<RobotGrabController>())continue;
            var other=c.GetComponentInParent<FactoryCarryable>();
            if(other && (other==cart || other==cart.Cargo || other==cart.Cargo?.Cargo ||
                other==lifted || other==lifted?.Cargo || !other.groundOnly && !other.IsHeld && !other.IsTransferLocked))continue;
            return true;
        }
        return false;
    }

    IEnumerator Move(Transform item,Vector3 target,Quaternion rotation)
    {
        while(line.Running && (line.Paused || line.ControlError!=null || line.Simulation.Now<delayUntil))yield return null;
        if(!Healthy)yield break;
        var start=item.position;
        var from=item.rotation;
        var delta=target-start;
        float angle=Quaternion.Angle(from,rotation)*Mathf.Deg2Rad;
        // Cubic easing peaks at 1.5 d/T and 6 d/T². Include tangential and
        // centripetal acceleration at the outside edge of a turning load.
        float radius=item==hoist.Spreader ? .366f : .06f;
        float sweep=radius*(angle+.375f*angle*angle);
        float seconds=MotionTime(delta.magnitude,angle,radius);
        float a=6/(seconds*seconds);
        float vertical=Mathf.Abs(delta.y)*a;
        float lateral=(new Vector2(delta.x,delta.z).magnitude+sweep)*a;
        double last=line.Simulation.Now,elapsed=0;
        while(line.Running && !line.Failed)
        {
            double now=line.Simulation.Now,dt=now-last;
            last=now;
            if(line.Paused || line.ControlError!=null){yield return null;continue;}
            float t=Mathf.SmoothStep(0,1,(float)((elapsed+dt)/seconds));
            var position=Vector3.Lerp(start,target,t);
            bool blocked=Occupied(item,position-item.position);
            if(blocked!=Yielding)
            {
                Yielding=blocked;
                if(blocked)Stops++;
                line.Record(blocked?"Yield":"Clear","RouteDemo",item.name,"移动区域");
            }
            if(lifted)CheckPull(lifted,vertical,lateral);
            if(blocked || load.Blocked){WaitingSeconds+=dt;yield return null;continue;}
            elapsed+=dt;
            item.SetPositionAndRotation(position,Quaternion.Slerp(from,rotation,t));
            if(item!=cart.transform)hoist.Follow(item);
            if(elapsed>=seconds)break;
            yield return null;
        }
        if(!Healthy)yield break;
        TravelSeconds+=elapsed;
        line.Record("DemoTravel",item==cart.transform?"RouteDemo":"KBK",item.name,$"运输 {elapsed:F2} 秒");
    }

    bool CheckPull(FactoryCarryable item,float vertical,float lateral)
    {
        bool previous=load.Blocked;
        bool ok=load.Check(item,vertical,lateral);
        if(previous!=load.Blocked)
        {
            if(!ok)WeakPullStops++;
            line.Record(ok?"HoistReady":"HoistHold","KBK",item.ItemId,
                $"{load.Mass:F1} kg / {load.Holding:F0} N / {load.Required:F0} N");
        }
        hoist.Signal(item.Kind==FactoryCarryable.ItemKind.Tray,true,!ok);
        return ok;
    }
    // Clear the port before moving along the warehouse, and approach either dock
    // from the open side of the fence. The two docks share the same cross aisle.
    FactoryAgv vehicle;
    public bool CartDriving {get;private set;}
    public bool CartTurning {get;private set;}
    IEnumerator TurnCart(float heading)
    {
        CartTurning=true;
        var start=vehicle.Heading;
        float angle=Mathf.DeltaAngle(start,heading);
        float duration=Mathf.Max(.2f,1.5f*Mathf.Abs(angle)/80f,Mathf.Sqrt(6*Mathf.Abs(angle)/80f));
        double last=line.Simulation.Now,elapsed=0;
        while(line.Running && !line.Failed && elapsed<duration)
        {
            double now=line.Simulation.Now,dt=now-last;last=now;
            if(line.Paused || line.ControlError!=null){yield return null;continue;}
            elapsed+=dt;
            vehicle.Face(start+angle*Mathf.SmoothStep(0,1,(float)(elapsed/duration)));
            yield return null;
        }
        CartTurning=false;
    }
    IEnumerator CartLeg(Vector3 target)
    {
        var delta=target-cart.transform.position;delta.y=0;
        if(delta.magnitude<.001f)yield break;
        var direction=delta.normalized;
        yield return TurnCart(Mathf.Atan2(direction.x,direction.z)*Mathf.Rad2Deg);
        CartDriving=true;
        float speed=0;
        double last=line.Simulation.Now;
        while(line.Running && !line.Failed)
        {
            double now=line.Simulation.Now;
            float dt=(float)(now-last);last=now;
            if(line.Paused || line.ControlError!=null){yield return null;continue;}
            float remaining=Vector3.Distance(cart.transform.position,target);
            if(remaining<.001f && speed<.001f)break;
            bool obstacle=Occupied(cart.transform,direction*(speed*speed/(2*.7f)+.50f));
            float safe=Mathf.Max(0,-.7f*dt+Mathf.Sqrt(Mathf.Max(0,.49f*dt*dt-2.8f*dt*speed+5.6f*remaining)))*.5f;
            float desired=obstacle || now<delayUntil?0:Mathf.Min(.85f,safe);
            float before=speed;
            speed=Mathf.MoveTowards(speed,desired,.7f*dt);
            bool stopped=obstacle && speed<.001f;
            if(stopped!=Yielding)
            {
                Yielding=stopped;if(stopped)Stops++;
                line.Record(stopped?"Yield":"Clear","AMR",cart.ItemId,"占用区制动");
            }
            if(before>0 || speed>0)
            {
                float distance=Mathf.Min(remaining,(before+speed)*.5f*dt);
                cart.transform.position+=direction*distance;
                TravelSeconds+=dt;
            }
            else WaitingSeconds+=dt;
            yield return null;
        }
        CartDriving=false;
    }

    IEnumerator Drive(Transform target)
    {
        vehicle=cart.GetComponent<FactoryAgv>();
        var start=cart.transform.position;
        var end=target.position;
        if(Vector3.Distance(start,end)<.01f)yield break;
        float lane=warehouse.GuidePoint(true,true).position.x+.45f;
        yield return CartLeg(new Vector3(lane,start.y,start.z));
        yield return CartLeg(new Vector3(lane,start.y,end.z));
        yield return CartLeg(new Vector3(end.x,start.y,end.z));
        var dockForward=target.rotation*Quaternion.Inverse(cart.transform.rotation)*cart.LoadSocket.transform.forward;
        float dockingTurn=Vector3.SignedAngle(cart.LoadSocket.transform.forward,dockForward,Vector3.up);
        yield return TurnCart(vehicle.Heading+dockingTurn);
        yield return Move(cart.transform,end,target.rotation);
    }

    // The pallet FBX pivot is about 0.67 m below the plate. Drive the tool in
    // world space and keep the load rigidly attached to the actual contact plane.
    IEnumerator LiftTo(FactoryCarryable item,FactoryItemSocket socket,int seat=-1)
    {
        bool pallet=item.Kind==FactoryCarryable.ItemKind.Tray;
        var tool=pallet?hoist.Spreader:hoist.Magnet;
        var t=item.transform;
        var pick=t.TransformPoint(item.LocalBounds.center);
        var facing=Quaternion.identity;
        if(pallet)
        {
            var rim=item.GetComponent<FactoryTrayRim>();
            var land=rim.lands[0].position;
            facing=Quaternion.LookRotation(Vector3.ProjectOnPlane(land-pick,Vector3.up));
            pick.y=land.y+rim.halfThickness;
        }
        else pick.y=item.GetComponentsInChildren<Renderer>().Where(r=>r.enabled).Max(r=>r.bounds.max.y);
        var pose=socket.Placement(item);
        var turn=pose.rotation*Quaternion.Inverse(t.rotation);
        var place=pose.position+turn*(pick-t.position);
        var heading=turn*facing;
        bool stock=!pallet && seat<0;
        var entry=stock?new Vector3(-2.28f,pick.y+.025f,pick.z):pick;
        yield return Move(tool,new Vector3(entry.x,FactoryLoadingHoist.Park,entry.z),facing);
        yield return Move(tool,entry,facing);
        if(stock)
        {
            yield return Move(tool,pick+Vector3.up*.025f,facing);
            yield return Move(tool,pick,facing);
        }
        if(!Healthy)yield break;
        // Check the whole motion envelope while the load still rests on its seat.
        while(line.Running && (line.Paused || line.ControlError!=null || !CheckPull(item,0,1.4f)))yield return null;
        if(!Healthy)yield break;
        lifted=item;
        line.Record("HoistPickup","KBK",item.ItemId,Telemetry);
        item.SetHeld(true,"KBK/"+tool.name);
        if(!item.IsHeld){error="吊具取件未确认";yield break;}
        t.SetParent(tool,true);
        if(stock)
        {
            yield return Move(tool,pick+Vector3.up*.025f,facing);
            yield return Move(tool,entry,facing);
        }
        // Clear the 1.425 m cart handle. Approach the rack horizontally so
        // neither the blank nor the finished part crosses a shelf.
        var exit=seat>=0?new Vector3(-2.28f,place.y+.025f,place.z):place;
        float clear=pallet?1.69f:1.77f;
        yield return Move(tool,new Vector3(entry.x,clear,entry.z),facing);
        if(!pallet)
        {
            var corner=new Vector3(-2.28f,clear,bench.transform.position.z);
            yield return Move(tool,corner,heading);
        }
        yield return Move(tool,new Vector3(exit.x,clear,exit.z),heading);
        if(seat>=0)
        {
            yield return Move(tool,exit,heading);
            yield return Move(tool,place+Vector3.up*.025f,heading);
        }
        yield return Move(tool,place,heading);
        if(!Healthy)yield break;
        if(socket.AlignmentError(item)!=null ||
           !(seat<0?socket.TryMount(item):line.Products.Place(seat,item,"RouteDemo")))
        {error="吊具落位未确认 "+socket.SlotId;yield break;}
        lifted=null;
        load.Release();
        hoist.Signal(pallet,false,false);
        if(seat>=0)
        {
            yield return Move(tool,place+Vector3.up*.025f,heading);
            yield return Move(tool,exit,heading);
        }
        yield return Move(tool,new Vector3(exit.x,FactoryLoadingHoist.Park,exit.z),heading);
    }

    IEnumerator Run()
    {
        var execution=Execute();
        while(true)
        {
            bool next;
            try{next=execution.MoveNext();}catch(Exception e){error=e.Message;break;}
            if(!next)break;
            yield return execution.Current;
            if(error!=null || line.Failed){error??=line.Task;break;}
        }
        Busy=false;
        if(error!=null){Status=error;line.Record("DemoStopped","RouteDemo","Line",error);}
        double delivery=line.Finished && line.Products.Records.Count>0?line.Products.Records.Last().time-started:0;
        foreach(var c in line.Experiment.History)Measure(c.tray,"CNC "+(c.machine+1),c.plannedSeconds,c.elapsed);
        var report=new Report{finished=line.Finished,operations=Operations,delivered=line.Products.Records.Count,
            peakParallel=line.MaxParallelMachines,yields=Stops,weakPullStops=WeakPullStops,
            transportSeconds=TravelSeconds,deviceWorkflowSeconds=WaitingSeconds,simulationSeconds=line.Simulation.Now,
            status=Status,rule=initial.rule.name,phases=phases.ToArray(),
            reviews=reviews,scenarioChanged=changed,adaptive=Adaptive,finalRule=line.Dispatch.ActiveRule?.name,attempts=Attempts,
            completedTransfers=CompletedTransfers,cartWait=CartWait,
            program=initial.rule.program,ruleSource=initial.rule.source,intervals=intervals.ToArray(),
            predicted=initial.makespan,deliverySeconds=delivery,delta=delivery-initial.makespan,
            utilization=delivery>0?line.Experiment.History.Sum(c=>c.elapsed)/(delivery*line.AllStations.Count()):0};
        if(line.Finished)
        {
            Status=$"{report.finalRule} · 交付 {report.delivered} 件 · {delivery:F1} s";
            totals=changed?$"工况已变 · 复评 {reviews} 次 · 加工 {report.utilization:P1}":$"预计 {report.predicted:F0} s   偏差 {report.delta:+0;-0;0} s   加工 {report.utilization:P1}";
        }
        line.Record("DemoCompleted","RouteDemo","Line",JsonUtility.ToJson(report));
        try
        {
            var folder=Path.Combine(Application.isEditor?Directory.GetCurrentDirectory():Application.persistentDataPath,"ValidationReports","RouteDemo");
            Directory.CreateDirectory(folder);
            var json=JsonUtility.ToJson(report,true);
            File.WriteAllText(Path.Combine(folder,"latest.json"),json);
            if(line.Finished)
            {
                string stamp=DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff");
                File.WriteAllText(Path.Combine(folder,"run-"+stamp+".json"),json);
            }
        }catch(Exception e){line.Record("DemoExportFailed","RouteDemo","Line",e.Message);}
    }
    // Take the nearest row first so deeper blanks have a clear exit.
    FactoryCarryable NextBlank()=>FindObjectsByType<FactoryCarryable>(FindObjectsSortMode.None)
        .Where(x=>x.Kind==FactoryCarryable.ItemKind.RawMaterial && !x.groundOnly &&
            x.Operation==0 && line.Dispatch.Find(x)==null && x.CanPickUp)
        .OrderByDescending(x=>x.transform.position.x).FirstOrDefault();

    FactoryCarryable GetOrRefillBlank()
    {
        var raw=NextBlank();
        if(raw || !line.CanRefillStock())return raw;
        return line.Refill("RouteDemo")>0?NextBlank():null;
    }

    FactoryDispatch.Job staged;
    bool feedingInParallel;
    Transform buffer;
    FactoryCarryable EmptyTray()=>bench.Occupant?bench.Occupant:
        FindObjectsByType<FactoryTrayRim>(FindObjectsSortMode.None).Select(x=>x.GetComponent<FactoryCarryable>())
            .Where(x=>x && x.CanPickUp && !x.HasCargo).OrderByDescending(x=>x.transform.position.y).FirstOrDefault();

    void Plan()
    {
        line.Dispatch.CheckChanges();
        var input=FactorySchedulePanel.Snapshot(line);
        if(input.jobs.Any(j=>j.route.Any(o=>o.options.Length==0)))return;
        line.Dispatch.Apply(FactorySchedule.Run(input,line.Dispatch.ActiveRule??FactorySchedule.Baselines()[0]));
    }

    IEnumerator Stage()
    {
        Plan();
        double begin=line.Simulation.Now;
        var tray=EmptyTray();
        if(!bench.Occupant && !buffer && line.CreatedCount>0 && tray)
        {
            // Keep the second plate's original stack position for the last empty return.
            var spot=new GameObject("KBK 空盘回存位").transform;
            spot.SetParent(transform,true);
            var facing=tray.transform.rotation*Quaternion.LookRotation(tray.frontLocal,tray.upLocal);
            var offset=FactoryItemSocket.Placement(tray,Vector3.zero,facing).position;
            spot.SetPositionAndRotation(tray.transform.position-offset,facing);
            buffer=spot;
        }
        var raw=GetOrRefillBlank();
        if(!tray || !raw)
        {
            double nextCheck=line.Simulation.Now+1;
            yield return Wait(()=>
            {
                if(line.Simulation.Now<nextCheck)return false;
                nextCheck=line.Simulation.Now+1;
                tray=EmptyTray();
                if(!tray)return false;
                raw=GetOrRefillBlank();
                return raw!=null;
            },tray?"待取原料 · 原料架空出位置后自动补料":"等待空托盘");
            if(error!=null)yield break;
        }
        PreparingJob=line.Dispatch.Next;
        if(PreparingJob==null)yield break;
        try
        {
            Say("装夹 "+PreparingJob.Code);
            if(bench.Occupant!=tray)yield return LiftTo(tray,bench);
            if(error!=null)yield break;
            yield return LiftTo(raw,tray.LoadSocket);
            if(error!=null)yield break;
        }
        finally{PreparingJob=null;}
        staged=line.Dispatch.Find(raw);
        Mark(raw,staged);
        cart.SetHeld(true);
        yield return Drive(warehouse.GuidePoint(true,false));
        yield return LiftTo(tray,cart.LoadSocket);
        if(error!=null)yield break;
        Measure(staged.Code,"装夹与送入",FactorySchedule.Load,line.Simulation.Now-begin);
        begin=line.Simulation.Now;
        if(!warehouse.TryDeposit(cart,"RouteDemo")){error=warehouse.DepositError(cart)??"入库交接失败";yield break;}
        yield return Wait(()=>!warehouse.Busy && warehouse.StoredCount>0,"堆垛机入库 · "+staged.Code);
        Measure(staged.Code,"入库",FactorySchedule.Store,line.Simulation.Now-begin);
    }

    IEnumerator Retrieve()
    {
        double begin=line.Simulation.Now;
        int slot=Enumerable.Range(0,warehouse.SlotCount).First(i=>warehouse.Stored(i)==staged.Tray);
        cart.SetHeld(true);
        yield return Drive(warehouse.GuidePoint(true,true));
        if(!warehouse.RequestSlot(slot,"RouteDemo")){error="指定出库失败";yield break;}
        yield return Wait(()=>warehouse.WaitingForPickup,"等待出库口落盘");
        cart.SetHeld(true);
        if(!warehouse.Park(cart)){error="出库口推车接盘失败";yield break;}
        yield return Wait(()=>cart.Cargo==staged.Tray && !cart.IsTransferLocked,"仓储出库装车");
        Measure(staged.Code,"出库接盘",FactorySchedule.Retrieve,line.Simulation.Now-begin);
        staged=null;
    }

    readonly System.Collections.Generic.Dictionary<string,(double time,double planned)> handoffs=new();
    IEnumerator Send(FactoryDispatch.Job job)
    {
        Plan();
        while(Healthy)
        {
            var station=job.Station;
            if(!station || station.HasFault || work.InService(station))
            {
                yield return Wait(()=>job.Station && !job.Station.HasFault && !work.InService(job.Station),"等待可用机床");
                continue;
            }
            cart.SetHeld(true);
            Say(job.Code+" · 工序 "+(job.Material.Operation+1)+" → "+station.name);
            double begin=line.Simulation.Now;
            yield return Drive(work.GuidePoint(work.AreaOf(station),true));
            Measure(job.Code,"送料",EstimateHandling(station,job.Material.Operation),line.Simulation.Now-begin);
            if(station.HasFault || station!=job.Station)continue;
            if(work.DockError(cart)!=null)
            {
                yield return Wait(()=>station!=job.Station || station.HasFault || work.DockError(cart)==null,"等待平台释放");
                continue;
            }
            int step=job.Material.Operation;
            double transfer=FactorySchedule.ArmLeg*2+(RequiresRelay(station)?FactorySchedule.RelayLeg*2:0);
            handoffs[job.Code]=(line.Simulation.Now,Seconds(job,step,station)+station.SetupSeconds+transfer);
            active[job.Code]=new Interval{job=job.Code,step=step+1,machine=station.id+1,
                attempt=++attempts,stage="平台接收",start=line.Simulation.Now-started};
            if(!work.TryDock(cart,"RouteDemo")){error=work.Status??"送料失败";yield break;}
            yield return Wait(()=>cart.CanPickUp && !cart.HasCargo,"交接 · "+job.Code);
            yield break;
        }
    }

    IEnumerator Collect(FactoryDispatch.Job job,int step)
    {
        while(Healthy)
        {
            var tray=job.Tray;
            yield return Wait(()=>work.ReturnArea(tray)!=0 && tray.CanPickUp,"等待退盘 · "+job.Code);
            var timing=handoffs[job.Code];
            Measure(job.Code,"交接至可取（含加工及等待）",timing.planned,line.Simulation.Now-timing.time);
            if(!Healthy)yield break;
            cart.SetHeld(true);
            Transition(job,"推车前往接盘");
            yield return Drive(work.GuidePoint(work.ReturnArea(tray),true));
            Transition(job,"推车接盘");
            if(!work.TryDock(cart,"RouteDemo")){error=work.Status??"接盘失败";yield break;}
            yield return Wait(()=>cart.CanPickUp && cart.Cargo==tray,"接回托盘 · "+job.Code);
            if(!Healthy)yield break;
            Transition(job,null);
            if(job.Material.Operation>step)
            {
                Operations++;
                if(!delayed){delayed=true;line.Record("DemoDecisionPoint","RouteDemo",job.Code,"可注入送料延迟、急单或设备维护");}
                yield break;
            }
            yield return Send(job);
            if(error!=null)yield break;
        }
    }

    IEnumerator Execute()
    {
        // One cart and one return platform per area. Stage the next blank while
        // area 1 works, then overlap its first cut with the preceding second cut.
        FactoryDispatch.Job current=null;
        while(Healthy)
        {
            if(current==null)
            {
                if(staged==null)
                {
                    if(line.Dispatch.Next==null)break;
                    yield return Stage();
                    if(error!=null || !Healthy || staged==null)yield break;
                }
                current=staged;
                yield return Retrieve();
                yield return Send(current);
            }
            if(line.Dispatch.Next!=null && EmptyTray())
            {
                yield return Stage();
                if(error!=null)yield break;
            }
            for(int step=0;step<Steps(current)-1;step++)
            {
                yield return Collect(current,step);
                yield return Send(current);
            }
            var finalStation=current.Station;
            FactoryDispatch.Job next=null;
            if(staged!=null && staged.Station && work.AreaOf(staged.Station)==1 && finalStation && work.AreaOf(finalStation)==2)
            {
                next=staged;
                feedingInParallel=true;
                yield return Retrieve();
                yield return Send(next);
                feedingInParallel=false;
            }
            yield return Collect(current,Steps(current)-1);
            double begin=line.Simulation.Now;
            Say(current.Code+" · 返回装夹台");
            var input=warehouse.GuidePoint(true,false);
            cart.SetHeld(true);
            yield return Drive(input);
            cart.SetHeld(false);
            cart.MoveOnGround(input.position);
            if(bench.Occupant)
            {
                var slot=buffer.GetComponent<FactoryItemSocket>()??buffer.gameObject.AddComponent<FactoryItemSocket>();
                yield return LiftTo(bench.Occupant,slot);
            }
            yield return LiftTo(current.Tray,bench);
            int seat=Array.FindIndex(line.Products.Seats,s=>!s.Occupant);
            if(seat<0){line.Products.DispatchBatch();seat=0;}
            yield return LiftTo(current.Material,line.Products.Seats[seat],seat);
            Measure(current.Code,"回程上架",FactorySchedule.Finish+(finalStation?EstimateHandling(finalStation,Steps(current)-1):0),line.Products.Records.Last().time-begin);
            current=next;
        }
        Status=line.Finished?"联动演示完成":"演示结束";
    }
}
