using System.Collections;
using UnityEngine;

public partial class FactoryPalletTransfer
{
    // Each delivery owns its motion, recovery and command state. The controller
    // arbitrates the shared platform, robots, bridge and CNC on the main thread.
    sealed class Delivery
    {
        readonly FactoryPalletTransfer owner;
        FactoryProductionLine line=>owner.line;
        Arm arm1=>owner.arm1;
        Arm arm2=>owner.arm2;
        Arm arm3=>owner.arm3;
        WorkArea area2=>owner.area2;
        Transform bridge2=>owner.bridge2;
        Transform bridge3=>owner.bridge3;
        float bridgeRail2=>owner.bridgeRail2;
        float bridgeRail3=>owner.bridgeRail3;
        public readonly WorkArea activeArea;
        public readonly FactoryMachineStation jobStation;
        public readonly FactoryDispatch.Job entry;
        readonly Transform jobSeat;
        readonly Arm jobArm;
        readonly bool handoff;
        readonly FactoryCommandChannel.Receipt delivery;
        FactoryCarryable cart;
        readonly FactoryCarryable tray;
        public FactoryCarryable Payload=>tray;
        public bool platform=true,waitingToReturn,advanceRequested;
        bool ownsArms,failed,interrupted;
        public bool ownsStation;
        public TransferPhase Phase {get;private set;}
        public string WaitingForStep {get;private set;}
        float trayHalfHeight;
        FactoryTrayRim rim=>tray.GetComponent<FactoryTrayRim>();
        string Status;
        string Unit=>activeArea==area2?"Unit-2":"Unit-1";
        Arm Sender=>activeArea==area2?arm2:arm1;

        public Delivery(FactoryPalletTransfer owner,WorkArea area,FactoryCarryable cart,FactoryCarryable tray,
            FactoryMachineStation station,Arm arm,bool relay,FactoryCommandChannel.Receipt receipt)
        {
            this.owner=owner;
            activeArea=area;
            this.cart=cart;
            this.tray=tray;
            jobStation=station;
            ownsStation=station;
            jobSeat=StationSeat(station);
            jobArm=arm;
            handoff=relay;
            delivery=receipt;
            if(station && line.IsPalletOrder)entry=line.Dispatch.Find(tray.Cargo);
        }

        void Trace(string stage)
        {
            if(entry!=null && line && line.RouteMode)
                FactoryRouteDemo.For(line).Transition(entry,stage);
        }

        void SetStatus(string message)
        {
            Status=message;
            owner.SetStatus((jobStation?jobStation.name+" · ":"")+message);
        }

        void LockArms()
        {
            ownsArms=true;
            Sender.robot.SetWorkflowState(true,false);
            if(handoff)arm3.robot.SetWorkflowState(true,false);
        }
        void ReleaseArms()
        {
            if(!ownsArms)return;
            ownsArms=false;
            Sender.robot.SetWorkflowState(false,false);
            if(handoff)arm3.robot.SetWorkflowState(false,false);
        }
        void ReleaseCart()
        {
            if(!cart)return;
            cart.SetTransferLocked(false);
            cart=null;
        }
        void ReleaseStation()
        {
            if(!ownsStation)return;
            jobStation.ReleasePallet(tray);
            ownsStation=false;
        }

        public IEnumerator Collect()
        {
            SetStatus("空车正在对齐接盘");
            double dockStart=line.Simulation.Now;
            yield return Slide(cart.transform,activeArea.dock.position,activeArea.dock.rotation,1.35f);
            line.Handling.Dock(dockStart);
            double loading=line.Simulation.Now;
            tray.BeginTransfer();
            var pose=cart.LoadSocket.Placement(tray);
            yield return Slide(tray.transform,pose.position,pose.rotation,1.15f);
            if(!cart.LoadSocket.TryMount(tray))
            {
                yield return SlideTray(activeArea.rawSlot,1.15f);
                activeArea.Infeed.TryMount(tray);
                Stop("挂接失败，请从平台取回");
            }
            else
            {
                line.Handling.Slide(loading);
                line.Handling.Loaded(tray,activeArea.Infeed.SlotId);
                SetStatus("接盘完成，按 E 握住推车");
            }
            FinishCycle();
        }

