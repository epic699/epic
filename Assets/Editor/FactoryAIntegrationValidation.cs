using System;
using System.IO;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad] public static class FactoryAIntegrationValidation
{
    const string Key="EPIC.AIntegrationValidation";
    [Serializable] sealed class Status{public bool passed;}
    [Serializable] sealed class Report
    {
        public bool passed,exitCheckpoint,storageRecovery,restartLifecycle,actionBoundaries,commandsAndAlarms,pauseAndOrders,startupGuards,alarmEvidence;
        public string validatedUtc,error;
    }
    static Report report;
    static double started;
    static FactoryAIntegrationValidation(){EditorApplication.update+=Tick;}
    static void Require(bool condition,string message){if(!condition)throw new Exception(message);}
    static bool Passed(string file)=>File.Exists("ValidationReports/"+file) && JsonUtility.FromJson<Status>(File.ReadAllText("ValidationReports/"+file)).passed;
    [MenuItem("EPIC/验证A方向集成回归")]
    public static void Run()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode)return;
        report=new Report{validatedUtc=DateTime.UtcNow.ToString("o")};started=EditorApplication.timeSinceStartup;
        foreach(string file in new[]{"a-integration-validation.json","exit-validation.json","persistence-validation.json","restart-validation.json","action-boundary-validation.json","factory-control-validation.json","pause-recovery-validation.json","startup-validation.json","control-alarm-evidence.json","alarm-evidence.json","fault-alarm-evidence.json"})
            if(File.Exists("ValidationReports/"+file))File.Delete("ValidationReports/"+file);
        SessionState.SetInt(Key,-5);FactoryExitValidation.Run();
    }
    public static void RunBatch(){SessionState.SetBool(Key+".Batch",true);Run();}
    static void Tick()
    {
        int phase=SessionState.GetInt(Key,0);if(phase==0)return;
        try
        {
            if(EditorApplication.timeSinceStartup-started>2400)throw new Exception("A integration validation timed out.");
            if(phase==-5 && File.Exists("ValidationReports/exit-validation.json"))
            {
                report.exitCheckpoint=Passed("exit-validation.json");Require(report.exitCheckpoint,"Play exit checkpoint regression failed.");SessionState.SetInt(Key,-4);
            }
            else if(phase==-4 && !EditorApplication.isPlayingOrWillChangePlaymode){FactoryPersistenceValidation.Run();SessionState.SetInt(Key,-3);}
            else if(phase==-3 && File.Exists("ValidationReports/persistence-validation.json"))
            {
                report.storageRecovery=Passed("persistence-validation.json");Require(report.storageRecovery,"Log persistence regression failed.");EditorApplication.isPlaying=false;SessionState.SetInt(Key,-2);
            }
            else if(phase==-2 && !EditorApplication.isPlayingOrWillChangePlaymode){FactoryRestartValidation.Run();SessionState.SetInt(Key,-1);}
            else if(phase==-1 && File.Exists("ValidationReports/restart-validation.json"))
            {
                report.restartLifecycle=Passed("restart-validation.json");Require(report.restartLifecycle,"Restart lifecycle regression failed.");EditorApplication.isPlaying=false;SessionState.SetInt(Key,6);
            }
            else if(phase==6 && !EditorApplication.isPlayingOrWillChangePlaymode){FactoryActionBoundaryValidation.Run();SessionState.SetInt(Key,1);}
            else if(phase==1 && File.Exists("ValidationReports/action-boundary-validation.json"))
            {
                report.actionBoundaries=Passed("action-boundary-validation.json");Require(report.actionBoundaries,"Action boundary validation failed.");
                var line=UnityEngine.Object.FindFirstObjectByType<FactoryProductionLine>();
                Require(FactoryPartTraceValidation.Check(line).passed && FactoryAlarmEvidenceValidation.Check(line).passed,"Paused order evidence validation failed.");
                EditorApplication.isPlaying=false;SessionState.SetInt(Key,2);
            }
            else if(phase==2 && !EditorApplication.isPlayingOrWillChangePlaymode){FactoryControlValidation.Run();SessionState.SetInt(Key,3);}
            else if(phase==3 && File.Exists("ValidationReports/factory-control-validation.json"))
            {
                report.commandsAndAlarms=Passed("factory-control-validation.json") && Passed("control-alarm-evidence.json");Require(report.commandsAndAlarms,"Command or three-alarm regression failed.");
                EditorApplication.isPlaying=false;SessionState.SetInt(Key,4);
            }
            else if(phase==4 && !EditorApplication.isPlayingOrWillChangePlaymode){FactoryPauseRecoveryValidation.Run();SessionState.SetInt(Key,5);}
            else if(phase==5 && File.Exists("ValidationReports/pause-recovery-validation.json"))
            {
                report.pauseAndOrders=Passed("pause-recovery-validation.json");report.startupGuards=Passed("startup-validation.json");
                report.alarmEvidence=Passed("alarm-evidence.json") && Passed("fault-alarm-evidence.json") && Passed("control-alarm-evidence.json");
                Require(report.pauseAndOrders && report.startupGuards && report.alarmEvidence,"Pause / full orders / startup / alarm evidence regression failed.");Finish(null);
            }
        }
        catch(Exception error){Finish(error.ToString());}
    }
    static void Finish(string error)
    {
        SessionState.SetInt(Key,0);report=report??new Report();report.passed=error==null;report.error=error??"";
        Directory.CreateDirectory("ValidationReports");File.WriteAllText("ValidationReports/a-integration-validation.json",JsonUtility.ToJson(report,true));Debug.Log("[A integration] "+(report.passed?"PASS":"FAIL")+" "+report.error);
        if(SessionState.GetBool(Key+".Batch",false)){SessionState.SetBool(Key+".Batch",false);EditorApplication.Exit(report.passed?0:2);}
    }
}
