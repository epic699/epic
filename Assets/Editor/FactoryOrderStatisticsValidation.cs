using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

// Reconcile a real completed order, then restore every injected discrepancy.
public static class FactoryOrderStatisticsValidation
{
    [Serializable] public sealed class Report
    {
        public bool passed,exportMatches;
        public int created,delivered,stockRemaining,workInProgress,placedOutput,stationCompleted;
        public string validatedUtc,error;
        public List<string> checks=new List<string>();
    }
    static void Require(bool condition,string message){if(!condition)throw new Exception(message);}
    public static Report Check(FactoryProductionLine line)
    {
        var report=new Report{validatedUtc=DateTime.UtcNow.ToString("o"),created=line.CreatedCount,delivered=line.DeliveredCount,stockRemaining=line.StockRemaining,workInProgress=line.WorkInProgress,placedOutput=line.PlacedOutput,stationCompleted=line.stations.Sum(s=>s.CompletedCount)};
        try
        {
            Require(line.Finished && line.CompletionError()==null,"Completed scene does not reconcile: "+line.CompletionError());
            Require(report.created==12 && report.delivered==12 && report.stockRemaining==0 && report.workInProgress==0 && report.placedOutput==12 && report.stationCompleted==12,"Final statistics do not match the real order.");
            report.checks.Add("Real order: 12 consumed / 12 visible finished parts / 12 confirmed outputs / no work in progress");
            var snapshot=JsonUtility.FromJson<FactoryRunLog.Snapshot>(File.ReadAllText(Path.Combine(line.Log.DirectoryPath,"snapshot.json")));
            report.exportMatches=snapshot.completionVerified && snapshot.stockTotal==line.StockTotal && snapshot.stockRemaining==line.StockRemaining && snapshot.workInProgress==0 && snapshot.placedOutput==12 && snapshot.workpieces.Length==12 && snapshot.workpieces.All(p=>p.state=="Output" && p.active && p.finishedVisible) && snapshot.workpieces.Select(p=>p.id).Distinct().Count()==12 && snapshot.stations.Sum(s=>s.started)==12 && snapshot.stations.Sum(s=>s.completed)==12 && snapshot.scene==line.gameObject.scene.path && snapshot.directStockPickup==line.directStockPickup && snapshot.faultExercise==line.faultsEnabled && snapshot.faultSeed==FactoryFaultManager.RandomSeed && snapshot.unityVersion==Application.unityVersion;
            Require(report.exportMatches,"Exported statistics or run configuration differ from the scene.");
            Require(line.Log.Events.Count(e=>e.eventType=="OrderReconciled")==1 && line.Log.Events.Count(e=>e.eventType=="OrderCompleted")==1,"Completion evidence is missing or repeated.");
            report.checks.Add("Snapshot configuration, per-part states, machine counts and completion events match the scene");
            void Reject(Action change,Action restore,string description)
            {
                try{change();Require(line.CompletionError()!=null,"Missed discrepancy: "+description);}
                finally{restore();}
                report.checks.Add(description);
            }
            int created=line.CreatedCount,delivered=line.DeliveredCount;
            Reject(()=>line.CreatedCount--,()=>line.CreatedCount=created,"Incorrect created count rejected");
            Reject(()=>line.DeliveredCount--,()=>line.DeliveredCount=delivered,"Incorrect delivered count rejected");
            var first=line.parts[0];var second=line.parts[1];string id=second.Id;
            Reject(()=>second.Id=first.Id,()=>second.Id=id,"Duplicate workpiece ID rejected");
            Reject(()=>line.parts.RemoveAt(0),()=>line.parts.Insert(0,first),"Missing registered workpiece rejected");
            var state=first.State;
            Reject(()=>first.State=FactoryPartState.Ready,()=>first.State=state,"Unfinished output transfer rejected");
            Reject(()=>first.gameObject.SetActive(false),()=>first.gameObject.SetActive(true),"Inactive finished part rejected");
            var renderers=first.shaft.GetComponentsInChildren<Renderer>(true);var enabled=renderers.Select(r=>r.enabled).ToArray();
            Reject(()=>{foreach(var renderer in renderers)renderer.enabled=false;},()=>{for(int i=0;i<renderers.Length;i++)renderers[i].enabled=enabled[i];},"Hidden finished meshes rejected");
            var station=line.stations[0];var part=station.Part;
            Reject(()=>station.Part=first,()=>station.Part=part,"Machine still holding a part rejected");
            int completed=station.CompletedCount;
            Reject(()=>station.CompletedCount--,()=>station.CompletedCount=completed,"Machine count mismatch rejected");
            var held=line.mover.Held;
            Reject(()=>line.mover.Held=first,()=>line.mover.Held=held,"Robot still holding a part rejected");
            Require(line.CompletionError()==null,"Test restoration did not recover the original completed scene.");
            report.passed=true;
        }
        catch(Exception error){report.error=error.ToString();}
        Directory.CreateDirectory("ValidationReports");
        File.WriteAllText("ValidationReports/"+(line.faultsEnabled?"factory-fault-order-statistics.json":"factory-order-statistics.json"),JsonUtility.ToJson(report,true));
        Debug.Log("[Order statistics] "+(report.passed?"PASS":"FAIL")+" "+report.error);return report;
    }
}
