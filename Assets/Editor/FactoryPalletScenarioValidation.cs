using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Executes scene commands through the same controllers in interactive and batch runs.
[InitializeOnLoad]
public static class FactoryPalletScenarioValidation
{
    const string Pending="EPIC.PalletScenario.Pending";
    const string ScenePath="Assets/Scenes/FactoryLayout.unity";
    static FactoryProductionLine line;
    static FactoryPalletTransfer transfer;
    static FactoryWarehouseTransfer warehouse;
    static FactoryCarryable tray,material,cart;
    static FactoryItemSocket infeed;
    static MachineOperationController machine;
    static double wallStart,simStart;
    static int stage;
    static bool processed,busy;

    [Serializable]
    public sealed class Report
    {
        public bool passed,processed,returned,sealedAtWarehouse;
        public int operation;
        public double simulatedSeconds;
        public string scene,error,runDirectory;
    }

    static FactoryPalletScenarioValidation() => EditorApplication.update+=Tick;

    [MenuItem("EPIC/验收仓储推车与整盘加工")]
    public static void Run()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("先退出 Play 模式");
        if(!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
        EditorSceneManager.OpenScene(ScenePath);
        SessionState.SetBool(Pending,true);
        EditorApplication.EnterPlaymode();
    }

    public static void RunBatch() => Run();

    static void Tick()
    {
        if(!SessionState.GetBool(Pending,false) || !EditorApplication.isPlaying || EditorApplication.isCompiling)return;
        try
        {
            EditorApplication.QueuePlayerLoopUpdate();
            if(!busy){Begin();return;}
            if(EditorApplication.timeSinceStartup-wallStart>180)throw new InvalidOperationException("流程等待超时："+transfer.Status);
            if(stage==0 && !warehouse.Busy && warehouse.StoredCount>0)
            {
                Require(warehouse.TryRequestOutbound(tray.ItemId,"Validation"),"指定托盘出库失败");
                stage=2;
            }
            if(stage==2 && cart.Cargo==tray)
            {
                Require(tray.IsLoadSealed && !material.CanPickUp,"出库后原料未保持封存");
                tray.SetHeld(true);
                var pose=infeed.Placement(tray);
                tray.transform.SetPositionAndRotation(pose.position+Vector3.up*.1f,pose.rotation);
                Require(transfer.TryDock(tray),"手放整盘未受理："+transfer.Status);
                stage=1;
            }
            if(stage!=1)return;
            processed|=machine.IsProcessing;
            if(transfer.HasControl)return;
            Require(processed && material.Operation==1,"工序未经过实际工作台加工");
            Require(infeed.Occupant==tray && infeed.AlignmentError(tray)==null,"原料位未回读同一托盘");
            Require(tray.Cargo==material && !material.CanPickUp,"装夹在流转中丢失或解锁");
            Finish(null);
        }
        catch(Exception failure){Finish(failure.Message);}
    }

    static void Begin()
    {
        line=UnityEngine.Object.FindFirstObjectByType<FactoryProductionLine>();
        if(!line || line.Log==null)return;
        transfer=UnityEngine.Object.FindFirstObjectByType<FactoryPalletTransfer>();
        warehouse=UnityEngine.Object.FindFirstObjectByType<FactoryWarehouseTransfer>();
        Require(transfer && warehouse,"场景未绑定整盘转运或仓储");
        var w=new SerializedObject(warehouse);
        var work=new SerializedObject(transfer);
        cart=(FactoryCarryable)w.FindProperty("cart").objectReferenceValue;
        var inbound=(Transform)w.FindProperty("inbound").objectReferenceValue;
        var dock=(Transform)w.FindProperty("cartDock").objectReferenceValue;
        infeed=((Transform)work.FindProperty("area1.rawSlot").objectReferenceValue).GetComponent<FactoryItemSocket>();
        machine=((FactoryMachineStation)work.FindProperty("arm1.station").objectReferenceValue).machine;
        var candidates=UnityEngine.Object.FindObjectsByType<FactoryCarryable>(FindObjectsSortMode.None)
            .OrderBy(item=>item.ItemId,StringComparer.Ordinal).ToArray();
        tray=candidates.FirstOrDefault(item=>item && !item.groundOnly && item.Kind==FactoryCarryable.ItemKind.Tray && item.LoadSocket);
        material=candidates.FirstOrDefault(item=>item && item.Kind==FactoryCarryable.ItemKind.RawMaterial);
        Require(tray && material && cart,"找不到托盘、原料或推车");
        if(Application.isBatchMode)foreach(var cam in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None))cam.enabled=false;
        Time.captureDeltaTime=.05f;
        WorkflowTiming.SetPlaybackSpeed(3f);
        material.SetHeld(true);
        Require(tray.LoadSocket.TryMount(material),"原料挂接未通过");
        tray.SetHeld(true);
        tray.transform.SetPositionAndRotation(inbound.position,inbound.rotation);
        cart.transform.SetPositionAndRotation(dock.position,dock.rotation);
        simStart=line.Simulation.Now;
        wallStart=EditorApplication.timeSinceStartup;
        Require(warehouse.TryDeposit(tray),"入库指令未受理");
        busy=true;
        processed=false;
        stage=0;
    }

    static void Require(bool condition,string error)
    {
        if(!condition)throw new InvalidOperationException(error);
    }

    static void Finish(string error)
    {
        SessionState.SetBool(Pending,false);
        string logPath=line && line.Log!=null?line.Log.DirectoryPath:"";
        if(line && line.Log!=null && !line.Log.Export())error=error??"运行日志未能导出";
        var report=new Report{passed=error==null,processed=processed,returned=infeed && infeed.Occupant==tray,
            sealedAtWarehouse=tray && tray.IsLoadSealed,operation=material?material.Operation:0,
            simulatedSeconds=line!=null?line.Simulation.Now-simStart:0,scene=ScenePath,error=error??"",runDirectory=logPath};
        Directory.CreateDirectory("ValidationReports");
        File.WriteAllText("ValidationReports/pallet-scenario-"+(Application.isBatchMode?"headless":"visual")+".json",JsonUtility.ToJson(report,true));
        busy=false;
        Time.captureDeltaTime=0;
        WorkflowTiming.SetPlaybackSpeed(1f);
        EditorApplication.isPlaying=false;
        if(Application.isBatchMode)EditorApplication.delayCall+=()=>EditorApplication.Exit(report.passed?0:1);
        else if(report.passed)Debug.Log("[EPIC pallet scenario] PASS");
        else Debug.LogError("[EPIC pallet scenario] "+error);
    }
}
