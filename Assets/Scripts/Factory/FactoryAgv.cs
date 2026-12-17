using UnityEngine;

// A differential-drive roller-top carrier. The imported root is retained as
// the docking coordinate adapter; the visible chassis uses metres and yaw.
[DefaultExecutionOrder(600)]
public sealed class FactoryAgv : MonoBehaviour
{
    Transform rig;
    readonly System.Collections.Generic.List<Material> materials=new();
    Transform left,right;
    readonly Transform[] casters=new Transform[2];
    readonly float[] casterSpin=new float[2];
    FactoryCarryable owner;
    float ground,yaw;
    Vector3 previous;
    float previousYaw;
    Quaternion rootRotation;
    public float Heading=>yaw;
    public const float Track=1.08f,Radius=.14f;
    public void Face(float degrees)
    {
        float turn=Mathf.DeltaAngle(yaw,degrees);
        transform.rotation=Quaternion.AngleAxis(turn,Vector3.up)*transform.rotation;
        yaw=degrees;rootRotation=transform.rotation;
    }
    public Vector3 Forward=>Quaternion.Euler(0,yaw,0)*Vector3.forward;
    public void Initialize(FactoryCarryable cart)
    {
        owner=cart;
        ground=cart.GetComponentsInChildren<Renderer>()[0].bounds.min.y;
        foreach(var r in cart.GetComponentsInChildren<Renderer>())r.enabled=false;
        foreach(var c in cart.GetComponentsInChildren<Collider>())c.enabled=false;
        rig=new GameObject("AMR 01 / roller carrier").transform;
        rig.SetParent(transform,true);
        rig.localScale=new Vector3(1/transform.lossyScale.x,1/transform.lossyScale.y,1/transform.lossyScale.z);
        var dark=Mat(new Color(.055f,.08f,.11f),.25f);
        var shell=Mat(new Color(.73f,.80f,.84f),.4f);
        var steel=Mat(new Color(.35f,.43f,.49f),.78f);
        var cyan=Mat(new Color(.02f,.80f,.67f),.15f);
        cyan.EnableKeyword("_EMISSION");cyan.SetColor("_EmissionColor",cyan.color);
        var rubber=Mat(new Color(.025f,.03f,.035f),0);
        Box("轮廓缓冲圈",new Vector3(0,.22f,0),new Vector3(1.19f,.13f,.99f),rubber);
        Box("电池与驱动底盘",new Vector3(0,.30f,0),new Vector3(1.13f,.20f,.94f),dark);
        Box("铝制上壳",new Vector3(0,.41f,0),new Vector3(1.10f,.12f,.90f),shell);
        foreach(float side in new[]{-1f,1f})
        {
            Box("状态灯带",new Vector3(side*.56f,.36f,0),new Vector3(.014f,.027f,.70f),cyan);
            Box("电池检修缝",new Vector3(side*.568f,.29f,0),new Vector3(.008f,.05f,.36f),steel);
            for(int i=0;i<6;i++)Box("散热槽",new Vector3(side*.572f,.29f,-.16f+i*.06f),new Vector3(.008f,.052f,.013f),rubber);
            var w=Cylinder("差速驱动轮",new Vector3(side*Track/2,Radius,0),Radius*2,.075f,rubber);
            w.localRotation=Quaternion.Euler(0,0,90);
            Cylinder("驱动轮毂",new Vector3(side*.583f,Radius,0),.16f,.01f,steel).localRotation=w.localRotation;
            var stripe=GameObject.CreatePrimitive(PrimitiveType.Cube);
            stripe.name="轮毂转动标记";stripe.GetComponent<Collider>().enabled=false;
            stripe.transform.SetParent(w,false);
            stripe.transform.localPosition=Vector3.up*(side<0?1.03f:-1.03f);
            stripe.transform.localScale=new Vector3(.65f,.04f,.07f);
            stripe.GetComponent<Renderer>().sharedMaterial=cyan;
            if(side<0)left=w;else right=w;
            Box("辊道支撑",new Vector3(side*.46f,.53f,0),new Vector3(.07f,.18f,.86f),steel);
            Box("导向边框",new Vector3(side*.51f,.595f,0),new Vector3(.04f,.07f,.94f),shell);
        }
        for(int i=0;i<12;i++)
            Cylinder("承载辊筒",new Vector3(0,.615f,-.395f+i*.072f),.052f,.94f,steel).localRotation=Quaternion.Euler(0,0,90);
        foreach(float z in new[]{-.39f,.39f})
        {
            var caster=Cylinder("万向支撑轮",new Vector3(0,.075f,z),.15f,.055f,rubber);
            caster.localRotation=Quaternion.Euler(0,0,90);
            casters[z<0?0:1]=caster;
            Box("避障传感器窗口",new Vector3(0,.27f,z*1.28f),new Vector3(.30f,.055f,.012f),cyan);
        }
        Cylinder("激光雷达底座",new Vector3(.39f,.49f,.31f),.13f,.035f,dark);
        Cylinder("激光雷达",new Vector3(.39f,.525f,.31f),.105f,.04f,cyan);
        Cylinder("雷达顶盖",new Vector3(.39f,.55f,.31f),.115f,.012f,dark);
        var label=new GameObject("设备编号").AddComponent<TextMesh>();
        label.transform.SetParent(rig,false);label.transform.localPosition=new Vector3(0,.418f,.457f);
        label.transform.localRotation=Quaternion.Euler(0,180,0);
        label.text="AMR 01";label.fontSize=64;label.characterSize=.025f;
        label.anchor=TextAnchor.MiddleCenter;label.color=dark.color;
        var collider=rig.gameObject.AddComponent<BoxCollider>();
        collider.center=new Vector3(0,.31f,0);collider.size=new Vector3(1.20f,.62f,1.02f);
        yaw=Mathf.Atan2(cart.LoadSocket.transform.forward.x,cart.LoadSocket.transform.forward.z)*Mathf.Rad2Deg;
        rootRotation=transform.rotation;
        previous=transform.position;previousYaw=yaw;
        Pose();
        owner.RefreshCollisionGeometry();
    }
    Material Mat(Color color,float metal)
    {
        var m=new Material(Shader.Find("Universal Render Pipeline/Lit")){color=color};
        m.SetFloat("_Metallic",metal);m.SetFloat("_Smoothness",.5f);materials.Add(m);return m;
    }
    Transform Box(string name,Vector3 at,Vector3 size,Material mat,PrimitiveType shape=PrimitiveType.Cube)
    {
        var obj=GameObject.CreatePrimitive(shape);obj.name=name;
        obj.GetComponent<Collider>().enabled=false;
        obj.transform.SetParent(rig,false);obj.transform.localPosition=at;obj.transform.localScale=size;
        obj.GetComponent<Renderer>().sharedMaterial=mat;return obj.transform;
    }
    Transform Cylinder(string name,Vector3 at,float diameter,float height,Material mat)
        =>Box(name,at,new Vector3(diameter,height*.5f,diameter),mat,PrimitiveType.Cylinder);
    void Pose()
    {
        rig.position=new Vector3(transform.position.x,ground,transform.position.z);
        rig.rotation=Quaternion.Euler(0,yaw,0);
    }
    void LateUpdate()
    {
        if(!rig)return;
        var deltaRotation=transform.rotation*Quaternion.Inverse(rootRotation);
        yaw+=Mathf.DeltaAngle(0,deltaRotation.eulerAngles.y);
        rootRotation=transform.rotation;
        float distance=Vector3.Dot(transform.position-previous,Forward);
        float turn=Mathf.DeltaAngle(previousYaw,yaw)*Mathf.Deg2Rad;
        left.Rotate(Vector3.up,(distance+turn*Track*.5f)/Radius*Mathf.Rad2Deg,Space.Self);
        right.Rotate(Vector3.up,(distance-turn*Track*.5f)/Radius*Mathf.Rad2Deg,Space.Self);
        for(int i=0;i<casters.Length;i++)
        {
            float lateral=turn*casters[i].localPosition.z;
            if(Mathf.Abs(lateral)+Mathf.Abs(distance)<.000001f)continue;
            float steer=Mathf.Atan2(lateral,distance)*Mathf.Rad2Deg;
            casterSpin[i]+=Mathf.Sqrt(lateral*lateral+distance*distance)/.075f*Mathf.Rad2Deg;
            casters[i].localRotation=Quaternion.Euler(0,steer,90)*Quaternion.Euler(0,casterSpin[i],0);
        }
        previous=transform.position;previousYaw=yaw;Pose();
    }
    void OnDestroy(){foreach(var mat in materials)if(mat)Destroy(mat);}
}
