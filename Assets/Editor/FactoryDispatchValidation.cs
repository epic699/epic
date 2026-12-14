using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
public static class FactoryDispatchValidation
{
    const string Key="EPIC.Dispatch.Test";
    const string Report="ValidationReports/dispatch.txt";
    static FactoryProductionLine line;
    static FactoryPalletTransfer work;
    static FactoryCarryable cart;
    static FactoryCarryable[] trays,raw;
    static FactoryItemSocket[] platforms;
    static Transform[] docks;
    static FactoryMachineStation[] cnc;
    static FactoryItemSocket bench;
    static int step;
    static double start;
    static bool background;
    static int frameRate;
    static bool busy;
    static FactoryDispatchValidation()=>EditorApplication.update+=Tick;
    public static void Start()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode)return;
        Directory.CreateDirectory("ValidationReports");
        File.WriteAllText(Report,"starting");
        SessionState.SetBool(Key,true);
        EditorApplication.EnterPlaymode();
    }
    static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    static void Tick()
    {
        if(!SessionState.GetBool(Key,false) || !EditorApplication.isPlaying || EditorApplication.isCompiling)return;
        EditorApplication.QueuePlayerLoopUpdate();
        if(busy)return;
        line=UnityEngine.Object.FindAnyObjectByType<FactoryProductionLine>();
        if(!line || line.Log==null)return;
        background=Application.runInBackground;
        frameRate=Application.targetFrameRate;
        Application.runInBackground=true;
        Application.targetFrameRate=120;
        WorkflowTiming.ValidationStep=.08f;
        WorkflowTiming.SetPlaybackSpeed(3);
        foreach(var cam in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None))cam.enabled=false;
        step=0;
        busy=true;
        start=EditorApplication.timeSinceStartup;
        line.FrameCompleted+=Advance;
    }
    static void Prepare(int i,FactoryMachineStation station)
    {
        var t=trays[i];
        t.SetHeld(true);
        Check(bench.TryMount(t),"bench");
        raw[i].SetHeld(true);
        Check(t.LoadSocket.TryMount(raw[i]),"clamp");
        Check(line.Dispatch.Assign(line.Dispatch.Find(raw[i]),station),"assign");
        t.SetHeld(true);
    }
    static void Send(int i,int area)
    {
        var t=trays[i];
        var p=platforms[area].Placement(t);
        t.transform.SetPositionAndRotation(p.position,p.rotation);
        Check(work.TryDock(t),"hand delivery "+work.Status);
    }
    static void Claim(int i)
    {
        var t=trays[i];
        Check(raw[i].ProductVisual && raw[i].IsFinishedPart && raw[i].Operation==1,"product");
        t.SetHeld(true);
        Check(bench.TryMount(t),"return bench");
        raw[i].SetHeld(true);
        Check(raw[i].IsHeld && line.Dispatch.Find(raw[i]).Claimed,"claim");
        raw[i].transform.position=new Vector3(8+i*.2f,1,-6);
        raw[i].SetHeld(false);
        t.SetHeld(true);
        t.transform.position=new Vector3(8+i*2,1,-5);
        t.SetHeld(false);
    }
    static void Advance()
    {
        try
        {
            Check(!line.Failed && EditorApplication.timeSinceStartup-start<125,"timeout/line "+line.Task);
            Check(!work || !work.CanRecover,"unexpected hold");
            switch(step)
            {
                case 0:
                    work=UnityEngine.Object.FindAnyObjectByType<FactoryPalletTransfer>();
                    bench=UnityEngine.Object.FindAnyObjectByType<FactoryFixtureBench>().TraySocket;
                    var items=UnityEngine.Object.FindObjectsByType<FactoryCarryable>(FindObjectsSortMode.None);
                    cart=items.First(x=>x.groundOnly && x.LoadSocket);
                    trays=items.Where(x=>!x.groundOnly && x.LoadSocket).Take(3).ToArray();
                    raw=items.Where(x=>x.Kind==FactoryCarryable.ItemKind.RawMaterial).Take(3).ToArray();
                    var so=new SerializedObject(work);
                    platforms=new[]{1,2}.Select(i=>((Transform)so.FindProperty("area"+i+".rawSlot").objectReferenceValue).GetComponent<FactoryItemSocket>()).ToArray();
                    docks=new[]{1,2}.Select(i=>(Transform)so.FindProperty("area"+i+".dock").objectReferenceValue).ToArray();
                    // Exercise both work areas and the far relay independent of display numbers.
                    cnc=line.AllStations.OrderBy(work.AreaOf).ThenBy(s=>s.machine.carriage.position.z).ToArray();
                    Check(cnc.Length==7 && cnc.Take(3).All(s=>work.AreaOf(s)==1) &&
                        cnc.Skip(3).All(s=>work.AreaOf(s)==2),"unexpected station layout");
                    line.SetFaultExercise(false);
                    Check(line.StartOrder("DispatchTest"),line.LastCommandMessage);
                    Prepare(0,cnc[6]);
                    Check(cart.LoadSocket.TryMount(trays[0]),"load");
                    cart.SetHeld(true);
                    cart.transform.SetPositionAndRotation(docks[1].position,docks[1].rotation);
                    Check(work.TryDock(cart),work.Status);
                    Check(!line.Dispatch.Assign(line.Dispatch.Find(raw[0]),cnc[5]),"committed reroute");
                    Prepare(1,cnc[0]);
                    Check(line.Dispatch.Assign(line.Dispatch.Next,cnc[5]),"preassign normal order");
                    Check(line.Dispatch.Add(2,true)!=null && line.Simulation.Order.Target==14,"dynamic order");
                    break;
                case 1:
                    if(!cart.CanPickUp)return;
                    Check(!cart.HasCargo && raw[0].Operation==0,"cart not released");
                    cart.SetHeld(true);
                    Check(cart.IsHeld,"cannot take cart");
                    cart.transform.position=new Vector3(8,1,-8);
                    cart.SetHeld(false);
                    Check(line.Refill()>0,"supply");
                    break;
                case 2:
                    if(cnc[6].State!=FactoryStationState.Processing)return;
                    Send(1,0);
                    Prepare(2,cnc[3]);
                    Check(line.Dispatch.Find(raw[2]).Code=="MO-002-01","urgent order priority");
                    Send(2,1);
                    break;
                case 3:
                    if(line.MaxParallelMachines<3)return;
                    cnc[6].SetUnavailable(true);
                    break;
                case 4:
                    if(platforms[0].Occupant!=trays[1] || !trays[1].CanPickUp)return;
                    cart.SetHeld(true);
                    cart.transform.SetPositionAndRotation(docks[0].position,docks[0].rotation);
                    Check(work.TryDock(cart),"empty cart "+work.Status);
                    break;
                case 5:
                    if(cart.IsTransferLocked)return;
                    Check(cart.Cargo==trays[1],"pickup");
                    Claim(1);
                    break;
                case 6:
                    if(platforms[1].Occupant!=trays[0] || !trays[0].CanPickUp)return;
                    var job=line.Dispatch.Find(raw[0]);
                    Check(raw[0].Operation==0 && !job.Finished && !job.Station && !raw[0].ProductVisual,"fault credited");
                    Check(!line.Dispatch.Assign(job,cnc[6]) && line.Dispatch.Assign(job,cnc[1]),"manual reroute");
                    cnc[6].SetUnavailable(false);
                    trays[0].SetHeld(true);
                    Send(0,0);
                    break;
                case 7:
                    if(platforms[1].Occupant!=trays[2] || !trays[2].CanPickUp)return;
                    Claim(2);
                    break;
                case 8:
                    if(work.HasControl)return;
                    Claim(0);
                    Check(line.DeliveredCount==3 && line.CreatedCount==3 && cnc.Sum(c=>c.CompletedCount)==3,"counts");
                    Check(cnc.All(c=>c.State==FactoryStationState.Idle && !c.Pallet && !c.machine.IsBusy && c.progress==0),"not idle");
                    Check(line.StateConsistencyError()==null,line.StateConsistencyError());
                    Check(line.Inspection.Detected==0 && line.Inspection.CommandFailures==0,"并行转运巡检出现误报");
                    Check(line.Commands.PendingCount==0 && line.Commands.Failures.All(r=>r.Command=="DeliverPallet" &&
                        r.Reason.Contains("加工中断")),"出现意外命令失败或未回读");
                    Finish("PASS");
                    return;
            }
            step++;
            File.WriteAllText(Report,"step "+step+" peak="+line.MaxParallelMachines);
        }
        catch(Exception e){Finish("FAIL "+e);}
    }
    static void Finish(string result)
    {
        line.FrameCompleted-=Advance;
        File.WriteAllText(Report,result+" step="+step+" peak="+line.MaxParallelMachines+" delivered="+line.DeliveredCount+" "+(work?work.Status:""));
        SessionState.SetBool(Key,false);
        busy=false;
        Application.runInBackground=background;
        Application.targetFrameRate=frameRate;
        WorkflowTiming.ValidationStep=0;
        WorkflowTiming.SetPlaybackSpeed(1);
        EditorApplication.isPlaying=false;
    }
}
