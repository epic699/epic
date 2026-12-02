using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Visual finishes and foundations retain calibrated equipment and motion geometry.
public class FactorySceneAppearance : MonoBehaviour
{
    readonly List<Transform> labels=new List<Transform>();
    Font labelFont;
    FirstPersonWalker walker;
    readonly List<Material> materials=new List<Material>();
    Material Surface(Color color,float smoothness)
    {
        var material=new Material(Shader.Find("Universal Render Pipeline/Lit"));
        material.color=color;material.SetFloat("_Smoothness",smoothness);
        materials.Add(material);return material;
    }
    void Start()
    {
        gameObject.AddComponent<FactoryHallEnvironment>();
        labelFont=Font.CreateDynamicFontFromOSFont("Microsoft YaHei",32);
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
        var floor=GameObject.Find("厂房地面");
        var texture=Resources.Load<Texture2D>("FactoryAppearance/ConcreteFloor02");
        if(floor && texture)
        {
            var renderer=floor.GetComponent<Renderer>();
            var material=Surface(new Color(.48f,.52f,.55f),.24f);
            material.shader=Resources.Load<Shader>("FactoryAppearance/SubtleFloor");
            material.mainTexture=texture;
            material.mainTextureScale=new Vector2(renderer.bounds.size.x/3,renderer.bounds.size.z/3);
            renderer.material=material;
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
            var label=new GameObject("Machine identifier "+station.id);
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
    Transform Detail(string name,Transform parent,Vector3 position,Vector3 size,Material material)
    {
        var item=GameObject.CreatePrimitive(PrimitiveType.Cube);item.name=name;
        item.transform.position=position;item.transform.localScale=size;item.transform.SetParent(parent,true);
        Destroy(item.GetComponent<Collider>());item.GetComponent<Renderer>().sharedMaterial=material;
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
        foreach(var label in labels)if(label)Destroy(label.gameObject);
        foreach(var material in materials)if(material)Destroy(material);
        if(labelFont)Destroy(labelFont);
    }
}
