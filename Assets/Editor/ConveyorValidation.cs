using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Runs the actual scene. SessionState keeps the request alive across Play Mode reloads.
[InitializeOnLoad]
public static class ConveyorValidation
{
    const string ActiveKey="EPIC.Validation.Active", BatchKey="EPIC.Validation.Batch";
    const string PassedKey="EPIC.Validation.Passed", ErrorKey="EPIC.Validation.Error";
    const string StartedKey="EPIC.Validation.Started";
    const string SelfCheckKey="EPIC.Validation.SelfCheck";
    const string QueuedKey="EPIC.Validation.Queued", StartupKey="EPIC.Validation.Startup";
    const string ScenePath="Assets/Scenes/RobotMachineGrab.unity";
    enum Phase { WaitFeed, WaitSettle, WaitDoor, Paused, WaitComplete }
    [Serializable] sealed class Report
    {
        public string unityVersion, startedUtc, finishedUtc;
        public string editorStartupLog;
        public bool passed;
        public int completedCycles;
        public List<float> pickupClearanceMetres=new List<float>();
        public int completedCollisionChecks;
        public bool collisionSelfCheckPassed;
        public List<string> checks=new List<string>();
        public List<string> failures=new List<string>();
        public List<string> contacts=new List<string>();
    }
    static Report report;
    static RobotMachiningCycle cycle;
    static ConveyorFeedController conveyor;
    static Phase phase;
    static int round, initialCount;
    static bool checkedPickupGrip;
    static double roundStarted, pauseStarted;
    static Transform[] pausedTransforms;
    static Vector3[] pausedPositions;
    static Quaternion[] pausedRotations;
    static Vector3 previousRaw, previousTread;
    static Vector3 robotBasePosition;
    static Quaternion robotBaseRotation;
    static float robotBaseRailPosition;

