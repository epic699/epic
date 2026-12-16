using System;
using System.Linq;
using System.Collections.Generic;

// Pure data shared by the console and the isolated evaluator. Times in seconds.
public static class FactorySchedule
{
    // Seconds, rounded from the 12-part SPT calibration trace. Split times are design values.
    public const double Load=49,Store=16,Retrieve=34,Finish=47,ArmLeg=42,Pickup=8;
    // Additional one-way transfer on the bridge, estimated from the SPT trace.
    public const double RelayLeg=46;
    [Serializable] public class Option
    {
        public int machine,area;
        public double seconds,handling,setup;
        public bool relay;
        public double TransferCost()=>handling+(relay?2*RelayLeg:0);
    }
    [Serializable] public class Operation { public Option[] options; public double delta,handling; public bool prepare; }
    [Serializable] public class Job { public string id; public double arrival,due; public bool urgent; public Operation[] route; }
    [Serializable] public class Machine { public int id; public double busy; public bool offline; }
    [Serializable] public class Event { public double at; public string kind,job; public int machine; }
    [Serializable] public class Instance
    {
        public int seed;
        public bool liveRoute;
        public double origin;
        public Machine[] machines;
        public Job[] jobs;
        public Event[] events=Array.Empty<Event>();
    }
    // Bounded rule language. No user code, reflection, loops or IO.
    [Serializable] public class Rule
    {
        public string name,source,program;
        // Program grammar: feature operator feature [operator feature] : machine policy. Legacy rules use weights.
        const string Features="WNSUATFD";
        static readonly string[] Terms={"剩余工时","剩余工序","短工时","急单","等待订单","交期紧迫","机床稀缺","长工时"};
        public double Priority(Job j,int step,double seconds,double now,bool rush)
        {
            if(string.IsNullOrEmpty(program))
                return Score(j,j.route.Length-step,seconds)+(!j.urgent&&rush?urgent:0);
            double Feature(char token)
            {
                switch(token)
                {
                    case 'W':return j.route.Skip(step).Sum(o=>o.options.Min(x=>x.seconds))/3600;
                    case 'N':return j.route.Length-step;
                    case 'S':return 3600/(60+seconds);
                    case 'U':return rush||j.urgent?4:0;
                    case 'A':return (now-j.arrival)/3600;
                    case 'T':return 24/Math.Max(1,1+(j.due-now)/3600);
                    case 'F':return 4.0/j.route[step].options.Length;
                    default:return seconds/1800;
                }
            }
            double Apply(double a,char op,double b) {
            switch(op){case '+':return a+b;case '-':return a-b;case '*':return a*b;default:return a/(1+b);}
            }
            double value=Apply(Feature(program[0]),program[1],Feature(program[2]));
            return program.Length==7?Apply(value,program[3],Feature(program[4])):value;
        }
        public double Cost(Option o,double load)
        {
            if(string.IsNullOrEmpty(program)||program[program.Length-1]=='F')return o.seconds+o.TransferCost();
            return program[program.Length-1]=='L'?load:load+o.seconds+o.TransferCost();
        }
        public int shortest,earliest,remaining,urgent;
        public void Validate()
        {
            if(!string.IsNullOrEmpty(program))
            {
                if((program.Length!=5 && program.Length!=7)||
                    (program.Length==7 && (!"+-*/".Contains(program[3])||!Features.Contains(program[4])))||!Features.Contains(program[0])||!Features.Contains(program[2])||
                    program[0]==program[2]||!"+-*/".Contains(program[1])||program[program.Length-2]!=':'||!"FLB".Contains(program[program.Length-1])||
                    shortest!=0||earliest!=0||remaining!=0||urgent!=0)
                    throw new ArgumentException("Invalid scheduling program");
            }
            if(string.IsNullOrWhiteSpace(name)||name.Length>80||string.IsNullOrWhiteSpace(source)||
                new[]{shortest,earliest,remaining,urgent}.Any(x=>x<0||x>100)||
                (string.IsNullOrEmpty(program)&&shortest+earliest+remaining+urgent==0))throw new ArgumentException("Invalid weights or rule identity");
        }
        public double Score(Job j,int left,double duration) =>
            (j.urgent?urgent:0)+remaining*left-shortest*duration/60-earliest*j.due/3600;
        string Expression()
        {
            string value=Terms[Features.IndexOf(program[0])];
            for(int i=1;i<program.Length-2;i+=2)
            {
                string rhs=Terms[Features.IndexOf(program[i+1])];
                value=program[i]=='/'?$"({value} / (1 + {rhs}))":$"({value} {program[i]} {rhs})";
            }
            return value;
        }
        public string Explain()=>!string.IsNullOrEmpty(program)?
            $"{name} · {source}    {Expression()}    /    {(program[program.Length-1]=='F'?"最快机床":program[program.Length-1]=='L'?"累计负载最低":"累计负载与工时之和最低")}" : $"{name} · {source}   加急 × {urgent} + 剩余工序 × {remaining} − 工时(分) × {shortest} − 交期(时) × {earliest}   /   空闲机中优先短工时";
    }
    public static Rule[] Baselines()=>new[]{
        new Rule{name="SPT-v1",source="人工",shortest=1},
        new Rule{name="EDD-v1",source="人工",earliest=1},
        new Rule{name="MOR-v1",source="人工",remaining=1},
        new Rule{name="急单优先-v1",source="人工",urgent=1}};

