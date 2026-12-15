using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

// Serializes run evidence and snapshots from the production and logistics controllers.
public sealed class FactoryRunLog
{
    [Serializable] public sealed class Entry
    {
        public int sequence,created,delivered;
        public int station=-1;
        public string runId,utc,eventType,source,objectId,message,state,partState;
        public Vector3 partPosition;
        public string alarmId,alarmKind;
        public int alarmChoice=-1;
        public bool alarmActive;
        public bool accepted;
        public float runningSeconds,workflowSeconds;
        public double simulationSeconds;
    }
    [Serializable] public sealed class Station
    {
        public int id,started,completed;public string code,state,part;public float progress;public bool fault,doorOpen,doorMoving,processing,armClear;
        public Vector3 position;
    }
    [Serializable] public sealed class Workpiece
    {
        public string id,state;public int station;public bool active,finishedVisible;public Vector3 position;
    }
    [Serializable] public sealed class Slot
    {
        public string id,name,item,socketItem;
        public float metres,degrees;
        public bool autoAlign;
        public Vector3 position;
    }
    [Serializable] public sealed class Alarm
    {
        public string id,kind,title,feedback;public int station;public bool active,firstTry;
    }
    [Serializable] public sealed class SourceVersion
    {
        public string commit="",tree="",workingTree="Unavailable",note="Git provenance is available in the Unity Editor only.";
        public bool sceneUnsaved;
    }
    [Serializable] public sealed class Configuration
    {
        public string scene,unityVersion,applicationVersion;
        public int target,stationCount,outputCapacity,stockTotal,faultSeed;
        public bool directStockPickup,faultExercise,palletOrder;
        public float playbackSpeed,tempoMultiplier,validationStep;
        public float[] machiningSeconds;
    }
    [Serializable] public sealed class RunContext
    {
        public int schemaVersion=1;
        public bool orderStarted;
        public string runId,startedUtc,previousRunId,restartSource;
        public SourceVersion source;
        public Configuration sceneConfiguration,orderConfiguration;
    }
    [Serializable] public sealed class Snapshot
    {
        public FactorySimulationKernel.ItemState[] logistics;
        public FactorySimulationKernel.MachineState[] machineLedger;
        public FactoryCycleExperiment.Cycle[] machiningCycles;
        public int cycleRiskPercent;
        public FactoryFinishedRack.Delivery[] deliveries;
        public Slot[] slots;
        public int ledgerRejectedWrites;
        public string ledgerError;
        public FactoryInspection.Finding[] deviations;
        public int inspectionDetected,inspectionCorrected,clampReadbackFailures;
        public FactoryDeviceLink.Sample equipment;
        public FactoryHandlingMetrics handling;
        public string channelStatus;
        public int synchronizations,pendingCommands,failedCommands,unacknowledgedFailures;
        public double simulationSeconds;
        public string runId,clock="simulationSeconds is the event clock. runningSeconds and workflowSeconds are the legacy order measurements.",state;
        public int created,delivered,target;public float runningSeconds,workflowSeconds,playbackSpeed;
        public bool robotFault;public Vector3 carriagePosition;
        public string scene,unityVersion,task,consistencyError,heldPart;
        public RunContext context;
        public bool directStockPickup,faultExercise,completionVerified;
        public int faultSeed,stockTotal,stockRemaining,workInProgress,placedOutput;
        public float score;
        public int alarmCount,firstCorrect,wrongAnswers;
        public Workpiece[] workpieces;
        public Station[] stations;public string[] activeAlarms;public Entry[] events;
        public Alarm[] alarms;
    }
    readonly FactoryProductionLine line;
    readonly List<Entry> events=new List<Entry>();
    readonly string runId=DateTime.UtcNow.ToString("yyyyMMddTHHmmssfff")+"-"+Guid.NewGuid().ToString("N");
    readonly RunContext context;
    static readonly Encoding Utf8=new UTF8Encoding(false);
    public string LastError {get;private set;}
    public string RunId=>runId;
    public string DirectoryPath=>Path.Combine(Application.persistentDataPath,"FactoryRuns",runId);
    public IReadOnlyList<Entry> Events=>events;
    public Entry[] FindEvents(string objectId)=>events.Where(entry=>string.Equals(entry.objectId,objectId,StringComparison.Ordinal)).ToArray();
    public FactoryRunLog(FactoryProductionLine owner,string previousRunId="",string restartSource="")
    {
        line=owner;
        context=new RunContext{runId=runId,startedUtc=DateTime.UtcNow.ToString("o"),previousRunId=previousRunId,restartSource=restartSource,source=CaptureSourceVersion(Path.GetFullPath(Path.Combine(Application.dataPath,".."))),sceneConfiguration=CaptureConfiguration()};
#if UNITY_EDITOR
        context.source.sceneUnsaved=line.gameObject.scene.isDirty;
#endif
        SaveContext();
    }
    Configuration CaptureConfiguration()
    {
        var configuration=new Configuration{scene=line.gameObject.scene.path,unityVersion=Application.unityVersion,applicationVersion=Application.version,
            target=line.Target,stationCount=line.AllStations.Count,outputCapacity=line.outputSlots.Length,stockTotal=line.StockTotal,faultSeed=line.SimulationSeed,palletOrder=line.UsesPalletOrder,
            directStockPickup=line.directStockPickup,faultExercise=line.faultsEnabled,playbackSpeed=WorkflowTiming.PlaybackSpeed,tempoMultiplier=WorkflowTiming.SpeedMultiplier,
            machiningSeconds=line.AllStations.Select(s=>s.processSeconds).ToArray()};
#if UNITY_EDITOR
        configuration.validationStep=WorkflowTiming.ValidationStep;
#endif
        return configuration;
    }
    bool SaveContext()=>Write("metadata.json",JsonUtility.ToJson(context,true),false);
    public void CaptureOrderStart()
    {
        if(context.orderStarted)return;
        context.orderConfiguration=CaptureConfiguration();context.orderStarted=true;SaveContext();
    }
    public static SourceVersion CaptureSourceVersion(string projectRoot)
    {
        var version=new SourceVersion();
#if UNITY_EDITOR
        try
        {
            var identity=Git(projectRoot,"rev-parse --show-toplevel HEAD HEAD^{tree}").Trim().Split('\n');
            // Git resolves directory junctions; an empty prefix still requires the checkout root itself.
            if(identity.Length!=3 || Git(projectRoot,"rev-parse --show-prefix").Trim().Length!=0)
                throw new InvalidOperationException("Project root is not the Git checkout root.");
            version.commit=identity[1].Trim();version.tree=identity[2].Trim();
            version.workingTree=string.IsNullOrWhiteSpace(Git(projectRoot,"status --porcelain --untracked-files=normal"))?"Clean":"Dirty";
            version.note="Captured once when the scene run starts; untracked files count as changes.";
        }
        catch(Exception error) when(error is System.ComponentModel.Win32Exception || error is IOException || error is InvalidOperationException)
        {
            version.commit=version.tree="";version.workingTree="Unavailable";
            version.note="Git version could not be verified for this project root ("+error.GetType().Name+").";
        }
#endif
        return version;
    }
#if UNITY_EDITOR
    static string Git(string projectRoot,string arguments)
    {
        var start=new System.Diagnostics.ProcessStartInfo("git",arguments){WorkingDirectory=projectRoot,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        start.EnvironmentVariables["GIT_OPTIONAL_LOCKS"]="0";
        using(var process=System.Diagnostics.Process.Start(start))
        {
            var output=process.StandardOutput.ReadToEndAsync();var error=process.StandardError.ReadToEndAsync();
            if(!process.WaitForExit(3000)){process.Kill();throw new InvalidOperationException("Git query timed out.");}
            var result=output.GetAwaiter().GetResult();
            error.GetAwaiter().GetResult();
            if(process.ExitCode!=0)throw new InvalidOperationException("Git query failed.");
            return result;
        }
    }
#endif
    public void Append(string type,string source,string objectId,string message,bool accepted=true,FactoryAlarm alarm=null,int choice=-1)
    {
        var part=line.parts.FirstOrDefault(p=>p && p.Id==objectId);
        var entry=new Entry{runId=runId,sequence=events.Count+1,utc=DateTime.UtcNow.ToString("o"),eventType=type,source=source,objectId=objectId,message=message,accepted=accepted,state=line.Status,created=line.CreatedCount,delivered=line.DeliveredCount,runningSeconds=line.Elapsed,workflowSeconds=line.WorkflowElapsed,
            simulationSeconds=line.Simulation.Now,
            partState=part?part.State.ToString():"",station=part?part.StationId:alarm!=null?alarm.station:-1,partPosition=part?part.transform.position:Vector3.zero,
            alarmId=alarm!=null?alarm.Id:"",alarmKind=alarm!=null?alarm.kind.ToString():"",alarmChoice=choice,alarmActive=alarm!=null && alarm.active};
        events.Add(entry);
        Write("events.jsonl",JsonUtility.ToJson(entry)+Environment.NewLine,true);
    }
    public bool Export()
    {
        var snapshot=new Snapshot{context=context,runId=runId,state=line.Status,created=line.CreatedCount,delivered=line.DeliveredCount,target=line.Target,runningSeconds=line.Elapsed,workflowSeconds=line.WorkflowElapsed,playbackSpeed=WorkflowTiming.PlaybackSpeed,robotFault=line.mover.robot.IsDamaged,carriagePosition=line.mover.carriage.position,
            scene=line.gameObject.scene.path,unityVersion=Application.unityVersion,task=line.Task,consistencyError=line.StateConsistencyError()??"",heldPart=line.mover.Held?line.mover.Held.Id:"",directStockPickup=line.directStockPickup,faultExercise=line.faultsEnabled,faultSeed=line.SimulationSeed,
            logistics=line.Simulation.Snapshot(),machineLedger=line.Simulation.MachineSnapshot(),simulationSeconds=line.Simulation.Now,
            machiningCycles=line.Experiment.History.ToArray(),cycleRiskPercent=line.Experiment.Probability,
            ledgerRejectedWrites=line.Simulation.RejectedWrites,ledgerError=line.LedgerConsistencyError()??"",
            deviations=line.Inspection?line.Inspection.Findings:Array.Empty<FactoryInspection.Finding>(),
            equipment=line.DeviceLink?line.DeviceLink.Latest:null,handling=line.Handling,
            channelStatus=line.DeviceLink?line.DeviceLink.Status:"",synchronizations=line.DeviceLink?line.DeviceLink.SyncCount:0,
            pendingCommands=line.Commands.PendingCount,failedCommands=line.Commands.FailedCount,unacknowledgedFailures=line.Commands.Failures.Count,
            inspectionDetected=line.Inspection?line.Inspection.Detected:0,inspectionCorrected=line.Inspection?line.Inspection.Corrected:0,
            clampReadbackFailures=line.Inspection?line.Inspection.CommandFailures:0,
            stockTotal=line.StockTotal,stockRemaining=line.StockRemaining,workInProgress=line.WorkInProgress,placedOutput=line.PlacedOutput,completionVerified=line.Finished && line.CompletionError()==null,
            score=line.Score,alarmCount=line.faults.alarms.Count,firstCorrect=line.faults.firstCorrect,wrongAnswers=line.faults.wrongAnswers,
            workpieces=line.parts.Where(p=>p).Select(p=>new Workpiece{id=p.Id,state=p.State.ToString(),station=p.StationId,active=p.gameObject.activeInHierarchy,finishedVisible=p.HasFinishedVisual,position=p.transform.position}).ToArray(),
            stations=(line.UsesPalletOrder?line.AllStations:line.stations).OrderBy(s=>s.id).Select(s=>new Station{id=s.id,code=s.name,started=s.StartedCount,completed=s.CompletedCount,state=s.State.ToString(),part=s.Part?s.Part.Id:s.Pallet?s.Pallet.ItemId:"",progress=s.progress,fault=s.HasFault,doorOpen=s.machine.DoorIsOpen,doorMoving=s.machine.DoorIsMoving,processing=s.machine.IsProcessing,armClear=s.ArmClear,position=s.machine.carriage.position}).ToArray(),
            activeAlarms=line.faults.alarms.Where(a=>a.active).Select(a=>a.Title).ToArray(),events=events.ToArray(),
            alarms=line.faults.alarms.Select(a=>new Alarm{id=a.Id,kind=a.kind.ToString(),title=a.Title,feedback=a.feedback,station=a.station,active=a.active,firstTry=a.firstTry}).ToArray()};
        var placed=snapshot.logistics.Where(item=>item.state==FactorySimulationKernel.LocationState.InPlace).ToLookup(item=>item.location);
        snapshot.deliveries=line.Products?line.Products.Records.ToArray():Array.Empty<FactoryFinishedRack.Delivery>();
        snapshot.slots=line.gameObject.scene.GetRootGameObjects().SelectMany(root=>root.GetComponentsInChildren<FactoryItemSocket>(true))
            .Where(socket=>socket.isActiveAndEnabled).OrderBy(socket=>socket.SlotId,StringComparer.Ordinal)
            .Select(socket=>new Slot{id=socket.SlotId,name=socket.name,position=socket.transform.position,metres=socket.PositionTolerance,
                degrees=socket.AngleTolerance,autoAlign=socket.AutoAlign,item=placed[socket.SlotId].FirstOrDefault()?.id,
                socketItem=socket.Occupant?socket.Occupant.ItemId:""}).ToArray();
        // Rebuild missed appends from memory before claiming a complete checkpoint.
        if(!SaveContext() || !Write("events.jsonl",string.Concat(events.Select(e=>JsonUtility.ToJson(e)+Environment.NewLine)),false) || !Write("snapshot.json",JsonUtility.ToJson(snapshot,true),false))return false;
        LastError=null;return true;
    }
    bool Write(string name,string content,bool append)
    {
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            string path=Path.Combine(DirectoryPath,name);
            if(append)File.AppendAllText(path,content,Utf8);
            else
            {
                string temporary=path+".tmp";File.WriteAllText(temporary,content,Utf8);
                if(File.Exists(path))File.Replace(temporary,path,null);else File.Move(temporary,path);
            }
            return true;
        }
        catch(Exception e) when(e is IOException || e is UnauthorizedAccessException)
        {LastError=e.Message;Debug.LogWarning("[Factory log] "+LastError);return false;}
    }
}
