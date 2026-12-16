using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public partial class FactoryPalletTransfer : MonoBehaviour
{
    public enum TransferPhase { Idle, Aligning, ApproachingPickup, CheckingPickup, Carrying, Placing, Machining, Recovering, Fault }
    [System.Serializable]
    public class Arm
    {
        public RobotGrabController robot;
        public Transform carriage;
        public FactoryMachineStation station;
        public float turnRail;
        public Transform serviceEnd;
        [System.NonSerialized] public float minRail,maxRail;
        [System.NonSerialized] public Vector3 home;
        [System.NonSerialized] public float homeSide,heading;
    }

    [System.Serializable]
    public class WorkArea
    {
        public Transform dock,rawSlot;
        public GameObject preview,trayPreview;
        public float railStop;
        public Vector3 pickupDirection;
        [System.NonSerialized] internal FactoryPlacementPreview guidance;
        public FactoryItemSocket Infeed => rawSlot?rawSlot.GetComponent<FactoryItemSocket>():null;
    }

    [SerializeField] FactoryProductionLine line;
    [SerializeField] Arm arm1,arm2,arm3;
    [SerializeField] WorkArea area1,area2;
    internal Transform GuidePoint(int number,bool cart)
    {
        var area=number==1?area1:number==2?area2:null;
        return cart?area?.dock:area?.rawSlot;
    }
    [SerializeField] Transform bridge2,bridge3,machine1Slot,machine3Slot;
    [SerializeField] float bridgeRail2,bridgeRail3;
    [SerializeField,Min(1)] float signalTimeout=360;

    readonly List<Delivery> jobs=new List<Delivery>();
    const float DockRange=1.05f;
    const float Lift=.13f;
    bool stepByStep;
    public bool HasControl=>jobs.Count!=0;
    internal int ReturnArea(FactoryCarryable tray)
        =>area1?.Infeed && area1.Infeed.Occupant==tray?1:area2?.Infeed && area2.Infeed.Occupant==tray?2:0;
    internal bool GuideDelivery(out FactoryCarryable tray,out FactoryMachineStation station,out int area)
    {
        var job=jobs.Find(j=>j.waitingToReturn || j.entry?.Finished==true) ?? (jobs.Count>0?jobs[0]:null);
        tray=job?.Payload;
        station=job?.jobStation;
        area=job==null?0:job.activeArea==area1?1:2;
        return job!=null;
    }
    public bool StepMode=>stepByStep;
    public TransferPhase Phase=>jobs.Find(j=>j.CanRecover)?.Phase??(HasControl?jobs[0].Phase:TransferPhase.Idle);
    public string WaitingForStep=>jobs.Find(j=>j.WaitingForStep!=null)?.WaitingForStep;
    public string Status {get;private set;}
    FactoryMachineStation selectedFirst,selectedSecond;

    void Awake()
    {
        if(line)line.Arms=new[]{arm1?.robot,arm2?.robot,arm3?.robot};
        ShowDockPreview(null);
        foreach(var arm in new[]{arm1,arm2,arm3})
        {
            if(arm==null || !arm.carriage || !arm.robot)continue;
            arm.home=arm.carriage.position;
            arm.homeSide=Mathf.Sign(arm.robot.grip.forward.x);
        }
        if(area1!=null && arm1!=null && machine1Slot)
            SetServiceRange(arm1,area1.railStop,machine1Slot.position.z);
        if(area2!=null && arm2!=null)SetServiceRange(arm2,area2.railStop,bridgeRail2,false);
        if(arm3!=null && machine3Slot)SetServiceRange(arm3,bridgeRail3,machine3Slot.position.z);
    }

    static void SetServiceRange(Arm arm,float first,float second,bool canTurnAtMachine=true)
    {
        float turn=canTurnAtMachine?arm.turnRail:arm.home.z;
        arm.minRail=Mathf.Min(arm.home.z,turn,first,second);
        arm.maxRail=Mathf.Max(arm.home.z,turn,first,second);
        if(arm.serviceEnd)arm.maxRail=Mathf.Max(arm.maxRail,arm.serviceEnd.position.z);
    }

    void Start()
    {
        if(!line)return;
        foreach(var arm in new[]{arm1,arm2,arm3})
            if(arm!=null && arm.carriage)line.ReportResource(arm.carriage.name,"Robot",arm.carriage);
    }

    public bool TrySelectStation(FactoryMachineStation station,string source="MachinePanel")
    {
        var seat=StationSeat(station);
        var arm=AssignedArm(seat);
        string error=arm==null?"机床不在机械臂的可达服务区":station.HasFault?"机床故障，请选择其他机床":null;
        if(error==null && line.IsPalletOrder)
        {
            FactoryDispatch.Job next=null;
            foreach(var ticket in line.Dispatch.Tickets)
                foreach(var job in ticket.Jobs)
                    if(next==null && job.Material && job.Editable && !job.Station)next=job;
            next??=line.Dispatch.Next;
            if(!line.Dispatch.Assign(next,station,source)){SetStatus("没有可派工的任务");return false;}
            SetStatus(next.Code+" 已指定 "+station.name);
            return true;
        }
        var receipt=line.Commands.Submit("SelectPalletStation",source,station?station.name:"",error);
        if(!receipt.Accepted){SetStatus(receipt.Reason);return false;}
        if(arm==arm1)selectedFirst=station;
        else selectedSecond=station;
        if(!line.Commands.Complete(receipt,(arm==arm1?selectedFirst:selectedSecond)==station?null:"目标机床回读失败"))return false;
        SetStatus((arm==arm1?"1":"2")+"号工作区下一盘派往 "+station.name);
        return true;
    }

    static Transform StationSeat(FactoryMachineStation station)
    {
        if(!station || !station.machine || !station.machine.carriage)return null;
        var socket=station.machine.carriage.GetComponentInChildren<FactoryItemSocket>();
        return socket?socket.transform:null;
    }

    Arm AssignedArm(Transform seat)
    {
        if(!seat)return null;
        foreach(var arm in new[]{arm1,arm2,arm3})
        {
            if(arm==null || !arm.carriage || seat.position.z<arm.minRail || seat.position.z>arm.maxRail)continue;
            float side=seat.position.x-arm.carriage.position.x;
            if(arm==arm1?side<-.5f && side>-3f:side>.5f && side<3f)return arm;
        }
        return null;
    }

    WorkArea FindDock(FactoryCarryable item,float range)
    {
        if(!isActiveAndEnabled || !item || (!item.groundOnly && item.Kind!=FactoryCarryable.ItemKind.Tray))return null;
        float first=DockDistance(item,area1),second=DockDistance(item,area2);
        if(Mathf.Min(first,second)>range)return null;
        var area=first<=second?area1:area2;
        return item.groundOnly && !item.HasCargo && !area.Infeed.Occupant?null:area;
    }

    static float DockDistance(FactoryCarryable item,WorkArea area)
    {
        if(area==null || !area.rawSlot)return float.PositiveInfinity;
        if(item.groundOnly)return area.dock?Vector3.Distance(item.transform.position,area.dock.position):float.PositiveInfinity;
        return Vector3.Distance(item.transform.TransformPoint(item.LocalBounds.center),area.rawSlot.position);
    }

    public int NearbyArea(FactoryCarryable item)
    {
        var area=FindDock(item,DockRange);
        return area==null?0:area==area1?1:2;
    }

    public GameObject CreateCartPreview(Transform dock)
    {
        if(area1==null || !area1.preview)return null;
        var preview=Instantiate(area1.preview,dock.position,dock.rotation,area1.preview.transform.parent);
        preview.name="出库口空车对齐投影";
        preview.SetActive(false);
        foreach(var collider in preview.GetComponentsInChildren<Collider>(true))collider.enabled=false;
        return preview;
    }

    public void ShowDockPreview(FactoryCarryable held)
    {
        var near=FindDock(held,3.6f);
        SetPreview(area1,near,held);
        SetPreview(area2,near,held);
    }

    void SetPreview(WorkArea area,WorkArea near,FactoryCarryable held)
    {
        if(area==null)return;
        if(area.guidance==null)
        {
            if(area.preview)area.preview.SetActive(false);
            if(area.trayPreview)area.trayPreview.SetActive(false);
            area.guidance=new FactoryPlacementPreview();
        }
        if(area!=near || !held)
        {
            area.guidance.Show(null,FactoryPlacementPreview.State.Hidden);
            return;
        }
        string error=DeliveryError(area,held,out _,out _,out _,out bool queued);
        var state=error!=null?FactoryPlacementPreview.State.Blocked
            :queued || DockDistance(held,area)>DockRange?FactoryPlacementPreview.State.Approach:FactoryPlacementPreview.State.Ready;
        area.guidance.Show(held.groundOnly?area.preview:area.trayPreview,state,held);
    }

    public bool RequiresRelay(FactoryMachineStation station)
    {
        return arm3!=null && AssignedArm(StationSeat(station))==arm3;
    }

    public int AreaOf(FactoryMachineStation station)
    {
        var arm=AssignedArm(StationSeat(station));
        return arm==null?0:arm==arm1?1:2;
    }

    public string DockError(FactoryCarryable item)
    {
        var area=FindDock(item,DockRange);
        return area==null?"请靠近工作区对接位":DeliveryError(area,item,out _,out _,out _,out _);
    }

    static bool Ready(Arm arm)=>arm!=null && arm.robot && arm.robot.isActiveAndEnabled && !arm.robot.IsDamaged && !arm.robot.IsBusy;
    bool ArmsReady(Arm processor)=>Ready(processor) && (processor!=arm3 || Ready(arm2));
    bool Reserved(WorkArea area)=>jobs.Exists(j=>j.activeArea==area && j.platform);
    bool Returning(WorkArea area)=>jobs.Exists(j=>j.activeArea==area && j.waitingToReturn);
    public bool InService(FactoryMachineStation station)=>jobs.Exists(j=>j.ownsStation && j.jobStation==station);

    string DeliveryError(WorkArea area,FactoryCarryable item,out FactoryMachineStation machine,
        out Arm processor,out bool passToThird,out bool delay)
    {
        machine=null;
        processor=null;
        passToThird=delay=false;
        if(!item.IsHeld)return "请先按 E 握住推车或托盘";
        if(!line || (line.Running && !line.IsPalletOrder))return "设备正在执行其他任务";
        if(line.Paused || line.Failed)return "产线已暂停或停止";
        if(Reserved(area))return "平台正在交接，请稍候";
        if(item.groundOnly && !item.HasCargo)
        {
            var output=area.Infeed.Occupant;
            if(!output || !output.CanPickUp)return "平台暂无可取托盘";
            return item.LoadSocket && item.LoadSocket.CanReceive(output)?null:"推车无法接盘";
        }
        if(Returning(area))return "请先等待机床归盘";
        var payload=item.groundOnly?item.Cargo:item;
        var admission=line.AdmissionError(payload);
        if(admission!=null)return admission;
        if(payload.IsFinishedPart)return "成品请送到装夹台领取";
        bool second=area==area2;
        var required=line.RequiredStation(payload);
        if(line.IsPalletOrder && !required)return "请先在电脑为 "+line.Dispatch.Find(payload.Cargo)?.Code+" 指定机床";
        machine=required?required:second?(selectedSecond?selectedSecond:arm3.station):(selectedFirst?selectedFirst:arm1.station);
        processor=AssignedArm(StationSeat(machine));
        if(processor==null || (second?processor==arm1:processor!=arm1))
            return required?"请前往 "+required.name+" 所在工作区":"机床不在此工作区";
        if(machine.HasFault)return machine.name+" 故障，请在电脑改派";
        if(InService(machine))return machine.name+" 已占用，请等待或改派";
        passToThird=second && processor==arm3;
        delay=!ArmsReady(processor);
        if(!area.Infeed || !area.Infeed.CanReceive(payload))return "请先取走平台上的托盘";
        if(passToThird && (!bridge2 || !bridge3))return "交接辊道配置不完整";
        if(passToThird && (bridgeRail2>=bridgeRail3 || arm2.maxRail>=arm3.minRail))return "轨道二的服务区重叠";
        return machine.PalletError(payload);
    }

    public bool TryDock(FactoryCarryable item,string source="Player:E")
    {
        var area=FindDock(item,DockRange);
        if(area==null)return false;
        var error=DeliveryError(area,item,out var machine,out var processor,out var relay,out _);
        bool collect=item.groundOnly && !item.HasCargo;
        var payload=collect?area.Infeed.Occupant:item.groundOnly?item.Cargo:item;
        var receipt=line.Commands.Submit(collect?"CollectPallet":"DeliverPallet",source,payload?payload.ItemId:item.ItemId,error,900);
        if(!receipt.Accepted){SetStatus(receipt.Reason);return false;}
        if(!collect && !line.OrderAdmit(payload))
        {
            line.Commands.Complete(receipt,"订单登记失败");
            SetStatus("订单登记失败");
            return false;
        }
        var job=new Delivery(this,area,item.groundOnly?item:null,payload,machine,processor,relay,receipt);
        jobs.Add(job);
        if(item.groundOnly)item.SetTransferLocked(true);
        if(collect)payload.SetTransferLocked(true);
        else
        {
            if(!item.groundOnly)payload.BeginTransfer();
            if(job.entry!=null)job.entry.Committed=true;
            machine.State=FactoryStationState.Loading;
            machine.machine.IsBusy=true;
        }
        StartCoroutine(collect?job.Collect():job.Execute());
        ShowDockPreview(null);
        return true;
    }

    public bool SetStepMode(bool enabled)
    {
        var receipt=line.Commands.Submit("SetStepMode","Keyboard:F8","Line",HasControl && enabled?"正在交接，暂不能进入分段执行":null);
        if(!receipt.Accepted)return false;
        stepByStep=enabled;
        if(!line.Commands.Complete(receipt,StepMode==enabled?null:"分段执行设置失败"))return false;
        SetStatus(enabled?"已开启分段执行，使用 F9 执行等待中的步骤":"已恢复自动执行");
        return true;
    }
    public bool NextSegment()
    {
        var job=jobs.Find(j=>j.WaitingForStep!=null && !j.advanceRequested);
        var receipt=line.Commands.Submit("NextSegment","Keyboard:F9","Line",job==null?"没有等待执行的步骤":null);
        if(!receipt.Accepted)return false;
        job.advanceRequested=true;
        return line.Commands.Complete(receipt,job.advanceRequested?null:"未收到推进信号");
    }
    public bool CanRecover=>jobs.Exists(j=>j.CanRecover);
    public void Recover()=>jobs.Find(j=>j.CanRecover)?.Recover();
    void OnDisable()
    {
        StopAllCoroutines();
        foreach(var job in jobs.ToArray())job.Interrupt();
    }
    void SetStatus(string message)
    {
        Status=message;
        Debug.Log("[Pallet transfer] "+message,this);
    }
}
