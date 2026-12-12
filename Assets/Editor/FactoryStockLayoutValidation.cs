using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Verify visible inventory, its physical support, and static rack/fence clearance.
public static class FactoryStockLayoutValidation
{
    [Serializable] public sealed class Report
    {
        public bool passed,railContinuous;
        public string phase,validatedUtc;
        public int totalStock,visibleStock,expectedRemaining,supportedStock,reusedBlanks;
        public int checkedMachines,machineFenceContacts;
        public float maxSupportGap,rackFenceMargin=.1f;
        public float machineFenceMargin=.1f;
        public List<string> issues=new List<string>();
    }
    static Bounds BoundsOf(GameObject item)
    {
        var renderers=item.GetComponentsInChildren<Renderer>();var bounds=renderers[0].bounds;
        foreach(var renderer in renderers)bounds.Encapsulate(renderer.bounds);return bounds;
    }
    public static Report Check(FactoryProductionLine line,string phase)
    {
        var report=new Report{phase=phase,validatedUtc=DateTime.UtcNow.ToString("o"),totalStock=line.StockVisuals.Count,expectedRemaining=line.StockVisuals.Count-line.CreatedCount};
        if(!line.directStockPickup){report.issues.Add("This validator expects the current direct-stock layout.");return report;}
        var rail=FactoryRailLayout.Check(line.mover);report.railContinuous=rail.passed;report.issues.AddRange(rail.issues);
        Physics.SyncTransforms();
        var stand=GameObject.Find("Raw stock fixture");
        foreach(var visual in line.StockVisuals)
        {
            if(!visual || !visual.activeInHierarchy || visual.transform.parent.name!="库存原料")continue;
            if(!visual.GetComponentsInChildren<Renderer>().Any(r=>r.enabled && r.gameObject.activeInHierarchy))continue;
            report.visibleStock++;var bounds=BoundsOf(visual);
            var origin=new Vector3(bounds.center.x,bounds.min.y+.01f,bounds.center.z);
            if(!stand || !Physics.Raycast(origin,Vector3.down,out var hit,.04f,1<<8,QueryTriggerInteraction.Ignore) || !hit.transform.IsChildOf(stand.transform))
            {report.issues.Add("No physical support beneath "+visual.name);continue;}
            float gap=bounds.min.y-hit.point.y;report.maxSupportGap=Mathf.Max(report.maxSupportGap,gap);
            if(gap<-.001f || gap>.004f)report.issues.Add(visual.name+" support gap="+gap.ToString("F4"));
            else report.supportedStock++;
        }
        if(report.visibleStock!=report.expectedRemaining)report.issues.Add("Visible inventory does not match unconsumed stock.");
        if(report.totalStock<line.Target)report.issues.Add("Order exceeds physical stock.");
        foreach(var part in line.parts)
            if(line.StockVisuals.Contains(part.blank))report.reusedBlanks++;else report.issues.Add(part.Id+" did not reuse a staged blank.");
        var guards=FactoryLayoutMenu.FenceGroups(line.gameObject.scene)
            .SelectMany(group=>group.GetComponentsInChildren<Collider>()).ToArray();
        Physics.SyncTransforms();
        if(stand)foreach(var fixture in stand.GetComponentsInChildren<Collider>())foreach(var guard in guards)
            if(Physics.ComputePenetration(fixture,fixture.transform.position,fixture.transform.rotation,guard,guard.transform.position,guard.transform.rotation,out _,out float depth) && depth>.001f)
                report.issues.Add(fixture.name+" / "+guard.name+" overlap="+depth.ToString("F4"));
        var rack=GameObject.Find("Storage rack 成品货架");var rackBounds=BoundsOf(rack);
        foreach(var part in line.parts.Where(p=>p.State==FactoryPartState.Output))rackBounds.Encapsulate(BoundsOf(part.Visual.gameObject));
        var probeObject=new GameObject("Static rack clearance probe");probeObject.hideFlags=HideFlags.HideAndDontSave;probeObject.layer=2;probeObject.transform.position=Vector3.one*1000;
        var probe=probeObject.AddComponent<BoxCollider>();probe.size=rackBounds.size+new Vector3(report.rackFenceMargin*2,0,report.rackFenceMargin*2);
        try
        {
            foreach(var guard in guards)
                if(Physics.ComputePenetration(probe,rackBounds.center,Quaternion.identity,guard,guard.transform.position,guard.transform.rotation,out _,out float depth) && depth>.001f)
                    report.issues.Add("Rack clearance envelope / "+guard.name+" overlap="+depth.ToString("F4"));
            foreach(var machine in UnityEngine.Object.FindObjectsByType<MachineOperationController>(FindObjectsSortMode.None))
            {
                var renderers=machine.GetComponentsInChildren<Renderer>().Where(r=>r.enabled && r.gameObject.activeInHierarchy).ToArray();
                if(renderers.Length==0)continue;
                report.checkedMachines++;var bounds=renderers[0].bounds;
                foreach(var renderer in renderers)bounds.Encapsulate(renderer.bounds);
                probe.size=bounds.size+new Vector3(report.machineFenceMargin*2,0,report.machineFenceMargin*2);
                foreach(var guard in guards)
                    if(Physics.ComputePenetration(probe,bounds.center,Quaternion.identity,guard,guard.transform.position,guard.transform.rotation,out _,out float depth) && depth>.001f)
                    {
                        report.machineFenceContacts++;
                        report.issues.Add(machine.name+" / "+guard.name+" machine clearance overlap="+depth.ToString("F4"));
                    }
            }
        }
        finally{UnityEngine.Object.DestroyImmediate(probeObject);}
        report.passed=report.issues.Count==0;return report;
    }
    public static void Save(Report report,string name)
    {
        Directory.CreateDirectory("ValidationReports");File.WriteAllText("ValidationReports/"+name,JsonUtility.ToJson(report,true));
        Debug.Log("[Stock layout validation] "+(report.passed?"PASS":"FAIL")+" visible="+report.visibleStock+" supported="+report.supportedStock+" reused="+report.reusedBlanks+" issues="+string.Join("; ",report.issues));
    }
    [MenuItem("EPIC/验证库存支承与货架布局")]
    public static void Run()
    {
        var line=UnityEngine.Object.FindFirstObjectByType<FactoryProductionLine>();
        if(Application.isPlaying && line)Save(Check(line,"manual"),"stock-layout-validation.json");
    }
}
