using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

[DefaultExecutionOrder(200)]
public sealed class FactoryRenderProfile : MonoBehaviour
{
    const string Key="EPIC.Factory.VisualQuality";
    static readonly string[] labels={"节能","均衡","精细"};
    public static string Label=>labels[level];
    static int level;
    RenderPipelineAsset previous;
    UniversalRenderPipelineAsset runtime;
    Light sun;
    void Start()
    {
        previous=QualitySettings.renderPipeline;
        var source=GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if(!source)return;
        runtime=Instantiate(source);
        runtime.hideFlags=HideFlags.HideAndDontSave;
        // Treat the roof sheets as diffuse skylights. Beams, machines and loads still cast shadows.
        foreach(var renderer in GetComponentsInScene<MeshRenderer>())
            if(renderer.name=="Roof panel")renderer.shadowCastingMode=ShadowCastingMode.Off;
        foreach(var light in GetComponentsInScene<Light>())
            if(light.type==LightType.Directional && light.name=="Directional Light")sun=light;
        RenderSettings.ambientMode=AmbientMode.Trilight;
        RenderSettings.ambientSkyColor=new Color(.69f,.77f,.86f);
        RenderSettings.ambientEquatorColor=new Color(.46f,.52f,.58f);
        RenderSettings.ambientGroundColor=new Color(.29f,.30f,.32f);
        if(sun)
        {
            sun.color=new Color(1,.948f,.865f);
            sun.intensity=.92f;
            sun.shadowStrength=.63f;
            sun.shadowNormalBias=.28f;
        }
        Apply(Mathf.Clamp(PlayerPrefs.GetInt(Key,0),0,2));
        QualitySettings.renderPipeline=runtime;
    }
    System.Collections.Generic.IEnumerable<T> GetComponentsInScene<T>() where T:Component
    {
        foreach(var root in gameObject.scene.GetRootGameObjects())
            foreach(var element in root.GetComponentsInChildren<T>(true))yield return element;
    }
    void Apply(int index)
    {
        level=index;
        runtime.renderScale=index==0?.75f:index==1?.9f:1;
        runtime.mainLightShadowmapResolution=index==0?1024:2048;
        runtime.additionalLightsShadowmapResolution=512;
        runtime.shadowDistance=index==0?18:index==1?28:40;
        runtime.shadowCascadeCount=index==2?4:2;
        runtime.cascade2Split=.32f;
        if(sun)sun.shadows=index==0?LightShadows.Hard:LightShadows.Soft;
        Application.targetFrameRate=index==0?45:60;
    }
    void Update()
    {
        if(!runtime || Keyboard.current?.f3Key.wasPressedThisFrame!=true)return;
        Apply((level+1)%3);
        PlayerPrefs.SetInt(Key,level);
    }
    void OnDestroy()
    {
        if(!runtime)return;
        if(QualitySettings.renderPipeline==runtime)QualitySettings.renderPipeline=previous;
        Destroy(runtime);
    }
}