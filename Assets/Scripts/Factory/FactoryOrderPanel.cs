using System.Linq;
using UnityEngine;

// Shared by the desk computer and the overhead console.
public sealed class FactoryOrderPanel
{
    int ticketIndex,partIndex,quantity=12;
    bool urgent;
    string feedback;
    FactoryMachineStation confirm;
    FactoryPalletTransfer transfer;
    public int TicketIndex=>ticketIndex;
    public void Focus(FactoryConsoleNotices.Entry entry)
    {
        if(entry.index>=0){ticketIndex=entry.index;partIndex=entry.part;}
        confirm=null;
        feedback=null;
    }
    Font font;
    bool Button(float x,float y,float width,string label,bool selected=false,bool enabled=true)
    {
        var previous=GUI.enabled;
        GUI.enabled=previous && enabled;
        var click=GUI.Button(new Rect(x,y,width,34),label,FactoryGUI.Button(font,16,selected));
        GUI.enabled=previous;
        return click;
    }
    void Label(float x,float y,float width,string text,bool muted=false,int size=17)
        =>GUI.Label(new Rect(x,y,width,30),text,FactoryGUI.Text(font,size,muted));

    public void Draw(FactoryProductionLine line,Font face,float bottom,FactoryConsoleNotices notices)
    {
        var book=line.Dispatch;
        if(book==null)return;
        if(!transfer)transfer=Object.FindAnyObjectByType<FactoryPalletTransfer>();
        font=face;
        var old=GUI.matrix;
        FactoryGUI.Columns(bottom,1001);
        Label(28,19,370,"订单管理   /   工件派工",false,24);
        var next=book.Next;
        Label(430,22,480,"下次装夹    "+(next==null?"已全部绑定":next.Code+"   ·   "+(next.Station?next.Station.name:"待指定")),true);
        Label(1022,22,295,$"待补原料   {line.SupplyDue} 件     在制   {line.WorkInProgress} 件");
        if(Button(1324,18,172,"补充空位原料",false,line.SupplyDue>0 && !line.Finished && !line.Failed))
        {
            var n=line.Refill();
            feedback=n>0?"已向原库存空位补入 "+n+" 件原料":"暂无空位，请先取走原料";
        }
        FactoryGUI.Fill(new Rect(26,65,954,1),FactoryGUI.Muted);
        if(line.SupplyDue>0 && !line.Finished)FactoryGUI.Notice(1490,23);
        Label(28,80,268,"订单   /   "+book.Tickets.Count+" 单");
        int start=ticketIndex/7*7;
        for(int i=start;i<Mathf.Min(start+7,book.Tickets.Count);i++)
        {
            var t=book.Tickets[i];
            string prefix=notices.Unread(t)?"新 · ":"";
            if(Button(26,120+42*(i-start),268,$"{prefix}{t.Number}   {(t.Urgent?"加急":"普通")}   {t.Delivered} / {t.Jobs.Count}",i==ticketIndex))
            {ticketIndex=i;partIndex=0;feedback=null;confirm=null;}
            if(notices.Ticket(i))FactoryGUI.Notice(282,129+42*(i-start));
        }
        if(Button(26,424,128,"上一页",false,start>0)){ticketIndex=start-7;partIndex=0;}
        if(Button(164,424,130,"下一页",false,start+7<book.Tickets.Count)){ticketIndex=start+7;partIndex=0;}
        Label(28,484,126,"录入新订单",false,19);
        var current=book.Tickets[ticketIndex];
        if(Button(154,474,140,current.Urgent?"本单转普通":"本单加急",current.Urgent,!line.Failed && current.Jobs.Any(j=>j.Editable)))
            book.Priority(current);
        if(Button(26,528,50,"−"))quantity=Mathf.Max(1,quantity-1);
        Label(94,530,86,quantity+" 件");
        if(Button(159,528,48,"＋"))quantity=Mathf.Min(100,quantity+1);
        if(Button(215,528,79,urgent?"加急":"普通",urgent))urgent=!urgent;
        if(Button(26,576,268,"追加订单",true,!line.Finished && !line.Failed))
        {
            var added=book.Add(quantity,urgent);
            if(added!=null)
            {
                ticketIndex=book.Tickets.Count-1;partIndex=0;
                feedback=added.Number+" 已录入，请为工件指定机床";
            }
        }

        var ticket=book.Tickets[ticketIndex];
        Label(330,80,370,ticket.Number+"   /   工件与进度     第 "+(partIndex/10+1)+" 页");
        Label(705,80,274,"到达时间   "+Mathf.FloorToInt((float)ticket.Arrival)+" s",true);
        start=partIndex/10*10;
        for(int i=start;i<Mathf.Min(start+10,ticket.Jobs.Count);i++)
        {
            var job=ticket.Jobs[i];
            var target=job.Station?job.Station.name:"未指定";
            var pallet=job.Tray?job.Tray.name:"—";
            if(Button(330,120+(i-start)*42,652,$"{job.Code}     /     {target}     /     {job.State}     /     {pallet}",partIndex==i))
            {partIndex=i;feedback=null;confirm=null;}
            if(notices.Job(job))FactoryGUI.Notice(969,129+(i-start)*42);
        }
        if(Button(330,576,122,"上一页",false,start>0))partIndex=start-10;
        if(Button(462,576,122,"下一页",false,start+10<ticket.Jobs.Count))partIndex=start+10;
        int risk=line.Experiment.Probability;
        if(Button(612,576,202,"每次加工故障 "+(risk==0?"关":risk+"%"),risk!=0,!line.Finished && !line.Failed))
        {
            int percent=risk==0?5:risk==5?15:0;
            feedback=!line.Experiment.Configure(percent)?"档位变更失败":percent==0?"新加工恢复固定时长，关闭随机故障。已有维修继续。":
                $"新加工每次有 {percent}% 概率中断，工时浮动 ±10%，维修 30–90 秒。退盘后手动改派。";
        }
        Label(828,578,150,"种子 "+line.SimulationSeed,true);
        var selected=ticket.Jobs[partIndex];
        Label(1022,80,476,"为 "+selected.Code+" 指定机床");
        int row=0;
        foreach(var m in line.AllStations)
        {
            float y=120+row++*48;
            int area=transfer?transfer.AreaOf(m):0;
            string state=m.Maintenance?"维护":m.HasFault?line.Experiment.Remaining(m)??"故障":m.State==FactoryStationState.Idle?"空闲":
                m.State==FactoryStationState.Processing?"加工中":m.State==FactoryStationState.Ready?"待取盘":"转运中";
            bool available=!line.RouteMode && !m.HasFault && area>0 && !line.Failed && !line.Finished;
            if(Button(1022,y,322,$"{m.name}     /     {area} 号区     /     {state}",selected.Station==m,available && selected.Editable))
            {
                feedback=book.Assign(selected,m)?selected.Code+" 已派至 "+m.name+"，请送至 "+area+" 号工作区":"派工失败，请检查设备及工件状态";
                confirm=null;
            }
            if(Button(1354,y,142,m.Maintenance?"结束维护":m.Unavailable?"恢复机床":confirm==m?"确认停用":"模拟故障",confirm==m,!line.Failed && !line.Finished))
            {
                if(!m.Unavailable && confirm!=m){confirm=m;feedback=line.RouteMode?"停用会中断当前加工，退盘后自动重排":"确认停用将中断未完成的加工，退盘后需手动改派";}
                else
                {
                    if(m.Maintenance)m.SetMaintenance(false);else m.SetUnavailable(!m.Unavailable);
                    confirm=null;
                    feedback=m.name+(m.Unavailable?(line.RouteMode?" 已停用，等待自动重排":" 已停用，请改派未完成工件"):" 已恢复");
                }
            }
            if(m.Unavailable && line.Experiment.Remaining(m)==null)FactoryGUI.Notice(1486,y+8);
        }
        Label(1022,480,476,"批量派工",false,19);
        Label(1022,659,474,"已交接的任务不可改派",true);
        Label(1022,519,476,"仅分配本单尚未指定机床的工件",true);
        if(Button(1022,576,474,"本单未分配件 → "+(selected.Station?selected.Station.name:"请先选机床"),false,
            !line.RouteMode && selected.Station && !selected.Station.HasFault && !line.Finished && !line.Failed))
        {
            int n=ticket.Jobs.Count(j=>!j.Station && book.Assign(j,selected.Station));
            feedback="已将 "+n+" 件分配至 "+selected.Station.name;
        }
        FactoryGUI.Fill(new Rect(26,636,954,1),FactoryGUI.Muted);
        Label(28,659,950,feedback??"选择工件后，在右侧指定机床。加工完成后，请到原工作区手取托盘或用空车接盘。");
        GUI.matrix=old;
    }
}
