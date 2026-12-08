using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Mutations are restored within one editor callback; only the safety-stop case persists.
[InitializeOnLoad] public static class FactoryStateAuditValidation
{
    const string Key="EPIC.StateAuditValidation";
    [Serializable] sealed class Status{public bool passed;}
    [Serializable] sealed class Report
    {
        public bool passed,loadedObserved,heldObserved,processingObserved,unloadingHandoffObserved,pendingOutputObserved;
        public bool automaticStop,stoppedMotionFrozen,normalOrderPassed,faultOrderPassed;
        public int samples;
        public string validatedUtc,error;
        public List<string> checks=new List<string>();
    }
    static Report report;
    static double started,stopAt;
    static FactoryProductionLine line;
    static Transform[] frozen;
    static Vector3[] positions;
    static Quaternion[] rotations;
    static bool loadedTested,processingTested;
    static FactoryStateAuditValidation(){EditorApplication.update+=Tick;}
    static void Require(bool condition,string message){if(!condition)throw new Exception(message);}
    static void Good(){Require(line.StateConsistencyError()==null,"Unexpected inconsistency: "+line.StateConsistencyError());}
    static void Bad(string name,Action mutate,Action restore)
    {
        Good();
        try{mutate();Require(line.StateConsistencyError()!=null,"Missed inconsistency: "+name);}
        finally{restore();}
        Good();report.checks.Add(name);
    }
    static bool Passed(string file)=>File.Exists("ValidationReports/"+file) && JsonUtility.FromJson<Status>(File.ReadAllText("ValidationReports/"+file)).passed;
    static void RemoveReport(string file){string path="ValidationReports/"+file;if(File.Exists(path))File.Delete(path);}
    [MenuItem("EPIC/验证运行状态一致性")]
    public static void Run()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode)return;
        report=new Report{validatedUtc=DateTime.UtcNow.ToString("o")};started=EditorApplication.timeSinceStartup;line=null;stopAt=0;loadedTested=processingTested=false;
        EditorSceneManager.OpenScene("Assets/Scenes/FactoryLayout.unity");SessionState.SetInt(Key,1);EditorApplication.isPlaying=true;
    }
    public static void RunBatch(){SessionState.SetBool(Key+".Batch",true);Run();}
    static void CheckStartup()
    {
        Require(FactoryStartupValidation.Check(line).passed,"Startup configuration validation failed.");
        Good();int created=line.CreatedCount;
        try{line.CreatedCount=1;Require(!line.StartOrder("Validation"),"Inconsistent startup was accepted.");}
        finally{line.CreatedCount=created;}
        var stock=line.StockVisuals[0];
        try{stock.SetActive(false);Require(!line.StartOrder("Validation"),"Invisible stock was accepted.");}
        finally{stock.SetActive(true);}
        var metadata=JsonUtility.FromJson<FactoryRunLog.RunContext>(File.ReadAllText(Path.Combine(line.Log.DirectoryPath,"metadata.json")));
        Require(!metadata.orderStarted && !line.Running && !line.Failed && line.CreatedCount==0 && line.StockRemaining==12,"Rejected startup changed the order or stock.");
        report.checks.Add("Invalid startup rejects without reserving stock or capturing an accepted order");Good();
        line.SetFaultExercise(false,"Validation");line.SetSpeed(3,"Validation");WorkflowTiming.ValidationStep=.04f;
        Require(line.StartOrder("Validation"),"Valid startup rejected: "+line.LastCommandMessage);
    }
    static void InjectStop()
    {
        var held=line.mover.Held;var parent=held.transform.parent;var state=held.State;
        Bad("Held state must match gripper reference",()=>line.mover.Held=null,()=>line.mover.Held=held);
        Bad("Held part must be attached to gripper",()=>held.transform.SetParent(line.partsRoot,true),()=>held.transform.SetParent(parent,true));
        Bad("Gripper reference must match Held state",()=>held.State=FactoryPartState.Supply,()=>held.State=state);
        Require(line.SetPaused(true,"Validation"),"Pause rejected.");Good();
        line.DeliveredCount=1; // Leave the contradiction in the live scene for LateUpdate.
        stopAt=EditorApplication.timeSinceStartup;
    }
    static void CheckStopped()
    {
        Require(line.Failed && !line.Running && Time.timeScale==0,"Automatic audit did not stop the order.");
        Require(line.DeliveredCount==1 && line.parts.Count==line.CreatedCount && line.mover.Held,"Stop silently corrected the scene.");
        Require(line.Log.Events.Count(e=>e.eventType=="SafetyStop")==1 && line.Task.Contains("运行状态核验失败"),"Safety-stop evidence is missing or duplicated.");
        var snapshot=JsonUtility.FromJson<FactoryRunLog.Snapshot>(File.ReadAllText(Path.Combine(line.Log.DirectoryPath,"snapshot.json")));
        Require(snapshot.state=="SafetyStopped" && snapshot.consistencyError==line.StateConsistencyError() && snapshot.heldPart==line.mover.Held.Id,"Stopped snapshot omitted the cause or gripper ownership.");
        Require(snapshot.stations.Length==6 && snapshot.stations.Select((s,i)=>s.doorOpen==line.stations[i].machine.DoorIsOpen && s.doorMoving==line.stations[i].machine.DoorIsMoving && s.processing==line.stations[i].machine.IsProcessing && s.armClear==line.stations[i].ArmClear).All(v=>v),"Device interlocks were not exported.");
        Require(!line.SetPaused(false,"Validation") && !line.StartOrder("Validation"),"Stopped order could be resumed directly.");
        Require(FactoryPartTraceValidation.Check(line).passed,"Stopped workpiece trace validation failed.");
        frozen=line.mover.robot.GetComponentsInChildren<Transform>(true).Concat(line.stations.SelectMany(s=>new[]{s.machine.door,s.machine.carriage,s.machine.toolHead,s.spindle})).Append(line.mover.carriage).Where(t=>t).Distinct().ToArray();
        positions=frozen.Select(t=>t.position).ToArray();rotations=frozen.Select(t=>t.rotation).ToArray();stopAt=EditorApplication.timeSinceStartup;
        report.automaticStop=true;report.checks.Add("Live contradiction stops while paused, preserves evidence, exports device interlocks and rejects resume");
    }
    static void Observe()
    {
        Good();report.samples++;
        report.heldObserved|=line.mover.Held;
        report.unloadingHandoffObserved|=line.stations.Any(s=>s.State==FactoryStationState.Unloading && s.Part && s.Part==line.mover.Held);
        report.pendingOutputObserved|=line.PlacedOutput==line.DeliveredCount+1;
        var loaded=line.parts.Find(p=>p.State==FactoryPartState.Loaded);
        if(loaded)
        {
            report.loadedObserved=true;
            if(!loadedTested){Bad("Loaded part requires matching station state",()=>loaded.State=FactoryPartState.Supply,()=>loaded.State=FactoryPartState.Loaded);loadedTested=true;}
        }
        var machining=line.stations.FirstOrDefault(s=>s.machine.IsProcessing);
        if(machining)
        {
            report.processingObserved=true;
            if(!processingTested){Bad("Machining requires arm-clear interlock",()=>machining.ArmClear=false,()=>machining.ArmClear=true);processingTested=true;}
        }
    }
    static void CheckCompleted()
    {
        Good();Require(line.Finished && line.CreatedCount==12 && line.DeliveredCount==12,"Order did not complete.");
        var part=line.parts[0];var station=line.stations[0];string id=part.Id;int completed=station.CompletedCount;
        Bad("Duplicate part identifiers",()=>part.Id=line.parts[1].Id,()=>part.Id=id);
        Bad("Empty part identifier",()=>part.Id="",()=>part.Id=id);
        Bad("Missing registered part",()=>line.parts[0]=null,()=>line.parts[0]=part);
        Bad("Hidden completed part",()=>part.gameObject.SetActive(false),()=>part.gameObject.SetActive(true));
        Bad("Output must show finished shaft",()=>part.shaft.SetActive(false),()=>part.shaft.SetActive(true));
        Bad("Idle station cannot retain a part",()=>station.Part=part,()=>station.Part=null);
        Bad("Gripper cannot reference an output part",()=>line.mover.Held=part,()=>line.mover.Held=null);
        Bad("Station counts must match delivered quantity",()=>station.CompletedCount--,()=>station.CompletedCount=completed);
        var stock=(GameObject[])typeof(FactoryProductionLine).GetField("stock",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(line);
        Bad("Consumed stock cannot reappear",()=>stock[0].SetActive(true),()=>stock[0].SetActive(false));
        line.Log.Export();var snapshot=JsonUtility.FromJson<FactoryRunLog.Snapshot>(File.ReadAllText(Path.Combine(line.Log.DirectoryPath,"snapshot.json")));
        Require(snapshot.completionVerified && snapshot.consistencyError=="" && snapshot.heldPart=="","Healthy completion snapshot reported an inconsistency.");
        Require(FactoryPartTraceValidation.Check(line).passed,"Completed workpiece trace validation failed.");
        Require(FactoryAlarmEvidenceValidation.Check(line).passed,"Completed alarm evidence validation failed.");
    }
    static void Tick()
    {
        int phase=SessionState.GetInt(Key,0);if(phase==0)return;
        try
        {
            if(EditorApplication.timeSinceStartup-started>1800)throw new Exception("State audit validation timed out.");
            if(phase==1 && EditorApplication.isPlaying)
            {
                line=UnityEngine.Object.FindFirstObjectByType<FactoryProductionLine>();if(!line || line.Log==null)return;
                CheckStartup();SessionState.SetInt(Key,2);
            }
            else if(phase==2 && line && line.mover.Held){Good();InjectStop();SessionState.SetInt(Key,3);}
            else if(phase==3 && line && line.Failed){CheckStopped();SessionState.SetInt(Key,4);}
            else if(phase==3 && EditorApplication.timeSinceStartup-stopAt>3)throw new Exception("LateUpdate did not detect a live contradiction.");
            else if(phase==4 && EditorApplication.timeSinceStartup-stopAt>.3)
            {
                Require(frozen.Select((t,i)=>Vector3.Distance(t.position,positions[i])<.00001f && Quaternion.Angle(t.rotation,rotations[i])<.01f).All(v=>v),"Motion continued after the audit stop.");
                Require(line.Log.Events.Count(e=>e.eventType=="SafetyStop")==1,"Repeated stop spam.");
                report.stoppedMotionFrozen=true;EditorApplication.isPlaying=false;SessionState.SetInt(Key,5);
            }
            else if(phase==5 && !EditorApplication.isPlayingOrWillChangePlaymode)
            {RemoveReport("factory-order-validation.json");line=null;FactoryOrderValidation.Run();SessionState.SetInt(Key,6);}
            else if(phase==6 || phase==8)
            {
                if(!EditorApplication.isPlaying)return;
                line=UnityEngine.Object.FindFirstObjectByType<FactoryProductionLine>();if(!line)return;
                Require(!line.Failed,"Scheduled order stopped: "+line.Task);if(!line.Running && !line.Finished)return;
                Observe();
                string file=phase==6?"factory-order-validation.json":"factory-fault-order-validation.json";
                if(!File.Exists("ValidationReports/"+file))return;
                Require(Passed(file),"Scheduled order regression failed: "+file);CheckCompleted();
                if(phase==6){report.normalOrderPassed=true;EditorApplication.isPlaying=false;SessionState.SetInt(Key,7);}
                else{report.faultOrderPassed=true;Require(Passed("factory-model-validation.json"),"Model regression failed.");Require(report.loadedObserved && report.heldObserved && report.processingObserved && report.unloadingHandoffObserved && report.pendingOutputObserved,"Not all legitimate handoffs were observed.");Finish(null);}
            }
            else if(phase==7 && !EditorApplication.isPlayingOrWillChangePlaymode)
            {RemoveReport("factory-fault-order-validation.json");line=null;FactoryOrderValidation.RunWithFaults();SessionState.SetInt(Key,8);}
        }
        catch(Exception error){Finish(error.ToString());}
    }
    static void Finish(string error)
    {
        SessionState.SetInt(Key,0);report=report??new Report();report.passed=error==null;report.error=error??"";
        Directory.CreateDirectory("ValidationReports");File.WriteAllText("ValidationReports/state-audit-validation.json",JsonUtility.ToJson(report,true));Debug.Log("[State audit] "+(report.passed?"PASS":"FAIL")+" "+report.error);
        if(SessionState.GetBool(Key+".Batch",false)){SessionState.SetBool(Key+".Batch",false);EditorApplication.Exit(report.passed?0:2);}
    }
}
