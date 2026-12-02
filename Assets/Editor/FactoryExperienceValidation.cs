using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

// Exercise real scene components with isolated Input System devices.
[InitializeOnLoad]
public static class FactoryExperienceValidation
{
    [Serializable] sealed class Report
    {
        public bool passed;
        public string failure,validatedUtc;
        public string[] checks;
    }
    static double runAfter=-1,renderDeadline=-1;
    static bool renderedFirstPerson;
    static FirstPersonWalker awaitingWalker;
    static Report pendingReport;
    const string Key="EPIC.ExperienceValidation";
    static FactoryExperienceValidation()
    {
        RenderPipelineManager.endCameraRendering+=(context,camera)=>
        {
            if(awaitingWalker && camera==awaitingWalker.firstPersonCamera)renderedFirstPerson=true;
        };
        EditorApplication.playModeStateChanged+=state=>
        {
            if(state==PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(Key,false))
                runAfter=EditorApplication.timeSinceStartup+2;
        };
    }
    [InitializeOnLoadMethod]
    static void TickRegistration()
    {
        EditorApplication.update+=()=>
        {
            if(renderDeadline>0 && (renderedFirstPerson || EditorApplication.timeSinceStartup>renderDeadline))
            {
                renderDeadline=-1;
                if(!renderedFirstPerson){pendingReport.passed=false;pendingReport.failure="First-person camera did not render after view switch.";}
                if(awaitingWalker)awaitingWalker.SetFirstPerson(false);
                awaitingWalker=null;SaveReport(pendingReport);
            }
            if(runAfter<0 || EditorApplication.timeSinceStartup<runAfter)return;
            runAfter=-1;Check();
        };
    }
    [MenuItem("EPIC/验证并展示场景交互")]
    public static void Run()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode)return;
        SessionState.SetBool(Key,true);
        EditorSceneManager.OpenScene("Assets/Scenes/FactoryLayout.unity");
        EditorApplication.isPlaying=true;
    }
    static object Call(object component,string method,params object[] args)=>component.GetType().GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(component,args);
    static void Require(bool condition,string message){if(!condition)throw new Exception(message);}
    static void Check()
    {
        SessionState.SetBool(Key,false);
        var originalMouse=Mouse.current;var originalKeyboard=Keyboard.current;
        var mouse=InputSystem.AddDevice<Mouse>();
        var keyboard=InputSystem.AddDevice<Keyboard>();
        string failure=null;
        GameObject isolatedCamera=null;
        try
        {
            var walker=UnityEngine.Object.FindFirstObjectByType<FirstPersonWalker>();
            var line=UnityEngine.Object.FindFirstObjectByType<FactoryProductionLine>();
            var view=walker.overviewCamera.GetComponent<FactoryLayoutView>();
            walker.SetFirstPerson(false);Call(view,"View",1);
            float size=walker.overviewCamera.orthographicSize;
            var position=new Vector2(Screen.width*.5f,Screen.height*.5f);
            InputSystem.QueueStateEvent(mouse,new MouseState{position=position,scroll=new Vector2(0,120)});InputSystem.Update();Call(view,"LateUpdate");
            Require(walker.overviewCamera.orthographicSize<size,"Top view zoom did not change orthographic size.");
            var rotation=view.transform.rotation;
            InputSystem.QueueStateEvent(mouse,new MouseState{position=position,delta=new Vector2(90,0),buttons=2});InputSystem.Update();Call(view,"LateUpdate");
            Require(Quaternion.Angle(rotation,view.transform.rotation)>1,"Top view rotation did not respond.");
            var focus=view.focus;
            InputSystem.QueueStateEvent(mouse,new MouseState{position=position,delta=new Vector2(70,30),buttons=4});InputSystem.Update();Call(view,"LateUpdate");
            Require(Vector3.Distance(focus,view.focus)>.01f,"Top view pan did not respond.");
            // The single-cell demo used to disable its orbit script in top view.
            isolatedCamera=new GameObject("Single-cell camera regression check");
            isolatedCamera.AddComponent<Camera>().enabled=false;
            isolatedCamera.transform.position=new Vector3(-4,4,-4);
            var orbit=isolatedCamera.AddComponent<RobotOrbitCamera>();
            var perspective=isolatedCamera.transform.position;
            orbit.SetTopView(true);
            var topCamera=isolatedCamera.GetComponent<Camera>();size=topCamera.orthographicSize;
            InputSystem.QueueStateEvent(mouse,new MouseState{position=position,scroll=new Vector2(0,120)});InputSystem.Update();Call(orbit,"LateUpdate");
            Require(orbit.enabled && topCamera.orthographicSize<size,"Single-cell top view zoom failed.");
            rotation=orbit.transform.rotation;
            InputSystem.QueueStateEvent(mouse,new MouseState{position=position,delta=new Vector2(90,0),buttons=2});InputSystem.Update();Call(orbit,"LateUpdate");
            Require(Quaternion.Angle(rotation,orbit.transform.rotation)>1,"Single-cell top view rotation failed.");
            focus=orbit.focus;
            InputSystem.QueueStateEvent(mouse,new MouseState{position=position,delta=new Vector2(70,30),buttons=4});InputSystem.Update();Call(orbit,"LateUpdate");
            Require(Vector3.Distance(focus,orbit.focus)>.01f,"Single-cell top view pan failed.");
            orbit.SetTopView(false);Require(!topCamera.orthographic && Vector3.Distance(perspective,orbit.transform.position)<.001f,"Single-cell perspective restoration failed.");
            var terminal=GameObject.Find("Computer screen");Require(terminal,"Computer terminal is missing.");
            walker.SetFirstPerson(true);
            var controller=walker.GetComponent<CharacterController>();controller.enabled=false;
            var spawn=walker.transform.position;var rotationBefore=walker.transform.rotation;
            var headRotation=walker.head.localRotation;var headPosition=walker.head.localPosition;
            walker.transform.position=terminal.transform.position-terminal.transform.forward*1.2f-Vector3.up*1.4f;
            walker.firstPersonCamera.transform.LookAt(terminal.transform.position);
            Physics.SyncTransforms();
            var interaction=walker.GetComponent<FactoryPlayerInteraction>();
            InputSystem.QueueStateEvent(keyboard,new KeyboardState(UnityEngine.InputSystem.Key.E));InputSystem.Update();Call(interaction,"Update");
            Require(walker.InteractionOpen && Cursor.lockState==CursorLockMode.None,"Computer E interaction did not release cursor/open controls.");
            interaction.Close();Require(!walker.InteractionOpen && Cursor.lockState==CursorLockMode.Locked,"Closing computer did not restore first-person control.");
            // Verify a real machine collider opens that machine's monitor.
            bool machineOpened=false;
            foreach(var collider in line.stations[0].machine.GetComponentsInChildren<Collider>())
            {
                if(!collider.enabled || !collider.gameObject.activeInHierarchy)continue;
                foreach(var direction in new[]{Vector3.forward,Vector3.back,Vector3.left,Vector3.right})
                {
                    var point=collider.ClosestPoint(collider.bounds.center+direction*5);
                    walker.head.position=point+direction*.6f;walker.head.LookAt(point);Physics.SyncTransforms();
                    InputSystem.QueueStateEvent(keyboard,new KeyboardState());InputSystem.Update();
                    InputSystem.QueueStateEvent(keyboard,new KeyboardState(UnityEngine.InputSystem.Key.E));InputSystem.Update();Call(interaction,"Update");
                    machineOpened=walker.InteractionOpen && line.GetComponent<FactoryMachinePanel>().selected==0;
                    interaction.Close();
                    if(machineOpened)break;
                }
                if(machineOpened)break;
            }
            Require(machineOpened,"Machine E interaction did not select the correct station.");
            line.StartOrder();Require(line.Running,"Console start command failed.");
            line.SetPaused(true);Require(line.Paused && Time.timeScale==0,"Console pause command failed.");
            line.SetPaused(false);Require(!line.Paused && Time.timeScale==1,"Console resume command failed.");
            walker.transform.SetPositionAndRotation(spawn,rotationBefore);walker.head.localPosition=headPosition;walker.head.localRotation=headRotation;controller.enabled=true;
            Require(Resources.Load<Texture2D>("FactoryAppearance/ConcreteFloor02"),"Floor texture was not imported.");
            walker.SetFirstPerson(false);Call(view,"View",0);
            var type=typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");EditorWindow.GetWindow(type).Focus();
        }
        catch(Exception e){failure=e.ToString();Debug.LogException(e);}
        finally
        {
            if(failure!=null)
            {
                var player=UnityEngine.Object.FindFirstObjectByType<FirstPersonWalker>();
                if(player){player.GetComponent<CharacterController>().enabled=true;player.SetFirstPerson(false);}
                Time.timeScale=1;
            }
            if(isolatedCamera)UnityEngine.Object.Destroy(isolatedCamera);InputSystem.RemoveDevice(mouse);InputSystem.RemoveDevice(keyboard);
            if(originalMouse!=null && originalMouse.added)originalMouse.MakeCurrent();
            if(originalKeyboard!=null && originalKeyboard.added)originalKeyboard.MakeCurrent();
        }
        Directory.CreateDirectory("ValidationReports");
        var report=new Report{passed=failure==null,failure=failure??"",validatedUtc=DateTime.UtcNow.ToString("o"),
            checks=failure==null?new[]{"Factory orthographic zoom, rotation and pan","Single-cell orbit zoom, rotation, pan and perspective restoration","Computer E interaction and cursor restoration","Machine E interaction selects correct station","Production start, pause and resume","First-person camera renders after view switch","Floor texture import"}:new string[0]};
        if(report.passed)
        {
            pendingReport=report;renderedFirstPerson=false;
            awaitingWalker=UnityEngine.Object.FindFirstObjectByType<FirstPersonWalker>();
            awaitingWalker.SetFirstPerson(true);renderDeadline=EditorApplication.timeSinceStartup+10;
        }
        else SaveReport(report);
    }
    static void SaveReport(Report report)
    {
        File.WriteAllText("ValidationReports/experience-validation.json",JsonUtility.ToJson(report,true));
        Debug.Log("[Experience validation] "+(report.passed?"PASS: camera controls, first-person rendering, computer/machine interactions and start/pause/resume.":"FAIL: "+report.failure));
    }
}
