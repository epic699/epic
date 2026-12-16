using System;
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

public partial class FactoryCarryInteraction : MonoBehaviour
{
    const float Reach=3f, MaxDistance=3.5f, Margin=.004f;
    readonly RaycastHit[] hits=new RaycastHit[64];
    readonly Collider[] overlaps=new Collider[128];
    FirstPersonWalker walker;
    FactoryWarehouseTransfer warehouse;
    FactoryPalletTransfer palletTransfer;
    FactoryProductionLine line;
    int rackIndex=-1;
    FactoryCarryable target, held;
    FactoryItemSocket placementTarget;
    string lookBlock;
    FactorySimulationKernel.TimedAction clampAction;
    internal bool Clamping=>clampAction!=null && clampAction.Name.StartsWith("Clamp / ");
    FactoryItemSocket[] debugSlots;
    bool showSlots;
    bool freePlay;
    bool NeedsMode=>line && line.UsesPalletOrder && !line.IsPalletOrder && !freePlay;
    const string ModePrompt="F → 顶栏启动全线自动    ·    Enter 启动手动订单    ·    F2 自由演示";
    string debugFeedback;
    float debugUntil;
    [SerializeField,Min(.05f)] float clampSeconds=.6f;
    readonly FactoryCarryable[] inventory=new FactoryCarryable[4];
    int selectedSlot;
    bool InventoryFull=>Array.TrueForAll(inventory,item=>item);
    bool HandsEmpty => !held && (selectedSlot<0 || !inventory[selectedSlot]);
    float distance, requestedDistance, distanceVelocity, minDistance;
    Vector3 grabOffset;
    Vector3 followVelocity;
    float turnSpeed;
    const float PickupLift=.12f;
    static FactoryHandlingSettings Handling=>FactoryHandlingSettings.Current;
    public bool UseFactoryHandling=>line;
    public float WalkLimit=>held && held.groundOnly?Handling.Speed(held):float.PositiveInfinity;
    FactoryCarryable rolling;
    Vector3 rollVelocity,releaseVelocity;
    int contactFrame=-1;
    FactoryCarryable pushCart;
    Vector3 pushIntent;
    float pushDistance;
    FactoryCarryable movingCart;
    FactoryCommandChannel.Receipt cartMotion;
    float lastPushTime;
    public bool IsHolding=>held;
    public bool HasTarget=>target || placementTarget || held;
    public bool IsTargetBlocked
    {
        get
        {
            if(!held)return lookBlock!=null || (target && !target.groundOnly && selectedSlot<0);
            if(palletTransfer && palletTransfer.NearbyArea(held)>0)return NeedsMode || palletTransfer.DockError(held)!=null;
            if(warehouse && warehouse.IsNearInbound(held))return NeedsMode || warehouse.DepositError(held)!=null;
            return placementTarget && SocketError()!=null;
        }
    }

    void Awake()=>walker=GetComponent<FirstPersonWalker>();
    void Start()
    {
        warehouse=FindAnyObjectByType<FactoryWarehouseTransfer>();
        palletTransfer=FindAnyObjectByType<FactoryPalletTransfer>();
        line=FindAnyObjectByType<FactoryProductionLine>();
    }

    internal CollisionFlags MovePlayer(CharacterController controller,Vector3 displacement,Vector3 groundedWish)
    {
        if(clampAction!=null || (line && line.ControlError!=null))return controller.Move(Vector3.up*displacement.y);
        float pushTravel=Mathf.Clamp(Vector3.Dot(displacement,groundedWish),0f,Handling.emptySpeed*Time.deltaTime);
        pushIntent=HandsEmpty && !(line && line.RouteMode)?groundedWish*pushTravel:Vector3.zero;
        var flags=controller.Move(displacement);
        pushIntent=Vector3.zero;

        if(pushCart && pushCart.CanBePushed)
        {
            var start=pushCart.transform.position;
            var destination=ResolveMotion(pushCart,start+groundedWish*Mathf.Min(pushDistance,Handling.Speed(pushCart)*Time.deltaTime));
            if((destination-start).sqrMagnitude>.00000001f)
            {
                pushCart.MoveOnGround(destination);
                Physics.SyncTransforms();
                ReportCartMotion(pushCart,start,destination);
                StartCoast(pushCart,(destination-start)/Mathf.Max(.001f,Time.deltaTime));
            }
        }
        pushCart=null;
        pushDistance=0f;
        return flags;
    }

    void OnControllerColliderHit(ControllerColliderHit hit)
    {
        if(!isActiveAndEnabled || pushIntent.sqrMagnitude<.00000001f || Mathf.Abs(hit.normal.y)>.5f)return;
        var direction=Vector3.ProjectOnPlane(-hit.normal,Vector3.up).normalized;
        float distance=Vector3.Dot(pushIntent,direction);
        if(distance<=Mathf.Max(.0001f,pushDistance))return;

        for(var parent=hit.collider.transform;parent;parent=parent.parent)
        {
            if(!parent.TryGetComponent<FactoryCarryable>(out var cart) || !cart.CanBePushed)continue;
            pushCart=cart;
            pushDistance=distance;
            return;
        }
    }

