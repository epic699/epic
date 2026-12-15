using System;
using System.Collections;
using System.Linq;
using System.IO;
using UnityEngine;

// Opt-in operator automation. All warehouse/robot/CNC transitions use existing commands.
public sealed class FactoryRouteDemo : MonoBehaviour
{
    [Serializable] class Report
    {
        public bool finished;
        public int operations,delivered;
        public double transportSeconds,deviceWorkflowSeconds,simulationSeconds;
        public string status,rule;
    }
    public bool Enabled {get;private set;}
    public bool Busy {get;private set;}
    public string Status {get;private set;}="联动演示待启动";
    public double TravelSeconds {get;private set;}
    public double WaitingSeconds {get;private set;}
    public int Operations {get;private set;}
    [Serializable] class Entry { public FactorySchedule.Rule rule=null; }
    [Serializable] class Library { public Entry[] library=null; }
    FactoryProductionLine line;
    FactoryPalletTransfer work;
    FactoryWarehouseTransfer warehouse;
    FactoryCarryable cart,tray;
    FactoryItemSocket bench;
    bool delayed;
    double delayUntil;
    string error;
    public double ReleaseDelay=>Math.Max(0,delayUntil-(line?.Simulation?.Now??0));
    public static FactoryRouteDemo For(FactoryProductionLine owner)=>owner.GetComponent<FactoryRouteDemo>();
    void Awake(){line=GetComponent<FactoryProductionLine>();}
    public static int TypeOf(FactoryDispatch.Job j)=>int.Parse(j.Code.Substring(j.Code.LastIndexOf('-')+1))%3;
    public static string Product(FactoryDispatch.Job j)=>new[]{"A 阶梯轴","B 套筒","C 连接轴"}[TypeOf(j)];
    public static void Mark(FactoryCarryable material,FactoryDispatch.Job job)
    {
        material.name=Product(job)+" "+job.Code;
        var block=new MaterialPropertyBlock();
        var color=new[]{new Color(.44f,.62f,.65f),new Color(.21f,.68f,.72f),new Color(.68f,.74f,.76f)}[TypeOf(job)];
        block.SetColor("_BaseColor",color);block.SetColor("_Color",color);
        foreach(var r in material.GetComponentsInChildren<Renderer>())r.SetPropertyBlock(block);
    }
    public static int Steps(FactoryDispatch.Job j)=>2;
    public static double Seconds(FactoryDispatch.Job j,int step,FactoryMachineStation m)
        =>new[]{35d,50d,65d}[TypeOf(j)]+step*15+(m.id%3)*5;
    public bool Compatible(FactoryDispatch.Job j,int step,FactoryMachineStation m)
        =>m.Supports(step) && (step==0?m.id<4:m.id>=3);
    public double EstimateHandling(FactoryMachineStation station)
    {
        var transfer=FindAnyObjectByType<FactoryPalletTransfer>();
        var store=FindAnyObjectByType<FactoryWarehouseTransfer>();
        if(!transfer||!store)return 25;
        var source=store.GuidePoint(true,true);
        var destination=transfer.GuidePoint(transfer.AreaOf(station),true);
        return 20+Vector3.Distance(source.position,destination.position)/.8f;
    }
    public void Delay()
    {
        if(!Busy)return;
        delayUntil=line.Simulation.Now+20;
        line.Record("DemoDelay","Operator","operator-01","送料延迟 20 仿真秒");
    }
    public void StartDemo()
    {
        if(Busy || line.Running || line.Finished)return;
        Enabled=true;
        line.SetFaultExercise(false);
        if(!line.StartOrder("RouteDemo")){Enabled=false;Status=line.Task;return;}
        work=FindAnyObjectByType<FactoryPalletTransfer>();
        warehouse=FindAnyObjectByType<FactoryWarehouseTransfer>();
        bench=FindAnyObjectByType<FactoryFixtureBench>().TraySocket;
        cart=FindObjectsByType<FactoryCarryable>(FindObjectsSortMode.None).First(x=>x.groundOnly && x.LoadSocket);
        tray=FindObjectsByType<FactoryTrayRim>(FindObjectsSortMode.None).Select(x=>x.GetComponent<FactoryCarryable>())
            .First(x=>x && !x.HasCargo && !x.IsTransferLocked);
        var input=FactorySchedulePanel.Snapshot(line);
        var best=FactorySchedule.Run(input,FactorySchedule.Baselines()[0]);
        try
        {
            var path=Path.Combine(Application.isEditor?Directory.GetCurrentDirectory():Application.persistentDataPath,"ValidationReports","Scheduling","knowledge.json");
            var library=JsonUtility.FromJson<Library>(File.ReadAllText(path));
            foreach(var e in library.library.Take(20))
            {
                var candidate=FactorySchedule.Run(input,e.rule);
                if(candidate.waiting.Length==0 && candidate.makespan<=best.makespan)best=candidate;
            }
        }
        catch(Exception ex){line.Record("DemoBaselineFallback","RouteDemo","Line",ex.Message);}
        line.Dispatch.Apply(best);
        Busy=true;
        StartCoroutine(Run());
    }
    void Say(string text){Status=text;line.Record("DemoPhase","RouteDemo","Line",text);}
    bool Healthy=>line.Running && !line.Failed && line.ControlError==null;
    IEnumerator Wait(Func<bool> done,string text)
    {
        Say(text);
        double start=line.Simulation.Now;
        while(!done() && Healthy){yield return null;}
        WaitingSeconds+=line.Simulation.Now-start;
        if(!Healthy)error="产线停止或通信中断";
    }
    IEnumerator Move(Transform item,Vector3 target,Quaternion rotation)
    {
        while(line.Paused || line.Simulation.Now<delayUntil)yield return null;
        var start=item.position;var from=item.rotation;
        float seconds=Mathf.Max(.3f,Vector3.Distance(start,target)/.8f);
        double at=line.Simulation.Now;
        while(Healthy && line.Simulation.Now-at<seconds)
        {
            if(line.Paused){yield return null;continue;}
            float t=(float)((line.Simulation.Now-at)/seconds);
            item.SetPositionAndRotation(Vector3.Lerp(start,target,t),Quaternion.Slerp(from,rotation,t));
            yield return null;
        }
        item.SetPositionAndRotation(target,rotation);
        TravelSeconds+=line.Simulation.Now-at;
        line.Record("DemoTravel","Operator",item.name,$"运输 {line.Simulation.Now-at:F2} 秒");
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
        }
        Busy=false;
        if(error!=null){Status=error;line.Record("DemoStopped","RouteDemo","Line",error);}
        var report=new Report{finished=line.Finished,operations=Operations,delivered=line.Products.Records.Count,
            transportSeconds=TravelSeconds,deviceWorkflowSeconds=WaitingSeconds,simulationSeconds=line.Simulation.Now,
            status=Status,rule=line.Dispatch.ActiveRule?.name};
        line.Record("DemoCompleted","RouteDemo","Line",JsonUtility.ToJson(report));
        try
        {
            var folder=Path.Combine(Application.isEditor?Directory.GetCurrentDirectory():Application.persistentDataPath,"ValidationReports","RouteDemo");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder,"latest.json"),JsonUtility.ToJson(report,true));
        }catch(Exception e){line.Record("DemoExportFailed","RouteDemo","Line",e.Message);}
    }
    IEnumerator Execute()
    {
        while(Healthy)
        {
            var plan=FactorySchedule.Run(FactorySchedulePanel.Snapshot(line),line.Dispatch.ActiveRule??FactorySchedule.Baselines()[0]);
            line.Dispatch.Apply(plan);
            var job=line.Dispatch.Next;
            if(job==null)break;
            var raw=FindObjectsByType<FactoryCarryable>(FindObjectsSortMode.None)
                .FirstOrDefault(x=>x.Kind==FactoryCarryable.ItemKind.RawMaterial && !x.groundOnly &&
                    x.Operation==0 && line.Dispatch.Find(x)==null && x.CanPickUp);
            if(!raw){line.Refill();raw=FindObjectsByType<FactoryCarryable>(FindObjectsSortMode.None).FirstOrDefault(x=>x.Kind==FactoryCarryable.ItemKind.RawMaterial && !x.groundOnly && x.Operation==0 && line.Dispatch.Find(x)==null && x.CanPickUp);}
            if(!raw){error="缺少可用原料，请补充后重新开始";yield break;}
            Say("装夹 "+job.Code+" · "+new[]{"A 阶梯轴","B 套筒","C 连接轴"}[TypeOf(job)]);
            tray.SetHeld(true);
            if(!bench.TryMount(tray)){error="装夹台接盘失败";yield break;}
            raw.SetHeld(true);
            yield return Move(raw.transform,bench.transform.position+Vector3.up*.3f,raw.transform.rotation);
            raw.SetHeld(true);
            if(!tray.LoadSocket.TryMount(raw)){error="装夹失败";yield break;}
            job=line.Dispatch.Find(raw);
            Mark(raw,job);
            tray.SetHeld(true);
            if(!cart.LoadSocket.TryMount(tray)){error="装车失败";yield break;}
            cart.SetHeld(true);
            var input=warehouse.GuidePoint(true,false);
            yield return Move(cart.transform,input.position,input.rotation);
            if(!warehouse.TryDeposit(cart)){error=warehouse.Status;yield break;}
            yield return Wait(()=>!warehouse.Busy && warehouse.StoredCount>0,"堆垛机入库");
            int slot=Enumerable.Range(0,12).First(i=>warehouse.Stored(i)==tray);
            cart.SetHeld(true);
            var output=warehouse.GuidePoint(true,true);
            yield return Move(cart.transform,output.position,output.rotation);
            if(!warehouse.RequestSlot(slot,"RouteDemo")){error="指定出库失败";yield break;}
            yield return Wait(()=>warehouse.WaitingForPickup,"等待出库口落盘");
            cart.SetHeld(true);
            if(!warehouse.Park(cart)){error="出库口推车接盘失败";yield break;}
            yield return Wait(()=>cart.Cargo==tray,"仓储出库装车");
            while(raw.Operation<Steps(job) && Healthy)
            {
                job.Committed=false;
                var snapshot=FactorySchedulePanel.Snapshot(line);
                line.Dispatch.Apply(FactorySchedule.Run(snapshot,line.Dispatch.ActiveRule??FactorySchedule.Baselines()[0]));
                var station=job.Station;
                if(!station || station.HasFault){yield return Wait(()=>job.Station && !job.Station.HasFault,"等待可用机床");continue;}
                var dock=work.GuidePoint(work.AreaOf(station),true);
                cart.SetHeld(true);
                yield return Move(cart.transform,dock.position,dock.rotation);
                if(station.HasFault)continue;
                int before=raw.Operation;
                if(!work.TryDock(cart)){error=work.Status;yield break;}
                yield return Wait(()=>!work.HasControl,"机械臂上下料与工序 "+(before+1));
                cart.SetHeld(true);
                if(!work.TryDock(cart)){error=work.Status;yield break;}
                yield return Wait(()=>!work.HasControl && cart.Cargo==tray,"接回托盘");
                if(raw.Operation>before)Operations++;
                if(!delayed){delayed=true;line.Record("DemoDecisionPoint","RouteDemo",job.Code,"可注入送料延迟、急单或设备维护");}
            }
            tray.SetHeld(true);
            yield return Move(tray.transform,bench.transform.position+Vector3.up*.12f,tray.transform.rotation);
            if(!bench.TryMount(tray)){error="卸夹台接盘失败";yield break;}
            raw.SetHeld(true);
            int seat=Array.FindIndex(line.Products.Seats,s=>!s.Occupant);
            if(seat<0){line.Products.DispatchBatch();seat=0;}
            yield return Move(raw.transform,line.Products.Seats[seat].transform.position+Vector3.up*.1f,raw.transform.rotation);
            if(!line.Products.Place(seat,raw)){error="成品上架失败";yield break;}
        }
        Status=line.Finished?"联动演示完成":"演示结束";
    }
}

