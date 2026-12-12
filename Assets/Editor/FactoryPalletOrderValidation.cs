using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
public static class FactoryPalletOrderValidation
{
    const string Pending="EPIC.PalletOrder.Pending", Faults="EPIC.PalletOrder.Faults";
    static FactoryProductionLine line;
    static FactoryPalletTransfer work;
    static FactoryWarehouseTransfer warehouse;
    static FactoryCarryable cart,tray;
    static FactoryCarryable[] raw,trays;
    static FactoryMachineStation[] machines;
    static FactoryItemSocket bench;
    static Transform inbound,outbound,area1,area2;
    static bool initialized,returnedFirstProduct,previousRunInBackground;
    static int stage,index,wrong,correct,maxBound;
    static int previousFrameRate;
    static double started;

    [Serializable] public sealed class Report
    {
        public bool passed,faultExercise,finalReadBack;
        public bool finishedReturnedToWarehouse;
        public int started,produced,claimed,uniqueTrays,wrongResponses,resolvedAlarms,peakBound;
        public double seconds;
        public string scene,runDirectory,error;
    }

    static FactoryPalletOrderValidation() => EditorApplication.update+=Tick;

    public static void Start(bool faults)
    {
        SessionState.SetBool(Faults,faults);
        SessionState.SetBool(Pending,true);
        EditorApplication.EnterPlaymode();
    }

    public static void RunBatch()
    {
        UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/Scenes/FactoryLayout.unity");
        Start(Environment.GetCommandLineArgs().Contains("-palletFaults"));
    }

    static void Tick()
    {
        if(!SessionState.GetBool(Pending,false) || !EditorApplication.isPlaying || EditorApplication.isCompiling)return;
        EditorApplication.QueuePlayerLoopUpdate();
        if(initialized)return;
        try{Begin();}
        catch(Exception error){Finish(error.Message);}
    }

    static void AdvanceOrder()
    {
        try
        {
            if(line.Failed)throw new InvalidOperationException(line.Task);
            if(EditorApplication.timeSinceStartup-started>600)throw new InvalidOperationException("超时：第 "+(index+1)+" 件，"+warehouse.Status+" / "+work.Status);
            var alarm=line.faults.alarms.FirstOrDefault(item=>item.active);
            if(alarm!=null)
            {
                if(wrong==0){Require(!line.ResolveAlarm(alarm,1,"Validation"),"错误故障处置被接受");wrong++;}
                Require(line.ResolveAlarm(alarm,0,"Validation"),"正确故障处置未解除报警");
                correct++;
            }
            maxBound=Math.Max(maxBound,line.Simulation.Order.Bound);
            if(stage==0 && warehouse.CanStart)LoadInput();
            if(stage==1 && !cart.IsTransferLocked && !cart.HasCargo)
            {
                cart.transform.SetPositionAndRotation(outbound.position,outbound.rotation);
                stage=2;
            }
            if(stage==2 && cart.Cargo==tray)StartProcessing();
            if(stage==3 && !work.HasControl)
            {
                Require(!cart.HasCargo && cart.CanPickUp,"送料后推车未释放");
                cart.SetHeld(true);
                Require(work.TryDock(cart),"空车接盘失败："+work.Status);
                stage=6;
            }
            if(stage==6 && !work.HasControl)
            {
                Require(raw[index].ProductVisual && raw[index].IsFinishedPart,"成品模型或标记缺失");
                if(index==0 && !returnedFirstProduct && warehouse.CanStart)
                {
                    Require(cart.Cargo==tray && raw[index].Operation==1,"成品回库前状态不一致");
                    cart.SetHeld(true);
                    cart.transform.SetPositionAndRotation(inbound.position,inbound.rotation);
                    Require(warehouse.TryDeposit(cart),"成品推车回库未受理");
                    stage=4;
                }
                else if(index!=0 || returnedFirstProduct)ClaimOutput();
            }
            if(stage==4 && !cart.IsTransferLocked && !cart.HasCargo)
            {
                cart.transform.SetPositionAndRotation(outbound.position,outbound.rotation);
                stage=5;
            }
            if(stage==5 && cart.Cargo==tray)
            {
                returnedFirstProduct=true;
                ClaimOutput();
            }
        }
        catch(Exception e){Finish(e.Message);}
    }

