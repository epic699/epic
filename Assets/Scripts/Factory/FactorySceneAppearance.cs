using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Presentation only: leave equipment transforms, colliders and scheduling intact.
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
        var floor=GameObject.Find("厂房地面");
        var texture=Resources.Load<Texture2D>("FactoryAppearance/ConcreteFloor02");
        if(floor && texture)
        {
            var renderer=floor.GetComponent<Renderer>();
            var material=Surface(new Color(.47f,.54f,.60f),.24f);
            material.shader=Resources.Load<Shader>("FactoryAppearance/SubtleFloor");
            material.mainTexture=texture;
            material.mainTextureScale=new Vector2(renderer.bounds.size.x/3,renderer.bounds.size.z/3);
            renderer.material=material;
        }
        // The calibrated loading height requires a real foundation below the machine feet.
        var foundationMaterial=Surface(new Color(.26f,.31f,.35f),.18f);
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
            light.color=new Color(1f,.95f,.87f);light.intensity=1.25f;
            light.shadows=LightShadows.Soft;light.shadowStrength=.65f;
        }
        walker=FindFirstObjectByType<FirstPersonWalker>();
        labelFont=Font.CreateDynamicFontFromOSFont("Microsoft YaHei",32);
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
    void LateUpdate()
    {
        var camera=Camera.main;
        foreach(var label in labels)
        {
            bool visible=camera && !(walker && walker.IsFirstPerson);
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
