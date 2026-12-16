using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public class FactoryProductionLine : MonoBehaviour
{
    public FactoryMachineStation[] stations;
    public FactoryRobotExecutor mover;
    internal RobotGrabController[] Arms=Array.Empty<RobotGrabController>();
    public RobotGrabController DamagedArm=>Array.Find(Arms,r=>r && r.IsDamaged) ??
        (mover.robot.IsDamaged?mover.robot:null);
    public string ArmName(RobotGrabController robot)
    {
        int index=Array.IndexOf(Arms,robot);
        return index<0?"机械臂":$"{index+1} 号机械臂";
    }
    bool pausedByRobot;
    public FactoryFaultManager faults;
    public GameObject blankTemplate,shaftTemplate;
    public Transform partsRoot;
    public Transform[] outputSlots;
    public Vector3 feedStart,pickup;
    public bool directStockPickup;
    public Quaternion blankRotation,outputRotation;
    public Transform[] treads;
    public bool Running,Paused,Finished,Failed;
    public bool faultsEnabled=true;
    public int Target=12,CreatedCount,DeliveredCount;
    public string Task="准备就绪：开始订单，生产 12 件阶梯轴";
    public float Elapsed,Downtime,WorkflowElapsed;
    public string Status=>Failed?"SafetyStopped":Finished?"Finished":Paused?"Paused":Running?"Running":"Idle";
    public string LastCommandMessage {get;private set;}
    public bool LastCommandAccepted {get;private set;}
    public float LastCommandAt {get;private set;}
    public FactoryRunLog Log {get;private set;}
    [SerializeField] int simulationSeed=FactoryFaultManager.RandomSeed;
    [SerializeField] bool usePalletOrder;
    [SerializeField] FactoryMachineStation[] palletOperations=Array.Empty<FactoryMachineStation>();
    public FactoryDeviceLink DeviceLink {get;private set;}
    public FactoryHandlingMetrics Handling {get;private set;}
    public string ControlError=>Failed?"产线已安全停止":usePalletOrder && (!DeviceLink || !DeviceLink.Ready)?"设备通道降级，请先恢复并全量同步":null;
    public int SimulationSeed=>simulationSeed;
    public bool UsesPalletOrder=>usePalletOrder;
    public bool IsPalletOrder=>Simulation?.Order!=null;
    public FactorySimulationKernel Simulation {get;private set;}
    readonly Dictionary<string,FactoryCarryable> registeredItems=new Dictionary<string,FactoryCarryable>();
    internal IReadOnlyDictionary<string,FactoryCarryable> RegisteredItems=>registeredItems;
    public FactoryInspection Inspection {get;private set;}
    readonly Dictionary<string,Transform> resourceTransforms=new Dictionary<string,Transform>();
    public FactoryCommandChannel Commands {get;private set;}
    public event Action FrameCompleted;
    public bool CanPauseSimulation=>ControlError==null && (Running || Paused || (Simulation!=null && Simulation.HasPendingActions));
    public bool HasLogError=>Log!=null && !string.IsNullOrEmpty(Log.LastError);
    static string pendingRestartRun="",pendingRestartSource="";
    bool restarting;
    public int MaxParallelMachines;
    public List<FactoryWorkpiece> parts=new List<FactoryWorkpiece>();
    public float Score=>Finished?60+30*(faults.alarms.Count>0?faults.firstCorrect/(float)faults.alarms.Count:1)+10*Mathf.Clamp01(1-Downtime/Mathf.Max(1,Elapsed*8)):0;
    AudioSource audioSource;
    AudioClip tone;
    GameObject[] stock;
    [SerializeField] GameObject[] placedStockVisuals=Array.Empty<GameObject>();
    GameObject[] stockVisuals=Array.Empty<GameObject>();
    int palletStockTotal;
    [SerializeField] GameObject completeProduct,rawSupply;
    readonly List<Pose> stockPositions=new List<Pose>();
    public FactoryFinishedRack Products {get;private set;}
    public FactoryDispatch Dispatch {get;private set;}
    public FactoryCycleExperiment Experiment {get;private set;}
    public int SupplyDue=>Math.Max(0,Target-palletStockTotal);
    string SupplyRequestError=>ControlError ??
        (!rawSupply || !usePalletOrder || Finished || SupplyDue==0?"当前无需补料":null);

    bool SupplySlotOpen(Pose pose)
    {
        var center=pose.position+pose.rotation*Vector3.forward*.075f;
        return !Physics.CheckBox(center,new Vector3(.056f,.056f,.071f),pose.rotation,~0,QueryTriggerInteraction.Ignore);
    }

    internal bool CanRefillStock()
    {
        if(SupplyRequestError!=null)return false;
        Physics.SyncTransforms();
        return stockPositions.Any(SupplySlotOpen);
    }

    public int Refill(string source="OriginalComputer")
    {
        var rejection=SupplyRequestError;
        if(rejection==null && !CanRefillStock())rejection="原料架暂无可用空位";
        var command=Commands.Submit("Refill",source,"Stock",rejection);
        if(!command.Accepted)return 0;
        int added=0;
        string error=null;
        foreach(var pose in stockPositions)
        {
            if(SupplyDue<=0)break;
            if(!SupplySlotOpen(pose))continue;
            var supply=Instantiate(rawSupply,pose.position,pose.rotation);
            int index=palletStockTotal+1;
            string id="supply/"+index;
            supply.name="补料 "+index.ToString("D3");
            var item=supply.GetComponent<FactoryCarryable>();
            if(item)item.Register(this,id);
            if(!item || Simulation.Entry(id)==null)
            {
                if(item && registeredItems.TryGetValue(id,out var registered) && item==registered)
                    registeredItems.Remove(id);
                Destroy(supply);
                error="新原料登记失败，请检查原料预制体";
                break;
            }
            palletStockTotal=index;
            added++;
            Physics.SyncTransforms();
        }
        if(added>0)Record("SupplyAdded",source,"Stock","补充原料 "+added+" 件");
        Commands.Complete(command,error);
        return added;
    }
    FactoryMachineStation[] palletStations;
    public IReadOnlyList<FactoryMachineStation> AllStations=>palletStations??stations;
    public IReadOnlyList<GameObject> StockVisuals=>stockVisuals;
    public int StockTotal=>usePalletOrder?palletStockTotal:stock.Length;
    public int StockRemaining=>usePalletOrder?Mathf.Max(0,palletStockTotal-CreatedCount):stock.Count(s=>s && s.activeInHierarchy);
    public int WorkInProgress=>IsPalletOrder?Simulation.Order.InProgress:parts.Count(p=>p && p.State!=FactoryPartState.Output);
    public int PlacedOutput=>IsPalletOrder?(Products?Products.Records.Count:0):parts.Count(p=>p && p.State==FactoryPartState.Output);
    Vector3[] treadStarts;
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetRestartLink(){pendingRestartRun=pendingRestartSource="";}
    void Awake()
    {
        Simulation=new FactorySimulationKernel(simulationSeed);
        Experiment=new FactoryCycleExperiment(this);
        Handling=new FactoryHandlingMetrics(this);
        Commands=new FactoryCommandChannel((kind,source,subject,detail,ok)=>Record(kind,source,subject,detail,ok),
            ()=>Simulation.Now,()=>ControlError);
        Simulation.ActionEnded+=action=>Record(action.State==FactorySimulationKernel.ActionState.Completed?"ActionCompleted":"ActionCancelled","Simulation",action.Subject,action.Name);
        Simulation.SignalExpired+=signal=>Record("SignalTimeout","Simulation",signal.Item,signal.Unit+" / "+signal.Slot+" / "+signal.Kind,false);
        if(!GetComponent<FactorySceneAppearance>())gameObject.AddComponent<FactorySceneAppearance>();
        Application.targetFrameRate=60;QualitySettings.vSyncCount=0;
        if(usePalletOrder && !GetComponent<FactoryRenderProfile>())gameObject.AddComponent<FactoryRenderProfile>();
        palletStations=FindObjectsByType<FactoryMachineStation>(FindObjectsSortMode.None)
            .Where(station=>station.gameObject.scene==gameObject.scene).OrderBy(station=>station.id).ToArray();
        foreach(var station in palletStations)
        {
            station.line=this;
            Simulation.SetMachinePhase(station.id,(int)station.State);
        }
        var items=FindObjectsByType<FactoryCarryable>(FindObjectsSortMode.None)
            .Where(item=>item.enabled && item.gameObject.scene==gameObject.scene).ToArray();
        foreach(var item in items)
            if(item.Kind==FactoryCarryable.ItemKind.RawMaterial)
                stockPositions.Add(new Pose(item.transform.position,item.transform.rotation));
        palletStockTotal=stockPositions.Count;
        if(usePalletOrder)
        {
            Dispatch=new FactoryDispatch(this);
            if(!GetComponent<FactoryRouteDemo>())gameObject.AddComponent<FactoryRouteDemo>();
            var oldStand=GameObject.Find("Raw stock fixture");
            if(oldStand)oldStand.SetActive(false);
            Products=new GameObject("成品交付架").AddComponent<FactoryFinishedRack>();
            Products.Build(this);
        }
        faults.ResetFaults(faultsEnabled);
        PrepareStock();
        InitializeRun();
        Simulation.SampleWorldPosition=SampleWorldPosition;
        foreach(var item in items)item.Register(this);
        if(usePalletOrder)
        {
            Inspection=gameObject.AddComponent<FactoryInspection>();
            Inspection.Initialize(this);
            DeviceLink=gameObject.AddComponent<FactoryDeviceLink>();
            DeviceLink.Initialize(this);
            Commands.ReadbackFailed+=Inspection.CommandFailed;
        }
    }

    internal bool RegisterItem(FactoryCarryable item)
    {
        if(registeredItems.TryGetValue(item.ItemId,out var existing) && existing!=item)
        {
            Record("LedgerRejected","Logistics",item.ItemId,Simulation.RejectWrite(item.ItemId,"物品编号重复"),false);
            return false;
        }
        registeredItems[item.ItemId]=item;
        return true;
    }

    void SampleWorldPosition(FactorySimulationKernel.ItemState row)
    {
        Transform source;
        if(registeredItems.TryGetValue(row.id,out var item))source=item?item.transform:null;
        else if(!resourceTransforms.TryGetValue(row.id,out source))return;
        row.hasPosition=source && source.gameObject.activeInHierarchy;
        var position=row.hasPosition?source.position:Vector3.zero;
        row.x=position.x;row.y=position.y;row.z=position.z;
    }
    void PrepareStock()
    {
        var availableStock=GameObject.FindObjectsByType<Transform>(FindObjectsSortMode.None).Where(t=>t.name=="库存原料");
        // Clear the column nearest the rail before reaching over it to the next column.
        stock=(directStockPickup?availableStock.OrderByDescending(t=>Mathf.RoundToInt(t.position.x*1000)).ThenBy(t=>t.position.z):availableStock.OrderBy(t=>t.position.y).ThenBy(t=>t.position.x)).Select(t=>t.gameObject).ToArray();
        if(directStockPickup)
        {
            stockVisuals=new GameObject[stock.Length];
            for(int i=0;i<stock.Length;i++)
            {
                var placed=placedStockVisuals.FirstOrDefault(visual=>visual && visual.transform.parent==stock[i].transform);
                if(placed){stockVisuals[i]=placed;continue;}
                var visual=Instantiate(blankTemplate,stock[i].transform);stockVisuals[i]=visual;
                visual.name="待加工原料 "+(i+1).ToString("D2");visual.transform.localPosition=Vector3.zero;visual.transform.localRotation=Quaternion.identity;
                visual.SetActive(true);
                foreach(var body in visual.GetComponentsInChildren<Rigidbody>(true))
                {
                    body.isKinematic=true;
                    if(Application.isPlaying)Destroy(body);else DestroyImmediate(body);
                }
                foreach(var mesh in visual.GetComponentsInChildren<MeshFilter>())
                {
                    mesh.gameObject.layer=8;
                    if(mesh.GetComponent<Collider>())continue;
                    var collider=mesh.gameObject.AddComponent<MeshCollider>();collider.sharedMesh=mesh.sharedMesh;collider.convex=true;
                }
            }
        }
    }
    void InitializeRun()
    {
        treadStarts=treads.Select(t=>t.position).ToArray();
        audioSource=gameObject.AddComponent<AudioSource>();audioSource.volume=.12f;
        tone=AudioClip.Create("设备提示",4410,1,44100,false);
        var data=new float[4410];for(int i=0;i<data.Length;i++)data[i]=Mathf.Sin(i*880*2*Mathf.PI/44100)*(1-i/(float)data.Length)*.3f;tone.SetData(data,0);
        string previousRun=pendingRestartRun,source=pendingRestartSource;pendingRestartRun=pendingRestartSource="";
        Log=new FactoryRunLog(this,previousRun,source);Record("SceneReady","System","Line","场景就绪");
        if(previousRun!="")Record("RestartCompleted",source,"Line","已从运行 "+previousRun+" 重新载入场景");
    }
    void Update()
    {
        if(usePalletOrder && !Failed)
        {
            if(!DeviceLink)Halt("设备通信组件丢失");
            else if(DeviceLink.Ready && Time.frameCount-DeviceLink.LastHeartbeat>2)
                DeviceLink.Disconnect("设备上报心跳丢失");
        }
        Simulation.Paused=Paused || Failed || Time.timeScale==0;
        Simulation.Advance(WorkflowTiming.DeltaTime);
        Commands.Tick();
        if(Running && !Paused)
        {
            Elapsed+=Time.deltaTime;WorkflowElapsed+=WorkflowTiming.DeltaTime;
            int unavailable=AllStations.Count(s=>s.HasFault)+(mover.robot.IsDamaged || faults.Blocked(FactoryFaultKind.GripConfirmation)?1:0)+(faults.Blocked(FactoryFaultKind.FeedJam)?1:0);
            Downtime+=Time.deltaTime*unavailable;
            MaxParallelMachines=Mathf.Max(MaxParallelMachines,(IsPalletOrder?palletStations:stations).Count(s=>s.State==FactoryStationState.Processing));
        }
        foreach(var station in AllStations)station.RefreshLamp();
    }
    void LateUpdate()
    {
        if(usePalletOrder && !Failed && (!Inspection || Time.frameCount-Inspection.LastHeartbeat>2))
            Halt("独立巡检心跳丢失，现场状态不可信，请检查后重新开始");
        if(Running && !Failed)
        {
            string error=StateConsistencyError();
            if(error!=null)Halt("运行状态核验失败："+error);
        }
        FrameCompleted?.Invoke();
    }
    bool Reply(string command,string source,bool accepted,string message,FactoryAlarm alarm=null,int choice=-1)
    {
        LastCommandMessage=message;LastCommandAccepted=accepted;LastCommandAt=Time.unscaledTime;
        if(!accepted)Commands?.Submit(command,source,"Line",message);
        Record(command,source,"Line",message,accepted,alarm,choice);return accepted;
    }
    public void Record(string type,string source,string objectId,string message,bool accepted=true,FactoryAlarm alarm=null,int choice=-1){Log?.Append(type,source,objectId,message,accepted,alarm,choice);}
    public FactorySimulationKernel.TimedAction BeginTimedAction(string action,string objectId,float seconds,bool interruptible)
    {
        var scheduled=Simulation.Schedule(action,objectId,seconds,interruptible);
        Record("ActionStarted","Simulation",objectId,action+" / "+seconds.ToString("F2")+"s");
        return scheduled;
    }

    public bool StepSimulation(string source)
    {
        if(ControlError!=null)return Reply("StepSimulation",source,false,ControlError);
        if(DamagedArm)return Reply("StepSimulation",source,false,"请先修复机械臂");
        if(!Paused || Failed)return Reply("StepSimulation",source,false,"仿真须处于暂停状态");
        if(!Simulation.HasPendingActions)return Reply("StepSimulation",source,false,"当前没有待推进的事件");
        var command=Commands.Submit("StepSimulation",source,"Line");
        var stepped=Simulation.Step();
        Commands.Complete(command,stepped?null:"事件未推进");
        return Reply("StepSimulation",source,stepped,stepped?"已推进一个事件":"当前没有待推进的事件");
    }
    static bool PositiveFinite(float value)=>float.IsFinite(value) && value>0;
    public string ConfigurationError()
    {
        if(stations.Any(s=>s.id<0) || stations.Select(s=>s.id).Distinct().Count()!=stations.Length)return "机床编号必须非负且唯一";
        if(stations.Any(s=>!PositiveFinite(s.processSeconds) || !PositiveFinite(s.machine.doorSeconds) || !PositiveFinite(s.machine.tableSeconds) || !PositiveFinite(s.machine.toolSeconds)))return "加工、仓门、工作台和刀具动作时长必须是有限正数";
        if(!PositiveFinite(mover.metresPerSecond) || !float.IsFinite(mover.MinRail) || !float.IsFinite(mover.MaxRail) || mover.MinRail>mover.MaxRail || !float.IsFinite(mover.RailPosition) || mover.RailPosition<mover.MinRail || mover.RailPosition>mover.MaxRail)return "轨道速度、行程或滑台位置无效";
        if(stations.Any(s=>!float.IsFinite(s.railPosition) || s.railPosition<mover.MinRail || s.railPosition>mover.MaxRail))return "机床停靠位置超出轨道行程";
        var slots=outputSlots.Take(Target).ToArray();
        if(slots.Any(s=>!s) || slots.Distinct().Count()!=slots.Length)return "订单成品存放位缺失或重复";
        return null;
    }
    public bool StartOrder(string source="API")
    {
        if(ControlError!=null)return Reply("StartOrder",source,false,ControlError);
        var palletDemo=FindAnyObjectByType<FactoryPalletTransfer>();
        if(palletDemo && palletDemo.HasControl)return Reply("StartOrder",source,false,"整盘演示正在使用设备");
        if(Failed)return Reply("StartOrder",source,false,"已安全停止，请检查原因后重新开始");
        if(Running)return Reply("StartOrder",source,false,"订单已在运行，不能重复启动");
        if(Finished)return Reply("StartOrder",source,false,"订单已完成，请重新开始");
        if(DamagedArm)return Reply("StartOrder",source,false,ArmName(DamagedArm)+"故障，请双击修复");
        if(usePalletOrder)return StartPalletOrder(source);
        var railRobots=mover.carriage.parent.GetComponentsInChildren<RobotGrabController>();
        if(railRobots.Length!=1 || railRobots[0]!=mover.robot || !mover.robot.isActiveAndEnabled || !mover.robot.transform.IsChildOf(mover.carriage))return Reply("StartOrder",source,false,"轨道机械臂配置异常：仅允许一套活动机械臂，请重新打开主场景");
        if(mover.robot.IsDamaged)return Reply("StartOrder",source,false,"机械臂故障未解除，禁止启动");
        if(Target<=0 || Target>outputSlots.Length || Target>stations.Length*2 || (directStockPickup && Target>stockVisuals.Length))return Reply("StartOrder",source,false,"订单数量超过现有库存、工位或入库容量");
        string error=ConfigurationError()??StateConsistencyError();
        if(error!=null)return Reply("StartOrder",source,false,"启动状态核验失败："+error);
        var orderReceipt=Commands.Submit("StartOrder",source,"Line");
        Running=true;faults.ResetFaults(faultsEnabled);
        Commands.Complete(orderReceipt,Running?null:"订单未启动");
        Log.CaptureOrderStart();
        Reply("StartOrder",source,true,"订单已启动");StartCoroutine(Schedule());return true;
    }

    bool StartPalletOrder(string source)
    {
        Inspection.ScanNow();
        if(ControlError!=null)return Reply("StartOrder",source,false,ControlError);
        if(Inspection && Inspection.Count>0)return Reply("StartOrder",source,false,"请先处理巡检偏差");
        var ledgerError=LedgerConsistencyError();
        if(ledgerError!=null)return Reply("StartOrder",source,false,ledgerError);
        if(Target<=0)return Reply("StartOrder",source,false,"请先在「订单派工」录入订单");
        if(palletStockTotal==0 || (palletStockTotal<Target && !rawSupply))return Reply("StartOrder",source,false,"订单数量超过现有原料库存");
        if(palletOperations.Any(station=>!station || !station.machine || station.gameObject.scene!=gameObject.scene))
            return Reply("StartOrder",source,false,"工序配置包含无效机床");
        if(FindObjectsByType<FactoryCarryable>(FindObjectsInactive.Include,FindObjectsSortMode.None).Any(item=>item.gameObject.scene==gameObject.scene
            && !item.groundOnly && item.Kind==FactoryCarryable.ItemKind.Tray && item.HasCargo))
            return Reply("StartOrder",source,false,"有已装夹的托盘，请从空盘状态启动订单");
        if(FindObjectsByType<FactoryCarryable>(FindObjectsInactive.Include,FindObjectsSortMode.None)
            .Any(item=>item.gameObject.scene==gameObject.scene && item.Kind==FactoryCarryable.ItemKind.RawMaterial && item.Operation>0))
            return Reply("StartOrder",source,false,"演示已使用原料，请重新开始后启动正式订单");
        foreach(var station in palletStations)
        {
            station.StartedCount=station.CompletedCount=0;
            station.progress=0;
        }
        var orderReceipt=Commands.Submit("StartOrder",source,"Line");
        Simulation.StartPalletOrder(Target);
        Running=true;
        Commands.Complete(orderReceipt,Running && Simulation.Order?.Target==Target?null:"启动后订单数量不符");
        Task="订单已启动，请在电脑指定机床，再到装夹台装夹送料";
        faults.ResetFaults(faultsEnabled);
        Log.CaptureOrderStart();
        return Reply("StartOrder",source,true,Task);
    }

    internal string CheckOrderClamp(FactoryCarryable tray,FactoryCarryable material)
    {
        if(!IsPalletOrder || !Running)return null;
        if(material.Operation>0)return "成品不能重复装夹";
        if(!tray.MountedIn || !tray.MountedIn.IsFixtureBench)return "订单装夹须在人工装夹台进行";
        return Simulation.Order.CanPrepare(material.ItemId);
    }

    internal void OrderClamped(FactoryCarryable tray,FactoryCarryable material)
    {
        if(!IsPalletOrder || !Running)return;
        Simulation.Order.Prepare(material.ItemId);
        Dispatch.Bind(material,tray);
        Record("OrderClamped","Operator",material.ItemId,tray.ItemId+" / "+tray.FixtureModel);
    }

    internal string AdmissionError(FactoryCarryable tray,bool warehouse=false)
    {
        if(Inspection && Inspection.Blocked(tray))return "巡检挂起，请检查托盘及工件位置";
        if(Failed || Finished)return "本轮已结束，请从控制台重新开始";
        if(Paused)return "仿真暂停中，按 P 继续";
        if(!IsPalletOrder || !Running)return null;
        if(!tray.HasCargo)return "请先在人工装夹台装夹原料";
        if(Simulation.Order.IsFinished(tray.Cargo.ItemId))
            return warehouse?null:"加工已完成，请到人工装夹台卸料";
        return Simulation.Order.CanAccept(tray.Cargo.ItemId)?null:"请在人工装夹台重新装夹并登记原料";
    }

    internal bool OrderAdmit(FactoryCarryable tray,bool warehouse=false)
    {
        if(AdmissionError(tray,warehouse)!=null)return false;
        if(!IsPalletOrder || !Running)return true;
        if(!tray.HasCargo)return false;
        if(warehouse && Simulation.Order.IsFinished(tray.Cargo.ItemId))return true;
        if(!Simulation.Order.Accept(tray.Cargo.ItemId))return false;
        tray.SealLoad();
        if(CreatedCount!=Simulation.Order.Started)
        {
            CreatedCount=Simulation.Order.Started;
            Record("PartCreated","PalletOrder",tray.Cargo.ItemId,"订单投料 "+CreatedCount+" / "+Target);
        }
        return true;
    }

    internal void OrderProcessed(FactoryCarryable material)
    {
        if(IsPalletOrder && Running)
        {
            var job=Dispatch.Find(material);
            if(material.Operation<OperationCount(job))
            {
                job.Committed=false;
                if(RouteMode)job.Station=null;
                else job.Station=palletOperations[material.Operation];
                material.ShowMachinedProduct(FactoryRouteDemo.TypeOf(job),material.Operation);
                Record("OrderOperationProcessed","Device",material.ItemId,"工序已完成，等待转序至 "+(job.Station?job.Station.name:"兼容机床"));
                return;
            }
            if(!Simulation.Order.Finish(material.ItemId))return;
            job.Finished=true;
            Record("OrderPartProcessed","Device",material.ItemId,"加工完成，等待人工卸夹领取");
        }
        var productJob=Dispatch?.Find(material);
        if(productJob!=null)material.ShowMachinedProduct(FactoryRouteDemo.TypeOf(productJob),2);
        else if(completeProduct)material.ShowProduct(completeProduct);
        if(RouteMode)FactoryRouteDemo.Mark(material,Dispatch.Find(material));
    }

    internal FactoryMachineStation RequiredStation(FactoryCarryable tray)
        => IsPalletOrder && Running && tray && tray.Cargo?Dispatch.Find(tray.Cargo)?.Station:null;

    public bool RouteMode=>GetComponent<FactoryRouteDemo>()?.Enabled==true;
    public int OperationCount(FactoryDispatch.Job job)=>RouteMode?FactoryRouteDemo.Steps(job):Math.Max(1,palletOperations.Length);
    public bool Compatible(FactoryDispatch.Job job,int step,FactoryMachineStation station)
        =>RouteMode?GetComponent<FactoryRouteDemo>().Compatible(job,step,station):station.Supports(step);
    public float Duration(FactoryMachineStation station,FactoryCarryable tray)
    {
        var job=tray && tray.Cargo?Dispatch.Find(tray.Cargo):null;
        return RouteMode && job!=null?(float)FactoryRouteDemo.Seconds(job,tray.Operation,station):station.processSeconds;
    }
    internal bool MayUnloadFinished(FactoryCarryable material)
        => !IsPalletOrder || !Running || (material && Dispatch.Find(material)?.Finished==true);

    internal void ReportResource(string id,string type,Transform source,bool moving=false)
    {
        var position=source.position;
        string error=Simulation.SetLocation(id,type,id,moving?FactorySimulationKernel.LocationState.InTransit:FactorySimulationKernel.LocationState.InPlace,
            exclusive:false,x:position.x,y:position.y,z:position.z,hasPosition:true);
        if(error==null)resourceTransforms[id]=source;
        else Record("LedgerRejected","Logistics",id,error,false);
    }

    internal void OrderUnclamped(FactoryCarryable material)
    {
        if(!IsPalletOrder || !Running)return;
        bool claimed=Simulation.Order.Release(material.ItemId);
        Dispatch.Remove(material,claimed);
        if(!claimed)return;
        DeliveredCount=Simulation.Order.Delivered;
        Record("PartOutput","Operator",material.ItemId,"完成领取 "+DeliveredCount+" / "+Target);
        Task="已卸夹领取，请把成品放入成品架空位";
    }
    internal void ConfirmDelivery()
    {
        Task=$"成品已上架 · 已交付 {Products.Records.Count} / {Target}";
        if(Simulation.Order.Complete && Products.Records.Count==Target)CompleteOrder();
    }
    public bool SetPaused(bool pause,string source="API")
    {
        if(ControlError!=null)return Reply(pause?"Pause":"Resume",source,false,ControlError);
        if(!CanPauseSimulation)return Reply(pause?"Pause":"Resume",source,false,Failed?"安全停止不能直接继续，请检查原因后重新开始":"当前没有运行中的仿真动作");
        if(!pause && DamagedArm)return Reply("Resume",source,false,"请先修复机械臂");
        if(Paused==pause)return Reply(pause?"Pause":"Resume",source,false,pause?"订单已经暂停":"订单已经在运行");
        var command=Commands.Submit(pause?"Pause":"Resume",source,"Line");
        Paused=pause;Simulation.Paused=pause;Time.timeScale=pause?0:1;if(pause)GetComponent<FactoryMachiningAudio>()?.Silence();
        if(!Commands.Complete(command,Paused==pause && Simulation.Paused==pause && (Time.timeScale==0)==pause?null:"仿真时钟状态不一致"))return false;
        return Reply(pause?"Pause":"Resume",source,true,pause?"订单已暂停":"订单已继续；未解除的故障仍保持联锁");
    }
    public bool SetFaultExercise(bool enabled,string source="API")
    {
        if(ControlError!=null)return Reply("SetFaultExercise",source,false,ControlError);
        if(Running || Finished || Failed)return Reply("SetFaultExercise",source,false,"请在订单启动前选择报警演练模式");
        var command=Commands.Submit("SetFaultExercise",source,"Line");
        faultsEnabled=enabled;
        Commands.Complete(command,faultsEnabled==enabled?null:"报警演练设置失败");
        return Reply("SetFaultExercise",source,true,enabled?"已启用报警演练":"已选择正常生产演示");
    }
    public bool SetSpeed(float speed,string source="API")
    {
        if(ControlError!=null)return Reply("SetSpeed",source,false,ControlError);
        if(speed!=.5f && speed!=1 && speed!=1.5f && speed!=2 && speed!=3)return Reply("SetSpeed",source,false,"不支持该倍速");
        var command=Commands.Submit("SetSpeed",source,"Line");
        WorkflowTiming.SetPlaybackSpeed(speed);
        var okay=Commands.Complete(command,WorkflowTiming.PlaybackSpeed==speed?null:"倍速回读不一致");
        return Reply("SetSpeed",source,okay,okay?"演示倍速已设为 "+speed+"×":"倍速回读不一致");
    }
    public bool ToggleRobotFault(string source="API")=>ToggleArmFault(mover.robot,source);
    public bool ToggleArmFault(RobotGrabController robot,string source)
    {
        if(!robot || (robot!=mover.robot && !Arms.Contains(robot)))return false;
        if(ControlError!=null)return Reply("RobotFault",source,false,ControlError);
        if(Failed)return Reply("RobotFault",source,false,"安全停止后不能直接复位，请检查原因后重新开始");
        bool requested=!robot.IsDamaged;
        string name=ArmName(robot);
        var command=Commands.Submit("RobotFault",source,name);
        robot.ToggleDamage();
        bool okay=Commands.Complete(command,robot.IsDamaged==requested?null:"故障状态回读不一致");
        if(!okay)return Reply("RobotFault",source,false,"故障状态回读不一致");
        if(requested && Running && !Paused)pausedByRobot=SetPaused(true,source);
        if(!requested && pausedByRobot && !DamagedArm)
        {
            pausedByRobot=false;
            if(Paused)SetPaused(false,source);
        }
        return Reply("RobotFault",source,true,name+(requested?"已损坏，再次双击修复":"已修复"));
    }
    public bool ResolveAlarm(FactoryAlarm alarm,int choice,string source="API")
    {
        if(ControlError!=null)return Reply("ResolveAlarm",source,false,ControlError);
        bool known=alarm!=null && faults.alarms.Contains(alarm);
        if(Failed || !known || !alarm.active)return Reply("ResolveAlarm",source,false,"该报警已失效或产线已安全停止",known?alarm:null,choice);
        if(choice<0 || choice>=alarm.Options.Length)return Reply("ResolveAlarm",source,false,"无效的处置选项",alarm,choice);
        var command=choice==0?Commands.Submit("ResolveAlarm",source,alarm.Id):null;
        bool accepted=faults.Answer(alarm,choice);
        if(command!=null)Commands.Complete(command,accepted && !alarm.active?null:"故障仍处于联锁状态");
        return Reply("ResolveAlarm",source,accepted,alarm.Title+"："+(accepted?"已确认处置，后续动作仍须通过到位检查":alarm.feedback),alarm,choice);
    }
    public bool ExportRun(string source="API")
    {
        Reply("ExportRun",source,true,"正在导出运行日志与状态快照");
        if(!Log.Export())return Reply("ExportRun",source,false,"日志导出失败："+Log.LastError);
        LastCommandMessage="已导出至 "+Log.DirectoryPath;Debug.Log("[Factory export] "+Log.DirectoryPath);return true;
    }
    public bool Restart(string source="API")
    {
        if(restarting)return Reply("Restart",source,false,"场景正在重新载入，请等待");
        Reply("Restart",source,true,"正在保存记录并重新载入场景");
        if(!Log.Export())return Reply("Restart",source,false,"记录保存失败，保留当前运行；请修复后重试导出或重新开始："+Log.LastError);
        float previousScale=Time.timeScale;restarting=true;pendingRestartRun=Log.RunId;pendingRestartSource=source;Time.timeScale=1;
        try
        {
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(gameObject.scene.path,new UnityEngine.SceneManagement.LoadSceneParameters(UnityEngine.SceneManagement.LoadSceneMode.Single));
#else
            UnityEngine.SceneManagement.SceneManager.LoadScene(gameObject.scene.name);
#endif
            return true;
        }
        catch(Exception error) when(error is UnityException || error is ArgumentException)
        {
            restarting=false;pendingRestartRun=pendingRestartSource="";Time.timeScale=previousScale;
            return Reply("Restart",source,false,"场景重载失败；运行记录已保存："+error.Message);
        }
    }
    public void Halt(string error)
    {
        if(Failed)return;
        Failed=true;Running=false;Task="安全停止："+error;Time.timeScale=0;
        Commands.Abort(error);
        StopAllCoroutines();mover.StopAllCoroutines();mover.robot.StopAllCoroutines();
        foreach(var station in AllStations){station.StopAllCoroutines();station.machine.StopAllCoroutines();}
        GetComponent<FactoryMachiningAudio>()?.Silence();Record("SafetyStop","System","Line",error,false);Log?.Export();Debug.LogError("[Factory] "+Task);
    }
    public FactoryWorkpiece CreatePart()
    {
        if(directStockPickup && CreatedCount>=stockVisuals.Length){Halt("原料库存不足，请补充原料后重新开始订单");return null;}
        var go=new GameObject("工件 "+(++CreatedCount).ToString("D3"));go.transform.SetParent(partsRoot,false);
        var sourceStock=stock!=null && CreatedCount<=stock.Length?stock[CreatedCount-1]:null;
        go.transform.SetPositionAndRotation(feedStart,blankRotation);
        if(directStockPickup && sourceStock)go.transform.SetPositionAndRotation(sourceStock.transform.position,sourceStock.transform.rotation);
        var part=go.AddComponent<FactoryWorkpiece>();part.Id="EP-"+CreatedCount.ToString("D3");part.State=FactoryPartState.Supply;
        part.blank=directStockPickup?stockVisuals[CreatedCount-1]:Instantiate(blankTemplate,go.transform);
        part.blank.transform.SetParent(go.transform,false);part.blank.SetActive(true);part.blank.transform.localPosition=Vector3.zero;part.blank.transform.localRotation=Quaternion.identity;
        if(sourceStock)sourceStock.SetActive(false);
        part.shaft=Instantiate(shaftTemplate,go.transform);part.shaft.transform.localPosition=Vector3.zero;part.shaft.transform.rotation=outputRotation;part.shaft.SetActive(false);
        foreach(var body in go.GetComponentsInChildren<Rigidbody>(true)){body.isKinematic=true;Destroy(body);}
        foreach(var collider in go.GetComponentsInChildren<Collider>(true)){collider.enabled=false;Destroy(collider);}
        parts.Add(part);Record("PartCreated","Scheduler",part.Id,"原料投入");return part;
    }
    IEnumerator Deliver(FactoryWorkpiece part)
    {
        if(directStockPickup){Task="机械臂直接前往原料架取料 "+part.Id;yield break;}
        Task="原料 "+part.Id+" 正在送料";
        Vector3 start=feedStart;
        FactoryAlarm alarm=null;
        for(float t=0;t<2.8f;)
        {
            if(t>=1 && alarm==null)alarm=faults.Trigger(FactoryFaultKind.FeedJam,CreatedCount);
            if(alarm!=null && alarm.active){Task="送料暂停：请处理输送带卡料";yield return null;continue;}
            t+=WorkflowTiming.DeltaTime;part.transform.position=Vector3.Lerp(start,pickup,Mathf.SmoothStep(0,1,t/2.8f));
            for(int i=0;i<treads.Length;i++)if(treads[i])
            {
                float distance=Mathf.Repeat(t*.9f+Vector3.Dot(treadStarts[i]-feedStart,Vector3.forward),2.95f);
                treads[i].position=new Vector3(treadStarts[i].x,treadStarts[i].y,feedStart.z+distance);
            }
            yield return null;
        }
        part.transform.position=pickup;
        for(float t=0;t<.15f;t+=WorkflowTiming.DeltaTime)yield return null;
    }
    IEnumerator Schedule()
    {
        while(DeliveredCount<Target && !Failed)
        {
            if(Paused || mover.robot.IsDamaged){yield return null;continue;}
            var ready=stations.Where(s=>s.State==FactoryStationState.Ready && !s.HasFault).OrderBy(s=>s.waitSince).ThenBy(s=>Mathf.Abs(s.railPosition-mover.RailPosition)).FirstOrDefault();
            if(ready)
            {
                Task="取出机床 "+(ready.id+1)+" 的成品";
                string partId=ready.Part.Id;
                yield return mover.Unload(ready,outputSlots[DeliveredCount]);
                while(Paused)yield return null;
                if(Failed)yield break;
                ready.CompletedCount++;DeliveredCount++;audioSource.PlayOneShot(tone);
                Record("PartOutput","Scheduler",partId,"成品入库 "+DeliveredCount);
                Debug.Log("[Factory] OUTPUT "+DeliveredCount+" station="+ready.name);
                continue;
            }
            var idle=stations.Where(s=>s.State==FactoryStationState.Idle && s.StartedCount<2 && !s.HasFault).OrderBy(s=>s.waitSince).ThenBy(s=>Mathf.Abs(s.railPosition-mover.RailPosition)).FirstOrDefault();
            if(idle && CreatedCount<Target)
            {
                idle.State=FactoryStationState.Loading;
                var part=CreatePart();if(!part)yield break;yield return Deliver(part);
                yield return mover.Load(idle,part);
                while(Paused)yield return null;
                if(Failed)yield break;
                idle.BeginProcessing();
            }
            else yield return null;
        }
        if(Failed)yield break;
        CompleteOrder();
    }
    // Read the actual scene, including the brief handoffs before release/withdrawal finishes.
    public string LedgerConsistencyError()
    {
        if(Simulation.FirstLedgerError!=null)return "状态账本拒写："+Simulation.FirstLedgerError;
        foreach(var resource in resourceTransforms)
            if(!resource.Value || Simulation.Entry(resource.Key)==null)return "资源或登记记录丢失："+resource.Key;
        foreach(var pair in registeredItems)
        {
            var item=pair.Value;
            if(!item || item.ItemId!=pair.Key)return "物品丢失或编号已改变："+pair.Key;
            var row=Simulation.Entry(pair.Key);
            if(row==null || row.state==FactorySimulationKernel.LocationState.Unknown || string.IsNullOrWhiteSpace(row.location))
                return "物品未登记或位置未知："+pair.Key;
            var socket=item.MountedIn;
            if(socket && (socket.Occupant!=item || row.location!=socket.SlotId || row.state!=FactorySimulationKernel.LocationState.InPlace))
                return "物品与挂接槽位不一致："+pair.Key;
            var owner=socket?socket.Owner:null;
            if(row.carrier!=(owner?owner.ItemId:""))return "承载关系不一致："+pair.Key;
            if(item.Cargo && item.Cargo.MountedIn!=item.LoadSocket)return "挂接关系不一致："+pair.Key;
            if(!item.groundOnly && item.Kind==FactoryCarryable.ItemKind.Tray && row.workpiece!=(item.Cargo?item.Cargo.ItemId:""))
                return "托盘与工件绑定不一致："+pair.Key;
        }
        return null;
    }

    public string StateConsistencyError()
    {
        if(IsPalletOrder)
        {
            var order=Simulation.Order;
            var ledgerError=LedgerConsistencyError();
            if(ledgerError!=null)return ledgerError;
            if(CreatedCount!=order.Started || DeliveredCount!=order.Delivered || order.Bound+order.Delivered>order.Target
                || order.Delivered>order.Started || order.Started>order.Target)return "整盘订单计数不一致";
            for(int i=0;i<palletStations.Length;i++)
            {
                var station=palletStations[i];
                if(!station || !station.Pallet)continue;
                if(Simulation.MachinePallet(station.id)!=station.Pallet.ItemId)return "机床占用账本与实际托盘不一致："+station.name;
                if(station.Pallet.transform.parent!=station.machine.carriage)return "整盘与机床工作台占用不一致";
                for(int j=0;j<i;j++)if(palletStations[j] && palletStations[j].Pallet==station.Pallet)return "同一托盘被多台机床占用";
            }
            return null;
        }
        if(CreatedCount<0 || DeliveredCount<0 || DeliveredCount>CreatedCount || CreatedCount>Target || parts.Count!=CreatedCount)return "投料、入库计数与工件数量不一致";
        if(directStockPickup && StockRemaining+CreatedCount!=StockTotal)return "剩余库存与实际投料数量不一致";
        if(directStockPickup)
            for(int i=0;i<stock.Length;i++)
                if(stock[i].activeInHierarchy && (!stockVisuals[i] || !stockVisuals[i].activeInHierarchy || !stockVisuals[i].transform.IsChildOf(stock[i].transform)))return "原料架第 "+(i+1)+" 件库存缺失或脱离库位";
        var ids=new HashSet<string>();
        foreach(var part in parts)
        {
            if(!part || string.IsNullOrEmpty(part.Id) || !ids.Add(part.Id))return "工件对象缺失或编号为空、重复";
            if(!part.gameObject.activeInHierarchy || !part.blank || !part.shaft || !part.Visual.gameObject.activeInHierarchy || !part.Visual.GetComponentsInChildren<Renderer>().Any(r=>r.enabled))return part.Id+" 工件不可见";
            if((int)part.State<0 || (int)part.State>(int)FactoryPartState.Loaded)return part.Id+" 工件状态无效";
            int owners=stations.Count(s=>s.Part==part);
            if(owners>1)return part.Id+" 被多台机床同时占用";
            bool inMachine=part.State==FactoryPartState.Loaded || part.State==FactoryPartState.Machining || part.State==FactoryPartState.Ready;
            if(inMachine && owners!=1)return part.Id+" 工件状态与机床占用不一致";
            if((part.State==FactoryPartState.Supply || part.State==FactoryPartState.Output) && owners!=0)return part.Id+" 已在库存或成品区却仍被机床占用";
            if(part.State==FactoryPartState.Held && (mover.Held!=part || !part.transform.IsChildOf(mover.robot.grip)))return part.Id+" 夹持状态与实际夹爪挂接不一致";
            if(part.State!=FactoryPartState.Held && part.transform.IsChildOf(mover.robot.grip))return part.Id+" 挂在夹爪上但未标记为夹持";
            if(part.State==FactoryPartState.Output && (!part.HasFinishedVisual || part.blank.activeInHierarchy))return part.Id+" 入库工件未显示成品";
        }
        if(mover.Held && (!parts.Contains(mover.Held) || mover.Held.State!=FactoryPartState.Held))return "夹爪占用了未登记或状态不符的工件";
        if((mover.Moving || mover.Turning) && !mover.ArmClear)return "机械臂未撤离却在移动地轨或回转";
        foreach(var station in stations)
        {
            string label="机床 "+(station.id+1)+" ";
            if(station.Pallet)
            {
                if(station.Part || station.Pallet.transform.parent!=station.machine.carriage)return label+"整盘占用与工作台回读不一致";
                continue;
            }
            if(station.StartedCount<station.CompletedCount || station.CompletedCount<0)return label+"加工、入库计数不一致";
            if((int)station.State<0 || (int)station.State>(int)FactoryStationState.Fault)return label+"状态无效";
            if(station.State==FactoryStationState.Idle && station.Part)return label+"空闲却仍占用工件";
            if(station.State!=FactoryStationState.Idle && station.State!=FactoryStationState.Loading && !station.Part)return label+"工作状态缺少工件";
            if(station.Part)
            {
                var part=station.Part;
                if(!parts.Contains(part) || part.StationId!=station.id)return label+"占用的工件未登记或工位编号不符";
                bool valid=station.State==FactoryStationState.Loading && part.State==FactoryPartState.Loaded
                    || station.State==FactoryStationState.Processing && part.State==FactoryPartState.Machining
                    || station.State==FactoryStationState.Ready && part.State==FactoryPartState.Ready
                    || station.State==FactoryStationState.Unloading && (part.State==FactoryPartState.Ready || part.State==FactoryPartState.Held)
                    || station.State==FactoryStationState.Fault && (part.State==FactoryPartState.Loaded || part.State==FactoryPartState.Machining || part.State==FactoryPartState.Ready);
                if(!valid)return label+"工位状态与工件状态不一致";
                if(mover.Held==part && station.State!=FactoryStationState.Unloading)return label+"与夹爪重复占用工件";
            }
            if(station.machine.IsProcessing && (!station.Part || !station.ArmClear || station.machine.DoorIsOpen || station.machine.DoorIsMoving))return label+"加工联锁与门、机械臂或工件状态不一致";
        }
        if(stations.Sum(s=>s.CompletedCount)!=DeliveredCount || stations.Sum(s=>s.StartedCount)>CreatedCount)return "机床处理数量与订单计数不一致";
        if(PlacedOutput<DeliveredCount || PlacedOutput>DeliveredCount+1)return "成品放置数量与入库确认数量不一致";
        return null;
    }
    public string CompletionError()
    {
        if(IsPalletOrder)
        {
            if(!Simulation.Order.Complete)return "整盘订单尚未完成全部工件领取";
            if(Inspection && Inspection.Count>0)return "存在未恢复的巡检偏差";
            if(palletStations.Any(station=>!station || station.Pallet || !string.IsNullOrEmpty(Simulation.MachinePallet(station.id))))
                return "机床仍占用托盘或未释放预订";
            if(PlacedOutput!=Target)return "尚有成品未上架交付";
            var claimed=new HashSet<string>();
            foreach(var ticket in Dispatch.Tickets)
                foreach(var job in ticket.Jobs)
                {
                    if(!job.Delivered || !job.Claimed || !job.Finished || !job.Material || job.Tray || !claimed.Add(job.Material.ItemId))
                        return "订单工件领取或解绑记录不一致："+job.Code;
                    var row=Simulation.Entry(job.Material.ItemId);
                    if(row==null || row.operation!=OperationCount(job) || !string.IsNullOrEmpty(row.carrier))
                        return "已领取工件的加工或承载状态不一致："+job.Code;
                }
            if(claimed.Count!=Target)return "已领取工件数与订单不一致";
            if(palletStations.Sum(s=>s.CompletedCount)!=Dispatch.Tickets.Sum(t=>t.Jobs.Sum(j=>OperationCount(j))))
                return "机床累计完成工序数与订单不一致";
            return StateConsistencyError();
        }
        if(CreatedCount!=Target || DeliveredCount!=Target)return "投料或入库计数未达到订单数量";
        if(parts.Count!=Target || parts.Any(p=>!p) || parts.Select(p=>p.Id).Any(string.IsNullOrEmpty) || parts.Select(p=>p.Id).Distinct().Count()!=Target)return "工件对象缺失或编号重复";
        if(parts.Any(p=>p.State!=FactoryPartState.Output || !p.gameObject.activeInHierarchy || !p.HasFinishedVisual || (p.blank && p.blank.activeInHierarchy)))return "存在未入库、隐藏或未完成加工的工件";
        if(mover.Held || stations.Any(s=>s.Part || s.State!=FactoryStationState.Idle))return "机械臂或机床仍占用工件";
        if(stations.Sum(s=>s.StartedCount)!=CreatedCount || stations.Sum(s=>s.CompletedCount)!=DeliveredCount)return "机床处理数量与订单计数不一致";
        if(directStockPickup && StockRemaining!=StockTotal-CreatedCount)return "剩余库存与实际投料数量不一致";
        return StateConsistencyError();
    }
    void CompleteOrder()
    {
        string error=CompletionError();
        if(error!=null){Halt("结单核验失败："+error);return;}
        Running=false;Finished=true;Task="订单完成："+DeliveredCount+" 件阶梯轴已入库";audioSource.PlayOneShot(tone);
        if(IsPalletOrder)Task="订单完成："+DeliveredCount+" 件已上架交付";
        Record("OrderReconciled","Scheduler","Line","工件、入库、设备释放与库存核对通过");
        Record("OrderCompleted","Scheduler","Line",Task);Log.Export();
        Debug.Log("[Factory] ORDER COMPLETE count="+DeliveredCount+" parallel="+MaxParallelMachines+" score="+Score);
    }
    void OnApplicationQuit()
    {
        if(Log==null)return;
        Record("RunExited","UnityLifecycle","Line","停止播放或退出应用，保存当前现场；不代表订单完成");
        if(!Log.Export())Debug.LogWarning("[Factory exit] 退出前记录保存失败："+Log.LastError);
    }
    void OnDestroy(){Time.timeScale=1;if(tone)Destroy(tone);}
}