    public bool HandleInput(Ray ray, bool pressed)
    {
        var keyboard=Keyboard.current;
        if(line && keyboard!=null && keyboard.pKey.wasPressedThisFrame)line.SetPaused(!line.Paused,"Keyboard:P");
        if(clampAction!=null || (line && (line.Paused || line.Failed)))return true;
        if(line && line.RouteMode)return true;
        if(keyboard!=null)
        {
            if(NeedsMode && keyboard.f2Key.wasPressedThisFrame)freePlay=true;
            if(line && line.UsesPalletOrder && !line.IsPalletOrder && (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame))
            {
                if(!line.StartOrder("Keyboard:Enter"))SetDebugFeedback(line.LastCommandMessage);
                else freePlay=false;
                return true;
            }
            if(palletTransfer && keyboard.tKey.wasPressedThisFrame)palletTransfer.Recover();
            if(held && keyboard.qKey.wasPressedThisFrame)
            {
                DropHeld("Player:Q");
                return true;
            }
            if(warehouse && keyboard.oKey.wasPressedThisFrame && HandsEmpty)warehouse.TryRequestNextOutbound(transform.position);
            if(palletTransfer && keyboard.f8Key.wasPressedThisFrame)palletTransfer.SetStepMode(!palletTransfer.StepMode);
            if(palletTransfer && keyboard.f9Key.wasPressedThisFrame)palletTransfer.NextSegment();
            if(Debug.isDebugBuild && keyboard.f6Key.wasPressedThisFrame)
            {
                showSlots=!showSlots;
                if(showSlots)debugSlots=FindObjectsByType<FactoryItemSocket>(FindObjectsSortMode.None);
            }
            if(Debug.isDebugBuild && keyboard.f7Key.wasPressedThisFrame)RecoverToSocket(ray);
            if(keyboard.digit0Key.isPressed || keyboard.numpad0Key.isPressed)SelectSlot(-1);
            else if(keyboard.digit1Key.isPressed || keyboard.numpad1Key.isPressed)SelectSlot(0);
            else if(keyboard.digit2Key.isPressed || keyboard.numpad2Key.isPressed)SelectSlot(1);
            else if(keyboard.digit3Key.isPressed || keyboard.numpad3Key.isPressed)SelectSlot(2);
            else if(keyboard.digit4Key.isPressed || keyboard.numpad4Key.isPressed)SelectSlot(3);
        }
        if(NeedsMode)return true;
        if(!held && !HandsEmpty && !TryEquip(ray))return true;

        FactoryCarryable next=null;
        placementTarget=null;
        lookBlock=null;
        var hit=LookTarget(ray);
        var rack=line?line.Products:null;
        rackIndex=rack && held && !held.groundOnly?rack.Aim(ray,hit,Reach):-1;
        if(rack)rack.Focus(rackIndex);
        if(rackIndex>=0)
        {
            if(pressed)
            {
                if(rack.Place(rackIndex,held)){ClearHand();SetDebugFeedback(line.Task);}
                else SetDebugFeedback("请选择空位并放入已卸夹领取的成品");
            }
            return true;
        }
        if(hit)
        {
            var bench=hit.GetComponentInParent<FactoryFixtureBench>();
            if(held && bench && bench.TraySocket && bench.TraySocket.Accepts(held))placementTarget=bench.TraySocket;
            for(var parent=hit.transform;parent;parent=parent.parent)
            {
                if(!parent.TryGetComponent<FactoryCarryable>(out var candidate))continue;
                if(held)
                {
                    if(!candidate.LoadSocket || !candidate.LoadSocket.Accepts(held))continue;
                    placementTarget=candidate.LoadSocket;
                    break;
                }
                if(candidate.MountedIn && candidate.MountedIn.IsOutput)
                {
                    lookBlock="成品已交付 · "+candidate.MountedIn.SlotId;
                    break;
                }
                if(!candidate.CanPickUp)
                {
                    // A sealed workpiece can be targeted to pick up its entire tray.
                    var owner=candidate.MountedIn?candidate.MountedIn.Owner:null;
                    if(candidate.Kind==FactoryCarryable.ItemKind.RawMaterial && owner && owner.CanPickUp)
                    {
                        next=owner;
                        break;
                    }
                    lookBlock=candidate.groundOnly?"推车正在对齐，交接完成即可推走":"托盘正在转运，请等待交接完成";
                    break;
                }
                next=candidate;
                break;
            }
        }
        if(next!=target)
        {
            if(target)target.Highlight(false);
            target=next;
            if(target)target.Highlight(true);
        }
        if(!pressed)return held || target || lookBlock!=null;
        if(!held && lookBlock!=null)
        {
            line?.Commands.Submit("PickUp","Player:E","Target",lookBlock);
            return true;
        }
        if(held)
        {
            if(warehouse && warehouse.CanPark(held))
            {
                if(warehouse.Park(held))ClearHand();
                return true;
            }
            if(NeedsMode && ((palletTransfer && palletTransfer.NearbyArea(held)>0)
                || (warehouse && warehouse.IsNearInbound(held)) || (placementTarget && held.Kind==FactoryCarryable.ItemKind.RawMaterial)))
            {
                SetDebugFeedback(ModePrompt);
                return true;
            }
            if(palletTransfer && palletTransfer.NearbyArea(held)>0)
            {
                if(palletTransfer.TryDock(held))ClearHand();
                return true;
            }
            if(warehouse && warehouse.IsNearInbound(held))
            {
                if(warehouse.TryDeposit(held))
                {
                    ClearHand();
                    warehouse.ShowInboundPreview(null);
                }
                return true;
            }
            if(placementTarget)
            {
                string reason=SocketError();
                var command=line?.Commands.Submit("Mount","Player:E",held.ItemId,reason);
                if(command!=null && !command.Accepted){SetDebugFeedback(command.Reason);return true;}
                if(reason!=null){SetDebugFeedback(reason);return true;}
                if(line && held.Kind==FactoryCarryable.ItemKind.RawMaterial)
                {
                    StartCoroutine(ClampMaterial(held,placementTarget,command));
                    return true;
                }
                bool mounted=placementTarget.TryMount(held);
                line?.Commands.Complete(command,mounted?placementTarget.Readback(held,line):"落位回读失败");
                if(mounted)ClearHand();
                else SetDebugFeedback("挂接失败，请重新对齐");
                return true;
            }
            DropHeld("Player:E");
            return true;
        }
        if(!target)return false;
        if(!target.groundOnly && selectedSlot<0)
        {
            line?.Commands.Submit("PickUp","Player:E",target.ItemId,InventoryFull?"物品栏已满":"请选择空槽位");
            return true;
        }
        var item=target;
        var pickup=line?.Commands.Submit("PickUp","Player:E",item.ItemId);
        if(pickup!=null && !pickup.Accepted)return true;
        target.Highlight(false);
        target=null;
        if(line && item.Kind==FactoryCarryable.ItemKind.RawMaterial && item.MountedIn)
            StartCoroutine(UnclampMaterial(item,item.MountedIn,ray,pickup));
        else PickIntoHand(item,ray,pickup);
        return true;
    }

