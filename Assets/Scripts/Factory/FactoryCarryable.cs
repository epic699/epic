using UnityEngine;

// Marks an object that can be manipulated from the first-person view.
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
    string location;
    FactorySimulationKernel.LocationState locationState;
    int operation;
    Renderer[] renderers;
    MaterialPropertyBlock[] original;
    Bounds localBounds;
    Rigidbody body;
    bool gravityActive;
    Collider[] transferColliders;
    bool[] transferColliderStates;
    FactoryItemSocket mountedIn;
    bool inInventory;
    public bool IsLoadSealed { get; private set; }
    public ItemKind Kind => kind;
    public string ItemId=>itemId;
    public string FixtureModel=>fixtureModel;
    public string PalletInterface=>palletInterface;
    public int Operation=>!groundOnly && Kind==ItemKind.Tray && Cargo?Cargo.Operation:operation;
    internal FactoryItemSocket MountedIn=>mountedIn;
    public FactoryItemSocket LoadSocket => loadSocket;
    public Bounds LocalBounds => localBounds;
    public BoxCollider[] CollisionBoxes { get; private set; }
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
        && (!mountedIn || !mountedIn.Owner || mountedIn.Owner.CanReleaseLoad(this));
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

    public void SetHeld(bool held)
    {
        if(IsTransferLocked)return;
        if(held && !inInventory && !CanPickUp)return;
        if(held)Unmount();
        inInventory=false;
        IsHeld=held;
        if(!body)body=GetComponent<Rigidbody>();
        if(held)
        {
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
        RecordPlacement(null,FactorySimulationKernel.LocationState.Unknown);
    }

    internal void StoreInInventory()
    {
        IsHeld=false;
        inInventory=true;
        Highlight(false);
        gameObject.SetActive(false);
    }

    public void SetTransferLocked(bool locked)
    {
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
        Unmount();
        SetTransferLocked(true);
        RecordPlacement(location,FactorySimulationKernel.LocationState.InTransit);
        transferColliders=GetComponentsInChildren<Collider>();
        transferColliderStates=new bool[transferColliders.Length];
        for(int i=0;i<transferColliders.Length;i++)
        {
            transferColliderStates[i]=transferColliders[i].enabled;
            transferColliders[i].enabled=false;
        }
    }

    void Unmount()
    {
        if(!mountedIn)return;
        var previous=mountedIn;
        transform.SetParent(null,true);
        mountedIn=null;
        previous.Remove(this);
    }

    internal void Mount(FactoryItemSocket socket,Pose pose)
    {
        Unmount();
        SetTransferLocked(true);
        transform.SetParent(socket.transform,true);
        transform.SetPositionAndRotation(pose.position,pose.rotation);
        mountedIn=socket;
        FinishTransfer();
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
    internal void ClearSealAfterUnload() => IsLoadSealed=false;
    internal string CheckOrderClamp(FactoryCarryable material) => material.IsFinishedPart?"成品不能重新装夹":line?.CheckOrderClamp(this,material);
    internal void OrderClamped(FactoryCarryable material) => line?.OrderClamped(this,material);
    internal void OrderUnclamped(FactoryCarryable material) => line?.OrderUnclamped(material);

    internal bool RecordPlacement(string target,FactorySimulationKernel.LocationState state)
    {
        if(!ApplyLedger(target,state,operation))return false;
        location=target;
        locationState=state;
        return true;
    }

    internal bool AdvanceOperation()
    {
        if(!groundOnly && Kind==ItemKind.Tray && Cargo)
        {
            if(!Cargo.AdvanceOperation())return false;
            line?.OrderProcessed(Cargo);
            return true;
        }
        if(!ApplyLedger(location,locationState,operation+1))return false;
        operation++;
        return true;
    }

    public GameObject ProductVisual {get;private set;}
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

    internal void RefreshLedger() => ApplyLedger(location,locationState,operation);

    bool ApplyLedger(string target,FactorySimulationKernel.LocationState state,int step)
    {
        if(!line || line.Simulation==null)return true;
        string type=groundOnly?"Cart":Kind.ToString();
        bool tray=!groundOnly && Kind==ItemKind.Tray;
        var p=transform.position;
        var error=line.Simulation.SetLocation(ItemId,type,target,state,step,tray?ItemId+"/"+FixtureModel:"",tray && Cargo?Cargo.ItemId:"",
            true,p.x,p.y,p.z,gameObject.activeInHierarchy);
        if(error!=null)line.Record("LedgerRejected","Logistics",ItemId,error,false);
        return error==null;
    }

    void FixedUpdate()
    {
        if(!gravityActive || !body || !body.IsSleeping())return;
        body.isKinematic=true;
        gravityActive=false;
    }

    void Awake()
    {
        if(string.IsNullOrWhiteSpace(itemId))itemId=FactoryObjectIdentity.PathFor(transform);
        body=GetComponent<Rigidbody>();
        renderers=GetComponentsInChildren<Renderer>();
        original=new MaterialPropertyBlock[renderers.Length];
        RefreshCollisionGeometry();
    }

    void Start()
    {
        if(!isActiveAndEnabled)return;
        line=FindAnyObjectByType<FactoryProductionLine>();
        if(location==null)RecordPlacement("scene/"+ItemId,FactorySimulationKernel.LocationState.InPlace);
        else RefreshLedger();
    }

    internal void RefreshCollisionGeometry()
    {
        CollisionBoxes=System.Array.FindAll(GetComponentsInChildren<BoxCollider>(true),box=>box.enabled && !box.isTrigger);
        bool first=true;
        foreach(var filter in GetComponentsInChildren<MeshFilter>(true))
        {
            if(!filter.sharedMesh || filter.GetComponentInParent<FactoryCarryable>()!=this)continue;
            var bounds=filter.sharedMesh.bounds;
            for(int i=0;i<8;i++)
            {
                var point=bounds.center+Vector3.Scale(bounds.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1));
                point=transform.InverseTransformPoint(filter.transform.TransformPoint(point));
                if(first){localBounds=new Bounds(point,Vector3.zero);first=false;}
                else localBounds.Encapsulate(point);
            }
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