        public IEnumerator Execute()
        {
            SetPhase(TransferPhase.Aligning,"对齐交接平台");
            double dockStart=line.Simulation.Now;
            if(cart)
            {
                yield return Slide(cart.transform,activeArea.dock.position,activeArea.dock.rotation,1.35f);
                line.Handling.Dock(dockStart);
                tray.BeginTransfer();
            }
            double unloading=line.Simulation.Now;
            var extents=Vector3.Scale(tray.LocalBounds.extents,tray.transform.lossyScale);
            trayHalfHeight=Mathf.Abs(extents.z);
            var input=activeArea.Infeed;
            var pose=input.Placement(tray);
            yield return Slide(tray.transform,pose.position,pose.rotation,1.15f);
            if(!input.TryMount(tray)){Stop("平台落位失败");FinishCycle();yield break;}
            if(cart)
            {
                line.Handling.Slide(unloading);
                line.Handling.Unloaded(tray,input.SlotId,dockStart);
            }
            tray.SetTransferLocked(true);
            ReleaseCart();
            SetStatus("托盘已交接，空车可推走");
            Trace("等待上料臂");
            if(!line.Simulation.Publish(Unit,input.SlotId,"PalletReady",tray.ItemId,owner.signalTimeout))
                Stop("原料位存在未处理信号");
            else line.Record("SignalPublished","Logistics",tray.ItemId,Unit+" / PalletReady");
            while(!failed && (!owner.ArmsReady(jobArm) || line.Paused))
            {
                if(jobStation.HasFault || jobStation.ReturnUnfinished || line.Simulation.NextSignal(Unit)==null)Stop("等待取盘中断，请取回托盘并改派");
                yield return null;
            }
            if(jobStation.HasFault || jobStation.ReturnUnfinished)
            {
                if(entry!=null)entry.Station=null;
                Stop("机床已停用，请改派");
            }
            if(!failed)
            {
                LockArms();
                Trace("机械臂上料");
                yield return Run(activeArea,activeArea==area2);
            }
            if(!failed)yield break;
            line.Simulation.Consume(Unit,input.SlotId);
            if(NeedsSafeHold())
            {
                recoveryReady=true;
                SetPhase(TransferPhase.Fault,Status+" · 按 T 退盘");
                yield break;
            }
            if(!tray.MountedIn)
            {
                Phase=TransferPhase.Recovering;
                tray.transform.SetParent(null,true);
                yield return SlideTray(activeArea.rawSlot,1.15f);
                input.TryMount(tray);
            }
            FinishCycle();
        }

        IEnumerator ReacquireForUnload()
        {
            waitingToReturn=true;
            Trace("等待退盘平台与机械臂");
            SetStatus("等待空平台及机械臂取盘");
            while(line.Paused || owner.Reserved(activeArea) || activeArea.Infeed.Occupant ||
                !owner.ArmsReady(jobArm) || owner.jobs.Find(j=>j.activeArea==activeArea && j.waitingToReturn)!=this)
                yield return null;
            waitingToReturn=false;
            Trace("机械臂退盘");
            platform=true;
            LockArms();
            var direction=activeArea==area2?Vector3.right:Vector3.left;
            yield return Face(jobArm,direction);
            yield return Travel(jobArm,jobSeat.position.z);
        }

