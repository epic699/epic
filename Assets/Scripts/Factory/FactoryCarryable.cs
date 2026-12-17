using UnityEngine;

// Marks an object that can be manipulated from the first-person view.
// Resolve world-space socket followers after player/line motion and before inspection (900).
[DefaultExecutionOrder(500)]
public class FactoryCarryable : MonoBehaviour
{
    public enum ItemKind { Tray, RawMaterial }

    public bool groundOnly;
    public Vector3 frontLocal=Vector3.up;
    public Vector3 upLocal=Vector3.forward;
    [SerializeField] ItemKind kind;
    [SerializeField] FactoryItemSocket loadSocket;
    [SerializeField] string itemId;
    [SerializeField] string fixtureModel="TP-JZ-01";
    [SerializeField] string palletInterface="TP-JZ-01";
    FactoryProductionLine line;
    FactorySimulationKernel.ItemState Entry=>line?line.Simulation?.Entry(itemId):null;
    Renderer[] renderers;
    MaterialPropertyBlock[] original;
    Bounds localBounds;
    Rigidbody body;
    bool gravityActive;
    Collider[] transferColliders;
    bool[] transferColliderStates;
    FactoryItemSocket mountedIn;
    bool followSocketPose;
    Pose lastFollowPose;
    bool inInventory;
    internal bool IsStowed=>inInventory && !gameObject.activeSelf;
    internal bool ReturnedToStock {get;private set;}
    internal void ConfirmStorage()=>ReturnedToStock=IsFinishedPart;
    public bool IsLoadSealed { get; private set; }
    public ItemKind Kind => kind;
    public string ItemId=>itemId;
    public string FixtureModel=>fixtureModel;
    public string PalletInterface=>palletInterface;
    public int Operation=>!groundOnly && Kind==ItemKind.Tray && Cargo?Cargo.Operation:(Entry?.operation??0);
    internal FactoryItemSocket MountedIn=>mountedIn;
    public FactoryItemSocket LoadSocket => loadSocket;
    public Bounds LocalBounds => localBounds;
    public Collider[] CollisionShapes { get; private set; }
    public bool IsHeld { get; private set; }
    public bool IsTransferLocked { get; private set; }
    public bool HasCargo => Cargo;
    public bool IsFinishedPart => Operation>0 && (!line || line.MayUnloadFinished(Kind==ItemKind.Tray?Cargo:this));
    public string InventoryLabel
    {
        get
        {
            if(Kind==ItemKind.RawMaterial)return IsFinishedPart?"已加工 · 成品":Operation>0?"半成品":"原料";
            if(!Cargo)return "空托盘";
            if(Cargo.IsFinishedPart)return "托盘 · 待卸料";
            return IsLoadSealed?"托盘 · 封存":"托盘 · 已装夹";
        }
    }
    public FactoryCarryable Cargo => loadSocket?loadSocket.Occupant:null;
    public bool CanPickUp => isActiveAndEnabled && !inInventory && !IsHeld && !IsTransferLocked
        && (!line || !line.Inspection || !line.Inspection.Blocked(this))
        && (!mountedIn || (!mountedIn.IsOutput && (!mountedIn.Owner || mountedIn.Owner.CanReleaseLoad(this))));
    internal bool CanAccessLoad => !inInventory && !IsHeld && !IsTransferLocked && !IsLoadSealed
        && (!mountedIn || !mountedIn.Owner || mountedIn.Owner.CanAccessLoad);
    internal bool CanReleaseLoad(FactoryCarryable item) => CanAccessLoad
        || (!inInventory && !IsHeld && !IsTransferLocked && IsLoadSealed && mountedIn && mountedIn.IsFixtureBench
            && item.Operation>0 && (!line || line.MayUnloadFinished(item)));
    internal bool CanBePushed => isActiveAndEnabled && groundOnly && !IsHeld && CanPickUp;

    internal void MoveOnGround(Vector3 position)
    {
        if(body && !body.isKinematic)body.isKinematic=true;
        gravityActive=false;
        transform.position=position;
    }

    internal void ReleaseMoving(Vector3 velocity)
    {
        SetHeld(false);
        if(IsHeld || IsTransferLocked || !body)return;
        if(groundOnly)MoveOnGround(transform.position);
        else body.linearVelocity=Vector3.ClampMagnitude(velocity,1.65f);
    }

