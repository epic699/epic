using UnityEngine;

// A support surface whose origin is the center of the item footprint.
public sealed class FactoryItemSocket : MonoBehaviour
{
    [SerializeField] FactoryCarryable.ItemKind accepts;
    [SerializeField] string slotId;
    [SerializeField,Min(.001f)] float positionTolerance=.015f;
    [SerializeField,Min(.1f)] float angleTolerance=3f;
    [SerializeField] bool autoAlign=true;
    [SerializeField] bool canRecoverHere=true;
    [SerializeField] bool authoredItemOrigin;
    string generatedId;

    public FactoryCarryable Occupant { get; private set; }
    // Stowing a tray hides its GameObject but does not detach the clamped part.
    public FactoryCarryable Owner => GetComponentInParent<FactoryCarryable>(true);
    public bool IsFixtureBench=>GetComponentInParent<FactoryFixtureBench>()!=null;
    public bool CanRecoverHere=>canRecoverHere;
    public float PositionTolerance=>positionTolerance;
    public float AngleTolerance=>angleTolerance;
    public bool AutoAlign=>autoAlign;
    // A rotated load cannot be represented by a child TRS under non-uniform
    // scale or shear. In that case the socket supplies a world pose only.
    internal bool CanParentRigidLoad
    {
        get
        {
            var matrix=transform.localToWorldMatrix;
            Vector3 x=matrix.GetColumn(0),y=matrix.GetColumn(1),z=matrix.GetColumn(2);
            float scale=x.sqrMagnitude,tolerance=scale*.00001f;
            return scale>0 && Mathf.Abs(scale-y.sqrMagnitude)<tolerance && Mathf.Abs(scale-z.sqrMagnitude)<tolerance
                && Mathf.Abs(Vector3.Dot(x,y))<tolerance && Mathf.Abs(Vector3.Dot(x,z))<tolerance
                && Mathf.Abs(Vector3.Dot(y,z))<tolerance && Vector3.Dot(Vector3.Cross(x,y),z)>0;
        }
    }
    public string SlotId => !string.IsNullOrWhiteSpace(slotId)?slotId:(generatedId??=FactoryObjectIdentity.PathFor(transform));

    void Awake() => generatedId=FactoryObjectIdentity.PathFor(transform);

    public bool IsOutput {get;private set;}
    internal void ConfigureOutput(int id)
    {
        accepts=FactoryCarryable.ItemKind.RawMaterial;
        slotId=$"FG-{id:00}";
        IsOutput=true;
        canRecoverHere=false;
    }
    public bool Accepts(FactoryCarryable item) => item && !item.groundOnly && item.Kind==accepts && (!IsOutput || item.IsFinishedPart);

    public bool CanReceive(FactoryCarryable item)
    {
        var owner=Owner;
        return isActiveAndEnabled && Accepts(item) && !Occupant && (!owner || !owner.IsLoadSealed)
            && !transform.IsChildOf(item.transform);
    }

    public Pose Placement(FactoryCarryable item) => authoredItemOrigin?new Pose(transform.position,transform.rotation):Placement(item,transform.position,transform.rotation);

    public static Pose Placement(FactoryCarryable item,Vector3 surface,Quaternion orientation)
    {
        var rotation=orientation*Quaternion.Inverse(Quaternion.LookRotation(item.frontLocal,item.upLocal));
        var up=orientation*Vector3.up;
        var scale=item.transform.lossyScale;
        var bounds=item.LocalBounds;
        var half=Vector3.Scale(bounds.extents,new Vector3(Mathf.Abs(scale.x),Mathf.Abs(scale.y),Mathf.Abs(scale.z)));
        var localUp=Quaternion.Inverse(rotation)*up;
        float height=Mathf.Abs(localUp.x)*half.x+Mathf.Abs(localUp.y)*half.y+Mathf.Abs(localUp.z)*half.z;
        var offset=rotation*Vector3.Scale(bounds.center,scale);
        return new Pose(surface+up*height-offset,rotation);
    }

