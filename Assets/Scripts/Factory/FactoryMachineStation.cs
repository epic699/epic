using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Serialization;

public class FactoryMachineStation : MonoBehaviour
{
    public int id;
    public float railPosition;
    public bool leftSide;
    public MachineOperationController machine;
    public Transform spindle;
    public Transform frame;
    public Vector3 loadPoint,approachPoint,holdPoint;
    public Quaternion entryRotation,blankRotation,shaftRotation;
    [SerializeField,FormerlySerializedAs("State")] FactoryStationState initialState=FactoryStationState.Idle;
    public FactoryStationState State
    {
        get=>line && line.Simulation!=null?(FactoryStationState)line.Simulation.MachinePhase(id,(int)initialState):initialState;
        set
        {
            if(line && line.Simulation!=null)line.Simulation.SetMachinePhase(id,(int)value);
            else initialState=value;
        }
    }
    public FactoryWorkpiece Part;
    public FactoryCarryable Pallet {get;private set;}
    public bool PalletClamped {get;private set;}
    [Tooltip("模拟定位夹紧机构未闭合，测试命令回读")]
    public bool clampBlocked;
    public int StartedCount,CompletedCount;
    public float progress,waitSince;
    public float processSeconds=30;
    [SerializeField] string fixtureModel="TP-JZ-01", palletInterface="TP-JZ-01";
    [SerializeField] int[] supportedOperations={0,1,2};
    [SerializeField,Min(.01f)] float toolChangeSeconds=1.2f;
    [SerializeField,Min(.01f)] float palletClampSeconds=.55f;
    public double SetupSeconds=>2*palletClampSeconds+toolChangeSeconds;
    public bool ArmClear=true;
    public FactoryProductionLine line;
    MaterialPropertyBlock lampBlock;
    Color lampColor;
    bool lampReady;
    public Vector3 Point(Vector3 local)=>frame.TransformPoint(local);
    public Quaternion Rotation(Quaternion local)=>frame.rotation*local;
    public bool Unavailable {get;private set;}
    internal bool ReturnUnfinished {get;private set;}
    public bool Supports(int step)=>supportedOperations.Contains(step);
    public string Capabilities=>string.Join(" / ",supportedOperations.Select(step=>(step+1).ToString()));
    public bool HasFault=>Unavailable || line.faults.Blocked(FactoryFaultKind.DoorSensor,id);

    public bool Maintenance {get;private set;}
    public void SetMaintenance(bool value)
    {
        if(value && (HasFault || State!=FactoryStationState.Idle || machine.IsBusy || Pallet))return;
        if(!value && !Maintenance)return;
        SetUnavailable(value,"Maintenance");
        if(Unavailable!=value)return;
        Maintenance=value;
        line.Record("Maintenance","OriginalComputer",name,value?"开始维护":"结束维护");
    }
    public void SetUnavailable(bool offline)=>SetUnavailable(offline,"OriginalComputer");
    internal void SetUnavailable(bool offline,string source)
    {
        if(offline==Unavailable)return;
        var command=line.Commands.Submit(offline?"MachineOffline":"MachineRestored",source,name,
            line.Finished?"订单已结束":null);
        if(!command.Accepted)return;
        Unavailable=offline;
        if(!offline)Maintenance=false;
        if(!offline)line.Experiment.Restored(this);
        if(offline && machine.IsBusy && (State==FactoryStationState.Loading || State==FactoryStationState.Processing))
            ReturnUnfinished=true;
        if(!machine.IsBusy)State=offline?FactoryStationState.Fault:FactoryStationState.Idle;
        if(!line.Commands.Complete(command,Unavailable==offline && (!offline || HasFault)?null:"机床可用性回读不一致"))return;
        line.Record(offline?"MachineOffline":"MachineRestored",source,name,
            offline?(source=="OriginalComputer"?"人工停用":"模拟故障")+"，未完工任务需改派":"机床已恢复");
    }

