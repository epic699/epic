using UnityEngine;

// Layout of the two existing KBK runways in FactoryLayout, in metres.
// The two slides share one carriage. Only one can be down at a time.
internal sealed class FactoryLoadingHoist
{
    public readonly Transform Spreader, Magnet;
    readonly Transform bridge,carriage,trayRam,partRam,arm;
    readonly Material steel,paint,trim;
    const float Reach=.71f, Pitch=.5f, RamTop=3.42f;
    public const float Park=2.12f;

    public FactoryLoadingHoist(Transform parent)
    {
        steel=Finish(new Color(.17f,.22f,.26f));
        paint=Finish(new Color(.97f,.54f,.08f));
        trim=Finish(new Color(.64f,.72f,.76f));
        bridge=Node("KBK 自动移载梁",parent);
        Box(bridge,"走行梁",new Vector3(0,3.78f,-9.1f),new Vector3(.15f,.2f,5.05f),steel);
        foreach(float z in new[]{-10.70f,-7.11f})
            Box(bridge,"端车",new Vector3(0,3.958f,z),new Vector3(.35f,.156f,.16f),paint);
        carriage=Node("双滑台",bridge);
        Box(carriage,"行走小车",Vector3.up*3.59f,new Vector3(.34f,.18f,.87f),paint);
        foreach(float z in new[]{-Pitch/2,Pitch/2})
            Box(carriage,"导套",new Vector3(0,3.46f,z),new Vector3(.16f,.08f,.16f),steel);
        trayRam=Box(carriage,"托盘升降轴",Vector3.zero,Vector3.one,trim);
        partRam=Box(carriage,"工件升降轴",Vector3.zero,Vector3.one,trim);
        Spreader=Node("KBK 四点吊具",carriage);
        Magnet=Node("KBK 工件吸头",carriage);
        arm=Box(carriage,"侧取臂",Vector3.zero,new Vector3(Reach+.05f,.045f,.045f),paint);
        Box(Magnet,"工件吸盘",Vector3.up*.013f,new Vector3(.05f,.026f,.05f),steel);
        for(int i=0;i<4;i++)
        {
            var leg=Node("吊臂",Spreader);
            leg.localRotation=Quaternion.Euler(0,90*i,0);
            Box(leg,"横担",new Vector3(0,.256f,.184f),new Vector3(.048f,.054f,.368f),paint);
            Box(leg,"吊杆",new Vector3(0,.127f,.348f),new Vector3(.032f,.204f,.032f),trim);
            Box(leg,"磁极",new Vector3(0,.0125f,.348f),new Vector3(.035f,.025f,.031f),steel);
        }
        Spreader.position=new Vector3(.75f,Park,-7.6f);
        Magnet.position=Spreader.position-Vector3.right*Reach-Vector3.forward*Pitch;
        Follow(Spreader);
    }

    static Material Finish(Color color)=>new Material(Shader.Find("Universal Render Pipeline/Lit")){color=color};
    public void Dispose()
    {
        Object.Destroy(steel);
        Object.Destroy(paint);
        Object.Destroy(trim);
    }

    static Transform Node(string name,Transform parent)
    {
        var t=new GameObject(name).transform;
        t.SetParent(parent,false);
        return t;
    }
    static Transform Box(Transform parent,string name,Vector3 at,Vector3 size,Material mat)
    {
        var obj=GameObject.CreatePrimitive(PrimitiveType.Cube);
        obj.name=name;
        obj.GetComponent<Collider>().enabled=false;
        obj.GetComponent<Renderer>().sharedMaterial=mat;
        obj.transform.SetParent(parent,false);
        obj.transform.localPosition=at;
        obj.transform.localScale=size;
        return obj.transform;
    }

    public void Follow(Transform head)
    {
        // Moving the bridge must not translate the driven head twice.
        var p=head.position;
        bool tray=head==Spreader;
        bridge.position=Vector3.right*(p.x+(tray?0:Reach));
        carriage.localPosition=Vector3.forward*(p.z+(tray?-Pitch:Pitch)*.5f);
        Spreader.localPosition=new Vector3(0,tray?p.y:Park,Pitch*.5f);
        Magnet.localPosition=new Vector3(-Reach,tray?Park:p.y,-Pitch*.5f);
        arm.localPosition=Magnet.localPosition+new Vector3(Reach*.5f,.0485f,0);
        Extend(trayRam,Spreader.localPosition+Vector3.up*.283f);
        Extend(partRam,new Vector3(0,Magnet.localPosition.y+.071f,-Pitch*.5f));
    }

    static void Extend(Transform ram,Vector3 end)
    {
        float length=RamTop-end.y;
        ram.localPosition=end+Vector3.up*(length*.5f);
        ram.localScale=new Vector3(.085f,length,.085f);
    }
}
