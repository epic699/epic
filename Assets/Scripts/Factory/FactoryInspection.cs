using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using State=FactorySimulationKernel.LocationState;

// Read the world after all socket followers have moved. Never use the live
// position in Snapshot() or Occupant as evidence of physical presence.
[DefaultExecutionOrder(900)]
public sealed class FactoryInspection : MonoBehaviour
{
    [Serializable]
    public class Finding
    {
        public string kind,slot,item,workpiece,job,detail;
        public Vector3 expected,actual;
        public bool observed;
        public double since;
        public float metres,degrees;
    }

    [Min(1)] public float transitLimit=120;
    public int LastHeartbeat {get;private set;}
    public int Count=>open.Count;
    public int Detected {get;private set;}
    public int Corrected {get;private set;}
    public int FullScans {get;private set;}
    public int CommandFailures {get;private set;}
    public string LastCommandFailure {get;private set;}
    public Finding[] Findings=>open.Values.ToArray();
    readonly Dictionary<string,Finding> open=new Dictionary<string,Finding>();
    readonly HashSet<string> dirty=new HashSet<string>(),sampled=new HashSet<string>(),seen=new HashSet<string>();
    readonly Dictionary<string,FactoryItemSocket> slots=new Dictionary<string,FactoryItemSocket>();
    readonly HashSet<string> fixedSlots=new HashSet<string>();
    readonly List<string> cleared=new List<string>();
    FactoryProductionLine line;
    double criticalAt,rackAt,fullAt;
    bool scanning;
    const string Transit="在途",Loose="现场";

    internal void Initialize(FactoryProductionLine owner)
    {
        line=owner;
        LastHeartbeat=Time.frameCount;
        line.Simulation.LocationChanged+=Dirty;
    }
    void Dirty(string id){if(!string.IsNullOrEmpty(id))dirty.Add(id);}
    void OnDestroy(){if(line && line.Simulation!=null)line.Simulation.LocationChanged-=Dirty;}

    void LateUpdate()
    {
        if(!line || line.Failed)return;
        double now=line.Simulation.Now;
        if(now>=criticalAt || now>=rackAt || now>=fullAt || dirty.Count!=0)
            Scan(now>=fullAt);
        LastHeartbeat=Time.frameCount;
    }

    public bool Blocked(FactoryCarryable item)
    {
        if(!item || Count==0)return false;
        var row=line.Simulation.Entry(item.ItemId);
        foreach(var issue in open.Values)
            if(issue.item==item.ItemId || issue.workpiece==item.ItemId || issue.slot==row?.location ||
                (item.Cargo && (issue.workpiece==item.Cargo.ItemId || issue.item==item.Cargo.ItemId)))return true;
        return false;
    }

    public bool SlotBlocked(string id)
    {
        foreach(var issue in open.Values)if(issue.slot==id)return true;
        return false;
    }

    void Discover()
    {
        slots.Clear();
        foreach(var socket in FindObjectsByType<FactoryItemSocket>(FindObjectsInactive.Include,FindObjectsSortMode.None))
        {
            if(socket.gameObject.scene!=line.gameObject.scene)continue;
            var parent=socket.Owner;
            if(parent && !Registered(parent))continue;
            // Keep stowed tray sockets in the scan set so the next slot change
            // resumes inspection immediately, even after a full inventory scan.
            if(!socket.isActiveAndEnabled && !(parent && parent.IsStowed))continue;
            if(!slots.TryAdd(socket.SlotId,socket))throw new InvalidOperationException("重复槽位 "+socket.SlotId);
            if(!parent)fixedSlots.Add(socket.SlotId);
        }
        foreach(var id in fixedSlots)
            if(!slots.ContainsKey(id))throw new InvalidOperationException("固定槽位不可用 "+id);
        foreach(var issue in open.Values)
            if(!slots.ContainsKey(issue.slot))sampled.Add(issue.slot);
        FullScans++;
    }

    bool Registered(FactoryCarryable item)=>line.RegisteredItems.TryGetValue(item.ItemId,out var original) && original==item;

