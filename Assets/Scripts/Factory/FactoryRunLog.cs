using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

// Evidence from the existing frame-driven demo, not a second simulation or state ledger.
public sealed class FactoryRunLog
{
    [Serializable] public sealed class Entry
    {
        public int sequence,created,delivered;
        public string utc,eventType,source,objectId,message,state;
        public bool accepted;
        public float runningSeconds,workflowSeconds;
    }
    [Serializable] public sealed class Station
    {
        public int id;public string state,part;public float progress;public bool fault;
    }
    [Serializable] public sealed class Snapshot
    {
        public string runId,clock="Frame-driven demo: runningSeconds uses Time.deltaTime; workflowSeconds includes playback speed and the existing 1.3 multiplier. Not event-driven scheduling.",state;
        public int created,delivered,target;public float runningSeconds,workflowSeconds,playbackSpeed;
        public bool robotFault;public Vector3 carriagePosition;
        public Station[] stations;public string[] activeAlarms;public Entry[] events;
    }
    readonly FactoryProductionLine line;
    readonly List<Entry> events=new List<Entry>();
    readonly string runId=DateTime.UtcNow.ToString("yyyyMMddTHHmmssfff")+"-"+Guid.NewGuid().ToString("N");
    public string LastError {get;private set;}
    public string DirectoryPath=>Path.Combine(Application.persistentDataPath,"FactoryRuns",runId);
    public IReadOnlyList<Entry> Events=>events;
    public FactoryRunLog(FactoryProductionLine owner){line=owner;}
    public void Append(string type,string source,string objectId,string message,bool accepted=true)
    {
        var entry=new Entry{sequence=events.Count+1,utc=DateTime.UtcNow.ToString("o"),eventType=type,source=source,objectId=objectId,message=message,accepted=accepted,state=line.Status,created=line.CreatedCount,delivered=line.DeliveredCount,runningSeconds=line.Elapsed,workflowSeconds=line.WorkflowElapsed};
        events.Add(entry);
        Write("events.jsonl",JsonUtility.ToJson(entry)+Environment.NewLine,true);
    }
    public bool Export()
    {
        var snapshot=new Snapshot{runId=runId,state=line.Status,created=line.CreatedCount,delivered=line.DeliveredCount,target=line.Target,runningSeconds=line.Elapsed,workflowSeconds=line.WorkflowElapsed,playbackSpeed=WorkflowTiming.PlaybackSpeed,robotFault=line.mover.robot.IsDamaged,carriagePosition=line.mover.carriage.position,
            stations=line.stations.Select(s=>new Station{id=s.id,state=s.State.ToString(),part=s.Part?s.Part.Id:"",progress=s.progress,fault=s.HasFault}).ToArray(),
            activeAlarms=line.faults.alarms.Where(a=>a.active).Select(a=>a.Title).ToArray(),events=events.ToArray()};
        return Write("snapshot.json",JsonUtility.ToJson(snapshot,true),false);
    }
    bool Write(string name,string content,bool append)
    {
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            if(append)File.AppendAllText(Path.Combine(DirectoryPath,name),content);else File.WriteAllText(Path.Combine(DirectoryPath,name),content);
            LastError=null;return true;
        }
        catch(Exception e) when(e is IOException || e is UnauthorizedAccessException)
        {LastError=e.Message;Debug.LogWarning("[Factory log] "+LastError);return false;}
    }
}
