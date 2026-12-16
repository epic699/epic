using System;
using System.IO;
using System.Text.Json;
using static FactorySchedule;
var options=new JsonSerializerOptions{IncludeFields=true,UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow};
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
