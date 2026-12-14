using System;
using System.Collections.Generic;
using System.Linq;

public sealed class FactorySimulationKernel
{
    public enum LocationState { InPlace, InTransit, Unknown }
    public enum ActionState { Running, Completed, Cancelled }

    public sealed class TimedAction
    {
        internal long Sequence;
        internal double StoppedAt;
        public string Name { get; internal set; }
        public string Subject { get; internal set; }
        public double Start { get; internal set; }
        public double Duration { get; internal set; }
        public bool Interruptible { get; internal set; }
        public ActionState State { get; internal set; }
        public double End => Start+Duration;
        public double ProgressAt(double time) => State==ActionState.Completed?1:
            Math.Clamp(((State==ActionState.Cancelled?StoppedAt:time)-Start)/Duration,0,1);
    }

    [Serializable]
    public sealed class ItemState
    {
        public string id, kind, location, fixture, workpiece, carrier;
        // state describes the immediate slot. A clamped workpiece can remain
        // in that slot while the entire assembly is in transit.
        public LocationState state,worldState;
        public double stateSince,transitSince;
        public int operation;
        public float x,y,z;
        public bool hasPosition;
        public float recordedX,recordedY,recordedZ;
        public bool hadPosition;
    }

    public sealed class Signal
    {
        public string Unit { get; internal set; }
        public string Slot { get; internal set; }
        public string Kind { get; internal set; }
        public string Item { get; internal set; }
        public double Deadline { get; internal set; }
        internal TimedAction Expiry;
    }

    [Serializable]
    public sealed class MachineState
    {
        public int id,phase;
        public string pallet;
    }

    public sealed class PalletOrder
    {
        enum Stage { Prepared, InProduction, Finished, Delivered }
        readonly Dictionary<string,Stage> items=new Dictionary<string,Stage>(StringComparer.Ordinal);
        readonly int capacity;
        public int Target {get;private set;}
        internal void Append(int count)
        {
            if(count<=0)throw new ArgumentOutOfRangeException(nameof(count));
            Target=checked(Target+count);
        }
        public double StartedAt {get;}
        public int Started {get;private set;}
        public int Delivered {get;private set;}
        public int Bound=>items.Count(item=>item.Value!=Stage.Delivered);
        public int InProgress=>Started-Delivered;
        public bool Complete=>Delivered==Target;

        internal PalletOrder(int target,int capacity,double startedAt){Target=target;this.capacity=capacity;StartedAt=startedAt;}

        public string CanPrepare(string id)
        {
            if(items.ContainsKey(id))return "该工件已登记在订单中";
            if(items.Count>=Target)return "订单投料名额已满";
            if(Bound>=capacity)return "在制托盘已达到 "+capacity+" 盘";
            return null;
        }

        public void Prepare(string id) => items.Add(id,Stage.Prepared);

        public bool CanAccept(string id) => items.TryGetValue(id,out var stage)
            && (stage==Stage.Prepared || stage==Stage.InProduction);

        public bool Accept(string id)
        {
            if(!items.TryGetValue(id,out var stage))return false;
            if(stage==Stage.Prepared){items[id]=Stage.InProduction;Started++;}
            return items[id]==Stage.InProduction;
        }

        public bool Finish(string id)
        {
            if(!items.TryGetValue(id,out var stage) || stage!=Stage.InProduction)return false;
            items[id]=Stage.Finished;
            return true;
        }

        public bool Release(string id)
        {
            if(!items.TryGetValue(id,out var stage))return false;
            if(stage==Stage.Prepared){items.Remove(id);return false;}
            if(stage!=Stage.Finished)return false;
            items[id]=Stage.Delivered;
            Delivered++;
            return true;
        }

        public bool IsFinished(string id) => items.TryGetValue(id,out var stage) && stage==Stage.Finished;
    }

