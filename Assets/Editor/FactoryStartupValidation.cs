using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

public static class FactoryStartupValidation
{
    [Serializable] public sealed class Report{public bool passed;public string validatedUtc,error;public List<string> checks=new List<string>();}
    public static Report Check(FactoryProductionLine line)
    {
        var report=new Report{validatedUtc=DateTime.UtcNow.ToString("o")};
        try
        {
            void Reject(Action mutate,Action restore,string name)
            {
                try
                {
                    mutate();
                    if(line.StartOrder("StartupValidation") || line.LastCommandAccepted || string.IsNullOrEmpty(line.LastCommandMessage))throw new Exception("Invalid startup accepted: "+name);
                    if(line.Running || line.Failed || line.CreatedCount!=0 || line.parts.Count!=0 || line.StockRemaining!=12)throw new Exception("Rejected command changed the scene: "+name);
                    var metadata=JsonUtility.FromJson<FactoryRunLog.RunContext>(File.ReadAllText(Path.Combine(line.Log.DirectoryPath,"metadata.json")));
                    if(metadata.orderStarted)throw new Exception("Rejected startup captured an accepted order: "+name);
                    report.checks.Add(name);
                }
                finally{restore();}
            }
            var station=line.stations[0];float seconds=station.processSeconds;
            foreach(float invalid in new[]{0f,-1f,float.NaN,float.PositiveInfinity})Reject(()=>station.processSeconds=invalid,()=>station.processSeconds=seconds,"Invalid machining time "+invalid);
            var machine=station.machine;float door=machine.doorSeconds,table=machine.tableSeconds,tool=machine.toolSeconds;
            Reject(()=>machine.doorSeconds=0,()=>machine.doorSeconds=door,"Zero door time");
            Reject(()=>machine.tableSeconds=float.NaN,()=>machine.tableSeconds=table,"NaN table time");
            Reject(()=>machine.toolSeconds=float.PositiveInfinity,()=>machine.toolSeconds=tool,"Infinite tool time");
            var mover=line.mover;float speed=mover.metresPerSecond,min=mover.MinRail,max=mover.MaxRail,rail=mover.RailPosition,stationRail=station.railPosition;
            Reject(()=>mover.metresPerSecond=0,()=>mover.metresPerSecond=speed,"Zero rail speed");
            Reject(()=>mover.metresPerSecond=float.NaN,()=>mover.metresPerSecond=speed,"NaN rail speed");
            Reject(()=>mover.MinRail=max+1,()=>mover.MinRail=min,"Reversed rail range");
            Reject(()=>mover.RailPosition=float.NaN,()=>mover.RailPosition=rail,"NaN current rail position");
            Reject(()=>station.railPosition=max+1,()=>station.railPosition=stationRail,"Unreachable machine rail position");
            int id=station.id;
            Reject(()=>station.id=line.stations[1].id,()=>station.id=id,"Duplicate machine identifier");
            Reject(()=>station.id=-1,()=>station.id=id,"Negative machine identifier");
            var slot=line.outputSlots[0];
            Reject(()=>line.outputSlots[0]=line.outputSlots[1],()=>line.outputSlots[0]=slot,"Duplicate output slot");
            Reject(()=>line.outputSlots[0]=null,()=>line.outputSlots[0]=slot,"Missing output slot");
            if(line.StateConsistencyError()!=null)throw new Exception("Startup tests did not restore the scene.");
            report.passed=true;
        }
        catch(Exception error){report.error=error.ToString();}
        Directory.CreateDirectory("ValidationReports");File.WriteAllText("ValidationReports/startup-validation.json",JsonUtility.ToJson(report,true));Debug.Log("[Startup validation] "+(report.passed?"PASS":"FAIL")+" "+report.error);return report;
    }
}
