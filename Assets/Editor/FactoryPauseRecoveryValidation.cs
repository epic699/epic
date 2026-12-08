using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Exercise real coroutine boundaries; ordinary mid-motion pause does not cover these cases.
[InitializeOnLoad] public static class FactoryPauseRecoveryValidation
{
    const string Key="EPIC.PauseRecoveryValidation";
    [Serializable] sealed class Status{public bool passed;}
    [Serializable] sealed class Report
    {
        public bool passed,doorRecoveryPaused,machiningBoundaryPaused,safetyStopFrozen,tracePassed,orderRegressionPassed;
        public string validatedUtc,error;
        public List<string> checks=new List<string>();
    }
    static Report report;
    static FactoryProductionLine line;
    static FactoryMachineStation station;
    static FactoryWorkpiece part;
    static double started,after;
    static int phase,stoppedEvents,created,delivered;
    static bool doorOpen,doorMoving,processing;
    static string stoppedTrace;
    static Transform[] transforms;
    static Vector3[] positions;
    static Quaternion[] rotations;
    static FactoryPauseRecoveryValidation(){EditorApplication.update+=Tick;}
    static void Require(bool condition,string message){if(!condition)throw new Exception(message);}
    static void Capture()
    {
        transforms=line.mover.robot.GetComponentsInChildren<Transform>(true).Concat(line.stations.SelectMany(s=>new[]{s.machine.door,s.machine.carriage,s.machine.toolHead,s.spindle})).Append(line.mover.carriage).Where(t=>t).Distinct().ToArray();
        positions=transforms.Select(t=>t.position).ToArray();rotations=transforms.Select(t=>t.rotation).ToArray();
        doorOpen=station.machine.DoorIsOpen;doorMoving=station.machine.DoorIsMoving;processing=station.machine.IsProcessing;
    }
    static bool Frozen()=>transforms.Select((t,i)=>Vector3.Distance(t.position,positions[i])<.00001f && Quaternion.Angle(t.rotation,rotations[i])<.01f).All(v=>v);
    static string Trace()=>string.Join("\n",line.Log.Events.Where(e=>!string.IsNullOrEmpty(e.partState)).Select(e=>JsonUtility.ToJson(e)));
    [MenuItem("EPIC/验证暂停与故障恢复边界")]
    public static void Run()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode)return;
        report=new Report{validatedUtc=DateTime.UtcNow.ToString("o")};started=EditorApplication.timeSinceStartup;phase=0;line=null;
        EditorSceneManager.OpenScene("Assets/Scenes/FactoryLayout.unity");SessionState.SetBool(Key,true);EditorApplication.isPlaying=true;
    }
    public static void RunBatch(){SessionState.SetBool(Key+".Batch",true);Run();}
    static void Tick()
    {
        if(!SessionState.GetBool(Key,false))return;
        try
        {
            if(EditorApplication.timeSinceStartup-started>1800)throw new Exception("Pause recovery validation timed out.");
            if(phase==0 && EditorApplication.isPlaying)
            {
                line=UnityEngine.Object.FindFirstObjectByType<FactoryProductionLine>();if(!line || line.Log==null)return;
                line.SetFaultExercise(true,"Validation");line.SetSpeed(3,"Validation");WorkflowTiming.ValidationStep=.04f;
                Require(line.StartOrder("Validation"),"Initial start rejected.");phase=1;
            }
            else if(phase==1)
            {
                var alarm=line.faults.alarms.FirstOrDefault(a=>a.active);if(alarm==null)return;
                if(alarm.kind!=FactoryFaultKind.DoorSensor){line.ResolveAlarm(alarm,0,"Validation");return;}
                station=line.stations.First(s=>s.id==alarm.station);part=station.Part;
                Require(line.SetPaused(true,"Validation"),"Door pause rejected.");Capture();
                Require(!line.ResolveAlarm(alarm,1,"Validation") && alarm.active,"Wrong door response cleared interlock.");
                Require(line.ResolveAlarm(alarm,0,"Validation") && !alarm.active,"Correct door response rejected.");
                after=EditorApplication.timeSinceStartup+.3;phase=2;
            }
            else if(phase==2 && EditorApplication.timeSinceStartup>=after)
            {
                report.doorRecoveryPaused=Frozen() && station.machine.DoorIsOpen==doorOpen && station.machine.DoorIsMoving==doorMoving && station.machine.IsProcessing==processing && station.State==FactoryStationState.Loading && part.State==FactoryPartState.Loaded && !station.HasFault;
                report.doorRecoveryPaused&=UnityEngine.Object.FindFirstObjectByType<FactoryMachinePanel>().Status(station)=="暂停上料";
                report.checks.Add("Door alarm acknowledged during pause: no next machine action, no stale Fault state");
                Require(line.SetPaused(false,"Validation"),"Door resume rejected.");phase=3;
            }
            else if(phase==3)
            {
                var boundary=line.stations.FirstOrDefault(s=>s.State==FactoryStationState.Processing && s.progress==1 && s.Part && !s.Part.HasFinishedVisual);
                if(!boundary)return;station=boundary;part=station.Part;Require(line.SetPaused(true,"Validation"),"Machining boundary pause rejected.");Capture();stoppedTrace=Trace();
                after=EditorApplication.timeSinceStartup+.3;phase=4;
            }
            else if(phase==4 && EditorApplication.timeSinceStartup>=after)
            {
                report.machiningBoundaryPaused=Frozen() && !part.HasFinishedVisual && part.blank.activeInHierarchy && part.State==FactoryPartState.Machining && station.State==FactoryStationState.Processing && station.machine.IsProcessing && stoppedTrace==Trace();
                report.machiningBoundaryPaused&=UnityEngine.Object.FindFirstObjectByType<FactoryMachinePanel>().Status(station)=="暂停加工";
                report.checks.Add("Pause at final machining tick keeps raw visual, machine state and material journal frozen");
                Require(line.SetPaused(false,"Validation"),"Machining resume rejected.");phase=5;
            }
            else if(phase==5)
            {
                var boundary=line.stations.FirstOrDefault(s=>s.State==FactoryStationState.Processing && s.progress==1 && s.Part && s.Part!=part && !s.Part.HasFinishedVisual);
                if(!boundary)return;station=boundary;part=station.Part;
                line.Halt("验证：加工完成边界停止");Capture();stoppedEvents=line.Log.Events.Count;created=line.CreatedCount;delivered=line.DeliveredCount;stoppedTrace=Trace();
                after=EditorApplication.timeSinceStartup+.3;phase=6;
            }
            else if(phase==6 && EditorApplication.timeSinceStartup>=after)
            {
                report.safetyStopFrozen=Frozen() && !part.HasFinishedVisual && part.State==FactoryPartState.Machining && station.machine.IsProcessing && line.CreatedCount==created && line.DeliveredCount==delivered && line.Log.Events.Count==stoppedEvents && stoppedTrace==Trace();
                report.safetyStopFrozen&=UnityEngine.Object.FindFirstObjectByType<FactoryMachinePanel>().Status(station)=="已停止";
                int stops=line.Log.Events.Count(e=>e.eventType=="SafetyStop");line.Halt("验证：重复停止请求");
                report.safetyStopFrozen&=stops==1 && line.Log.Events.Count(e=>e.eventType=="SafetyStop")==1 && line.Task.Contains("加工完成边界停止");
                Require(!line.SetPaused(false,"Validation") && !line.StartOrder("Validation"),"Stopped order resumed directly.");
                report.checks.Add("Safety stop cancels production coroutines; no visual, pose, count or trace change; repeated stop preserves first cause");
                report.tracePassed=FactoryPartTraceValidation.Check(line).passed;
                Require(report.doorRecoveryPaused && report.machiningBoundaryPaused && report.safetyStopFrozen && report.tracePassed,"A pause / stop boundary advanced or retained stale fault state.");
                EditorApplication.isPlaying=false;phase=7;
            }
            else if(phase==7 && !EditorApplication.isPlayingOrWillChangePlaymode)
            {
                string file="ValidationReports/state-audit-validation.json";if(File.Exists(file))File.Delete(file);
                FactoryStateAuditValidation.Run();phase=8;
            }
            else if(phase==8 && File.Exists("ValidationReports/state-audit-validation.json"))
            {
                report.orderRegressionPassed=JsonUtility.FromJson<Status>(File.ReadAllText("ValidationReports/state-audit-validation.json")).passed;
                Require(report.orderRegressionPassed,"State / normal / fault / model / trace order regression failed.");Finish(null);
            }
        }
        catch(Exception error){Finish(error.ToString());}
    }
    static void Finish(string error)
    {
        SessionState.SetBool(Key,false);report=report??new Report();report.passed=error==null;report.error=error??"";
        Directory.CreateDirectory("ValidationReports");File.WriteAllText("ValidationReports/pause-recovery-validation.json",JsonUtility.ToJson(report,true));Debug.Log("[Pause recovery] "+(report.passed?"PASS":"FAIL")+" "+report.error);
        if(SessionState.GetBool(Key+".Batch",false)){SessionState.SetBool(Key+".Batch",false);EditorApplication.Exit(report.passed?0:2);}
    }
}
