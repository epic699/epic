using UnityEngine;

// The operator stays outside the equipment envelope. Cargo still uses the docking slots.
public sealed class FactoryRestrictedZone : MonoBehaviour
{
    [SerializeField] Vector3 size=new Vector3(4,3,8);

    public float WalkingFraction(Vector3 origin,Vector3 displacement)
    {
        var point=transform.InverseTransformPoint(origin);
        var delta=transform.InverseTransformVector(displacement);
        var half=size*.5f;
        if(Mathf.Abs(point.x)<half.x && Mathf.Abs(point.z)<half.z)return 1f;
        float enter=0f,exit=1f;
        if(!Clip(point.x,delta.x,half.x,ref enter,ref exit) || !Clip(point.z,delta.z,half.z,ref enter,ref exit))return 1f;
        return Mathf.Max(0f,enter-.005f/Mathf.Max(.005f,new Vector2(displacement.x,displacement.z).magnitude));
    }

    // Keep travel along the contacted face. Only limit motion into the equipment.
    public Vector3 Slide(Vector3 origin,Vector3 displacement)
    {
        float fraction=WalkingFraction(origin,displacement);
        if(fraction>=1)return displacement;
        var point=transform.InverseTransformPoint(origin);
        var delta=transform.InverseTransformVector(displacement);
        var half=size*.5f;
        bool outsideX=Mathf.Abs(point.x)>=half.x;
        bool outsideZ=Mathf.Abs(point.z)>=half.z;
        if((outsideX && point.x*delta.x>=0) || (outsideZ && point.z*delta.z>=0))return displacement;
        // At a corner the later slab entry determines the contact face.
        if(outsideX && (!outsideZ ||
            (Mathf.Abs(point.x)-half.x)*Mathf.Abs(delta.z)>=(Mathf.Abs(point.z)-half.z)*Mathf.Abs(delta.x)))
            delta.x*=fraction;
        else delta.z*=fraction;
        return transform.TransformVector(delta);
    }

    static bool Clip(float point,float delta,float half,ref float enter,ref float exit)
    {
        if(Mathf.Abs(delta)<.00001f)return Mathf.Abs(point)<=half;
        float a=(-half-point)/delta,b=(half-point)/delta;
        enter=Mathf.Max(enter,Mathf.Min(a,b));
        exit=Mathf.Min(exit,Mathf.Max(a,b));
        return enter<=exit;
    }

    void OnDrawGizmosSelected()
    {
        var original=Gizmos.matrix;
        Gizmos.matrix=transform.localToWorldMatrix;
        Gizmos.color=new Color(1f,.46f,.24f,.85f);
        Gizmos.DrawWireCube(Vector3.zero,size);
        Gizmos.matrix=original;
    }
}
