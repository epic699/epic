using UnityEditor;
using UnityEngine;
using System.IO;
using System.Linq;
[InitializeOnLoad]
public static class FactoryScheduleSwitchValidation {
 static int step,lastFrame=-1;
 static string trace="";
 static FactoryScheduleSwitchValidation(){ EditorApplication.update+=Tick; }
 public static void Run(){
  if(!Application.isBatchMode)return;
  UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/Scenes/FactoryLayout.unity");
  SessionState.SetBool("EPIC.Schedule.SwitchBatch",true);
  EditorApplication.EnterPlaymode();
 }
 static void Check(bool ok,string msg){if(!ok)throw new System.Exception(msg);trace+=msg+" OK\n";}
 static void Tick(){
  if(!SessionState.GetBool("EPIC.Schedule.SwitchBatch",false)||!Application.isPlaying)return;
  EditorApplication.QueuePlayerLoopUpdate();
  var l=Object.FindAnyObjectByType<FactoryProductionLine>();
  if(!l||l.Log==null)return;
  if(Time.frameCount==lastFrame)return;lastFrame=Time.frameCount;
  try{
    var d=l.Dispatch;
    var m=l.AllStations[0];
    if(step==0){
      Check(l.SetFaultExercise(false)&&l.StartOrder(),"start");
      Check(d.Add(1,true)!=null,"urgent");
      var input=FactorySchedulePanel.Snapshot(l);
      var rules=FactorySchedule.Baselines();
      Check(d.Apply(FactorySchedule.Run(input,rules[0]))==13 && d.Next.Code=="MO-001-01","SPT");
      Check(d.Apply(FactorySchedule.Run(input,rules[1]))==13 && d.Next.Code=="MO-002-01","EDD");
      m.SetMaintenance(true);
      Check(m.Maintenance,"maintenance");
    }
    if(step==10){
      Check(d.Tickets.SelectMany(t=>t.Jobs).All(j=>j.Station && j.Station!=m),"redispatch");
      m.SetMaintenance(false);
      Check(!m.HasFault,"restore");
      d.Priority(d.Tickets[1]);
    }
    if(step==20){
      trace+=$"next {d.Next.Code} active {d.ActiveRule?.name} urgent {d.Tickets[1].Urgent} {l.Task} {l.LastCommandMessage}\n";
      Check(d.Next.Code=="MO-001-01"&&d.ActiveRule.name=="EDD-v1","priority");
      Finish(0);
    }
    step++;
  }catch(System.Exception e){trace+=e.ToString();Finish(1);}
 }
 static void Finish(int code){
  Directory.CreateDirectory("ValidationReports");
  File.WriteAllText("ValidationReports/switch.txt",trace);
  SessionState.SetBool("EPIC.Schedule.SwitchBatch",false);
  if(Application.isBatchMode)EditorApplication.Exit(code);
 }
}
