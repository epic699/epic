using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Count complete rail robot assemblies, including spare bases and their colliders.
public static class FactoryRobotLayoutValidation
{
    [Serializable] public sealed class AssemblyReport
    {
        public string name;
        public bool controlled,active;
        public int visibleMeshes,activeColliders;
    }
    [Serializable] public sealed class Report
    {
        public bool passed,primaryBound;
        public int activeRobots,activeAssemblies,inactiveSpareAssemblies;
        public string validatedUtc;
        public AssemblyReport[] assemblies;
        public List<string> issues=new List<string>();
    }
    public static Report Check(FactoryProductionLine line)
    {
        var mover=line.mover;var workers=line.Movers;
        var robots=line.gameObject.scene.GetRootGameObjects().SelectMany(root=>root.GetComponentsInChildren<RobotGrabController>(true)).ToArray();
        var report=new Report{validatedUtc=DateTime.UtcNow.ToString("o"),primaryBound=workers.All(m=>m.robot && m.robot.isActiveAndEnabled && m.robot.transform.IsChildOf(m.carriage)) && workers.Select(m=>m.robot).Distinct().Count()==workers.Length,activeRobots=robots.Count(r=>r.gameObject.activeInHierarchy)};
        report.assemblies=robots.Select(robot=>
        {
            var root=robot.transform;
            var owner=workers.FirstOrDefault(m=>robot==m.robot);
            if(owner)root=owner.carriage;else if(root.IsChildOf(mover.carriage.parent))while(root.parent!=mover.carriage.parent)root=root.parent;
            return new AssemblyReport{name=root.name,controlled=owner,active=root.gameObject.activeInHierarchy,
                visibleMeshes=root.GetComponentsInChildren<Renderer>(true).Count(r=>r.enabled && r.gameObject.activeInHierarchy),
                activeColliders=root.GetComponentsInChildren<Collider>(true).Count(c=>c.enabled && c.gameObject.activeInHierarchy)};
        }).ToArray();
        report.activeAssemblies=report.assemblies.Count(a=>a.active);
        report.inactiveSpareAssemblies=report.assemblies.Count(a=>!a.controlled && !a.active);
        if(!report.primaryBound)report.issues.Add("Production robot is not active and bound to its moving carriage.");
        if(report.activeRobots!=workers.Length || report.activeAssemblies!=workers.Length)report.issues.Add("Active robot assemblies do not match the configured production cells.");
        foreach(var spare in report.assemblies.Where(a=>!a.controlled))
            if(spare.active || spare.visibleMeshes>0 || spare.activeColliders>0)report.issues.Add("Spare robot still occupies the rail: "+spare.name);
        report.passed=report.issues.Count==0;return report;
    }
    public static void Save(Report report,string name)
    {
        Directory.CreateDirectory("ValidationReports");File.WriteAllText("ValidationReports/"+name,JsonUtility.ToJson(report,true));
    }
    [MenuItem("EPIC/验证轨道唯一机械臂")]
    public static void Run()
    {
        var line=UnityEngine.Object.FindFirstObjectByType<FactoryProductionLine>();
        var report=Check(line);Save(report,"robot-layout-validation.json");
        Debug.Log("[Robot layout] "+(report.passed?"PASS":"FAIL")+" active="+report.activeRobots+" assemblies="+report.activeAssemblies);
    }
}