    // Recheck immediately before consuming a tray. Periodic scans still run even
    // when no command has been submitted and no object has reported a change.
    public void ScanNow()
    {
        // A second transfer may request a readback before LateUpdate this frame.
        // Use the normal guarded follower, which preserves external displacement.
        if(line)foreach(var item in line.RegisteredItems.Values)
            if(item && item.isActiveAndEnabled)item.SyncSocketPose();
        Scan(true);
    }
    void Scan(bool full)
    {
        if(scanning || !line || line.Failed)return;
        scanning=true;
        try
        {
            double now=line.Simulation.Now;
            bool critical=full || now>=criticalAt, rack=full || now>=rackAt;
            if(critical)criticalAt=now+.8;
            if(rack)rackAt=now+5;
            seen.Clear();
            sampled.Clear();
            if(full){Discover();fullAt=now+30;}
            var physical=FindObjectsByType<FactoryCarryable>();
            foreach(var pair in slots)
            {
                var id=pair.Key;
                if(!dirty.Contains(id) && !(id.StartsWith("WH-RACK-",StringComparison.Ordinal)?rack:critical))continue;
                sampled.Add(id);
                var socket=pair.Value;
                if(!socket)throw new InvalidOperationException("槽位已丢失 "+id);
                var owner=socket.Owner;
                if(owner && owner.IsStowed && socket.enabled && socket.gameObject.activeSelf)continue;
                if(!socket.isActiveAndEnabled)throw new InvalidOperationException("槽位已停用 "+id);
                CheckSlot(socket,physical);
            }
            sampled.Add(Transit);
            foreach(var pair in line.RegisteredItems)
            {
                var row=line.Simulation.Entry(pair.Key);
                if(row==null)continue;
                if(row.state==State.InTransit && now-row.transitSince>=transitLimit)
                    Report(Transit,"滞留",pair.Key,pair.Value,Vector3.zero,0,0,row.location+" · "+(now-row.transitSince).ToString("F1")+" 秒");
                if(full && row.state==State.InPlace && row.location.StartsWith("scene/",StringComparison.Ordinal)
                    && (!pair.Value || !pair.Value.isActiveAndEnabled))
                    Report(Loose,"缺失",pair.Key,null,new Vector3(row.x,row.y,row.z),0,0,"场景物品不可见");
            }
            if(full)
            {
                sampled.Add(Loose);
                foreach(var item in physical)
                    if(Visible(item) && !Registered(item) && !seen.Contains("extra/"+item.GetEntityId()))
                        Report(Loose,"多出",item.ItemId,item,item.transform.position,0,0,"未登记物品","extra/"+item.GetEntityId());
            }
            dirty.Clear();
            cleared.Clear();
            foreach(var pair in open)
                if(sampled.Contains(pair.Value.slot) && !seen.Contains(pair.Key))cleared.Add(pair.Key);
            foreach(var key in cleared)
            {
                var issue=open[key];
                line.Record("InspectionCleared","Inspection",issue.item,JsonUtility.ToJson(issue));
                open.Remove(key);
            }
            UpdateHolds();
        }
        catch(Exception ex){line.Halt("独立巡检失效："+ex.Message);}
        finally{scanning=false;}
    }

