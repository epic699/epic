using System.Linq;
using UnityEngine;

public sealed class FactoryWarehousePanel
{
    int selected=-1;
    bool products,history,confirm;
    int chosen,page;
    public void Focus(int slot){products=false;selected=slot;}
    int[] grid;
    Font font;
    static readonly Color amber=new Color(.97f,.74f,.39f);
    static readonly Color divider=new Color(.22f,.27f,.29f);

    void Label(float x,float y,float width,string value,int size=18,bool muted=false)
        =>GUI.Label(new Rect(x,y,width,32),value,FactoryGUI.Text(font,size,muted));

    bool Action(float y,string title,bool enabled,bool primary=false)
    {
        bool previous=GUI.enabled;
        GUI.enabled=previous && enabled;
        bool pressed=GUI.Button(new Rect(1130,y,360,46),title,FactoryGUI.Button(font,18,primary));
        GUI.enabled=previous;
        return pressed;
    }

    public void Draw(FactoryWarehouseTransfer warehouse,FactoryProductionLine line,Font face,float bottom,string source,FactoryConsoleNotices notices)
    {
        font=face;
        if(grid==null || grid.Length!=warehouse.SlotCount)
        {
            // Keep the physical levels, but sort each row by its zero-padded slot number.
            grid=Enumerable.Range(0,warehouse.SlotCount)
                .OrderByDescending(i=>warehouse.Slot(i)?Mathf.RoundToInt(warehouse.Slot(i).transform.position.y*10):int.MinValue)
                .ThenBy(i=>warehouse.Slot(i)?warehouse.Slot(i).name:null,System.StringComparer.Ordinal).ToArray();
        }
        var old=GUI.matrix;
        FactoryGUI.Columns(bottom,1095);
        if(GUI.Button(new Rect(30,16,158,42),"线边仓库",FactoryGUI.Button(font,18,!products)))products=false;
        if(GUI.Button(new Rect(198,16,158,42),"成品交付",FactoryGUI.Button(font,18,products)))products=true;
        if(products)
        {
            DrawProducts(line);
            GUI.matrix=old;
            return;
        }
        Label(390,24,200,$"在库    {warehouse.StoredCount} / {warehouse.SlotCount} 盘");
        Label(660,24,340,"堆垛机    "+(warehouse.Busy?(warehouse.Dispatching?"出库中":"入库中"):"空闲"));
        Label(1130,24,365,"出库口    "+(warehouse.WaitingForPickup?"等待取盘":warehouse.AtOutlet?"正在装车":"空闲"));
        if(warehouse.WaitingForPickup)FactoryGUI.Notice(1117,40);
        FactoryGUI.Fill(new Rect(30,73,1028,1),divider);
        FactoryGUI.Fill(new Rect(1130,73,360,1),divider);
        Label(32,97,1000,"有空库位时可继续存入已装夹的托盘     ·     需要加工时选择库位，指定出库",17,true);

        for(int k=0;k<grid.Length;k++)
        {
            int i=grid[k];
            var socket=warehouse.Slot(i);
            if(!socket)continue;
            var tray=warehouse.Stored(i);
            bool busy=warehouse.Reserved(i),preferred=warehouse.PreferredSlot==i;
            var job=tray?line.Dispatch?.Find(tray.Cargo):null;
            float x=96+(k%4)*245,y=157+(k/4)*150;
            if(k%4==0)Label(32,y+46,62,(3-k/4)+" 层",17,true);
            if(GUI.Button(new Rect(x,y,231,131),"",FactoryGUI.Button(font,17)))selected=i;
            var tint=busy?amber:tray || preferred?FactoryGUI.Accent:FactoryGUI.Muted;
            if(selected==i)FactoryGUI.Fill(new Rect(x,y,231,4),FactoryGUI.Accent);
            if(notices.Slot(i))FactoryGUI.Notice(x+213,y+17);
            FactoryGUI.Fill(new Rect(x+17,y+24,9,9),tint);
            Label(x+36,y+12,180,socket.name,20);
            string state=busy?(warehouse.Dispatching?"出库中":"入库中"):preferred?"下次入库":
                tray?(tray.IsFinishedPart?"已加工":"待加工"):"空闲";
            Label(x+16,y+51,202,state,17,!busy && !preferred && !tray);
            Label(x+16,y+86,202,job?.DisplayName??(tray?tray.name:"—"),16,true);
        }
        var slot=warehouse.Slot(selected);
        var item=warehouse.Stored(selected);
        var entry=item?line.Dispatch?.Find(item.Cargo):null;
        Label(1130,102,350,slot?slot.name:"请选择库位",23);
        Label(1130,160,360,"工件     "+(entry?.DisplayName??(item?"自由演示":"—")));
        Label(1130,206,360,"托盘     "+(item?item.name:"—"),16);
        Label(1130,252,360,"机床     "+(entry!=null && entry.Station?entry.Station.name:"—"));
        Label(1130,298,360,"状态     "+(warehouse.Reserved(selected)?"转运中":item?
            (item.IsFinishedPart?"已加工 · 待领取":"待加工 · 已封存"):slot?"空闲":"—"));
        var reason=warehouse.OutboundError(selected);
        Label(1130,360,368,!slot?"选中库位后可操作":reason??"可出库至辊道",16,true);
        if(Action(404,"指定出库",!line.RouteMode && reason==null,true))warehouse.RequestSlot(selected,source);
        if(notices.Slot(selected))FactoryGUI.Notice(1477,415);
        if(Action(468,"设为下一盘入库位",slot && !item && !warehouse.Reserved(selected) && !line.Failed))
            warehouse.SelectInbound(selected,source);
        if(Action(532,"恢复自动选空位",warehouse.PreferredSlot>=0))warehouse.SelectInbound(-1,source);
        FactoryGUI.Fill(new Rect(30,628,1028,1),divider);
        var next=warehouse.Slot(warehouse.PreferredSlot);
        Label(1130,654,360,"下次入库    "+(next?next.name:"自动选择空位"));
        string instruction=line.RouteMode?"全线自动负责出入库，手动出库已停用。请观察上方堆垛机与出库口状态。":!item?"选择有货库位，点击「指定出库」。出库口一次接收一盘。":
            item.IsFinishedPart?"成品已回库 · 指定出库后到出库口接盘，送至装夹台，瞄准成品按 E 卸夹领取。":
            entry!=null && (!entry.Station || entry.Station.HasFault)?
                "指定出库 → 出库口接盘 → 订单派工 → 选中 "+entry.DisplayName+"，指定可用机床。":
                "指定出库后，到出库口取盘或用空车接盘，再到工作区交接台按 E 送料。";
        Label(32,654,1030,warehouse.Busy?warehouse.Status:warehouse.AtOutlet?
            (warehouse.WaitingForPickup?warehouse.DockHint:"正在向推车移载"):instruction,17,true);
        GUI.matrix=old;
    }

