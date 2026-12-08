using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// Passive desktop check: never inject devices, events, or camera movement.
[InitializeOnLoad] public static class FactoryMouseCameraValidation
{
    [Serializable] sealed class Report
    {
        public bool passed,topViewSelected,rotationObserved,zoomObserved,panObserved,dragReleased,productionUnchanged;
        public bool legacyInputEnabled,inputSystemEnabled,testedWhilePaused;
        public float rotationDegrees,initialSize,currentSize,panDistance;
        public Vector3 cameraPosition,cameraEuler;
        public int activeCameraCount;
        public Vector3 renderedPosition,renderedEuler;
        public bool renderedTopView;
        public string validatedUtc,validationMode="Desktop native mouse orbit and wheel zoom; passive observation, pan recorded only if exercised";
    }
    const string Key="EPIC.NativeMouseValidation";
    static double startAfter=-1;
    static FactoryLayoutView view;
    static FactoryProductionLine line;
    static Quaternion initialRotation;
    static Vector3 initialFocus;
    static Report report;
    static string previousJson;
    static readonly FieldInfo DragButton=typeof(FactoryLayoutView).GetField("dragButton",BindingFlags.Instance|BindingFlags.NonPublic);
    static FactoryMouseCameraValidation()
    {
        EditorApplication.update+=Tick;
        RenderPipelineManager.endCameraRendering+=(context,camera)=>
        {
            if(report!=null && view && camera==view.GetComponent<Camera>())
            {report.renderedPosition=camera.transform.position;report.renderedEuler=camera.transform.eulerAngles;report.renderedTopView=camera.orthographic;}
        };
        EditorApplication.playModeStateChanged+=state=>
        {
            if(state==PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(Key,false))startAfter=EditorApplication.timeSinceStartup+2;
            if(state==PlayModeStateChange.ExitingPlayMode){SessionState.SetBool(Key,false);startAfter=-1;report=null;Time.timeScale=1;}
        };
    }
    [MenuItem("EPIC/展示俯视鼠标交互验收")]
    public static void Run()
    {
        if(Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode)return;
        SessionState.SetBool(Key,true);EditorSceneManager.OpenScene(FactoryLayout12_7Builder.ScenePath);EditorApplication.isPlaying=true;
    }
    static void Tick()
    {
        if(!SessionState.GetBool(Key,false) || !EditorApplication.isPlaying)return;
        if(startAfter>0)
        {
            if(EditorApplication.timeSinceStartup<startAfter)return;startAfter=-1;
            var walker=UnityEngine.Object.FindFirstObjectByType<FirstPersonWalker>();walker.SetFirstPerson(false);
            view=walker.overviewCamera.GetComponent<FactoryLayoutView>();line=UnityEngine.Object.FindFirstObjectByType<FactoryProductionLine>();
            report=new Report{testedWhilePaused=true,validatedUtc=DateTime.UtcNow.ToString("o")};
#if ENABLE_LEGACY_INPUT_MANAGER
            report.legacyInputEnabled=true;
#endif
#if ENABLE_INPUT_SYSTEM
            report.inputSystemEnabled=true;
#endif
            Time.timeScale=0;previousJson=null;
            var type=typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");EditorWindow.GetWindow(type).Focus();
        }
        if(report==null || !view)return;
        var camera=view.GetComponent<Camera>();
        if(!report.topViewSelected && camera.orthographic)
        {
            report.topViewSelected=true;initialRotation=view.transform.rotation;initialFocus=view.focus;report.initialSize=camera.orthographicSize;
        }
        if(report.topViewSelected)
        {
            report.rotationDegrees=Quaternion.Angle(initialRotation,view.transform.rotation);
            report.rotationObserved |= report.rotationDegrees>5;
            report.zoomObserved |= Mathf.Abs(camera.orthographicSize-report.initialSize)>.1f;
            report.panDistance=Vector3.Distance(initialFocus,view.focus);report.panObserved |= report.panDistance>.03f;
        }
        report.activeCameraCount=Camera.allCamerasCount;
        report.currentSize=camera.orthographicSize;report.cameraPosition=view.transform.position;report.cameraEuler=view.transform.eulerAngles;
        report.dragReleased=(int)DragButton.GetValue(view)<0;
        report.productionUnchanged=!line.Running && line.CreatedCount==0 && !line.mover.robot.IsDamaged;
        report.passed=report.activeCameraCount==1 && report.renderedTopView && Vector3.Distance(report.renderedPosition,view.transform.position)<.001f && report.legacyInputEnabled && report.inputSystemEnabled && report.topViewSelected && report.rotationObserved && report.zoomObserved && report.dragReleased && report.productionUnchanged;
        if(report.passed)Time.timeScale=1;
        var json=JsonUtility.ToJson(report,true);
        if(json==previousJson)return;previousJson=json;
        Directory.CreateDirectory("ValidationReports");File.WriteAllText("ValidationReports/mouse-camera-validation.json",json);
    }
}
