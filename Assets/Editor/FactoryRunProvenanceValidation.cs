using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Check version lookup independently, then exercise the existing real-scene validators.
[InitializeOnLoad] public static class FactoryRunProvenanceValidation
{
    const string Key="EPIC.RunProvenanceValidation";
    [Serializable] sealed class Status{public bool passed;}
    [Serializable] sealed class Report
    {
        public bool passed;public string validatedUtc,error;
        public List<string> checks=new List<string>();
    }
    static Report report;
    static double started;
    static FactoryRunProvenanceValidation()
    {
        EditorApplication.update+=Tick;
        EditorApplication.playModeStateChanged+=state=>
        {
            if(state!=PlayModeStateChange.EnteredPlayMode || SessionState.GetInt(Key,0)!=1)return;
            try
            {
                var line=UnityEngine.Object.FindFirstObjectByType<FactoryProductionLine>();
                var metadata=JsonUtility.FromJson<FactoryRunLog.RunContext>(File.ReadAllText(Path.Combine(line.Log.DirectoryPath,"metadata.json")));
                Require(!line.Running && !metadata.orderStarted,"Idle scene falsely reported an accepted order.");
                report.checks.Add("Idle metadata is present before the first command and does not claim an order has started");
            }
            catch(Exception error){Finish(error.Message);}
        };
    }
    static void Require(bool condition,string message){if(!condition)throw new Exception(message);}
    static bool Passed(string file)=>JsonUtility.FromJson<Status>(File.ReadAllText("ValidationReports/"+file)).passed;
    static void RemoveReport(string file){string path="ValidationReports/"+file;if(File.Exists(path))File.Delete(path);}
    static void Git(string root,string arguments)
    {
        var start=new System.Diagnostics.ProcessStartInfo("git",arguments){WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        using(var process=System.Diagnostics.Process.Start(start))
        {
            var output=process.StandardOutput.ReadToEndAsync();var error=process.StandardError.ReadToEndAsync();
            if(!process.WaitForExit(10000)){process.Kill();throw new Exception("Fixture Git command timed out.");}
            Require(process.ExitCode==0,"Fixture Git command failed.");output.GetAwaiter().GetResult();error.GetAwaiter().GetResult();
        }
    }
    static void CheckGit()
    {
        string root=Path.GetFullPath("ValidationReports/version-fixture-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        Git(root,"init -q");File.WriteAllText(Path.Combine(root,"tracked.txt"),"baseline");Git(root,"add tracked.txt");Git(root,"-c user.name=EPICValidation -c user.email=validation@example.invalid -c commit.gpgsign=false commit -qm baseline");
        var clean=FactoryRunLog.CaptureSourceVersion(root);
        Require(clean.workingTree=="Clean" && clean.commit.Length>=40 && clean.tree.Length>=40,"Clean checkout version was not captured.");
        string alias=root+"-alias";
        if(Application.platform==RuntimePlatform.WindowsEditor)
        {
            using(var process=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe","/c mklink /J \""+alias+"\" \""+root+"\""){UseShellExecute=false,CreateNoWindow=true}))
            {
                if(!process.WaitForExit(10000)){process.Kill();throw new Exception("Junction fixture command timed out.");}
                Require(process.ExitCode==0 && Directory.Exists(alias),"Could not create owned junction fixture.");
            }
            var linked=FactoryRunLog.CaptureSourceVersion(alias);
            Require(linked.workingTree=="Clean" && linked.commit==clean.commit && linked.tree==clean.tree,"Junction checkout lost its actual Git version.");
            report.checks.Add("Windows junction checkout preserves the physical checkout commit, tree and clean state");
        }
        File.AppendAllText(Path.Combine(root,"tracked.txt")," changed");Require(FactoryRunLog.CaptureSourceVersion(root).workingTree=="Dirty","Unstaged changes were reported clean.");
        if(Directory.Exists(alias))Require(FactoryRunLog.CaptureSourceVersion(alias).workingTree=="Dirty","Junction checkout hid unstaged changes.");
        Git(root,"add tracked.txt");Require(FactoryRunLog.CaptureSourceVersion(root).workingTree=="Dirty","Staged changes were reported clean.");
        Git(root,"-c user.name=EPICValidation -c user.email=validation@example.invalid -c commit.gpgsign=false commit -qm changed");
        var next=FactoryRunLog.CaptureSourceVersion(root);Require(next.workingTree=="Clean" && next.commit!=clean.commit && next.tree!=clean.tree,"New commit was not distinguished.");
        File.WriteAllText(Path.Combine(root,"untracked.txt"),"untracked");Require(FactoryRunLog.CaptureSourceVersion(root).workingTree=="Dirty","Untracked changes were reported clean.");
        string child=Path.Combine(root,"copied-project");Directory.CreateDirectory(child);
        var copy=FactoryRunLog.CaptureSourceVersion(child);Require(copy.workingTree=="Unavailable" && copy.commit=="" && copy.tree=="","A copied project inherited its parent repository version.");
        if(Directory.Exists(alias))
        {
            var linkedChild=FactoryRunLog.CaptureSourceVersion(Path.Combine(alias,"copied-project"));
            Require(linkedChild.workingTree=="Unavailable" && linkedChild.commit=="" && linkedChild.tree=="","A project below a junction borrowed its parent repository version.");
            var linked=FactoryRunLog.CaptureSourceVersion(alias);
            Require(linked.workingTree=="Dirty" && linked.commit==next.commit && linked.tree==next.tree,"Junction checkout lost the new commit or untracked changes.");
            report.checks.Add("Junction lookup preserves dirty/new-commit state and rejects a nested project without its own checkout");
        }
        report.checks.Add("Clean, unstaged, staged, new commit and untracked Git states are distinguished");
        report.checks.Add("Non-checkout project reports Unavailable instead of borrowing a parent checkout version");
    }
    static void CheckRun(bool faults,float startSpeed,float validationStep)
    {
        var line=UnityEngine.Object.FindFirstObjectByType<FactoryProductionLine>();Require(line.Log.Export(),"Snapshot export failed.");
        string directory=line.Log.DirectoryPath;
        var metadata=JsonUtility.FromJson<FactoryRunLog.RunContext>(File.ReadAllText(Path.Combine(directory,"metadata.json")));
        var snapshot=JsonUtility.FromJson<FactoryRunLog.Snapshot>(File.ReadAllText(Path.Combine(directory,"snapshot.json")));
        var entries=File.ReadAllLines(Path.Combine(directory,"events.jsonl")).Select(row=>JsonUtility.FromJson<FactoryRunLog.Entry>(row)).ToArray();
        Require(metadata.schemaVersion==1 && metadata.runId==snapshot.runId && metadata.startedUtc!="" && metadata.orderStarted && metadata.orderConfiguration!=null,"Run identity or order context is missing.");
        Require(entries.Length==snapshot.events.Length && entries.All(e=>e.runId==metadata.runId) && snapshot.events.All(e=>e.runId==metadata.runId),"Event journal cannot be linked to its run.");
        Require(JsonUtility.ToJson(metadata)==JsonUtility.ToJson(snapshot.context),"Metadata and snapshot disagree.");
        Require(metadata.sceneConfiguration.scene.EndsWith("FactoryLayout.unity") && !metadata.sceneConfiguration.faultExercise && metadata.orderConfiguration.faultExercise==faults,"Scene settings and actual start settings were not separated.");
        var order=metadata.orderConfiguration;
        Require(order.target==12 && order.stationCount==6 && order.outputCapacity==12 && order.stockTotal==12 && order.faultSeed==FactoryFaultManager.RandomSeed && order.directStockPickup && order.machiningSeconds.Length==6 && order.unityVersion==Application.unityVersion,"Order configuration differs from the real scene.");
        Require(order.playbackSpeed==startSpeed && order.tempoMultiplier==WorkflowTiming.SpeedMultiplier && order.validationStep==validationStep,"Validation timing or start playback speed is missing.");
        var current=FactoryRunLog.CaptureSourceVersion(Path.GetFullPath(Path.Combine(Application.dataPath,"..")));
        Require(metadata.source.workingTree==current.workingTree && metadata.source.commit==current.commit && metadata.source.tree==current.tree,"Captured version does not match this checkout.");
        string frozen=JsonUtility.ToJson(metadata);float speed=WorkflowTiming.PlaybackSpeed,seconds=line.stations[0].processSeconds;
        try
        {
            line.SetSpeed(1.5f,"Validation");line.stations[0].processSeconds+=5;Require(line.Log.Export(),"Repeated export failed.");
            var later=JsonUtility.FromJson<FactoryRunLog.Snapshot>(File.ReadAllText(Path.Combine(directory,"snapshot.json")));
            Require(later.playbackSpeed==1.5f && JsonUtility.ToJson(later.context)==frozen && File.ReadAllText(Path.Combine(directory,"metadata.json"))==JsonUtility.ToJson(metadata,true),"Export rewrote the pinned start configuration.");
        }
        finally{line.stations[0].processSeconds=seconds;line.SetSpeed(speed,"Validation");line.Log.Export();}
        report.checks.Add((line.Finished?(faults?"Faulted order":"Normal order"):"Control regression")+": metadata, snapshot and JSONL share one run identity; actual startup settings remain pinned after runtime changes");
    }
    [MenuItem("EPIC/验证运行记录版本追溯")]
    public static void Run()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode)return;
        report=new Report{validatedUtc=DateTime.UtcNow.ToString("o")};started=EditorApplication.timeSinceStartup;
        try{CheckGit();RemoveReport("factory-control-validation.json");SessionState.SetInt(Key,1);FactoryControlValidation.Run();}
        catch(Exception error){Finish(error.Message);}
    }
    public static void RunBatch(){SessionState.SetBool(Key+".Batch",true);Run();}
    static void Tick()
    {
        int phase=SessionState.GetInt(Key,0);if(phase==0)return;
        try
        {
            if(EditorApplication.timeSinceStartup-started>1800)throw new Exception("Provenance validation timed out.");
            if(phase==1 && File.Exists("ValidationReports/factory-control-validation.json"))
            {
                Require(Passed("factory-control-validation.json"),"Control regression failed.");CheckRun(true,1,0);EditorApplication.isPlaying=false;SessionState.SetInt(Key,2);
            }
            else if(phase==2 && !EditorApplication.isPlayingOrWillChangePlaymode)
            {RemoveReport("factory-order-validation.json");FactoryOrderValidation.Run();SessionState.SetInt(Key,3);}
            else if(phase==3 && File.Exists("ValidationReports/factory-order-validation.json"))
            {
                Require(Passed("factory-order-validation.json"),"Normal 12-part order regression failed.");CheckRun(false,3,.04f);EditorApplication.isPlaying=false;SessionState.SetInt(Key,4);
            }
            else if(phase==4 && !EditorApplication.isPlayingOrWillChangePlaymode)
            {RemoveReport("factory-fault-order-validation.json");FactoryOrderValidation.RunWithFaults();SessionState.SetInt(Key,5);}
            else if(phase==5 && File.Exists("ValidationReports/factory-fault-order-validation.json"))
            {
                Require(Passed("factory-fault-order-validation.json") && Passed("factory-model-validation.json"),"Faulted order or machine regression failed.");CheckRun(true,3,.04f);Finish(null);
            }
        }
        catch(Exception error){Finish(error.Message);}
    }
    static void Finish(string error)
    {
        SessionState.SetInt(Key,0);report=report??new Report();report.passed=error==null;report.error=error??"";
        Directory.CreateDirectory("ValidationReports");File.WriteAllText("ValidationReports/run-provenance-validation.json",JsonUtility.ToJson(report,true));Debug.Log("[Run provenance] "+(report.passed?"PASS":"FAIL")+" "+report.error);
        if(SessionState.GetBool(Key+".Batch",false)){SessionState.SetBool(Key+".Batch",false);EditorApplication.Exit(report.passed?0:2);}
    }
}
