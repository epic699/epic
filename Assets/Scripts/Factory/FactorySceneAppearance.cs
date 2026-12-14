using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Visual finishes and foundations retain calibrated equipment and motion geometry.
public class FactorySceneAppearance : MonoBehaviour
{
    readonly List<Transform> labels=new List<Transform>();
    [SerializeField] bool baked;
    [SerializeField] Transform[] placedLabels;
    Font labelFont;
    Mesh feedFenceMesh,rearFenceMesh;
    FirstPersonWalker walker;
    readonly List<Material> materials=new List<Material>();
    readonly List<Mesh> fenceSections=new List<Mesh>();
    Material Surface(Color color,float smoothness)
    {
        var material=new Material(Shader.Find("Universal Render Pipeline/Lit"));
        material.color=color;material.SetFloat("_Smoothness",smoothness);
        materials.Add(material);return material;
    }
    void Start()
    {
        if(baked)
        {
            labels.AddRange(placedLabels);
            walker=FindFirstObjectByType<FirstPersonWalker>();
            return;
        }
        BuildAppearance();
    }
    void BuildAppearance()
    {
        if(!GetComponentInChildren<FactoryHallEnvironment>())
            gameObject.AddComponent<FactoryHallEnvironment>();
        labelFont=Application.isPlaying?Font.CreateDynamicFontFromOSFont("Microsoft YaHei",32):Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        foreach(var camera in FindObjectsByType<Camera>(FindObjectsInactive.Include,FindObjectsSortMode.None))
        {
            var data=camera.GetUniversalAdditionalCameraData();data.renderPostProcessing=true;data.antialiasing=AntialiasingMode.FastApproximateAntialiasing;
        }
        // Reuse each finish across the imported safety mesh and overhead steelwork.
        var finishes=new Dictionary<Material,Material>();
        foreach(var renderer in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
        {
            var slots=renderer.sharedMaterials;bool changed=false;
            for(int i=0;i<slots.Length;i++)
            {
                var source=slots[i];if(!source)continue;
                string colorProperty=source.HasProperty("_BaseColor")?"_BaseColor":"_Color";
                if(!source.HasProperty(colorProperty))continue;
                var color=source.GetColor(colorProperty);
                bool safety=color.r>.7f && color.g>.7f && color.b<.2f;
                bool gantry=color.b>.25f && color.b>color.r*1.8f && color.b>color.g*1.3f && color.r<.25f && color.g<.45f;
                if(!safety && !gantry)continue;
                if(!finishes.TryGetValue(source,out var finish))
                {
                    finish=new Material(source);materials.Add(finish);finishes.Add(source,finish);
                    finish.SetColor(colorProperty,safety?new Color(.76f,.61f,.28f):new Color(.16f,.29f,.37f));
                    finish.SetFloat("_Metallic",.35f);finish.SetFloat("_Smoothness",.35f);
                }
                slots[i]=finish;changed=true;
            }
            if(changed)renderer.sharedMaterials=slots;
        }
        StockStand();
        var floor=GameObject.Find("厂房地面");
        var texture=Resources.Load<Texture2D>("FactoryAppearance/ConcreteFloor02");
        if(floor && texture)
        {
            var renderer=floor.GetComponent<Renderer>();
            var material=Surface(new Color(.48f,.52f,.55f),.24f);
            material.shader=Resources.Load<Shader>("FactoryAppearance/SubtleFloor");
            material.mainTexture=texture;
            material.mainTextureScale=new Vector2(renderer.bounds.size.x/3,renderer.bounds.size.z/3);
            renderer.sharedMaterial=material;
        }
        // The calibrated loading height requires a real foundation below the machine feet.
        var foundationMaterial=Surface(new Color(.20f,.24f,.27f),.25f);
        var trim=Surface(new Color(.48f,.54f,.57f),.65f);trim.SetFloat("_Metallic",.7f);
        float floorHeight=floor.GetComponent<Renderer>().bounds.max.y;
        foreach(var station in GetComponent<FactoryProductionLine>().stations)
        {
            var meshes=station.machine.GetComponentsInChildren<Renderer>();
            var bounds=meshes[0].bounds;
            foreach(var mesh in meshes)bounds.Encapsulate(mesh.bounds);
            float height=bounds.min.y-floorHeight;
            if(height<.01f)continue;
            var foundation=GameObject.CreatePrimitive(PrimitiveType.Cube);
            foundation.name="Machine foundation CNC "+(station.id+1).ToString("D2");foundation.layer=8;
            foundation.transform.position=new Vector3(bounds.center.x,floorHeight+height*.5f,bounds.center.z);
            foundation.transform.localScale=new Vector3(bounds.size.x+.12f,height,bounds.size.z+.12f);
            foundation.transform.SetParent(station.machine.transform,true);
            foundation.GetComponent<Renderer>().sharedMaterial=foundationMaterial;
            Detail("Foundation upper rim",foundation.transform,new Vector3(bounds.center.x,bounds.min.y-.018f,bounds.center.z),new Vector3(bounds.size.x+.08f,.035f,bounds.size.z+.08f),trim);
            float face=station.leftSide?bounds.max.x+.071f:bounds.min.x-.071f;
            var plate=Detail("CNC identity plate",foundation.transform,new Vector3(face,floorHeight+height*.55f,bounds.center.z),new Vector3(.018f,.13f,.48f),foundationMaterial);
            var nameplate=new GameObject("CNC nameplate "+station.id);nameplate.transform.SetParent(station.machine.transform,true);
            nameplate.transform.position=plate.position+Vector3.right*(station.leftSide?.011f:-.011f);nameplate.transform.rotation=Quaternion.Euler(0,station.leftSide?-90:90,0);
            var text=nameplate.AddComponent<TextMesh>();text.font=labelFont;text.fontSize=32;text.characterSize=.035f;text.anchor=TextAnchor.MiddleCenter;text.text="CNC "+(station.id+1).ToString("D2");text.color=new Color(.84f,.90f,.92f);
            nameplate.GetComponent<Renderer>().sharedMaterial=labelFont.material;
        }
        SafetyFence();
        var amber=Surface(new Color(.98f,.65f,.12f),.22f);
        foreach(var renderer in GetComponentsInChildren<Renderer>())
            if(renderer.name.StartsWith("通道边界"))renderer.sharedMaterial=amber;
        RenderSettings.ambientMode=AmbientMode.Trilight;
        RenderSettings.ambientSkyColor=new Color(.72f,.80f,.90f);
        RenderSettings.ambientEquatorColor=new Color(.43f,.49f,.57f);
        RenderSettings.ambientGroundColor=new Color(.24f,.28f,.32f);
        var sun=GameObject.Find("Directional Light");
        if(sun)
        {
            var light=sun.GetComponent<Light>();
            light.color=new Color(.98f,.97f,.93f);light.intensity=1.15f;
            light.shadows=LightShadows.Soft;light.shadowStrength=.65f;
        }
        walker=FindFirstObjectByType<FirstPersonWalker>();
        foreach(var station in GetComponent<FactoryProductionLine>().stations)
        {
            var renderers=station.machine.GetComponentsInChildren<Renderer>();
            if(renderers.Length==0)continue;
            var bounds=renderers[0].bounds;
            foreach(var renderer in renderers)bounds.Encapsulate(renderer.bounds);
            var label=new GameObject("Machine identifier "+(station.id+1).ToString("D2"));
            label.transform.SetParent(transform,true);
            label.transform.position=new Vector3(bounds.center.x,bounds.max.y+.22f,bounds.center.z);
            var text=label.AddComponent<TextMesh>();text.font=labelFont;text.fontSize=32;text.characterSize=.16f;
            text.anchor=TextAnchor.MiddleCenter;text.alignment=TextAlignment.Center;text.text="CNC "+(station.id+1).ToString("D2");
            text.color=new Color(.10f,.27f,.36f);
            var mesh=label.GetComponent<MeshRenderer>();mesh.sharedMaterial=labelFont.material;mesh.shadowCastingMode=ShadowCastingMode.Off;
            labels.Add(label.transform);
        }
        Debug.Log("[Factory appearance] Concrete floor, amber walkway markings and soft neutral lighting applied.");
    }
    void StockStand()
    {
        var stock=GetComponent<FactoryProductionLine>().StockVisuals;if(stock.Count==0)return;
        var bounds=StockBounds(stock[0]);foreach(var visual in stock)bounds.Encapsulate(StockBounds(visual));
        var stand=new GameObject("Raw stock fixture").transform;stand.SetParent(transform,true);
        var steel=Surface(new Color(.22f,.29f,.33f),.35f);var seat=Surface(new Color(.12f,.18f,.21f),.45f);
        float ground=GameObject.Find("厂房地面").GetComponent<Renderer>().bounds.max.y;
        float deck=bounds.min.y-.14f,width=bounds.size.x+.12f,length=bounds.size.z+.12f;
        Solid("原料台承重板",stand,new Vector3(bounds.center.x,deck-.03f,bounds.center.z),new Vector3(width,.06f,length),steel);
        foreach(int x in new[]{-1,1})foreach(int z in new[]{-1,1})
            Solid("原料台立柱",stand,new Vector3(bounds.center.x+x*(width*.5f-.04f),(ground+deck-.06f)*.5f,bounds.center.z+z*(length*.5f-.04f)),new Vector3(.06f,deck-.06f-ground,.06f),steel);
        foreach(var visual in stock)
        {
            var b=StockBounds(visual);float top=b.min.y-.002f,height=top-deck,diameter=Mathf.Min(b.size.x,b.size.z)*.45f;
            var pin=GameObject.CreatePrimitive(PrimitiveType.Cylinder);pin.name="原料定位支座";pin.layer=8;
            pin.transform.position=new Vector3(b.center.x,deck+height*.5f,b.center.z);pin.transform.localScale=new Vector3(diameter,height*.5f,diameter);pin.transform.SetParent(stand,true);
            pin.GetComponent<Renderer>().sharedMaterial=seat;
        }
    }
    static Bounds StockBounds(GameObject visual)
    {
        var renderers=visual.GetComponentsInChildren<Renderer>();var bounds=renderers[0].bounds;
        foreach(var renderer in renderers)bounds.Encapsulate(renderer.bounds);return bounds;
    }
    void OutputFence(Transform fence)
    {
        var rack=GameObject.Find("Storage rack 成品货架");var bounds=StockBounds(rack);
        var source=fence.Find("围网_46").GetComponent<MeshFilter>();var original=source.GetComponent<Renderer>().bounds;
        rearFenceMesh=Instantiate(source.sharedMesh);rearFenceMesh.name="Output bay guard panel";
        var vertices=rearFenceMesh.vertices;
        for(int i=0;i<vertices.Length;i++)vertices[i]=source.transform.TransformPoint(vertices[i])-new Vector3(original.center.x,original.min.y,original.center.z);
        rearFenceMesh.vertices=vertices;rearFenceMesh.RecalculateNormals();rearFenceMesh.RecalculateBounds();
        var materials=source.GetComponent<Renderer>().sharedMaterials;
        float left=Mathf.Min(original.center.x,bounds.min.x-.25f),right=Mathf.Max(fence.Find("围网_42").GetComponent<Renderer>().bounds.center.x,bounds.max.x+.25f);
        float back=bounds.max.z+.25f+rearFenceMesh.bounds.size.x*.5f,ground=original.min.y;
        float startLeft=fence.Find("围网_47").GetComponent<Renderer>().bounds.max.z,startRight=fence.Find("围网_42").GetComponent<Renderer>().bounds.min.z;
        for(int i=42;i<=46;i++)fence.Find("围网_"+i.ToString("D2")).gameObject.SetActive(false);
        FenceRun("成品区围网",fence,new Vector3(left,ground,startLeft),new Vector3(left,ground,back),materials);
        FenceRun("成品区围网",fence,new Vector3(right,ground,startRight),new Vector3(right,ground,back),materials);
        FenceRun("成品区围网",fence,new Vector3(left,ground,back),new Vector3(right,ground,back),materials);
    }
    void FenceRun(string name,Transform parent,Vector3 start,Vector3 end,Material[] materials)
    {
        float length=Vector3.Distance(start,end),unit=rearFenceMesh.bounds.size.z;int count=Mathf.CeilToInt(length/unit);
        for(int i=0;i<count;i++)
        {
            // Resize the infill while preserving the end posts' cross-section.
            float span=length/count,shift=(unit-span)*.5f;var mesh=Instantiate(rearFenceMesh);var vertices=mesh.vertices;
            for(int v=0;v<vertices.Length;v++)
            {
                float z=vertices[v].z;
                vertices[v].z=z<=-unit*.5f+.05f?z+shift:z>=unit*.5f-.05f?z-shift:z*(span-.1f)/(unit-.1f);
            }
            mesh.vertices=vertices;mesh.RecalculateNormals();mesh.RecalculateBounds();fenceSections.Add(mesh);
            var panel=new GameObject(name+" "+(i+1));panel.transform.position=Vector3.Lerp(start,end,(i+.5f)/count);panel.transform.rotation=Quaternion.LookRotation(end-start);
            panel.transform.SetParent(parent,true);panel.AddComponent<MeshFilter>().sharedMesh=mesh;panel.AddComponent<MeshRenderer>().sharedMaterials=materials;
        }
    }
    void TrimMachineFences(Transform fence)
    {
        var envelopes=new List<Bounds>();
        foreach(var machine in FindObjectsByType<MachineOperationController>(FindObjectsSortMode.None))
        {
            var renderers=machine.GetComponentsInChildren<Renderer>().Where(r=>r.enabled && r.gameObject.activeInHierarchy).ToArray();
            if(renderers.Length==0)continue;var bounds=renderers[0].bounds;
            foreach(var renderer in renderers)bounds.Encapsulate(renderer.bounds);
            bounds.Expand(new Vector3(.36f,0,.36f));var min=bounds.min;var max=bounds.max;min.y=-100;max.y=100;bounds.SetMinMax(min,max);envelopes.Add(bounds);
        }
        foreach(var panel in fence.GetComponentsInChildren<MeshRenderer>())
        {
            var filter=panel.GetComponent<MeshFilter>();
            if(!filter || filter.sharedMesh.vertexCount<100 || !envelopes.Any(e=>e.Intersects(panel.bounds)))continue;
            var vertices=filter.sharedMesh.vertices;var center=panel.bounds.center;float xx=0,zz=0,xz=0;
            // Imported panels have baked rotations; recover their horizontal span.
            for(int i=0;i<vertices.Length;i++)
            {
                vertices[i]=panel.transform.TransformPoint(vertices[i])-center;
                xx+=vertices[i].x*vertices[i].x;zz+=vertices[i].z*vertices[i].z;xz+=vertices[i].x*vertices[i].z;
            }
            float angle=.5f*Mathf.Atan2(2*xz,xx-zz);var direction=new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle));
            float first=float.PositiveInfinity,last=float.NegativeInfinity;
            foreach(var vertex in vertices){float t=Vector3.Dot(vertex,direction);first=Mathf.Min(first,t);last=Mathf.Max(last,t);}
            var start=center+direction*first;start.y=panel.bounds.min.y;float length=last-first;var end=start+direction*length;
            var spans=new List<Vector2>{new Vector2(0,length)};
            foreach(var envelope in envelopes)
            {
                if(!envelope.IntersectRay(new Ray(start,direction),out float enter) || !envelope.IntersectRay(new Ray(end,-direction),out float reverse))continue;
                enter=Mathf.Clamp(enter,0,length);float exit=Mathf.Clamp(length-reverse,0,length);if(exit<=enter)continue;
                var remaining=new List<Vector2>();
                foreach(var span in spans)
                {
                    if(exit<=span.x || enter>=span.y){remaining.Add(span);continue;}
                    if(enter>span.x)remaining.Add(new Vector2(span.x,enter));
                    if(exit<span.y)remaining.Add(new Vector2(exit,span.y));
                }
                spans=remaining;
            }
            if(spans.Count==1 && spans[0].x==0 && spans[0].y==length)continue;
            panel.gameObject.SetActive(false);
            foreach(var span in spans)if(span.y-span.x>=.16f)
                FenceRun("机床边界护栏",fence,start+direction*span.x,start+direction*span.y,panel.sharedMaterials);
        }
    }
    void SafetyFence()
    {
        var fence=GameObject.Find("围网");if(!fence)return;
        OutputFence(fence.transform);
        // The stock rack needs a real transfer aperture, not an invisible collider hole.
        var feed=fence.transform.Find("围网_03");var filter=feed.GetComponent<MeshFilter>();
        feedFenceMesh=Instantiate(filter.sharedMesh);feedFenceMesh.name="Stock transfer guard";
        var vertices=feedFenceMesh.vertices;
        for(int submesh=0;submesh<feedFenceMesh.subMeshCount;submesh++)
        {
            var indices=feedFenceMesh.GetTriangles(submesh);var kept=new List<int>();
            for(int i=0;i<indices.Length;i+=3)
            {
                var a=feed.TransformPoint(vertices[indices[i]]);var b=feed.TransformPoint(vertices[indices[i+1]]);var c=feed.TransformPoint(vertices[indices[i+2]]);
                if(Mathf.Max(a.y,Mathf.Max(b.y,c.y))>=1.3f && Mathf.Max(a.z,Mathf.Max(b.z,c.z))>=-.38f && Mathf.Min(a.z,Mathf.Min(b.z,c.z))<=1.64f)continue;
                kept.Add(indices[i]);kept.Add(indices[i+1]);kept.Add(indices[i+2]);
            }
            feedFenceMesh.SetTriangles(kept,submesh);
        }
        feedFenceMesh.RecalculateBounds();filter.sharedMesh=feedFenceMesh;
        var material=Surface(new Color(.76f,.61f,.28f),.35f);float x=feed.GetComponent<Renderer>().bounds.center.x;
        Solid("Stock transfer port frame",fence.transform,new Vector3(x,2.05f,-.41f),new Vector3(.06f,1.56f,.06f),material);
        Solid("Stock transfer port frame",fence.transform,new Vector3(x,2.05f,1.67f),new Vector3(.06f,1.56f,.06f),material);
        Solid("Stock transfer port frame",fence.transform,new Vector3(x,2.8f,.63f),new Vector3(.06f,.06f,2.14f),material);
        Solid("Stock transfer port frame",fence.transform,new Vector3(x,1.3f,.63f),new Vector3(.06f,.06f,2.14f),material);
        TrimMachineFences(fence.transform);
        foreach(var mesh in fence.GetComponentsInChildren<MeshFilter>())
        {
            mesh.gameObject.layer=8;
            if(mesh.GetComponent<Collider>())continue;
            var collider=mesh.gameObject.AddComponent<MeshCollider>();collider.sharedMesh=mesh.sharedMesh;
        }
    }
    void Solid(string name,Transform parent,Vector3 position,Vector3 size,Material material)
    {
        var beam=GameObject.CreatePrimitive(PrimitiveType.Cube);beam.name=name;beam.layer=8;
        beam.transform.position=position;beam.transform.localScale=size;beam.transform.SetParent(parent,true);
        beam.GetComponent<Renderer>().sharedMaterial=material;
    }
    Transform Detail(string name,Transform parent,Vector3 position,Vector3 size,Material material)
    {
        var item=GameObject.CreatePrimitive(PrimitiveType.Cube);item.name=name;
        item.transform.position=position;item.transform.localScale=size;item.transform.SetParent(parent,true);
        var collider=item.GetComponent<Collider>();
        if(Application.isPlaying)Destroy(collider);else DestroyImmediate(collider);
        item.GetComponent<Renderer>().sharedMaterial=material;
        return item.transform;
    }
    void LateUpdate()
    {
        var camera=Camera.main;
        foreach(var label in labels)
        {
            bool visible=camera && camera.orthographic && !(walker && walker.IsFirstPerson);
            if(label.gameObject.activeSelf!=visible)label.gameObject.SetActive(visible);
            if(visible)label.rotation=camera.transform.rotation;
        }
    }
    void OnDestroy()
    {
        if(baked)return;
        foreach(var label in labels)if(label)Destroy(label.gameObject);
        foreach(var material in materials)if(material)Destroy(material);
        if(feedFenceMesh)Destroy(feedFenceMesh);
        if(rearFenceMesh)Destroy(rearFenceMesh);
        foreach(var mesh in fenceSections)if(mesh)Destroy(mesh);
        if(labelFont)Destroy(labelFont);
    }
}
