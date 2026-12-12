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

    public string Status => status;
    public bool CanStart => isActiveAndEnabled && !fixture && inbound && fork && stackerTravel && stackerLift
                            && forkCarrier && forkLoad && FreeSlot() && outputEntry && outputEnd && cartDock && cart && cart.LoadSocket;

    void Start()
    {
        line=FindAnyObjectByType<FactoryProductionLine>();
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
        bool show=CanStart && IsNearInbound(held);
        if(inboundPreview.activeSelf!=show)
            inboundPreview.SetActive(show);
    }

    public bool TryDeposit(FactoryCarryable item)
    {
        if(!CanStart || !IsNearInbound(item) || !item.IsHeld)return false;
        var payload=item.groundOnly?item.Cargo:item;
        if(line && !line.OrderAdmit(payload,true))
        {
            line.Commands.Submit("WarehouseIn","Player:E",payload.ItemId,"托盘未登记订单装夹或工件已加工完成");
            SetStatus("托盘未登记订单装夹或工件已加工完成");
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
            line.Commands.Complete(transfer,storageError);
            SetStatus("库位对齐失败，货叉保持托盘："+storageError);
            yield break;
        }
        fixture.transform.SetParent(null,true);
        yield return MoveFork(stackerLift,Vector3.up,belowSlot,.3f);
        yield return MoveFork(forkCarrier,Vector3.right,fork.position,1f);
        if(!fixture.RecordPlacement(FactoryObjectIdentity.SlotFor(bookedSlot),FactorySimulationKernel.LocationState.InPlace))
        {
            line?.Commands.Complete(transfer,"目标库位账本占用冲突");
            SetStatus("入库失败：目标库位账本占用冲突");
            yield break;
        }
        stored.Add(bookedSlot,fixture);
        line?.Commands.Complete(transfer);
        SetStatus("已入库："+bookedSlot.name);
        if(!autoDispatch)
        {
            bookedSlot=null;
            fixture=null;
            yield break;
        }
        yield return WaitForClock("WarehouseDispatchDelay",.9f);
        transfer=line?.Commands.Submit("WarehouseOut","AutoDispatch",fixture.ItemId);
        yield return TransferOut();
    }

    public bool TryRequestOutbound(string itemId,string source="API")
    {
        if(!isActiveAndEnabled || fixture)return false;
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
        if(!outputEnd || Vector3.Distance(operatorPosition,outputEnd.position)>3f || fixture)return false;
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
        SetStatus("出库口整盘就绪，等待推车对接");
        yield return new WaitUntil(CartIsDocked);

        cart.SetTransferLocked(true);
        loadingCart=true;
        SetStatus("推车正在对齐出库口");
        yield return MovePose(cart.transform,cartDock.position,cartDock.rotation,1f);
        SetStatus("正在将整盘推滑到车上");
        var loadPose=cart.LoadSocket.Placement(fixture);
        yield return MovePose(fixture.transform,loadPose.position,loadPose.rotation,1f);
        bool loaded=cart.LoadSocket && cart.LoadSocket.TryMount(fixture);
        if(!loaded)fixture.FinishTransfer();
        line?.Commands.Complete(transfer,loaded?cart.LoadSocket.AlignmentError(fixture):"推车挂接点不可用");
        cart.SetTransferLocked(false);
        loadingCart=false;
        SetStatus(loaded?"整盘已固定到推车":"推车挂接点不可用，托盘可手动取走");
        yield return WaitForClock("WarehouseHandoffHold",2f);
        status=null;
        fixture=null;
    }

    IEnumerator WaitForClock(string kind,float seconds)
    {
        var action=line.BeginTimedAction(kind,fixture.ItemId,seconds*WorkflowTiming.SpeedMultiplier,true);
        while(action.State==FactorySimulationKernel.ActionState.Running)yield return null;
    }

    bool CartIsDocked()
    {
        if(!cart || !cart.gameObject.activeInHierarchy || cart.IsHeld || cart.IsTransferLocked
            || !cart.LoadSocket || !cart.LoadSocket.CanReceive(fixture))return false;
        // A reversed cart cannot receive the fixture even if its center is in the dock.
        return Vector3.Distance(cart.transform.position,cartDock.position)<=DockRadius
            && Quaternion.Angle(cart.transform.rotation,cartDock.rotation)<=25f;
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
        if(loadingCart && cart)cart.SetTransferLocked(false);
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