        void FinishCycle()
        {
            var destination=cart && !jobStation?cart.LoadSocket:activeArea.Infeed;
            ReleaseStation();
            ReleaseCart();
            ReleaseArms();
            if(tray)tray.FinishTransfer();
            if(jobStation && tray && tray.CanPickUp && activeArea.Infeed.Occupant==tray)
                Trace("等待推车");
            if(entry!=null)entry.Committed=false;
            owner.jobs.Remove(this);
            var error=failed || interrupted?Status??"交接中断":destination?destination.Readback(tray,line):"交接目标丢失";
            line?.Commands.Complete(delivery,error);
            if(error!=null && !failed && !interrupted)SetStatus("交接回读失败："+error);
        }

        public void Interrupt()
        {
            failed=true;
            SetStatus("交接中断");
            if(activeArea.Infeed)line.Simulation.Consume(Unit,activeArea.Infeed.SlotId);
            if(NeedsSafeHold())
            {
                line.Commands.Complete(delivery,Status);
                return;
            }
            FinishCycle();
        }

        IEnumerator Run(WorkArea area,bool relay)
        {
            var sender=relay?arm2:arm1;
            var pickupDirection=area.pickupDirection.sqrMagnitude>.1f?area.pickupDirection.normalized:(relay?Vector3.left:Vector3.right);
            yield return WaitForStep("取料");
            if(failed)yield break;
            SetPhase(TransferPhase.ApproachingPickup,"机械臂正在前往原料位");
            yield return Face(sender,pickupDirection);
            yield return Travel(sender,PickupRail(sender,area));
            if(failed)yield break;
            if(line.Inspection)
            {
                line.Inspection.ScanNow();
                if(line.Inspection.Blocked(tray) || line.Inspection.SlotBlocked(area.Infeed.SlotId))
                {
                    if(entry!=null)entry.Station=null;
                    Stop("巡检挂起，复位后请重新派工");
                    yield break;
                }
            }
            string unit=relay?"Unit-2":"Unit-1";
            var signal=line.Simulation.Consume(unit,area.Infeed.SlotId);
            if(signal==null || signal.Item!=tray.ItemId){Stop("原料位取盘信号失效");yield break;}
            line.Record("SignalConsumed","Robot",tray.ItemId,unit+" / PalletReady");
            SetPhase(TransferPhase.CheckingPickup,"校验托盘原料位和夹持条件");
            var dropError=area.Infeed.AlignmentError(tray);
            if(dropError!=null || !tray.IsTransferLocked){Stop(dropError??"托盘已经解除转运锁定");yield break;}
            SetStatus(relay?"2号机械臂从原料位取盘":"1号机械臂从原料位取盘");
            tray.BeginTransfer();
            yield return Pick(sender,pickupDirection);
            if(failed)yield break;

            if(handoff)
            {
                SetStatus("2号机械臂放盘到交接辊道");
                Trace("接力送料");
                yield return Travel(arm2,bridgeRail2);
                yield return Face(arm2,Vector3.left);
                yield return PutOn(arm2,bridge2,Vector3.left);
                if(failed)yield break;
                yield return arm2.robot.PalletHome(arm2.heading);
                yield return SlideTray(bridge3,1.45f);
                yield return Face(arm3,Vector3.left);
                yield return Travel(arm3,bridgeRail3);
                SetStatus("3号机械臂从交接辊道接盘");
                yield return Pick(arm3,Vector3.left);
                if(failed)yield break;
                Trace("机械臂上料");
                yield return AtMachine(arm3,jobSeat,1f,"3号");
                if(failed)yield break;
                Trace("接力退盘");
                yield return Travel(arm3,bridgeRail3);
                SetStatus("3号机械臂归还托盘，向2号侧移载");
                yield return PutOn(arm3,bridge3,Vector3.left);
                if(failed)yield break;
                yield return SlideTray(bridge2,1.45f);
                // While arm 3's machine was processing, arm 2 was free to
                // service another CNC. Return to the relay before reaching.
                yield return Travel(arm2,bridgeRail2);
                yield return Face(arm2,Vector3.left);
                if(failed)yield break;
                SetStatus("2号机械臂接回托盘");
                yield return Pick(arm2,Vector3.left);
                if(failed)yield break;
                Trace("机械臂退盘");
            }
            else
            {
                yield return AtMachine(jobArm,jobSeat,relay?1f:-1f,relay?"2号":"1号");
                if(failed)yield break;
            }

            yield return Travel(sender,PickupRail(sender,area));
            yield return Face(sender,pickupDirection);
            SetStatus("托盘回到固定原料位");
            yield return PutOn(sender,area.rawSlot,pickupDirection);
            if(failed)yield break;
            if(!area.Infeed.TryMount(tray)){Stop("原料位挂接失败");yield break;}
            tray.SetTransferLocked(true);
            yield return Home(sender);
            if(handoff)yield return Home(arm3);
            SetStatus(interrupted?"本次加工中断，取回托盘后请在电脑重新派工":"托盘已返回平台，可手取或推空车按 E 接盘");
            FinishCycle();
        }

