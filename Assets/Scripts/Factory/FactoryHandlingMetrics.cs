using System;
using System.Collections.Generic;

// Simulation seconds. Bench waiting ends when the operator starts the action.
// Loaded cart waiting excludes actual push intervals and docking.
[Serializable]
public sealed class FactoryHandlingMetrics
{
    public int clamps,unclamps,trips,crossArea,returned;
    public double benchSeconds,benchWait,pushSeconds,dockSeconds,slideSeconds,cartWait;
    public string lastRoute="";
    sealed class Trip
    {
        public double loaded,pushed;
        public string origin;
    }
    readonly Dictionary<string,Trip> tripsByTray=new Dictionary<string,Trip>();
    readonly FactoryProductionLine line;
    double Now=>line.Simulation.Now;
    public FactoryHandlingMetrics(FactoryProductionLine production)=>line=production;

    internal void Bench(FactoryCarryable tray,bool loading,double start)
    {
        if(!tray.MountedIn || !tray.MountedIn.IsFixtureBench)return;
        if(loading)clamps++;else unclamps++;
        var row=line.Simulation.Entry(tray.ItemId);
        double wait=Math.Max(0,start-row.stateSince);
        benchWait+=wait;
        benchSeconds+=Now-start;
        line.Record("BenchHandling","Operator",tray.ItemId,$"{(loading?"装夹":"卸夹")}  操作 {Now-start:F2}s  等待 {wait:F2}s");
    }

    internal void Loaded(FactoryCarryable tray,string origin)
    {
        tripsByTray[tray.ItemId]=new Trip{origin=origin,loaded=Now};
        line.Record("CartLoaded","Logistics",tray.ItemId,origin);
    }

    internal void Push(FactoryCarryable load,double duration)
    {
        pushSeconds+=duration;
        if(load && tripsByTray.TryGetValue(load.ItemId,out var trip))trip.pushed+=duration;
    }

    internal void Dock(double start)=>dockSeconds+=Now-start;
    internal void Slide(double start)=>slideSeconds+=Now-start;

    internal void Unloaded(FactoryCarryable tray,string destination,double dockStart)
    {
        if(!tripsByTray.Remove(tray.ItemId,out var trip))return;
        double wait=Math.Max(0,dockStart-trip.loaded-trip.pushed);
        cartWait+=wait;
        trips++;
        if(trip.origin.StartsWith("U") && destination.StartsWith("U") && trip.origin!=destination)crossArea++;
        if(destination=="WH-IN" && tray.IsFinishedPart)returned++;
        lastRoute=trip.origin+" → "+destination;
        line.Record("CartUnloaded","Logistics",tray.ItemId,$"{lastRoute}  推行 {trip.pushed:F2}s  等待 {wait:F2}s");
    }
}
