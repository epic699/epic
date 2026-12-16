using System.Collections;
using UnityEngine;

// The physical sockets are the inventory. Only the stacker can release a stored tray.
public class FactoryWarehouseTransfer : MonoBehaviour
{
    [SerializeField] Transform inbound;
    [SerializeField] Transform fork;
    [SerializeField] Transform stackerTravel;
    [SerializeField] Transform stackerLift;
    [SerializeField] Transform forkCarrier;
    [SerializeField] Transform forkLoad;
    [SerializeField] Transform storage;
    [SerializeField] Transform outputEntry;
    [SerializeField] Transform outputEnd;
    [SerializeField] Transform cartDock;
    [SerializeField] Transform inboundCartDock;
    [SerializeField] FactoryCarryable cart;
    [SerializeField] GameObject inboundPreview;
    [SerializeField] Transform[] storageSlots;
    [SerializeField] bool autoDispatch;

    const float InboundRadius=.70f;
    const float DockRadius=.65f;
    const float ForkClearance=.055f;
    FactoryCarryable fixture;
    FactoryCarryable inboundCart;
    Transform bookedSlot;
    FactoryItemSocket[] slots=System.Array.Empty<FactoryItemSocket>();
    int preferred=-1;
    bool outbound;
    internal FactoryCarryable TransportCart=>cart;
    public int SlotCount=>slots.Length;
    public int PreferredSlot=>preferred;
    public bool Busy=>fixture;
    public bool Dispatching=>outbound;
    public FactoryCarryable AtOutlet=>outlet;
    internal FactoryCarryable MovingTray=>fixture;
    internal Transform OutputPoint=>outputEnd;
    internal FactoryCarryable RejectedTray=>InputOccupied?returnedToInput:null;
    internal bool LoadingCart=>loadingCart;
    internal string DestinationName=>bookedSlot?bookedSlot.name:"";
    internal Transform GuidePoint(bool cart,bool dispatch)=>dispatch?
        (cart?cartDock:outlet?outlet.transform:null):(cart?inboundCartDock:inbound);
    public FactoryItemSocket Slot(int index)=>index>=0 && index<slots.Length?slots[index]:null;
    public bool Reserved(int index)=>bookedSlot && Slot(index) && Slot(index).transform==bookedSlot;
    public FactoryCarryable Stored(int index)=>Slot(index)?slots[index].Occupant:null;
    public int StoredCount
    {
        get
        {
            int count=0;
            foreach(var slot in slots)if(slot && slot.Occupant)count++;
            return count;
        }
    }
    FactoryProductionLine line;
    FactoryCommandChannel.Receipt transfer;
    string status;
    bool loadingCart;
    FactoryCarryable outlet;
    FactoryCarryable returnedToInput;
    FactoryPlacementPreview inputGuidance;
    FactoryCarryable[] carts;
    GameObject dockPreview;
    FactoryCommandChannel.Receipt handoff;
    public bool WaitingForPickup=>outlet && !loadingCart;
    public string DockHint=>WaitingForPickup?"出库口有货 · E 直接取盘，或将空车推到绿色投影处按 E":"";
    public bool CanPark(FactoryCarryable item)=>WaitingForPickup && line && line.ControlError==null &&
        (!line.Inspection || !line.Inspection.Blocked(outlet)) && item && item.groundOnly && !item.HasCargo
        && !item.IsTransferLocked && item.LoadSocket && item.LoadSocket.CanReceive(outlet)
        && Vector3.Distance(item.transform.position,cartDock.position)<=1.05f;

    public bool Park(FactoryCarryable item)
    {
        if(!CanPark(item) || !item.IsHeld || line.Paused || line.Failed)return false;
        StartCoroutine(LoadCart(item));
        return true;
    }

    public string Status => status;
    bool InputOccupied=>returnedToInput && !returnedToInput.IsHeld && !returnedToInput.MountedIn
        && returnedToInput.gameObject.activeInHierarchy && IsNearInbound(returnedToInput);
    public bool CanStart => isActiveAndEnabled && !InputOccupied && !fixture && inbound && fork && stackerTravel && stackerLift
                            && forkCarrier && forkLoad && FreeSlot() && outputEntry && outputEnd && cartDock && line && !line.Paused && !line.Failed;

