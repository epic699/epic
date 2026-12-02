using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Run after the order: validate the actual colliders and complete door travel.
public static class FactoryModelValidation
{
    [Serializable] class StationReport
    {
        public int station;
        public float modelBottom,doorClosedError,tableLoadingError,maxDoorPenetration;
        public bool doorSweepPassed;
        public string[] doorContacts;
    }
    [Serializable] class Report
    {
        public bool passed;
        public float floorHeight;
        public string validatedUtc;
        public StationReport[] stations;
    }
    [MenuItem("EPIC/验证机床建模与仓门")]
    public static void Run()
    {
        var line=UnityEngine.Object.FindFirstObjectByType<FactoryProductionLine>();
        if(!Application.isPlaying || !line || line.Running)return;
        var report=new Report{validatedUtc=DateTime.UtcNow.ToString("o"),floorHeight=GameObject.Find("厂房地面").GetComponent<Renderer>().bounds.max.y};
        report.stations=line.stations.Select(station=>
        {
            var machine=station.machine;
            var meshes=machine.GetComponentsInChildren<Renderer>().Where(r=>r.enabled).ToArray();
            float bottom=meshes.Min(r=>r.bounds.min.y);
            var sweep=MachineDoorSetup.CheckSweep(machine);
            return new StationReport{station=station.id+1,modelBottom=bottom,
                doorClosedError=Vector3.Distance(machine.door.position,machine.doorClosed),
                tableLoadingError=Vector3.Distance(machine.carriage.position,machine.carriageLoading),
                maxDoorPenetration=sweep.maxPenetration,doorSweepPassed=sweep.passed,doorContacts=sweep.contacts.Take(30).ToArray()};
        }).ToArray();
        report.passed=report.stations.All(s=>s.doorSweepPassed && s.doorClosedError<.002f && s.tableLoadingError<.002f && Mathf.Abs(s.modelBottom-report.floorHeight)<.01f);
        Directory.CreateDirectory("ValidationReports");File.WriteAllText("ValidationReports/factory-model-validation.json",JsonUtility.ToJson(report,true));
        Debug.Log("[Model validation] "+(report.passed?"PASS":"FAIL")+" six machine bases, door sweeps and motion anchors; see factory-model-validation.json");
    }
}
