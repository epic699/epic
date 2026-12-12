using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Architectural scenery surrounds the existing production equipment.
public class FactoryHallEnvironment : MonoBehaviour
{
    readonly List<Material> materials=new List<Material>();
    readonly List<Renderer> cutaway=new List<Renderer>();
    readonly List<Renderer> perimeter=new List<Renderer>();
    Vector3 hallCenter;
    float halfWidth,halfLength;
    FirstPersonWalker walker;
    Font font;
    Transform architecture;
    float ground;
    [SerializeField] bool baked;
    [SerializeField] Vector3 bakedCenter;
    [SerializeField] Vector2 bakedHalfSize;
    [SerializeField] Renderer[] bakedCutaway;
    [SerializeField] Renderer[] bakedPerimeter;
    Material Material(Color color,float smoothness=.3f)
    {
        var material=new Material(Shader.Find("Universal Render Pipeline/Lit"));
        material.color=color;material.SetFloat("_Smoothness",smoothness);materials.Add(material);return material;
    }
    Transform Piece(string name,Vector3 position,Vector3 size,Material material,bool solid=false,bool hideAbove=false)
    {
        var item=GameObject.CreatePrimitive(PrimitiveType.Cube);item.name=name;
        item.transform.SetParent(architecture,true);item.transform.position=position;item.transform.localScale=size;
        if(!solid)
        {
            var collider=item.GetComponent<Collider>();
            if(Application.isPlaying)Destroy(collider);
            else DestroyImmediate(collider);
        }
        var renderer=item.GetComponent<MeshRenderer>();renderer.sharedMaterial=material;
        if(hideAbove)cutaway.Add(renderer);
        if(Mathf.Abs(position.x-hallCenter.x)>halfWidth-.7f || Mathf.Abs(position.z-hallCenter.z)>halfLength-.7f)perimeter.Add(renderer);
        if(size.y<.02f)renderer.shadowCastingMode=ShadowCastingMode.Off;
        return item.transform;
    }
    void Sign(string text,Vector3 position,float yaw,float width,Material backing)
    {
        var panel=Piece(text+" sign",position,new Vector3(width,.9f,.045f),backing);
        panel.rotation=Quaternion.Euler(0,yaw,0);
        var label=new GameObject(text);label.transform.SetParent(panel,false);
        label.transform.localPosition=new Vector3(0,0,-.55f);
        // Keep text in world units despite the panel's non-uniform scale.
        label.transform.SetParent(architecture,true);label.transform.localScale=Vector3.one;
        var mesh=label.AddComponent<TextMesh>();mesh.font=font;mesh.fontSize=48;mesh.characterSize=.12f;
        mesh.anchor=TextAnchor.MiddleCenter;mesh.alignment=TextAlignment.Center;mesh.text=text;mesh.color=new Color(.87f,.96f,1);
        var textRenderer=label.GetComponent<MeshRenderer>();textRenderer.sharedMaterial=font.material;
        perimeter.Add(textRenderer);
    }
    void Start()
    {
        if(baked)
        {
            hallCenter=transform.TransformPoint(bakedCenter);
            halfWidth=bakedHalfSize.x;
            halfLength=bakedHalfSize.y;
            cutaway.AddRange(bakedCutaway);
            perimeter.AddRange(bakedPerimeter);
            walker=FindFirstObjectByType<FirstPersonWalker>();
            return;
        }
        BuildArchitecture();
    }
    void BuildArchitecture()
    {
        var floor=GameObject.Find("厂房地面").GetComponent<Renderer>().bounds;
        ground=floor.max.y;
        float left=floor.min.x+1,right=floor.max.x-1,front=floor.min.z+1,back=floor.max.z-1;
        float width=right-left,length=back-front,height=10;
        hallCenter=new Vector3((left+right)*.5f,ground,(front+back)*.5f);halfWidth=width*.5f;halfLength=length*.5f;
        architecture=new GameObject("Factory hall architecture").transform;architecture.SetParent(transform,false);
        walker=FindFirstObjectByType<FirstPersonWalker>();
        font=Application.isPlaying?Font.CreateDynamicFontFromOSFont("Microsoft YaHei",48):Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        var steel=Material(new Color(.13f,.17f,.20f),.5f);
        var wall=Material(new Color(.71f,.77f,.79f));
        wall.shader=Resources.Load<Shader>("FactoryAppearance/SubtleFloor");
        wall.mainTexture=Resources.Load<Texture2D>("FactoryAppearance/FactoryWall");wall.mainTextureScale=new Vector2(width/3,2);
        var skirt=Material(new Color(.19f,.23f,.26f));
        var window=Material(new Color(.58f,.68f,.72f),.65f);
        window.EnableKeyword("_EMISSION");window.SetColor("_EmissionColor",new Color(.10f,.17f,.20f));
        var light=Material(new Color(.92f,.97f,1));light.EnableKeyword("_EMISSION");light.SetColor("_EmissionColor",Color.white*2);
        var cyan=Material(new Color(.05f,.48f,.58f));var yellow=Material(new Color(.80f,.64f,.30f));
        var walkway=Material(new Color(.18f,.31f,.32f));var white=Material(new Color(.80f,.88f,.90f));
        var roof=Material(new Color(.73f,.78f,.82f));
        Piece("Rear factory wall",new Vector3(0,height*.5f+ground,back),new Vector3(width,height,.20f),wall,true);
        Piece("Rear wall plinth",new Vector3(0,ground+.65f,back-.12f),new Vector3(width,1.3f,.06f),skirt);
        for(int side=0;side<2;side++)
        {
            float x=side==0?left:right;
            Piece("Side factory wall",new Vector3(x,ground+height*.5f,(front+back)*.5f),new Vector3(.2f,height,length),wall,true,side==0);
            Piece("Side wall plinth",new Vector3(x+(side==0?.12f:-.12f),ground+.65f,(front+back)*.5f),new Vector3(.06f,1.3f,length),skirt,false,side==0);
            for(float z=front+3;z<back-2;z+=6)
            {
                Piece("Structural column",new Vector3(x+(side==0?.22f:-.22f),ground+height*.5f,z),new Vector3(.3f,height,.32f),steel,true,side==0);
                Piece("Column base",new Vector3(x+(side==0?.22f:-.22f),ground+.12f,z),new Vector3(.6f,.24f,.65f),skirt,false,side==0);
                Piece("High daylight window",new Vector3(x+(side==0?.13f:-.13f),ground+7,z),new Vector3(.055f,2,4.9f),window,false,side==0);
                Piece("Window sill",new Vector3(x+(side==0?.15f:-.15f),ground+5.95f,z),new Vector3(.12f,.1f,5.1f),steel,false,side==0);
                for(int pane=-1;pane<=1;pane++)Piece("Window mullion",new Vector3(x+(side==0?.17f:-.17f),ground+7,z+pane*1.63f),new Vector3(.08f,2.05f,.045f),steel,false,side==0);
                Piece("Window transom",new Vector3(x+(side==0?.17f:-.17f),ground+7,z),new Vector3(.08f,.045f,4.95f),steel,false,side==0);
            }
        }
        // Entrance opening aligns with the player's approach lane.
        Piece("Front left wall",new Vector3((left-10)*.5f,ground+height*.5f,front),new Vector3(-10-left,height,.2f),wall,true,true);
        Piece("Front right wall",new Vector3((right-2)*.5f,ground+height*.5f,front),new Vector3(right+2,height,.2f),wall,true,true);
        Piece("Entrance header",new Vector3(-6,ground+7.5f,front),new Vector3(8,5,.2f),wall,true,true);
        Piece("Entrance cyan lintel",new Vector3(-6,ground+5.1f,front+.16f),new Vector3(8.2f,.16f,.12f),cyan,false,true);
        for(float z=front+3;z<back-2;z+=6)
        {
            Piece("Roof crossbeam",new Vector3(0,ground+height-.3f,z),new Vector3(width,.35f,.24f),steel,false,true);
            Piece("Roof panel",new Vector3(0,ground+height+.05f,z),new Vector3(width,.12f,5.8f),roof,false,true);
            for(int side=-1;side<=1;side+=2)
            {
                var fixture=Piece("LED suspended light",new Vector3(side*8,ground+8.4f,z),new Vector3(.32f,.12f,3.5f),steel,false,true);
                Piece("LED diffuser",fixture.position-Vector3.up*.07f,new Vector3(.27f,.025f,3.3f),light,false,true);
                if(z>front+4 && z<back-4)
                {
                    var lamp=new GameObject("Soft ceiling illumination");lamp.transform.SetParent(architecture,true);lamp.transform.position=fixture.position-Vector3.up*.2f;
                    var source=lamp.AddComponent<Light>();source.type=LightType.Point;source.range=14;source.intensity=2.2f;source.color=new Color(.82f,.91f,1);source.shadows=LightShadows.None;
                }
            }
        }
        // Painted guidance has no collision geometry and stays outside the cell.
        for(int side=-1;side<=1;side+=2)
        {
            float x=side*11;
            Piece("Pedestrian lane",new Vector3(x,ground+.004f,9),new Vector3(2.5f,.004f,52),walkway);
            for(int edge=-1;edge<=1;edge+=2)Piece("Walkway edge",new Vector3(x+edge*1.28f,ground+.007f,9),new Vector3(.07f,.003f,52),yellow);
            for(float z=-13;z<34;z+=6)
            {
                Piece("Direction arrow stem",new Vector3(x,ground+.01f,z),new Vector3(.08f,.003f,.8f),white);
                for(int direction=-1;direction<=1;direction+=2)
                {
                    var arrow=Piece("Direction arrow head",new Vector3(x+direction*.16f,ground+.01f,z+.32f),new Vector3(.07f,.003f,.45f),white);
                    arrow.rotation=Quaternion.Euler(0,direction*45,0);
                }
            }
        }
        Sign("EPIC  /  FLEXIBLE MANUFACTURING",new Vector3(0,ground+4,back-.16f),0,12,skirt);
        Sign("01  /  RAW MATERIALS",new Vector3(left+.2f,ground+3,-4),-90,6,skirt);
        Sign("02  /  CNC PRODUCTION",new Vector3(right-.2f,ground+3,12),90,6,skirt);
        Sign("03  /  FINISHED GOODS",new Vector3(0,ground+2.7f,back-.16f),0,7,skirt);
        Sign("CONTROL ROOM  /  ENTRY",new Vector3(-6,ground+5.8f,front+.18f),180,8,skirt);
        Debug.Log("[Factory environment] Hall, windows, structural bays, lights and pedestrian lanes ready.");
    }
    void LateUpdate()
    {
        bool visible=walker && walker.IsFirstPerson;
        foreach(var renderer in cutaway)if(renderer.enabled!=visible)renderer.enabled=visible;
        var camera=Camera.main;
        foreach(var renderer in perimeter)
        {
            var position=renderer.bounds.center-hallCenter;
            var outward=Mathf.Abs(position.x)/halfWidth>Mathf.Abs(position.z)/halfLength?new Vector3(Mathf.Sign(position.x),0,0):new Vector3(0,0,Mathf.Sign(position.z));
            bool show=visible || (camera && Vector3.Dot(camera.transform.position-hallCenter,outward)<0);
            if(renderer.enabled!=show)renderer.enabled=show;
        }
    }
    void OnDestroy()
    {
        if(architecture)Destroy(architecture.gameObject);
        foreach(var material in materials)if(material)Destroy(material);
        if(font && Application.isPlaying)Destroy(font);
    }
}
