using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Isolated score fixtures; they do not run or claim to complete a production order.
[InitializeOnLoad] public static class FactoryScoringValidation
{
    const string Key="EPIC.ScoringValidation";
    [Serializable] sealed class Evidence{public float score;public int alarmCount,firstCorrect,wrongAnswers;}
    [Serializable] public sealed class Report
    {
        public bool passed,exportMatches;public string validatedUtc,error;public List<string> checks=new List<string>();
    }
    static FactoryScoringValidation(){EditorApplication.update+=Tick;}
    public static Report Check(FactoryProductionLine line)
    {
        var report=new Report{validatedUtc=DateTime.UtcNow.ToString("o")};
        bool finished=line.Finished,enabled=line.faults.enabledForOrder;float elapsed=line.Elapsed,downtime=line.Downtime;
        int first=line.faults.firstCorrect,wrong=line.faults.wrongAnswers;var alarms=line.faults.alarms.ToArray();
        try
        {
            line.Finished=true;line.Elapsed=10;line.Downtime=0;line.faults.enabledForOrder=true;
            void Expect(int count,int correct,float expected,string label)
            {
                line.faults.alarms.Clear();for(int i=0;i<count;i++)line.faults.alarms.Add(new FactoryAlarm{Id="TEST-"+i,active=false,kind=(FactoryFaultKind)i,firstTry=i<correct});
                line.faults.firstCorrect=correct;line.faults.wrongAnswers=count-correct;
                if(Mathf.Abs(line.Score-expected)>.001f)throw new Exception(label+": expected "+expected+", got "+line.Score);
                report.checks.Add(label);
            }
            Expect(0,0,100,"No alarms: full accuracy credit");
            Expect(2,2,100,"Two actual alarms, both correct first time: 100");
            Expect(2,1,85,"Two alarms, one first-time success: 85");
            Expect(3,3,100,"Three actual alarms, all correct first time: 100");
            Expect(3,2,90,"Three alarms, two first-time successes: 90");
            Expect(2,2,100,"Export fixture");
            if(!line.Log.Export())throw new Exception("Score export failed.");
            var evidence=JsonUtility.FromJson<Evidence>(File.ReadAllText(Path.Combine(line.Log.DirectoryPath,"snapshot.json")));
            report.exportMatches=evidence.score==line.Score && evidence.alarmCount==2 && evidence.firstCorrect==2 && evidence.wrongAnswers==0;
            if(!report.exportMatches)throw new Exception("Snapshot score or scoring inputs differ from the scene.");
            line.Finished=false;if(line.Score!=0)throw new Exception("Unfinished run received a final score.");
            report.checks.Add("Unfinished run scores zero; snapshot contains score and actual alarm inputs");report.passed=true;
        }
        catch(Exception error){report.error=error.ToString();}
        finally
        {
            line.Finished=finished;line.Elapsed=elapsed;line.Downtime=downtime;line.faults.enabledForOrder=enabled;
            line.faults.alarms.Clear();line.faults.alarms.AddRange(alarms);line.faults.firstCorrect=first;line.faults.wrongAnswers=wrong;line.Log.Export();
        }
        Directory.CreateDirectory("ValidationReports");File.WriteAllText("ValidationReports/scoring-validation.json",JsonUtility.ToJson(report,true));Debug.Log("[Scoring validation] "+(report.passed?"PASS":"FAIL")+" "+report.error);return report;
    }
    [MenuItem("EPIC/验证订单计分口径")]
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
        SessionState.SetBool(Key,false);var report=Check(line);
        if(SessionState.GetBool(Key+".Batch",false)){SessionState.SetBool(Key+".Batch",false);EditorApplication.Exit(report.passed?0:2);}
    }
}
