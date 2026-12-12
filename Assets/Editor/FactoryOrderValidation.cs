using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Full scheduled orders in the actual scene, with a separate fault-recovery run.
[InitializeOnLoad]
public static class FactoryOrderValidation
{
    const string Key="EPIC.OrderValidation";
    const string FaultKey="EPIC.OrderValidation.WithFaults";
    [Serializable] class Report
    {
        public bool passed,finished,collisionSelfCheck,staticLayoutPassed,faultsEnabled,journalPassed,robotLayoutPassed,statisticsPassed,statisticsConserved,pendingOutputObserved;
        public int created,delivered,contacts,resolvedAlarms,wrongSelections,activeRobots,statisticsSamples;
        public string finishedUtc,error,task;
        public string[] contactDetails;
    }
    static FactoryProductionLine line;
    static double startAt=-1,started;
    static int previousCount=-1;
    static bool initialLayoutPassed,initialRobotLayoutPassed,withFaults;
    static int resolvedAlarms,wrongSelections;
    static FactoryAlarm awaitingRecovery;
    static Vector3 blockedGrip;
    static bool statisticsConserved,pendingOutputObserved;
    static int statisticsSamples;
    static FactoryOrderValidation()
    {
        EditorApplication.playModeStateChanged+=state=>
        {
            if(state==PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(Key,false))startAt=EditorApplication.timeSinceStartup+2;
            if(state==PlayModeStateChange.ExitingPlayMode && SessionState.GetBool(Key,false))Finish("Validation interrupted.");
        };
        EditorApplication.update+=Tick;
    }
    [MenuItem("EPIC/验证完整12件订单")]
    public static void Run(){Begin(false);}
    [MenuItem("EPIC/验证带报警完整12件订单")]
    public static void RunWithFaults(){Begin(true);}
    static void Begin(bool faults)
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode)return;
        EditorSceneManager.OpenScene("Assets/Scenes/FactoryLayout.unity");
        var current=UnityEngine.Object.FindFirstObjectByType<FactoryProductionLine>();
        if(current && current.UsesPalletOrder){FactoryPalletOrderValidation.Start(faults);return;}
        SessionState.SetBool(FaultKey,faults);SessionState.SetBool(Key,true);EditorApplication.isPlaying=true;
    }
    static void Tick()
    {
        if(!SessionState.GetBool(Key,false) || !EditorApplication.isPlaying)return;
        if(startAt>0)
        {
            if(EditorApplication.timeSinceStartup<startAt)return;
            startAt=-1;started=EditorApplication.timeSinceStartup;previousCount=-1;
            statisticsConserved=true;pendingOutputObserved=false;statisticsSamples=0;
            withFaults=SessionState.GetBool(FaultKey,false);resolvedAlarms=wrongSelections=0;awaitingRecovery=null;
            line=UnityEngine.Object.FindFirstObjectByType<FactoryProductionLine>();
            var robotLayout=FactoryRobotLayoutValidation.Check(line);initialRobotLayoutPassed=robotLayout.passed;
            FactoryRobotLayoutValidation.Save(robotLayout,"robot-layout-before-order.json");
            if(!initialRobotLayoutPassed){Finish("Initial robot layout failed: "+string.Join("; ",robotLayout.issues));return;}
            var layout=FactoryStockLayoutValidation.Check(line,"before-order");initialLayoutPassed=layout.passed;
            FactoryStockLayoutValidation.Save(layout,"stock-layout-before-order.json");
            if(!initialLayoutPassed){Finish("Initial stock/rack layout failed: "+string.Join("; ",layout.issues));return;}
            foreach(var station in line.stations)
            {
                var expected=new Vector3(0,.6f,station.railPosition);
                if(Vector3.Distance(station.frame.position,expected)>.001f){Finish("CNC"+station.id+" frame="+station.frame.position+" expected="+expected);return;}
                var machine=station.machine;
                if(Vector3.Distance(machine.door.position,machine.doorClosed)>.002f || Vector3.Distance(machine.carriage.position,machine.carriageLoading)>.002f || Vector3.Distance(machine.toolHead.position,machine.toolRest)>.002f)
                {Finish("CNC"+station.id+" model and motion anchors are misaligned.");return;}
            }
            line.GetComponent<FactoryClearance>().enabled=true;
            line.faultsEnabled=withFaults;line.faults.ResetFaults(withFaults);
            var walker=UnityEngine.Object.FindFirstObjectByType<FirstPersonWalker>();walker.SetFirstPerson(false);
            WorkflowTiming.ValidationStep=.04f;WorkflowTiming.SetPlaybackSpeed(3);
            if(!line.StartOrder("Validation")){Finish("Order start rejected: "+line.LastCommandMessage);return;}
        }
        if(!line)return;
        statisticsSamples++;
        pendingOutputObserved|=line.PlacedOutput>line.DeliveredCount;
        statisticsConserved&=line.WorkInProgress+line.PlacedOutput==line.CreatedCount && line.DeliveredCount<=line.PlacedOutput && (!line.directStockPickup || line.StockRemaining+line.WorkInProgress+line.PlacedOutput==line.StockTotal);
        if(!statisticsConserved){Finish("Inventory / work-in-progress / placed / confirmed counts do not conserve material.");return;}
        if(withFaults)
        {
            if(awaitingRecovery!=null)
            {
                if(!awaitingRecovery.active || !line.faults.Blocked(awaitingRecovery.kind,awaitingRecovery.station)){Finish("Wrong response bypassed the device interlock.");return;}
                if(awaitingRecovery.kind==FactoryFaultKind.GripConfirmation && Vector3.Distance(blockedGrip,line.mover.robot.grip.position)>.0001f){Finish("Robot moved before grip confirmation.");return;}
                if(!line.ResolveAlarm(awaitingRecovery,0,"Validation")){Finish("Alarm recovery rejected.");return;}
                resolvedAlarms++;awaitingRecovery=null;
            }
            var alarm=line.faults.alarms.Find(a=>a.active);
            if(alarm!=null)
            {
                if(line.ResolveAlarm(alarm,1,"Validation") || !alarm.active){Finish("Unsafe alarm response accepted.");return;}
                wrongSelections++;awaitingRecovery=alarm;blockedGrip=line.mover.robot.grip.position;
            }
        }
        if(line.CreatedCount*100+line.DeliveredCount!=previousCount)
        {
            previousCount=line.CreatedCount*100+line.DeliveredCount;
            Debug.Log("[Order validation] created="+line.CreatedCount+" delivered="+line.DeliveredCount+" task="+line.Task);
        }
        if(line.Failed)
        {
            var held=line.mover.Held;
            if(held)Debug.Log("[Order diagnostics] held="+held.Id+" part="+held.transform.position+" grip="+line.mover.robot.grip.position+" local="+held.transform.localPosition+" phase="+line.mover.MotionPhase);
            Finish(line.Task);return;
        }
        if(line.Finished){Finish(null);return;}
        if(EditorApplication.timeSinceStartup-started>900)Finish("Full order timed out: "+line.Task);
    }
    static void Finish(string error)
    {
        if(!SessionState.GetBool(Key,false))return;
        SessionState.SetBool(Key,false);startAt=-1;
        var clearance=line?line.GetComponent<FactoryClearance>():null;
        var robotLayout=line?FactoryRobotLayoutValidation.Check(line):null;
        if(robotLayout!=null)FactoryRobotLayoutValidation.Save(robotLayout,"robot-layout-after-order.json");
        var layout=line?FactoryStockLayoutValidation.Check(line,"after-order"):null;
        if(layout!=null)FactoryStockLayoutValidation.Save(layout,"stock-layout-after-order.json");
        var statistics=line && line.Finished && error==null?FactoryOrderStatisticsValidation.Check(line):null;
        if(statistics!=null && !statistics.passed)error="Order statistics failed: "+statistics.error;
        var report=new Report{statisticsConserved=statisticsConserved,pendingOutputObserved=pendingOutputObserved,statisticsSamples=statisticsSamples,statisticsPassed=statistics!=null && statistics.passed,finishedUtc=DateTime.UtcNow.ToString("o"),error=error??"",task=line?line.Task:"No scene workflow",
            robotLayoutPassed=initialRobotLayoutPassed && robotLayout!=null && robotLayout.passed,activeRobots=robotLayout!=null?robotLayout.activeRobots:0,
            faultsEnabled=withFaults,resolvedAlarms=resolvedAlarms,wrongSelections=wrongSelections,
            journalPassed=line && line.Log!=null && File.Exists(Path.Combine(line.Log.DirectoryPath,"snapshot.json")) && line.Log.Events.Count(e=>e.eventType=="PartCreated")==12 && line.Log.Events.Count(e=>e.eventType=="PartOutput")==12 && line.Log.Events.Count(e=>e.eventType=="MachiningCompleted")==12 && line.Log.Events.Any(e=>e.eventType=="OrderCompleted"),
            finished=line && line.Finished,created=line?line.CreatedCount:0,delivered=line?line.DeliveredCount:0,
            collisionSelfCheck=clearance && clearance.SelfCheckPassed,staticLayoutPassed=initialLayoutPassed && layout!=null && layout.passed,contacts=clearance?clearance.Contacts.Count:0,
            contactDetails=clearance?clearance.Contacts.Take(50).ToArray():new string[0]};
        report.passed=error==null && report.finished && report.delivered==12 && report.collisionSelfCheck && report.staticLayoutPassed && report.contacts==0 && report.journalPassed && report.robotLayoutPassed && report.statisticsPassed && report.statisticsConserved && report.pendingOutputObserved && (!withFaults || (resolvedAlarms>=2 && wrongSelections==resolvedAlarms && !line.faults.AnyActive));
        WorkflowTiming.ValidationStep=0;WorkflowTiming.SetPlaybackSpeed(1);
        Directory.CreateDirectory("ValidationReports");File.WriteAllText("ValidationReports/"+(withFaults?"factory-fault-order-validation.json":"factory-order-validation.json"),JsonUtility.ToJson(report,true));
        Debug.Log("[Order validation] "+(report.passed?"PASS":"FAIL")+" delivered="+report.delivered+" contacts="+report.contacts+" error="+report.error);
        if(line && line.Finished)FactoryModelValidation.Run();
    }
}
