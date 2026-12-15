using System;
using System.IO;
using UnityEngine;
using UnityEditor;
[InitializeOnLoad]
public static class FactoryRouteDemoValidation
{
 static FactoryRouteDemoValidation(){EditorApplication.update+=Tick;}
 static double deadline;
 static bool started,delayed;
 public static void Run(){
 UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/Scenes/FactoryLayout.unity");
 SessionState.SetBool("RouteTest",true);EditorApplication.EnterPlaymode();
 }
 static void Tick(){
 if(!SessionState.GetBool("RouteTest",false)||!Application.isPlaying)return;
 EditorApplication.QueuePlayerLoopUpdate();
 var l=UnityEngine.Object.FindAnyObjectByType<FactoryProductionLine>();
 if(!l||l.Log==null)return;
 var demo=l.GetComponent<FactoryRouteDemo>();
 if(!started){
 started=true;deadline=EditorApplication.timeSinceStartup+420;
 l.Target=1;l.Dispatch.Tickets[0].Jobs.RemoveRange(1,l.Dispatch.Tickets[0].Jobs.Count-1);
 WorkflowTiming.ValidationStep=.1f;WorkflowTiming.SetPlaybackSpeed(3);
 foreach(var c in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None))c.enabled=false;
 demo.StartDemo();
 }
 if(demo.Operations>0&&!delayed){
 delayed=true;demo.Delay();
 l.Dispatch.Add(1,true);
 var m=l.AllStations[0];m.SetMaintenance(true);
 }
 if(l.Failed || (!demo.Busy && started) || EditorApplication.timeSinceStartup>deadline){
 Directory.CreateDirectory("ValidationReports");
 File.WriteAllText("ValidationReports/route-demo.txt",$"{l.Finished}\n{l.CompletionError()}\n{demo.Status}\ntarget={l.Target} inspection={l.Inspection.Detected} commandFailures={l.Inspection.CommandFailures} ops={demo.Operations} delivered={l.Products.Records.Count} travel={demo.TravelSeconds} waiting={demo.WaitingSeconds}\n{l.Task}");
 SessionState.SetBool("RouteTest",false);
 EditorApplication.Exit(l.Finished && l.CompletionError()==null && demo.Operations==4 && l.Inspection.Detected==0 &&
     l.Inspection.CommandFailures==0 && l.Commands.FailedCount==0 && l.Products.Records.Count==2?0:1);
 }
 }
}
