using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Command and interlock regression in an isolated play session of the real scene.
[InitializeOnLoad]
public static class FactoryControlValidation
{
    const string Key="EPIC.ControlValidation";
    [Serializable] sealed class Report
    {
        public bool passed;
        public string validatedUtc,error;
        public string[] checks;
        public int events;
    }
    static FactoryProductionLine line;
    static double after=-1;
    static int phase;
    static Vector3 carriage,grip;
    static float elapsed,workflow;
    static FactoryControlValidation()
    {
        EditorApplication.playModeStateChanged+=state=>
        {
            if(state==PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(Key,false)){phase=0;after=EditorApplication.timeSinceStartup+2;}
        };
        EditorApplication.update+=Tick;
    }
    [MenuItem("EPIC/验证操作回执与报警处置")]
    public static void Run()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode)return;
        SessionState.SetBool(Key,true);EditorSceneManager.OpenScene("Assets/Scenes/FactoryLayout.unity");EditorApplication.isPlaying=true;
    }
    public static void RunBatch(){SessionState.SetBool(Key+".Batch",true);Run();}
    static void Require(bool condition,string message){if(!condition)throw new Exception(message);}
    static void Tick()
    {
        if(!SessionState.GetBool(Key,false) || !EditorApplication.isPlaying || after<0 || EditorApplication.timeSinceStartup<after)return;
        try
        {
            if(phase==0)
            {
                line=UnityEngine.Object.FindFirstObjectByType<FactoryProductionLine>();
                UnityEngine.Object.FindFirstObjectByType<FirstPersonWalker>().SetFirstPerson(false);
                Require(line.StockTotal==12 && line.StockRemaining==12 && line.WorkInProgress==0 && line.PlacedOutput==0,"Initial order statistics do not match the scene.");
                Require(!line.SetPaused(true,"Validation"),"Idle pause accepted.");
                var spare=line.mover.carriage.parent.GetComponentsInChildren<RobotGrabController>(true).First(r=>r!=line.mover.robot).transform;
                while(spare.parent!=line.mover.carriage.parent)spare=spare.parent;
                Require(!spare.gameObject.activeSelf,"Spare assembly was not disabled in the scene.");
                spare.gameObject.SetActive(true);
                try{Require(!line.StartOrder("Validation") && !line.Running && line.CreatedCount==0,"Duplicate robot allowed production to start.");}
                finally{spare.gameObject.SetActive(false);}
                Require(!line.SetSpeed(0,"Validation") && WorkflowTiming.PlaybackSpeed==1,"Invalid speed changed playback.");
                Require(line.ToggleRobotFault("Validation") && !line.StartOrder("Validation") && line.CreatedCount==0,"Faulty robot allowed a start.");
                Require(line.ToggleRobotFault("Validation"),"Robot fault could not reset.");
                int target=line.Target;line.Target=line.outputSlots.Length+1;
                Require(!line.StartOrder("Validation") && line.CreatedCount==0,"Over-capacity order started.");line.Target=target;
                Require(line.SetFaultExercise(true,"OriginalComputer"),"Alarm exercise could not be enabled.");
                Require(line.StartOrder("OriginalComputer"),"Valid order rejected.");
                Require(!line.SetFaultExercise(false,"Validation") && line.faultsEnabled,"Running order changed fault mode.");
                Require(line.StockRemaining==11 && line.WorkInProgress==1 && line.PlacedOutput==0,"Reserved stock and work in progress are incorrect.");
                int created=line.CreatedCount;
                Require(!line.StartOrder("Validation") && line.CreatedCount==created,"Duplicate start created another part.");
                Require(line.SetPaused(true,"OriginalComputer") && !line.SetPaused(true,"Validation"),"Pause acknowledgement incorrect.");
                Require(line.ToggleRobotFault("Validation") && line.mover.robot.IsDamaged,"Could not prepare terminal robot recovery.");
                Require(line.ToggleRobotFault("OriginalComputer") && !line.mover.robot.IsDamaged && line.Paused && Time.timeScale==0,"Computer reset bypassed pause or failed to repair the robot.");
                Require(line.Log.Events.Last().source=="OriginalComputer" && line.Log.Events.Last().eventType=="RobotFault","Computer repair lost command attribution.");
                Require(!line.ResolveAlarm(new FactoryAlarm(),0,"Validation"),"Foreign alarm accepted.");
                foreach(FactoryFaultKind kind in Enum.GetValues(typeof(FactoryFaultKind)))
                {
                    FactoryAlarm alarm=null;
                    for(int serial=1;serial<=line.Target && alarm==null;serial++)alarm=line.faults.Trigger(kind,serial,0);
                    Require(alarm!=null && line.faults.Blocked(kind,0),"Alarm did not engage interlock: "+kind);
                    Require(line.SetPaused(false,"Validation") && line.faults.Blocked(kind,0),"Resume bypassed unresolved alarm.");
                    Require(line.SetPaused(true,"Validation"),"Could not pause after blocked resume.");
                    float scale=Screen.width/1920f;
                    Require(FactoryLayoutView.PointerOver(new Vector2(400*scale,Screen.height-200*scale)),"Alarm card does not exclude camera gestures.");
                    int wrong=line.faults.wrongAnswers;
                    Require(!line.ResolveAlarm(alarm,-1,"Validation") && line.faults.wrongAnswers==wrong,"Invalid choice changed scoring.");
                    Require(!line.ResolveAlarm(alarm,1,"MachineTerminal:CNC01") && alarm.active && line.faults.Blocked(kind,0),"Wrong choice bypassed interlock.");
                    Require(line.ResolveAlarm(alarm,0,"MachineTerminal:CNC01") && !alarm.active && !line.faults.Blocked(kind,0),"Correct choice did not clear alarm.");
                    Require(!line.ResolveAlarm(alarm,0,"Validation"),"Stale alarm accepted twice.");
                }
                Require(line.SetSpeed(2,"OriginalComputer"),"Supported speed rejected.");
                carriage=line.mover.carriage.position;grip=line.mover.robot.grip.position;elapsed=line.Elapsed;workflow=line.WorkflowElapsed;
                phase=1;after=EditorApplication.timeSinceStartup+.3;return;
            }
            Require(line.Paused && Time.timeScale==0 && Vector3.Distance(carriage,line.mover.carriage.position)<.00001f && Vector3.Distance(grip,line.mover.robot.grip.position)<.00001f && line.Elapsed==elapsed && line.WorkflowElapsed==workflow,"Paused movement or clock advanced.");
            Require(line.SetPaused(false,"OriginalComputer") && !line.SetPaused(false,"Validation"),"Resume acknowledgement incorrect.");
            typeof(FactoryProductionLine).GetMethod("CompleteOrder",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(line,null);
            Require(line.Failed && !line.Finished && line.Task.Contains("结单核验失败"),"An incomplete order was falsely marked successful.");
            Require(!line.SetPaused(false,"Validation") && !line.StartOrder("Validation") && !line.ToggleRobotFault("Validation"),"Safety stop was bypassed.");
            Require(line.ExportRun("OriginalComputer"),"Export command failed.");
            var snapshot=JsonUtility.FromJson<FactoryRunLog.Snapshot>(File.ReadAllText(Path.Combine(line.Log.DirectoryPath,"snapshot.json")));
            var events=File.ReadAllLines(Path.Combine(line.Log.DirectoryPath,"events.jsonl")).Select(row=>JsonUtility.FromJson<FactoryRunLog.Entry>(row)).ToArray();
            Require(snapshot.state=="SafetyStopped" && snapshot.created==line.CreatedCount && snapshot.delivered==line.DeliveredCount && snapshot.stations.Length==line.stations.Length && snapshot.activeAlarms.Length==0 && !snapshot.completionVerified && snapshot.stockRemaining==11 && snapshot.workInProgress==1 && snapshot.workpieces.Length==1 && snapshot.scene.EndsWith("FactoryLayout.unity") && snapshot.faultSeed==FactoryFaultManager.RandomSeed,"Snapshot does not match actual scene.");
            Require(snapshot.events.Length==events.Length && events.Length==line.Log.Events.Count,"Journal and snapshot event counts disagree.");
            for(int i=0;i<events.Length;i++)Require(events[i].sequence==i+1,"Journal sequence is incomplete.");
            Require(events.Any(e=>!e.accepted && e.eventType=="StartOrder") && events.Count(e=>e.accepted && e.eventType=="StartOrder")==1 && events.Any(e=>e.source=="OriginalComputer") && events.Any(e=>e.source=="MachineTerminal:CNC01") && events.Any(e=>e.eventType=="SafetyStop"),"Command evidence missing.");
            Save(null);
        }
        catch(Exception error){Save(error.ToString());}
    }
    static void Save(string error)
    {
        if(error==null && !FactoryAlarmEvidenceValidation.Check(line).passed)error="Alarm evidence validation failed.";
        SessionState.SetBool(Key,false);after=-1;Time.timeScale=1;
        var report=new Report{passed=error==null,error=error??"",validatedUtc=DateTime.UtcNow.ToString("o"),events=line!=null && line.Log!=null?line.Log.Events.Count:0,
            checks=error==null?new[]{"Idle, duplicate, over-capacity and damaged-robot commands rejected","Reactivated spare assembly prevents production start without creating a part","Three alarm types: foreign/stale/invalid/wrong/correct responses and interlocks","Alarm card excludes camera gestures","Pause freezes carriage, gripper and both clocks across frames","Resume works; safety stop cannot resume or start","Original computer / machine terminal source attribution","Incomplete completion is rejected and safely stopped","Inventory / work-in-progress and snapshot configuration match real scene","JSONL sequence and snapshot match real scene"}:Array.Empty<string>()};
        Directory.CreateDirectory("ValidationReports");File.WriteAllText("ValidationReports/factory-control-validation.json",JsonUtility.ToJson(report,true));
        Debug.Log("[Control validation] "+(report.passed?"PASS":"FAIL")+" "+report.error);
        if(SessionState.GetBool(Key+".Batch",false)){SessionState.SetBool(Key+".Batch",false);EditorApplication.Exit(report.passed?0:2);}
    }
}
