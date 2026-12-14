using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

[InitializeOnLoad]
public static class FactoryInspectionValidation
{
    const string Key="EPIC.Inspection.Validate";
    const string Path="ValidationReports/inspection.json";
    [Serializable] class Report
    {
        public bool passed,cartTransfer,missing,hold,restored,extra,misaligned,autoAligned,stalled,clampRejected,heartbeatStopped;
        public double detectionSeconds;
        public bool readbackTimeout,lateReceiptIgnored,channelDegraded,dispatchBlocked,synchronized,pausePreserved;
        public int alerts;
        public string runDirectory,error;
    }

    static FactoryProductionLine line;
    static FactoryInspection audit;
    static FactoryCarryable tray,spare,part,cart;
    static FactoryItemSocket input,bench;
    static FactoryPalletTransfer work;
    static FactoryMachineStation machine;
    static FactoryDispatch.Job job;
    static int stage,frameRate;
    static bool background;
    static double movedAt,start,settledAt;
    static Pose sparePose;
    static Report report;
    static FactoryCommandChannel.Receipt lost;

    static FactoryInspectionValidation()=>EditorApplication.update+=Tick;

    [MenuItem("EPIC/独立巡检/一键验收（进入 Play）")]
    public static void Start()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)return;
        if(UnityEngine.SceneManagement.SceneManager.GetActiveScene().path!="Assets/Scenes/FactoryLayout.unity")
        {Debug.LogWarning("请先打开 FactoryLayout 场景");return;}
        SessionState.SetBool(Key,true);
        EditorApplication.EnterPlaymode();
    }

    static void Tick()
    {
        if(!SessionState.GetBool(Key,false) || !Application.isPlaying || EditorApplication.isCompiling)return;
        EditorApplication.QueuePlayerLoopUpdate();
        if(report!=null)return;
        line=Object.FindAnyObjectByType<FactoryProductionLine>();
        if(!line || line.Log==null)return;
        background=Application.runInBackground;
        frameRate=Application.targetFrameRate;
        Application.runInBackground=true;
        Application.targetFrameRate=100;
        WorkflowTiming.ValidationStep=.04f;
        WorkflowTiming.SetPlaybackSpeed(2);
        report=new Report{runDirectory=line.Log.DirectoryPath};
        stage=0;
        settledAt=-1;
        start=EditorApplication.timeSinceStartup;
        line.FrameCompleted+=Advance;
    }

    static void Require(bool ok,string msg){if(!ok)throw new InvalidOperationException(msg);}
    static void Place(FactoryCarryable item,Pose pose)=>item.transform.SetPositionAndRotation(pose.position,pose.rotation);
    static bool Has(string kind,string slot)=>audit.Findings.Any(x=>x.kind==kind && x.slot==slot);

    static void Advance()
    {
        try
        {
            Require(EditorApplication.timeSinceStartup-start<100,"验收超时");
            if(stage!=7)Require(!line.Failed,line.Task);
            switch(stage)
            {
                case 0:
                    audit=line.Inspection;
                    work=Object.FindAnyObjectByType<FactoryPalletTransfer>();
                    bench=Object.FindAnyObjectByType<FactoryFixtureBench>().TraySocket;
                    input=Object.FindObjectsByType<FactoryItemSocket>().Single(s=>s.SlotId=="U1-IN");
                    var items=Object.FindObjectsByType<FactoryCarryable>().OrderBy(i=>i.ItemId,StringComparer.Ordinal).ToArray();
                    var trays=items.Where(t=>!t.groundOnly && t.Kind==FactoryCarryable.ItemKind.Tray && t.LoadSocket).ToArray();
                    tray=trays[0];spare=trays[1];
                    sparePose=new Pose(spare.transform.position,spare.transform.rotation);
                    part=items.First(t=>t.Kind==FactoryCarryable.ItemKind.RawMaterial);
                    cart=items.First(t=>t.groundOnly && t.LoadSocket);
                    machine=line.AllStations.First(station=>work.AreaOf(station)==1);
                    Require(line.SetFaultExercise(false) && line.StartOrder("InspectionTest"),line.LastCommandMessage);
                    tray.SetHeld(true);
                    Require(bench.TryMount(tray),"装夹台挂接失败");
                    part.SetHeld(true);
                    Require(tray.LoadSocket.TryMount(part),"工件装夹失败");
                    job=line.Dispatch.Find(part);
                    Require(line.Dispatch.Assign(job,machine),"派工失败");
                    tray.SetHeld(true);
                    Require(cart.LoadSocket.TryMount(tray),"装车失败");
                    var dock=(Transform)new SerializedObject(work).FindProperty("area1.dock").objectReferenceValue;
                    cart.SetHeld(true);
                    cart.transform.SetPositionAndRotation(dock.position,dock.rotation);
                    Require(work.SetStepMode(true) && work.TryDock(cart),"推车对接失败 "+work.Status);
                    break;
                case 1:
                    if(input.Occupant!=tray || cart.IsTransferLocked)return;
                    // Let all handoff notifications drain so detection cannot
                    // accidentally rely on a pending dirty-slot notification.
                    if(settledAt<0)settledAt=line.Simulation.Now;
                    if(line.Simulation.Now-settledAt<1.1)return;
                    Require(audit.Detected==0 && !cart.Cargo && tray.Cargo==part,"正常转运出现误报或绑定异常");
                    report.cartTransfer=true;
                    // Deliberately bypass every business API and do not request a scan.
                    movedAt=line.Simulation.Now;
                    tray.transform.position+=Vector3.down*.5f;
                    break;
                case 2:
                    if(!Has("缺失",input.SlotId))
                    {Require(line.Simulation.Now-movedAt<1.2,"未在一秒内发现平台托盘推落");return;}
                    var finding=audit.Findings.First(x=>x.kind=="缺失" && x.slot==input.SlotId);
                    report.detectionSeconds=finding.since-movedAt;
                    Require(report.detectionSeconds<=1 && finding.item==tray.ItemId && finding.workpiece==part.ItemId,"检测延迟或工件链错误");
                    report.missing=true;
                    Require(job.Suspended && !job.Editable && job.State=="巡检挂起","未挂起工单");
                    report.hold=true;
                    Place(tray,input.Placement(tray));
                    audit.ScanNow();
                    Require(audit.Count==0 && !job.Suspended,"复位后未解除挂起");
                    report.restored=true;
                    Place(spare,bench.Placement(spare));
                    audit.ScanNow();
                    Require(Has("多出",bench.SlotId),"未发现多出");
                    report.extra=true;
                    Place(spare,sparePose);
                    tray.transform.position+=Vector3.right*.06f;
                    audit.ScanNow();
                    Require(Has("错位",input.SlotId),"未发现错位");
                    report.misaligned=true;
                    Place(tray,input.Placement(tray));
                    tray.transform.position+=Vector3.right*(input.PositionTolerance*1.5f);
                    audit.ScanNow();
                    Require(audit.Corrected==1 && input.AlignmentError(tray)==null && audit.Count==0,"自动复位未生效");
                    report.autoAligned=true;
                    audit.transitLimit=2;
                    spare.SetHeld(true);
                    break;
                case 3:
                    if(!Has("滞留","在途"))return;
                    report.stalled=true;
                    spare.transform.position=new Vector3(8,1,-5);
                    spare.SetHeld(false);
                    audit.transitLimit=120;
                    audit.ScanNow();
                    Require(audit.Count==0,"在途结束仍有偏差");
                    machine.clampBlocked=true;
                    work.SetStepMode(false);
                    break;
                case 4:
                    if(work.HasControl)return;
                    Require(audit.CommandFailures==1 && !machine.PalletClamped && machine.CompletedCount==0 &&
                        part.Operation==0 && !job.Finished && !job.Station && input.Occupant==tray,"夹紧失败未拒绝或未正确退盘");
                    report.clampRejected=true;
                    report.alerts=audit.Detected;
                    Require(report.alerts==4 && audit.Count==0,"出现额外偏差");
                    Require(line.Commands.Failures.Any(r=>r.Command=="MachineClamp" && !r.Succeeded),"缺少夹紧失败回执");
                    lost=line.Commands.Submit("NoReadback","InspectionTest","Test",timeout:.2);
                    Require(lost.Accepted && !lost.Finished && !lost.Succeeded,"受理时提前标记成功");
                    break;
                case 5:
                    if(!lost.Finished)return;
                    Require(!lost.Succeeded && lost.Reason.Contains("超时"),"回读超时仍成功");
                    report.readbackTimeout=true;
                    Require(!line.Commands.Complete(lost,null) && !lost.Succeeded,"迟到回执覆盖失败状态");
                    report.lateReceiptIgnored=true;
                    line.Commands.Acknowledge(lost,"InspectionTest");
                    Require(lost.Acknowledged && !lost.Succeeded,"已读确认修改了处置结果");
                    line.DeviceLink.enabled=false;
                    break;
                case 6:
                    var link=line.DeviceLink;
                    if(link.Ready)return;
                    Require(line.Paused && Time.timeScale==0 && !line.Failed,"设备心跳丢失未降级");
                    report.channelDegraded=true;
                    int count=line.Target;
                    machine.SetUnavailable(true);
                    Require(!machine.Unavailable && !line.Dispatch.Assign(job,machine) && !job.Station &&
                        line.Dispatch.Add(1,false)==null && count==line.Target && !line.SetPaused(false) &&
                        !line.StepSimulation("InspectionTest") && !line.Commands.Submit("Test","InspectionTest","Test").Accepted,
                        "断线期间仍可下发指令");
                    report.dispatchBlocked=true;
                    link.enabled=true;
                    Require(!link.Ready && link.Reconnect() && link.Ready && !line.Paused &&
                        link.Latest.criticalAt==line.Simulation.Now && link.Latest.ordinaryAt==line.Simulation.Now &&
                        link.Latest.machines.Length==7 && link.Latest.slots==12 && link.SyncCount==1 &&
                        line.Dispatch.Assign(job,machine),"全量同步或恢复派工失败");
                    report.synchronized=true;
                    Require(line.SetPaused(true),"暂停失败");
                    link.Disconnect();
                    Require(link.Reconnect() && line.Paused && Time.timeScale==0 && line.SetPaused(false),"重连丢失先前暂停状态");
                    report.pausePreserved=true;
                    audit.enabled=false;
                    break;
                case 7:
                    if(!line.Failed)return;
                    Require(line.Task.Contains("巡检心跳") && !line.Running && Time.timeScale==0,"未按心跳故障停线");
                    report.heartbeatStopped=true;
                    Finish(null);
                    return;
            }
            stage++;
        }
        catch(Exception ex){Finish("step "+stage+" "+ex.Message);}
    }

    static void Finish(string error)
    {
        line.FrameCompleted-=Advance;
        SessionState.SetBool(Key,false);
        report.error=error??"";
        report.passed=error==null;
        Directory.CreateDirectory("ValidationReports");
        File.WriteAllText(Path,JsonUtility.ToJson(report,true));
        Debug.Log("[巡检验收] "+(error??"通过，末尾心跳停线为预期测试")+"  "+Path);
        Application.runInBackground=background;
        Application.targetFrameRate=frameRate;
        WorkflowTiming.ValidationStep=0;
        WorkflowTiming.SetPlaybackSpeed(1);
        report=null;
        EditorApplication.isPlaying=false;
    }
}