    void DropHeld(string source)
    {
        var release=line?.Commands.Submit("Release",source,held.ItemId);
        if(release!=null && !release.Accepted)return;
        var velocity=releaseVelocity*(held.groundOnly?1f:held.Kind==FactoryCarryable.ItemKind.RawMaterial?
            Handling.materialInertia:Handling.trayInertia);
        held.ReleaseMoving(velocity);
        if(held.groundOnly && !held.IsHeld)StartCoast(held,velocity);
        line?.Commands.Complete(release,held.IsHeld || line.Simulation.ExpectedAt("scene/"+held.ItemId)!=held.ItemId?"放下后现场状态不符":null);
        if(!held.IsHeld)ClearHand();
    }

    bool RecoverToSocket(Ray ray)
    {
        var item=held;
        if(!item && Physics.Raycast(ray,out var hit,10f,~0,QueryTriggerInteraction.Ignore))
            item=hit.collider.GetComponentInParent<FactoryCarryable>();
        if(!item || item.groundOnly || (!item.IsHeld && (!item.CanPickUp || item.MountedIn)))
        {
            SetDebugFeedback("请指向一个卡住且未挂接的物品");
            return false;
        }
        FactoryItemSocket best=null;
        float distance=float.PositiveInfinity;
        foreach(var slot in FindObjectsByType<FactoryItemSocket>(FindObjectsSortMode.None))
        {
            if(!slot.CanRecoverHere || !slot.CanReceive(item) || (slot.Owner && !slot.Owner.CanAccessLoad))continue;
            float candidate=(slot.transform.position-item.transform.position).sqrMagnitude;
            if(candidate>=distance)continue;
            best=slot;
            distance=candidate;
        }
        if(!best)
        {
            SetDebugFeedback("没有可用的同类空槽位");
            return false;
        }
        var recovery=line?.Commands.Submit("RecoverToSlot","Debug:F7",item.ItemId);
        if(recovery!=null && !recovery.Accepted)return false;
        bool fromHand=item==held;
        if(!fromHand)item.SetHeld(true);
        bool restored=best.TryMount(item);
        if(restored && fromHand)ClearHand();
        if(!restored && !fromHand)item.SetHeld(false);
        line?.Commands.Complete(recovery,restored?best.Readback(item,line):"槽位回读失败");
        SetDebugFeedback(restored?"已恢复到 "+best.name:"恢复失败，物品仍可拾取");
        return restored;
    }

    void SetDebugFeedback(string message)
    {
        debugFeedback=message;
        debugUntil=Time.unscaledTime+3;
    }

    void PickIntoHand(FactoryCarryable item,Ray ray,FactoryCommandChannel.Receipt pickup,double? handlingStart=null)
    {
        if(!item.groundOnly)inventory[selectedSlot]=item;
        Hold(item,ray,handlingStart);
        line?.Commands.Complete(pickup,item.IsHeld && !item.MountedIn && held==item?null:"持有状态回读失败");
    }

    IEnumerator ClampMaterial(FactoryCarryable item,FactoryItemSocket socket,FactoryCommandChannel.Receipt receipt)
    {
        string assembly=socket.Owner.ItemId+" / "+socket.Owner.FixtureModel;
        yield return WaitForClamp("Clamp / "+assembly,item.ItemId);
        bool mounted=clampAction.State==FactorySimulationKernel.ActionState.Completed && item==held && socket
            && socket.Owner && socket.Owner.CanAccessLoad && socket.TryMount(item,clampAction.Start);
        clampAction=null;
        line.Commands.Complete(receipt,mounted?socket.Readback(item,line):"装夹中止或落位条件已变化");
        if(mounted)ClearHand();
        else SetDebugFeedback("装夹中止，请重新对齐");
    }

    IEnumerator UnclampMaterial(FactoryCarryable item,FactoryItemSocket socket,Ray ray,FactoryCommandChannel.Receipt receipt)
    {
        string assembly=socket.Owner.ItemId+" / "+socket.Owner.FixtureModel;
        yield return WaitForClamp("Unclamp / "+assembly,item.ItemId);
        bool removable=clampAction.State==FactorySimulationKernel.ActionState.Completed && item && item.CanPickUp && item.MountedIn==socket;
        var start=clampAction.Start;
        clampAction=null;
        if(removable)PickIntoHand(item,ray,receipt,start);
        else line.Commands.Complete(receipt,"卸夹中止或夹具已锁定");
    }

    IEnumerator WaitForClamp(string action,string material)
    {
        clampAction=line.BeginTimedAction(action,material,clampSeconds,true);
        while(clampAction.State==FactorySimulationKernel.ActionState.Running)yield return null;
    }

    Collider LookTarget(Ray ray)
    {
        if(!held)return Physics.Raycast(ray,out var closest,Reach,~0,QueryTriggerInteraction.Ignore)?closest.collider:null;
        int count=Physics.RaycastNonAlloc(ray,hits,Reach,~0,QueryTriggerInteraction.Ignore);
        var contacts=hits;
        if(count==hits.Length)
        {
            contacts=Physics.RaycastAll(ray,Reach,~0,QueryTriggerInteraction.Ignore);
            count=contacts.Length;
        }
        Collider result=null;
        float distance=Reach;
        for(int i=0;i<count;i++)
        {
            var hit=contacts[i];
            if(hit.distance>=distance || hit.collider.transform.IsChildOf(held.transform))continue;
            distance=hit.distance;
            result=hit.collider;
        }
        return result;
    }

    bool CanReachSocket() => Vector3.Distance(held.transform.TransformPoint(held.LocalBounds.center),placementTarget.transform.position)<=1.35f;

    void SelectSlot(int slot)
    {
        if(slot < -1 || slot>=inventory.Length || selectedSlot==slot || clampAction!=null)return;
        if(held && held.groundOnly)DropHeld("Player:Slot");
        if(held && held.groundOnly)return;
        ReleaseHand();
        selectedSlot=slot;
        nextGuide=0;
    }