    public string PalletError(FactoryCarryable tray,bool allowWaiting=false)
    {
        if(tray.FixtureModel!=fixtureModel)return "机床不兼容夹具型号 "+tray.FixtureModel;
        if(tray.PalletInterface!=palletInterface)return "托盘定位接口不匹配";
        if(tray.HasCargo && !supportedOperations.Contains(tray.Operation))return "机床不支持工序 "+(tray.Operation+1);
        if(!allowWaiting && (HasFault || machine.IsBusy || machine.IsProcessing))return "机床尚未可用";
        return null;
    }

    public IEnumerator ProcessPallet(FactoryCarryable tray)
    {
        if(ReturnUnfinished || Unavailable || !line.Simulation.ReserveMachine(id,tray.ItemId))yield break;
        machine.IsBusy=true;
        Pallet=tray;
        State=FactoryStationState.Loading;
        if(line.IsPalletOrder)
        {
            var alarm=line.faults.Trigger(FactoryFaultKind.DoorSensor,line.CreatedCount,id);
            if(alarm!=null)
            {
                State=FactoryStationState.Fault;
                while(alarm.active)yield return null;
                State=FactoryStationState.Loading;
            }
        }
        if(!machine.TableIsLoading || !machine.DoorIsOpen || tray.transform.parent!=machine.carriage)
        {
            ReleasePallet(tray);
            yield break;
        }
        var receipt=line.Commands.Submit("MachineClamp",name,tray.ItemId);
        if(!receipt.Accepted){State=FactoryStationState.Ready;yield break;}
        var locating=line.BeginTimedAction("MachineClamp",tray.ItemId,palletClampSeconds,false);
        while(locating.State==FactorySimulationKernel.ActionState.Running)yield return null;
        var seat=machine.carriage.GetComponentInChildren<FactoryItemSocket>();
        PalletClamped=!clampBlocked && !ReturnUnfinished && tray && tray.gameObject.activeInHierarchy &&
            tray.transform.parent==machine.carriage && seat && seat.AlignmentError(tray)==null &&
            machine.TableIsLoading && machine.DoorIsOpen && (!line.Inspection || !line.Inspection.Blocked(tray));
        string clampError=PalletClamped?null:ReturnUnfinished?"机床停用，中断夹紧":name+" 定位或夹紧未到位，退盘改派";
        if(!line.Commands.Complete(receipt,clampError))
        {
            PalletClamped=false;
            State=FactoryStationState.Ready;
            yield break;
        }
        progress=0;
        StartedCount++;
        yield return machine.Process(tray.transform);
        if(!machine.IsProcessing || machine.DoorIsOpen || machine.DoorIsMoving)
        {
            yield return machine.ReturnTable();
            ReleasePallet(tray);
            yield break;
        }
        var change=line.BeginTimedAction("ToolChange",tray.ItemId,toolChangeSeconds,false);
        while(change.State==FactorySimulationKernel.ActionState.Running)yield return null;
        var job=line.Experiment.Begin(this,tray);
        State=FactoryStationState.Processing;
        var rest=spindle?spindle.localRotation:Quaternion.identity;
        double last=line.Simulation.Now;
        while(job.State==FactorySimulationKernel.ActionState.Running)
        {
            if(ReturnUnfinished || (line.Inspection && line.Inspection.Blocked(tray))){line.Simulation.Cancel(job);break;}
            double now=line.Simulation.Now;
            if(spindle)spindle.Rotate(Vector3.up,(float)(480*(now-last)),Space.World);
            last=now;
            progress=(float)job.ProgressAt(now);
            yield return null;
        }
        if(spindle)spindle.localRotation=rest;
        yield return machine.ReturnTable();
        while(line.DeviceLink && !line.DeviceLink.Ready)yield return null;
        var unload=line.Commands.Submit("MachineUnclamp",name,tray.ItemId);
        if(!unload.Accepted)yield break;
        var releasing=line.BeginTimedAction("MachineUnclamp",tray.ItemId,palletClampSeconds,false);
        while(releasing.State==FactorySimulationKernel.ActionState.Running)yield return null;
        PalletClamped=false;
        State=FactoryStationState.Ready;
        bool released=line.Commands.Complete(unload,!PalletClamped && machine.TableIsLoading && machine.DoorIsOpen &&
            seat && tray && tray.transform.parent==machine.carriage && seat.AlignmentError(tray)==null?null:"松夹位置、工作台或仓门未到位");
        if(released && job.State==FactorySimulationKernel.ActionState.Completed &&
            (!line.Inspection || !line.Inspection.Blocked(tray)) && tray.AdvanceOperation())
        {
            progress=1;
            CompletedCount++;
        }
        else progress=0;
    }

