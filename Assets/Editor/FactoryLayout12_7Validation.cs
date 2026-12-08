using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad] public static class FactoryLayout12_7Validation
{
    const string Key="EPIC.Layout12_7.Order";
    [Serializable] public sealed class Reach{public int station,cell;public float error,angle;public Vector3 target,actual;}
    [Serializable] public sealed class ModelReport
    {
        public bool passed;public string validatedUtc;
        public int missingScripts,missingMeshes,missingMaterials,computers;
        public float[] modelBottom,doorClosedError,tableLoadingError,railGaps;
        public MachineDoorSetup.SweepReport[] doors;
        public FactoryRobotLayoutValidation.Report robots;
    }
    [Serializable] public sealed class Report
    {
        public bool passed,finished,pausedAll,robotFaultHeld,originalComputer,machineInteraction,stockSupported,statisticsConserved=true,snapshotMatched,collisionSelfCheck,withFaults;
        public int created,delivered,contacts,activeRobots,usedMachines,resolvedAlarms,wrongSelections;
        public string error,validatedUtc;
        public int[] cellParts;
        public string[] contactDetails;
        public List<Reach> reaches=new List<Reach>();
    }
    static FactoryProductionLine line;
    static double after=-1,started;
    static Report report;
    static int phase;
    static Vector3[] carriage,grip;
    static FactoryAlarm pendingAlarm;
    static double alarmAfter;
    static FactoryLayout12_7Validation()
    {
        EditorApplication.playModeStateChanged+=state=>{if(state==PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(Key,false))after=EditorApplication.timeSinceStartup+2;};
        EditorApplication.update+=Tick;
    }
    static void Require(bool condition,string message){if(!condition)throw new Exception(message);}
    static float RailGap(FactoryRobotExecutor mover)
    {
        float gap=0;var guides=mover.gameObject.scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<Renderer>()).Where(r=>(r.name.StartsWith("HGR45") || r.name=="导轨接缝") && Mathf.Abs(r.bounds.center.x-mover.carriage.position.x)<.45f && mover.Coordinate(r.bounds.center)>=mover.MinRail-.5f && mover.Coordinate(r.bounds.center)<=mover.MaxRail+.5f).ToArray();
        foreach(bool side in new[]{false,true})
        {
            float end=mover.MinRail;
            foreach(var rail in guides.Where(r=>(r.bounds.center.x>mover.carriage.position.x)==side).OrderBy(r=>r.bounds.min.z))
            {float start=mover.Coordinate(rail.bounds.min);if(start>mover.MaxRail)break;gap=Mathf.Max(gap,start-end);end=Mathf.Max(end,mover.Coordinate(rail.bounds.max));}
            gap=Mathf.Max(gap,mover.MaxRail-end);
        }
        return gap;
    }
    public static void InspectBatch()
    {
        var scene=EditorSceneManager.OpenScene(FactoryLayout12_7Builder.ScenePath);var owner=UnityEngine.Object.FindFirstObjectByType<FactoryProductionLine>();
        var all=scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<Transform>(true)).ToArray();
        var result=new ModelReport{validatedUtc=DateTime.UtcNow.ToString("o"),
            missingScripts=all.Sum(t=>GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject)),
            missingMeshes=all.SelectMany(t=>t.GetComponents<MeshFilter>()).Count(m=>!m.sharedMesh),
            missingMaterials=all.SelectMany(t=>t.GetComponents<Renderer>()).Sum(r=>r.sharedMaterials.Count(m=>!m)),
            computers=all.Count(t=>t.name=="Cube.007" && t.gameObject.activeInHierarchy),
            modelBottom=owner.stations.Select(s=>s.GetComponentsInChildren<Renderer>().Min(r=>r.bounds.min.y)).ToArray(),
            doorClosedError=owner.stations.Select(s=>Vector3.Distance(s.machine.door.position,s.machine.Anchor(s.machine.doorClosed))).ToArray(),
            tableLoadingError=owner.stations.Select(s=>Vector3.Distance(s.machine.carriage.position,s.machine.Anchor(s.machine.carriageLoading))).ToArray(),
            railGaps=owner.Movers.Select(RailGap).ToArray(),doors=owner.stations.Select(s=>MachineDoorSetup.CheckSweep(s.machine)).ToArray(),robots=FactoryRobotLayoutValidation.Check(owner)};
        result.passed=result.missingScripts==0 && result.missingMeshes==0 && result.missingMaterials==0 && result.computers==1 && result.doors.All(d=>d.passed) && result.doorClosedError.All(e=>e<.002f) && result.tableLoadingError.All(e=>e<.002f) && result.modelBottom.All(y=>Mathf.Abs(y)<.01f) && result.railGaps.All(g=>g<.002f) && result.robots.passed;
        Directory.CreateDirectory("ValidationReports");File.WriteAllText("ValidationReports/layout-12-7-model.json",JsonUtility.ToJson(result,true));EditorApplication.Exit(result.passed?0:2);
    }
    public static void Calibrate()
    {
        EditorSceneManager.OpenScene(FactoryLayout12_7Builder.ScenePath);var owner=UnityEngine.Object.FindFirstObjectByType<FactoryProductionLine>();var result=new Report{validatedUtc=DateTime.UtcNow.ToString("o"),passed=true};
        foreach(var station in owner.stations)
        {
            var mover=station.executor;var robot=mover.robot;var position=mover.carriage.position;var rotations=robot.joints.Select(j=>j.localRotation).ToArray();
            try
            {
                float z=Mathf.Clamp(mover.Coordinate(station.Point(station.loadPoint)),mover.MinRail,mover.MaxRail);mover.carriage.position=mover.railFrame.TransformPoint(new Vector3(0,0,z));
                var target=station.Point(station.loadPoint)+Vector3.up*.025f;var orientation=station.Rotation(station.entryRotation);robot.SetGripOrientation(orientation);
                var solve=typeof(RobotGrabController).GetMethod("Solve",BindingFlags.NonPublic|BindingFlags.Instance);for(int i=0;i<200;i++)solve.Invoke(robot,new object[]{target});
                var item=new Reach{station=station.id,cell=mover.cellId,target=target,actual=robot.grip.position,error=Vector3.Distance(target,robot.grip.position),angle=Quaternion.Angle(robot.grip.rotation,orientation)};result.reaches.Add(item);result.passed&=item.error<.006f && item.angle<2;
            }
            finally{mover.carriage.position=position;for(int i=0;i<rotations.Length;i++)robot.joints[i].localRotation=rotations[i];}
        }
        Directory.CreateDirectory("ValidationReports");File.WriteAllText("ValidationReports/layout-12-7-reach.json",JsonUtility.ToJson(result,true));EditorApplication.Exit(result.passed?0:2);
    }
    [MenuItem("EPIC/验证12.7三单元整批订单")]
    public static void Run()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode)return;
        EditorSceneManager.OpenScene(FactoryLayout12_7Builder.ScenePath);SessionState.SetBool(Key,true);EditorApplication.isPlaying=true;
    }
    public static void RunBatch(){SessionState.SetBool("EPIC.Layout12_7.Batch",true);Run();}
    public static void RunFaultBatch(){SessionState.SetBool("EPIC.Layout12_7.Faults",true);RunBatch();}
    static bool Interact(FirstPersonWalker walker,FactoryPlayerInteraction interaction,Collider collider,string source)
    {
        foreach(var direction in new[]{Vector3.forward,Vector3.back,Vector3.left,Vector3.right})
        {
            if(!collider.Raycast(new Ray(collider.bounds.center+direction*5,-direction),out var surface,10))continue;
            walker.transform.position=surface.point+direction*1.2f-Vector3.up*walker.head.localPosition.y;
            walker.head.position=surface.point+direction*1.2f;walker.head.LookAt(surface.point);Physics.SyncTransforms();
            bool opened=interaction.TryInteract(walker.firstPersonCamera.ViewportPointToRay(new Vector3(.5f,.5f,0))) && walker.InteractionOpen && interaction.CommandSource==source;
            interaction.Close();if(opened)return true;
        }
        return false;
    }
    static void CheckInteractions(FirstPersonWalker walker)
    {
        var interaction=walker.GetComponent<FactoryPlayerInteraction>();var controller=walker.GetComponent<CharacterController>();
        var position=walker.transform.position;var rotation=walker.transform.rotation;var headPosition=walker.head.localPosition;var headRotation=walker.head.localRotation;
        controller.enabled=false;walker.SetFirstPerson(true);
        try
        {
            report.originalComputer=interaction.Terminal && interaction.terminalAnchor==interaction.Terminal && Interact(walker,interaction,interaction.Terminal.GetComponent<Collider>(),"OriginalComputer");
            Require(report.originalComputer,"Original computer ray interaction failed.");
            foreach(var station in line.stations)
            {
                var panel=station.GetComponentsInChildren<Collider>().First(c=>c.name=="PENDANT BODY");
                Require(Interact(walker,interaction,panel,"MachineTerminal:CNC"+(station.id+1).ToString("D2")),"CNC"+station.id+" panel ray interaction failed.");
                Require(line.GetComponent<FactoryMachinePanel>().selected==station.id,"Wrong machine selected.");
            }
            report.machineInteraction=true;
            Require(!interaction.TryInteract(new Ray(new Vector3(1000,1000,1000),Vector3.up)),"Remote empty-space interaction accepted.");
        }
        finally
        {
            interaction.Close();walker.transform.SetPositionAndRotation(position,rotation);walker.head.localPosition=headPosition;walker.head.localRotation=headRotation;controller.enabled=true;walker.SetFirstPerson(false);
        }
    }
    static void Tick()
    {
        if(!SessionState.GetBool(Key,false) || !EditorApplication.isPlaying)return;
        try
        {
            if(after>0)
            {
                if(EditorApplication.timeSinceStartup<after)return;
                after=-1;started=EditorApplication.timeSinceStartup;phase=0;pendingAlarm=null;line=UnityEngine.Object.FindFirstObjectByType<FactoryProductionLine>();report=new Report{validatedUtc=DateTime.UtcNow.ToString("o"),withFaults=SessionState.GetBool("EPIC.Layout12_7.Faults",false)};
                Require(line.Movers.Length==3 && line.stations.Length==7 && line.StockRemaining==12,"Wrong imported layout configuration.");
                var walker=UnityEngine.Object.FindFirstObjectByType<FirstPersonWalker>();walker.SetFirstPerson(false);
                report.activeRobots=UnityEngine.Object.FindObjectsByType<RobotGrabController>(FindObjectsSortMode.None).Length;Require(report.activeRobots==3,"Duplicate active robot assemblies.");
                CheckInteractions(walker);
                report.stockSupported=line.StockVisuals.All(v=>
                {
                    var bounds=v.GetComponentInChildren<Renderer>().bounds;
                    return Physics.Raycast(new Vector3(bounds.center.x,bounds.min.y-.0005f,bounds.center.z),Vector3.down,out var support,.01f,1<<8) && support.collider.name=="桌面";
                });Require(report.stockSupported,"Raw stock has no table support.");
                var layout=FactoryRobotLayoutValidation.Check(line);Require(layout.passed,string.Join("; ",layout.issues));
                report.collisionSelfCheck=line.GetComponentsInChildren<FactoryClearance>().All(c=>c.SelfCheckPassed);Require(report.collisionSelfCheck,"Collision probes failed their self-check.");
                foreach(var mover in line.Movers)Require(line.stations.Count(s=>s.executor==mover)>=2,"A cell has no machine assignment.");
                line.faultsEnabled=report.withFaults;WorkflowTiming.ValidationStep=.04f;Require(line.SetSpeed(3,"OriginalComputer"),"Speed command failed.");
                Require(line.StartOrder("OriginalComputer") && !line.StartOrder("Validation"),"Order command / duplicate-start rejection failed.");Require(line.SetPaused(true,"Validation"),"Pause failed.");
                carriage=line.Movers.Select(m=>m.carriage.position).ToArray();grip=line.Movers.Select(m=>m.robot.grip.position).ToArray();phase=1;started=EditorApplication.timeSinceStartup;return;
            }
            if(phase==1)
            {
                if(EditorApplication.timeSinceStartup-started<.3)return;
                report.pausedAll=line.Movers.Select((m,i)=>Vector3.Distance(m.carriage.position,carriage[i])<.0001f && Vector3.Distance(m.robot.grip.position,grip[i])<.0001f).All(x=>x);Require(report.pausedAll,"A cell moved while globally paused.");
                Require(line.SetPaused(false,"Validation"),"Resume failed.");line.ToggleRobotFault(line.Movers[1],"Validation");grip[1]=line.Movers[1].robot.grip.position;carriage[1]=line.Movers[1].carriage.position;phase=2;started=EditorApplication.timeSinceStartup;return;
            }
            if(phase==2)
            {
                if(EditorApplication.timeSinceStartup-started<.3)return;
                report.robotFaultHeld=Vector3.Distance(grip[1],line.Movers[1].robot.grip.position)<.0001f && Vector3.Distance(carriage[1],line.Movers[1].carriage.position)<.0001f;Require(report.robotFaultHeld,"Faulted cell moved before repair.");line.ToggleRobotFault(line.Movers[1],"Validation");phase=3;started=EditorApplication.timeSinceStartup;
            }
            if(line.Failed){Finish(line.Task);return;}
            report.statisticsConserved &= line.StockRemaining+line.WorkInProgress+line.PlacedOutput==12 && line.WorkInProgress+line.PlacedOutput==line.CreatedCount && line.DeliveredCount<=line.PlacedOutput;
            Require(report.statisticsConserved,"Material counts do not conserve stock.");
            if(report.withFaults && phase==3)
            {
                if(pendingAlarm!=null)
                {
                    Require(pendingAlarm.active && line.faults.Blocked(pendingAlarm.kind,pendingAlarm.station),"Wrong response bypassed interlock.");
                    if(EditorApplication.timeSinceStartup<alarmAfter)return;
                    Require(line.ResolveAlarm(pendingAlarm,0,"OriginalComputer"),"Correct alarm response rejected.");report.resolvedAlarms++;pendingAlarm=null;
                }
                var alarm=line.faults.alarms.FirstOrDefault(a=>a.active);
                if(alarm!=null)
                {
                    Require(!line.ResolveAlarm(alarm,1,"OriginalComputer") && alarm.active,"Wrong alarm response accepted.");report.wrongSelections++;pendingAlarm=alarm;alarmAfter=EditorApplication.timeSinceStartup+.3;return;
                }
            }
            if(line.Finished){Finish(null);return;}
            if(EditorApplication.timeSinceStartup-started>900)Finish("Order timed out: "+line.Task);
        }
        catch(Exception error){Finish(error.ToString());}
    }
    static void Finish(string error)
    {
        SessionState.SetBool(Key,false);WorkflowTiming.ValidationStep=0;WorkflowTiming.SetPlaybackSpeed(1);
        var contacts=line?line.GetComponentsInChildren<FactoryClearance>().SelectMany(c=>c.Contacts).ToArray():Array.Empty<string>();report=report??new Report();
        report.finished=line && line.Finished;report.created=line?line.CreatedCount:0;report.delivered=line?line.DeliveredCount:0;report.contacts=contacts.Length;report.contactDetails=contacts.Take(40).ToArray();report.error=error??"";
        report.cellParts=line?line.Movers.Select(m=>line.parts.Count(p=>p.CellId==m.cellId && p.State==FactoryPartState.Output)).ToArray():Array.Empty<int>();report.usedMachines=line?line.stations.Count(s=>s.CompletedCount>0):0;
        if(error==null && line)
        {
            line.ExportRun("OriginalComputer");var snapshot=JsonUtility.FromJson<FactoryRunLog.Snapshot>(File.ReadAllText(Path.Combine(line.Log.DirectoryPath,"snapshot.json")));
            report.snapshotMatched=snapshot.completionVerified && snapshot.robots.Length==3 && snapshot.stations.Length==7 && snapshot.workpieces.Length==12 && snapshot.workpieces.All(p=>p.cell>0 && p.finishedVisible) && snapshot.robots.All(r=>!r.holding && !r.moving && !r.damaged);
        }
        report.passed=error==null && report.finished && report.pausedAll && report.robotFaultHeld && report.originalComputer && report.machineInteraction && report.stockSupported && report.statisticsConserved && report.snapshotMatched && report.collisionSelfCheck && (!report.withFaults || report.resolvedAlarms==2 && report.wrongSelections==2) && report.created==12 && report.delivered==12 && report.usedMachines==7 && report.cellParts.SequenceEqual(new[]{6,3,3}) && report.contacts==0 && line.CompletionError()==null;
        Directory.CreateDirectory("ValidationReports");File.WriteAllText("ValidationReports/layout-12-7-"+(report.withFaults?"fault-":"")+"order.json",JsonUtility.ToJson(report,true));Debug.Log("[Three-cell validation] "+(report.passed?"PASS":"FAIL")+" "+report.error);
        SessionState.SetBool("EPIC.Layout12_7.Faults",false);
        if(SessionState.GetBool("EPIC.Layout12_7.Batch",false)){SessionState.SetBool("EPIC.Layout12_7.Batch",false);EditorApplication.Exit(report.passed?0:2);}
    }
}