    readonly SortedSet<TimedAction> events=new SortedSet<TimedAction>(Comparer<TimedAction>.Create((a,b)=>{
        int byTime=a.End.CompareTo(b.End);
        return byTime!=0?byTime:a.Sequence.CompareTo(b.Sequence);
    }));
    readonly Dictionary<string,ItemState> ledger=new Dictionary<string,ItemState>(StringComparer.Ordinal);
    readonly Dictionary<string,string> occupants=new Dictionary<string,string>(StringComparer.Ordinal);
    internal Action<ItemState> SampleWorldPosition;
    internal event Action<string> LocationChanged;
    internal string ExpectedAt(string slot)=>occupants.TryGetValue(slot,out var id)?id:null;
    public int RejectedWrites {get;private set;}
    public string FirstLedgerError {get;private set;}
    readonly Dictionary<int,MachineState> machines=new Dictionary<int,MachineState>();
    readonly LinkedList<Signal> signals=new LinkedList<Signal>();
    readonly Dictionary<string,LinkedListNode<Signal>> pendingSignals=new Dictionary<string,LinkedListNode<Signal>>(StringComparer.Ordinal);
    readonly Random random;
    long sequence;
    public double Now { get; private set; }
    public bool HasPendingActions=>events.Count>0;
    public PalletOrder Order {get;private set;}
    public bool Paused { get; set; }
    public event Action<TimedAction> ActionEnded;
    public event Action<Signal> SignalExpired;

    public FactorySimulationKernel(int seed) => random=new Random(seed);

    public int NextRandom(int max) => random.Next(max);

    public PalletOrder StartPalletOrder(int target,int capacity)
    {
        if(target<=0 || capacity<=0 || Order!=null)throw new InvalidOperationException("整盘订单配置无效或已启动");
        return Order=new PalletOrder(target,capacity,Now);
    }

    public TimedAction Schedule(string name,string subject,double duration,bool interruptible)
    {
        if(!double.IsFinite(duration) || duration<=0)throw new ArgumentOutOfRangeException(nameof(duration));
        var action=new TimedAction{Name=name,Subject=subject,Start=Now,Duration=duration,Interruptible=interruptible,Sequence=++sequence};
        events.Add(action);
        return action;
    }

    public bool Cancel(TimedAction action)
    {
        if(action==null || !action.Interruptible || !events.Remove(action))return false;
        action.StoppedAt=Now;
        action.State=ActionState.Cancelled;
        ActionEnded?.Invoke(action);
        return true;
    }

    public void Advance(double elapsed)
    {
        if(Paused || !double.IsFinite(elapsed) || elapsed<=0)return;
        double until=Now+elapsed;
        while(events.Count>0 && events.Min.End<=until && !Paused)Step();
        if(!Paused)Now=until;
    }

    // Stepping runs one scheduled event while the normal clock stays paused.
    public bool Step()
    {
        if(events.Count==0)return false;
        var action=events.Min;
        events.Remove(action);
        Now=action.End;
        action.State=ActionState.Completed;
        ObserveSignalExpiry(action);
        ActionEnded?.Invoke(action);
        return true;
    }

    internal ItemState Entry(string id)=>id!=null && ledger.TryGetValue(id,out var row)?row:null;

    internal string RejectWrite(string id,string reason)
    {
        RejectedWrites++;
        FirstLedgerError??=id+" / "+reason;
        return reason;
    }