    void Start()
    {
        line=FindAnyObjectByType<FactoryProductionLine>();
        carts=System.Array.FindAll(FindObjectsByType<FactoryCarryable>(FindObjectsSortMode.None),
            item=>item.isActiveAndEnabled && item.groundOnly && item.LoadSocket && item.gameObject.scene==gameObject.scene);
        var work=FindAnyObjectByType<FactoryPalletTransfer>();
        if(work && cartDock)dockPreview=work.CreateCartPreview(cartDock);
        if(line && forkLoad)line.ReportResource("warehouse-stacker","Stacker",forkLoad);
        if(storageSlots==null || storageSlots.Length==0)
        {
            var group=transform.Find("仓库槽位");
            storageSlots=group?new Transform[group.childCount]:new[]{storage};
            if(group)for(int i=0;i<group.childCount;i++)storageSlots[i]=group.GetChild(i);
        }
        slots=System.Array.ConvertAll(storageSlots,slot=>slot?slot.GetComponent<FactoryItemSocket>():null);
    }

    bool Available(int index)=>Slot(index) && slots[index].isActiveAndEnabled && !Reserved(index) && !Stored(index)
        && (!line || !line.Inspection || !line.Inspection.SlotBlocked(slots[index].SlotId));

    public bool SelectInbound(int index,string source="OriginalComputer")
    {
        if(!line)return false;
        var receipt=line.Commands.Submit("SelectInbound",source,"Warehouse",index!=-1 && !Available(index)?"指定库位不可用":null);
        if(!receipt.Accepted)return false;
        preferred=index;
        if(!line.Commands.Complete(receipt,PreferredSlot==index?null:"入库选位回读不一致"))return false;
        line.Record("InboundDestination",source,"Warehouse",index<0?"自动选择空位":slots[index].name);
        return true;
    }

    Transform FreeSlot()
    {
        if(preferred>=0)return Available(preferred)?storageSlots[preferred]:null;
        for(int i=0;i<slots.Length;i++)if(Available(i))return storageSlots[i];
        return null;
    }

    public bool IsNearInbound(FactoryCarryable item)
    {
        if(!inbound || !item || item.IsTransferLocked)return false;
        if(item.groundOnly)
            return item.HasCargo && inboundCartDock && Vector3.Distance(item.transform.position,inboundCartDock.position)<=.9f;
        if(item.Kind!=FactoryCarryable.ItemKind.Tray)return false;
        var bounds=item.LocalBounds;
        var centerOffset=Vector3.Scale(bounds.center,item.transform.lossyScale);
        var center=item.transform.TransformPoint(bounds.center);
        var difference=center-(inbound.position+inbound.rotation*centerOffset);
        return Mathf.Abs(difference.y)<=InboundRadius
            && Vector3.ProjectOnPlane(difference,Vector3.up).sqrMagnitude<=InboundRadius*InboundRadius;
    }

    public void ShowInboundPreview(FactoryCarryable held)
    {
        if(!inboundPreview)return;
        inputGuidance??=new FactoryPlacementPreview();
        var state=!IsNearInbound(held)?FactoryPlacementPreview.State.Hidden
            :DepositError(held)==null?FactoryPlacementPreview.State.Ready:FactoryPlacementPreview.State.Blocked;
        inputGuidance.Show(inboundPreview,state,held);
    }

    public string DepositError(FactoryCarryable item)
    {
        if(!line || !item)return "入库设备未就绪";
        if(line.Paused || line.Failed)return "产线已停止或暂停";
        if(InputOccupied)return "请先从入库口取回上一次退回的托盘";
        if(fixture)return "堆垛机正在转运，请稍候";
        if(!FreeSlot())return preferred>=0?"指定库位不可用，请在仓储管理更换":"库位已满，请在电脑中指定出库";
        if(!CanStart)return "堆垛机正在转运，请稍候";
        var payload=item.groundOnly?item.Cargo:item;
        if(!payload || !payload.HasCargo)return "空托盘不能入库，请先装夹原料";
        return line.AdmissionError(payload,true);
    }

    public bool TryDeposit(FactoryCarryable item,string source="Player:E")
    {
        if(!IsNearInbound(item) || !item.IsHeld)return false;
        var payload=item.groundOnly?item.Cargo:item;
        var error=DepositError(item);
        var request=line.Commands.Submit("WarehouseIn",source,payload?payload.ItemId:item.ItemId,error,300);
        if(!request.Accepted)return false;
        if(!line.OrderAdmit(payload,true))
        {
            line.Commands.Complete(request,"订单登记失败");
            return false;
        }
        inboundCart=item.groundOnly?item:null;
        fixture=payload;
        bookedSlot=FreeSlot();
        preferred=-1;
        outbound=false;
        transfer=request;
        fixture.SealLoad();
        if(inboundCart)inboundCart.SetTransferLocked(true);
        else fixture.BeginTransfer();
        ShowInboundPreview(null);
        StartCoroutine(Transfer());
        return true;
    }