    bool TryEquip(Ray ray)
    {
        if(selectedSlot<0 || selectedSlot>=inventory.Length || !inventory[selectedSlot])return false;
        var item=inventory[selectedSlot];
        var range=Mathf.Max(.9f,Vector3.Scale(item.LocalBounds.extents,item.transform.lossyScale).magnitude+.42f);
        var horizontal=Vector3.ProjectOnPlane(ray.direction,Vector3.up).normalized;
        if(horizontal.sqrMagnitude<.01f)horizontal=walker.transform.forward;
        var rotation=Quaternion.LookRotation(-horizontal,Vector3.up)*Quaternion.Inverse(Quaternion.LookRotation(item.frontLocal,item.upLocal));
        var destination=ray.GetPoint(range);
        if(Physics.Raycast(ray,range,~0,QueryTriggerInteraction.Ignore) || !CanReposition(item,destination,rotation,false))return false;
        var offset=rotation*Vector3.Scale(item.LocalBounds.center,item.transform.lossyScale);
        item.transform.SetPositionAndRotation(destination-offset,rotation);
        item.gameObject.SetActive(true);
        Hold(item,ray);
        return true;
    }

    void Hold(FactoryCarryable item,Ray ray,double? handlingStart=null)
    {
        if(rolling==item)rolling=null;
        releaseVelocity=Vector3.zero;
        held=item;
        held.SetHeld(true,held.groundOnly?"operator/cart":"operator/inventory/"+(selectedSlot+1),handlingStart);
        var bounds=held.LocalBounds;
        var scale=held.transform.lossyScale;
        var extents=Vector3.Scale(bounds.extents,new Vector3(Mathf.Abs(scale.x),Mathf.Abs(scale.y),Mathf.Abs(scale.z)));
        minDistance=Mathf.Min(MaxDistance,Mathf.Max(.55f,extents.magnitude+.35f));
        var center=held.transform.TransformPoint(bounds.center);
        var direction=Direction(ray.direction);
        var offset=center-ray.origin;
        if(held.groundOnly)offset.y=0;
        var projection=Vector3.Dot(offset,direction);
        distance=requestedDistance=Mathf.Clamp(projection,minDistance,MaxDistance);
        grabOffset=offset-direction*distance;
        if(!held.groundOnly)grabOffset+=Vector3.up*PickupLift;
        distanceVelocity=0;
        followVelocity=Vector3.zero;
        turnSpeed=0;
    }

    void ClearHand()
    {
        if(line && line.Products)line.Products.Focus(-1);
        rackIndex=-1;
        if(selectedSlot>=0 && inventory[selectedSlot]==held)inventory[selectedSlot]=null;
        held=null;
        placementTarget=null;
    }

    Vector3 Direction(Vector3 forward)
    {
        if(!held.groundOnly)return forward;
        var horizontal=Vector3.ProjectOnPlane(forward,Vector3.up);
        return horizontal.sqrMagnitude>.001f?horizontal.normalized:walker.transform.forward;
    }

    public Vector3 ViewCenter(Vector3 fromEye,Vector3 fromForward,Vector3 toEye,Vector3 toForward,out float obstruction)
    {
        var delta=DesiredPosition(toEye,toForward,distance)-DesiredPosition(fromEye,fromForward,distance);
        var travel=Sweep(held,Vector3.zero,delta,out _);
        obstruction=delta.sqrMagnitude<.000001f?0f:Mathf.Clamp01(1f-travel.magnitude/delta.magnitude);
        return held.transform.TransformPoint(held.LocalBounds.center)+travel;
    }

    public Vector3 LimitWalking(Vector3 displacement)
    {
        if(!held)return displacement;
        var travel=ResolveMotion(held,held.transform.position+displacement)-held.transform.position;
        if(held.groundOnly)travel.y=displacement.y;
        return travel;
    }

    Vector3 DesiredPosition(Vector3 eye,Vector3 forward,float range)
    {
        var pose=held.transform;
        var center=eye+Direction(forward)*range+grabOffset;
        var position=center-pose.TransformVector(held.LocalBounds.center);
        if(held.groundOnly)position.y=pose.position.y;
        return position;
    }

    static void ShapeBounds(Collider shape,out Vector3 center,out Vector3 half,out Quaternion rotation)
    {
        var bounds=shape is BoxCollider box?new Bounds(box.center,box.size):((MeshCollider)shape).sharedMesh.bounds;
        var t=shape.transform;
        center=t.TransformPoint(bounds.center);
        var scale=t.lossyScale;
        half=Vector3.Scale(bounds.extents,new Vector3(Mathf.Abs(scale.x),Mathf.Abs(scale.y),Mathf.Abs(scale.z)));
        rotation=t.rotation;
    }

    Vector3 ResolveMotion(FactoryCarryable item,Vector3 position)
    {
        var pose=item.transform;
        var delta=position-pose.position;
        if(item.groundOnly)delta.y=0;
        var travel=Vector3.zero;
        var remaining=delta;
        for(int i=0;i<3 && remaining.sqrMagnitude>.0000001f;i++)
        {
            var advance=Sweep(item,travel,remaining,out var normal);
            travel+=advance;
            remaining-=advance;
            if(normal.sqrMagnitude<.1f || Vector3.Dot(remaining,normal)>=0f)break;
            remaining=Vector3.ProjectOnPlane(remaining,normal);
            if(item.groundOnly)remaining.y=0;
        }
        if(!item.groundOnly)return pose.position+travel;

        float lowest=float.PositiveInfinity;
        foreach(var box in item.CollisionShapes)
        {
            if(!(box is BoxCollider) || !box || !box.enabled)continue;
            ShapeBounds(box,out var boxCenter,out var half,out var rotation);
            var vertical=Quaternion.Inverse(rotation)*Vector3.up;
            float radius=Mathf.Abs(vertical.x)*half.x+Mathf.Abs(vertical.y)*half.y+Mathf.Abs(vertical.z)*half.z;
            lowest=Mathf.Min(lowest,boxCenter.y-radius);
        }
        if(float.IsPositiveInfinity(lowest))return pose.position;

        if((delta-travel).sqrMagnitude>.0001f)
        {
            var lift=Sweep(item,Vector3.zero,Vector3.up*.08f,out _);
            if(lift.y>=.075f)
            {
                var step=Sweep(item,lift,delta,out _);
                if(step.sqrMagnitude>travel.sqrMagnitude && FindGround(item,lowest,step,out float surface))
                {
                    float rise=surface-lowest;
                    if(rise>=-.07f && rise<=lift.y)
                    {
                        var settle=Vector3.up*(rise-lift.y);
                        if((Sweep(item,lift+step,settle,out _)-settle).sqrMagnitude<.0001f)
                            return pose.position+step+Vector3.up*rise;
                    }
                }
            }
        }
        if(!FindGround(item,lowest,travel,out float height))return pose.position;
        var adjustment=Vector3.up*(height-lowest);
        var verticalTravel=Sweep(item,travel,adjustment,out _);
        return (verticalTravel-adjustment).sqrMagnitude<.0001f?pose.position+travel+verticalTravel:pose.position;
    }