        IEnumerator AtMachine(Arm arm,Transform seat,float side,string label)
        {
            var machine=jobStation.machine;
            string error=jobStation.PalletError(tray,true);
            if(error!=null){Stop(error);yield break;}
            var direction=Vector3.right*side;
            // Keep the load away from closed doors and adjacent control panels on the rail.
            // The pendant is upstream of arm 2's door. Approach from beyond it
            // and slide back to the table centre during the quarter turn.
            float approach=arm==arm2?Mathf.Min(arm.maxRail,seat.position.z+.90f):seat.position.z;
            yield return Travel(arm,approach);
            if(failed)yield break;
            yield return WaitForStep("装夹");
            if(jobStation.ReturnUnfinished)
            {
                interrupted=true;
                if(entry!=null)entry.Station=null;
                ReleaseStation();
                yield break;
            }
            SetStatus(label+"机械臂向 "+jobStation.name+" 上料");
            yield return machine.OpenDoor();
            if(!machine.DoorIsOpen || !machine.TableIsLoading){Stop("机床门或工作台尚未到位");yield break;}
            yield return Face(arm,direction,seat.position.z);
            yield return PutOn(arm,seat,direction,machine.carriage);
            if(failed)yield break;
            if(tray.transform.parent!=machine.carriage){Stop("工作台挂接回读失败");yield break;}
            if(tray.HasCargo)
            {
                // Park before releasing the robot so a new delivery never competes
                // with the previous job's return-to-idle animation.
                yield return arm.robot.PalletHome(arm.heading);
                yield return WaitForStep("加工");
                SetPhase(TransferPhase.Machining,label+"机械臂已撤离，机床开始加工");
                int operation=tray.Operation;
                platform=false;
                ReleaseArms();
                Trace("机床加工与装卸准备");
                yield return jobStation.ProcessPallet(tray);
                interrupted=tray.Operation==operation;
                if(interrupted && entry!=null)entry.Station=null;
                yield return ReacquireForUnload();
                if(jobStation.PalletClamped || !machine.DoorIsOpen || !machine.TableIsLoading)
                {Stop("请先检查松夹、仓门及工作台状态");yield break;}
                if(!interrupted)
                {
                    if(tray.Operation!=operation+1){Stop("加工完成回读失败");yield break;}
                    string unit=arm==arm3?"Unit-3":arm==arm2?"Unit-2":"Unit-1";
                    string machineSlot=FactoryObjectIdentity.SlotFor(seat);
                    if(!line.Simulation.Publish(unit,machineSlot,"MachiningComplete",tray.ItemId,120)){Stop("机床完工信号被占用");yield break;}
                    line.Record("SignalPublished","CNC",tray.ItemId,unit+" / MachiningComplete");
                    if(line.Simulation.Consume(unit,machineSlot)==null){Stop("机床完工信号失效");yield break;}
                    line.Record("SignalConsumed","Robot",tray.ItemId,unit+" / MachiningComplete");
                }
            }
            jobStation.BeginUnload();
            SetStatus(label+"机械臂从 "+jobStation.name+" 取盘");
            yield return Pick(arm,direction);
            if(failed)yield break;
            // Direct jobs return to the infeed. Only arm 3 turns back to the bridge.
            yield return Face(arm,handoff || activeArea.pickupDirection.sqrMagnitude<.1f
                ? -direction : activeArea.pickupDirection.normalized,approach);
            yield return machine.Finish();
            ReleaseStation();
        }

