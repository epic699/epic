using System;
using System.Linq;
using UnityEngine;

// In-process equipment adapter. The inspection component samples the scene
// independently. Losing this channel must not take the inspector down with it.
[DefaultExecutionOrder(950)]
public sealed class FactoryDeviceLink : MonoBehaviour
{
    [Serializable] public sealed class Machine
    {
        public int id;
        public string code,state,operations,pallet;
        public bool available,clamped;
        public float progress;
    }
    [Serializable] public sealed class Sample
    {
        public double criticalAt,ordinaryAt;
        public int inProgress,delivered,stored,slots;
        public Machine[] machines=Array.Empty<Machine>();
        public string[] loads=Array.Empty<string>(),rack=Array.Empty<string>();
    }

    FactoryProductionLine line;
    FactoryWarehouseTransfer warehouse;
    bool pausedBeforeLoss;
    float previousScale;
    bool connected=true;
    public int LastHeartbeat {get;private set;}
    public int SyncCount {get;private set;}
    public bool Ready {get;private set;}=true;
    public string Reason {get;private set;}
    public Sample Latest {get;private set;}
    public string Status=>line.Failed?"停线":Ready?"在线":connected?"等待全量同步":"通信中断";

    internal void Initialize(FactoryProductionLine owner)
    {
        line=owner;
        warehouse=FindAnyObjectByType<FactoryWarehouseTransfer>();
        LastHeartbeat=Time.frameCount;
    }

    void LateUpdate()
    {
        if(!line || line.Failed || !connected)return;
        LastHeartbeat=Time.frameCount;
        if(!Ready)return;
        try{Collect(false);}
        catch(Exception e){Disconnect("设备采集失败："+e.Message);}
    }

    void Collect(bool full)
    {
        double now=line.Simulation.Now;
        bool ordinary=full || Latest==null || now-Latest.ordinaryAt>=5;
        if(!ordinary && now-Latest.criticalAt<1)return;
        if(!warehouse || warehouse.SlotCount==0)throw new InvalidOperationException("仓储采集点未就绪");
        var data=new Sample{
            criticalAt=now,inProgress=line.WorkInProgress,
            machines=line.AllStations.Select(s=>new Machine{
                id=s.id,code=s.name,state=s.HasFault?"故障":s.State.ToString(),available=!s.HasFault && s.State==FactoryStationState.Idle && !s.machine.IsBusy,
                progress=s.progress,operations=s.Capabilities,pallet=s.Pallet?s.Pallet.ItemId:"",clamped=s.PalletClamped}).ToArray(),
            loads=line.RegisteredItems.Values.Where(t=>t && !t.groundOnly && t.Kind==FactoryCarryable.ItemKind.Tray)
                .Select(t=>t.ItemId+" | "+t.FixtureModel+" | "+line.Simulation.Entry(t.ItemId)?.workpiece).ToArray()
        };
        if(ordinary)
        {
            data.ordinaryAt=now;
            data.delivered=line.DeliveredCount;
            data.slots=warehouse.SlotCount;
            data.rack=new string[data.slots];
            for(int i=0;i<data.slots;i++)
            {
                if(!warehouse.Slot(i))throw new InvalidOperationException("库位缺失 "+(i+1));
                var tray=warehouse.Stored(i);
                data.rack[i]=tray?tray.ItemId:"";
                if(tray)data.stored++;
            }
        }
        else
        {
            data.ordinaryAt=Latest.ordinaryAt;
            data.delivered=Latest.delivered;
            data.slots=Latest.slots;
            data.stored=Latest.stored;
            data.rack=Latest.rack;
        }
        Latest=data;
    }

    public void Disconnect(string reason="人工模拟通信中断")
    {
        if(!Ready || line.Failed)return;
        connected=Ready=false;
        Reason=reason;
        pausedBeforeLoss=line.Paused;
        previousScale=Time.timeScale;
        line.Paused=line.Simulation.Paused=true;
        Time.timeScale=0;
        line.Record("ChannelDegraded","DeviceLink","Line",reason+"，冻结执行并禁止下发",false);
    }

    public bool Reconnect()
    {
        if(Ready || line.Failed || !isActiveAndEnabled)return false;
        connected=true;
        LastHeartbeat=Time.frameCount;
        line.Record("ChannelSyncStarted","DeviceLink","Line","复核现场并重新采集全部状态");
        try
        {
            if(!line.Inspection || !line.Inspection.isActiveAndEnabled)throw new InvalidOperationException("巡检不可用");
            line.Inspection.ScanNow();
            if(line.Failed)return false;
            var error=line.LedgerConsistencyError()??(line.IsPalletOrder?line.StateConsistencyError():null);
            if(error!=null)throw new InvalidOperationException(error);
            Collect(true);
        }
        catch(Exception e)
        {
            Reason="全量同步失败："+e.Message;
            line.Record("ChannelSyncFailed","DeviceLink","Line",Reason,false);
            return false;
        }
        SyncCount++;
        Reason=null;
        line.Record("ChannelSynchronized","DeviceLink","Line","全量同步完成，保留未解除的工单挂起");
        Ready=true;
        line.Paused=line.Simulation.Paused=pausedBeforeLoss;
        Time.timeScale=previousScale;
        return true;
    }
}
