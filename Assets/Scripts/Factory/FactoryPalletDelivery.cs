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
        public bool platform=true,waitingToReturn,advanceRequested;
        bool ownsArms,failed,interrupted;
        public bool ownsStation;
        public TransferPhase Phase {get;private set;}
        public string WaitingForStep {get;private set;}
        float gripRadius,trayHalfHeight;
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
            cart.RecordPlacement("scene/"+cart.ItemId,FactorySimulationKernel.LocationState.InPlace);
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
            yield return Slide(cart.transform,activeArea.dock.position,activeArea.dock.rotation,1.35f);
            tray.BeginTransfer();
            var pose=cart.LoadSocket.Placement(tray);
            yield return Slide(tray.transform,pose.position,pose.rotation,1.15f);
            if(!cart.LoadSocket.TryMount(tray))
            {
                yield return SlideTray(activeArea.rawSlot,1.15f);
                activeArea.Infeed.TryMount(tray);
                Stop("挂接失败，请从平台取回");
            }
            else SetStatus("接盘完成，按 E 握住推车");
            FinishCycle();
        }

        public IEnumerator Execute()
        {
            SetPhase(TransferPhase.Aligning,"对齐交接平台");
            if(cart)
            {
                yield return Slide(cart.transform,activeArea.dock.position,activeArea.dock.rotation,1.35f);
                tray.BeginTransfer();
            }
            var extents=Vector3.Scale(tray.LocalBounds.extents,tray.transform.lossyScale);
            trayHalfHeight=Mathf.Abs(extents.z);
            gripRadius=Mathf.Max(Mathf.Abs(extents.x),Mathf.Abs(extents.y))-.055f;
            var input=activeArea.Infeed;
            var pose=input.Placement(tray);
            yield return Slide(tray.transform,pose.position,pose.rotation,1.15f);
            if(!input.TryMount(tray)){Stop("平台落位失败");FinishCycle();yield break;}
            tray.SetTransferLocked(true);
            ReleaseCart();
            SetStatus("托盘已交接，空车可推走");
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
            SetStatus("等待空平台及机械臂取盘");
            while(line.Paused || owner.Reserved(activeArea) || activeArea.Infeed.Occupant ||
                !owner.ArmsReady(jobArm) || owner.jobs.Find(j=>j.activeArea==activeArea && j.waitingToReturn)!=this)
                yield return null;
            waitingToReturn=false;
            platform=true;
            LockArms();
            var direction=activeArea==area2?Vector3.right:Vector3.left;
            yield return Face(jobArm,direction);
            yield return Travel(jobArm,jobSeat.position.z);
        }

        void FinishCycle()
        {
            ReleaseStation();
            ReleaseCart();
            ReleaseArms();
            if(tray)tray.FinishTransfer();
            if(entry!=null)entry.Committed=false;
            owner.jobs.Remove(this);
            line?.Commands.Complete(delivery,failed || interrupted?Status:null);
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
            yield return Travel(sender,area.railStop);
            if(failed)yield break;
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
                yield return Travel(arm2,bridgeRail2);
                yield return Face(arm2,Vector3.left);
                yield return PutOn(arm2,bridge2,Vector3.left);
                if(failed)yield break;
                yield return SlideTray(bridge3,1.45f);
                yield return Face(arm3,Vector3.left);
                yield return Travel(arm3,bridgeRail3);
                SetStatus("3号机械臂从交接辊道接盘");
                yield return Pick(arm3,Vector3.left);
                if(failed)yield break;
                yield return AtMachine(arm3,jobSeat,1f,"3号");
                if(failed)yield break;
                yield return Travel(arm3,bridgeRail3);
                SetStatus("3号机械臂归还托盘，向2号侧移载");
                yield return PutOn(arm3,bridge3,Vector3.left);
                if(failed)yield break;
                yield return SlideTray(bridge2,1.45f);
                SetStatus("2号机械臂接回托盘");
                yield return Pick(arm2,Vector3.left);
                if(failed)yield break;
            }
            else
            {
                yield return AtMachine(jobArm,jobSeat,relay?1f:-1f,relay?"2号":"1号");
                if(failed)yield break;
            }

            yield return Travel(sender,area.railStop);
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
            float turn=arm.station==jobStation?arm.turnRail:Mathf.Clamp(seat.position.z-2f,arm.minRail,arm.maxRail);
            yield return Travel(arm,turn);
            var direction=Vector3.right*side;
            yield return Face(arm,direction);
            yield return Travel(arm,seat.position.z);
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
            yield return PutOn(arm,seat,direction,machine.carriage);
            if(failed)yield break;
            if(tray.transform.parent!=machine.carriage){Stop("工作台挂接回读失败");yield break;}
            if(tray.HasCargo)
            {
                yield return WaitForStep("加工");
                SetPhase(TransferPhase.Machining,label+"机械臂已撤离，机床开始加工");
                int operation=tray.Operation;
                platform=false;
                ReleaseArms();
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
            yield return machine.Finish();
            ReleaseStation();
            yield return Travel(arm,turn);
            yield return Face(arm,-direction);
        }

        Vector3 TrayCenter=>tray.transform.TransformPoint(tray.LocalBounds.center);
        Vector3 SeatCenter(Transform seat)=>seat.position+Vector3.up*trayHalfHeight;
        static Quaternion GripRotation(Vector3 direction)
            => Quaternion.LookRotation(direction,Vector3.Cross(direction,Vector3.up));

        Vector3 GripAt(Vector3 center,Vector3 direction)
            => center-direction*gripRadius-Vector3.up*(trayHalfHeight-.011f);

        static Vector3 Inside(Arm arm,Vector3 center,Vector3 direction)
            => center+direction*(1.06f-Vector3.Dot(center-arm.carriage.position,direction));

        IEnumerator Pick(Arm arm,Vector3 direction)
        {
            var center=TrayCenter;
            var lifted=center+Vector3.up*Lift;
            var rotation=GripRotation(direction);
            yield return arm.robot.WorkflowFingers(true);
            yield return GripMove(arm,GripAt(Inside(arm,lifted,direction),direction),rotation,"取盘进站");
            yield return GripMove(arm,GripAt(lifted,direction),rotation,"对准托盘边缘");
            yield return GripMove(arm,GripAt(center,direction),rotation,"托盘夹持位置");
            if(failed)yield break;
            yield return arm.robot.WorkflowFingers(false);
            tray.transform.SetParent(arm.robot.grip,true);
            SetPhase(TransferPhase.Carrying,arm.carriage.name+"已夹持整盘");
            tray.RecordPlacement(FactoryObjectIdentity.PathFor(arm.robot.grip),FactorySimulationKernel.LocationState.InTransit);
            arm.robot.SetWorkflowState(true,true);
            yield return CarryTo(arm,lifted,"抬盘");
            yield return CarryTo(arm,Inside(arm,lifted,direction),"带盘撤离");
            var stowed=arm.carriage.position+direction*.88f+(Mathf.Abs(direction.x)>.5f?Vector3.forward:Vector3.right)*.40f;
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
            tray.transform.SetParent(support,true);
            if(!tray.RecordPlacement(FactoryObjectIdentity.SlotFor(seat),FactorySimulationKernel.LocationState.InPlace))
            {
                Stop("目标槽位已占用");
                yield break;
            }
            arm.robot.SetWorkflowState(true,false);
            yield return arm.robot.WorkflowFingers(true);
            var rotation=GripRotation(direction);
            yield return GripMove(arm,GripAt(lifted,direction),rotation,"松爪撤离");
            yield return GripMove(arm,GripAt(Inside(arm,lifted,direction),direction),rotation,"退出工位");
        }

        IEnumerator CarryTo(Arm arm,Vector3 center,string phase)
            => GripMove(arm,arm.robot.grip.position+center-TrayCenter,arm.robot.grip.rotation,phase);

        IEnumerator GripMove(Arm arm,Vector3 point,Quaternion rotation,string phase)
        {
            if(failed)yield break;
            arm.robot.SetGripOrientation(rotation);
            yield return arm.robot.WorkflowMove(point,Mathf.Max(.45f,Vector3.Distance(arm.robot.grip.position,point)/.85f));
            if(!arm.robot.Reached(point))
                Stop(arm.carriage.name+" "+phase+"未到位，目标 "+point.ToString("F2")+" 实际 "+arm.robot.grip.position.ToString("F2"));
        }

        IEnumerator Home(Arm arm)
        {
            yield return arm.robot.WorkflowHome();
            yield return Face(arm,Vector3.right*arm.homeSide);
            yield return Travel(arm,arm.home.z);
            arm.robot.SetWorkflowState(false,false);
        }

        IEnumerator Face(Arm arm,Vector3 direction)
            => Slide(arm.robot.transform,arm.robot.transform.position,
                Quaternion.AngleAxis(Vector3.SignedAngle(Vector3.right*arm.homeSide,direction,Vector3.up),Vector3.up)*arm.homeRotation,1f);

        IEnumerator Travel(Arm arm,float rail)
        {
            if(failed)yield break;
            if(rail<arm.minRail-.001f || rail>arm.maxRail+.001f)
            {
                Stop(arm.carriage.name+"目标超出服务区");
                yield break;
            }
            var start=arm.carriage.position;
            line.ReportResource(arm.carriage.name,"Robot",start,true);
            yield return Slide(arm.carriage,new Vector3(start.x,start.y,rail),arm.carriage.rotation,1.65f);
            line.ReportResource(arm.carriage.name,"Robot",arm.carriage.position);
        }

        IEnumerator SlideTray(Transform seat,float speed)
        {
            var pose=FactoryItemSocket.Placement(tray,seat.position,seat.rotation);
            return Slide(tray.transform,pose.position,pose.rotation,speed);
        }

        IEnumerator Slide(Transform item,Vector3 position,Quaternion rotation,float speed)
        {
            var start=item.position;
            var facing=item.rotation;
            float length=Vector3.Distance(start,position);
            float angle=Quaternion.Angle(facing,rotation);
            if(length<.0001f && angle<.01f)yield break;
            float duration=Mathf.Max(.25f,Mathf.Max(length/speed,angle/95f));
            var action=line.BeginTimedAction("PalletMotion",FactoryObjectIdentity.PathFor(item),duration*WorkflowTiming.SpeedMultiplier,false);
            while(action.State==FactorySimulationKernel.ActionState.Running)
            {
                yield return null;
                float t=Mathf.SmoothStep(0f,1f,(float)action.ProgressAt(line.Simulation.Now));
                item.SetPositionAndRotation(Vector3.Lerp(start,position,t),Quaternion.Slerp(facing,rotation,t));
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
                yield return Travel(arm,activeArea.railStop);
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