        Vector3 TrayCenter=>tray.transform.TransformPoint(tray.LocalBounds.center);
        Vector3 SeatCenter(Transform seat)=>seat.position+Vector3.up*trayHalfHeight;
        static Quaternion GripRotation(Vector3 direction)
            => Quaternion.LookRotation(direction,Vector3.Cross(direction,Vector3.up));

        // Low infeed platforms sit at the ends of the Z rails. Leave room for
        // the wrist to pitch down without folding the flange into the fork.
        static float PickupRail(Arm arm,WorkArea area)
        {
            float facing=area.pickupDirection.normalized.z;
            if(Mathf.Abs(facing)<.99f)return area.railStop;
            float reach=(area.rawSlot.position.z-area.railStop)*facing;
            if(reach>=1.92f)return area.railStop;
            return Mathf.Clamp(area.rawSlot.position.z-facing*1.92f,arm.minRail,arm.maxRail);
        }

        static Vector3 Inside(Arm arm,Vector3 center,Vector3 direction)
        {
            float reach=Vector3.Dot(center-arm.carriage.position,direction);
            // Lift clear before retracting from a low seat. Keep the horizontal
            // approach to the CNC and the bridge unchanged.
            float low=Mathf.InverseLerp(.50f,.75f,arm.robot.joints[1].position.y-center.y);
            float approach=Mathf.Lerp(1.26f,1.82f,low);
            return center-direction*Mathf.Max(0f,reach-approach)+Vector3.up*(.24f*low);
        }

        IEnumerator Pick(Arm arm,Vector3 direction)
        {
            while(line.Inspection && line.Inspection.Blocked(tray))yield return null;
            var center=TrayCenter;
            var lifted=center+Vector3.up*Lift;
            var rotation=GripRotation(direction);
            var land=rim?rim.Facing(direction):null;
            if(!land || arm.robot.palletContacts?.Length!=2){Stop("缺少对正的夹持耳或夹爪接触点");yield break;}
            var target=land.position-rotation*arm.robot.palletGripOffset;
            var clear=target-direction*rim.releaseTravel;
            yield return arm.robot.WorkflowFingers(true);
            yield return GripMove(arm,clear+(Inside(arm,lifted,direction)-center),rotation,"取盘进站");
            yield return GripMove(arm,clear,rotation,"对准夹持耳");
            yield return GripMove(arm,target,rotation,"托盘夹持位置");
            if(failed)yield break;
            yield return arm.robot.WorkflowFingers(false);
            float gap=rim.ContactError(arm.robot,land);
            bool contact=gap<=FactoryTrayRim.Tolerance;
            line.Record("GripContact","Robot",tray.ItemId,arm.carriage.name+" / "+(gap*1000f).ToString("F3")+" mm",contact);
            if(!contact)
            {
                yield return arm.robot.WorkflowFingers(true);
                yield return GripMove(arm,clear,rotation,"夹持未确认，退出");
                Stop("指垫未接触夹持耳，请检查托盘对位");
                yield break;
            }
            tray.transform.SetParent(arm.robot.grip,true);
            SetPhase(TransferPhase.Carrying,arm.carriage.name+"已夹持整盘");
            if(!tray.RecordPlacement(FactoryObjectIdentity.PathFor(arm.robot.grip),FactorySimulationKernel.LocationState.InTransit))
            {Stop("夹爪接盘登记失败");yield break;}
            arm.robot.SetWorkflowState(true,true);
            yield return CarryTo(arm,lifted,"抬盘");
            yield return CarryTo(arm,Inside(arm,lifted,direction),"带盘撤离");
            // Keep the wrist ahead of the shoulder during the turn, on the
            // same side of the base for both pickup and the reverse route.
            var stowed=arm.carriage.position+direction*1.15f;
            stowed.y=1.78f;
            yield return CarryTo(arm,stowed,"收臂转运");
        }

