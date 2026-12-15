using System;
using System.Collections.Generic;
using ActionEvent=FactorySimulationKernel.TimedAction;

public sealed class FactoryCycleExperiment
{
    [Serializable]
    public sealed class Cycle
    {
        public int machine,attempt,probability,draw;
        public string tray;
        public double plannedSeconds,scheduledSeconds,start,interruptionAt,repairSeconds,offlineAt,restoredAt,elapsed;
        public bool interrupted,completed;
        [NonSerialized] internal ActionEvent repair;
    }
    readonly FactoryProductionLine line;
    readonly Dictionary<ActionEvent,Action> events=new Dictionary<ActionEvent,Action>();
    readonly Dictionary<FactoryMachineStation,Cycle> down=new Dictionary<FactoryMachineStation,Cycle>();
    readonly List<Cycle> history=new List<Cycle>();
    public IReadOnlyList<Cycle> History=>history;
    public int Probability {get;private set;}
    public FactoryCycleExperiment(FactoryProductionLine owner)
    {
        line=owner;
        line.Simulation.ActionEnded+=e=>{if(events.Remove(e,out var handler))handler();};
    }
    public bool Configure(int percent)
    {
        var receipt=line.Commands.Submit("CycleRisk","OriginalComputer","Line",
            line.Finished || (percent!=0 && percent!=5 && percent!=15)?"请选择有效的实验档位":null);
        if(!receipt.Accepted)return false;
        Probability=percent;
        line.Record("CycleRisk","OriginalComputer","Line",$"每次加工 {percent}% / seed {line.SimulationSeed}");
        return line.Commands.Complete(receipt,Probability==percent?null:"档位回读失败");
    }
    // A machine-local stream keeps draws independent of frame rate and parallel job ordering.
    public static Cycle Sample(int seed,int id,int attempt,int probability,double planned)
    {
        uint key=unchecked((uint)seed*0x9e3779b9u ^ (uint)id*0x85ebca6bu ^ (uint)attempt);
        key=unchecked((key^(key>>16))*0x7feb352du);
        key=unchecked((key^(key>>15))*0x846ca68bu);
        var rng=new Random(unchecked((int)(key^(key>>16))));
        int draw=rng.Next(10000);
        var seconds=planned*(probability>0?.90+.20*rng.NextDouble():1);
        return new Cycle{machine=id,attempt=attempt,probability=probability,draw=draw,
            plannedSeconds=planned,scheduledSeconds=seconds,
            interruptionAt=draw<probability*100?seconds*(.25+.5*rng.NextDouble()):0,
            repairSeconds=draw<probability*100?rng.Next(30,91):0};
    }

    public ActionEvent Begin(FactoryMachineStation station,FactoryCarryable tray)
    {
        int risk=line.IsPalletOrder?Probability:0;
        var row=Sample(line.SimulationSeed,station.id,station.StartedCount,risk,line.Duration(station,tray));
        row.start=line.Simulation.Now;
        row.tray=tray.ItemId;
        history.Add(row);
        var cut=line.BeginTimedAction("PalletMachining",row.tray,(float)row.scheduledSeconds,true);
        ActionEvent fault=null;
        events[cut]=()=>
        {
            row.elapsed=line.Simulation.Now-row.start;
            row.completed=cut.State==FactorySimulationKernel.ActionState.Completed;
            if(fault!=null)line.Simulation.Cancel(fault);
        };
        if(row.interruptionAt<=0)return cut;
        fault=line.Simulation.Schedule("CycleInterruption",station.name,row.interruptionAt,true);
        events[fault]=()=>
        {
            if(fault.State!=FactorySimulationKernel.ActionState.Completed || station.Unavailable ||
                cut.State!=FactorySimulationKernel.ActionState.Running || station.Pallet!=tray)return;
            station.SetUnavailable(true,"CycleExperiment");
            if(!station.Unavailable)return;
            row.interrupted=true;
            row.offlineAt=line.Simulation.Now;
            down[station]=row;
            line.Simulation.Cancel(cut);
            line.Record("CycleFault","CycleExperiment",station.name,row.tray+" / 退盘改派，预计维修 "+row.repairSeconds+" s");
            var repair=line.Simulation.Schedule("CycleRepair",station.name,row.repairSeconds,true);
            row.repair=repair;
            events[repair]=()=>
            {
                if(repair.State==FactorySimulationKernel.ActionState.Completed && down.TryGetValue(station,out var current)
                    && current==row && station.Unavailable && !line.Finished)
                    station.SetUnavailable(false,"CycleExperiment");
            };
        };
        return cut;
    }

    public void Restored(FactoryMachineStation station)
    {
        if(!down.Remove(station,out var row))return;
        row.restoredAt=line.Simulation.Now;
        if(row.repair!=null)line.Simulation.Cancel(row.repair);
        row.repair=null;
    }
    public string Remaining(FactoryMachineStation station)
        =>down.TryGetValue(station,out var row)?"维修 "+Math.Max(0,Math.Ceiling(row.offlineAt+row.repairSeconds-line.Simulation.Now))+" s":null;
}
