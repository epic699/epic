using System.Linq;
using UnityEngine;

public sealed class FactoryWarehousePanel
{
    int selected=-1;
    public void Focus(int slot)=>selected=slot;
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
        float scale=Mathf.Min(1,(bottom-128)/722);
        GUI.matrix=old*Matrix4x4.TRS(new Vector3(808-764*scale,110,0),Quaternion.identity,Vector3.one*scale);
        FactoryGUI.Panel(new Rect(0,0,1528,722));
        Label(32,20,320,"仓储管理   /   线边仓库",24);
        Label(390,24,200,$"在库    {warehouse.StoredCount} / {warehouse.SlotCount} 盘");
        Label(660,24,340,"堆垛机    "+(warehouse.Busy?(warehouse.Dispatching?"出库中":"入库中"):"空闲"));
        Label(1130,24,365,"出库口    "+(warehouse.WaitingForPickup?"等待取盘":warehouse.AtOutlet?"正在装车":"空闲"));
        if(warehouse.WaitingForPickup)FactoryGUI.Notice(1117,40);
        FactoryGUI.Fill(new Rect(30,73,1465,1),divider);
        FactoryGUI.Fill(new Rect(1095,100,1,513),divider);
        Label(32,97,1000,"按层、库位号排列     /     选择有货库位出库，或选择空位安排下一盘入库",17,true);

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
            Label(x+16,y+86,202,job?.Code??(tray?tray.name:"—"),16,true);
        }
        var slot=warehouse.Slot(selected);
        var item=warehouse.Stored(selected);
        var entry=item?line.Dispatch?.Find(item.Cargo):null;
        Label(1130,102,350,slot?slot.name:"请选择库位",23);
        Label(1130,160,360,"工件     "+(entry?.Code??(item?"自由演示":"—")));
        Label(1130,206,360,"托盘     "+(item?item.name:"—"),16);
        Label(1130,252,360,"机床     "+(entry!=null && entry.Station?entry.Station.name:"—"));
        Label(1130,298,360,"状态     "+(warehouse.Reserved(selected)?"转运中":item?
            (item.IsFinishedPart?"已加工 · 待领取":"待加工 · 已封存"):slot?"空闲":"—"));
        var reason=warehouse.OutboundError(selected);
        Label(1130,360,368,!slot?"选中库位后可操作":reason??"可出库至辊道",16,true);
        if(Action(404,"指定出库",reason==null,true))warehouse.RequestSlot(selected,source);
        if(notices.Slot(selected))FactoryGUI.Notice(1477,415);
        if(Action(468,"设为下一盘入库位",slot && !item && !warehouse.Reserved(selected) && !line.Failed))
            warehouse.SelectInbound(selected,source);
        if(Action(532,"恢复自动选空位",warehouse.PreferredSlot>=0))warehouse.SelectInbound(-1,source);
        FactoryGUI.Fill(new Rect(30,628,1465,1),divider);
        var next=warehouse.Slot(warehouse.PreferredSlot);
        Label(32,654,390,"下次入库    "+(next?next.name:"自动选择空位"));
        string instruction=!item?"选择有货库位，点击「指定出库」。出库口一次接收一盘。":
            item.IsFinishedPart?"成品已回库 · 指定出库后到出库口接盘，送至装夹台，瞄准成品按 E 卸夹领取。":
            entry!=null && (!entry.Station || entry.Station.HasFault)?
                "指定出库 → 出库口接盘 → 订单管理 / 派工 → 选中 "+entry.Code+"，指定可用机床。":
                "指定出库后，到出库口取盘或用空车接盘，再到工作区交接台按 E 送料。";
        Label(430,654,1060,warehouse.Busy?warehouse.Status:warehouse.AtOutlet?
            (warehouse.WaitingForPickup?warehouse.DockHint:"正在向推车移载"):instruction,17,true);
        GUI.matrix=old;
    }
}