    public void SetHeld(bool held,string destination=null,double? handlingStart=null)
    {
        if(IsTransferLocked)return;
        if(held && !inInventory && !CanPickUp)return;
        // The old socket must be released in the ledger before its removal
        // callback can reconcile and export the last product of an order.
        var target=held?(destination??"operator/held/"+ItemId):"scene/"+ItemId;
        if(!RecordPlacement(target,held && !groundOnly?FactorySimulationKernel.LocationState.InTransit:FactorySimulationKernel.LocationState.InPlace))return;
        inInventory=false;
        IsHeld=held;
        if(!body)body=GetComponent<Rigidbody>();
        if(held)
        {
            var owner=mountedIn?mountedIn.Owner:null;
            if(owner && owner.groundOnly)line.Handling.Unloaded(this,"人工取盘",line.Simulation.Now);
            if(owner && kind==ItemKind.RawMaterial)line.Handling.Bench(owner,false,handlingStart??line.Simulation.Now);
            Unmount();
            gravityActive=false;
            if(body)body.isKinematic=true;
            return;
        }
        if(!body)
        {
            body=gameObject.AddComponent<Rigidbody>();
            body.collisionDetectionMode=CollisionDetectionMode.ContinuousSpeculative;
        }
        body.constraints=groundOnly?RigidbodyConstraints.FreezeRotation:RigidbodyConstraints.None;
        body.useGravity=true;
        body.isKinematic=false;
        body.linearVelocity=Vector3.zero;
        body.angularVelocity=Vector3.zero;
        gravityActive=true;
    }

    internal void StoreInInventory()
    {
        IsHeld=false;
        inInventory=true;
        Highlight(false);
        gameObject.SetActive(false);
        if(Entry!=null)RecordPlacement(Entry.location,FactorySimulationKernel.LocationState.InPlace);
    }

    public void SetTransferLocked(bool locked)
    {
        if(groundOnly && locked!=IsTransferLocked)
            RecordPlacement((locked?"transfer/":"scene/")+ItemId,locked?
                FactorySimulationKernel.LocationState.InTransit:FactorySimulationKernel.LocationState.InPlace);
        IsTransferLocked=locked;
        if(!locked)return;
        IsHeld=false;
        gravityActive=false;
        if(!body)body=GetComponent<Rigidbody>();
        if(body)body.isKinematic=true;
        Highlight(false);
    }

    public void BeginTransfer()
    {
        if(!RecordPlacement("transfer/"+ItemId,FactorySimulationKernel.LocationState.InTransit))return;
        Unmount();
        SetTransferLocked(true);
        transferColliders=GetComponentsInChildren<Collider>();
        transferColliderStates=new bool[transferColliders.Length];
        for(int i=0;i<transferColliders.Length;i++)
        {
            transferColliderStates[i]=transferColliders[i].enabled;
            transferColliders[i].enabled=false;
        }
    }

    internal bool ShipFinished()
    {
        if(!mountedIn || !mountedIn.IsOutput || !RecordPlacement("shipped/"+ItemId,FactorySimulationKernel.LocationState.InPlace))return false;
        Unmount();
        gameObject.SetActive(false);
        return true;
    }

    void Unmount()
    {
        if(!mountedIn)return;
        var previous=mountedIn;
        transform.SetParent(null,true);
        followSocketPose=false;
        mountedIn=null;
        previous.Remove(this);
    }

    internal void Mount(FactoryItemSocket socket,Pose pose,double? handlingStart)
    {
        bool byHand=IsHeld;
        Unmount();
        SetTransferLocked(true);
        followSocketPose=!socket.CanParentRigidLoad;
        lastFollowPose=pose;
        transform.SetParent(null,true);
        transform.SetPositionAndRotation(pose.position,pose.rotation);
        if(!followSocketPose)transform.SetParent(socket.transform,true);
        mountedIn=socket;
        FinishTransfer();
        if(byHand && socket.Owner)
        {
            if(socket.Owner.groundOnly)line.Handling.Loaded(this,"人工上车");
            if(kind==ItemKind.RawMaterial)line.Handling.Bench(socket.Owner,true,handlingStart??line.Simulation.Now);
        }
    }

    void LateUpdate()=>SyncSocketPose();

    internal void SyncSocketPose()
    {
        if(!followSocketPose || !mountedIn)return;
        // Unity does not order instances of the same script. A payload can be
        // nested on a tray which is itself following a non-uniformly scaled cart.
        var owner=mountedIn.Owner;
        if(owner && owner.followSocketPose && owner.mountedIn)owner.FollowSocket();
        FollowSocket();
    }

