using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

// Validate saved evidence, including partial traces that end at a safety stop.
public static class FactoryPartTraceValidation
{
    static readonly string[] Stages={"PartCreated","RawPicked","PartLoaded","MachiningStarted","MachiningCompleted","FinishedPicked","FinishedPlaced","PartOutput"};
    static readonly string[] States={"Supply","Held","Loaded","Machining","Ready","Held","Output","Output"};
    static readonly string[] Sources={"Scheduler","Robot","Robot","Device","Device","Robot","Robot","Scheduler"};
    [Serializable] public sealed class Report
    {
        public bool passed,stopped,faultsEnabled;
        public int recordedParts,completedTraces,partEvents,rejectedEntries,journalDelivered,snapshotDelivered;
        public string validatedUtc,error;
        public List<string> checks=new List<string>();
    }
    static void Require(bool condition,string message){if(!condition)throw new Exception(message);}
    static void Validate(FactoryRunLog.Entry[] entries,FactoryRunLog.Snapshot snapshot)
    {
        Require(entries.Length==snapshot.events.Length,"JSONL and snapshot event counts differ.");
        float running=0,workflow=0;
        for(int i=0;i<entries.Length;i++)
        {
            var entry=entries[i];
            Require(entry.sequence==i+1 && entry.runId==snapshot.runId,"Event sequence or run identity differs.");
            Require(entry.runningSeconds>=running && entry.workflowSeconds>=workflow,"Event clock moved backwards.");
            Require(JsonUtility.ToJson(entry)==JsonUtility.ToJson(snapshot.events[i]),"Snapshot event differs from JSONL.");
            running=entry.runningSeconds;workflow=entry.workflowSeconds;
        }
        var transitions=entries.Where(e=>Stages.Contains(e.eventType)).ToArray();
        Require(snapshot.workpieces.Length==snapshot.created && transitions.Count(e=>e.eventType==Stages[0])==snapshot.created,"Created workpiece evidence is missing or duplicated.");
        Require(transitions.All(e=>snapshot.workpieces.Any(p=>p.id==e.objectId)),"Trace references an unregistered workpiece.");
        foreach(var part in snapshot.workpieces)
        {
            var trace=transitions.Where(e=>e.objectId==part.id).ToArray();
            Require(trace.Length>0 && trace.Length<=Stages.Length,"Missing or duplicate workpiece transitions: "+part.id);
            for(int i=0;i<trace.Length;i++)
            {
                var step=trace[i];
                Require(step.accepted && step.eventType==Stages[i] && step.partState==States[i] && step.source==Sources[i],"Out-of-order transition or state/source mismatch: "+part.id+" "+step.eventType);
                Require(i<2?step.station==-1:step.station==part.station && snapshot.stations.Any(s=>s.id==step.station),"Transition machine assignment differs: "+part.id);
                Require(float.IsFinite(step.partPosition.x) && float.IsFinite(step.partPosition.y) && float.IsFinite(step.partPosition.z),"Transition position is invalid: "+part.id);
            }
            Require(trace.Last().partState==part.state,"Last recorded transition differs from current part state: "+part.id);
            if(snapshot.state=="Finished")Require(trace.Length==Stages.Length,"Incomplete trace in finished order: "+part.id);
            if(trace.Length>=7)Require(Vector3.Distance(trace[6].partPosition,part.position)<.0001f,"Placed part moved without a subsequent transfer: "+part.id);
        }
        if(snapshot.state=="Finished")Require(transitions.Count(e=>e.eventType=="PartOutput")==snapshot.delivered,"Confirmed output count differs from trace.");
        int stop=Array.FindIndex(entries,e=>e.eventType=="SafetyStop");
        if(stop>=0)Require(!entries.Skip(stop+1).Any(e=>Stages.Contains(e.eventType)),"Workpiece flow continued after safety stop.");
    }
    public static Report Check(FactoryProductionLine line)
    {
        var report=new Report{stopped=line.Failed,faultsEnabled=line.faultsEnabled,validatedUtc=DateTime.UtcNow.ToString("o")};
        try
        {
            Require(line.Log.Export(),"Could not export trace evidence.");
            var snapshot=JsonUtility.FromJson<FactoryRunLog.Snapshot>(File.ReadAllText(Path.Combine(line.Log.DirectoryPath,"snapshot.json")));
            var entries=File.ReadAllLines(Path.Combine(line.Log.DirectoryPath,"events.jsonl")).Select(row=>JsonUtility.FromJson<FactoryRunLog.Entry>(row)).ToArray();
            Validate(entries,snapshot);
            Require(entries.Select(JsonUtility.ToJson).SequenceEqual(line.Log.Events.Select(JsonUtility.ToJson)),"Saved journal differs from in-memory evidence.");
            report.recordedParts=snapshot.created;report.completedTraces=entries.Count(e=>e.eventType=="PartOutput");report.partEvents=entries.Count(e=>Stages.Contains(e.eventType));
            report.rejectedEntries=entries.Count(e=>!e.accepted);report.journalDelivered=report.completedTraces;report.snapshotDelivered=snapshot.delivered;
            report.checks.Add("Saved JSONL, snapshot and memory agree on run, order, clocks, part states, positions and assigned machines");
            report.checks.Add(line.Failed?"Safety stop retains a valid partial trace; contradictory snapshot counts are preserved, not converted into output events":"Each of 12 parts has all eight transitions, including placement before withdrawal confirms output");
            bool pickupChecked=false,loadingChecked=false;
            foreach(var part in snapshot.workpieces)
            {
                var trace=entries.Where(e=>e.objectId==part.id && Stages.Contains(e.eventType)).ToArray();
                if(line.directStockPickup && trace.Length>=2){Require(Vector3.Distance(trace[0].partPosition,trace[1].partPosition)<.0001f,"Raw part was recreated or relocated before pickup: "+part.id);pickupChecked=true;}
                if(trace.Length>=3)
                {
                    var station=line.stations.First(s=>s.id==part.station);
                    Require(Vector3.Distance(trace[2].partPosition,station.Point(station.loadPoint))<.0001f,"Loaded event is not at the machine loading point: "+part.id);loadingChecked=true;
                }
            }
            if(pickupChecked)report.checks.Add("Raw pickup reuses the staged position");
            if(loadingChecked)report.checks.Add("Loaded events match actual machine loading anchors");
            // Mutate copies only: prove incomplete, duplicated and inconsistent evidence is rejected.
            void Reject(Action<FactoryRunLog.Snapshot> mutate,string name)
            {
                var copy=JsonUtility.FromJson<FactoryRunLog.Snapshot>(JsonUtility.ToJson(snapshot));mutate(copy);
                bool rejected=false;try{Validate(copy.events,copy);}catch(Exception){rejected=true;}
                Require(rejected,"Corrupt evidence was accepted: "+name);report.checks.Add(name);
            }
            Reject(copy=>{var list=copy.events.ToList();list.RemoveAt(list.FindIndex(e=>e.eventType=="RawPicked"));for(int i=0;i<list.Count;i++)list[i].sequence=i+1;copy.events=list.ToArray();},"Missing pickup transition rejected");
            Reject(copy=>copy.events.First(e=>e.eventType=="RawPicked").partState="Supply","Wrong gripper state rejected");
            if(line.Finished)
            {
                Reject(copy=>copy.events.First(e=>e.eventType=="PartLoaded").station=-1,"Wrong machine assignment rejected");
                Reject(copy=>copy.events.First(e=>e.eventType=="FinishedPlaced").eventType="FinishedPicked","Duplicate or reordered transfer rejected");
                Reject(copy=>copy.events.Last().workflowSeconds=-1,"Backwards event clock rejected");
            }
            report.passed=true;
        }
        catch(Exception error){report.error=error.ToString();}
        Directory.CreateDirectory("ValidationReports");File.WriteAllText("ValidationReports/"+(line.Failed?"factory-part-trace-stopped.json":line.faultsEnabled?"factory-fault-part-trace.json":"factory-part-trace.json"),JsonUtility.ToJson(report,true));
        Debug.Log("[Part trace] "+(report.passed?"PASS":"FAIL")+" "+report.error);return report;
    }
}