    static void Begin()
    {
        line=UnityEngine.Object.FindFirstObjectByType<FactoryProductionLine>();
        if(!line || line.Log==null)return;
        previousRunInBackground=Application.runInBackground;
        previousFrameRate=Application.targetFrameRate;
        work=UnityEngine.Object.FindFirstObjectByType<FactoryPalletTransfer>();
        warehouse=UnityEngine.Object.FindFirstObjectByType<FactoryWarehouseTransfer>();
        bench=UnityEngine.Object.FindFirstObjectByType<FactoryFixtureBench>().TraySocket;
        var w=new SerializedObject(warehouse);
        var p=new SerializedObject(work);
        cart=(FactoryCarryable)w.FindProperty("cart").objectReferenceValue;
        inbound=(Transform)w.FindProperty("inboundCartDock").objectReferenceValue;
        outbound=(Transform)w.FindProperty("cartDock").objectReferenceValue;
        area1=(Transform)p.FindProperty("area1.dock").objectReferenceValue;
        area2=(Transform)p.FindProperty("area2.dock").objectReferenceValue;
        var items=UnityEngine.Object.FindObjectsByType<FactoryCarryable>(FindObjectsSortMode.None).OrderBy(item=>item.ItemId,StringComparer.Ordinal);
        raw=items.Where(item=>item.Kind==FactoryCarryable.ItemKind.RawMaterial).Take(line.Target).ToArray();
        trays=items.Where(item=>!item.groundOnly && item.Kind==FactoryCarryable.ItemKind.Tray && item.LoadSocket).Take(3).ToArray();
        machines=UnityEngine.Object.FindObjectsByType<FactoryMachineStation>(FindObjectsSortMode.None).OrderBy(station=>station.id).ToArray();
        Require(raw.Length==line.Target && trays.Length==3 && machines.Length==7,"库存、托盘或机床配置不完整");
        bool faults=SessionState.GetBool(Faults,false);
        Require(line.SetFaultExercise(faults,"Validation") && line.StartOrder("Validation"),line.LastCommandMessage);
        Time.captureDeltaTime=.05f;
        WorkflowTiming.ValidationStep=.05f;
        WorkflowTiming.SetPlaybackSpeed(3f);
        Application.runInBackground=true;
        Application.targetFrameRate=120;
        foreach(var camera in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None))camera.enabled=false;
        initialized=true;
        returnedFirstProduct=false;
        stage=0;
        index=0;
        started=EditorApplication.timeSinceStartup;
        line.FrameCompleted+=AdvanceOrder;
    }

    static void LoadInput()
    {
        tray=trays[index%trays.Length];
        tray.SetHeld(true);
        Require(bench.TryMount(tray),"装夹台接盘失败");
        raw[index].SetHeld(true);
        Require(tray.LoadSocket.TryMount(raw[index]),"装夹原料失败");
        tray.SetHeld(true);
        Require(cart.LoadSocket.TryMount(tray),"托盘装车失败");
        cart.SetHeld(true);
        cart.transform.SetPositionAndRotation(inbound.position,inbound.rotation);
        Require(warehouse.TryDeposit(cart),"推车入库未受理："+warehouse.Status);
        stage=1;
    }

    static void StartProcessing()
    {
        var station=machines[index%machines.Length];
        Require(work.TrySelectStation(station,"Validation"),"派工失败："+station.name);
        var dock=station.machine.carriage.position.x<0?area1:area2;
        cart.SetHeld(true);
        cart.transform.SetPositionAndRotation(dock.position,dock.rotation);
        Require(work.TryDock(cart),"推车送料未受理："+work.Status);
        stage=3;
    }

    static void ClaimOutput()
    {
        Require(cart.Cargo==tray && raw[index].Operation==1,"加工或回盘未完成："+work.Status);
        tray.SetHeld(true);
        Require(bench.TryMount(tray) && raw[index].CanPickUp,"成品未到卸夹台");
        raw[index].SetHeld(true);
        Require(raw[index].IsHeld && !tray.HasCargo && line.DeliveredCount==index+1,"卸夹领取回读失败");
        raw[index].transform.position=new Vector3(8+index*.16f,1f,-5f);
        raw[index].SetHeld(false);
        tray.SetHeld(true);
        Require(!bench.Occupant,"空托盘未释放人工装夹台");
        tray.transform.position=new Vector3(6+(index%trays.Length)*1.3f,.4f,-7.5f);
        tray.SetHeld(false);
        if(++index<raw.Length){stage=0;return;}
        Require(line.Finished && line.CompletionError()==null,"订单数量未对账");
        Require(machines.Sum(m=>m.CompletedCount)==line.Target && machines.All(m=>m.StartedCount==m.CompletedCount && m.CompletedCount>0),"机床独立加工计数与订单不一致");
        if(SessionState.GetBool(Faults,false))Require(correct>0 && wrong>0,"没有验证故障联锁与恢复");
        Finish(null);
    }

    static void Require(bool okay,string error){if(!okay)throw new InvalidOperationException(error);}

    static void Finish(string error)
    {
        if(line)line.FrameCompleted-=AdvanceOrder;
        SessionState.SetBool(Pending,false);
        bool fault=SessionState.GetBool(Faults,false);
        var report=new Report{passed=error==null,finalReadBack=line && line.Finished && line.CompletionError()==null,
            faultExercise=fault,started=line?line.CreatedCount:0,claimed=line?line.DeliveredCount:0,
            finishedReturnedToWarehouse=returnedFirstProduct,
            produced=raw==null?0:raw.Count(item=>item && item.Operation>0),uniqueTrays=trays?.Length??0,
            seconds=line && line.Simulation.Order!=null?line.Simulation.Now-line.Simulation.Order.StartedAt:0,
            scene=line?line.gameObject.scene.path:"",runDirectory=line?.Log?.DirectoryPath,
            error=error??"",wrongResponses=wrong,resolvedAlarms=correct,peakBound=maxBound};
        line?.Log?.Export();
        Directory.CreateDirectory("ValidationReports");
        File.WriteAllText("ValidationReports/pallet-order-"+(fault?"fault":"normal")+".json",JsonUtility.ToJson(report,true));
        initialized=false;
        Application.runInBackground=previousRunInBackground;
        Application.targetFrameRate=previousFrameRate;
        Time.captureDeltaTime=0;
        WorkflowTiming.ValidationStep=0;
        WorkflowTiming.SetPlaybackSpeed(1f);
        EditorApplication.isPlaying=false;
        if(Application.isBatchMode)EditorApplication.delayCall+=()=>EditorApplication.Exit(report.passed?0:1);
        else if(report.passed)Debug.Log("[EPIC pallet order] PASS");
        else Debug.LogError("[EPIC pallet order] "+error);
    }
}
