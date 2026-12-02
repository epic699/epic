using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

// Exercise real scene components with isolated Input System devices.
[InitializeOnLoad]
public static class FactoryExperienceValidation
{
    static double runAfter=-1;
    const string Key="EPIC.ExperienceValidation";
    static FactoryExperienceValidation()
    {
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
        var mouse=InputSystem.AddDevice<Mouse>();
        var keyboard=InputSystem.AddDevice<Keyboard>();
        string failure=null;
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
            var terminal=GameObject.Find("Computer screen");Require(terminal,"Computer terminal is missing.");
            walker.SetFirstPerson(true);
            var controller=walker.GetComponent<CharacterController>();controller.enabled=false;
            var spawn=walker.transform.position;var rotationBefore=walker.transform.rotation;
            var headRotation=walker.head.localRotation;
            walker.transform.position=terminal.transform.position-terminal.transform.forward*1.2f-Vector3.up*1.4f;
            walker.firstPersonCamera.transform.LookAt(terminal.transform.position);
            Physics.SyncTransforms();
            var interaction=walker.GetComponent<FactoryPlayerInteraction>();
            InputSystem.QueueStateEvent(keyboard,new KeyboardState(UnityEngine.InputSystem.Key.E));InputSystem.Update();Call(interaction,"Update");
            Require(walker.InteractionOpen && Cursor.lockState==CursorLockMode.None,"Computer E interaction did not release cursor/open controls.");
            interaction.Close();Require(!walker.InteractionOpen && Cursor.lockState==CursorLockMode.Locked,"Closing computer did not restore first-person control.");
            walker.transform.SetPositionAndRotation(spawn,rotationBefore);walker.head.localRotation=headRotation;controller.enabled=true;
            Require(Resources.Load<Texture2D>("FactoryAppearance/ConcreteFloor02"),"Floor texture was not imported.");
            walker.SetFirstPerson(false);Call(view,"View",0);
            var type=typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");EditorWindow.GetWindow(type).Focus();
        }
        catch(Exception e){failure=e.ToString();Debug.LogException(e);}
        finally{InputSystem.RemoveDevice(mouse);InputSystem.RemoveDevice(keyboard);}
        Directory.CreateDirectory("ValidationReports");
        File.WriteAllText("ValidationReports/experience-validation.json","{\"passed\":"+(failure==null?"true":"false")+",\"failure\":\""+(failure??"").Replace("\\","\\\\").Replace("\"","\\\"").Replace("\r","").Replace("\n","\\n")+"\"}");
        Debug.Log("[Experience validation] "+(failure==null?"PASS: top-view zoom/rotation/pan, terminal open/close, floor import.":"FAIL: "+failure));
    }
}
