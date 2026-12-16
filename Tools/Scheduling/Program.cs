using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using static FactorySchedule;
var options=new JsonSerializerOptions{IncludeFields=true,UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow};
if(args[0]=="--review" || args[0]=="--paired")
{

    using var archive=JsonDocument.Parse(File.ReadAllText(args[2]));
    Rule ReadRule(JsonElement entry)
    {
        try
        {
            return entry.GetProperty("rule").Deserialize<Rule>(options);
        }
        catch(Exception e) when(e is System.Collections.Generic.KeyNotFoundException or InvalidOperationException or JsonException)
        {
            return null;
        }
    }
    var pool=archive.RootElement.GetProperty("library").EnumerateArray().Select(ReadRule).ToArray();
    if(args[0]=="--paired")
    {
        // Only the route, order and nominal processing times are available at decision time.
        foreach(var line in File.ReadLines(args[1]))
        {
            var actual=JsonSerializer.Deserialize<Instance>(line,options);
            var forecast=JsonSerializer.Deserialize<Instance>(line,options);
            forecast.events=Array.Empty<FactorySchedule.Event>();
            foreach(var job in forecast.jobs)
                foreach(var step in job.route)step.delta=0;
            var test=new Review(forecast,pool);
            double Replay(Rule strategy)
            {
                var result=Run(actual,strategy);
                if(result.waiting.Length>0)throw new InvalidDataException("Incomplete replay");
                return result.makespan;
            }
            Console.WriteLine(JsonSerializer.Serialize(new {
                actual.seed,baseline=test.Baseline.rule.name,selected=test.Winner.rule.name,
                reference=Replay(test.Baseline.rule),reviewed=Replay(test.Winner.rule),
                fixedSW=Replay(new Rule{name="SW",source="manual",program="S*W:F"})
            }));
        }
        return;
    }
    var snapshot=JsonSerializer.Deserialize<Instance>(File.ReadAllText(args[1]),options);
    var review=new Review(snapshot,pool);
    object Summary(Result p)=>p==null?null:new {p.rule,p.makespan,first=p.bars.FirstOrDefault()?.job};
    Console.WriteLine(JsonSerializer.Serialize(new {
        baseline=Summary(review.Baseline),winner=Summary(review.Winner),
        candidates=review.Candidates.Select(Summary),rejected=review.Rejected
    },options));
    return;
}
if(args[0]=="--batch")
{
    var rules=JsonSerializer.Deserialize<Rule[]>(File.ReadAllText(args[1]),options);
    foreach(var ruleItem in rules)ruleItem.Validate();
    foreach(var path in File.ReadLines(args[2]))
    {
        var input=JsonSerializer.Deserialize<Instance>(File.ReadAllText(path),options);
        var times=Array.ConvertAll(rules,r=>{
            var plan=Run(input,r);
            if(plan.waiting.Length>0)throw new InvalidDataException(path);
            return plan.makespan;
        });
        Console.WriteLine(JsonSerializer.Serialize(times));
    }
    return;
}
var data=JsonSerializer.Deserialize<Instance>(File.ReadAllText(args[0]),options);
var rule=int.TryParse(args[1],out int i)?Baselines()[i]:JsonSerializer.Deserialize<Rule>(args[1],options);
Console.WriteLine(JsonSerializer.Serialize(Run(data,rule),options));
