using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Stop real Play sessions, then inspect disk after the scene objects have gone away.
[InitializeOnLoad] public static class FactoryExitValidation
{
    const string Key="EPIC.ExitValidation";
    static readonly string[] Modes={"Idle","Running","Paused","SafetyStopped","Finished","PausedSnapshotLocked"};
    [Serializable] sealed class Evidence{public string mode,runId;public int created,delivered;public bool passed;}
    [Serializable] sealed class Report{public bool passed;public string validatedUtc,error;public List<Evidence> runs=new List<Evidence>();}
    static Report report;
    static FactoryProductionLine line;
    static FactoryRunLog log;
    static FactoryRunLog.Entry[] before;
    static int round,phase,created,delivered,stock;
    static string state,task;
    static float elapsed,workflow;
    static FileStream locked;
    static byte[] oldSnapshot;
    static double started;
    static FactoryExitValidation()
    {
        EditorApplication.update+=Tick;
        EditorApplication.playModeStateChanged+=change=>
        {
            if(change==PlayModeStateChange.ExitingPlayMode && SessionState.GetBool(Key,false) && phase==2)
            {
                state=line.Status;task=line.Task;created=line.CreatedCount;delivered=line.DeliveredCount;stock=line.StockRemaining;
                elapsed=line.Elapsed;workflow=line.WorkflowElapsed;
                line.Record("ExitProbe","ExitValidation","Line","Last operation before stopping Play");before=log.Events.ToArray();
            }
        };
    }
    static void Require(bool condition,string message){if(!condition)throw new Exception(message);}
    [MenuItem("EPIC/验证退出播放自动保存")]
    public static void Run()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode)return;
        report=new Report{validatedUtc=DateTime.UtcNow.ToString("o")};round=phase=0;started=EditorApplication.timeSinceStartup;
        SessionState.SetBool(Key,true);Enter();
    }
    public static void RunBatch(){SessionState.SetBool(Key+".Batch",true);Run();}
    static void Enter()
    {
        line=null;log=null;phase=0;EditorSceneManager.OpenScene("Assets/Scenes/FactoryLayout.unity");EditorApplication.isPlaying=true;
    }
    static void Prepare()
    {
        string mode=Modes[round];log=line.Log;
        if(round>0)Require(log.RunId!=report.runs[round-1].runId,"A new Play session reused the previous run ID.");
        Require(line.SetFaultExercise(false,"ExitValidation") && line.SetSpeed(3,"ExitValidation"),"Could not set up exit fixture.");
        if(mode!="Idle")
        {
            if(mode=="Finished"){line.Target=1;line.GetComponent<FactoryClearance>().enabled=true;WorkflowTiming.ValidationStep=.04f;}
            Require(line.StartOrder("ExitValidation"),"Could not start exit fixture.");
            if(mode.StartsWith("Paused"))Require(line.SetPaused(true,"ExitValidation"),"Could not pause exit fixture.");
            if(mode=="SafetyStopped")line.Halt("验证：安全停止后退出播放");
        }
        if(mode=="Finished"){phase=1;return;}
        Stop();
    }
    static void Stop()
    {
        if(Modes[round]=="PausedSnapshotLocked")
        {
            Require(log.Export(),"Could not create locked checkpoint fixture.");
            string path=Path.Combine(log.DirectoryPath,"snapshot.json");oldSnapshot=File.ReadAllBytes(path);
            locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        }
        phase=2;EditorApplication.isPlaying=false;
    }
    static void CheckSaved()
    {
        string path=Path.Combine(log.DirectoryPath,"snapshot.json");
        if(locked==null)Require(File.Exists(path),"Stopping Play did not create a final snapshot.");
        var journal=File.ReadAllLines(Path.Combine(log.DirectoryPath,"events.jsonl")).Select(row=>JsonUtility.FromJson<FactoryRunLog.Entry>(row)).ToArray();
        Require(journal.Length==before.Length+1 && journal.Last().eventType=="RunExited" && journal.Last().source=="UnityLifecycle" && journal.Count(e=>e.eventType=="RunExited")==1,"Exit event was lost or duplicated.");
        Require(journal.Take(before.Length).Select(JsonUtility.ToJson).SequenceEqual(before.Select(JsonUtility.ToJson)),"Exit changed the preceding evidence.");
        Require(journal.All(e=>e.runId==log.RunId) && journal.Count(e=>e.eventType=="OrderCompleted")== (state=="Finished"?1:0),"Exit invented order completion or mixed run IDs.");
        if(locked!=null)
        {
            Require(!string.IsNullOrEmpty(log.LastError) && oldSnapshot.SequenceEqual(File.ReadAllBytes(path)),"Failed exit save hid its error or damaged the previous snapshot.");
            locked.Dispose();locked=null;
        }
        else
        {
            var saved=JsonUtility.FromJson<FactoryRunLog.Snapshot>(File.ReadAllText(path));
            var exit=journal.Last();
            Require(saved.runId==log.RunId && saved.state==state && saved.task==task && saved.created==created && saved.delivered==delivered && saved.stockRemaining==stock && saved.runningSeconds==exit.runningSeconds && saved.workflowSeconds==exit.workflowSeconds,"Exit saved a stale or destroyed scene state.");
            // Unity can finish one running frame between ExitingPlayMode and OnApplicationQuit.
            Require(saved.runningSeconds>=elapsed && saved.workflowSeconds>=workflow && (state=="Running" || (saved.runningSeconds==elapsed && saved.workflowSeconds==workflow)),"Exit lost elapsed time or advanced a frozen run.");
            Require(saved.events.Select(JsonUtility.ToJson).SequenceEqual(journal.Select(JsonUtility.ToJson)) && saved.completionVerified==(state=="Finished") && string.IsNullOrEmpty(log.LastError),"Final snapshot does not reconcile with the journal.");
            var metadata=JsonUtility.FromJson<FactoryRunLog.RunContext>(File.ReadAllText(Path.Combine(log.DirectoryPath,"metadata.json")));
            Require(JsonUtility.ToJson(metadata)==JsonUtility.ToJson(saved.context),"Exit changed the pinned metadata.");
        }
        Require(Time.timeScale==1,"Exiting a paused/stopped run leaked the pause scale.");
        report.runs.Add(new Evidence{mode=Modes[round],runId=log.RunId,created=created,delivered=delivered,passed=true});
        round++;if(round==Modes.Length)Finish(null);else Enter();
    }
    static void Tick()
    {
        if(!SessionState.GetBool(Key,false))return;
        try
        {
            if(EditorApplication.timeSinceStartup-started>300)throw new Exception("Exit validation timed out.");
            if(phase==2 && !EditorApplication.isPlayingOrWillChangePlaymode){CheckSaved();return;}
            if(!EditorApplication.isPlaying)return;
            if(phase==0){line=UnityEngine.Object.FindFirstObjectByType<FactoryProductionLine>();if(line && line.Log!=null)Prepare();}
            else if(phase==1)
            {
                Require(!line.Failed,"Completion fixture stopped: "+line.Task);if(!line.Finished)return;
                Require(line.DeliveredCount==1 && line.CompletionError()==null && line.GetComponent<FactoryClearance>().Contacts.Count==0,"Completion fixture did not finish cleanly.");Stop();
            }
        }
        catch(Exception error){Finish(error.ToString());}
    }
    static void Finish(string error)
    {
        locked?.Dispose();locked=null;SessionState.SetBool(Key,false);WorkflowTiming.ValidationStep=0;
        report.passed=error==null;report.error=error??"";Directory.CreateDirectory("ValidationReports");
        File.WriteAllText("ValidationReports/exit-validation.json",JsonUtility.ToJson(report,true));Debug.Log("[Exit validation] "+(report.passed?"PASS":"FAIL")+" "+report.error);
        if(SessionState.GetBool(Key+".Batch",false)){SessionState.SetBool(Key+".Batch",false);EditorApplication.Exit(report.passed?0:2);}
    }
}