    void DrawProducts(FactoryProductionLine line)
    {
        var rack=line.Products;
        var rows=rack.Records;
        Label(390,23,284,$"架上库存   {rack.Count} / 12");
        Label(678,23,366,$"已交付   {rows.Count} / {line.Target} 件");
        FactoryGUI.Fill(new Rect(30,73,1028,1),divider);
        Label(32,96,730,history?"交付记录    /    最近交付在前":"成品架    /    点选货位查看工件与来源机床",18,true);
        if(GUI.Button(new Rect(870,90,185,40),history?"返回货位":"交付记录",FactoryGUI.Button(font,17))){history=!history;page=0;}
        FactoryFinishedRack.Delivery selectedRow=null;
        if(!history)
        {
            for(int i=0;i<12;i++)
            {
                float x=32+i%4*258,y=154+(2-i/4)*151;
                var item=rack.Seats[i].Occupant;
                var job=item?line.Dispatch.Find(item):null;
                if(GUI.Button(new Rect(x,y,248,137),"",FactoryGUI.Button(font,17)))chosen=i;
                FactoryGUI.Fill(new Rect(x,y,248,4),chosen==i?FactoryGUI.Accent:divider);
                Label(x+18,y+14,210,$"FG-{i+1:00}",19);
                Label(x+18,y+52,211,job?.DisplayName??"空位",21,job==null);
                Label(x+18,y+96,216,job?.Station?job.Station.name:"可上架",16,true);
            }
            selectedRow=rows.LastOrDefault(r=>r.slot==chosen+1&&!r.dispatched);
        }
        else
        {
            Label(32,148,214,"工件编号",17,true);
            Label(283,148,130,"货位",17,true);
            Label(452,148,160,"来源机床",17,true);
            Label(664,148,220,"交付时间（仿真秒）",17,true);
            Label(909,148,140,"状态",17,true);
            for(int k=0;k<8;k++)
            {
                int i=rows.Count-1-page*8-k;
                if(i<0)break;
                var row=rows[i];float y=192+k*52;
                FactoryGUI.Fill(new Rect(32,y-6,1020,1),divider);
                Label(32,y,214,FactoryDispatch.ExplainCodes(row.code));Label(283,y,130,$"FG-{row.slot:00}");
                Label(452,y,160,row.machine);Label(664,y,170,$"{row.time:F1} s");
                Label(909,y,140,row.dispatched?"已发运":"在架");
            }
            if(rows.Count==0)Label(32,213,840,"尚无交付记录",20,true);
            if(GUI.Button(new Rect(750,645,140,40),"上一页",FactoryGUI.Button(font,16)) && page>0)page--;
            if(GUI.Button(new Rect(910,645,140,40),"下一页",FactoryGUI.Button(font,16)) && (page+1)*8<rows.Count)page++;
            selectedRow=rows.LastOrDefault();
        }
        Label(1130,21,360,history?"最近交付":$"货位详情   /   FG-{chosen+1:00}",23);
        FactoryGUI.Fill(new Rect(1130,73,360,1),divider);
        Label(1130,113,360,"工件     "+FactoryDispatch.ExplainCodes(selectedRow?.code??"—"));
        Label(1130,172,360,"机床     "+(selectedRow?.machine??"—"));
        Label(1130,231,360,"交付     "+(selectedRow==null?"—":$"{selectedRow.time:F1} s"));
        Label(1130,310,360,$"已领取待上架    {line.DeliveredCount-rows.Count} 件");
        Label(1130,366,360,$"累计发运    {rows.Count-rack.Count} 件",18,true);
        bool full=rack.Count==12 && rows.Count<line.Target;
        if(Action(500,confirm?"确认发运 12 件":"整架发运",full && !line.Paused && !line.Failed,full))
        {
            if(confirm)rack.DispatchBatch();
            confirm=!confirm;
        }
        if(confirm && Action(564,"取消",true))confirm=false;
        Label(32,649,700,full?"货架已满，请整架发运后继续交付。":"卸夹后手持成品，瞄准成品架空格按 E 交付。",17,true);
    }
}