    Vector3 Sweep(FactoryCarryable item,Vector3 offset,Vector3 delta,out Vector3 normal)
    {
        normal=Vector3.zero;
        float length=delta.magnitude;
        if(length<.0001f)return Vector3.zero;
        var direction=delta/length;
        float allowed=length;
        foreach(var shape in item.CollisionShapes)
        {
            if(allowed<=0f)break;
            if(!shape || !shape.enabled)continue;
            ShapeBounds(shape,out var center,out var half,out var rotation);
            center+=offset;
            if(shape is MeshCollider mesh)
            {
                SweepConvex(item,mesh,offset,direction,center,half,rotation,ref allowed,ref normal);
                continue;
            }
            half=Vector3.Max(half-Vector3.one*Margin,Vector3.one*.001f);
            int count=Physics.BoxCastNonAlloc(center,half,direction,hits,rotation,allowed+Margin,~0,QueryTriggerInteraction.Ignore);
            var contacts=hits;
            if(count==hits.Length)
            {
                contacts=Physics.BoxCastAll(center,half,direction,rotation,allowed+Margin,~0,QueryTriggerInteraction.Ignore);
                count=contacts.Length;
            }
            for(int i=0;i<count;i++)
            {
                var hit=contacts[i];
                if(hit.collider.transform.IsChildOf(item.transform))continue;
                var contactNormal=hit.normal;
                if(hit.distance<=.0001f)
                {
                    if(!Physics.ComputePenetration(shape,shape.transform.position+offset,rotation,hit.collider,hit.collider.transform.position,hit.collider.transform.rotation,out contactNormal,out var depth) || depth<=Margin)
                        continue;
                }
                if(Vector3.Dot(direction,contactNormal)>=-.015f)continue;
                float clearance=Mathf.Max(0f,hit.distance-Margin);
                if(clearance<=allowed)
                {
                    allowed=clearance;
                    normal=contactNormal;
                }
            }
        }
        return direction*allowed;
    }

    // A box finds candidates along the path. Only the convex hull can stop the load.
    void SweepConvex(FactoryCarryable item,MeshCollider mesh,Vector3 offset,Vector3 direction,
        Vector3 center,Vector3 half,Quaternion rotation,ref float allowed,ref Vector3 normal)
    {
        var midpoint=direction*(allowed*.5f);
        var local=Quaternion.Inverse(rotation)*midpoint;
        var extent=half+new Vector3(Mathf.Abs(local.x),Mathf.Abs(local.y),Mathf.Abs(local.z));
        var candidates=overlaps;
        int count=Physics.OverlapBoxNonAlloc(center+midpoint,extent,candidates,rotation,~0,QueryTriggerInteraction.Ignore);
        if(count==candidates.Length)
        {
            candidates=Physics.OverlapBox(center+midpoint,extent,rotation,~0,QueryTriggerInteraction.Ignore);
            count=candidates.Length;
        }
        var origin=mesh.transform.position+offset;
        // Keep probes closer than half the thickness, even on a slow frame.
        float stride=Mathf.Max(Margin,Mathf.Min(half.x,Mathf.Min(half.y,half.z))*.75f);
        for(int i=0;i<count && allowed>0f;i++)
        {
            var other=candidates[i];
            if(other.transform.IsChildOf(item.transform))continue;
            var position=other.transform.position;
            var orientation=other.transform.rotation;
            bool Blocked(float distance,out Vector3 axis)
            {
                return Physics.ComputePenetration(mesh,origin+direction*distance,rotation,other,position,orientation,
                    out axis,out float depth) && depth>Margin && Vector3.Dot(direction,axis)<-.015f;
            }
            float low=0f;
            while(low<allowed)
            {
                float high=Mathf.Min(low+stride,allowed);
                if(!Blocked(high,out var contact)){low=high;continue;}
                while(high-low>.0005f)
                {
                    float mid=(high+low)*.5f;
                    if(Blocked(mid,out var axis)){high=mid;contact=axis;}
                    else low=mid;
                }
                allowed=Mathf.Max(0f,low-Margin);
                normal=contact;
                break;
            }
        }
    }

    // Sample the bottom-most colliders (the wheels) at their proposed positions.
    bool FindGround(FactoryCarryable item,float bottom,Vector3 travel,out float height)
    {
        height=float.NegativeInfinity;
        int wheels=0,supported=0;
        foreach(var box in item.CollisionShapes)
        {
            if(!(box is BoxCollider) || !box || !box.enabled)continue;
            ShapeBounds(box,out var center,out var half,out var rotation);
            var vertical=Quaternion.Inverse(rotation)*Vector3.up;
            var radius=Mathf.Abs(vertical.x)*half.x+Mathf.Abs(vertical.y)*half.y+Mathf.Abs(vertical.z)*half.z;
            if(center.y-radius>bottom+.015f)continue;
            wheels++;
            center.y=bottom;
            if(!SupportHeight(item,center+travel,out float ground))continue;
            supported++;
            height=Mathf.Max(height,ground);
        }
        return supported>0 && supported*2>=wheels;
    }

    bool SupportHeight(FactoryCarryable item,Vector3 bottom,out float height)
    {
        // Only accept a supporting surface near wheel level, so the cart cannot lift or cross a drop.
        height=float.NegativeInfinity;
        int count=Physics.RaycastNonAlloc(bottom+Vector3.up*.12f,Vector3.down,hits,.23f,~0,QueryTriggerInteraction.Ignore);
        for(int i=0;i<count;i++)
        {
            var hit=hits[i];
            if(!hit.collider.transform.IsChildOf(item.transform) && !hit.collider.transform.IsChildOf(walker.transform) && hit.normal.y>.75f)
                height=Mathf.Max(height,hit.point.y);
        }
        return !float.IsNegativeInfinity(height);
    }

