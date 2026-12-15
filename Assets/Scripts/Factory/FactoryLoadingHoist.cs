using UnityEngine;

// Layout of the two existing KBK runways in FactoryLayout, in metres.
// The two slides share one carriage. Only one can be down at a time.
internal sealed class FactoryLoadingHoist
{
    public readonly Transform Spreader, Magnet;
    readonly Transform bridge,carriage,trayRam,partRam,arm;
    readonly Material steel,paint,trim,light,tip;
    Color signal;
    const float Reach=.71f, Pitch=.5f, RamTop=3.42f;
    public const float Park=2.12f;

    public FactoryLoadingHoist(Transform parent)
    {
        steel=Finish(new Color(.13f,.18f,.24f),.47f);
        paint=Finish(new Color(1f,.64f,.065f),.15f);
        trim=Finish(new Color(.73f,.81f,.86f),.66f);
        light=Finish(Color.white,0);
        light.EnableKeyword("_EMISSION");
        tip=new Material(light);
        Signal(false,false,false);
        bridge=Node("KBK 自动移载梁",parent);
        Box(bridge,"走行梁",new Vector3(0,3.78f,-9.1f),new Vector3(.15f,.2f,5.05f),steel);
        foreach(float z in new[]{-10.70f,-7.11f})
            Box(bridge,"端车",new Vector3(0,3.958f,z),new Vector3(.35f,.156f,.16f),paint);
        carriage=Node("双滑台",bridge);
        Box(carriage,"行走小车",Vector3.up*3.59f,new Vector3(.34f,.18f,.87f),paint);
        foreach(float z in new[]{-Pitch/2,Pitch/2})
            Box(carriage,"导套",new Vector3(0,3.46f,z),new Vector3(.16f,.08f,.16f),steel);
        foreach(float z in new[]{-Pitch/2,Pitch/2})
        {
            Round(carriage,"升降机壳",new Vector3(0,3.22f,z),.155f,.4f,steel);
            Round(carriage,"检修圈",new Vector3(0,3.06f,z),.16f,.043f,paint);
        }
        trayRam=Box(carriage,"托盘升降轴",Vector3.zero,Vector3.one,trim);
        partRam=Box(carriage,"工件升降轴",Vector3.zero,Vector3.one,trim);
        Spreader=Node("KBK 四点吊具",carriage);
        Magnet=Node("KBK 工件吸头",carriage);
        arm=Box(carriage,"侧取臂",Vector3.zero,new Vector3(Reach+.05f,.045f,.045f),paint);
        Round(Magnet,"工件吸盘",Vector3.up*.008f,.047f,.016f,steel);
        Round(Magnet,"通电指示",Vector3.up*.019f,.052f,.006f,tip);
        Round(Magnet,"吸头法兰",Vector3.up*.024f,.058f,.004f,trim);
        Box(arm,"加强条",Vector3.up*.53f,new Vector3(.88f,.10f,.52f),steel);
        // Concentric drive, isolation rings and four guided magnetic feet.
        Round(Spreader,"回转座",Vector3.up*.258f,.188f,.074f,steel);
        Round(Spreader,"护环",Vector3.up*.303f,.163f,.016f,paint);
        Round(Spreader,"法兰",Vector3.up*.32f,.142f,.018f,trim);
        Round(Spreader,"励磁灯",Vector3.up*.216f,.155f,.01f,light);
        Round(Spreader,"底盖",Vector3.up*.203f,.128f,.016f,steel);
        for(int i=0;i<4;i++)
        {
            var leg=Node("吊臂",Spreader);
            leg.localRotation=Quaternion.Euler(0,90*i,0);
            Box(leg,"承力梁",new Vector3(0,.254f,.211f),new Vector3(.066f,.054f,.264f),steel);
            Box(leg,"护板",new Vector3(0,.286f,.208f),new Vector3(.078f,.014f,.268f),paint);
            Box(leg,"加强筋",new Vector3(0,.305f,.178f),new Vector3(.017f,.024f,.186f),trim)
                .localRotation=Quaternion.Euler(10,0,0);
            foreach(float side in new[]{-1f,1f})
            {
                Box(leg,"侧板",new Vector3(side*.034f,.258f,.215f),new Vector3(.005f,.026f,.194f),paint);
                for(int j=0;j<3;j++)
                    Box(leg,"警示条",new Vector3(side*.037f,.258f,.247f+j*.021f),new Vector3(.002f,.028f,.01f),steel)
                        .localRotation=Quaternion.Euler(-26,0,0);
                Round(leg,"锁紧螺栓",new Vector3(.023f*side,.297f,.116f),.012f,.008f,steel);
            }
            Round(leg,"导向座",new Vector3(0,.255f,.348f),.091f,.082f,paint);
            Round(leg,"端盖",new Vector3(0,.3f,.348f),.075f,.012f,steel);
            Round(leg,"检修盖",new Vector3(0,.31f,.348f),.043f,.009f,trim);
            Round(leg,"滑套",new Vector3(0,.18f,.348f),.061f,.068f,steel);
            Round(leg,"密封环",new Vector3(0,.148f,.348f),.065f,.01f,trim);
            Round(leg,"导柱",new Vector3(0,.108f,.348f),.031f,.083f,trim);
            Round(leg,"磁极座",new Vector3(0,.055f,.348f),.058f,.037f,steel);
            Round(leg,"吸合指示",new Vector3(0,.064f,.348f),.06f,.007f,light);
            Round(leg,"缓冲套",new Vector3(0,.027f,.348f),.049f,.019f,paint);
            Box(leg,"磁极",new Vector3(0,.009f,.348f),new Vector3(.035f,.018f,.031f),steel);
        }
        Spreader.position=new Vector3(.75f,Park,-7.6f);
        Magnet.position=Spreader.position-Vector3.right*Reach-Vector3.forward*Pitch;
        Follow(Spreader);
    }