        IEnumerator PutOn(Arm arm,Transform seat,Vector3 direction,Transform support=null)
        {
            if(failed)yield break;
            SetPhase(TransferPhase.Placing,arm.carriage.name+"正在落盘");
            var center=SeatCenter(seat);
            var lifted=center+Vector3.up*Lift;
            yield return CarryTo(arm,Inside(arm,lifted,direction),"载盘进站");
            yield return CarryTo(arm,lifted,"伸盘");
            yield return CarryTo(arm,center,"托盘落位");
            if(failed)yield break;
            var clear=arm.robot.grip.position-direction*rim.releaseTravel;
            tray.transform.SetParent(support,true);
            // The seat is still reserved by this job. Do not publish InPlace
            // before the fingers clear and the actual slot pose has been reached.
            if(!tray.RecordPlacement("transfer/"+tray.ItemId,FactorySimulationKernel.LocationState.InTransit))
            {
                Stop("落盘登记失败");
                yield break;
            }
            arm.robot.SetWorkflowState(true,false);
            yield return arm.robot.WorkflowFingers(true);
            var rotation=GripRotation(direction);
            yield return GripMove(arm,clear,rotation,"松爪撤离");
            yield return GripMove(arm,clear+(Inside(arm,lifted,direction)-center),rotation,"退出工位");
            if(failed)yield break;
            var socket=seat.GetComponent<FactoryItemSocket>();
            if(socket && socket.AutoAlign && socket.AlignmentError(tray)!=null)
            {
                var pose=socket.Placement(tray);
                yield return Slide(tray.transform,pose.position,pose.rotation,1.15f);
            }
            if(!tray.RecordPlacement(FactoryObjectIdentity.SlotFor(seat),FactorySimulationKernel.LocationState.InPlace))
                Stop("目标槽位已占用");
        }

        IEnumerator CarryTo(Arm arm,Vector3 center,string phase)
            => GripMove(arm,arm.robot.grip.position+center-TrayCenter,arm.robot.grip.rotation,phase);

        IEnumerator GripMove(Arm arm,Vector3 point,Quaternion rotation,string phase)
        {
            if(failed)yield break;
            yield return arm.robot.PalletMove(point,rotation);
            if(!arm.robot.Reached(point))
                Stop(arm.carriage.name+" "+phase+"未到位，目标 "+point.ToString("F2")+" 实际 "+arm.robot.grip.position.ToString("F2"));
        }

        IEnumerator Home(Arm arm)
        {
            yield return Travel(arm,arm.home.z);
            yield return arm.robot.PalletHome();
            arm.heading=0f;
            arm.robot.SetWorkflowState(false,false);
        }

        IEnumerator Face(Arm arm,Vector3 direction,float? rail=null)
        {
            if(failed)yield break;
            float heading=Vector3.SignedAngle(Vector3.right*arm.homeSide,direction,Vector3.up);
            float turn=heading-arm.heading;
            if(Mathf.Abs(turn)>180f)turn=Mathf.DeltaAngle(arm.heading,heading);
            var start=arm.carriage.position;
            if(rail.HasValue && Mathf.Abs(rail.Value-start.z)>.001f)
            {
                if(rail.Value<arm.minRail || rail.Value>arm.maxRail){Stop("转向目标超出服务区");yield break;}
                if(Mathf.Abs(turn)<.01f)yield return Travel(arm,rail.Value);
                else
                {
                    var end=new Vector3(start.x,start.y,rail.Value);
                    line.ReportResource(arm.carriage.name,"Robot",arm.carriage,true);
                    yield return arm.robot.PalletTurn(turn,t=>arm.carriage.position=Vector3.Lerp(start,end,t));
                    line.ReportResource(arm.carriage.name,"Robot",arm.carriage);
                }
            }
            else yield return arm.robot.PalletTurn(turn);
            arm.heading=heading;
        }

