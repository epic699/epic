using System;
using System.IO;
using System.Text.Json;
using static FactorySchedule;
var options=new JsonSerializerOptions{IncludeFields=true,UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow};
var data=JsonSerializer.Deserialize<Instance>(File.ReadAllText(args[0]),options);
var rule=int.TryParse(args[1],out int i)?Baselines()[i]:JsonSerializer.Deserialize<Rule>(args[1],options);
Console.WriteLine(JsonSerializer.Serialize(Run(data,rule),options));