    void FacePlayer(Vector3 eye,Vector3 forward,float dt)
    {
        var pose=held.transform;
        var center=pose.TransformPoint(held.LocalBounds.center);
        var towardPlayer=Vector3.ProjectOnPlane(eye-center,Vector3.up);
        if(towardPlayer.sqrMagnitude<.001f)towardPlayer=-Vector3.ProjectOnPlane(forward,Vector3.up);
        var modelFrame=Quaternion.LookRotation(held.frontLocal,held.upLocal);
        var desired=Quaternion.LookRotation(towardPlayer,Vector3.up)*Quaternion.Inverse(modelFrame);
        var current=pose.rotation;
        float desiredSpeed=Mathf.Min(155f,Quaternion.Angle(current,desired)*7f);
        turnSpeed=Mathf.MoveTowards(turnSpeed,desiredSpeed,650f*dt);
        var next=Quaternion.RotateTowards(current,desired,turnSpeed*dt);
        int steps=Mathf.CeilToInt(Quaternion.Angle(current,next)/5f);
        for(int step=1;step<=steps;step++)
        {
            var rotation=Quaternion.Slerp(current,next,(float)step/steps);
            if(!CanReposition(held,center,rotation,true))
            {
                turnSpeed=0f;
                return;
            }
            pose.rotation=rotation;
            pose.position+=center-pose.TransformPoint(held.LocalBounds.center);
        }
    }

    void FollowPosition(Vector3 goal,float dt)
    {
        var pose=held.transform;
        var start=pose.position;
        var candidate=Vector3.SmoothDamp(start,goal,ref followVelocity,Handling.Response(held),4f,dt);
        var resolved=ResolveMotion(held,candidate);
        pose.position=resolved;
        var blocked=candidate-resolved;
        if(held.groundOnly)
        {
            blocked.y=0;
            followVelocity.y=0;
        }
        // Keep momentum along the wall, but don't accumulate speed pushing into it.
        if(blocked.sqrMagnitude>.00000001f)
        {
            var inward=Vector3.Dot(followVelocity,blocked);
            if(inward>0f)followVelocity-=blocked*(inward/blocked.sqrMagnitude);
        }
    }

    bool CanReposition(FactoryCarryable item,Vector3 pivot,Quaternion rotation,bool allowExistingOverlap)
    {
        var pose=item.transform;
        var previousCenter=pose.TransformPoint(item.LocalBounds.center);
        var change=rotation*Quaternion.Inverse(pose.rotation);
        foreach(var shape in item.CollisionShapes)
        {
            if(!shape || !shape.enabled)continue;
            ShapeBounds(shape,out var center,out var half,out var orientation);
            var nextCenter=pivot+change*(center-previousCenter);
            var nextRotation=change*orientation;
            var nextPosition=pivot+change*(shape.transform.position-previousCenter);
            int count=Physics.OverlapBoxNonAlloc(nextCenter,half,overlaps,nextRotation,~0,QueryTriggerInteraction.Ignore);
            if(count==overlaps.Length)return false;
            for(int i=0;i<count;i++)
            {
                var other=overlaps[i];
                if(other.transform.IsChildOf(pose))continue;
                if(!Physics.ComputePenetration(shape,nextPosition,nextRotation,other,other.transform.position,other.transform.rotation,out _,out float depth) || depth<=Margin)continue;
                if(!allowExistingOverlap || !Physics.ComputePenetration(shape,shape.transform.position,orientation,other,other.transform.position,other.transform.rotation,out _,out float previous) || depth>previous+.0005f)return false;
            }
        }
        return true;
    }

    void StartCoast(FactoryCarryable cart,Vector3 velocity)
    {
        rolling=cart;
        rollVelocity=Vector3.ClampMagnitude(Vector3.ProjectOnPlane(velocity,Vector3.up),Handling.Speed(cart));
        contactFrame=Time.frameCount;
    }

    void Coast(float dt)
    {
        if(!rolling || contactFrame==Time.frameCount || dt<=0)return;
        if(!rolling.CanBePushed || rolling.IsTransferLocked){rolling=null;return;}
        var start=rolling.transform.position;
        float brake=rolling.HasCargo?Handling.loadedBrake:Handling.emptyBrake;
        var next=Vector3.MoveTowards(rollVelocity,Vector3.zero,brake*dt);
        var advance=(rollVelocity+next)*(.5f*Mathf.Min(dt,rollVelocity.magnitude/brake));
        var end=ResolveMotion(rolling,start+advance);
        rolling.MoveOnGround(end);
        Physics.SyncTransforms();
        ReportCartMotion(rolling,start,end);
        var actual=Vector3.ProjectOnPlane(end-start,Vector3.up);
        rollVelocity=Vector3.ClampMagnitude(actual/dt,next.magnitude);
        if(rollVelocity.sqrMagnitude<.0004f || actual.sqrMagnitude<.0000001f)
        {
            rolling.RefreshLedger();
            if(movingCart==rolling)FinishCartMotion();
            rolling=null;
        }
    }

    void LateUpdate()
    {
        if(line && line.ControlError!=null)return;
        if(line && (line.Paused || line.Failed))return;
        TickGuide();
        Coast(Time.deltaTime);
        if(movingCart && rolling!=movingCart && Time.unscaledTime-lastPushTime>=.25f)FinishCartMotion();
        if(!walker.IsFirstPerson || walker.InteractionOpen || Cursor.lockState!=CursorLockMode.Locked)
        {
            Release();
            return;
        }
        if(warehouse)warehouse.ShowInboundPreview(NeedsMode?null:held);
        if(palletTransfer)palletTransfer.ShowDockPreview(NeedsMode?null:held);
        if(clampAction!=null || !held || !walker.firstPersonCamera)return;
        var mouse=Mouse.current;
        if(mouse!=null)
        {
            float scroll=mouse.scroll.ReadValue().y;
            if(Mathf.Abs(scroll)>.01f)
            {
                // Input System reports either wheel steps or platform-scaled deltas.
                float steps=Mathf.Abs(scroll)>8f?scroll/120f:scroll;
                requestedDistance=Mathf.Clamp(requestedDistance+Mathf.Clamp(steps,-3f,3f)*.18f,minDistance,MaxDistance);
            }
        }
        var view=walker.firstPersonCamera.transform;
        float dt=Time.unscaledDeltaTime;
        if(dt<=0f)return;
        var next=Mathf.SmoothDamp(distance,requestedDistance,ref distanceVelocity,.095f,4f,dt);
        var pose=held.transform;
        var previous=pose.position;
        var previousCenter=pose.TransformPoint(held.LocalBounds.center);
        var follow=DesiredPosition(view.position,view.forward,distance);
        FollowPosition(follow,dt);
        var scrollDelta=Direction(view.forward)*(next-distance);
        if(scrollDelta.sqrMagnitude>.00000001f)
        {
            var destination=pose.position+scrollDelta;
            pose.position=ResolveMotion(held,destination);
            if((pose.position-destination).sqrMagnitude<.003f*.003f)distance=next;
            else{requestedDistance=distance;distanceVelocity=0;}
        }
        FacePlayer(view.position,view.forward,dt);
        var measured=(pose.TransformPoint(held.LocalBounds.center)-previousCenter)/dt;
        releaseVelocity=Vector3.Lerp(releaseVelocity,Vector3.ClampMagnitude(measured,4f),1f-Mathf.Exp(-30f*dt));
        if(held.groundOnly)ReportCartMotion(held,previous,pose.position);
    }

