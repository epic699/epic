using System.Collections.Generic;
using UnityEngine;

// Only new order arrivals have a read state. Everything else is derived from
// the live command, warehouse and production state, shared by both consoles.
public sealed class FactoryConsoleNotices
{
    public enum Page { Monitor, Orders, Warehouse }
    public readonly struct Entry
    {
        public readonly Page page;
        public readonly int index,part;
        public readonly string title;
        public Entry(Page page,string title,int index=-1,int part=0)
        {this.page=page;this.title=title;this.index=index;this.part=part;}
    }

    readonly List<Entry> entries=new List<Entry>();
    readonly HashSet<FactoryDispatch.Ticket> seen=new HashSet<FactoryDispatch.Ticket>();
    readonly HashSet<int> tickets=new HashSet<int>(),slots=new HashSet<int>();
    readonly HashSet<FactoryDispatch.Job> jobs=new HashSet<FactoryDispatch.Job>();
    FactoryDispatch.Ticket viewing;
    float openedAt;
    int cursor;
    public int Count=>entries.Count;
    public Entry Current=>entries[cursor];
    public bool HasMonitor {get;private set;}
    public bool HasOrders {get;private set;}
    public bool HasWarehouse {get;private set;}
    public bool CanRefillStock {get;private set;}
    public bool Unread(FactoryDispatch.Ticket ticket)=>!seen.Contains(ticket);
    public bool Ticket(int i)=>tickets.Contains(i);
    public bool Job(FactoryDispatch.Job job)=>jobs.Contains(job);
    public bool Slot(int i)=>slots.Contains(i);
    public void Next(){if(Count>0)cursor=(cursor+1)%Count;}

    public void Observe(FactoryDispatch.Ticket ticket,float now)
    {
        if(viewing!=ticket){viewing=ticket;openedAt=now;}
        if(ticket!=null && now-openedAt>=1.5f)seen.Add(ticket);
    }

    void Add(Page page,string text,int index=-1,int part=0)
    {
        entries.Add(new Entry(page,text,index,part));
        if(page==Page.Monitor)HasMonitor=true;
        if(page==Page.Warehouse)HasWarehouse=true;
        if(page==Page.Orders)
        {
            HasOrders=true;
            if(index>=0)tickets.Add(index);
        }
    }

    public void Refresh(FactoryProductionLine line,FactoryWarehouseTransfer warehouse,FactoryPalletTransfer work)
    {
        var previous=Count>0?Current:default;
        bool hadMonitor=HasMonitor;
        entries.Clear();
        tickets.Clear();
        jobs.Clear();
        slots.Clear();
        HasMonitor=HasWarehouse=HasOrders=false;
        CanRefillStock=false;
        cursor=0;
        if(line.Failed)Add(Page.Monitor,"产线停机 · 查看原因",0);
        else if(line.DeviceLink && !line.DeviceLink.Ready)Add(Page.Monitor,"设备离线 · 恢复通信",0);
        if(line.Inspection && line.Inspection.Count>0)
            Add(Page.Monitor,"巡检偏差 "+line.Inspection.Count+" 项",1);
        if(line.Commands.Failures.Count>0)
            Add(Page.Monitor,"失败回执待确认 "+line.Commands.Failures.Count+" 条",2);

        if(line.Dispatch!=null && !line.Finished && line.ControlError==null && !line.faults.AnyActive)
            CollectActions(line,warehouse,work);
        // Surface a new alert once. Subsequent refreshes must not undo Next.
        if(HasMonitor && !hadMonitor)return;
        for(int i=0;i<Count;i++)
            if(entries[i].title==previous.title && entries[i].page==previous.page){cursor=i;break;}
    }

    void CollectActions(FactoryProductionLine line,FactoryWarehouseTransfer warehouse,FactoryPalletTransfer work)
    {
        var book=line.Dispatch;
        seen.RemoveWhere(t=>!System.Linq.Enumerable.Contains(book.Tickets,t));
        for(int i=0;i<book.Tickets.Count;i++)
        {
            var ticket=book.Tickets[i];
            if(Unread(ticket))Add(Page.Orders,(ticket.Urgent?"加急新单  ":"新订单  ")+ticket.DisplayName,i);
            for(int j=0;j<ticket.Jobs.Count;j++)
            {
                var job=ticket.Jobs[j];
                if(line.RouteMode || job.Suspended || job.Claimed || job.Committed)continue;
                string action=null;
                if(job.Editable && job.Station && job.Station.HasFault)action="故障改派";
                else if(job.Editable && job.Material && !job.Station)action="待派工";
                else if(job.Finished && job.Tray && job.Tray.CanPickUp)
                {
                    int area=work?work.ReturnArea(job.Tray):0;
                    if(area!=0)action=area+" 号区取盘";
                    else if(job.Tray.MountedIn && job.Tray.MountedIn.IsFixtureBench)action="卸夹领取";
                }
                if(action==null)continue;
                jobs.Add(job);
                Add(Page.Orders,action+"  "+job.DisplayName,i,j);
            }
        }
        if(warehouse)
        {
            if(warehouse.RejectedTray)Add(Page.Warehouse,"入库退盘 · 请取回");
            if(!line.RouteMode && warehouse.WaitingForPickup)Add(Page.Warehouse,"出库口 · 等待接盘");
            for(int i=0;!line.RouteMode && i<warehouse.SlotCount;i++)
            {
                var tray=warehouse.Stored(i);
                if(!tray || warehouse.OutboundError(i)!=null)continue;
                slots.Add(i);
                Add(Page.Warehouse,warehouse.Slot(i).name+(tray.IsFinishedPart?" · 成品可领取":" · 待出库"),i);
            }
        }
        CanRefillStock=!line.RouteMode && line.CanRefillStock();
        foreach(var machine in line.AllStations)
            if(machine.Unavailable && line.Experiment.Remaining(machine)==null)
                Add(Page.Orders,machine.name+" · 待恢复");
    }
}
