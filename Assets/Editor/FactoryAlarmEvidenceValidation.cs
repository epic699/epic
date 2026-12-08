using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

public static class FactoryAlarmEvidenceValidation
{
    [Serializable] public sealed class Report
    {
        public bool passed;public int alarms,confirmed,resumed;public string validatedUtc,error;
        public List<string> checks=new List<string>();
    }
    static void Require(bool condition,string message){if(!condition)throw new Exception(message);}
    static void Validate(FactoryRunLog.Snapshot snapshot)
    {
        Require(snapshot.alarms.Select(a=>a.id).Distinct().Count()==snapshot.alarms.Length && snapshot.alarms.All(a=>!string.IsNullOrEmpty(a.id)),"Alarm identifiers are missing or duplicated.");
        var raised=snapshot.events.Where(e=>e.eventType=="AlarmRaised").ToArray();
        Require(raised.Length==snapshot.alarms.Length && snapshot.events.Where(e=>!string.IsNullOrEmpty(e.alarmId)).All(e=>snapshot.alarms.Any(a=>a.id==e.alarmId)),"Alarm journal and snapshot identities differ.");
        foreach(var alarm in snapshot.alarms)
        {
            var events=snapshot.events.Where(e=>e.alarmId==alarm.id).ToArray();
            Require(events.Count(e=>e.eventType=="AlarmRaised")==1 && events[0].eventType=="AlarmRaised" && events[0].accepted && events[0].alarmActive,"Alarm has no unique initial active event.");
            Require(events.All(e=>e.alarmKind==alarm.kind && e.station==alarm.station),"Alarm type or machine assignment changed.");
            bool active=true;int confirmed=0;
            foreach(var entry in events.Skip(1))
            {
                Require(entry.eventType=="ResolveAlarm","Unexpected alarm event type.");
                if(entry.accepted){Require(active && entry.alarmChoice==0,"Stale or wrong alarm choice was accepted.");active=false;confirmed++;}
                Require(entry.alarmActive==active,"Alarm event falsely reported an interlock change.");
            }
            Require(confirmed<=1 && active==alarm.active,"Snapshot alarm state differs from accepted confirmations.");
            if(snapshot.state=="Finished")
            {
                Require(!alarm.active && confirmed==1,"Finished order retains an unconfirmed alarm.");
                int acknowledgement=events.Single(e=>e.accepted && e.eventType=="ResolveAlarm").sequence;
                Require(snapshot.events.Any(e=>e.sequence>acknowledgement && (alarm.kind=="DoorSensor"?e.eventType=="MachiningStarted" && e.station==alarm.station:e.eventType=="RawPicked")),"Confirmation has no later actual device action.");
            }
        }
    }
    public static Report Check(FactoryProductionLine line)
    {
        var report=new Report{validatedUtc=DateTime.UtcNow.ToString("o")};
        try
        {
            Require(line.Log.Export(),"Could not export alarm evidence.");
            var snapshot=JsonUtility.FromJson<FactoryRunLog.Snapshot>(File.ReadAllText(Path.Combine(line.Log.DirectoryPath,"snapshot.json")));
            var journal=File.ReadAllLines(Path.Combine(line.Log.DirectoryPath,"events.jsonl")).Select(row=>JsonUtility.FromJson<FactoryRunLog.Entry>(row)).ToArray();
            Require(journal.Select(JsonUtility.ToJson).SequenceEqual(snapshot.events.Select(JsonUtility.ToJson)),"Alarm snapshot differs from saved journal.");Validate(snapshot);
            Require(snapshot.alarms.Length==line.faults.alarms.Count && snapshot.alarms.Select((a,i)=>a.id==line.faults.alarms[i].Id && a.kind==line.faults.alarms[i].kind.ToString() && a.station==line.faults.alarms[i].station && a.active==line.faults.alarms[i].active && a.firstTry==line.faults.alarms[i].firstTry && a.feedback==line.faults.alarms[i].feedback).All(v=>v),"Exported alarm history differs from the scene.");
            Require(snapshot.activeAlarms.SequenceEqual(line.faults.alarms.Where(a=>a.active).Select(a=>a.Title)),"Legacy active-alarm titles changed.");
            report.alarms=snapshot.alarms.Length;report.confirmed=snapshot.events.Count(e=>e.eventType=="ResolveAlarm" && e.accepted);report.resumed=line.Finished?report.confirmed:0;
            report.checks.Add(report.alarms==0?"Normal order has no fabricated alarms":"Alarm identities, choices, active flags and full resolved history agree across scene, JSONL and snapshot");
            if(report.resumed>0)report.checks.Add("Each confirmed alarm is followed by actual pickup or machining; acknowledgement alone is not reported as resumed production");
            if(report.alarms>0)
            {
                void Reject(Action<FactoryRunLog.Snapshot> mutate,string label)
                {
                    var copy=JsonUtility.FromJson<FactoryRunLog.Snapshot>(JsonUtility.ToJson(snapshot));mutate(copy);bool rejected=false;
                    try{Validate(copy);}catch(Exception){rejected=true;}Require(rejected,"Corrupt alarm evidence was accepted: "+label);report.checks.Add(label);
                }
                Reject(copy=>copy.events.First(e=>e.eventType=="AlarmRaised").alarmId="unknown","Unknown alarm identity rejected");
                Reject(copy=>copy.events.First(e=>e.eventType=="ResolveAlarm" && e.accepted).alarmActive=true,"False confirmed active state rejected");
                Reject(copy=>copy.events.First(e=>e.eventType=="ResolveAlarm" && e.accepted).alarmChoice=1,"Unsafe confirmed choice rejected");
            }
            report.passed=true;
        }
        catch(Exception error){report.error=error.ToString();}
        Directory.CreateDirectory("ValidationReports");File.WriteAllText("ValidationReports/"+(line.Failed?"control-alarm-evidence.json":line.faultsEnabled?"fault-alarm-evidence.json":"alarm-evidence.json"),JsonUtility.ToJson(report,true));Debug.Log("[Alarm evidence] "+(report.passed?"PASS":"FAIL")+" "+report.error);return report;
    }
}
