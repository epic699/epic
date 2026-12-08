using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Pause actual movement at its last pose sample, before the coroutine reports completion.
[InitializeOnLoad] public static class FactoryActionBoundaryValidation
{
    const string Key="EPIC.ActionBoundaryValidation";
    static readonly string[] Points={"DoorOpen","DoorClosed","TableProcessing","TableLoading","RailArrival","TurnArrival","GripMotion","RailMotion","TurnMotion","RawPicked","PartLoaded","FinishedPicked","FinishedPlaced"};
    [Serializable] sealed class Status{public bool passed;}
    [Serializable] sealed class Check{public string point;public bool frozen;}
    [Serializable] sealed class Report
    {
        public bool passed,orderPassed;public string validatedUtc,error;
        public List<Check> checks=new List<Check>();
    }
    static Report report;
    static FactoryProductionLine line;
    static readonly HashSet<string> visited=new HashSet<string>();
    static string pausedPoint,signature;
    static Transform[] transforms;
    static Vector3[] positions;
    static Quaternion[] rotations;
    static float previousRail;
    static double started,resumeAt;
    static FactoryActionBoundaryValidation(){EditorApplication.update+=Tick;}
    static void Require(bool condition,string message){if(!condition)throw new Exception(message);}
    [MenuItem("EPIC/验证整线动作暂停边界")]
    public static void Run()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode)return;
        report=new Report{validatedUtc=DateTime.UtcNow.ToString("o")};line=null;visited.Clear();pausedPoint=null;started=EditorApplication.timeSinceStartup;
        string file="ValidationReports/factory-order-validation.json";if(File.Exists(file))File.Delete(file);
        SessionState.SetBool(Key,true);FactoryOrderValidation.Run();
    }
    public static void RunBatch(){SessionState.SetBool(Key+".Batch",true);Run();}
    static string Signature()
    {
        Require(line.Log.Export(),"Could not export paused snapshot.");
        var snapshot=JsonUtility.FromJson<FactoryRunLog.Snapshot>(File.ReadAllText(Path.Combine(line.Log.DirectoryPath,"snapshot.json")));
        snapshot.task="";snapshot.events=snapshot.events.Where(e=>!string.IsNullOrEmpty(e.partState)).ToArray();
        return JsonUtility.ToJson(snapshot)+"|"+line.mover.Moving+"|"+line.mover.Turning+"|"+line.mover.FacingYaw+"|"+line.mover.LoadedTrips+"|"+line.mover.ArmClear+"|"+line.mover.robot.IsBusy+"|"+line.mover.robot.IsHolding;
    }
    static void Pause(string point)
    {
        if(pausedPoint!=null || visited.Contains(point) || line.Paused || line.Failed)return;
        Require(line.SetPaused(true,"BoundaryValidation"),"Pause rejected at "+point);
        pausedPoint=point;visited.Add(point);
        transforms=line.mover.robot.GetComponentsInChildren<Transform>(true).Concat(line.stations.SelectMany(s=>new[]{s.machine.door,s.machine.carriage,s.machine.toolHead,s.spindle})).Where(t=>t).Distinct().ToArray();
        positions=transforms.Select(t=>t.position).ToArray();rotations=transforms.Select(t=>t.rotation).ToArray();
        signature=Signature();resumeAt=EditorApplication.timeSinceStartup+.15;
    }
    static void PoseSample()
    {
        if(!SessionState.GetBool(Key,false) || !line || !line.Running)return;
        var mover=line.mover;float rail=mover.RailPosition;
        if(mover.Moving && Mathf.Abs(rail-previousRail)>.0001f)
            Pause(line.stations.Select(s=>s.railPosition).Concat(new[]{mover.MinRail,mover.MaxRail}).Any(p=>Mathf.Abs(p-rail)<.00001f)?"RailArrival":"RailMotion");
        previousRail=rail;
        if(mover.Turning)Pause(new[]{-90f,0f,180f}.Any(yaw=>Mathf.Abs(Mathf.DeltaAngle(mover.FacingYaw,yaw))>.01f && Quaternion.Angle(mover.robot.transform.rotation,Quaternion.Euler(0,yaw,0)*mover.baseRotation)<.001f)?"TurnArrival":"TurnMotion");
        if(!mover.Moving && !mover.Turning)Pause("GripMotion");
    }
    static void Observe()
    {
        foreach(var station in line.stations)
        {
            var machine=station.machine;
            if(machine.DoorIsMoving && !machine.DoorIsOpen && Vector3.Distance(machine.door.position,machine.doorOpen)<.000001f)Pause("DoorOpen");
            if(machine.DoorIsMoving && !machine.DoorIsOpen && Vector3.Distance(machine.door.position,machine.doorClosed)<.000001f)Pause("DoorClosed");
            if(!machine.TableIsLoading && !machine.IsProcessing && Vector3.Distance(machine.carriage.position,machine.carriageProcessing)<.000001f && (!machine.toolHead || Vector3.Distance(machine.toolHead.position,machine.toolRest)<.000001f))Pause("TableProcessing");
            if(station.Part && station.Part.HasFinishedVisual && !machine.TableIsLoading && !machine.IsProcessing && Vector3.Distance(machine.carriage.position,machine.carriageLoading)<.000001f)Pause("TableLoading");
        }
        foreach(string point in new[]{"RawPicked","PartLoaded","FinishedPicked","FinishedPlaced"})if(line.Log.Events.Any(e=>e.eventType==point))Pause(point);
    }
    static void Tick()
    {
        if(!SessionState.GetBool(Key,false))return;
        try
        {
            if(EditorApplication.timeSinceStartup-started>900)throw new Exception("Action boundary validation timed out.");
            if(!EditorApplication.isPlaying)return;
            if(!line)
            {
                line=UnityEngine.Object.FindFirstObjectByType<FactoryProductionLine>();if(!line || !line.Running){line=null;return;}
                previousRail=line.mover.RailPosition;line.mover.robot.WorkflowPoseSample+=PoseSample;
            }
            Require(!line.Failed,"Order stopped: "+line.Task);
            if(pausedPoint!=null)
            {
                if(EditorApplication.timeSinceStartup<resumeAt)return;
                bool frozen=signature==Signature() && transforms.Select((t,i)=>Vector3.Distance(t.position,positions[i])<.00001f && Quaternion.Angle(t.rotation,rotations[i])<.01f).All(v=>v);
                report.checks.Add(new Check{point=pausedPoint,frozen=frozen});Debug.Log("[Action boundary] "+pausedPoint+" frozen="+frozen);
                pausedPoint=null;Require(line.SetPaused(false,"BoundaryValidation"),"Resume rejected.");
            }
            else Observe();
            if(!File.Exists("ValidationReports/factory-order-validation.json"))return;
            report.orderPassed=JsonUtility.FromJson<Status>(File.ReadAllText("ValidationReports/factory-order-validation.json")).passed;
            Require(report.orderPassed,"Full order regression failed.");
            Require(Points.All(visited.Contains),"Missing pause points: "+string.Join(", ",Points.Where(p=>!visited.Contains(p))));
            Require(report.checks.Count==Points.Length && report.checks.All(c=>c.frozen),"Production changed during pause at an action boundary.");Finish(null);
        }
        catch(Exception error){Finish(error.ToString());}
    }
    static void Finish(string error)
    {
        SessionState.SetBool(Key,false);if(line)line.mover.robot.WorkflowPoseSample-=PoseSample;
        report=report??new Report();report.passed=error==null;report.error=error??"";
        Directory.CreateDirectory("ValidationReports");File.WriteAllText("ValidationReports/action-boundary-validation.json",JsonUtility.ToJson(report,true));Debug.Log("[Action boundary] "+(report.passed?"PASS":"FAIL")+" "+report.error);
        if(SessionState.GetBool(Key+".Batch",false)){SessionState.SetBool(Key+".Batch",false);EditorApplication.Exit(report.passed?0:2);}
    }
}