    void ReportCartMotion(FactoryCarryable cart,Vector3 from,Vector3 to)
    {
        if(!line || Vector3.ProjectOnPlane(to-from,Vector3.up).sqrMagnitude<.000004f)return;
        lastPushTime=Time.unscaledTime;
        if(movingCart==cart)return;
        FinishCartMotion();
        movingCart=cart;
        cartMotion=line.Commands.Submit("PushCart","Player:Movement",cart.ItemId,timeout:300);
        cart.RecordPlacement("operator/cart",FactorySimulationKernel.LocationState.InTransit);
        line.Record("CartPushStarted","Player",cart.ItemId,cart.HasCargo?cart.Cargo.ItemId:"空车");
    }

    void FinishCartMotion()
    {
        if(!movingCart)return;
        var cart=movingCart;
        movingCart=null;
        if(!cart.IsTransferLocked)
        {
            cart.RecordPlacement(cart.IsHeld?"operator/cart":"scene/"+cart.ItemId,FactorySimulationKernel.LocationState.InPlace);
        }
        if(line)
        {
            var error=!cart.IsTransferLocked && cart.HasCargo?cart.LoadSocket.AlignmentError(cart.Cargo):null;
            line.Commands.Complete(cartMotion,error);
            if(cartMotion.Succeeded)line.Handling.Push(cart.Cargo,cartMotion.EndedAt-cartMotion.SentAt);
            line.Record("CartPushEnded","Player",cart.ItemId,cart.HasCargo?cart.Cargo.ItemId:"空车");
        }
        cartMotion=null;
    }

    public void Release()
    {
        rolling=null;
        FinishCartMotion();
        ReleaseHand();
    }

    void ReleaseHand()
    {
        if(line && line.Products)line.Products.Focus(-1);
        rackIndex=-1;
        if(clampAction!=null && line && line.Simulation!=null)line.Simulation.Cancel(clampAction);
        if(target)target.Highlight(false);
        if(held)
        {
            if(held.groundOnly)held.SetHeld(false);
            else held.StoreInInventory();
        }
        if(warehouse)warehouse.ShowInboundPreview(null);
        if(palletTransfer)palletTransfer.ShowDockPreview(null);
        target=null;
        placementTarget=null;
        lookBlock=null;
        held=null;
    }

    void OnDisable()=>Release();

    void OnGUI()
    {
        if(!walker.IsFirstPerson || walker.InteractionOpen)return;
        if(showSlots && walker.firstPersonCamera)DrawSlots(walker.firstPersonCamera);
        var old=GUI.matrix;
        try
        {
            GUI.matrix=Matrix4x4.Scale(new Vector3(Scale,Scale,1));
            DrawHUD();
        }
        finally{GUI.matrix=old;}
    }

    void DrawHUD()
    {
        if(line && line.RouteMode)
        {
            var demo=FactoryRouteDemo.For(line);
            FactoryGUI.Panel(new Rect(20,20,578,144));
            Label(new Rect(36,28,548,28),$"全线自动 · {line.Dispatch.ActiveRule?.name}    已交付 {line.PlacedOutput} / {line.Target}",18);
            Label(new Rect(36,60,548,28),line.Paused?"已暂停 · P 继续":FactoryDispatch.ExplainCodes(demo.Status)+"    ·    F 全景管理",17,false,mint);
            Label(new Rect(36,122,548,28),"F 全景 · 调度管理查规则   订单派工查进度、插单与故障",16,false,FactoryGUI.Muted);
            Label(new Rect(36,92,548,28),demo.Telemetry,16,false,demo.load.Blocked?new Color(1,.52f,.22f):mint);
            return;
        }
        DrawInventory();
        DrawTask();
        DrawGuide();
        if(line && (line.Paused || line.Failed))return;
        if(Time.unscaledTime<debugUntil)DrawHint(debugFeedback,.54f);
        if(clampAction!=null)
        {
            float fraction=(float)clampAction.ProgressAt(line.Simulation.Now);
            DrawHint("正在装卸原料 · "+Mathf.RoundToInt(fraction*100)+"%",.64f);
            FactoryGUI.Fill(new Rect(W*.5f-304,H*.64f+35,608*Mathf.Clamp01(fraction),3),mint);
            return;
        }
        if(warehouse && !string.IsNullOrEmpty(warehouse.Status))
            DrawHint(warehouse.Status,.70f);
        if(palletTransfer && !string.IsNullOrEmpty(palletTransfer.Status))
            DrawHint(palletTransfer.Status,.76f);
        if(!held && !HandsEmpty)
        {
            DrawHint("前方空间不足，退开后再取出物品",.64f);
            return;
        }
        if(held && rackIndex>=0)
        {
            var seat=line.Products.Seats[rackIndex];
            DrawHint(seat.Occupant?"此成品位已占用":held.Kind!=FactoryCarryable.ItemKind.RawMaterial || !held.IsFinishedPart?
                "仅接收卸夹后的成品":"[ E ] 上架交付   ·   "+seat.SlotId,.64f);
            return;
        }
        if(!held && lookBlock!=null){DrawHint(lookBlock,.64f);return;}
        if(!held && !target)return;
        int area=held && palletTransfer?palletTransfer.NearbyArea(held):0;
        string message;
        if(!held)
        {
            if(target.groundOnly)message="走动推车   ·   [ E ] 握住推车";
            else if(selectedSlot<0)message=InventoryFull?"物品栏已满，请先放下一个物品":"按 1–4 选择空槽后拾取";
            else if(target.MountedIn && target.Kind==FactoryCarryable.ItemKind.RawMaterial)
                message=target.IsFinishedPart?"[ E ] 卸夹并领取成品":"[ E ] 取下原料   ·   瞄准盘沿可取走整盘";
            else message="[ E ] 拾取"+target.InventoryLabel;
        }
        else if(warehouse && warehouse.CanPark(held))message="[ E ] 对齐空车并接货";
        else if(area>0)message=NeedsMode?ModePrompt:palletTransfer.DockError(held)??
            (held.groundOnly && !held.HasCargo?"[ E ] 空车对齐并接盘":$"[ E ] 交接至 {area} 号工作区");
        else if(warehouse && warehouse.IsNearInbound(held))message=NeedsMode?ModePrompt:warehouse.DepositError(held)??"[ E ] 对齐入库口";
        else message=placementTarget?SocketHint():"[ E ] 放下   ·   滚轮调节距离";
        DrawHint(message,.64f);
    }

