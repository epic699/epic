using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public class FactoryProductionLine : MonoBehaviour
{
    public FactoryMachineStation[] stations;
    public FactoryRobotExecutor mover;
    public FactoryRobotExecutor[] movers=Array.Empty<FactoryRobotExecutor>();
    public bool importedLayout;
    public FactoryRobotExecutor[] Movers=>movers.Length>0?movers:new[]{mover};
    public bool RobotFault=>Movers.Any(m=>m.robot.IsDamaged);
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
    public int MaxParallelMachines;
    public List<FactoryWorkpiece> parts=new List<FactoryWorkpiece>();
    public float Score=>Finished?60+30*(faults.enabledForOrder?faults.firstCorrect/3f:1)+10*Mathf.Clamp01(1-Downtime/Mathf.Max(1,Elapsed*8)):0;
    AudioSource audioSource;
    AudioClip tone;
    GameObject[] stock;
    GameObject[] stockVisuals=Array.Empty<GameObject>();
    public IReadOnlyList<GameObject> StockVisuals=>stockVisuals;
    public int StockTotal=>stock.Length;
    public int StockRemaining=>stock.Count(s=>s && s.activeInHierarchy);
    public int WorkInProgress=>parts.Count(p=>p && p.State!=FactoryPartState.Output);
    public int PlacedOutput=>parts.Count(p=>p && p.State==FactoryPartState.Output);
    Vector3[] treadStarts;
    void Awake()
    {
        if(!importedLayout)gameObject.AddComponent<FactorySceneAppearance>();
        if(movers.Length==0)movers=new[]{mover};
        foreach(var station in stations)if(!station.executor)station.executor=mover;
        Application.targetFrameRate=60;QualitySettings.vSyncCount=0;
        foreach(var station in stations)station.line=this;
        faults.ResetFaults(faultsEnabled);
        var availableStock=GameObject.FindObjectsByType<Transform>(FindObjectsSortMode.None).Where(t=>t.name=="库存原料");
        // Clear the column nearest the rail before reaching over it to the next column.
        stock=(directStockPickup?availableStock.OrderByDescending(t=>Mathf.RoundToInt(t.position.x*1000)).ThenBy(t=>t.position.z):availableStock.OrderBy(t=>t.position.y).ThenBy(t=>t.position.x)).Select(t=>t.gameObject).ToArray();
        if(directStockPickup)
        {
            stockVisuals=new GameObject[stock.Length];
            for(int i=0;i<stock.Length;i++)
            {
                var visual=Instantiate(blankTemplate,stock[i].transform);stockVisuals[i]=visual;
                visual.name="待加工原料 "+(i+1).ToString("D2");visual.transform.localPosition=Vector3.zero;visual.transform.localRotation=Quaternion.identity;
                visual.SetActive(true);
                foreach(var body in visual.GetComponentsInChildren<Rigidbody>(true)){body.isKinematic=true;Destroy(body);}
                foreach(var mesh in visual.GetComponentsInChildren<MeshFilter>())
                {
                    mesh.gameObject.layer=8;
                    if(mesh.GetComponent<Collider>())continue;
                    var collider=mesh.gameObject.AddComponent<MeshCollider>();collider.sharedMesh=mesh.sharedMesh;collider.convex=true;
                }
            }
        }
        treadStarts=treads.Select(t=>t.position).ToArray();
        audioSource=gameObject.AddComponent<AudioSource>();audioSource.volume=.12f;
        tone=AudioClip.Create("设备提示",4410,1,44100,false);
        var data=new float[4410];for(int i=0;i<data.Length;i++)data[i]=Mathf.Sin(i*880*2*Mathf.PI/44100)*(1-i/(float)data.Length)*.3f;tone.SetData(data,0);
        Log=new FactoryRunLog(this);Record("SceneReady","System","Line","场景就绪");
    }
    void Update()
    {
        if(Running && !Paused)
        {
            Elapsed+=Time.deltaTime;WorkflowElapsed+=WorkflowTiming.DeltaTime;
            int unavailable=stations.Count(s=>s.HasFault)+(movers.Count(m=>m.robot.IsDamaged)+(faults.Blocked(FactoryFaultKind.GripConfirmation)?1:0))+(faults.Blocked(FactoryFaultKind.FeedJam)?1:0);
            Downtime+=Time.deltaTime*unavailable;
            MaxParallelMachines=Mathf.Max(MaxParallelMachines,stations.Count(s=>s.State==FactoryStationState.Processing));
        }
        foreach(var station in stations)station.RefreshLamp();
    }
    bool Reply(string command,string source,bool accepted,string message)
    {
        LastCommandMessage=message;LastCommandAccepted=accepted;LastCommandAt=Time.unscaledTime;
        Record(command,source,"Line",message,accepted);return accepted;
    }
    public void Record(string type,string source,string objectId,string message,bool accepted=true){Log?.Append(type,source,objectId,message,accepted);}
    public bool StartOrder(string source="API")
    {
        if(Failed)return Reply("StartOrder",source,false,"已安全停止，请检查原因后重新开始");
        if(Running)return Reply("StartOrder",source,false,"订单已在运行，不能重复启动");
        if(Finished)return Reply("StartOrder",source,false,"订单已完成，请重新开始");
        if(Movers.Length>1 && Movers.Sum(m=>m.cellOutputs.Length)!=Target)return Reply("StartOrder",source,false,"订单数量与单元容量不一致");
        if(Movers.Any(m=>m.carriage.parent.GetComponentsInChildren<RobotGrabController>().Length!=1 || !m.robot.isActiveAndEnabled || !m.robot.transform.IsChildOf(m.carriage)) || Movers.Select(m=>m.robot).Distinct().Count()!=Movers.Length)return Reply("StartOrder",source,false,"分区机械臂配置异常，请检查机器人与轨道绑定");
        if(RobotFault)return Reply("StartOrder",source,false,"机械臂故障未解除，禁止启动");
        if(Target<=0 || Target>outputSlots.Length || Target>stations.Length*2 || (directStockPickup && Target>stockVisuals.Length))return Reply("StartOrder",source,false,"订单数量超过现有库存、工位或入库容量");
        Running=true;faults.ResetFaults(faultsEnabled);
        Reply("StartOrder",source,true,"订单已启动");StartCoroutine(movers.Length>1?ScheduleCells():Schedule());return true;
    }
    public bool SetPaused(bool pause,string source="API")
    {
        if(Failed || !Running)return Reply(pause?"Pause":"Resume",source,false,Failed?"安全停止不能直接继续，请检查原因后重新开始":"当前没有运行中的订单");
        if(Paused==pause)return Reply(pause?"Pause":"Resume",source,false,pause?"订单已经暂停":"订单已经在运行");
        Paused=pause;Time.timeScale=pause?0:1;if(pause)GetComponent<FactoryMachiningAudio>()?.Silence();
        return Reply(pause?"Pause":"Resume",source,true,pause?"订单已暂停":"订单已继续；未解除的故障仍保持联锁");
    }
    public bool SetFaultExercise(bool enabled,string source="API")
    {
        if(Running || Finished || Failed)return Reply("SetFaultExercise",source,false,"请在订单启动前选择报警演练模式");
        faultsEnabled=enabled;return Reply("SetFaultExercise",source,true,enabled?"已启用报警演练":"已选择正常生产演示");
    }
    public bool SetSpeed(float speed,string source="API")
    {
        if(speed!=.5f && speed!=1 && speed!=1.5f && speed!=2 && speed!=3)return Reply("SetSpeed",source,false,"不支持该倍速");
        WorkflowTiming.SetPlaybackSpeed(speed);return Reply("SetSpeed",source,true,"演示倍速已设为 "+speed+"×");
    }
    public bool ToggleRobotFault(string source="API"){return ToggleRobotFault(mover,source);}
    public bool ToggleRobotFault(FactoryRobotExecutor selected,string source)
    {
        if(Failed)return Reply("RobotFault",source,false,"安全停止后不能直接复位，请检查原因后重新开始");
        selected.robot.ToggleDamage();return Reply("RobotFault",source,true,selected.robot.IsDamaged?"机械臂故障已置入，运动联锁保持":"机械臂故障已复位");
    }
    public bool ResolveAlarm(FactoryAlarm alarm,int choice,string source="API")
    {
        if(Failed || alarm==null || !faults.alarms.Contains(alarm) || !alarm.active)return Reply("ResolveAlarm",source,false,"该报警已失效或产线已安全停止");
        if(choice<0 || choice>=alarm.Options.Length)return Reply("ResolveAlarm",source,false,"无效的处置选项");
        bool accepted=faults.Answer(alarm,choice);
        return Reply("ResolveAlarm",source,accepted,alarm.Title+"："+(accepted?"已确认处置，后续动作仍须通过到位检查":alarm.feedback));
    }
    public bool ExportRun(string source="API")
    {
        Reply("ExportRun",source,true,"正在导出运行日志与状态快照");
        if(!Log.Export())return Reply("ExportRun",source,false,"日志导出失败："+Log.LastError);
        LastCommandMessage="已导出运行日志与状态快照";Debug.Log("[Factory export] "+Log.DirectoryPath);return true;
    }
    public void Restart(string source="API")
    {
        Reply("Restart",source,true,"重新载入场景");Log.Export();Time.timeScale=1;
#if UNITY_EDITOR
        UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(gameObject.scene.path,new UnityEngine.SceneManagement.LoadSceneParameters(UnityEngine.SceneManagement.LoadSceneMode.Single));
#else
        UnityEngine.SceneManagement.SceneManager.LoadScene(gameObject.scene.name);
#endif
    }
    public void Halt(string error){Failed=true;Running=false;Task="安全停止："+error;Time.timeScale=0;GetComponent<FactoryMachiningAudio>()?.Silence();Record("SafetyStop","System","Line",error,false);Log?.Export();Debug.LogError("[Factory] "+Task);}
    public FactoryWorkpiece CreatePart(FactoryRobotExecutor owner=null)
    {
        int stockIndex=CreatedCount;
        if(owner && owner.cellWorkflow)stockIndex=stock.Select((s,i)=>new{s,i}).Where(v=>v.s.activeInHierarchy && v.s.transform.IsChildOf(owner.inputRoot)).OrderBy(v=>Mathf.Abs(v.s.transform.position.x-owner.carriage.position.x)).ThenBy(v=>v.s.transform.position.z).Select(v=>v.i).DefaultIfEmpty(-1).First();
        if(directStockPickup && (stockIndex<0 || stockIndex>=stockVisuals.Length)){Halt("原料库存不足，请补充原料后重新开始订单");return null;}
        var go=new GameObject("工件 "+(++CreatedCount).ToString("D3"));go.transform.SetParent(partsRoot,false);
        var sourceStock=stock!=null && stockIndex<stock.Length?stock[stockIndex]:null;
        go.transform.SetPositionAndRotation(feedStart,blankRotation);
        if(directStockPickup && sourceStock)go.transform.SetPositionAndRotation(sourceStock.transform.position,sourceStock.transform.rotation);
        var part=go.AddComponent<FactoryWorkpiece>();part.Id="EP-"+CreatedCount.ToString("D3");part.Serial=CreatedCount;part.CellId=owner?owner.cellId:0;part.State=FactoryPartState.Supply;
        part.blank=directStockPickup?stockVisuals[stockIndex]:Instantiate(blankTemplate,go.transform);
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
    IEnumerator ScheduleCells()
    {
        foreach(var worker in movers)StartCoroutine(ScheduleCell(worker));
        while(DeliveredCount<Target && !Failed)yield return null;
        if(!Failed)CompleteOrder();
    }
    IEnumerator ScheduleCell(FactoryRobotExecutor worker)
    {
        int created=0,delivered=0,quota=worker.cellOutputs.Length;
        var local=stations.Where(s=>s.executor==worker).ToArray();
        while(delivered<quota && !Failed)
        {
            if(Paused || worker.robot.IsDamaged){yield return null;continue;}
            var ready=local.Where(s=>s.State==FactoryStationState.Ready && !s.HasFault).OrderBy(s=>s.waitSince).FirstOrDefault();
            if(ready)
            {
                string id=ready.Part.Id;yield return worker.Unload(ready,worker.cellOutputs[delivered]);if(Failed)yield break;
                ready.CompletedCount++;delivered++;DeliveredCount++;audioSource.PlayOneShot(tone);
                Record("PartOutput","Cell"+worker.cellId,id,"分区成品入库 "+delivered);continue;
            }
            var idle=local.Where(s=>s.State==FactoryStationState.Idle && s.StartedCount<2 && !s.HasFault).OrderBy(s=>s.waitSince).FirstOrDefault();
            if(idle && created<quota)
            {
                idle.State=FactoryStationState.Loading;var part=CreatePart(worker);if(!part)yield break;created++;
                yield return worker.Load(idle,part);if(Failed)yield break;idle.BeginProcessing();
            }
            else yield return null;
        }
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
                if(Failed)yield break;
                ready.CompletedCount++;DeliveredCount++;audioSource.PlayOneShot(tone);
                Record("PartOutput","Scheduler",partId,"成品入库 "+DeliveredCount);
                Debug.Log("[Factory] OUTPUT "+DeliveredCount+" station="+ready.id);
                continue;
            }
            var idle=stations.Where(s=>s.State==FactoryStationState.Idle && s.StartedCount<2 && !s.HasFault).OrderBy(s=>s.waitSince).ThenBy(s=>Mathf.Abs(s.railPosition-mover.RailPosition)).FirstOrDefault();
            if(idle && CreatedCount<Target)
            {
                idle.State=FactoryStationState.Loading;
                var part=CreatePart();if(!part)yield break;yield return Deliver(part);
                yield return mover.Load(idle,part);
                if(Failed)yield break;
                idle.BeginProcessing();
            }
            else yield return null;
        }
        if(Failed)yield break;
        CompleteOrder();
    }
    public string CompletionError()
    {
        if(CreatedCount!=Target || DeliveredCount!=Target)return "投料或入库计数未达到订单数量";
        if(parts.Count!=Target || parts.Any(p=>!p) || parts.Select(p=>p.Id).Any(string.IsNullOrEmpty) || parts.Select(p=>p.Id).Distinct().Count()!=Target)return "工件对象缺失或编号重复";
        if(parts.Any(p=>p.State!=FactoryPartState.Output || !p.gameObject.activeInHierarchy || !p.HasFinishedVisual || (p.blank && p.blank.activeInHierarchy)))return "存在未入库、隐藏或未完成加工的工件";
        if(Movers.Any(m=>m.Held) || stations.Any(s=>s.Part || s.State!=FactoryStationState.Idle))return "机械臂或机床仍占用工件";
        if(stations.Sum(s=>s.StartedCount)!=CreatedCount || stations.Sum(s=>s.CompletedCount)!=DeliveredCount)return "机床处理数量与订单计数不一致";
        if(directStockPickup && StockRemaining!=StockTotal-CreatedCount)return "剩余库存与实际投料数量不一致";
        return null;
    }
    void CompleteOrder()
    {
        string error=CompletionError();
        if(error!=null){Halt("结单核验失败："+error);return;}
        Running=false;Finished=true;Task="订单完成："+DeliveredCount+" 件阶梯轴已入库";audioSource.PlayOneShot(tone);
        Record("OrderReconciled","Scheduler","Line","工件、入库、设备释放与库存核对通过");
        Record("OrderCompleted","Scheduler","Line",Task);Log.Export();
        Debug.Log("[Factory] ORDER COMPLETE count="+DeliveredCount+" parallel="+MaxParallelMachines+" score="+Score);
    }
    void OnDestroy(){Time.timeScale=1;if(tone)Destroy(tone);}
}
