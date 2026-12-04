using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Full scheduled order in the actual scene; faults are disabled only for this run.
[InitializeOnLoad]
public static class FactoryOrderValidation
{
    const string Key="EPIC.OrderValidation";
    [Serializable] class Report
    {
        public bool passed,finished,collisionSelfCheck,staticLayoutPassed;
        public int created,delivered,contacts;
        public string finishedUtc,error,task;
        public string[] contactDetails;
    }
    static FactoryProductionLine line;
    static double startAt=-1,started;
    static int previousCount=-1;
    static bool initialLayoutPassed;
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
    public static void Run()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode)return;
        EditorSceneManager.OpenScene("Assets/Scenes/FactoryLayout.unity");
        SessionState.SetBool(Key,true);EditorApplication.isPlaying=true;
    }
    static void Tick()
    {
        if(!SessionState.GetBool(Key,false) || !EditorApplication.isPlaying)return;
        if(startAt>0)
        {
            if(EditorApplication.timeSinceStartup<startAt)return;
            startAt=-1;started=EditorApplication.timeSinceStartup;previousCount=-1;
            line=UnityEngine.Object.FindFirstObjectByType<FactoryProductionLine>();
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
            line.faultsEnabled=false;line.faults.ResetFaults(false);
            var walker=UnityEngine.Object.FindFirstObjectByType<FirstPersonWalker>();walker.SetFirstPerson(false);
            WorkflowTiming.ValidationStep=.04f;WorkflowTiming.SetPlaybackSpeed(3);
            line.StartOrder();
        }
        if(!line)return;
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
        var layout=line?FactoryStockLayoutValidation.Check(line,"after-order"):null;
        if(layout!=null)FactoryStockLayoutValidation.Save(layout,"stock-layout-after-order.json");
        var report=new Report{finishedUtc=DateTime.UtcNow.ToString("o"),error=error??"",task=line?line.Task:"No scene workflow",
            finished=line && line.Finished,created=line?line.CreatedCount:0,delivered=line?line.DeliveredCount:0,
            collisionSelfCheck=clearance && clearance.SelfCheckPassed,staticLayoutPassed=initialLayoutPassed && layout!=null && layout.passed,contacts=clearance?clearance.Contacts.Count:0,
            contactDetails=clearance?clearance.Contacts.Take(50).ToArray():new string[0]};
        report.passed=error==null && report.finished && report.delivered==12 && report.collisionSelfCheck && report.staticLayoutPassed && report.contacts==0;
        WorkflowTiming.ValidationStep=0;WorkflowTiming.SetPlaybackSpeed(1);
        Directory.CreateDirectory("ValidationReports");File.WriteAllText("ValidationReports/factory-order-validation.json",JsonUtility.ToJson(report,true));
        Debug.Log("[Order validation] "+(report.passed?"PASS":"FAIL")+" delivered="+report.delivered+" contacts="+report.contacts+" error="+report.error);
        if(line && line.Finished)FactoryModelValidation.Run();
    }
}