    void FollowSocket()
    {
        var pose=mountedIn.Placement(this);
        // Follow the carrier, but do not silently erase an external displacement.
        if((transform.position-lastFollowPose.position).sqrMagnitude>.000001f ||
            Quaternion.Angle(transform.rotation,lastFollowPose.rotation)>.1f)
        {
            if(mountedIn.AlignmentError(this)!=null)return;
        }
        transform.SetPositionAndRotation(pose.position,pose.rotation);
        lastFollowPose=pose;
    }

    public void FinishTransfer()
    {
        if(transferColliders!=null)
        {
            for(int i=0;i<transferColliders.Length;i++)
                if(transferColliders[i])transferColliders[i].enabled=transferColliderStates[i];
            transferColliders=null;
            transferColliderStates=null;
        }
        SetTransferLocked(false);
    }

    public void SealLoad() => IsLoadSealed=HasCargo;
    internal void ClearSealAfterUnload()
    {
        IsLoadSealed=false;
        ReturnedToStock=false;
    }
    internal string CheckOrderClamp(FactoryCarryable material) => material.IsFinishedPart?"成品不能重新装夹":line?.CheckOrderClamp(this,material);
    internal void OrderClamped(FactoryCarryable material) => line?.OrderClamped(this,material);
    internal void OrderUnclamped(FactoryCarryable material) => line?.OrderUnclamped(material);

    internal bool RecordPlacement(string target,FactorySimulationKernel.LocationState state,
        FactoryCarryable carrier=null,Vector3? position=null)
        =>ApplyLedger(target,state,Entry?.operation??0,carrier?carrier.ItemId:"",position??transform.position);

    internal bool AdvanceOperation()
    {
        if(!groundOnly && Kind==ItemKind.Tray && Cargo)
        {
            if(!Cargo.AdvanceOperation())return false;
            line?.OrderProcessed(Cargo);
            return true;
        }
        var row=Entry;
        return row!=null && ApplyLedger(row.location,row.state,row.operation+1,row.carrier,transform.position);
    }

    public GameObject ProductVisual {get;private set;}
    internal void ShowMachinedProduct(int family,int stage)
    {
        if(kind!=ItemKind.RawMaterial)return;
        Highlight(false);
        if(!ProductVisual)
        {
            foreach(var renderer in renderers)if(renderer)renderer.enabled=false;
            ProductVisual=new GameObject("加工工件");
            ProductVisual.transform.SetParent(transform,false);
        }
        var model=ProductVisual.GetComponent<FactoryProductGeometry>();
        if(!model)model=ProductVisual.AddComponent<FactoryProductGeometry>();
        model.Build(localBounds,family,stage);
        renderers=ProductVisual.GetComponentsInChildren<Renderer>();
        original=new MaterialPropertyBlock[renderers.Length];
    }

    internal void ShowProduct(GameObject prefab)
    {
        if(ProductVisual || kind!=ItemKind.RawMaterial)return;
        Highlight(false);
        // The blank grows along local +Z. The authored product grows along local -X.
        var visual=Instantiate(prefab,transform,false);
        visual.name="complete";
        var t=visual.transform;
        t.localRotation=Quaternion.FromToRotation(Vector3.left,Vector3.forward);
        t.localPosition=Vector3.zero;
        t.localScale=Vector3.one;
        var filter=visual.GetComponentInChildren<MeshFilter>();
        if(!filter || !filter.sharedMesh){Destroy(visual);return;}
        var bounds=filter.sharedMesh.bounds;
        var center=transform.InverseTransformPoint(filter.transform.TransformPoint(bounds.center));
        t.localPosition=localBounds.center-center+Vector3.forward*(bounds.extents.x-localBounds.extents.z);
        foreach(var renderer in renderers)if(renderer)renderer.enabled=false;
        ProductVisual=visual;
        renderers=visual.GetComponentsInChildren<Renderer>();
        original=new MaterialPropertyBlock[renderers.Length];
    }

    internal bool RefreshLedger()
    {
        var row=Entry;
        if(row==null)return RecordPlacement("scene/"+ItemId,FactorySimulationKernel.LocationState.InPlace);
        return ApplyLedger(row.location,row.state,row.operation,row.carrier,transform.position);
    }