    bool Visible(FactoryCarryable item)=>item && item.isActiveAndEnabled && item.gameObject.scene==line.gameObject.scene;
    void CheckSlot(FactoryItemSocket socket,FactoryCarryable[] physical)
    {
        var id=socket.SlotId;
        string expected=line.Simulation.ExpectedAt(id);
        FactoryCarryable target=null;
        if(expected!=null)line.RegisteredItems.TryGetValue(expected,out target);
        int others=0;
        foreach(var other in physical)
        {
            if(!Visible(other) || other==target || !socket.Accepts(other) || socket.transform.IsChildOf(other.transform))continue;
            var row=Registered(other)?line.Simulation.Entry(other.ItemId):null;
            if(row!=null && row.state==State.InTransit)continue;
            var pose=socket.Placement(other);
            float distance=Vector3.Distance(other.transform.position,pose.position);
            if(distance>socket.PositionTolerance)continue;
            // The fork and a rack seat overlap during handoff. Count the load
            // only once if its physical pose satisfies the assigned seat.
            if(row!=null && row.location!=id && slots.TryGetValue(row.location,out var assigned) &&
                assigned && assigned.isActiveAndEnabled && assigned.AlignmentError(other)==null)continue;
            others++;
            Report(id,"多出",other.ItemId,other,pose.position,distance,Quaternion.Angle(other.transform.rotation,pose.rotation),
                "该物品未登记在此槽位","extra/"+other.GetEntityId());
        }
        if(expected==null)return;
        if(!Visible(target))
        {
            Report(id,"缺失",expected,null,socket.transform.position,0,0,"实际场景中未找到物品");
            return;
        }
        var wanted=socket.Placement(target);
        float metres=Vector3.Distance(target.transform.position,wanted.position);
        float degrees=Quaternion.Angle(target.transform.rotation,wanted.rotation);
        if(metres<=socket.PositionTolerance && degrees<=socket.AngleTolerance)return;
        // Small errors of a uniquely mounted load may be corrected. Never pull
        // a missing tray back from another slot or overwrite a competing load.
        if(others==0 && socket.AutoAlign && target.MountedIn==socket && socket.Occupant==target &&
            metres<=2*socket.PositionTolerance && degrees<=2*socket.AngleTolerance &&
            (!target.TryGetComponent<Rigidbody>(out var body) || body.isKinematic))
        {
            target.transform.SetPositionAndRotation(wanted.position,wanted.rotation);
            if(socket.AlignmentError(target)==null)
            {
                Corrected++;
                line.Record("InspectionCorrected","Inspection",expected,$"{id} 自动复位 {metres:F3} m / {degrees:F1}°");
                return;
            }
        }
        Report(id,metres>Mathf.Max(.25f,4*socket.PositionTolerance)?"缺失":"错位",
            expected,target,wanted.position,metres,degrees,"实际位姿超出槽位容差");
    }

    void Report(string slot,string kind,string id,FactoryCarryable item,Vector3 expected,float distance,float angle,string detail,string key=null)
    {
        key??=slot+"/"+id;
        seen.Add(key);
        var row=line.Simulation.Entry(id);
        string part=row?.kind=="RawMaterial"?id:row?.workpiece;
        if(row?.kind=="Cart" && item && item.Cargo)part=line.Simulation.Entry(item.Cargo.ItemId)?.workpiece;
        line.RegisteredItems.TryGetValue(part??"",out var material);
        var job=line.Dispatch?.Find(material);
        bool first=!open.TryGetValue(key,out var issue) || issue.kind!=kind || issue.slot!=slot;
        if(first)
        {
            issue=new Finding{kind=kind,item=id,since=line.Simulation.Now};
            open[key]=issue;
            Detected++;
        }
        issue.job=job?.Code;
        issue.slot=slot;
        issue.workpiece=part;
        issue.expected=expected;
        issue.observed=Visible(item);
        issue.actual=issue.observed?item.transform.position:Vector3.zero;
        issue.metres=distance;
        issue.degrees=angle;
        issue.detail=detail;
        if(first)line.Record("InspectionDeviation","Inspection",id,JsonUtility.ToJson(issue),false);
    }

    void UpdateHolds()
    {
        if(line.Dispatch==null)return;
        foreach(var ticket in line.Dispatch.Tickets)
        foreach(var job in ticket.Jobs)
        {
            if(!job.Material || job.Claimed)continue;
            bool hold=Blocked(job.Material) || Blocked(job.Tray);
            if(hold==job.Suspended)continue;
            job.Suspended=hold;
            if(hold)
            {
                line.Record("OrderSuspended","Inspection",job.Code,job.Material.ItemId,false);
                line.Record("RescheduleRequested","Inspection",job.Code,"巡检挂起，暂时排除该工单",false);
            }
            else line.Record("OrderResumed","Inspection",job.Code,"现场复核通过，解除挂起");
        }
    }