    IEnumerator Transfer()
    {
        double dockStart=line.Simulation.Now;
        if(inboundCart)
        {
            SetStatus("推车正在对齐入库口");
            yield return MovePose(inboundCart.transform,inboundCartDock.position,inboundCartDock.rotation,1f);
            line.Handling.Dock(dockStart);
            fixture.BeginTransfer();
        }
        SetStatus("正在对齐入库口");
        double unloading=line.Simulation.Now;
        yield return MoveFixture(inbound,1.2f);
        fixture.RecordPlacement(FactoryObjectIdentity.SlotFor(inbound),FactorySimulationKernel.LocationState.InPlace);
        if(inboundCart)
        {
            line.Handling.Slide(unloading);
            line.Handling.Unloaded(fixture,"WH-IN",dockStart);
            inboundCart.SetTransferLocked(false);
            inboundCart=null;
        }
        // Return the empty stacker to the inbound end before the next cycle.
        yield return MoveFork(stackerTravel,Vector3.forward,fork.position,1.55f);
        yield return MoveFork(stackerLift,Vector3.up,fork.position,1.1f);
        yield return MoveFork(forkCarrier,Vector3.right,fork.position,1f);
        SetStatus("已入库口落位，移向货叉");
        fixture.RecordPlacement(FactoryObjectIdentity.SlotFor(forkLoad),FactorySimulationKernel.LocationState.InTransit);
        yield return MoveFixture(forkLoad,1.5f);
        fixture.transform.SetParent(forkCarrier,true);
        fixture.RecordPlacement(FactoryObjectIdentity.SlotFor(forkLoad),FactorySimulationKernel.LocationState.InTransit);

        var aboveSlot=bookedSlot.position+Vector3.up*ForkClearance;
        var belowSlot=bookedSlot.position-Vector3.up*ForkClearance;
        SetStatus("货叉位置已到，向库位转运");
        yield return MoveFork(stackerTravel,Vector3.forward,bookedSlot.position,1.55f);
        yield return MoveFork(stackerLift,Vector3.up,aboveSlot,1.1f);
        yield return MoveFork(forkCarrier,Vector3.right,aboveSlot,1f);
        yield return MoveFork(stackerLift,Vector3.up,bookedSlot.position,.3f);
        var storageSocket=bookedSlot.GetComponent<FactoryItemSocket>();
        if(storageSocket && storageSocket.AutoAlign && storageSocket.AlignmentError(fixture)!=null)
        {
            var aligned=storageSocket.Placement(fixture);
            if(Vector3.Distance(fixture.transform.position,aligned.position)<=.12f)
                yield return MovePose(fixture.transform,aligned.position,aligned.rotation,.45f);
        }
        var storageError=storageSocket?storageSocket.AlignmentError(fixture):null;
        if(storageError!=null)
        {
            yield return ReturnToInput(storageError);
            yield break;
        }
        if(!storageSocket || !storageSocket.TryMount(fixture))
        {
            yield return ReturnToInput("库位挂接失败");
            yield break;
        }
        fixture.SetTransferLocked(true);
        yield return MoveFork(stackerLift,Vector3.up,belowSlot,.3f);
        yield return MoveFork(forkCarrier,Vector3.right,fork.position,1f);
        string readback=storageSocket.Readback(fixture,line);
        if(!line.Commands.Complete(transfer,readback))
        {
            SetStatus("入库回读失败："+transfer.Reason);
            bookedSlot=null;
            fixture=null;
            yield break;
        }
        fixture.ConfirmStorage();
        var orderJob=line.Dispatch?.Find(fixture.Cargo);
        if(orderJob!=null){orderJob.EnteredStock=true;orderJob.LeftStock=false;}
        line.Record("WarehouseStored","Stacker",fixture.ItemId,bookedSlot.name);
        SetStatus(bookedSlot.name+" 已入库 · 在电脑或全景中打开仓储管理");
        if(!autoDispatch || outlet || loadingCart)
        {
            bookedSlot=null;
            fixture=null;
            yield break;
        }
        yield return WaitForClock("WarehouseDispatchDelay",.9f);
        outbound=true;
        transfer=line.Commands.Submit("WarehouseOut","AutoDispatch",fixture.ItemId,timeout:300);
        if(!transfer.Accepted){outbound=false;bookedSlot=null;fixture=null;yield break;}
        yield return TransferOut();
    }