    // Every contender uses exactly the same order, machine state and simulation clock.
    [Serializable] public sealed class Review
    {
        public List<Result> BaselinePlans;
        public List<Result> Candidates=new();
        public Result Baseline;
        public Result Winner;
        public int Rejected;
        public Review(Instance input,IEnumerable<Rule> library)
        {
            BaselinePlans=Baselines().Select(rule=>Run(input,rule)).ToList();
            Baseline=BaselinePlans.Where(r=>r.waiting.Length==0).OrderBy(r=>r.makespan).FirstOrDefault();
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(var rule in library)
            {
                if(Candidates.Count>=20)break;
                if(rule==null){Rejected++;continue;}
                if(string.IsNullOrEmpty(rule.program))continue;
                try
                {
                    rule.Validate();
                    if(!seen.Add(rule.program))continue;
                    var plan=Run(input,rule);
                    if(plan.waiting.Length==0)Candidates.Add(plan);
                    else Rejected++;
                }
                catch(ArgumentException){Rejected++;}
            }
            Candidates=Candidates.OrderBy(plan=>plan.makespan).ToList();
            var challenger=Candidates.FirstOrDefault();
            Winner=challenger!=null && (Baseline==null || challenger.makespan<Baseline.makespan-.001)
                ? challenger : Baseline;
        }
    }
    [Serializable] public class Bar
    {
        public string job;
        public int machine,step;
        public double start,end,plan,actual,probability,handling;
        public string[] candidates;
        public double[] probabilities;
    }
    [Serializable] public class Result
    {
        public Rule rule;
        public double makespan,planned,actual,utilization;
        public List<Bar> bars=new List<Bar>();
        public List<string> log=new List<string>();
        public string[] waiting;
    }
    class Resource
    {
        public bool down,busy;
        public FactorySimulationKernel.TimedAction timer;
        public double left,load;
        public Bar bar;
        public Action finish;
    }
    public static Result Run(Instance input,Rule rule)
    {
        rule.Validate();
        var clock=new FactorySimulationKernel(input.seed);
        var result=new Result{rule=rule};
        var machines=input.machines.ToDictionary(m=>m.id,m=>new Resource{down=m.offline,load=m.busy});
        var jobs=input.jobs.ToDictionary(j=>j.id,StringComparer.Ordinal);
        var index=jobs.Keys.ToDictionary(k=>k,k=>0);
        var ready=new HashSet<string>();
        var held=new HashSet<string>();
        var urgent=jobs.Values.ToDictionary(j=>j.id,j=>j.urgent);
        var callbacks=new Dictionary<FactorySimulationKernel.TimedAction,Action>();
        clock.ActionEnded+=e=>{if(callbacks.Remove(e,out var f))f();};
        void Log(string s)=>result.log.Add(FormattableString.Invariant($"{clock.Now:R} {s}"));
        FactorySimulationKernel.TimedAction After(double t,string kind,string id,Action f)
        {
            if(t==0){f();return null;}
            var e=clock.Schedule(kind,id,t,true);
            callbacks.Add(e,f);
            return e;
        }
        foreach(var m in input.machines)
        {
            var r=machines[m.id];
            if(m.busy>0)
            {
                r.busy=true;
                r.finish=()=>r.busy=false;
                r.timer=After(m.busy,"Release",m.id.ToString(),r.finish);
            }
        }
        foreach(var j in input.jobs)
        {
            if(j.route.Length==0||j.route.Any(o=>o.options.Length==0||o.options.Any(x=>
                !machines.ContainsKey(x.machine)||x.seconds<=0||x.seconds+o.delta<=0)))
                throw new ArgumentException("Invalid route "+j.id);
            After(j.arrival,"Arrival",j.id,()=>{ready.Add(j.id);Log("arrival "+j.id);});
        }
        foreach(var ev in input.events.OrderBy(e=>e.at))
            After(ev.at,ev.kind,ev.job??ev.machine.ToString(),()=>{
                Log(ev.kind+" "+(ev.job??ev.machine.ToString()));
                switch(ev.kind)
                {
                    case "hold": case "release": case "urgent":
                        if(!jobs.ContainsKey(ev.job))throw new ArgumentException("Unknown job");
                        if(ev.kind=="hold")held.Add(ev.job);
                        else if(ev.kind=="release")held.Remove(ev.job);
                        else urgent[ev.job]=true;
                        break;
                    case "down": case "up":
                        var r=machines[ev.machine];
                        r.down=ev.kind=="down";
                        if(r.down && r.busy && r.timer!=null && r.timer.End>clock.Now)
                        {
                            r.left=r.timer.End-clock.Now;
                            callbacks.Remove(r.timer);
                            clock.Cancel(r.timer);
                            r.timer=null;
                            Log("pause "+r.bar?.job+" remaining="+r.left);
                        }
                        else if(!r.down && r.busy && r.timer==null)
                            r.timer=After(r.left,"Resume",ev.machine.ToString(),r.finish);
                        break;
                    default:throw new ArgumentException("Unknown event");
                }
            });
        double operatorFree=0;
        var bookings=new Dictionary<string,List<(double start,double end)>>();
        var pallets=new Dictionary<string,string>();
        double Reserve(double earliest,double duration,params string[] resources)
        {
            double start=earliest;
            // Future returns must not prevent earlier work in a free gap.
            foreach(var key in resources)if(!bookings.ContainsKey(key))bookings[key]=new List<(double,double)>();
            double before;
            do
            {
                before=start;
                foreach(var key in resources)
                foreach(var slot in bookings[key])
                    if(start<slot.end && start+duration>slot.start)start=slot.end;
            }while(start>before);
            foreach(var key in resources)bookings[key].Add((start,start+duration));
            return start+duration;
        }
        while(true)
        {
            var pool=ready.Where(id=>!held.Contains(id) && (!input.liveRoute || pallets.ContainsKey(id) || pallets.Count<2)).Select(id=>{
                var j=jobs[id];
                var op=j.route[index[id]];
                var pick=op.options.Where(o=>!machines[o.machine].busy&&!machines[o.machine].down)
                    .OrderBy(o=>rule.Cost(o,machines[o.machine].load)).ThenBy(o=>o.seconds).ThenBy(o=>o.machine).FirstOrDefault();
                return new {j,op,pick,score=pick==null?0:rule.Priority(j,index[id],pick.seconds+pick.TransferCost(),clock.Now,urgent[id])};
            }).Where(x=>x.pick!=null)
              .OrderByDescending(x=>input.liveRoute && !x.op.prepare)
              .ThenByDescending(x=>x.score).ThenBy(x=>x.j.arrival)
              .ThenBy(x=>x.j.id,StringComparer.Ordinal).ToArray();
            if(pool.Length==0)
            {
                if(!clock.HasPendingActions)break;
                if(ready.Count>0)Log("wait: held, busy or unavailable");
                clock.Step();
                clock.Advance(double.Epsilon); // drain simultaneous events at this timestamp
                continue;
            }
            var win=pool[0];
            if(win.pick.handling<0 || double.IsNaN(win.pick.handling) || double.IsInfinity(win.pick.handling) || win.op.handling<0 || double.IsNaN(win.op.handling) || double.IsInfinity(win.op.handling))
                throw new ArgumentException("Invalid handling time");
            var id=win.j.id;
            var m=win.pick.machine;
            var same=pool.Where(x=>x.pick.machine==m && (!input.liveRoute || x.op.prepare==win.op.prepare)).ToArray();
            var weights=same.Select(x=>Math.Exp(x.score-win.score)).ToArray();
            double sum=weights.Sum();
            var bar=new Bar{job=id,machine=m,step=index[id]+1,start=clock.Now,handling=win.op.handling+win.pick.handling,plan=win.pick.seconds,
                actual=win.pick.seconds+win.op.delta,probability=1/sum,
                candidates=same.Select(x=>x.j.id).ToArray(),probabilities=weights.Select(w=>w/sum).ToArray()};
            ready.Remove(id);
            result.bars.Add(bar);
            Log("start "+id+" M"+m);
            var resource=machines[m];
            resource.load+=win.pick.seconds;
            resource.busy=true;
            resource.bar=bar;
            resource.finish=()=>{
                resource.busy=false;
                bar.end=clock.Now;
                Log("end "+id+" M"+m);
                result.makespan=clock.Now;
                result.actual+=bar.actual;
                result.planned+=bar.plan;
                if(++index[id]<win.j.route.Length)ready.Add(id);
                else pallets.Remove(id);
            };
            if(input.liveRoute)
            {
                // Reserve each leg separately. The cart can leave during a cut.
                if(!pallets.TryGetValue(id,out var pallet))
                    pallets[id]=pallet=pallets.ContainsValue("P1")?"P2":"P1";
                string robot="arm"+win.pick.area, dock="dock"+win.pick.area;
                double t=clock.Now;
                if(win.op.prepare)
                {
                    t=Reserve(t,Load-18,"operator","hoist",pallet);
                    t=Reserve(t,18,"operator","cart","inlet",pallet);
                    t=Reserve(t,Store,"stacker","inlet",pallet);
                    t=Reserve(t,Retrieve-12,"stacker","outlet",pallet);
                    t=Reserve(t,12,"operator","cart","outlet",pallet);
                }
                t=Reserve(t,bar.handling,"operator","cart",dock,pallet);
                double leg=ArmLeg+(win.pick.relay?RelayLeg:0);
                t=Reserve(t,leg,robot,dock,pallet);
                t=Reserve(t,win.pick.setup+bar.actual,pallet);
                t=Reserve(t,leg,robot,dock,pallet);
                t=Reserve(t,Pickup,"operator","cart",dock,pallet);
                if(index[id]+1==win.j.route.Length)
                {
                    t=Reserve(t,bar.handling,"operator","cart",pallet);
                    t=Reserve(t,Finish,"operator","hoist","rack",pallet);
                }
                bar.handling=t-clock.Now-bar.actual;
                resource.timer=After(t-clock.Now,"Operation",id,resource.finish);
                continue;
            }
            double wait=bar.handling>0?Math.Max(0,operatorFree-clock.Now):0;
            if(bar.handling>0)operatorFree=clock.Now+wait+bar.handling;
            resource.timer=After(wait+bar.handling+bar.actual,"Operation",id,resource.finish);
        }
        result.waiting=input.jobs.Where(j=>index[j.id]<j.route.Length).Select(j=>j.id).ToArray();
        if(result.waiting.Length>0)Log("wait: no feasible machine or manual hold");
        if(result.makespan>0)result.utilization=result.actual/(machines.Count*result.makespan);
        return result;
    }
}