    internal void CommandFailed(FactoryCommandChannel.Receipt command)
    {
        if(line.Failed)return;
        if(command.Command=="MachineClamp")CommandFailures++;
        LastCommandFailure=command.Reason;
        line.Record("InspectionReadbackFailed","Command",command.Subject,"#"+command.Number+" "+command.Reason,false);
        if(command.Command=="MachineClamp" || command.Command=="DeliverPallet" || command.Command=="WarehouseOut")
            line.Record("RescheduleRequested","Command",command.Subject,command.Reason,false);
        fullAt=0;
    }

    bool expanded;
    public void Locate(int index)
    {
        selected=index;
        expanded=true;
        line.GetComponent<DirectFactoryControls>()?.ShowMonitor(false);
    }
    int selected;
    Font font;
    void Update()
    {
        var keyboard=Keyboard.current;
        if(keyboard==null)return;
        if(keyboard.f10Key.wasPressedThisFrame)
        {
            if(DirectFactoryControls.ConsoleVisible)line.GetComponent<DirectFactoryControls>()?.ShowMonitor(!DirectFactoryControls.MonitorVisible);
            else expanded=!expanded;
        }
        if(!expanded || DirectFactoryControls.ConsoleVisible)return;
        if(keyboard.rightBracketKey.wasPressedThisFrame)selected++;
        if(keyboard.leftBracketKey.wasPressedThisFrame)selected--;
        if(keyboard.iKey.wasPressedThisFrame)ScanNow();
    }
    void OnGUI()
    {
        if(!line || Application.isBatchMode || DirectFactoryControls.ConsoleVisible || (!expanded && Count==0 && line.ControlError==null))return;
        if(!font)font=Font.CreateDynamicFontFromOSFont("Microsoft YaHei",20);
        GUI.depth=-100;
        float w=Mathf.Min(Screen.width-20,610);
        var panel=new Rect(10,78,w,expanded?168:52);
        GUI.BeginGroup(new Rect(0,Screen.width/1920f*86-78,Screen.width,Screen.height));
        FactoryGUI.Panel(panel);
        string status=line.Failed?"已停线":line.ControlError!=null?"通信中断":Count==0?"正常":"报警";
        GUI.Label(new Rect(24,88,w-22,30),$"独立巡检  {status}    偏差 {Count}    待处置 {Count}     F10 详情",FactoryGUI.Text(font,18));
        if(!expanded){GUI.EndGroup();return;}
        string summary=$"全量盘点 {FullScans} 次    自动复位 {Corrected} 次    夹紧失败 {CommandFailures} 次";
        GUI.Label(new Rect(24,117,w-22,26),summary,FactoryGUI.Text(font,15));
        if(Count>0)
        {
            selected=(selected%Count+Count)%Count;
            var issue=open.Values.ElementAt(selected);
            string id=issue.slot.Length>28?issue.slot.Substring(issue.slot.LastIndexOf('/')+1):issue.slot;
            GUI.Label(new Rect(24,144,w-22,25),$"{selected+1}/{Count}   {issue.kind}   {id}   {issue.job}   {issue.metres:F3} m / {issue.degrees:F1}°",FactoryGUI.Text(font,16));
            GUI.Label(new Rect(24,171,w-22,25),issue.item.Substring(issue.item.LastIndexOf('/')+1)+"   "+issue.detail,FactoryGUI.Text(font,15));
            var camera=Camera.main;
            if(camera && issue.slot!=Transit)
            {
                Vector3 point=camera.WorldToScreenPoint(issue.expected);
                if(point.z>0)GUI.Label(new Rect(point.x-5,Screen.height-point.y-30,210,30),"▼ "+id,FactoryGUI.Text(font,18));
            }
        }
        else GUI.Label(new Rect(24,150,w-22,45),line.Failed?line.Task:LastCommandFailure!=null?"上次回读失败  "+LastCommandFailure:
            "关键位 0.8 秒    货位 5 秒    全量 30 秒    在途超时 "+transitLimit+" 秒",FactoryGUI.Text(font,15));
        GUI.Label(new Rect(24,205,w-22,25),"[  ] 切换偏差     I 立即复核     F10 收起",FactoryGUI.Text(font,14,true));
        GUI.EndGroup();
    }
}