    IEnumerator ReturnToInput(string reason)
    {
        SetStatus("入库未完成，货叉退回入库口");
        if(fixture.transform.parent!=forkCarrier)
        {
            yield return MoveFork(forkCarrier,Vector3.right,bookedSlot.position,1f);
            yield return MoveFork(stackerLift,Vector3.up,bookedSlot.position,.3f);
            fixture.transform.SetParent(forkCarrier,true);
        }
        yield return MoveFork(stackerLift,Vector3.up,bookedSlot.position+Vector3.up*ForkClearance,.3f);
        yield return MoveFork(forkCarrier,Vector3.right,fork.position,1f);
        yield return MoveFork(stackerTravel,Vector3.forward,fork.position,1.55f);
        yield return MoveFork(stackerLift,Vector3.up,fork.position,1.1f);
        fixture.transform.SetParent(null,true);
        yield return MoveFixture(inbound,1.2f);
        fixture.FinishTransfer();
        fixture.RecordPlacement(FactoryObjectIdentity.SlotFor(inbound),FactorySimulationKernel.LocationState.InPlace);
        line.Commands.Complete(transfer,reason);
        returnedToInput=fixture;
        fixture=null;
        bookedSlot=null;
        SetStatus(reason+"，请从入库口取回托盘");
    }

    public bool TryRequestOutbound(string itemId,string source="API")
    {
        for(int i=0;i<slots.Length;i++)
            if(Stored(i) && Stored(i).ItemId==itemId)return RequestSlot(i,source);
        line?.Commands.Submit("WarehouseOut",source,itemId,"该托盘不在库位");
        return false;
    }

    public string OutboundError(int index)
    {
        if(!isActiveAndEnabled || !line || !fork || !stackerTravel || !stackerLift || !forkLoad ||
            !forkCarrier || !outputEntry || !outputEnd)return "出库设备未就绪";
        if(line.Paused || line.Failed)return "产线已暂停或停止";
        if(fixture)return "堆垛机正在转运，请稍候";
        if(outlet || loadingCart)return "请先取走出库口的托盘";
        if(!Slot(index) || !slots[index].isActiveAndEnabled)return "无效库位";
        if(!Stored(index))return "库位为空";
        if(line.Inspection && (line.Inspection.Blocked(Stored(index)) || line.Inspection.SlotBlocked(slots[index].SlotId)))
            return "巡检挂起，请复核库位";
        return slots[index].AlignmentError(Stored(index));
    }

    public bool RequestSlot(int index,string source="OriginalComputer")
    {
        var error=OutboundError(index);
        var item=Stored(index);
        var command=line?.Commands.Submit("WarehouseOut",source,item?item.ItemId:"Warehouse",error,300);
        if(command==null || !command.Accepted)return false;
        bookedSlot=storageSlots[index];
        fixture=item;
        outbound=true;
        transfer=command;
        line.Record("WarehouseRequested",source,item.ItemId,bookedSlot.name);
        StartCoroutine(TransferOut());
        return true;
    }

    public bool TryRequestNextOutbound(Vector3 operatorPosition)
    {
        if(!outputEnd || Vector3.Distance(operatorPosition,outputEnd.position)>3f || fixture || outlet || loadingCart)return false;
        for(int i=0;i<slots.Length;i++)if(Stored(i))return RequestSlot(i,"Player:O");
        SetStatus("仓库当前没有可出库的托盘");
        return false;
    }

