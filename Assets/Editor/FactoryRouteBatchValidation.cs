using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

public static class FactoryRouteBatchValidation
{
    static FactoryProductionLine line;
    static int frame;
    static double started;
    static bool adaptive,edd,overflow,stress,frozen,model;
    static FactoryMachineStation interrupted;
    static double restore;
    static bool repaired;
    static string expectedFirst,interruptedTray;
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
        stress=Environment.GetCommandLineArgs().Contains("-stress");
        model=Environment.GetCommandLineArgs().Contains("-modelRule");
        frozen=Environment.GetCommandLineArgs().Contains("-frozen");
        adaptive=Environment.GetCommandLineArgs().Contains("-adaptive");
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
                CheckWorkspace();
                cart=UnityEngine.Object.FindObjectsByType<FactoryCarryable>(FindObjectsSortMode.None)
                    .First(i=>i.groundOnly && i.enabled && i.transform.position.z<0);
                var rule=frozen?new FactorySchedule.Rule{name="SW-v1",source="人工组合",program="S*W:F"}:FactorySchedule.Baselines()[edd?1:0];
                if(model)
                {
                    int index=Array.IndexOf(Environment.GetCommandLineArgs(),"-modelRule");
                    var path=Environment.GetCommandLineArgs()[index+1];
                    rule=JsonUtility.FromJson<FactorySchedule.Rule>(System.IO.File.ReadAllText(path));
                    rule.Validate();
                    if(string.IsNullOrEmpty(rule.program))throw new Exception("缺少候选表达式");
                    Debug.Log("AUTO PROGRAM "+rule.program+" "+rule.source);
                }
                var input=FactorySchedulePanel.Snapshot(line,true);
                var preview=adaptive?new FactorySchedule.Review(input,FactorySchedulePanel.ArchivedRules()).Winner:FactorySchedule.Run(input,rule);
                if(adaptive)rule=preview.rule;
                if(preview.bars.Count!=input.jobs.Sum(j=>j.route.Length) || preview.waiting.Length>0)throw new Exception("全线预览工序不完整");
                Debug.Log("AUTO preview "+preview.makespan);
                line.Dispatch.Apply(FactorySchedule.Run(FactorySchedulePanel.Snapshot(line),rule));
                if(Environment.GetCommandLineArgs().Contains("-takeover"))
                {
                    if(!line.StartOrder("ManualTest") || !demo.CanTakeOver)throw new Exception("人工订单启动失败");
                    var order=line.Simulation.Order;
                    line.Dispatch.Apply(FactorySchedule.Run(FactorySchedulePanel.Snapshot(line),FactorySchedule.Baselines()[0]));
                    if(adaptive)demo.StartDemo(null,FactorySchedulePanel.ArchivedRules());
                    else demo.StartDemo(rule);
                    if(order!=line.Simulation.Order || demo.CanTakeOver)throw new Exception("重复启动订单");
                    Debug.Log("AUTO takeover "+rule.name);
                }
                else if(adaptive)demo.StartDemo(null,FactorySchedulePanel.ArchivedRules());
                else demo.StartDemo();
                if(Environment.GetCommandLineArgs().Contains("-armClicks"))CheckDoubleClick();
                expectedFirst=line.Dispatch.Next?.Code;
                if(!demo.Busy || line.Dispatch.ActiveRule?.Explain()!=rule.Explain() || (adaptive && !demo.Adaptive))
                    throw new Exception(demo.Status+" / "+line.LastCommandMessage);
            }
            if(stress && !interrupted)
            {
                var m=line.AllStations.FirstOrDefault(x=>x.State==FactoryStationState.Processing && x.progress>.15f);
                if(m)
                {
                    interrupted=m;
                    interruptedTray=m.Pallet.ItemId;
                    restore=line.Simulation.Now+30;
                    m.SetUnavailable(true);
                    if(!m.Unavailable || line.Dispatch.Add(1,true)==null || line.Dispatch.Add(1,true)==null)
                        throw new Exception("故障或连续急单注入失败");
                    demo.Delay();
                    Debug.Log("AUTO interruption "+m.name);
                }
            }
            if(stress && interrupted && !repaired && line.Simulation.Now>=restore)
            {
                interrupted.SetUnavailable(false);
                repaired=!interrupted.Unavailable;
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
            CheckFirstSlot();
            CheckHoist();
            CheckVehicle(demo);
            previous=cart.transform.position;
            if(frame==resumeFrame)
            {
                if(!line.Paused || cart.transform.position!=pausedAt)throw new Exception("暂停期间推车移动");
                line.SetPaused(false,"Validation");
            }
            CheckInterlocks(demo);
            if(last!=line.DeliveredCount)
            {
                last=line.DeliveredCount;
                Debug.Log("AUTO claimed="+last+" stock="+line.StockRemaining+" at="+line.Simulation.Now);
            }
            if(line.Failed || line.Inspection.Detected>0 || line.Simulation.RejectedWrites>0 || line.Commands.FailedCount>(stress && interrupted?1:0) ||
                line.Commands.Failures.Any(r=>!stress || r.Command!="DeliverPallet" || r.Subject!=interruptedTray ||
                    r.Reason==null || !r.Reason.StartsWith("本次加工中断")) ||
                EditorApplication.timeSinceStartup-started>360 || frame>90000)
                throw new Exception(line.Task+" / "+demo.Status+" / "+line.Inspection.LastCommandFailure+" / "+line.Log.DirectoryPath);
            if(demo.Busy)return;
            var used=line.AllStations.Count(m=>m.CompletedCount>0);
            int target=stress?14:overflow?13:12;
            int operations=line.Dispatch.Tickets.SelectMany(t=>t.Jobs).Sum(FactoryRouteDemo.Steps);
            Debug.Log($"AUTO transfers={demo.CompletedTransfers}/{demo.Attempts} expected={operations}");
            if(adaptive && stress && demo.ReviewCount<2)throw new Exception("扰动未触发复评");
            if(demo.Attempts!=operations+(stress?1:0) || demo.CompletedTransfers!=demo.Attempts)
                throw new Exception("转运记录不完整");
            if(stress && (!repaired || line.Commands.FailedCount!=1 ||
                !line.Experiment.History.Any(c=>c.tray==interruptedTray && !c.completed) || line.Experiment.History.Count(c=>!c.completed)!=1 ||
                line.Experiment.History.Count(c=>c.completed)!=operations))throw new Exception("退盘重做数量不符");
            var visuals=line.Dispatch.Tickets.SelectMany(t=>t.Jobs).Where(j=>j.Material && j.Material.ProductVisual)
                .Select(j=>j.Material.ProductVisual.GetComponentInChildren<MeshFilter>(true).sharedMesh.name).Distinct().ToArray();
            if(!stress && !overflow && visuals.Length!=3)throw new Exception("成品模型未按产品区分 "+string.Join(",",visuals));
            if(overflow && (line.Products.Count!=1 || line.Products.Records.Count(r=>r.dispatched)!=12))
                throw new Exception("整架发运或复用失败");
            Debug.Log($"AUTO HOIST parallel={line.MaxParallelMachines} lifts={lifts} peakGap={peakGap:F5} peakPlate={peakPlate:F3}");
            Debug.Log($"AUTO INTERLOCK parallelFrames={parallelFrames} yields={demo.Stops} stopped={blockedFrames} weak={demo.WeakPullStops}");
            if(restoreAt==0 || demo.WeakPullStops<1 || blockedFrames<6 || parallelFrames<2)throw new Exception("联锁或并行未触发");
            Debug.Log($"AGV measured v={peakSpeed:F3} a={peakAcceleration:F3} slip={peakSlip:F5} pivot={peakTurnShift:F5} driveFrames={drivingSamples} turnFrames={turnSamples}");
            if(drivingSamples<100 || turnSamples<100 || peakSpeed>.86f || peakAcceleration>.73f || peakSlip>.002f || peakTurnShift>.002f)
                throw new Exception("小车速度、加速度或侧滑不合理");
            if(line.MaxParallelMachines<2 || !stored || lifts<target*4+2 || obstacles.Count>0 || !paused || movingFrames<100 || line.DeliveredCount!=target || line.CompletionError()!=null ||
                !line.Finished || demo.Operations!=operations || line.PlacedOutput!=target || used<2)
                throw new Exception("结单或派工不符 "+used+" "+line.CompletionError());
            var first=line.Products.Records[0].code;
            if(first!=((adaptive || frozen || model)?expectedFirst:edd?"MO-001-01":"MO-001-03"))throw new Exception("首件与策略不符 "+first);
            Debug.Log("AUTO FIRST "+first);
            Debug.Log("AUTO PASS "+line.Dispatch.ActiveRule.name+" "+string.Join(",",line.AllStations.Select(m=>m.CompletedCount)));
            EditorApplication.Exit(0);
        }
        catch(Exception e){Debug.LogError("AUTO FAIL "+e);EditorApplication.Exit(1);}
    }

    static void CheckDoubleClick()
    {
        var controls=line.GetComponent<DirectFactoryControls>();
        var robots=UnityEngine.Object.FindObjectsByType<RobotGrabController>(FindObjectsSortMode.None);
        if(robots.Length!=3 || !controls)throw new Exception("机械臂数量 "+robots.Length);
        Physics.SyncTransforms();
        Ray Pick(RobotGrabController robot)
        {
            foreach(var c in robot.GetComponentsInChildren<MeshRenderer>().OrderByDescending(c=>c.bounds.size.sqrMagnitude))
            {
                var ray=new Ray(c.bounds.center+Vector3.up*10,Vector3.down);
                if(robot.PickingDistance(ray)<30)return ray;
            }
            throw new Exception("俯视无法选中 "+robot.name);
        }
        var rays=robots.Select(Pick).ToArray();
        void Twice(int i){controls.RobotRay(rays[i]);controls.RobotRay(rays[i]);}
        controls.RobotRay(rays[0]);controls.RobotRay(rays[1]);
        if(line.DamagedArm)throw new Exception("跨机械臂误判双击");
        Twice(0);Twice(1);Twice(2);
        if(!line.Paused || robots.Any(r=>!r.IsDamaged))throw new Exception("故障未生效");
        Twice(2);Twice(0);
        if(!line.Paused || line.DamagedArm!=robots[1])throw new Exception("多臂故障提前恢复");
        Twice(1);
        if(line.DamagedArm || line.Paused)throw new Exception("修复后没有恢复");
        line.SetPaused(true,"Validation");
        Twice(0);Twice(0);
        if(!line.Paused || line.DamagedArm)throw new Exception("修复覆盖手动暂停");
        line.SetPaused(false,"Validation");
        Debug.Log("AUTO three arm double-click PASS");
    }

    static void CheckWorkspace()
    {
        foreach(var size in new[]{new Vector2(1280,720),new Vector2(1366,768),new Vector2(1920,1080),
            new Vector2(2560,1440),new Vector2(2560,1080),new Vector2(1600,1200)})
        {
            float bottom=size.y*1920/size.x-116;
            Rect rect=FactoryGUI.Workspace(bottom);
            if(rect.xMin<23.99f || rect.xMax>1896.01f || rect.yMin<120.99f || rect.yMax>bottom-20.99f)
                throw new Exception("控制台超出可用空间 "+size);
        }
        var walker=UnityEngine.Object.FindAnyObjectByType<FirstPersonWalker>();
        if(!walker)throw new Exception("缺少漫游控制器");
        walker.SetFirstPerson(true);
        if(!walker.IsFirstPerson || !Camera.main)throw new Exception("第一人称切换失败");
        walker.SetFirstPerson(false);
        if(walker.IsFirstPerson || !Camera.main)throw new Exception("总览切换失败");
        Camera.main.enabled=false;
        Debug.Log("AUTO layout bounds x6 and camera toggles PASS");
    }

    static GameObject crossing;
    static int clearAt,restoreAt,blockedFrames,parallelFrames;
    static Vector3 heldAt;
    static void CheckInterlocks(FactoryRouteDemo demo)
    {
        if(line.AllStations.Count(m=>m.State==FactoryStationState.Processing && m.PalletClamped && m.Pallet)>=2)
            parallelFrames++;
        if(restoreAt==0 && lastLift && lastLift.HasCargo && spreader.position.y>1.1f)
        {
            heldAt=spreader.position;
            demo.load.excitation=.5f;
            restoreAt=frame+8;
        }
        else if(restoreAt>0 && frame<=restoreAt)
        {
            if(!demo.load.Blocked || Vector3.Distance(spreader.position,heldAt)>.0001f)
                throw new Exception("弱磁制动未保持");
            if(frame==restoreAt)demo.load.excitation=1;
        }
        if(clearAt==0 && !crossing && cart.IsHeld && cart.transform.position.z< -4.6f)
        {
            crossing=GameObject.CreatePrimitive(PrimitiveType.Cube);
            crossing.name="验证横穿设备";
            crossing.transform.localScale=new Vector3(.45f,.9f,.45f);
            crossing.transform.position=cart.transform.position+new Vector3(.95f,-.55f,-1.3f);
            crossing.AddComponent<Rigidbody>().isKinematic=true;
            Physics.SyncTransforms();
        }
        if(crossing && crossing.activeSelf)
        {
            crossing.transform.position+=Vector3.left*.08f;
            if(crossing.transform.position.x< -3.1f)crossing.SetActive(false);
            Physics.SyncTransforms();
        }
        if(crossing && crossing.activeSelf && demo.Yielding)
        {
            if(clearAt==0){clearAt=frame+10;pausedAt=cart.transform.position;}
            if(cart.transform.position!=pausedAt)throw new Exception("让行期间推车移动");
            blockedFrames++;
            if(frame>clearAt+20)throw new Exception("移动设备已离开，推车未恢复");
        }
    }

    static Vector3 lastCar;
    static double lastClock;
    static float lastSpeed,peakSpeed,peakAcceleration,peakSlip,peakTurnShift;
    static int drivingSamples,turnSamples;
    static bool wasDriving;
    static void CheckVehicle(FactoryRouteDemo demo)
    {
        var agv=cart.GetComponent<FactoryAgv>();
        if(demo.CartTurning)CheckCart();
        double now=line.Simulation.Now;
        float dt=(float)(now-lastClock);
        if(dt>0 && demo.CartDriving && !line.Paused)
        {
            var delta=cart.transform.position-lastCar;
            float speed=delta.magnitude/dt;
            peakSpeed=Mathf.Max(peakSpeed,speed);
            if(wasDriving)peakAcceleration=Mathf.Max(peakAcceleration,Mathf.Abs(speed-lastSpeed)/dt);
            peakSlip=Mathf.Max(peakSlip,Vector3.Cross(delta,agv.Forward).magnitude/dt);
            drivingSamples++;lastSpeed=speed;
        }
        else lastSpeed=0;
        if(dt>0 && demo.CartTurning)
        {
            turnSamples++;
            peakTurnShift=Mathf.Max(peakTurnShift,Vector3.Distance(lastCar,cart.transform.position));
        }
        wasDriving=demo.CartDriving && !line.Paused && dt>0;
        lastCar=cart.transform.position;lastClock=now;
    }

    static FactoryWarehouseTransfer warehouse;
    static int firstSlot;
    static bool stored;
    static void CheckFirstSlot()
    {
        if(frame==1)
        {
            warehouse=UnityEngine.Object.FindAnyObjectByType<FactoryWarehouseTransfer>();
            firstSlot=Enumerable.Range(0,warehouse.SlotCount).Single(i=>warehouse.Slot(i).name=="库位 01");
            if(!warehouse.SelectInbound(firstSlot,"Validation"))throw new Exception("指定库位 01 失败");
        }
        if(stored || warehouse.StoredCount==0)return;
        var load=warehouse.Stored(firstSlot);
        if(!load || warehouse.Slot(firstSlot).AlignmentError(load)!=null)throw new Exception("首盘未落在库位 01");
        stored=true;
        Debug.Log("AUTO stored 01 "+load.ItemId);
    }

    static Transform spreader,magnet;
    static Transform[] sideArm;
    static FactoryCarryable lastLift;
    static int lifts;
    static float peakGap,peakPlate;

    static void CheckHoist()
    {
        if(!spreader)
        {
            spreader=GameObject.Find("KBK 四点吊具").transform;
            magnet=GameObject.Find("KBK 工件吸头").transform;
            sideArm=new[]{magnet.parent.Find("侧取臂"),magnet.parent.Find("工件升降轴")};
        }
        if(magnet.position.y<2f)
        {
            Physics.SyncTransforms();
            foreach(var part in sideArm)
            foreach(var c in Physics.OverlapBox(part.position,part.lossyScale*.49f,part.rotation,~0,QueryTriggerInteraction.Ignore))
                if(obstacles.Add(part.name+c.name))Debug.LogWarning($"AUTO tool contact {part.name} {c.name} at {part.position}");
        }
        var tray=spreader.GetComponentInChildren<FactoryCarryable>();
        var item=tray?tray:magnet.GetComponentInChildren<FactoryCarryable>();
        if(item && lastLift!=item)lifts++;
        lastLift=item;
        if(!item)return;
        if(!item.IsHeld)throw new Exception("吊运时未锁定工件");
        var center=item.transform.TransformPoint(item.LocalBounds.center);
        if(tray)
        {
            peakPlate=Mathf.Max(peakPlate,center.y);
            var rim=tray.GetComponent<FactoryTrayRim>();
            foreach(var land in rim.lands)
            {
                var point=land.position+Vector3.up*rim.halfThickness;
                float gap=float.MaxValue;
                foreach(Transform leg in spreader)
                {
                    var pad=leg.Find("磁极");
                    if(pad)gap=Mathf.Min(gap,Vector3.Distance(point,pad.TransformPoint(Vector3.down*.5f)));
                }
                peakGap=Mathf.Max(peakGap,gap);
            }
        }
        else
        {
            center.y=item.GetComponentsInChildren<Renderer>().Where(r=>r.enabled).Max(r=>r.bounds.max.y);
            peakGap=Mathf.Max(peakGap,Vector3.Distance(center,magnet.position));
        }
        if(peakGap>.002f || peakPlate>1.71f)
            throw new Exception($"吊具脱离或托盘超高 {item.name} gap={peakGap} y={peakPlate}");
        Physics.SyncTransforms();
        foreach(var shape in item.CollisionShapes)
        foreach(var other in Physics.OverlapBox(shape.bounds.center,shape.bounds.extents,Quaternion.identity,~0,QueryTriggerInteraction.Ignore))
        {
            if(other.transform.IsChildOf(item.transform))continue;
            var owner=other.GetComponentInParent<FactoryCarryable>();
            if(item.Cargo && owner==item.Cargo)continue;
            // The convex envelope of the fixture spans its recessed clamp.
            // Check the blank against the actual seating plane at its centre.
            if(!tray && owner && !owner.groundOnly && other.name=="CollisionDisc" && owner.LoadSocket)
            {
                var seat=owner.LoadSocket.transform.position;
                var d=center-seat;
                if(d.x*d.x+d.z*d.z<.000004f && shape.bounds.min.y>=seat.y-.002f)continue;
            }
            if(Physics.ComputePenetration(shape,shape.transform.position,shape.transform.rotation,other,other.transform.position,other.transform.rotation,
                out _,out float depth) && depth>.015f && obstacles.Add(other.name))
                Debug.LogWarning($"AUTO lift contact {other.name} {depth} at {center} load={item.name}");
        }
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
            // Diagonal input toward the rail must retain its component along the aisle.
            foreach(int sign in new[]{-1,1})
            {
                var point=from+Vector3.forward*4;
                var start=point;
                for(int i=0;i<40;i++)
                {
                    var step=new Vector3(Mathf.Sign(x)*.04f,-.01f,sign*.04f);
                    foreach(var zone in zones)step=zone.Slide(point,step);
                    point+=step;
                }
                if(Mathf.Abs(point.z-start.z-sign*1.6f)>.001f || Mathf.Abs(point.x-start.x)>.30f ||
                    Mathf.Abs(point.y-start.y+.4f)>.001f)throw new Exception("贴轨移动受阻或越界 "+point);
            }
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
