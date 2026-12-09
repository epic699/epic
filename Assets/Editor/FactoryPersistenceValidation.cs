using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Lock real checkpoint files; no mock filesystem or altered production directories.
[InitializeOnLoad] public static class FactoryPersistenceValidation
{
    const string Key="EPIC.PersistenceValidation";
    [Serializable] sealed class Check{public string name;public bool passed;}
    [Serializable] sealed class Report{public bool passed;public string validatedUtc,error;public List<Check> checks=new List<Check>();}
    static FactoryPersistenceValidation(){EditorApplication.update+=Tick;}
    static void Require(bool condition,string message){if(!condition)throw new Exception(message);}
    static void CheckFiles(FactoryProductionLine line,Report report)
    {
        string directory=line.Log.DirectoryPath;
        Require(line.Log.Export(),"Initial export failed.");
        foreach(string file in new[]{"events.jsonl","metadata.json","snapshot.json"})
        {
            string path=Path.Combine(directory,file);byte[] original=File.ReadAllBytes(path);
            using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                line.Record("PersistenceProbe","Validation","Line","Locked "+file);
                bool accepted=line.ExportRun("PersistenceValidation");
                report.checks.Add(new Check{name="Locked "+file+" refuses export and retains storage warning",passed=!accepted && !line.LastCommandAccepted && !string.IsNullOrEmpty(line.Log.LastError)});
                report.checks.Add(new Check{name="Locked "+file+" retains its previous valid bytes",passed=original.SequenceEqual(File.ReadAllBytes(path))});
            }
            Require(line.Log.Export(),"Retry failed after releasing "+file);
            var rows=File.ReadAllLines(Path.Combine(directory,"events.jsonl")).Select(row=>JsonUtility.FromJson<FactoryRunLog.Entry>(row)).ToArray();
            var snapshot=JsonUtility.FromJson<FactoryRunLog.Snapshot>(File.ReadAllText(Path.Combine(directory,"snapshot.json")));
            report.checks.Add(new Check{name="Retry repairs full journal after "+file+" failure",passed=rows.Select(JsonUtility.ToJson).SequenceEqual(line.Log.Events.Select(JsonUtility.ToJson)) && rows.Select(JsonUtility.ToJson).SequenceEqual(snapshot.events.Select(JsonUtility.ToJson)) && string.IsNullOrEmpty(line.Log.LastError)});
        }
        string metadata=Path.Combine(directory,"metadata.json");string pinned=File.ReadAllText(metadata);
        File.Delete(metadata);Require(line.Log.Export(),"Missing metadata retry failed.");
        report.checks.Add(new Check{name="Export restores missing pinned metadata",passed=File.Exists(metadata) && File.ReadAllText(metadata)==pinned});
        File.WriteAllText(Path.Combine(directory,"events.jsonl"),"damaged journal\n");Require(line.Log.Export(),"Damaged journal retry failed.");
        var restored=File.ReadAllLines(Path.Combine(directory,"events.jsonl")).Select(row=>JsonUtility.FromJson<FactoryRunLog.Entry>(row)).ToArray();
        report.checks.Add(new Check{name="Export reconstructs damaged journal from immutable in-memory entries",passed=restored.Select(JsonUtility.ToJson).SequenceEqual(line.Log.Events.Select(JsonUtility.ToJson))});
        report.checks.Add(new Check{name="Successful retry consumes temporary checkpoint files",passed=!new[]{"metadata.json.tmp","events.jsonl.tmp","snapshot.json.tmp"}.Any(file=>File.Exists(Path.Combine(directory,file)))});
    }
    [MenuItem("EPIC/验证日志持久化与导出恢复")]
    public static void Run()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode)return;
        EditorSceneManager.OpenScene("Assets/Scenes/FactoryLayout.unity");SessionState.SetBool(Key,true);EditorApplication.isPlaying=true;
    }
    public static void RunBatch(){SessionState.SetBool(Key+".Batch",true);Run();}
    static void Tick()
    {
        if(!SessionState.GetBool(Key,false) || !EditorApplication.isPlaying)return;
        var line=UnityEngine.Object.FindFirstObjectByType<FactoryProductionLine>();if(!line || line.Log==null)return;
        SessionState.SetBool(Key,false);var report=new Report{validatedUtc=DateTime.UtcNow.ToString("o")};
        try
        {
            line.SetFaultExercise(false,"PersistenceValidation");Require(line.StartOrder("PersistenceValidation") && line.SetPaused(true,"PersistenceValidation"),"Could not prepare a paused live order.");
            CheckFiles(line,report);
            Require(line.Paused && line.Running && line.CreatedCount==1 && line.DeliveredCount==0,"Persistence operations changed the production state.");
            report.passed=report.checks.All(c=>c.passed);if(!report.passed)report.error="One or more disk-failure / recovery checks failed.";
        }
        catch(Exception error){report.error=error.ToString();}
        Directory.CreateDirectory("ValidationReports");File.WriteAllText("ValidationReports/persistence-validation.json",JsonUtility.ToJson(report,true));Debug.Log("[Persistence validation] "+(report.passed?"PASS":"FAIL")+" "+report.error);
        if(SessionState.GetBool(Key+".Batch",false)){SessionState.SetBool(Key+".Batch",false);EditorApplication.Exit(report.passed?0:2);}
    }
}