    public string SetLocation(string id,string kind,string location,LocationState state,int operation=0,string fixture="",string workpiece="",bool exclusive=true,
        float x=0,float y=0,float z=0,bool hasPosition=false,string carrier="")
    {
        if(string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(kind) || operation<0 ||
            (state==LocationState.InPlace && string.IsNullOrWhiteSpace(location)))
            return RejectWrite(id,"对象、工序或位置无效");
        if(hasPosition && (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z)))
            return RejectWrite(id,"坐标无效");
        for(string parent=carrier;!string.IsNullOrEmpty(parent);parent=ledger[parent].carrier)
            if(parent==id || !ledger.ContainsKey(parent))return RejectWrite(id,"承载关系循环或承载对象未登记");
        ledger.TryGetValue(id,out var previous);
        if(previous!=null && (previous.kind!=kind || operation<previous.operation || operation>previous.operation+1))return RejectWrite(id,"对象类型或工序顺序无效");
        if(exclusive && state==LocationState.InPlace && occupants.TryGetValue(location,out var other) && other!=id)return RejectWrite(id,"目标位置已占用："+other);
        if(previous!=null && !string.IsNullOrEmpty(previous.location) && occupants.TryGetValue(previous.location,out var owner) && owner==id)occupants.Remove(previous.location);
        if(exclusive && state==LocationState.InPlace)occupants[location]=id;
        bool unchanged=previous!=null && previous.state==state && previous.location==location && previous.carrier==carrier;
        ledger[id]=new ItemState{id=id,kind=kind,location=location,state=state,operation=operation,fixture=fixture,workpiece=workpiece,carrier=carrier,
            stateSince=unchanged?previous.stateSince:Now,
            transitSince=state!=LocationState.InTransit?0:previous?.state==LocationState.InTransit?previous.transitSince:Now,
            x=x,y=y,z=z,hasPosition=hasPosition};
        if(!unchanged && exclusive)
        {
            if(previous!=null)LocationChanged?.Invoke(previous.location);
            LocationChanged?.Invoke(location);
        }
        return null;
    }

    ItemState CopyForSnapshot(ItemState i)
    {
        var copy=new ItemState{
            id=i.id,kind=i.kind,location=i.location,state=i.state,worldState=i.state,stateSince=i.stateSince,transitSince=i.transitSince,
            carrier=i.carrier,operation=i.operation,fixture=i.fixture,workpiece=i.workpiece,
            recordedX=i.x,recordedY=i.y,recordedZ=i.z,hadPosition=i.hasPosition,
            x=i.x,y=i.y,z=i.z,hasPosition=i.hasPosition
        };
        for(var parent=Entry(i.carrier);parent!=null;parent=Entry(parent.carrier))
            if(parent.state==LocationState.Unknown || copy.worldState==LocationState.InPlace)
                copy.worldState=parent.state;
        // Sample only the exported copy. A displaced object cannot overwrite its
        // expected location, bindings or recorded position by moving in Unity.
        SampleWorldPosition?.Invoke(copy);
        return copy;
    }

    public ItemState[] Snapshot()=>ledger.Values.OrderBy(i=>i.id,StringComparer.Ordinal).Select(CopyForSnapshot).ToArray();

    public int MachinePhase(int id,int fallback) => machines.TryGetValue(id,out var machine)?machine.phase:fallback;
    internal string MachinePallet(int id) => machines.TryGetValue(id,out var machine)?machine.pallet:null;

    public void SetMachinePhase(int id,int phase) => Machine(id).phase=phase;

    public bool ReserveMachine(int id,string pallet)
    {
        if(string.IsNullOrEmpty(pallet) || machines.Values.Any(machine=>machine.pallet==pallet))return false;
        var target=Machine(id);
        if(!string.IsNullOrEmpty(target.pallet))return false;
        target.pallet=pallet;
        return true;
    }

    public void ReleaseMachine(int id,string pallet)
    {
        if(machines.TryGetValue(id,out var machine) && machine.pallet==pallet)machine.pallet=null;
    }

    MachineState Machine(int id)
    {
        if(!machines.TryGetValue(id,out var machine))machines.Add(id,machine=new MachineState{id=id});
        return machine;
    }

    public MachineState[] MachineSnapshot()=>machines.Values.OrderBy(machine=>machine.id)
        .Select(machine=>new MachineState{id=machine.id,phase=machine.phase,pallet=machine.pallet}).ToArray();

    public bool Publish(string unit,string slot,string kind,string item,double timeout)
    {
        if(string.IsNullOrEmpty(unit) || string.IsNullOrEmpty(slot) || string.IsNullOrEmpty(item) || pendingSignals.ContainsKey(slot))return false;
        var expiry=Schedule("SignalExpired",slot,timeout,true);
        var signal=new Signal{Unit=unit,Slot=slot,Kind=kind,Item=item,Deadline=expiry.End,Expiry=expiry};
        pendingSignals.Add(slot,signals.AddLast(signal));
        return true;
    }

    public Signal Consume(string unit,string slot)
    {
        if(!pendingSignals.TryGetValue(slot,out var node) || node.Value.Unit!=unit)return null;
        RemoveSignal(node);
        Cancel(node.Value.Expiry);
        return node.Value;
    }

    public Signal NextSignal(string unit) => signals.FirstOrDefault(signal=>signal.Unit==unit);

    void RemoveSignal(LinkedListNode<Signal> node)
    {
        pendingSignals.Remove(node.Value.Slot);
        signals.Remove(node);
    }

    void ObserveSignalExpiry(TimedAction action)
    {
        if(action.State!=ActionState.Completed || !pendingSignals.TryGetValue(action.Subject,out var node) || node.Value.Expiry!=action)return;
        RemoveSignal(node);
        SignalExpired?.Invoke(node.Value);
    }
}
