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
    static FactoryCarryable[] tracked;
    static System.Collections.Generic.Dictionary<string,Transform> resources;
    static int ledgerChecks,transportChecks;
    static float peakPositionError;
    static double nextLedgerCheck;
    static Vector3[] trayScales,materialScales;
    static int checkedSlots;
    static float peakScaleError;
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
        public int slotsVerified,productsDelivered;
        public int trackedItems,ledgerSamples,movingWorkpieceSamples,ledgerRejectedWrites;
        public int inspectionAlerts,clampReadbackFailures,fullScans;
        public int clamps,unclamps,trips,returns,completedCommands,pendingCommands,failedCommands;
        public float maximumLedgerPositionError;
        public float maximumScaleError;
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
            Require(line.Inspection.Detected==0 && line.Inspection.CommandFailures==0,"正常转运期间出现巡检偏差或夹紧失败，请查看运行日志");
            if(line.Simulation.Now>=nextLedgerCheck)VerifyLedger();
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
            if(tray && index<raw.Length)
            {
                VerifyScale(tray.transform,trayScales[index%trays.Length]);
                VerifyScale(raw[index].transform,materialScales[index]);
                if(raw[index].ProductVisual)VerifyScale(raw[index].ProductVisual.transform,materialScales[index]);
            }
            if(stage==1 && !cart.IsTransferLocked && !cart.HasCargo)
            {
                cart.transform.SetPositionAndRotation(outbound.position,outbound.rotation);
                stage=2;
            }
            if((stage==2 || stage==5) && !warehouse.Busy && warehouse.StoredCount>0)
            {
                Require(warehouse.Stored(index%12)==tray && !tray.CanPickUp && tray.IsLoadSealed,"实际库位或封存状态不一致");
                Require(warehouse.RequestSlot(index%12,"Validation"),"指定库位出库失败");
                Require(!warehouse.RequestSlot(index%12,"Validation"),"重复出库请求被接受");
                if(stage==2)checkedSlots++;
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
                    Require(warehouse.SelectInbound(index%12,"Validation"),"成品回库选位失败");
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
        resources=Enumerable.Range(1,3).Select(i=>(Transform)p.FindProperty("arm"+i+".carriage").objectReferenceValue)
            .ToDictionary(carriage=>carriage.name);
        resources.Add("warehouse-stacker",(Transform)w.FindProperty("forkLoad").objectReferenceValue);
        resources.Add("operator-01",UnityEngine.Object.FindFirstObjectByType<FactoryPlayerInteraction>().transform);
        cart=(FactoryCarryable)w.FindProperty("cart").objectReferenceValue;
        inbound=(Transform)w.FindProperty("inboundCartDock").objectReferenceValue;
        outbound=(Transform)w.FindProperty("cartDock").objectReferenceValue;
        area1=(Transform)p.FindProperty("area1.dock").objectReferenceValue;
        area2=(Transform)p.FindProperty("area2.dock").objectReferenceValue;
        var items=UnityEngine.Object.FindObjectsByType<FactoryCarryable>(FindObjectsSortMode.None)
            .Where(item=>item.isActiveAndEnabled && item.gameObject.scene==line.gameObject.scene).OrderBy(item=>item.ItemId,StringComparer.Ordinal);
        tracked=items.ToArray();
        ledgerChecks=transportChecks=0;
        peakPositionError=0;
        VerifyLedger();
        raw=items.Where(item=>item.Kind==FactoryCarryable.ItemKind.RawMaterial).Take(line.Target).ToArray();
        trays=items.Where(item=>!item.groundOnly && item.Kind==FactoryCarryable.ItemKind.Tray && item.LoadSocket).Take(3).ToArray();
        trayScales=trays.Select(t=>t.transform.lossyScale).ToArray();
        materialScales=raw.Select(t=>t.transform.lossyScale).ToArray();
        peakScaleError=0;
        checkedSlots=0;
        tray=null;
        machines=UnityEngine.Object.FindObjectsByType<FactoryMachineStation>(FindObjectsSortMode.None).OrderBy(station=>station.id).ToArray();
        Require(raw.Length>0 && raw.Length+line.SupplyDue==line.Target && trays.Length==3 && machines.Length==7,"库存、托盘或机床配置不完整");
        var signs=new SerializedObject(line.GetComponent<FactorySceneAppearance>()).FindProperty("placedLabels");
        Require(signs.arraySize==machines.Length,"全景机床标牌数量不符");
        for(int i=0;i<machines.Length;i++)
        {
            var m=machines[i];
            string number=(i+1).ToString("D2");
            var sign=(Transform)signs.GetArrayElementAtIndex(i).objectReferenceValue;
            var seat=m.machine.carriage.GetComponentInChildren<FactoryItemSocket>();
            Require(m.id==i && m.name=="CNC "+number && sign && sign.GetComponent<TextMesh>().text==m.name &&
                seat && seat.SlotId=="CNC-"+number+"-SEAT" &&
                Vector3.ProjectOnPlane(sign.position-m.machine.carriage.position,Vector3.up).magnitude<2,
                "机床标牌、编号或工作台不一致 "+number);
        }
        bool faults=SessionState.GetBool(Faults,false);
        Require(line.SetFaultExercise(faults,"Validation") && line.StartOrder("Validation"),line.LastCommandMessage);
        if(Environment.GetCommandLineArgs().Contains("-extraDelivery"))
            Require(line.Dispatch.Add(1,false)!=null,"追加第十三件失败");
        if(Scheduled)
        {
            var instance=FactorySchedulePanel.Snapshot(line);
            var rules=FactorySchedule.Baselines();
            var plan=FactorySchedule.Run(instance,rules[0]);
            Require(plan.bars.Count==line.Target && line.Dispatch.Apply(plan)==line.Target,"规则派工失败");
            Directory.CreateDirectory("ValidationReports");
            File.WriteAllText("ValidationReports/scene-instance.json",JsonUtility.ToJson(instance,true));
            File.WriteAllText("ValidationReports/scene-plan.json",JsonUtility.ToJson(plan,true));
            foreach(var bar in plan.bars)
                Require(line.Dispatch.Tickets[0].Jobs.Single(j=>j.Code==bar.job).Station.id+1==bar.machine,"派工回读不符");
        }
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

    static bool Scheduled=>Environment.GetCommandLineArgs().Contains("-scheduleTest");

    static void LoadInput()
    {
        Require(warehouse.SelectInbound(index%12,"Validation"),"无法选择库位 "+(index+1));
        tray=trays[index%trays.Length];
        tray.SetHeld(true);
        Require(bench.TryMount(tray),"装夹台接盘失败");
        var tooling=tray.transform.Find("SingleSlot");
        Require(tooling && tooling.gameObject.activeInHierarchy && tooling.childCount==5 &&
            tray.GetComponentsInChildren<FactoryItemSocket>().Length==1,"单工位夹具或装夹点不正确");
        var plate=tooling.Find("托盘").GetComponent<MeshRenderer>().bounds;
        Require(Vector3.Distance(plate.center+Vector3.up*plate.extents.y,tray.LoadSocket.transform.position)<.001f,
            "托盘上表面与装夹点不一致");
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
        if(Scheduled)
        {
            station=line.Dispatch.Find(raw[index]).Station;
            Require(station && line.Dispatch.Find(raw[index]).Code=="MO-001-"+(index+1).ToString("D2"),"现场装夹顺序与规则不符");
        }
        else Require(work.TrySelectStation(station,"Validation"),"派工失败："+station.name);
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
        int seat=index%12;
        if(index==12)
        {
            line.Products.DispatchBatch();
            Require(line.Products.Count==0 && line.Products.Records.All(r=>r.dispatched),"整架发运回读失败");
        }
        var front=line.Products.transform.TransformPoint(new Vector3((seat%4-1.5f)*.31f,.58f+seat/4*.39f,-.21f));
        var eye=new Vector3(-1.75f,1.62f,-11.02f);
        var aim=new Ray(eye,front-eye);
        Physics.Raycast(aim,out var contact,3,~0,QueryTriggerInteraction.Ignore);
        Require(line.Products.Aim(aim,contact.collider,3)==seat,"成品位瞄准受阻："+seat+" "+contact.collider?.name);
        Require(!line.Finished && line.Products.Place(seat,raw[index]),"成品上架失败");
        Require(line.Products.Seats[seat].Occupant==raw[index] && !raw[index].CanPickUp &&
            line.Products.Records.Count==index+1 && !line.Products.Place(seat,raw[index]),"成品交付回读失败");
        tray.SetHeld(true);
        Require(!bench.Occupant,"空托盘未释放人工装夹台");
        tray.transform.position=new Vector3(6+(index%trays.Length)*1.3f,.4f,-7.5f);
        tray.SetHeld(false);
        if(index+1==raw.Length && line.SupplyDue>0)
        {
            int added=line.Refill();
            var supplies=UnityEngine.Object.FindObjectsByType<FactoryCarryable>(FindObjectsSortMode.None)
                .Where(x=>x.isActiveAndEnabled && x.gameObject.scene==line.gameObject.scene &&
                    x.Kind==FactoryCarryable.ItemKind.RawMaterial && !tracked.Contains(x))
                .OrderBy(x=>x.ItemId,StringComparer.Ordinal).ToArray();
            Require(added>0 && supplies.Length==added,"补料回读不一致");
            tracked=tracked.Concat(supplies).ToArray();
            raw=raw.Concat(supplies).ToArray();
            materialScales=materialScales.Concat(supplies.Select(x=>x.transform.lossyScale)).ToArray();
        }
        if(++index<raw.Length){stage=0;return;}
        VerifyLedger();
        Require(transportChecks>0,"未观测到在途工件随托盘移动");
        Require(line.Finished && line.CompletionError()==null,line.CompletionError()??"订单数量未对账");
        Require(line.Commands.PendingCount==0 && line.Commands.FailedCount==0,"命令存在未回读或执行失败");
        Require(line.Handling.clamps==line.Target && line.Handling.unclamps==line.Target &&
            line.Handling.trips==3*line.Target+1 && line.Handling.returned==1 &&
            line.Handling.cartWait<=line.Simulation.Now,"装卸次数、转运趟数或等待时间与实物流转不符");
        Require(machines.Sum(m=>m.CompletedCount)==line.Target && machines.All(m=>m.StartedCount==m.CompletedCount && m.CompletedCount>0),"机床独立加工计数与订单不一致");
        if(SessionState.GetBool(Faults,false))Require(correct>0 && wrong>0,"没有验证故障联锁与恢复");
        Finish(null);
    }

    static void VerifyLedger()
    {
        var error=line.LedgerConsistencyError();
        Require(error==null,error);
        var rows=line.Simulation.Snapshot().ToDictionary(row=>row.id);
        foreach(var resource in resources)
        {
            Require(rows.TryGetValue(resource.Key,out var row) && row.hasPosition,"缺少资源位置："+resource.Key);
            float errorMetres=Vector3.Distance(new Vector3(row.x,row.y,row.z),resource.Value.position);
            peakPositionError=Mathf.Max(peakPositionError,errorMetres);
            Require(errorMetres<.001f,"资源位置滞后："+resource.Key);
        }
        foreach(var item in tracked)
        {
            Require(rows.TryGetValue(item.ItemId,out var row),"缺失物品："+item.ItemId);
            if(row.location.StartsWith("shipped/"))
            {
                Require(!item.gameObject.activeSelf && line.Products.Records.Any(r=>r.item==item.ItemId && r.dispatched),"发运状态不符");
                continue;
            }
            Require(row.hasPosition && !string.IsNullOrWhiteSpace(row.location),"缺少位置："+item.ItemId);
            var current=new Vector3(row.x,row.y,row.z);
            float distance=Vector3.Distance(current,item.transform.position);
            peakPositionError=Mathf.Max(peakPositionError,distance);
            Require(distance<.001f,"账本坐标滞后："+item.ItemId);
            if(!item.Cargo)continue;
            var load=rows[item.Cargo.ItemId];
            Require(load.carrier==row.id && load.location==item.LoadSocket.SlotId &&
                load.state==FactorySimulationKernel.LocationState.InPlace && load.worldState==row.worldState,"载荷未随承载物更新："+load.id);
            if(!item.groundOnly && load.worldState==FactorySimulationKernel.LocationState.InTransit &&
                Vector3.Distance(item.Cargo.transform.position,new Vector3(load.recordedX,load.recordedY,load.recordedZ))>.1f)
                transportChecks++;
        }
        ledgerChecks++;
        nextLedgerCheck=line.Simulation.Now+.5;
    }

    static void VerifyScale(Transform item,Vector3 original)
    {
        var s=item.lossyScale;
        for(int i=0;i<3;i++)peakScaleError=Mathf.Max(peakScaleError,Mathf.Abs(s[i]/original[i]-1));
        if(peakScaleError>.001f)throw new InvalidOperationException(item.name+" 尺寸漂移 "+s.ToString("F4"));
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
            slotsVerified=checkedSlots,productsDelivered=line && line.Products?line.Products.Records.Count:0,maximumScaleError=peakScaleError,
            trackedItems=tracked?.Length??0,ledgerSamples=ledgerChecks,movingWorkpieceSamples=transportChecks,
            inspectionAlerts=line && line.Inspection?line.Inspection.Detected:0,
            clamps=line?line.Handling.clamps:0,unclamps=line?line.Handling.unclamps:0,
            trips=line?line.Handling.trips:0,returns=line?line.Handling.returned:0,
            completedCommands=line?line.Commands.CompletedCount:0,pendingCommands=line?line.Commands.PendingCount:0,
            failedCommands=line?line.Commands.FailedCount:0,
            fullScans=line && line.Inspection?line.Inspection.FullScans:0,
            clampReadbackFailures=line && line.Inspection?line.Inspection.CommandFailures:0,
            ledgerRejectedWrites=line?line.Simulation.RejectedWrites:0,maximumLedgerPositionError=peakPositionError,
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