        IEnumerator Travel(Arm arm,float rail)
        {
            if(failed)yield break;
            if(rail<arm.minRail-.001f || rail>arm.maxRail+.001f)
            {
                Stop(arm.carriage.name+"目标超出服务区");
                yield break;
            }
            var start=arm.carriage.position;
            if(Mathf.Abs(start.z-rail)<.001f)yield break;
            var robot=arm.robot;
            bool loaded=robot.IsHolding && tray.transform.parent==robot.grip && robot.loadedPose?.Length==6;
            var approach=robot.grip.position-start;
            if(loaded)
            {
                yield return GripMove(arm,robot.LoadedGripPoint(arm.heading),robot.grip.rotation,"负载转运姿势");
                if(failed)yield break;
            }
            else if(!robot.IsHolding)yield return robot.PalletEmpty(arm.heading);
            line.ReportResource(arm.carriage.name,"Robot",arm.carriage,true);
            yield return Slide(arm.carriage,new Vector3(start.x,start.y,rail),arm.carriage.rotation,1.65f);
            line.ReportResource(arm.carriage.name,"Robot",arm.carriage);
            if(loaded)yield return GripMove(arm,arm.carriage.position+approach,robot.grip.rotation,"转向前收臂");
        }

        IEnumerator SlideTray(Transform seat,float speed)
        {
            var pose=FactoryItemSocket.Placement(tray,seat.position,seat.rotation);
            if(!tray.RecordPlacement("transfer/"+tray.ItemId,FactorySimulationKernel.LocationState.InTransit))
            {Stop("移载登记失败");yield break;}
            yield return Slide(tray.transform,pose.position,pose.rotation,speed);
            if(!tray.RecordPlacement(FactoryObjectIdentity.SlotFor(seat),FactorySimulationKernel.LocationState.InPlace))
                Stop("移载落位登记失败");
        }

        IEnumerator Slide(Transform item,Vector3 position,Quaternion rotation,float speed)
        {
            var start=item.position;
            var facing=item.rotation;
            var offset=tray && item==tray.transform?Vector3.Scale(tray.LocalBounds.center,item.lossyScale):Vector3.zero;
            start+=facing*offset;
            position+=rotation*offset;
            float length=Vector3.Distance(start,position);
            float angle=Quaternion.Angle(facing,rotation);
            if(length<.0001f && angle<.01f)yield break;
            float duration=Mathf.Max(.25f,Mathf.Max(length/speed,angle/95f));
            var action=line.BeginTimedAction("PalletMotion",FactoryObjectIdentity.PathFor(item),duration*WorkflowTiming.SpeedMultiplier,false);
            while(action.State==FactorySimulationKernel.ActionState.Running)
            {
                yield return null;
                float t=Mathf.SmoothStep(0f,1f,(float)action.ProgressAt(line.Simulation.Now));
                var turn=Quaternion.Slerp(facing,rotation,t);
                item.SetPositionAndRotation(Vector3.Lerp(start,position,t)-turn*offset,turn);
            }
        }

        void Stop(string message)
        {
            failed=true;
            SetPhase(TransferPhase.Fault,"整盘演示停止："+message);
        }

        bool NeedsSafeHold()
        {
            if(!tray)return false;
            var parent=tray.transform.parent;
            if(!parent)return false;
            if(jobStation && jobStation.machine && parent==jobStation.machine.carriage)return true;
            return (arm1?.robot && parent==arm1.robot.grip) || (arm2?.robot && parent==arm2.robot.grip)
                || (arm3?.robot && parent==arm3.robot.grip);
        }