    IEnumerator TransferOut()
    {
        var aboveSlot=bookedSlot.position+Vector3.up*ForkClearance;
        var belowSlot=bookedSlot.position-Vector3.up*ForkClearance;
        SetStatus(bookedSlot.name+" 正在出库");
        // Retract before traversing, then approach the selected level from below.
        yield return MoveFork(forkCarrier,Vector3.right,fork.position,1f);
        yield return MoveFork(stackerTravel,Vector3.forward,bookedSlot.position,1.55f);
        yield return MoveFork(stackerLift,Vector3.up,belowSlot,1.1f);
        yield return MoveFork(forkCarrier,Vector3.right,belowSlot,1f);
        yield return MoveFork(stackerLift,Vector3.up,bookedSlot.position,.3f);
        if(line.Inspection)
        {
            line.Inspection.ScanNow();
            if(line.Failed)yield break;
            if(line.Inspection.Blocked(fixture))
            {
                line.Commands.Complete(transfer,"取货前复核未通过，托盘留在原库位");
                SetStatus("巡检挂起，请复核 "+bookedSlot.name);
                fixture=null;
                bookedSlot=null;
                outbound=false;
                yield break;
            }
        }
        fixture.BeginTransfer();
        fixture.transform.SetParent(forkCarrier,true);
        fixture.RecordPlacement(FactoryObjectIdentity.SlotFor(forkLoad),FactorySimulationKernel.LocationState.InTransit);
        yield return MoveFork(stackerLift,Vector3.up,aboveSlot,.3f);
        yield return MoveFork(forkCarrier,Vector3.right,fork.position,1f);
        yield return MoveFork(stackerTravel,Vector3.forward,outputEntry.position,1.55f);
        yield return MoveFork(stackerLift,Vector3.up,outputEntry.position,1.1f);
        yield return MoveFork(forkCarrier,Vector3.right,outputEntry.position,1f);
        fixture.transform.SetParent(null,true);
        fixture.RecordPlacement(FactoryObjectIdentity.SlotFor(outputEntry),FactorySimulationKernel.LocationState.InTransit);
        yield return MoveFork(stackerLift,Vector3.up,outputEntry.position-Vector3.up*ForkClearance,.3f);
        yield return MoveFork(forkCarrier,Vector3.right,fork.position,1f);
        var outputPose=FactoryItemSocket.Placement(fixture,outputEnd.position,outputEnd.rotation);
        yield return MovePose(fixture.transform,outputPose.position,outputPose.rotation,1.2f);
        bool registered=fixture.RecordPlacement(FactoryObjectIdentity.SlotFor(outputEnd),FactorySimulationKernel.LocationState.InPlace);
        // Free the stacker while the operator chooses a cart or takes the tray by hand.
        outlet=fixture;
        var output=outputEnd.GetComponent<FactoryItemSocket>();
        var readback=!registered || !output || !fixture.isActiveAndEnabled || fixture.MountedIn ||
            line.Simulation.ExpectedAt(output.SlotId)!=fixture.ItemId?"出库口落位登记失败":output.AlignmentError(fixture);
        if(readback==null)
        {
            var orderJob=line.Dispatch?.Find(fixture.Cargo);
            if(orderJob!=null)orderJob.LeftStock=true;
            line.Record("WarehouseAtOutlet","Stacker",fixture.ItemId,bookedSlot.name);
        }
        bookedSlot=null;
        outbound=false;
        fixture=null;
        outlet.FinishTransfer();
        bool passed=line.Commands.Complete(transfer,readback);
        status=passed?null:"出库回读失败："+transfer.Reason;
        if(dockPreview)dockPreview.SetActive(passed);
    }

    void Update()
    {
        if(loadingCart || !line || line.Paused || line.Failed)return;
        if(returnedToInput && !InputOccupied)
        {
            returnedToInput=null;
            if(!fixture)status=null;
        }
        if(outlet && (outlet.IsHeld || outlet.MountedIn || !outlet.gameObject.activeInHierarchy || outlet.IsTransferLocked))
            ClearOutlet();
        if(!outlet)
        {
            if(dockPreview && dockPreview.activeSelf)dockPreview.SetActive(false);
            if(autoDispatch && !fixture)
                for(int i=0;i<slots.Length;i++)if(Stored(i)){RequestSlot(i,"AutoDispatch");break;}
            return;
        }
        foreach(var candidate in carts)
        {
            if(!candidate || !candidate.isActiveAndEnabled || candidate.IsHeld || !CanPark(candidate))continue;
            if(Vector3.Distance(candidate.transform.position,cartDock.position)>DockRadius
                || Quaternion.Angle(candidate.transform.rotation,cartDock.rotation)>25f)continue;
            StartCoroutine(LoadCart(candidate));
            break;
        }
    }

    void ClearOutlet()
    {
        outlet=null;
        if(dockPreview)dockPreview.SetActive(false);
    }

