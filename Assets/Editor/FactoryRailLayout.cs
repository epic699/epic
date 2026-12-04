using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Bake fixed track geometry without changing carriage coordinates or travel limits.
public static class FactoryRailLayout
{
    [Serializable] public sealed class Report
    {
        public bool passed;
        public float requiredStart,requiredEnd,internalFrameGap,largestFrameGap,largestGuideGap;
        public int fixedSections,guideJoints;
        public string validatedUtc;
        public List<string> issues=new List<string>();
    }
    static Bounds BoundsOf(Transform item)
    {
        var renderers=item.GetComponentsInChildren<MeshRenderer>().Where(r=>r.enabled).ToArray();
        var bounds=renderers[0].bounds;foreach(var renderer in renderers)bounds.Encapsulate(renderer.bounds);return bounds;
    }
    static Transform Track=>GameObject.Find("中央地轨与移动滑台").transform.Find("轨道");
    static Transform[] Sections(FactoryRobotExecutor mover)=>Track.Cast<Transform>().Where(t=>(t.name.StartsWith("地轨固定段 ") || t.name.StartsWith("地轨补齐段 ")) && t.GetComponentsInChildren<MeshRenderer>().Length>0 && Mathf.Abs(BoundsOf(t).center.x-mover.railOrigin.x)<1).OrderBy(t=>BoundsOf(t).min.z).ToArray();
    static Renderer[] Guides(FactoryRobotExecutor mover,bool right)=>Track.GetComponentsInChildren<MeshRenderer>().Where(r=>(r.name.StartsWith("HGR45") || r.name.StartsWith("Guide joint")) && Mathf.Abs(r.bounds.center.x-mover.railOrigin.x)<1 && (r.bounds.center.x>mover.railOrigin.x)==right).OrderBy(r=>r.bounds.min.z).Cast<Renderer>().ToArray();
    static Vector2 Stroke(FactoryRobotExecutor mover)
    {
        var slide=mover.carriage.GetComponentsInChildren<MeshRenderer>().Where(r=>!r.transform.IsChildOf(mover.robot.transform)).ToArray();
        return new Vector2(mover.railOrigin.z+mover.MinRail+slide.Min(r=>r.bounds.min.z-mover.carriage.position.z),mover.railOrigin.z+mover.MaxRail+slide.Max(r=>r.bounds.max.z-mover.carriage.position.z));
    }
    static float Gap(IEnumerable<Bounds> pieces,Vector2 stroke)
    {
        float end=stroke.x,gap=0;
        foreach(var b in pieces.OrderBy(b=>b.min.z))
        {
            if(b.max.z<stroke.x || b.min.z>stroke.y)continue;
            gap=Mathf.Max(gap,b.min.z-end);end=Mathf.Max(end,b.max.z);
        }
        return Mathf.Max(gap,stroke.y-end);
    }
    public static Report Check(FactoryRobotExecutor mover)
    {
        var stroke=Stroke(mover);var sections=Sections(mover);
        var report=new Report{requiredStart=stroke.x,requiredEnd=stroke.y,fixedSections=sections.Length,validatedUtc=DateTime.UtcNow.ToString("o")};
        for(int i=1;i<sections.Length;i++)report.internalFrameGap=Mathf.Max(report.internalFrameGap,BoundsOf(sections[i]).min.z-BoundsOf(sections[i-1]).max.z);
        report.largestFrameGap=Gap(sections.Select(BoundsOf),stroke);
        foreach(bool right in new[]{false,true})report.largestGuideGap=Mathf.Max(report.largestGuideGap,Gap(Guides(mover,right).Select(r=>r.bounds),stroke));
        report.guideJoints=Track.GetComponentsInChildren<MeshRenderer>().Count(r=>r.name.StartsWith("Guide joint"));
        if(report.largestFrameGap>.001f)report.issues.Add("Track frame is discontinuous or shorter than carriage travel.");
        if(report.largestGuideGap>.001f)report.issues.Add("A guide has an unsupported interval along carriage travel.");
        report.passed=report.issues.Count==0;return report;
    }
    static void Save(Report report,string name)
    {
        Directory.CreateDirectory("ValidationReports");File.WriteAllText("ValidationReports/"+name,JsonUtility.ToJson(report,true));
    }
    static void Section(Transform source,float start,float end,int index)
    {
        var bounds=BoundsOf(source);var group=new GameObject("地轨补齐段 "+index).transform;
        group.position=new Vector3(bounds.center.x,0,bounds.center.z);
        var clone=UnityEngine.Object.Instantiate(source,group,true);clone.name="Fixed rail module";
        group.localScale=new Vector3(1,1,(end-start)/bounds.size.z);group.position=new Vector3(bounds.center.x,0,(start+end)*.5f);
        group.SetParent(Track,true);
        foreach(var mesh in group.GetComponentsInChildren<MeshFilter>())
        {
            mesh.gameObject.layer=8;
            if(!mesh.GetComponent<Collider>())mesh.gameObject.AddComponent<MeshCollider>().sharedMesh=mesh.sharedMesh;
        }
    }
    [MenuItem("EPIC/修复并验证中央轨道连接")]
    public static void Repair()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode)return;
        if(!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
        EditorSceneManager.OpenScene("Assets/Scenes/FactoryLayout.unity");
        var mover=UnityEngine.Object.FindFirstObjectByType<FactoryRobotExecutor>();
        Save(Check(mover),"rail-layout-before.json");
        var sections=Sections(mover);var stroke=Stroke(mover);int index=1;
        for(int i=1;i<sections.Length;i++)
        {
            float start=BoundsOf(sections[i-1]).max.z,end=BoundsOf(sections[i]).min.z;
            if(end-start>.001f)Section(sections[i-1],start,end,index++);
        }
        float tail=BoundsOf(sections.Last()).max.z,moduleLength=BoundsOf(sections.Last()).size.z;
        while(tail<stroke.y-.001f){float end=Mathf.Min(tail+moduleLength,stroke.y+.1f);Section(sections.Last(),tail,end,index++);tail=end;}
        foreach(bool right in new[]{false,true})
        {
            var guides=Guides(mover,right);
            for(int i=1;i<guides.Length;i++)
            {
                var a=guides[i-1].bounds;var b=guides[i].bounds;float start=a.max.z,end=b.min.z;
                if(end-start<.0005f)continue;
                var joint=GameObject.CreatePrimitive(PrimitiveType.Cube);joint.name="Guide joint "+index++;joint.layer=8;
                joint.transform.position=new Vector3((a.center.x+b.center.x)*.5f,(a.center.y+b.center.y)*.5f,(start+end)*.5f);
                joint.transform.localScale=new Vector3(Mathf.Max(a.max.x,b.max.x)-Mathf.Min(a.min.x,b.min.x),Mathf.Max(a.max.y,b.max.y)-Mathf.Min(a.min.y,b.min.y),end-start);
                joint.GetComponent<Renderer>().sharedMaterial=guides[i-1].sharedMaterial;joint.transform.SetParent(Track,true);
            }
        }
        var report=Check(mover);Save(report,"rail-layout-after.json");
        if(!report.passed)throw new Exception(string.Join("; ",report.issues));
        EditorSceneManager.MarkSceneDirty(mover.gameObject.scene);EditorSceneManager.SaveScene(mover.gameObject.scene);AssetDatabase.SaveAssets();
        Debug.Log("[Rail layout] Connected frame and guides through complete carriage travel.");
    }
    public static void RepairBatch(){Repair();EditorApplication.Exit(0);}
}
