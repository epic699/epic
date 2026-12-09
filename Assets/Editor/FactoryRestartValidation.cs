using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad] public static class FactoryRestartValidation
{
    const string Key="EPIC.RestartValidation";
    static readonly string[] Modes={"Idle","Running","Paused","SafetyStopped","Finished"};
    [Serializable] sealed class RunEvidence{public string mode,previousRunId,newRunId;public int created,delivered;public bool passed;}
    [Serializable] sealed class Report
    {
        public bool passed;public int refusedWithoutReload;public string validatedUtc,error;
        public List<RunEvidence> runs=new List<RunEvidence>();
    }
    static Report report;
    static FactoryProductionLine line;
    static FactoryAlarm previousAlarm;
    static int round,phase;
    static FactoryProductionLine previousLine;
    static string oldRun,oldDirectory,pinned;
    static double started;
    static FactoryRestartValidation(){EditorApplication.update+=Tick;}
    static void Require(bool condition,string message){if(!condition)throw new Exception(message);}
    static FactoryRunLog.RunContext Metadata(string directory)=>JsonUtility.FromJson<FactoryRunLog.RunContext>(File.ReadAllText(Path.Combine(directory,"metadata.json")));
    [MenuItem("EPIC/验证订单重新开始与记录关联")]
    public static void Run()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode)return;
        report=new Report{validatedUtc=DateTime.UtcNow.ToString("o")};round=phase=0;line=null;started=EditorApplication.timeSinceStartup;
        EditorSceneManager.OpenScene("Assets/Scenes/FactoryLayout.unity");SessionState.SetBool(Key,true);EditorApplication.isPlaying=true;
    }
    public static void RunBatch(){SessionState.SetBool(Key+".Batch",true);Run();}
    static void Prepare()
    {
        previousAlarm=null;string mode=Modes[round];Require(line.SetSpeed(3,"RestartValidation"),"Could not select speed.");
        if(mode!="Idle")
        {
            Require(line.SetFaultExercise(mode=="Paused","RestartValidation"),"Could not set fault mode.");
            if(mode=="Finished"){line.Target=1;line.GetComponent<FactoryClearance>().enabled=true;WorkflowTiming.ValidationStep=.04f;}
            Require(line.StartOrder("RestartValidation"),"Could not prepare "+mode);
            if(mode=="Paused")
            {
                Require(line.SetPaused(true,"RestartValidation"),"Could not pause.");
                for(int serial=1;serial<=12 && previousAlarm==null;serial++)previousAlarm=line.faults.Trigger(FactoryFaultKind.DoorSensor,serial,0);
                Require(previousAlarm!=null && previousAlarm.active,"Could not prepare stale alarm reference.");
            }
            if(mode=="SafetyStopped"){line.ToggleRobotFault("RestartValidation");line.Halt("验证：保留停止现场后重新开始");}
        }
        if(mode=="Finished"){phase=1;return;}
        RequestRestart();
    }
    static void RequestRestart()
    {
        string mode=Modes[round];Require(line.Status==mode,"Unexpected prepared state: "+line.Status+" / "+mode);
        Require(line.Log.Export(),"Could not checkpoint previous run.");
        previousLine=line;oldRun=line.Log.RunId;oldDirectory=line.Log.DirectoryPath;pinned=JsonUtility.ToJson(Metadata(oldDirectory));
        if(mode=="Running" || mode=="Paused" || mode=="SafetyStopped")
        {
            int created=line.CreatedCount,delivered=line.DeliveredCount;float scale=Time.timeScale;string task=line.Task;
            byte[] snapshot=File.ReadAllBytes(Path.Combine(oldDirectory,"snapshot.json"));
            using(var locked=new FileStream(Path.Combine(oldDirectory,"snapshot.json"),FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                Require(!line.Restart("BlockedRestart:"+mode),"Restart accepted despite failed checkpoint.");
                Require(object.ReferenceEquals(UnityEngine.Object.FindFirstObjectByType<FactoryProductionLine>(),previousLine) && line.Status==mode && line.CreatedCount==created && line.DeliveredCount==delivered && Time.timeScale==scale && line.Task==task,"Failed restart changed the scene or production state.");
                Require(line.HasLogError && !line.LastCommandAccepted && snapshot.SequenceEqual(File.ReadAllBytes(Path.Combine(oldDirectory,"snapshot.json"))),"Failed restart hid the error or changed the prior snapshot.");
                report.refusedWithoutReload++;
            }
            Require(line.Log.Export() && !line.HasLogError,"Checkpoint retry did not clear the warning.");
        }
        Require(line.Restart("RestartValidation:"+mode),"Saved restart rejected.");phase=2;
    }
    static void CheckNewRun(FactoryProductionLine current)
    {
        string mode=Modes[round];
        Require(current.Status=="Idle" && !current.Running && !current.Paused && !current.Finished && !current.Failed && Time.timeScale==1,"Restart did not return to clean idle.");
        Require(current.Target==12 && current.CreatedCount==0 && current.DeliveredCount==0 && current.parts.Count==0 && current.StockRemaining==12 && current.PlacedOutput==0 && !current.mover.Held && !current.mover.robot.IsDamaged && !current.faults.AnyActive && current.faults.alarms.Count==0,"Stock, parts, robot or alarms leaked between runs.");
        Require(current.stations.All(s=>s.State==FactoryStationState.Idle && !s.Part && s.StartedCount==0 && s.CompletedCount==0 && s.progress==0 && s.ArmClear && !s.machine.DoorIsOpen && !s.machine.DoorIsMoving && !s.machine.IsProcessing),"Machine state leaked between runs.");
        var metadata=Metadata(current.Log.DirectoryPath);
        Require(current.Log.RunId!=oldRun && metadata.previousRunId==oldRun && metadata.restartSource=="RestartValidation:"+mode && !metadata.orderStarted && metadata.orderConfiguration.target==0 && metadata.sceneConfiguration.target==12 && metadata.sceneConfiguration.playbackSpeed==3,"New run identity, parent link, source or configuration is wrong.");
        Require(current.Log.Events.Count(e=>e.eventType=="RestartCompleted" && e.source==metadata.restartSource)==1 && current.Log.Events.All(e=>e.runId==current.Log.RunId),"New journal lacks a unique restart completion event.");
        var oldSnapshot=JsonUtility.FromJson<FactoryRunLog.Snapshot>(File.ReadAllText(Path.Combine(oldDirectory,"snapshot.json")));
        var oldEntries=File.ReadAllLines(Path.Combine(oldDirectory,"events.jsonl")).Select(row=>JsonUtility.FromJson<FactoryRunLog.Entry>(row)).ToArray();
        Require(oldSnapshot.runId==oldRun && oldSnapshot.state==mode && JsonUtility.ToJson(oldSnapshot.context)==pinned && JsonUtility.ToJson(Metadata(oldDirectory))==pinned && oldEntries.Select(JsonUtility.ToJson).SequenceEqual(oldSnapshot.events.Select(JsonUtility.ToJson)) && oldEntries.Last(e=>e.eventType=="Restart").accepted,"Previous checkpoint was lost or its pinned context changed.");
        if(previousAlarm!=null)Require(!current.ResolveAlarm(previousAlarm,0,"StalePreviousRun") && previousAlarm.active && !current.faults.AnyActive,"Previous run alarm could affect the new scene.");
        Require(current.StateConsistencyError()==null && current.Log.Export(),"Fresh run does not reconcile or export.");
        report.runs.Add(new RunEvidence{mode=mode,previousRunId=oldRun,newRunId=current.Log.RunId,created=oldSnapshot.created,delivered=oldSnapshot.delivered,passed=true});
        line=current;round++;phase=0;if(round==Modes.Length)Finish(null);
    }
    static void Tick()
    {
        if(!SessionState.GetBool(Key,false) || !EditorApplication.isPlaying)return;
        try
        {
            if(EditorApplication.timeSinceStartup-started>300)throw new Exception("Restart validation timed out.");
            if(phase==0){line=UnityEngine.Object.FindFirstObjectByType<FactoryProductionLine>();if(line && line.Log!=null)Prepare();}
            else if(phase==1)
            {
                Require(!line.Failed,"Completion run stopped: "+line.Task);
                if(!line.Finished)return;
                Require(line.CreatedCount==1 && line.DeliveredCount==1 && line.CompletionError()==null && line.GetComponent<FactoryClearance>().Contacts.Count==0,"The one-part completion fixture did not finish cleanly.");RequestRestart();
            }
            else if(phase==2)
            {
                var current=UnityEngine.Object.FindFirstObjectByType<FactoryProductionLine>();
                if(current && current.Log!=null && !object.ReferenceEquals(current,previousLine))CheckNewRun(current);
            }
        }
        catch(Exception error){Finish(error.ToString());}
    }
    static void Finish(string error)
    {
        SessionState.SetBool(Key,false);WorkflowTiming.ValidationStep=0;report=report??new Report();report.passed=error==null;report.error=error??"";
        Directory.CreateDirectory("ValidationReports");File.WriteAllText("ValidationReports/restart-validation.json",JsonUtility.ToJson(report,true));Debug.Log("[Restart validation] "+(report.passed?"PASS":"FAIL")+" "+report.error);
        if(SessionState.GetBool(Key+".Batch",false)){SessionState.SetBool(Key+".Batch",false);EditorApplication.Exit(report.passed?0:2);}
    }
}
