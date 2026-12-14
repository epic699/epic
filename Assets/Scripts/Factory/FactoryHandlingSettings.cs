using UnityEngine;

public sealed class FactoryHandlingSettings : ScriptableObject
{
    static FactoryHandlingSettings current;
    public static FactoryHandlingSettings Current
    {
        get
        {
            if(!current)current=Resources.Load<FactoryHandlingSettings>("FactoryHandling");
            if(!current)current=CreateInstance<FactoryHandlingSettings>();
            return current;
        }
    }
    [Header("人物 · 米/秒²")]
    [Min(1)] public float acceleration=28,braking=36,turning=40;
    [Min(1)] public float sprint=5.2f;
    [Header("跟随时间 · 秒")]
    [Range(.03f,.3f)] public float raw=.065f,tray=.1f,loadedTray=.135f,cart=.08f,loadedCart=.115f;
    [Header("推车 · 速度和滑行减速度")]
    [Min(.1f)] public float emptySpeed=2.2f,loadedSpeed=1.8f,emptyBrake=5.6f,loadedBrake=2.65f;
    [Header("普通放下 · 惯性比例")]
    [Range(0,1)] public float materialInertia=.42f,trayInertia=.32f;
    public float Speed(FactoryCarryable c)=>c.HasCargo?loadedSpeed:emptySpeed;
    public float Response(FactoryCarryable c)=>c.groundOnly?(c.HasCargo?loadedCart:cart):
        c.Kind==FactoryCarryable.ItemKind.RawMaterial?raw:c.HasCargo?loadedTray:tray;
#if UNITY_EDITOR
    [UnityEditor.MenuItem("EPIC/交互手感设置")]
    public static void Edit()
    {
        var settings=Current;
        if(!UnityEditor.AssetDatabase.Contains(settings))
            UnityEditor.AssetDatabase.CreateAsset(settings,"Assets/Resources/FactoryHandling.asset");
        UnityEditor.Selection.activeObject=settings;
    }
#endif
}
