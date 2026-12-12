using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class FactoryPalletTransfer : MonoBehaviour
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
        [System.NonSerialized] public Quaternion homeRotation;
        [System.NonSerialized] public float homeSide;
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
    [SerializeField] Transform bridge2,bridge3,machine1Slot,machine3Slot;
    [SerializeField] float bridgeRail2,bridgeRail3;
    [SerializeField,Min(1)] float signalTimeout=360;

    sealed class Delivery
    {
        public WorkArea Area;
        public FactoryCarryable Cart,Tray;
        public FactoryMachineStation Station;
        public Arm Arm;
        public Transform Seat;
        public bool Relay,Ready;
        public FactoryCommandChannel.Receipt Receipt;
    }
    readonly List<Delivery> waiting=new List<Delivery>();

    const float DockRange=1.05f;
    const float Lift=.13f;
    FactoryCarryable cart,tray;
    WorkArea activeArea;
    FactoryCommandChannel.Receipt delivery;
    FactoryMachineStation selectedFirst,selectedSecond,jobStation;
    Transform jobSeat;
    Arm jobArm;
    bool handoff;
    float trayHalfHeight,gripRadius;
    bool failed;
    bool stepByStep, advanceRequested;
    public bool HasControl=>tray || waiting.Count>0;
    public bool StepMode=>stepByStep;
    public TransferPhase Phase {get;private set;}
    public string WaitingForStep {get;private set;}
    public string Status {get;private set;}

    void Awake()
    {
        ShowDockPreview(null);
        foreach(var arm in new[]{arm1,arm2,arm3})
        {
            if(arm==null || !arm.carriage || !arm.robot)continue;
            arm.home=arm.carriage.position;
            arm.homeRotation=arm.robot.transform.rotation;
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
            if(arm!=null && arm.carriage)line.ReportResource(arm.carriage.name,"Robot",arm.carriage.position);
    }

    public bool TrySelectStation(FactoryMachineStation station,string source="MachinePanel")
    {
        var seat=StationSeat(station);
        var arm=AssignedArm(seat);
        string error=HasControl?"整盘转运进行中":arm==null?"机床不在机械臂的可达服务区":null;
        var receipt=line.Commands.Submit("SelectPalletStation",source,station?station.name:"",error);
        if(error!=null){SetStatus(error);return false;}
        if(arm==arm1)selectedFirst=station;
        else selectedSecond=station;
        line.Commands.Complete(receipt);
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
        if(!isActiveAndEnabled || !item || (item.groundOnly?!item.HasCargo:item.Kind!=FactoryCarryable.ItemKind.Tray))return null;
        float first=DockDistance(item,area1),second=DockDistance(item,area2);
        if(Mathf.Min(first,second)>range)return null;
        return first<=second?area1:area2;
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
        area.guidance.Show(held.groundOnly?area.preview:area.trayPreview,state);
    }

    public string DockError(FactoryCarryable item)
    {
        var area=FindDock(item,DockRange);
        return area==null?"请靠近工作区对接位":DeliveryError(area,item,out _,out _,out _,out _);
    }

    string DeliveryError(WorkArea area,FactoryCarryable item,out FactoryMachineStation machine,
        out Arm processor,out bool passToThird,out bool delay)
    {
        machine=null;
        processor=null;
        passToThird=delay=false;
        if(!item.IsHeld)return "请先按 E 握住推车或托盘";
        if(area==activeArea || waiting.Exists(job=>job.Area==area))return "原料位已有预约，请等待归盘";
        if(!line || (line.Running && !line.IsPalletOrder))return "设备正在执行其他任务";
        var payload=item.groundOnly?item.Cargo:item;
        var admission=line.AdmissionError(payload);
        if(admission!=null)return admission;
        bool second=area==area2;
        var required=line.RequiredStation(payload);
        machine=required?required:second?(selectedSecond?selectedSecond:arm3.station):(selectedFirst?selectedFirst:arm1.station);
        processor=AssignedArm(StationSeat(machine));
        if(processor==null || (second?processor==arm1:processor!=arm1))
            return required?"请前往 "+required.name+" 所在工作区":"机床不在此工作区";
        passToThird=second && processor==arm3;
        delay=HasControl || !Ready(second?arm2:arm1) || (passToThird && !Ready(arm3));
        if(!area.Infeed || !area.Infeed.CanReceive(payload))return "请先取走原料位的托盘";
        if(passToThird && (!bridge2 || !bridge3))return "交接辊道配置不完整";
        if(passToThird && (bridgeRail2>=bridgeRail3 || arm2.maxRail>=arm3.minRail))return "轨道二的服务区重叠";
        return machine.PalletError(payload,delay);
    }

    public bool TryDock(FactoryCarryable item)
    {
        var area=FindDock(item,DockRange);
        if(area==null)return false;
        var error=DeliveryError(area,item,out var machine,out var processor,out var passToThird,out var delay);
        var payload=item.groundOnly?item.Cargo:item;
        if(error!=null || !line.OrderAdmit(payload))
        {
            line?.Commands.Submit("DeliverPallet","Player:E",payload.ItemId,error??"订单登记失败");
            SetStatus(error??"订单登记失败");
            return false;
        }
        var seat=StationSeat(machine);
        var job=new Delivery{Area=area,Station=machine,Seat=seat,Arm=processor,Relay=passToThird,
            Cart=item.groundOnly?item:null,Tray=payload,Receipt=line.Commands.Submit("DeliverPallet","Player:E",payload.ItemId)};
        if(job.Cart)job.Cart.SetTransferLocked(true);
        else job.Tray.BeginTransfer();
        if(delay)
        {
            waiting.Add(job);
            StartCoroutine(PrepareQueued(job));
        }
        else BeginDelivery(job);
        ShowDockPreview(null);
        return true;
    }

    void BeginDelivery(Delivery job)
    {
        failed=false;
        activeArea=job.Area;
        jobStation=job.Station;
        jobSeat=job.Seat;
        jobArm=job.Arm;
        handoff=job.Relay;
        cart=job.Cart;
        tray=job.Tray;
        delivery=job.Receipt;
        bool second=activeArea==area2;
        var sender=second?arm2:arm1;
        sender.robot.SetWorkflowState(true,false);
        if(handoff)arm3.robot.SetWorkflowState(true,false);
        if(job.Ready)
        {
            tray.BeginTransfer();
            tray.RecordPlacement(activeArea.Infeed.SlotId,FactorySimulationKernel.LocationState.InPlace);
            StartCoroutine(ExecuteDelivery(activeArea,second,true));
        }
        else StartCoroutine(ExecuteDelivery(activeArea,second,false));
    }

    IEnumerator PrepareQueued(Delivery job)
    {
        if(job.Cart)
        {
            yield return Slide(job.Cart.transform,job.Area.dock.position,job.Area.dock.rotation,1.35f);
            job.Tray.BeginTransfer();
        }
        var pose=job.Area.Infeed.Placement(job.Tray);
        yield return Slide(job.Tray.transform,pose.position,pose.rotation,1.15f);
        if(!job.Area.Infeed.TryMount(job.Tray) || !PublishReady(job.Area,job.Tray))
        {
            RejectQueued(job,"原料位落位或排队失败");
            yield break;
        }
        job.Tray.SetTransferLocked(true);
        job.Ready=true;
    }

    void Update()
    {
        if(tray || !line || (line.Running && !line.IsPalletOrder) || line.Paused || line.Failed || waiting.Count==0)return;
        var next=waiting[0];
        if(!next.Ready)return;
        var unit=next.Area==area2?"Unit-2":"Unit-1";
        if(line.Simulation.NextSignal(unit)==null){RejectQueued(next,"原料位排队超时");return;}
        if(!Ready(next.Area==area2?arm2:arm1) || (next.Relay && !Ready(arm3)))return;
        var error=next.Station.PalletError(next.Tray);
        if(error!=null){RejectQueued(next,error);return;}
        waiting.RemoveAt(0);
        BeginDelivery(next);
    }

    void RejectQueued(Delivery job,string error)
    {
        waiting.Remove(job);
        if(job.Ready && line && job.Area.Infeed)
            line.Simulation.Consume(job.Area==area2?"Unit-2":"Unit-1",job.Area.Infeed.SlotId);
        if(job.Tray)job.Tray.FinishTransfer();
        if(job.Cart)job.Cart.SetTransferLocked(false);
        if(line)line.Commands.Complete(job.Receipt,error);
        SetStatus(error+"，请到原料位取回托盘");
    }

    bool PublishReady(WorkArea area,FactoryCarryable item)
    {
        string unit=area==area2?"Unit-2":"Unit-1";
        if(!line.Simulation.Publish(unit,area.Infeed.SlotId,"PalletReady",item.ItemId,signalTimeout))return false;
        line.Record("SignalPublished","Logistics",item.ItemId,unit+" / PalletReady");
        return true;
    }

    IEnumerator ExecuteDelivery(WorkArea area,bool relay,bool staged)
    {
        if(cart && !staged)
        {
            SetStatus(relay?"2号工作区推车正在对齐":"1号工作区推车正在对齐");
            yield return Slide(cart.transform,area.dock.position,area.dock.rotation,1.35f);
            tray.BeginTransfer();
        }
        var scale=tray.transform.lossyScale;
        var extents=Vector3.Scale(tray.LocalBounds.extents,scale);
        trayHalfHeight=Mathf.Abs(extents.z);
        gripRadius=Mathf.Max(Mathf.Abs(extents.x),Mathf.Abs(extents.y))-.055f;
        if(!staged)
        {
            SetPhase(TransferPhase.Aligning,cart?"整盘从推车滑入固定原料位":"手持托盘正在对齐固定原料位");
            yield return SlideTray(area.rawSlot,1.15f);
            string error=area.Infeed.AlignmentError(tray);
            if(error!=null || !tray.RecordPlacement(area.Infeed.SlotId,FactorySimulationKernel.LocationState.InPlace))Stop(error??"原料位占用冲突");
            if(!failed && !PublishReady(area,tray))Stop("原料位存在未处理信号");
        }
        if(!failed)yield return Run(area,relay);
        if(failed)
        {
            if(NeedsSafeHold())
            {
                line.Commands.Complete(delivery,Status);
                recoveryReady=true;
                SetPhase(TransferPhase.Fault,Status+" · 按 T 退盘");
                yield break;
            }
            Phase=TransferPhase.Recovering;
            tray.transform.SetParent(null,true);
            yield return SlideTray(area.rawSlot,1.15f);
            if(area.Infeed)area.Infeed.TryMount(tray);
            FinishCycle(relay);
        }
    }

    static bool Ready(Arm arm)=>arm!=null && arm.robot && arm.robot.isActiveAndEnabled && !arm.robot.IsDamaged && !arm.robot.IsBusy;

    IEnumerator Run(WorkArea area,bool relay)
    {
        var sender=relay?arm2:arm1;
        var pickupDirection=area.pickupDirection.sqrMagnitude>.1f?area.pickupDirection.normalized:(relay?Vector3.left:Vector3.right);
        yield return WaitForStep("取料");
        if(failed)yield break;
        SetPhase(TransferPhase.ApproachingPickup,"机械臂正在前往原料位");
        yield return Face(sender,pickupDirection);
        yield return Travel(sender,area.railStop);
        if(failed)yield break;
        string unit=relay?"Unit-2":"Unit-1";
        var signal=line.Simulation.Consume(unit,area.Infeed.SlotId);
        if(signal==null || signal.Item!=tray.ItemId){Stop("原料位取盘信号失效");yield break;}
        line.Record("SignalConsumed","Robot",tray.ItemId,unit+" / PalletReady");
        SetPhase(TransferPhase.CheckingPickup,"校验托盘原料位和夹持条件");
        var dropError=area.Infeed.AlignmentError(tray);
        if(dropError!=null || !tray.IsTransferLocked){Stop(dropError??"托盘已经解除转运锁定");yield break;}
        SetStatus(relay?"2号机械臂从原料位取盘":"1号机械臂从原料位取盘");
        yield return Pick(sender,pickupDirection);
        if(failed)yield break;

        if(handoff)
        {
            SetStatus("2号机械臂放盘到交接辊道");
            yield return Travel(arm2,bridgeRail2);
            yield return Face(arm2,Vector3.left);
            yield return PutOn(arm2,bridge2,Vector3.left);
            if(failed)yield break;
            yield return SlideTray(bridge3,1.45f);
            yield return Face(arm3,Vector3.left);
            yield return Travel(arm3,bridgeRail3);
            SetStatus("3号机械臂从交接辊道接盘");
            yield return Pick(arm3,Vector3.left);
            if(failed)yield break;
            yield return ProcessStages(arm3,1f,"3号");
            if(failed)yield break;
            yield return Travel(arm3,bridgeRail3);
            SetStatus("3号机械臂归还托盘，向2号侧移载");
            yield return PutOn(arm3,bridge3,Vector3.left);
            if(failed)yield break;
            yield return SlideTray(bridge2,1.45f);
            SetStatus("2号机械臂接回托盘");
            yield return Pick(arm2,Vector3.left);
            if(failed)yield break;
        }
        else
        {
            yield return ProcessStages(jobArm,relay?1f:-1f,relay?"2号":"1号");
            if(failed)yield break;
        }

        yield return Travel(sender,area.railStop);
        yield return Face(sender,pickupDirection);
        SetStatus("托盘回到固定原料位");
        yield return PutOn(sender,area.rawSlot,pickupDirection);
        if(failed)yield break;
        if(cart)
        {
            SetStatus("整盘正在滑回推车");
            var pose=cart.LoadSocket.Placement(tray);
            yield return Slide(tray.transform,pose.position,pose.rotation,1.15f);
            if(!cart.LoadSocket.TryMount(tray)){Stop("推车挂接失败");yield break;}
            var error=cart.LoadSocket.AlignmentError(tray);
            if(error!=null){Stop(error);yield break;}
        }
        else if(!area.Infeed.TryMount(tray)){Stop("原料位挂接失败");yield break;}
        SetStatus(cart?"整盘已回到推车，机械臂复位中":"整盘已回到固定原料位，机械臂复位中");
        yield return Home(sender);
        if(handoff)yield return Home(arm3);
        string finished=handoff?"2、3号机械臂交接演示完成":relay?"2号机械臂整盘演示完成":"1号机械臂整盘演示完成";
        FinishCycle(relay);
        SetStatus(finished);
    }

    IEnumerator ProcessStages(Arm arm,float side,string label)
    {
        while(!failed)
        {
            int operation=tray.Operation;
            yield return AtMachine(arm,jobSeat,side,label);
            if(failed || tray.Operation==operation)yield break;
            var next=line.RequiredStation(tray);
            if(!next)yield break;
            var nextSeat=StationSeat(next);
            if(AssignedArm(nextSeat)!=arm || next.PalletError(tray)!=null)
            {
                line.Record("AwaitingNextOperation","Logistics",tray.ItemId,"等待人工推车转序至 "+next.name);
                yield break;
            }
            jobStation=next;
            jobSeat=nextSeat;
            line.Record("DirectNextOperation","Scheduler",tray.ItemId,"在所属服务区内直转 "+next.name);
        }
    }

    IEnumerator AtMachine(Arm arm,Transform seat,float side,string label)
    {
        var machine=jobStation.machine;
        string error=jobStation.PalletError(tray);
        if(error!=null){Stop(error);yield break;}
        float turn=arm.station==jobStation?arm.turnRail:Mathf.Clamp(seat.position.z-2f,arm.minRail,arm.maxRail);
        yield return Travel(arm,turn);
        var direction=Vector3.right*side;
        yield return Face(arm,direction);
        yield return Travel(arm,seat.position.z);
        if(failed)yield break;
        yield return WaitForStep("装夹");
        SetStatus(label+"机械臂向 "+jobStation.name+" 上料");
        yield return machine.OpenDoor();
        if(!machine.DoorIsOpen || !machine.TableIsLoading){Stop("机床门或工作台尚未到位");yield break;}
        yield return PutOn(arm,seat,direction,machine.carriage);
        if(failed)yield break;
        if(tray.transform.parent!=machine.carriage){Stop("工作台挂接回读失败");yield break;}
        if(tray.HasCargo)
        {
            yield return WaitForStep("加工");
            SetPhase(TransferPhase.Machining,label+"机械臂已撤离，机床开始加工");
            int operation=tray.Operation;
            yield return jobStation.ProcessPallet(tray);
            if(tray.Operation!=operation+1 || jobStation.PalletClamped){Stop("加工完成或松夹回读失败");yield break;}
            string unit=arm==arm3?"Unit-3":arm==arm2?"Unit-2":"Unit-1";
            string machineSlot=FactoryObjectIdentity.SlotFor(seat);
            if(!line.Simulation.Publish(unit,machineSlot,"MachiningComplete",tray.ItemId,120)){Stop("机床完工信号被占用");yield break;}
            line.Record("SignalPublished","CNC",tray.ItemId,unit+" / MachiningComplete");
            if(line.Simulation.Consume(unit,machineSlot)==null){Stop("机床完工信号失效");yield break;}
            line.Record("SignalConsumed","Robot",tray.ItemId,unit+" / MachiningComplete");
        }
        SetStatus(label+"机械臂从 "+jobStation.name+" 取盘");
        yield return Pick(arm,direction);
        if(failed)yield break;
        yield return machine.Finish();
        yield return Travel(arm,turn);
        yield return Face(arm,-direction);
    }

    Vector3 TrayCenter=>tray.transform.TransformPoint(tray.LocalBounds.center);
    Vector3 SeatCenter(Transform seat)=>seat.position+Vector3.up*trayHalfHeight;
    static Quaternion GripRotation(Vector3 direction)
        => Quaternion.LookRotation(direction,Vector3.Cross(direction,Vector3.up));

    Vector3 GripAt(Vector3 center,Vector3 direction)
        => center-direction*gripRadius-Vector3.up*(trayHalfHeight-.011f);

    static Vector3 Inside(Arm arm,Vector3 center,Vector3 direction)
        => center+direction*(1.06f-Vector3.Dot(center-arm.carriage.position,direction));

    IEnumerator Pick(Arm arm,Vector3 direction)
    {
        var center=TrayCenter;
        var lifted=center+Vector3.up*Lift;
        var rotation=GripRotation(direction);
        yield return arm.robot.WorkflowFingers(true);
        yield return GripMove(arm,GripAt(Inside(arm,lifted,direction),direction),rotation,"取盘进站");
        yield return GripMove(arm,GripAt(lifted,direction),rotation,"对准托盘边缘");
        yield return GripMove(arm,GripAt(center,direction),rotation,"托盘夹持位置");
        if(failed)yield break;
        yield return arm.robot.WorkflowFingers(false);
        tray.transform.SetParent(arm.robot.grip,true);
        SetPhase(TransferPhase.Carrying,arm.carriage.name+"已夹持整盘");
        tray.RecordPlacement(FactoryObjectIdentity.PathFor(arm.robot.grip),FactorySimulationKernel.LocationState.InTransit);
        arm.robot.SetWorkflowState(true,true);
        yield return CarryTo(arm,lifted,"抬盘");
        yield return CarryTo(arm,Inside(arm,lifted,direction),"带盘撤离");
        var stowed=arm.carriage.position+direction*.88f+(Mathf.Abs(direction.x)>.5f?Vector3.forward:Vector3.right)*.40f;
        stowed.y=1.78f;
        yield return CarryTo(arm,stowed,"收臂转运");
    }

    IEnumerator PutOn(Arm arm,Transform seat,Vector3 direction,Transform support=null)
    {
        if(failed)yield break;
        SetPhase(TransferPhase.Placing,arm.carriage.name+"正在落盘");
        var center=SeatCenter(seat);
        var lifted=center+Vector3.up*Lift;
        yield return CarryTo(arm,Inside(arm,lifted,direction),"载盘进站");
        yield return CarryTo(arm,lifted,"伸盘");
        yield return CarryTo(arm,center,"托盘落位");
        if(failed)yield break;
        tray.transform.SetParent(support,true);
        if(!tray.RecordPlacement(FactoryObjectIdentity.SlotFor(seat),FactorySimulationKernel.LocationState.InPlace))
        {
            Stop("目标槽位已占用");
            yield break;
        }
        arm.robot.SetWorkflowState(true,false);
        yield return arm.robot.WorkflowFingers(true);
        var rotation=GripRotation(direction);
        yield return GripMove(arm,GripAt(lifted,direction),rotation,"松爪撤离");
        yield return GripMove(arm,GripAt(Inside(arm,lifted,direction),direction),rotation,"退出工位");
    }

    IEnumerator CarryTo(Arm arm,Vector3 center,string phase)
        => GripMove(arm,arm.robot.grip.position+center-TrayCenter,arm.robot.grip.rotation,phase);

    IEnumerator GripMove(Arm arm,Vector3 point,Quaternion rotation,string phase)
    {
        if(failed)yield break;
        arm.robot.SetGripOrientation(rotation);
        yield return arm.robot.WorkflowMove(point,Mathf.Max(.45f,Vector3.Distance(arm.robot.grip.position,point)/.85f));
        if(!arm.robot.Reached(point))
            Stop(arm.carriage.name+" "+phase+"未到位，目标 "+point.ToString("F2")+" 实际 "+arm.robot.grip.position.ToString("F2"));
    }

    IEnumerator Home(Arm arm)
    {
        yield return arm.robot.WorkflowHome();
        yield return Face(arm,Vector3.right*arm.homeSide);
        yield return Travel(arm,arm.home.z);
        arm.robot.SetWorkflowState(false,false);
    }

    IEnumerator Face(Arm arm,Vector3 direction)
        => Slide(arm.robot.transform,arm.robot.transform.position,
            Quaternion.AngleAxis(Vector3.SignedAngle(Vector3.right*arm.homeSide,direction,Vector3.up),Vector3.up)*arm.homeRotation,1f);

    IEnumerator Travel(Arm arm,float rail)
    {
        if(failed)yield break;
        if(rail<arm.minRail-.001f || rail>arm.maxRail+.001f)
        {
            Stop(arm.carriage.name+"目标超出服务区");
            yield break;
        }
        var start=arm.carriage.position;
        line.ReportResource(arm.carriage.name,"Robot",start,true);
        yield return Slide(arm.carriage,new Vector3(start.x,start.y,rail),arm.carriage.rotation,1.65f);
        line.ReportResource(arm.carriage.name,"Robot",arm.carriage.position);
    }

    IEnumerator SlideTray(Transform seat,float speed)
    {
        var pose=FactoryItemSocket.Placement(tray,seat.position,seat.rotation);
        return Slide(tray.transform,pose.position,pose.rotation,speed);
    }

    IEnumerator Slide(Transform item,Vector3 position,Quaternion rotation,float speed)
    {
        var start=item.position;
        var facing=item.rotation;
        float length=Vector3.Distance(start,position);
        float angle=Quaternion.Angle(facing,rotation);
        if(length<.0001f && angle<.01f)yield break;
        float duration=Mathf.Max(.25f,Mathf.Max(length/speed,angle/95f));
        var action=line.BeginTimedAction("PalletMotion",FactoryObjectIdentity.PathFor(item),duration*WorkflowTiming.SpeedMultiplier,false);
        while(action.State==FactorySimulationKernel.ActionState.Running)
        {
            yield return null;
            float t=Mathf.SmoothStep(0f,1f,(float)action.ProgressAt(line.Simulation.Now));
            item.SetPositionAndRotation(Vector3.Lerp(start,position,t),Quaternion.Slerp(facing,rotation,t));
        }
    }

    void Stop(string message)
    {
        failed=true;
        SetPhase(TransferPhase.Fault,"整盘演示停止："+message);
    }

    bool NeedsSafeHold()
    {
        if(!tray)return false;
        var parent=tray.transform.parent;
        if(!parent)return false;
        if(jobStation && jobStation.machine && parent==jobStation.machine.carriage)return true;
        return (arm1?.robot && parent==arm1.robot.grip) || (arm2?.robot && parent==arm2.robot.grip)
            || (arm3?.robot && parent==arm3.robot.grip);
    }

    void FinishCycle(bool relay)
    {
        line?.Commands.Complete(delivery,failed?Status:null);
        if(tray)tray.FinishTransfer();
        if(cart)cart.SetTransferLocked(false);
        var sender=relay?arm2:arm1;
        if(sender!=null && sender.robot)sender.robot.SetWorkflowState(false,false);
        if(handoff && arm3!=null && arm3.robot)arm3.robot.SetWorkflowState(false,false);
        recoveryReady=false;
        tray=null;
        cart=null;
        activeArea=null;
        jobArm=null;jobStation=null;jobSeat=null;handoff=false;
        delivery=null;
        WaitingForStep=null;
        advanceRequested=false;
        if(!failed)Phase=TransferPhase.Idle;
    }

    public bool SetStepMode(bool enabled)
    {
        if(HasControl && enabled)return false;
        if(!enabled && !string.IsNullOrEmpty(WaitingForStep))advanceRequested=true;
        stepByStep=enabled;
        SetStatus(enabled?"已开启分段执行，使用 F9 执行等待中的步骤":"已恢复自动执行");
        return true;
    }

    public bool NextSegment()
    {
        if(string.IsNullOrEmpty(WaitingForStep) || advanceRequested)return false;
        advanceRequested=true;
        return true;
    }

    IEnumerator WaitForStep(string step)
    {
        if(!stepByStep)yield break;
        WaitingForStep=step;
        SetStatus("[ F9 ] 开始"+step);
        while(!advanceRequested)
        {
            if(step=="取料" && line.Simulation.NextSignal(activeArea==area2?"Unit-2":"Unit-1")==null)
            {
                Stop("取料等待超时，请重新交接");
                break;
            }
            yield return null;
        }
        advanceRequested=false;
        WaitingForStep=null;
    }

    void SetPhase(TransferPhase phase,string message)
    {
        Phase=phase;
        if(tray)line.Record("TransferPhase","Logistics",tray.ItemId,phase+" / "+message,phase!=TransferPhase.Fault);
        SetStatus(message);
    }

    public bool CanRecover=>failed && Phase==TransferPhase.Fault && tray && NeedsSafeHold() && recoveryReady;
    bool recoveryReady;

    public void Recover()
    {
        if(!CanRecover || line.Paused || line.Failed)return;
        var arm=tray.transform.parent==arm1.robot.grip?arm1:tray.transform.parent==arm2.robot.grip?arm2:jobArm;
        if(arm.robot.IsDamaged || (handoff && arm2.robot.IsDamaged) || jobStation.machine.IsProcessing || jobStation.machine.DoorIsMoving
            || jobStation.PalletClamped || jobStation.HasFault)
        {
            SetStatus("请先解除报警并等待机床停止，再按 T 退盘");
            return;
        }
        recoveryReady=false;
        StartCoroutine(ReturnHeldTray(arm));
    }

    IEnumerator ReturnHeldTray(Arm arm)
    {
        bool second=activeArea==area2;
        failed=false;
        SetPhase(TransferPhase.Recovering,"正在将托盘退回原料位");
        var side=second?Vector3.right:Vector3.left;
        if(tray.transform.parent==jobStation.machine.carriage)
        {
            yield return jobStation.machine.OpenDoor();
            if(!jobStation.machine.TableIsLoading || !jobStation.machine.DoorIsOpen)Stop("请检查工作台位置");
            if(!failed)yield return Pick(arm,side);
            if(!failed)yield return jobStation.machine.Finish();
        }
        if(!failed && arm==arm3)
        {
            yield return Travel(arm3,bridgeRail3);
            yield return Face(arm3,Vector3.left);
            yield return PutOn(arm3,bridge3,Vector3.left);
            if(!failed)
            {
                yield return SlideTray(bridge2,1.45f);
                yield return Travel(arm2,bridgeRail2);
                yield return Face(arm2,Vector3.left);
                yield return Pick(arm2,Vector3.left);
                arm=arm2;
            }
        }
        if(!failed)
        {
            var direction=activeArea.pickupDirection.normalized;
            if(direction.sqrMagnitude<.1f)direction=-side;
            yield return Travel(arm,activeArea.railStop);
            yield return Face(arm,direction);
            yield return PutOn(arm,activeArea.rawSlot,direction);
        }
        if(failed && NeedsSafeHold())
        {
            recoveryReady=true;
            SetStatus("退盘未完成，请检查设备后按 T 重试");
            yield break;
        }
        if(!failed && !activeArea.Infeed.TryMount(tray))Stop("退盘落位失败");
        if(!failed)yield return Home(arm);
        if(!failed && handoff)yield return Home(arm3);
        var message=failed?"退盘中断，请从落盘处取回":"已退回原料位，请取走托盘";
        FinishCycle(second);
        SetStatus(message);
    }

    void OnDisable()
    {
        while(waiting.Count>0)RejectQueued(waiting[0],"转运停用，预约中断");
        StopAllCoroutines();
        if(!tray || activeArea==null)return;
        failed=true;
        SetStatus("转运停用，流程中断");
        if(NeedsSafeHold())
        {
            if(line)line.Commands.Complete(delivery,Status);
            return;
        }
        if(tray.IsTransferLocked)
        {
            tray.transform.SetParent(null,true);
            var infeed=activeArea.Infeed;
            if(infeed)infeed.TryMount(tray);
        }
        FinishCycle(activeArea==area2);
    }

    void SetStatus(string message)
    {
        Status=message;
        Debug.Log("[Pallet transfer] "+message,this);
    }
}