    internal void BeginUnload()
    {
        Pallet=null;
        State=FactoryStationState.Unloading;
    }

    internal void ReleasePallet(FactoryCarryable tray)
    {
        ReturnUnfinished=false;
        PalletClamped=false;
        State=HasFault?FactoryStationState.Fault:FactoryStationState.Idle;
        machine.IsBusy=false;
        Pallet=null;
        progress=0;
        line.Simulation.ReleaseMachine(id,tray.ItemId);
    }

    public void BeginProcessing()
    {
        StartedCount++;StartCoroutine(Process());
    }
    IEnumerator Process()
    {
        State=FactoryStationState.Loading;
        if(!ArmClear || !Part){line.Halt("机床 "+(id+1)+" 上料联锁未满足");yield break;}
        var alarm=line.faults.Trigger(FactoryFaultKind.DoorSensor,line.CreatedCount,id);
        if(alarm!=null){State=FactoryStationState.Fault;while(alarm.active)yield return null;State=FactoryStationState.Loading;}
        while(line.Paused)yield return null;
        yield return machine.Process(Part.transform);
        while(line.Paused)yield return null;
        if(machine.DoorIsOpen || machine.DoorIsMoving || !ArmClear){line.Halt("门未关好，禁止加工");yield break;}
        State=FactoryStationState.Processing;Part.State=FactoryPartState.Machining;
        line.Record("MachiningStarted","Device",Part.Id,name);
        Quaternion rest=spindle?spindle.localRotation:Quaternion.identity;
        var machining=line.BeginTimedAction("Machining",Part.Id,processSeconds,false);
        while(machining.State==FactorySimulationKernel.ActionState.Running || line.Paused)
        {
            if(line.Failed)yield break;
            progress=(float)machining.ProgressAt(line.Simulation.Now);
            if(spindle && !line.Paused)spindle.Rotate(Vector3.up,480*WorkflowTiming.DeltaTime,Space.World);
            yield return null;
        }
        if(spindle)spindle.localRotation=rest;
        Part.Finished();Part.shaft.transform.rotation=Rotation(shaftRotation);
        yield return machine.ReturnTable();
        while(line.Paused)yield return null;
        Part.transform.SetParent(line.partsRoot,true);
        Part.State=FactoryPartState.Ready;
        State=FactoryStationState.Ready;waitSince=line.Elapsed;progress=1;
        line.Record("MachiningCompleted","Device",Part.Id,name);
    }
    public void RefreshLamp()
    {
        var color=HasFault?new Color(1,.10f,.08f):State==FactoryStationState.Idle || State==FactoryStationState.Processing?new Color(.08f,1,.25f):new Color(1,.65f,.05f);
        if(!machine.indicator)return;
        if(lampReady && lampColor==color)return;
        lampReady=true;lampColor=color;if(lampBlock==null)lampBlock=new MaterialPropertyBlock();lampBlock.SetColor("_BaseColor",color);lampBlock.SetColor("_EmissionColor",color*1.5f);machine.indicator.SetPropertyBlock(lampBlock,0);
    }
}
