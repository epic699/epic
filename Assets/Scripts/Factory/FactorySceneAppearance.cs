using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Presentation only: leave equipment transforms, colliders and scheduling intact.
public class FactorySceneAppearance : MonoBehaviour
{
    readonly List<Material> materials=new List<Material>();
    Material Surface(Color color,float smoothness)
    {
        var material=new Material(Shader.Find("Universal Render Pipeline/Lit"));
        material.color=color;material.SetFloat("_Smoothness",smoothness);
        materials.Add(material);return material;
    }
    void Start()
    {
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
        Debug.Log("[Factory appearance] Concrete floor, amber walkway markings and soft neutral lighting applied.");
    }
    void OnDestroy(){foreach(var material in materials)if(material)Destroy(material);}
}
