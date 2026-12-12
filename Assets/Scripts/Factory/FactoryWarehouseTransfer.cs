using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// Drives the scene-authored fixture poses for one demonstration cycle.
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
    [SerializeField] bool autoDispatch=true;

    const float InboundRadius=.70f;
    const float DockRadius=.65f;
    const float ForkClearance=.055f;
    FactoryCarryable fixture;
    FactoryCarryable inboundCart;
    Transform bookedSlot;
    readonly Dictionary<Transform,FactoryCarryable> stored=new Dictionary<Transform,FactoryCarryable>();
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
    public bool CanPark(FactoryCarryable item)=>WaitingForPickup && item && item.groundOnly && !item.HasCargo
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
        if(line && stackerTravel)line.ReportResource("warehouse-stacker","Stacker",stackerTravel.position);
        if(storageSlots!=null && storageSlots.Length>0)return;
        var group=transform.Find("仓库槽位");
        if(!group)return;
        storageSlots=new Transform[group.childCount];
        for(int i=0;i<group.childCount;i++)storageSlots[i]=group.GetChild(i);
    }

    Transform FreeSlot()
    {
        if(storageSlots!=null && storageSlots.Length>0)
        {
            foreach(var slot in storageSlots)if(slot && !stored.ContainsKey(slot))return slot;
            return null;
        }
        return storage && !stored.ContainsKey(storage)?storage:null;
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
        inputGuidance.Show(inboundPreview,state);
    }

    public string DepositError(FactoryCarryable item)
    {
        if(!line || !item)return "入库设备未就绪";
        if(line.Paused || line.Failed)return "产线已停止或暂停";
        if(InputOccupied)return "请先从入库口取回上一次退回的托盘";
        if(!FreeSlot())return "库位已满，请先在出库口按 O 出库";
        if(!CanStart)return "堆垛机正在转运，请稍候";
        var payload=item.groundOnly?item.Cargo:item;
        if(!payload || !payload.HasCargo)return "空托盘不能入库，请先装夹原料";
        return line.AdmissionError(payload,true);
    }

    public bool TryDeposit(FactoryCarryable item)
    {
        if(!IsNearInbound(item) || !item.IsHeld)return false;
        var payload=item.groundOnly?item.Cargo:item;
        var error=DepositError(item);
        if(error!=null || !line.OrderAdmit(payload,true))
        {
            line?.Commands.Submit("WarehouseIn","Player:E",payload.ItemId,error??"订单登记失败");
            return false;
        }
        inboundCart=item.groundOnly?item:null;
        fixture=payload;
        bookedSlot=FreeSlot();
        transfer=line?.Commands.Submit("WarehouseIn","Player:E",fixture.ItemId);
        fixture.SealLoad();
        if(inboundCart)inboundCart.SetTransferLocked(true);
        else fixture.BeginTransfer();
        ShowInboundPreview(null);
        StartCoroutine(Transfer());
        return true;
    }

    IEnumerator Transfer()
    {
        if(inboundCart)
        {
            SetStatus("推车正在对齐入库口");
            yield return MovePose(inboundCart.transform,inboundCartDock.position,inboundCartDock.rotation,1f);
            fixture.BeginTransfer();
        }
        SetStatus("正在对齐入库口");
        yield return MoveFixture(inbound,1.2f);
        if(inboundCart)
        {
            inboundCart.SetTransferLocked(false);
            inboundCart=null;
        }
        // Return the empty stacker to the inbound end before the next cycle.
        yield return MoveFork(stackerTravel,Vector3.forward,fork.position,1.55f);
        yield return MoveFork(stackerLift,Vector3.up,fork.position,1.1f);
        yield return MoveFork(forkCarrier,Vector3.right,fork.position,1f);
        SetStatus("已入库口落位，移向货叉");
        yield return MoveFixture(forkLoad,1.5f);
        fixture.transform.SetParent(forkCarrier,true);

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
        fixture.transform.SetParent(null,true);
        yield return MoveFork(stackerLift,Vector3.up,belowSlot,.3f);
        yield return MoveFork(forkCarrier,Vector3.right,fork.position,1f);
        if(!fixture.RecordPlacement(FactoryObjectIdentity.SlotFor(bookedSlot),FactorySimulationKernel.LocationState.InPlace))
        {
            yield return ReturnToInput("目标库位账本占用冲突");
            yield break;
        }
        stored.Add(bookedSlot,fixture);
        line?.Commands.Complete(transfer);
        SetStatus("已入库："+bookedSlot.name);
        if(!autoDispatch || outlet || loadingCart)
        {
            bookedSlot=null;
            fixture=null;
            yield break;
        }
        yield return WaitForClock("WarehouseDispatchDelay",.9f);
        transfer=line?.Commands.Submit("WarehouseOut","AutoDispatch",fixture.ItemId);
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
        if(!isActiveAndEnabled || fixture || outlet || loadingCart || !line || line.Paused || line.Failed)return false;
        foreach(var item in stored)
        {
            if(item.Value.ItemId!=itemId)continue;
            bookedSlot=item.Key;
            fixture=item.Value;
            transfer=line?.Commands.Submit("WarehouseOut",source,fixture.ItemId);
            StartCoroutine(TransferOut());
            return true;
        }
        line?.Commands.Submit("WarehouseOut",source,itemId,"该托盘不在库位");
        return false;
    }

    public bool TryRequestNextOutbound(Vector3 operatorPosition)
    {
        if(!outputEnd || Vector3.Distance(operatorPosition,outputEnd.position)>3f || fixture || outlet || loadingCart)return false;
        foreach(var entry in stored)return TryRequestOutbound(entry.Value.ItemId,"Player:O");
        SetStatus("仓库当前没有可出库的托盘");
        return false;
    }

    IEnumerator TransferOut()
    {
        var aboveSlot=bookedSlot.position+Vector3.up*ForkClearance;
        var belowSlot=bookedSlot.position-Vector3.up*ForkClearance;
        SetStatus("整盘出库中");
        yield return MoveFork(stackerTravel,Vector3.forward,bookedSlot.position,1.55f);
        yield return MoveFork(forkCarrier,Vector3.right,belowSlot,1f);
        yield return MoveFork(stackerLift,Vector3.up,bookedSlot.position,.3f);
        fixture.transform.SetParent(forkCarrier,true);
        stored.Remove(bookedSlot);
        bookedSlot=null;
        fixture.RecordPlacement("Warehouse/Fork",FactorySimulationKernel.LocationState.InTransit);
        yield return MoveFork(stackerLift,Vector3.up,aboveSlot,.3f);
        yield return MoveFork(forkCarrier,Vector3.right,fork.position,1f);
        yield return MoveFork(stackerTravel,Vector3.forward,outputEntry.position,1.55f);
        yield return MoveFork(stackerLift,Vector3.up,outputEntry.position,1.1f);
        yield return MoveFork(forkCarrier,Vector3.right,outputEntry.position,1f);
        fixture.transform.SetParent(null,true);
        yield return MoveFork(stackerLift,Vector3.up,outputEntry.position-Vector3.up*ForkClearance,.3f);
        yield return MoveFork(forkCarrier,Vector3.right,fork.position,1f);
        var outputPose=FactoryItemSocket.Placement(fixture,outputEnd.position,outputEnd.rotation);
        yield return MovePose(fixture.transform,outputPose.position,outputPose.rotation,1.2f);
        fixture.RecordPlacement(FactoryObjectIdentity.SlotFor(outputEnd),FactorySimulationKernel.LocationState.InPlace);
        // Free the stacker while the operator chooses a cart or takes the tray by hand.
        outlet=fixture;
        fixture=null;
        outlet.FinishTransfer();
        line.Commands.Complete(transfer);
        status=null;
        if(dockPreview)dockPreview.SetActive(true);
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
            if(autoDispatch && !fixture && stored.Count>0)
                foreach(var entry in stored){TryRequestOutbound(entry.Value.ItemId,"AutoDispatch");break;}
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
        cart=receiver;
        loadingCart=true;
        handoff=line.Commands.Submit("LoadCart","Warehouse",outlet.ItemId);
        if(dockPreview)dockPreview.SetActive(false);
        cart.SetTransferLocked(true);
        outlet.BeginTransfer();
        yield return MovePose(cart.transform,cartDock.position,cartDock.rotation,1f);
        var loadPose=cart.LoadSocket.Placement(outlet);
        yield return MovePose(outlet.transform,loadPose.position,loadPose.rotation,1f);
        bool loaded=cart.LoadSocket.TryMount(outlet);
        if(!loaded)
        {
            var pose=FactoryItemSocket.Placement(outlet,outputEnd.position,outputEnd.rotation);
            yield return MovePose(outlet.transform,pose.position,pose.rotation,1f);
            outlet.FinishTransfer();
            if(dockPreview)dockPreview.SetActive(true);
        }
        line.Commands.Complete(handoff,loaded?cart.LoadSocket.AlignmentError(outlet):"挂接失败，托盘已退回出库口");
        if(loaded)ClearOutlet();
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
        if(movingStacker)line.ReportResource("warehouse-stacker","Stacker",forkLoad.position,true);
        while(action.State==FactorySimulationKernel.ActionState.Running)
        {
            yield return null;
            float t=Mathf.SmoothStep(0f,1f,(float)action.ProgressAt(line.Simulation.Now));
            item.SetPositionAndRotation(Vector3.Lerp(fromPosition,position,t),Quaternion.Slerp(fromRotation,rotation,t));
        }
        if(movingStacker)line.ReportResource("warehouse-stacker","Stacker",forkLoad.position);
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
        if(fixture && fixture.IsTransferLocked)
        {
            fixture.transform.SetParent(null,true);
            fixture.FinishTransfer();
        }
        fixture=null;
        loadingCart=false;
        StopAllCoroutines();
        status=null;
        ShowInboundPreview(null);
    }
}