    static ConveyorValidation()
    {
        EditorApplication.playModeStateChanged+=OnPlayMode;
        EditorApplication.update+=Tick;
        Application.logMessageReceived+=OnLog;
    }
    [MenuItem("Tools/EPIC/Validate Conveyor And Full Cycle")]
    public static void Run() { Begin(false); }
    // Unity.exe -batchmode -projectPath <project> -executeMethod ConveyorValidation.RunBatch
    // Omit -quit: the validator exits with code 0/1 after Play Mode finishes.
    public static void RunBatch()
    {
        SessionState.SetBool(QueuedKey,true);
        SessionState.SetString(StartupKey,"");
        SessionState.SetString(StartedKey,DateTime.UtcNow.ToString("o"));
        // Let queued editor startup callbacks complete before measuring the scene.
        EditorApplication.delayCall+=()=>EditorApplication.delayCall+=()=>Begin(true);
    }
    static void Begin(bool batch)
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode || SessionState.GetBool(ActiveKey,false))
            throw new InvalidOperationException("Stop Play Mode before starting EPIC validation.");
        if(!batch && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
        SessionState.SetBool(QueuedKey,false);
        if(!batch)SessionState.SetString(StartupKey,"");
        SessionState.SetBool(BatchKey,batch);
        SessionState.SetBool(PassedKey,false);
        SessionState.SetString(ErrorKey,"");
        SessionState.SetBool(SelfCheckKey,false);
        SessionState.SetString(StartedKey,DateTime.UtcNow.ToString("o"));
        SessionState.SetBool(ActiveKey,true);
        try
        {
            EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);
            EditorApplication.isPlaying=true;
        }
        catch(Exception e) { Fail(e.Message); }
    }
    static void OnPlayMode(PlayModeStateChange state)
    {
        if(!SessionState.GetBool(ActiveKey,false))return;
        if(state==PlayModeStateChange.EnteredPlayMode)
        {
            report=new Report {unityVersion=Application.unityVersion,startedUtc=SessionState.GetString(StartedKey,""),editorStartupLog=SessionState.GetString(StartupKey,"")};
            try
            {
                cycle=UnityEngine.Object.FindFirstObjectByType<RobotMachiningCycle>();
                Require(cycle && cycle.robot && cycle.raw && cycle.finished && cycle.machine,"Scene workflow references are missing.");
                conveyor=cycle.conveyor;
                Require(conveyor && conveyor.beltSurface && conveyor.raw==cycle.raw && conveyor.robot==cycle.robot,"Conveyor references do not match the workflow.");
                Require(Time.timeScale==1f,"Validation requires Time.timeScale = 1.");
                report.collisionSelfCheckPassed=SessionState.GetBool(SelfCheckKey,false);
                Require(report.collisionSelfCheckPassed,"Collision query self-check did not pass; collision validation is unavailable.");
                ValidateRails();
                ValidateCentralLayout();
                var structure=FactoryStructureSetup.Check(cycle);
                report.checks.AddRange(structure.checks);
                var chamber=OriginalChamberSetup.Check(cycle);
                Require(chamber.passed,"Chamber internals differ from the supplied FBX.");
                report.checks.Add("Chamber column, spindle, tool and fixture match original FBX positions; external factory layout is preserved.");
                var doorSweep=MachineDoorSetup.CheckSweep(cycle.machine);
                Require(doorSweep.passed,"Door sweep intersects casing, shelf or guide: inspect door-clearance.json.");
                report.checks.Add("201 door sweep samples clear casing, shelves and upper/lower guides.");
                robotBasePosition=cycle.robot.transform.position;
                robotBaseRotation=cycle.robot.transform.rotation;
                robotBaseRailPosition=cycle.rail?cycle.rail.Position:0;
                Require(!cycle.robot.IsDamaged,"Robot must begin repaired.");
                initialCount=cycle.CompletedCount;
                round=0;
                StartRound();
            }
            catch(Exception e) { Fail(e.Message); }
        }
        if(state==PlayModeStateChange.ExitingPlayMode && report!=null && report.finishedUtc==null)
            Finish("Validation interrupted before completion.");
        if(state==PlayModeStateChange.EnteredEditMode)
        {
            bool batch=SessionState.GetBool(BatchKey,false),passed=SessionState.GetBool(PassedKey,false);
            SessionState.SetBool(ActiveKey,false);
            report=null;
            if(batch)EditorApplication.Exit(passed?0:1);
        }
    }
    static void ValidateRails()
    {
        Vector3 forward=conveyor.pickupPosition-conveyor.feedStart;forward.y=0;forward.Normalize();
        for(int i=0;i<2;i++)
        {
            string name=i==0?"Feed guide rail left":"Feed guide rail right";
            var rails=conveyor.GetComponentsInChildren<Transform>(true).Where(t=>t.name==name).ToArray();
            Require(rails.Length==1,"Expected exactly one "+name);
            var rail=rails[0];var box=rail.GetComponent<BoxCollider>();
            Require(box && box.enabled && !box.isTrigger,"Guide rail must have a solid BoxCollider: "+name);
            float end=Vector3.Dot(rail.position-conveyor.feedStart,forward)+rail.TransformVector(Vector3.forward).magnitude*.5f;
            float clearance=Vector3.Dot(conveyor.pickupPosition-conveyor.feedStart,forward)-end;
            Require(clearance>=.299f,"Guide rail leaves less than 300 mm pickup clearance: "+name);
        }
        report.checks.Add("Both solid guide rails exist once and preserve 300 mm pickup clearance.");
        RobotGrabController.ProjectionRange(cycle.raw.transform,Vector3.zero,Vector3.up,out float bottom,out _);
        float beltTop=conveyor.beltSurface.position.y+conveyor.beltSurface.TransformVector(Vector3.up).magnitude*.5f;
        Require(Mathf.Abs(bottom-beltTop)<.003f,"Blank is floating above or penetrating the belt at the feed entrance.");
        Require(Mathf.Abs(conveyor.feedStart.y-conveyor.pickupPosition.y)<.001f,"Feed route must remain on the horizontal belt surface.");
        report.checks.Add("Blank sits on the belt; the delivery route is level.");
    }
    static void StartRound()
    {
        Require(Vector3.Distance(cycle.raw.position,conveyor.feedStart)<.001f && !conveyor.IsReady,"Raw blank was not restaged at the feed entrance.");
        checkedPickupGrip=false;
        roundStarted=EditorApplication.timeSinceStartup;
        phase=round==0?Phase.WaitComplete:round==1?Phase.WaitFeed:round==2?Phase.WaitSettle:Phase.WaitDoor;
        previousRaw=cycle.raw.position;
        Require(conveyor.treadMarkers!=null && conveyor.treadMarkers.Length>0 && conveyor.treadMarkers[0],"Belt tread reference is missing.");
        previousTread=conveyor.treadMarkers[0].position;
        cycle.StartCycle();
        cycle.StartCycle(); // Busy gating must prevent a second concurrent cycle.
    }
    static void ValidateCentralLayout()
    {
        var surface=conveyor.beltSurface;
        Require(Mathf.Abs(surface.TransformVector(Vector3.forward).magnitude-2.95f)<.005f,"Central aisle belt must be 2.95 m long.");
        Vector3 forward=(conveyor.pickupPosition-conveyor.feedStart).normalized;
        Require(Vector3.Angle(forward,Quaternion.Euler(0,25,0)*Vector3.forward)<.1f,"Central line must run parallel to the machine frontage.");
        // Committed RobotMachineGrab pickup reference after layout change 1771f12.
        Require(Vector3.Distance(conveyor.pickupPosition,new Vector3(-.6054542f,1.7823505f,-.98356444f))<.005f,"Pickup station is not at the reference aisle location.");
        var output=GameObject.Find("Finished Parts Table");
        var obstacles=cycle.machine.GetComponentsInChildren<Collider>().Concat(output.GetComponentsInChildren<Collider>()).ToArray();
        Physics.SyncTransforms();
        foreach(var piece in conveyor.GetComponentsInChildren<BoxCollider>())foreach(var obstacle in obstacles)
        {
            bool intersects=Physics.ComputePenetration(piece,piece.transform.position,piece.transform.rotation,obstacle,obstacle.transform.position,obstacle.transform.rotation,out _,out float depth);
            Require(!intersects || depth<=.001f,"Central conveyor intersects "+obstacle.name+": "+piece.name+" depth="+depth);
        }
        report.checks.Add("2.95 m central line follows machine frontage; bed, rails and legs clear machine and output table.");
    }
    static void Tick()
    {
        if(!SessionState.GetBool(ActiveKey,false))
        {
            if(SessionState.GetBool(QueuedKey,false) && DateTime.TryParse(SessionState.GetString(StartedKey,""),out var queued) && (DateTime.UtcNow-queued.ToUniversalTime()).TotalSeconds>180)
                Fail("Timed out waiting for editor startup callbacks.");
            return;
        }
        if(report==null)
        {
            if(DateTime.TryParse(SessionState.GetString(StartedKey,""),out var started) && (DateTime.UtcNow-started.ToUniversalTime()).TotalSeconds>180)
                Fail("Timed out entering Play Mode. Check the Unity compiler and editor log.");
            return;
        }
        if(report.finishedUtc!=null || !EditorApplication.isPlaying)return;
        try
        {
            string error=SessionState.GetString(ErrorKey,"");
            Require(error.Length==0,error);
            if(cycle.machine.IsProcessing)Require(Vector3.Distance(cycle.machine.toolHead.position,cycle.machine.toolRest)<.001f,"Tool head did not return to original FBX machining position.");
            if(cycle.machine.DoorIsOpen || cycle.machine.DoorIsMoving)Require(Vector3.Distance(cycle.machine.toolHead.position,cycle.machine.toolLoading)<.001f,"Door moved before tool head reached loading clearance.");
            Vector3 expectedBase=robotBasePosition;
            if(cycle.rail)
            {
                Require(cycle.rail.Position>=cycle.rail.minimum-.0001f && cycle.rail.Position<=cycle.rail.maximum+.0001f,"Robot carriage left its configured rail travel.");
                expectedBase+=cycle.rail.direction*(cycle.rail.Position-robotBaseRailPosition);
            }
            Require(Vector3.Distance(cycle.robot.transform.position,expectedBase)<.0001f && Quaternion.Angle(cycle.robot.transform.rotation,robotBaseRotation)<.01f,"Robot pedestal left its configured position or orientation.");
            Require(EditorApplication.timeSinceStartup-roundStarted<180,"Cycle timed out.");
            if(conveyor.IsMoving)
            {
                Vector3 direction=(conveyor.pickupPosition-conveyor.feedStart).normalized;
                float length=conveyor.beltSurface.TransformVector(Vector3.forward).magnitude;
                Require(length>.001f,"Belt surface has no usable length.");
                float rawDistance=Vector3.Dot(cycle.raw.position-previousRaw,direction);
                float treadDistance=Vector3.Dot(conveyor.treadMarkers[0].position-previousTread,direction);
                float errorDistance=Mathf.Repeat(treadDistance-rawDistance+length*.5f,length)-length*.5f;
                Require(Mathf.Abs(errorDistance)<.001f,"Belt tread and blank movement are out of sync.");
            }
            if(!checkedPickupGrip && cycle.robot.IsHolding && cycle.raw.transform.parent==cycle.robot.grip && cycle.raw.position.y<conveyor.pickupPosition.y+.015f)
            {
                RobotGrabController.ProjectionRange(cycle.raw.transform,Vector3.zero,Vector3.up,out float blankBottom,out float blankTop);
                foreach(var finger in cycle.robot.fingers)
                {
                    RobotGrabController.ProjectionRange(finger,Vector3.zero,Vector3.up,out float jawBottom,out float jawTop);
                    Require(Mathf.Min(blankTop,jawTop)-Mathf.Max(blankBottom,jawBottom)>=.03f,"Raised pickup has less than 30 mm vertical jaw engagement.");
                }
                checkedPickupGrip=true;
                report.checks.Add("Upper blank grasp retains at least 30 mm vertical jaw engagement.");
                if(round==0)
                {
                    var camera=cycle.robot.viewCamera;
                    var position=camera.transform.position;var rotation=camera.transform.rotation;
                    try
                    {
                        camera.transform.position=conveyor.pickupPosition+new Vector3(-1.25f,.65f,-1.1f);
                        camera.transform.LookAt(conveyor.pickupPosition+Vector3.up*.10f);
                        FactoryConveyorLayout.Capture(camera,"ValidationReports/pickup-clearance.png");
                    }
                    finally {camera.transform.SetPositionAndRotation(position,rotation);}
                }
            }
            if(cycle.PickupClearanceChecks>report.pickupClearanceMetres.Count)
            {
                report.pickupClearanceMetres.Add(cycle.MinimumPickupClearance);
                Require(cycle.MinimumPickupClearance>=.04f,"Pickup leaves less than 40 mm robot/conveyor clearance.");
            }
            previousRaw=cycle.raw.position;previousTread=conveyor.treadMarkers[0].position;
            if(phase==Phase.WaitFeed && conveyor.IsMoving && Vector3.Distance(cycle.raw.position,conveyor.feedStart)>.05f)Pause();
            else if(phase==Phase.WaitSettle && !conveyor.IsMoving && !conveyor.IsReady)Pause();
            else if(phase==Phase.WaitDoor && cycle.machine.DoorIsMoving && Vector3.Distance(cycle.machine.door.position,cycle.machine.doorClosed)>.1f)Pause();
            else if(phase==Phase.Paused)
            {
                for(int i=0;i<pausedTransforms.Length;i++)
                {
                    Require(Vector3.Distance(pausedTransforms[i].localPosition,pausedPositions[i])<.0001f,"Transform moved while damaged: "+pausedTransforms[i].name);
                    Require(Quaternion.Angle(pausedTransforms[i].localRotation,pausedRotations[i])<.05f,"Transform rotated while damaged: "+pausedTransforms[i].name);
                }
                if(round<3)Require(!conveyor.IsReady,"Conveyor became ready while damaged.");
                else Require(cycle.machine.DoorIsMoving && !cycle.machine.DoorIsOpen,"Door loading interlock became ready while opening was paused.");
                if(EditorApplication.timeSinceStartup-pauseStarted>=.5)
                {
                    cycle.robot.ToggleDamage();
                    report.checks.Add(round==1?"Damage pauses delivery and belt; repair resumes.":round==2?"Damage pauses settling; pickup remains blocked until repair.":"Damage freezes door mid-opening; repair resumes along the same track before loading is enabled.");
                    phase=Phase.WaitComplete;
                }
            }
            if(!cycle.robot.IsBusy)
            {
                Require(checkedPickupGrip,"Pickup jaw engagement check was missed.");
                Require(phase==Phase.WaitComplete,"Pause test phase was missed.");
                Require(cycle.CompletedCount==initialCount+round+1,"Cycle recovered or ran more than once instead of completing.");
                Require(!cycle.machine.IsBusy && !cycle.robot.IsHolding && cycle.finished.gameObject.activeInHierarchy,"Cycle did not release the finished part or clear its busy state.");
                report.completedCycles=round+1;
                Require(report.contacts.Count==0,"Collision contacts detected during the cycle; inspect this report before continuing.");
                report.checks.Add("Cycle "+(round+1)+" completed; duplicate start ignored.");
                if(++round<4)StartRound();else Finish(null);
            }
        }
        catch(Exception e) { Fail(e.Message); }
    }
    static void Pause()
    {
        cycle.robot.ToggleDamage();
        var transforms=new List<Transform>(cycle.robot.GetComponentsInChildren<Transform>(true));
        transforms.Add(cycle.raw.transform);transforms.Add(cycle.machine.door);transforms.Add(cycle.machine.carriage);
        if(cycle.machine.toolHead)transforms.Add(cycle.machine.toolHead);
        if(conveyor.treadMarkers!=null)transforms.AddRange(conveyor.treadMarkers.Where(t=>t));
        pausedTransforms=transforms.Where(t=>t).Distinct().ToArray();
        pausedPositions=pausedTransforms.Select(t=>t.localPosition).ToArray();
        pausedRotations=pausedTransforms.Select(t=>t.localRotation).ToArray();
        pauseStarted=EditorApplication.timeSinceStartup;
        phase=Phase.Paused;
    }
    static void OnLog(string condition,string stackTrace,LogType type)
    {
        if(SessionState.GetBool(QueuedKey,false) && (type==LogType.Error || type==LogType.Exception || type==LogType.Assert))
            SessionState.SetString(StartupKey,SessionState.GetString(StartupKey,"")+condition+"\n"+stackTrace+"\n");
        if(!SessionState.GetBool(ActiveKey,false) || (report!=null && report.finishedUtc!=null))return;
        if(condition.Contains("CLEARANCE QUERY SELF CHECK: True"))SessionState.SetBool(SelfCheckKey,true);
        if(report!=null && condition.StartsWith("[Machining] FULL CYCLE CHECK:"))report.completedCollisionChecks++;
        if(type==LogType.Error || type==LogType.Exception || type==LogType.Assert ||
            condition.Contains("CLEARANCE QUERY SELF CHECK: False") || condition.Contains("CLEARANCE QUERY OVERFLOW"))
            SessionState.SetString(ErrorKey,condition+"\n"+stackTrace);
        if(report!=null && condition.StartsWith("[Machining] FULL CONTACT:"))report.contacts.Add(condition);
    }
    static void Require(bool condition,string message) { if(!condition)throw new InvalidOperationException(message); }
    static void Fail(string message) { Finish(message); }
    static void Finish(string failure)
    {
        if(report==null)report=new Report {unityVersion=Application.unityVersion,startedUtc=SessionState.GetString(StartedKey,"")};
        if(report.finishedUtc!=null)return;
        SessionState.SetBool(QueuedKey,false);
        if(!string.IsNullOrEmpty(failure))report.failures.Add(failure);
        string runtimeError=SessionState.GetString(ErrorKey,"");
        if(runtimeError.Length>0 && !report.failures.Contains(runtimeError))report.failures.Add(runtimeError);
        if(report.contacts.Count>0)report.failures.Add("Robot/workpiece collision contacts detected; inspect contacts in this report.");
        if(report.pickupClearanceMetres.Count!=4)report.failures.Add("Expected four measured pickup clearance checks.");
        if(report.completedCollisionChecks!=4)report.failures.Add("Expected four completed full-cycle collision checks.");
        report.passed=report.completedCycles==4 && report.failures.Count==0;
        report.finishedUtc=DateTime.UtcNow.ToString("o");
        SessionState.SetBool(PassedKey,report.passed);
        string directory=Path.GetFullPath("ValidationReports");Directory.CreateDirectory(directory);
        string path=Path.Combine(directory,"conveyor-validation.json");
        File.WriteAllText(path,JsonUtility.ToJson(report,true));
        Debug.Log("[EPIC Validation] "+(report.passed?"PASS":"FAIL")+". Report: "+path);
        if(EditorApplication.isPlaying)EditorApplication.isPlaying=false;
        else if(!EditorApplication.isPlayingOrWillChangePlaymode)
        {
            SessionState.SetBool(ActiveKey,false);
            if(SessionState.GetBool(BatchKey,false))EditorApplication.Exit(1);
        }
    }
}