    void DrawSlots(Camera view)
    {
        foreach(var slot in debugSlots)
        {
            if(!slot || !slot.isActiveAndEnabled || (slot.transform.position-view.transform.position).sqrMagnitude>225)continue;
            var point=view.WorldToScreenPoint(slot.transform.position);
            if(point.z<=0 || point.x<0 || point.y<0 || point.x>Screen.width || point.y>Screen.height)continue;
            var rect=new Rect(point.x-60,Screen.height-point.y-23,180,23);
            FactoryGUI.Panel(rect);
            GUI.Label(rect,slot.name+(slot.Occupant?" · 已占用":""));
        }
    }

    string SocketError()
    {
        var owner=placementTarget.Owner;
        if(owner && owner.IsTransferLocked)return "交接中，暂时不能放置";
        if(owner && owner.IsLoadSealed)return "托盘已经入库封存";
        if(placementTarget.Occupant)return "这个位置已有物品";
        if(!CanReachSocket())return "将手中的物品移近落位点";
        if(!placementTarget.CanReceive(held))return "无法放到这个位置";
        if(held.Kind!=FactoryCarryable.ItemKind.RawMaterial || !owner)return null;
        return owner.CheckOrderClamp(held);
    }

    string SocketHint()
    {
        var error=SocketError();
        if(error!=null)return error;
        return held.Kind==FactoryCarryable.ItemKind.RawMaterial?"[ E ] 装夹原料"
            :placementTarget.IsFixtureBench?"[ E ] 放到人工装夹台":"[ E ] 将托盘固定到推车";
    }

    void DrawTask()
    {
        if(!line || !line.UsesPalletOrder)return;
        bool showRoute=guideMode!=2 && !NeedsMode;
        var rect=new Rect(20,20,578,showRoute?142:100);
        FactoryGUI.Panel(rect);
        string title=line.IsPalletOrder?$"投料 {line.CreatedCount}    领取 {line.DeliveredCount}    交付 {line.Products.Records.Count} / {line.Target}"
            :freePlay?"自由演示 · 本轮操作不计入订单":"选择生产模式";
        Label(new Rect(36,29,410,26),title,18);
        if(showRoute)DrawRoute();
        bool urgent=line.Failed || line.Paused || line.Finished || line.faults.AnyActive || (palletTransfer && palletTransfer.CanRecover);
        string instruction=urgent || !showRoute || string.IsNullOrEmpty(stepHint)?TaskHint():stepHint;
        Label(new Rect(36,showRoute?99:57,550,27),showRoute && !urgent?"下一步 · "+instruction:instruction,16,false,urgent?alert:mint);
        Label(new Rect(36,showRoute?129:87,550,23),"H   "+(guideMode==0?"完整流程":guideMode==1?"直送引导":"引导关闭")+"    ·    F   全景管理    ·    F3   画质 "+FactoryRenderProfile.Label,15,false,FactoryGUI.Muted);
    }
    string TaskHint()
    {
        if(line.Failed)return "产线已停止 · F 全景查看原因并重新开始";
        if(line.Paused)return "已暂停 · P 继续   N 推进一步";
        if(line.Finished)return "订单已完成 · F 查看记录或重新开始";
        if(line.faults.AnyActive)return "有设备报警 · 按 F 切换全景处置";
        if(palletTransfer && palletTransfer.CanRecover)return "交接中断 · T 退回托盘";
        if(NeedsMode)return ModePrompt;
        var payload=held && held.groundOnly?held.Cargo:held;
        if(payload && payload.Kind==FactoryCarryable.ItemKind.Tray)
        {
            if(!payload.HasCargo)return "将空托盘放到人工装夹台，再取原料装夹";
            if(payload.IsFinishedPart)return "将成品托盘放到装夹台，按 E 卸料领取";
            var station=line.RequiredStation(payload);
            if(line.IsPalletOrder)
            {
                var job=line.Dispatch.Find(payload.Cargo);
                if(job!=null)return !station || station.HasFault?job.DisplayName+" · F 订单派工，指定可用机床":
                    job.DisplayName+" → "+station.name+" · "+palletTransfer.AreaOf(station)+" 号工作区";
            }
            if(!payload.IsLoadSealed)return "送至入库口，或交给工作区加工";
            return station?"送往 "+station.name+" 所在工作区":"送往工作区交接位，按 E 交接";
        }
        if(held && held.groundOnly)return "推至出库口接货 · Q 松手";
        if(held)return held.Operation>0?"瞄准成品架空位按 E 交付":"指向装夹台上的空托盘，按 E 装夹";
        if(palletTransfer && palletTransfer.HasControl)return "等待归盘 · 可准备下一盘";
        if(warehouse && warehouse.WaitingForPickup)return "去出库口取盘或使用空车接货";
        if(warehouse && warehouse.StoredCount>0)return "库中 "+warehouse.StoredCount+" 盘 · F 仓储管理指定出库";
        return freePlay?"Enter 启动订单（需先清空已装夹托盘）":"取空托盘放到人工装夹台，装夹原料";
    }

}