    public bool TryMount(FactoryCarryable item,double? handlingStart=null)
    {
        if(!CanReceive(item) || (!item.IsHeld && !item.IsTransferLocked))return false;
        var owner=Owner;
        bool clamp=owner && item.Kind==FactoryCarryable.ItemKind.RawMaterial;
        if(clamp && owner.CheckOrderClamp(item)!=null)return false;
        var pose=Placement(item);
        if(!autoAlign && AlignmentError(item,pose)!=null)return false;
        if(!item.RecordPlacement(SlotId,FactorySimulationKernel.LocationState.InPlace,owner,pose.position))return false;
        item.Mount(this,pose,handlingStart);
        Occupant=item;
        if(owner)owner.RefreshCollisionGeometry();
        if(owner)owner.RefreshLedger();
        if(clamp)owner.OrderClamped(item);
        Physics.SyncTransforms();
        return true;
    }

    internal void Remove(FactoryCarryable item)
    {
        if(Occupant!=item)return;
        Occupant=null;
        if(Owner)Owner.RefreshCollisionGeometry();
        if(Owner && IsSealedWorkpieceRemoval(item))Owner.ClearSealAfterUnload();
        if(Owner)Owner.RefreshLedger();
        if(Owner && item.Kind==FactoryCarryable.ItemKind.RawMaterial)Owner.OrderUnclamped(item);
    }

    bool IsSealedWorkpieceRemoval(FactoryCarryable item)
        => item.Kind==FactoryCarryable.ItemKind.RawMaterial && item.Operation>0 && Owner.MountedIn && Owner.MountedIn.IsFixtureBench;

    public string AlignmentError(FactoryCarryable item) => AlignmentError(item,Placement(item));

    internal string Readback(FactoryCarryable item,FactoryProductionLine line)
    {
        if(!item || !item.isActiveAndEnabled || !isActiveAndEnabled)return "物品或槽位不可用";
        if(Occupant!=item || item.MountedIn!=this || item.IsHeld)return "实际挂接与目标槽位不一致";
        if(line.Simulation.ExpectedAt(SlotId)!=item.ItemId)return "目标槽位登记与回读不一致";
        return AlignmentError(item);
    }

    string AlignmentError(FactoryCarryable item,Pose pose)
    {
        float distance=Vector3.Distance(item.transform.position,pose.position);
        float angle=Quaternion.Angle(item.transform.rotation,pose.rotation);
        return distance<=positionTolerance && angle<=angleTolerance?null:$"落位偏差 {distance:F3} 米 / {angle:F1} 度";
    }
}

// Shared by the warehouse and both work areas. Only touch renderers when the state changes.
internal sealed class FactoryPlacementPreview
{
    public enum State { Hidden, Approach, Ready, Blocked }
    GameObject current;
    State state;
    readonly MaterialPropertyBlock tint=new MaterialPropertyBlock();

    public void Show(GameObject model,State next,FactoryCarryable tray=null)
    {
        // Keep the authored dock pose and hologram material. Copy only the visible tooling.
        if(model && tray && !tray.groundOnly && next!=State.Hidden && !model.transform.Find("SingleSlot"))
        {
            var old=model.transform.Find("_0261_SA02");
            var source=tray.transform.Find("SingleSlot");
            var surface=old?old.GetComponentInChildren<MeshRenderer>(true):null;
            if(source && surface)
            {
                var view=Object.Instantiate(source,model.transform,false);
                view.name=source.name;
                foreach(var r in view.GetComponentsInChildren<MeshRenderer>())r.sharedMaterial=surface.sharedMaterial;
                old.gameObject.SetActive(false);
            }
        }
        if(current==model && state==next && (!model || model.activeSelf==(next!=State.Hidden)))return;
        if(current && current!=model)current.SetActive(false);
        current=model;
        state=next;
        if(!model)return;
        model.SetActive(next!=State.Hidden);
        if(next==State.Hidden)return;
        var color=next==State.Ready?new Color(.04f,1f,.32f,.27f):
            next==State.Approach?new Color(1f,.68f,.04f,.28f):new Color(1f,.12f,.06f,.28f);
        tint.SetColor("_BaseColor",color);
        tint.SetColor("_Color",color);
        foreach(var renderer in model.GetComponentsInChildren<Renderer>(true))renderer.SetPropertyBlock(tint);
    }
}

internal static class FactoryObjectIdentity
{
    public static string SlotFor(Transform anchor)
    {
        var socket=anchor.GetComponent<FactoryItemSocket>();
        return socket?socket.SlotId:PathFor(anchor);
    }

    public static string PathFor(Transform item)
    {
        string path="";
        for(var node=item;node;node=node.parent)path="/"+node.name+"["+node.GetSiblingIndex()+"]"+path;
        return item.gameObject.scene.name+path;
    }
}