    IEnumerator LoadCart(FactoryCarryable receiver)
    {
        handoff=line.Commands.Submit("LoadCart","Warehouse",outlet.ItemId);
        if(!handoff.Accepted)yield break;
        cart=receiver;
        loadingCart=true;
        if(dockPreview)dockPreview.SetActive(false);
        cart.SetTransferLocked(true);
        outlet.BeginTransfer();
        double dockStart=line.Simulation.Now;
        yield return MovePose(cart.transform,cartDock.position,cartDock.rotation,1f);
        line.Handling.Dock(dockStart);
        double loading=line.Simulation.Now;
        var loadPose=cart.LoadSocket.Placement(outlet);
        yield return MovePose(outlet.transform,loadPose.position,loadPose.rotation,1f);
        bool loaded=cart.LoadSocket.TryMount(outlet);
        if(!loaded)
        {
            var pose=FactoryItemSocket.Placement(outlet,outputEnd.position,outputEnd.rotation);
            yield return MovePose(outlet.transform,pose.position,pose.rotation,1f);
            outlet.RecordPlacement(FactoryObjectIdentity.SlotFor(outputEnd),FactorySimulationKernel.LocationState.InPlace);
            outlet.FinishTransfer();
            if(dockPreview)dockPreview.SetActive(true);
        }
        line.Commands.Complete(handoff,loaded?cart.LoadSocket.Readback(outlet,line):"挂接失败，托盘已退回出库口");
        if(loaded)
        {
            line.Handling.Slide(loading);
            line.Handling.Loaded(outlet,"WH-OUT");
            ClearOutlet();
        }
        cart.SetTransferLocked(false);
        loadingCart=false;
    }

    IEnumerator WaitForClock(string kind,float seconds)
    {
        var action=line.BeginTimedAction(kind,fixture.ItemId,seconds*WorkflowTiming.SpeedMultiplier,true);
        while(action.State==FactorySimulationKernel.ActionState.Running)yield return null;
    }

    IEnumerator MoveFixture(Transform point,float speed)
        => MovePose(fixture.transform,point.position,point.rotation,speed);

    IEnumerator MoveFork(Transform drive,Vector3 axis,Vector3 loadDestination,float speed)
        => MovePose(drive,drive.position+Vector3.Project(loadDestination-forkLoad.position,axis),drive.rotation,speed);

    IEnumerator MovePose(Transform item,Vector3 position,Quaternion rotation,float speed)
    {
        var fromPosition=item.position;
        var fromRotation=item.rotation;
        float length=Vector3.Distance(fromPosition,position);
        float angle=Quaternion.Angle(fromRotation,rotation);
        if(length<.0001f && angle<.01f)yield break;
        float duration=Mathf.Max(.28f,length/speed,angle/170f);
        var action=line.BeginTimedAction("WarehouseMotion",FactoryObjectIdentity.PathFor(item),duration*WorkflowTiming.SpeedMultiplier,false);
        bool movingStacker=item==stackerTravel || item==stackerLift || item==forkCarrier;
        if(movingStacker)line.ReportResource("warehouse-stacker","Stacker",forkLoad,true);
        while(action.State==FactorySimulationKernel.ActionState.Running)
        {
            yield return null;
            float t=Mathf.SmoothStep(0f,1f,(float)action.ProgressAt(line.Simulation.Now));
            item.SetPositionAndRotation(Vector3.Lerp(fromPosition,position,t),Quaternion.Slerp(fromRotation,rotation,t));
        }
        if(movingStacker)line.ReportResource("warehouse-stacker","Stacker",forkLoad);
    }

    void SetStatus(string message)
    {
        status=message;
        Debug.Log("[Warehouse transfer] "+message,this);
    }

    void OnDisable()
    {
        if(loadingCart)
        {
            if(cart)cart.SetTransferLocked(false);
            if(outlet)outlet.FinishTransfer();
            line?.Commands.Complete(handoff,"出库交接中断");
        }
        if(dockPreview)dockPreview.SetActive(false);
        if(inboundCart)inboundCart.SetTransferLocked(false);
        inboundCart=null;
        if(fixture && fixture.IsTransferLocked && !fixture.MountedIn)
        {
            fixture.transform.SetParent(null,true);
            fixture.FinishTransfer();
        }
        fixture=null;
        outbound=false;
        bookedSlot=null;
        loadingCart=false;
        StopAllCoroutines();
        status=null;
        ShowInboundPreview(null);
    }
}
