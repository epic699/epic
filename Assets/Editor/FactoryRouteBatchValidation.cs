using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

public static class FactoryRouteBatchValidation
{
    static FactoryProductionLine line;
    static int frame;
    static double started;
    static bool edd,overflow;
    static int last=-1;
    static Vector3 pausedAt;
    static Vector3 previous;
    static bool paused;
    static int resumeFrame;
    static int movingFrames;
    static readonly System.Collections.Generic.HashSet<string> obstacles=new System.Collections.Generic.HashSet<string>();
    static FactoryCarryable cart;

    public static void RunBatch()
    {
        UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/Scenes/FactoryLayout.unity");
        edd=Environment.GetCommandLineArgs().Contains("-edd");
        overflow=Environment.GetCommandLineArgs().Contains("-overflow");
        EditorApplication.update+=Tick;
        EditorApplication.EnterPlaymode();
    }

    static void Tick()
    {
        if(!EditorApplication.isPlaying)return;
        EditorApplication.QueuePlayerLoopUpdate();
        if(line)return;
        line=UnityEngine.Object.FindAnyObjectByType<FactoryProductionLine>();
        if(!line || line.Log==null){line=null;return;}
        started=EditorApplication.timeSinceStartup;
        Application.runInBackground=true;
        Application.targetFrameRate=-1;
        Time.captureDeltaTime=.05f;
        WorkflowTiming.ValidationStep=.05f;
        WorkflowTiming.SetPlaybackSpeed(3);
        foreach(var c in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None))c.enabled=false;
        line.FrameCompleted+=Check;
    }

    static void Check()
    {
        try
        {
            var demo=FactoryRouteDemo.For(line);
            if(++frame==1)
            {
                CheckAisles();
                cart=UnityEngine.Object.FindObjectsByType<FactoryCarryable>(FindObjectsSortMode.None)
                    .First(i=>i.groundOnly && i.enabled && i.transform.position.z<0);
                var rule=FactorySchedule.Baselines()[edd?1:0];
                line.Dispatch.Apply(FactorySchedule.Run(FactorySchedulePanel.Snapshot(line),rule));
                demo.StartDemo();
                if(!demo.Busy || line.Dispatch.ActiveRule!=rule)
                    throw new Exception(demo.Status+" / "+line.LastCommandMessage);
            }
            if(overflow && line.Target==12 && line.PlacedOutput==11 && line.Dispatch.Add(1,false)==null)
                throw new Exception("追加订单失败");
            if(frame>1 && cart.IsHeld && Vector3.Distance(cart.transform.position,previous)>.001f)
            {
                movingFrames++;
                if(!paused)
                {
                    paused=true;
                    resumeFrame=frame+10;
                    line.SetPaused(true,"Validation");
                    pausedAt=cart.transform.position;
                }
                CheckCart();
            }
            previous=cart.transform.position;
            if(frame==resumeFrame)
            {
                if(!line.Paused || cart.transform.position!=pausedAt)throw new Exception("暂停期间推车移动");
                line.SetPaused(false,"Validation");
            }
            if(last!=line.DeliveredCount)
            {
                last=line.DeliveredCount;
                Debug.Log("AUTO claimed="+last+" stock="+line.StockRemaining+" at="+line.Simulation.Now);
            }
            if(line.Failed || line.Inspection.Detected>0 || line.Simulation.RejectedWrites>0 || line.Commands.FailedCount>0 ||
                EditorApplication.timeSinceStartup-started>360 || frame>90000)
                throw new Exception(line.Task+" / "+demo.Status+" / "+line.Inspection.LastCommandFailure+" / "+line.Log.DirectoryPath);
            if(demo.Busy)return;
            var used=line.AllStations.Count(m=>m.CompletedCount>0);
            int target=overflow?13:12;
            if(overflow && (line.Products.Count!=1 || line.Products.Records.Count(r=>r.dispatched)!=12))
                throw new Exception("整架发运或复用失败");
            if(obstacles.Count>0 || !paused || movingFrames<100 || line.DeliveredCount!=target || line.CompletionError()!=null ||
                !line.Finished || demo.Operations!=target*2 || line.PlacedOutput!=target || used<2)
                throw new Exception("结单或派工不符 "+used+" "+line.CompletionError());
            var first=line.Products.Records[0].code;
            if(first!=(edd?"MO-001-01":"MO-001-03"))throw new Exception("首件与策略不符 "+first);
            Debug.Log("AUTO FIRST "+first);
            Debug.Log("AUTO PASS "+line.Dispatch.ActiveRule.name+" "+string.Join(",",line.AllStations.Select(m=>m.CompletedCount)));
            EditorApplication.Exit(0);
        }
        catch(Exception e){Debug.LogError("AUTO FAIL "+e);EditorApplication.Exit(1);}
    }

    static void CheckCart()
    {
        Physics.SyncTransforms();
        foreach(var shape in cart.CollisionShapes)
        foreach(var other in Physics.OverlapBox(shape.bounds.center,shape.bounds.extents,Quaternion.identity,~0,QueryTriggerInteraction.Ignore))
        {
            var load=other.GetComponentInParent<FactoryCarryable>();
            if(other.transform.IsChildOf(cart.transform) || other.bounds.max.y<.05f ||
                (load && cart.Cargo && (load==cart.Cargo || load==cart.Cargo.Cargo)))continue;
            if(Physics.ComputePenetration(shape,shape.transform.position,shape.transform.rotation,other,other.transform.position,other.transform.rotation,
                out _,out float depth) && depth>.015f && obstacles.Add(other.name))
                Debug.LogWarning("AUTO contact "+other.name+" "+depth+" cart="+cart.transform.position+" obstacle="+other.bounds);
        }
    }

    static void CheckAisles()
    {
        var zones=UnityEngine.Object.FindObjectsByType<FactoryRestrictedZone>(FindObjectsSortMode.None);
        var player=UnityEngine.Object.FindAnyObjectByType<FirstPersonWalker>();
        var controller=player.GetComponent<CharacterController>();
        var spawn=player.transform.position;
        foreach(var x in new[]{-4.28f,1.2f})
        {
            var from=new Vector3(x,spawn.y,x<0?1.25f:2.15f);
            var to=from+Vector3.forward*5;
            if(zones.Any(z=>z.WalkingFraction(from,to-from)<1) ||
                !zones.Any(z=>z.WalkingFraction(to,Vector3.right*(x<0?-2:2))<1))
                throw new Exception("通道或地轨边界错误 "+x);
            controller.enabled=false;
            player.transform.position=from;
            controller.enabled=true;
            for(int i=0;i<100;i++)controller.Move(Vector3.forward*.05f);
            Debug.Log("AUTO aisle "+from+" -> "+player.transform.position);
            if(player.transform.position.z<to.z-.15f)throw new Exception("通道被实体碰撞体阻挡 "+x);
        }
        controller.enabled=false;
        player.transform.position=spawn;
        controller.enabled=true;
    }
}