    bool ApplyLedger(string target,FactorySimulationKernel.LocationState state,int step,string carrier,Vector3 p)
    {
        if(!line || line.Simulation==null)return false;
        string type=groundOnly?"Cart":kind==ItemKind.Tray?"Tray":"RawMaterial";
        bool tray=!groundOnly && Kind==ItemKind.Tray;
        var error=line.Simulation.SetLocation(ItemId,type,target,state,step,tray?ItemId+"/"+FixtureModel:"",tray && Cargo?Cargo.ItemId:"",
            true,p.x,p.y,p.z,gameObject.activeInHierarchy,carrier);
        if(error!=null)line.Record("LedgerRejected","Logistics",ItemId,state+" / "+target+" / "+error,false);
        return error==null;
    }

    void FixedUpdate()
    {
        if(!gravityActive || !body || !body.IsSleeping())return;
        body.isKinematic=true;
        gravityActive=false;
        RefreshLedger();
    }

    void Awake()
    {
        if(string.IsNullOrWhiteSpace(itemId))itemId=FactoryObjectIdentity.PathFor(transform);
        body=GetComponent<Rigidbody>();
        renderers=GetComponentsInChildren<Renderer>();
        original=new MaterialPropertyBlock[renderers.Length];
        RefreshCollisionGeometry();
    }

    // Only the initial inventory and explicit replenishments are admitted.
    // A runtime clone must remain visible as an unregistered physical object.
    internal void Register(FactoryProductionLine production,string suppliedId=null)
    {
        if(!enabled || !production || line==production && Entry!=null)return;
        if(!string.IsNullOrEmpty(suppliedId))itemId=suppliedId;
        if(string.IsNullOrWhiteSpace(itemId))itemId=FactoryObjectIdentity.PathFor(transform);
        if(!production.RegisterItem(this))return;
        line=production;
        RefreshLedger();
        if(groundOnly && !GetComponent<FactoryAgv>())
        {
            gameObject.AddComponent<FactoryAgv>().Initialize(this);
            renderers=GetComponentsInChildren<Renderer>();
            original=new MaterialPropertyBlock[renderers.Length];
        }
    }

    internal void RefreshCollisionGeometry()
    {
        CollisionShapes=System.Array.FindAll(GetComponentsInChildren<Collider>(true),shape=>
            shape.enabled && !shape.isTrigger &&
            (shape is BoxCollider || shape is MeshCollider mesh && mesh.convex && mesh.sharedMesh));
        bool first=true;
        // The inactive legacy FBX stays linked for scene overrides, but is not part of the footprint.
        var legacy=kind==ItemKind.Tray && !groundOnly && transform.Find("SingleSlot")?transform.Find("_0261_SA02"):null;
        foreach(var filter in GetComponentsInChildren<MeshFilter>(true))
        {
            if(legacy && filter.transform.IsChildOf(legacy))continue;
            if(!filter.sharedMesh || filter.GetComponentInParent<FactoryCarryable>(true)!=this)continue;
            var bounds=filter.sharedMesh.bounds;
            for(int i=0;i<8;i++)
            {
                var point=bounds.center+Vector3.Scale(bounds.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1));
                point=transform.InverseTransformPoint(filter.transform.TransformPoint(point));
                if(first){localBounds=new Bounds(point,Vector3.zero);first=false;}
                else localBounds.Encapsulate(point);
            }
        }
        // Rotating the source mesh's bounding square overestimates the round plate.
        if(TryGetComponent<FactoryTrayRim>(out var rim) && rim.lands?.Length==4)
        {
            var extents=localBounds.extents;
            var radial=transform.InverseTransformPoint(rim.lands[0].position)-localBounds.center;
            float radius=new Vector2(radial.x,radial.y).magnitude*(.36527f/.348f);
            extents.x=extents.y=radius;
            localBounds.extents=extents;
        }
        if(mountedIn && mountedIn.Owner)mountedIn.Owner.RefreshCollisionGeometry();
    }

    public void Highlight(bool enabled)
    {
        if(renderers==null)return;
        for(int i=0;i<renderers.Length;i++)
        {
            var renderer=renderers[i];
            if(!renderer)continue;
            if(enabled)
            {
                if(original[i]!=null)continue;
                original[i]=new MaterialPropertyBlock();
                renderer.GetPropertyBlock(original[i]);
                var highlight=new MaterialPropertyBlock();
                renderer.GetPropertyBlock(highlight);
                highlight.SetColor("_BaseColor",new Color(.25f,.85f,1f));
                renderer.SetPropertyBlock(highlight);
            }
            else if(original[i]!=null)
            {
                renderer.SetPropertyBlock(original[i]);
                original[i]=null;
            }
        }
    }
}