    static Material Finish(Color color,float metal)
    {
        var mat=new Material(Shader.Find("Universal Render Pipeline/Lit")){color=color};
        mat.SetFloat("_Metallic",metal);
        mat.SetFloat("_Smoothness",.48f);
        return mat;
    }

    public void Signal(bool pallet,bool on,bool blocked)
    {
        var color=blocked?new Color(1,.11f,.04f):on?new Color(.02f,.9f,.65f):new Color(.13f,.24f,.28f);
        if(signal==color)return;
        signal=color;
        foreach(var mat in new[]{light,tip})
        {
            bool powered=on && (mat==light)==pallet;
            mat.color=powered?color:steel.color;
            mat.SetColor("_EmissionColor",powered?color*1.45f:Color.black);
        }
    }

    public void Dispose()
    {
        Object.Destroy(steel);
        Object.Destroy(paint);
        Object.Destroy(trim);
        Object.Destroy(light);
        Object.Destroy(tip);
    }

    static Transform Node(string name,Transform parent)
    {
        var t=new GameObject(name).transform;
        t.SetParent(parent,false);
        return t;
    }
    static Transform Round(Transform parent,string name,Vector3 at,float diameter,float height,Material mat)
        =>Box(parent,name,at,new Vector3(diameter,height*.5f,diameter),mat,PrimitiveType.Cylinder);

    static Transform Box(Transform parent,string name,Vector3 at,Vector3 size,Material mat,PrimitiveType shape=PrimitiveType.Cube)
    {
        var obj=GameObject.CreatePrimitive(shape);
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
        Extend(trayRam,Spreader.localPosition+Vector3.up*.329f);
        Extend(partRam,new Vector3(0,Magnet.localPosition.y+.071f,-Pitch*.5f));
    }

    static void Extend(Transform ram,Vector3 end)
    {
        float length=RamTop-end.y;
        ram.localPosition=end+Vector3.up*(length*.5f);
        ram.localScale=new Vector3(.085f,length,.085f);
    }
}