        IEnumerator WaitForStep(string step)
        {
            if(!owner.stepByStep)yield break;
            WaitingForStep=step;
            SetStatus("[ F9 ] 开始"+step);
            while(owner.stepByStep && !advanceRequested)
            {
                if(step=="取料" && line.Simulation.NextSignal(activeArea==area2?"Unit-2":"Unit-1")==null)
                {
                    Stop("取料等待超时，请重新交接");
                    break;
                }
                yield return null;
            }
            advanceRequested=false;
            WaitingForStep=null;
        }

        void SetPhase(TransferPhase phase,string message)
        {
            Phase=phase;
            if(tray)line.Record("TransferPhase","Logistics",tray.ItemId,phase+" / "+message,phase!=TransferPhase.Fault);
            SetStatus(message);
        }

        public bool CanRecover=>failed && Phase==TransferPhase.Fault && tray && NeedsSafeHold() && recoveryReady;
        bool recoveryReady;

        public void Recover()
        {
            if(!CanRecover || line.Paused || line.Failed)return;
            var arm=tray.transform.parent==arm1.robot.grip?arm1:tray.transform.parent==arm2.robot.grip?arm2:jobArm;
            if(arm.robot.IsDamaged || (handoff && arm2.robot.IsDamaged) || jobStation.machine.IsProcessing || jobStation.machine.DoorIsMoving
                || jobStation.PalletClamped || line.faults.Blocked(FactoryFaultKind.DoorSensor,jobStation.id))
            {
                SetStatus("请先解除报警并等待机床停止，再按 T 退盘");
                return;
            }
            recoveryReady=false;
            owner.StartCoroutine(ReturnHeldTray(arm));
        }

        IEnumerator ReturnHeldTray(Arm arm)
        {
            bool second=activeArea==area2;
            failed=false;
            SetPhase(TransferPhase.Recovering,"正在将托盘退回原料位");
            var side=second?Vector3.right:Vector3.left;
            if(tray.transform.parent==jobStation.machine.carriage)
            {
                yield return jobStation.machine.OpenDoor();
                if(!jobStation.machine.TableIsLoading || !jobStation.machine.DoorIsOpen)Stop("请检查工作台位置");
                if(!failed){jobStation.BeginUnload();yield return Pick(arm,side);}
                if(!failed)yield return jobStation.machine.Finish();
            }
            if(!failed && arm==arm3)
            {
                yield return Travel(arm3,bridgeRail3);
                yield return Face(arm3,Vector3.left);
                yield return PutOn(arm3,bridge3,Vector3.left);
                if(!failed)
                {
                    yield return SlideTray(bridge2,1.45f);
                    yield return Travel(arm2,bridgeRail2);
                    yield return Face(arm2,Vector3.left);
                    yield return Pick(arm2,Vector3.left);
                    arm=arm2;
                }
            }
            if(!failed)
            {
                var direction=activeArea.pickupDirection.normalized;
                if(direction.sqrMagnitude<.1f)direction=-side;
                yield return Travel(arm,PickupRail(arm,activeArea));
                yield return Face(arm,direction);
                yield return PutOn(arm,activeArea.rawSlot,direction);
            }
            if(failed && NeedsSafeHold())
            {
                recoveryReady=true;
                SetStatus("退盘未完成，请检查设备后按 T 重试");
                yield break;
            }
            if(!failed && !activeArea.Infeed.TryMount(tray))Stop("退盘落位失败");
            if(!failed){tray.SetTransferLocked(true);yield return Home(arm);}
            if(!failed && handoff)yield return Home(arm3);
            var message=failed?"退盘中断，请从落盘处取回":"已退回原料位，请取走托盘";
            FinishCycle();
            SetStatus(message);
        }

    }
}
