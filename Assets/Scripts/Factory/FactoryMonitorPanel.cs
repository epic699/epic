using System;
using UnityEngine;
using Receipt=FactoryCommandChannel.Receipt;

public sealed class FactoryMonitorPanel
{
    int tab,page;
    bool disconnectConfirm;
    public void Focus(int index)
    {
        tab=index;
        page=0;
        failuresOnly=index==2;
        disconnectConfirm=false;
    }
    readonly Color warning=new Color(1,.67f,.43f),divider=new Color(.18f,.24f,.27f);
    Font font;
    bool table;
    Rect Cell(float x,float y,float width,float height)
        =>table?new Rect(7+.72f*x,98+(y-182)*1.15f,width*.72f,height):new Rect(x,y,width,height);
    void Text(float x,float y,float width,string value,int size=17,bool dim=false,Color? color=null)
    {
        var style=FactoryGUI.Text(font,table?Mathf.Min(size,17):size,dim);
        style.clipping=TextClipping.Clip;
        style.wordWrap=false;
        if(color.HasValue)style.normal.textColor=color.Value;
        GUI.Label(Cell(x,y,width,32),value,style);
    }
    bool Button(float x,float y,float width,string title,bool selected=false)
        =>GUI.Button(Cell(x,y,width,36),title,FactoryGUI.Button(font,table?15:17,selected));
    static string Short(string id)=>string.IsNullOrEmpty(id)?"—":id.Substring(id.LastIndexOf('/')+1);
    static string Caption(string name)=>name switch {
        "Resume"=>"继续生产","Pause"=>"暂停生产","StartOrder"=>"启动订单","StepSimulation"=>"单步推进",
        "SetSpeed"=>"调整倍速","SetFaultExercise"=>"报警演练","AddOrder"=>"追加订单","AssignOperation"=>"指定机床",
        "MachineOffline"=>"停用机床","MachineRestored"=>"恢复机床","MachineClamp"=>"机床定位夹紧",
        "MachineUnclamp"=>"机床松夹","Refill"=>"补料","Mount"=>"装夹或放置","PickUp"=>"拾取或卸夹",
        "Release"=>"放下","WarehouseIn"=>"托盘入库","WarehouseOut"=>"托盘出库","SelectInbound"=>"选择入库位",
        "SelectPalletStation"=>"预选机床","CollectPallet"=>"空车接盘","DeliverPallet"=>"送料加工与回盘",
        "LoadCart"=>"出库装车","PushCart"=>"推车","ResolveAlarm"=>"处理报警","RobotFault"=>"机械臂故障",
        "RecoverToSlot"=>"恢复到槽位","SetStepMode"=>"分段执行","NextSegment"=>"执行下一段",
        "OriginalComputer"=>"产线电脑","OverviewPanel"=>"全景控制台","Line"=>"生产线","Warehouse"=>"仓库",
        "Stock"=>"库存","Keyboard:Enter"=>"键盘 Enter","Player:E"=>"交互键 E","Player:Movement"=>"玩家移动",_=>name};
    static string State(FactoryDeviceLink.Machine machine)=>machine.state switch {
        "Idle"=>"空闲","Processing"=>"加工中","Loading"=>"上料","Unloading"=>"下料","Ready"=>"待取盘","Fault"=>"故障",_=>machine.state};
    void Metric(float x,float y,string title,string value,bool alert=false)
    {
        FactoryGUI.Fill(Cell(x,y,356,84),new Color(.108f,.15f,.17f));
        Text(x+16,y+7,330,title,16,true);
        Text(x+16,y+38,330,value,22,false,alert?warning:FactoryGUI.Accent);
    }
    void Pages(int count)
    {
        int last=Math.Max(0,(count-1)/7);
        page=Mathf.Clamp(page,0,last);
        if(Button(1152,588,102,"上一页") && page>0)page--;
        Text(1270,591,102,$"{page+1}  /  {last+1}",17,true);
        if(Button(1390,588,102,"下一页") && page<last)page++;
    }

    public void Draw(FactoryProductionLine line,Font face,float bottom,string source)
    {
        var link=line.DeviceLink;
        var audit=line.Inspection;
        if(!link || !audit)return;
        font=face;
        var previous=GUI.matrix;
        FactoryGUI.Columns(bottom,1110);
        Text(28,17,250,"产线监测",25);
        string[] tabs={"现场总览","偏差处置","命令回读","人工与转运"};
        for(int i=0;i<tabs.Length;i++)
            if(Button(252+156*i,17,146,tabs[i],tab==i)){tab=i;page=0;}
        if(audit.Count>0)FactoryGUI.Notice(546,23);
        if(line.Commands.Failures.Count>0)FactoryGUI.Notice(702,23);
        if(!link.Ready && !line.Failed)FactoryGUI.Notice(1485,44);
        Text(1140,24,360,"设备通道   "+link.Status,18,false,link.Ready && !line.Failed?FactoryGUI.Accent:warning);
        if(!line.Failed)
        {
            if(link.Ready && Button(1140,647,356,disconnectConfirm?"确认中断设备通信":"模拟通信中断",disconnectConfirm))
            {
                if(disconnectConfirm)link.Disconnect();
                disconnectConfirm=!disconnectConfirm;
            }
            else if(!link.Ready && Button(1140,647,356,"恢复通信并全量同步",true))
            {
                disconnectConfirm=false;
                link.Reconnect();
            }
        }
        var data=link.Latest;
        bool healthy=!line.Failed && link.Ready;
        var commands=line.Commands;
        Metric(1140,88,"巡检心跳",line.Failed?"已停线":$"正常   ·   全量 {audit.FullScans} 次",line.Failed);
        Metric(1140,209,"现场偏差    /    自动恢复",$"{audit.Count} 项    /    {audit.Corrected} 次",audit.Count>0);
        Metric(1140,330,"待回读    /    失败待确认",$"{commands.PendingCount} 条    /    {commands.Failures.Count} 条",commands.Failures.Count>0);
        Metric(1140,451,"在制    /    已领取    /    在库",!healthy || data==null?"暂停采信":$"{data.inProgress} 件    /    {data.delivered} 件    /    {data.stored} 盘");
        Text(1140,577,356,"同步次数   "+link.SyncCount,17,true);
        FactoryGUI.Fill(new Rect(28,76,1046,1),divider);
        table=true;
        if(tab==0)
        {
            if(healthy && data!=null)Overview(data);
            else Text(36,242,1450,"现场数据不可用。请先恢复通信并完成全量同步。",21,false,warning);
        }
        else if(tab==1)Issues(line);
        else if(tab==2)History(commands,source);
        else Activity(line.Handling);
        table=false;
        FactoryGUI.Fill(new Rect(28,629,1046,1),divider);
        string footer=line.Failed?line.Task:!link.Ready?link.Reason+"，禁止下发新指令":disconnectConfirm?"再次点击确认中断。中断会冻结生产，恢复时先复核现场。":
            data==null?"正在采集设备状态":$"仿真时间  {line.Simulation.Now:F1} s      关键状态  {data.criticalAt:F1} s      库位与成品  {data.ordinaryAt:F1} s      重连同步  {link.SyncCount} 次";
        Text(30,657,1044,footer,17,!disconnectConfirm,healthy?null:warning);
        GUI.matrix=previous;
    }

    void Overview(FactoryDeviceLink.Sample data)
    {
        Text(36,186,185,"加工设备",19);
        Text(222,186,145,"当前状态",16,true);
        Text(415,186,178,"支持工序",16,true);
        Text(608,186,298,"当前托盘",16,true);
        Text(946,186,164,"夹紧回读",16,true);
        Text(1125,186,300,"本工序进度",16,true);
        int row=0;
        foreach(var m in data.machines)
        {
            float y=233+row++*48;
            FactoryGUI.Fill(Cell(32,y-5,1462,1),divider);
            Text(36,y,180,m.code,19);
            Text(222,y,164,State(m),18,false,m.available?FactoryGUI.Accent:m.state=="故障"?warning:null);
            Text(415,y,177,m.operations);
            Text(608,y,310,Short(m.pallet));
            Text(946,y,166,m.clamped?"已夹紧":"未夹紧");
            FactoryGUI.Fill(Cell(1125,y+13,247,7),divider);
            FactoryGUI.Fill(Cell(1125,y+13,247*Mathf.Clamp01(m.progress),7),FactoryGUI.Accent);
            Text(1394,y,96,m.progress.ToString("P0"));
        }
        Text(36,582,1450,"仓库",18);
        for(int i=0;i<data.rack.Length && i<12;i++)
        {
            bool used=data.rack[i]!="";
            Text(155+i*111,582,106,(i+1).ToString("D2")+(used?" 有盘":" 空"),16,!used,used?FactoryGUI.Accent:null);
        }
    }

    void Issues(FactoryProductionLine line)
    {
        var audit=line.Inspection;
        var issues=audit.Findings;
        Text(36,190,860,"待人工处置   "+issues.Length+" 项     ·     修正现场后复核，挂起工单按复核结果解除",18);
        if(Button(1252,184,240,"立即复核全部槽位"))audit.ScanNow();
        Pages(issues.Length);
        if(issues.Length==0)Text(36,256,1400,"当前没有待处置的现场偏差。",20,false,FactoryGUI.Accent);
        for(int i=page*7;i<Math.Min(issues.Length,page*7+7);i++)
        {
            var item=issues[i];
            float y=240+(i%7)*48;
            Text(36,y,94,item.kind,18,false,warning);
            Text(139,y,216,Short(item.slot));
            Text(366,y,160,item.job??"—");
            Text(537,y,282,Short(item.item));
            Text(836,y,435,$"{item.metres:F3} m   /   {item.degrees:F1}°    ·    {line.Simulation.Now-item.since:F1} s",16,true);
            if(Button(1300,y-2,186,"定位到工位"))audit.Locate(i);
        }
        Text(36,592,1040,"超出复位范围时，请先排除占位冲突或还原托盘位置。需要改派时请打开订单管理。",16,true);
    }

    bool failuresOnly;
    void History(FactoryCommandChannel commands,string source)
    {
        if(Button(32,182,236,failuresOnly?"显示全部命令":"只看未确认失败",failuresOnly)){failuresOnly=!failuresOnly;page=0;}
        Text(296,186,1150,$"成功 {commands.CompletedCount}     拒绝 {commands.RejectedCount}     失败 {commands.FailedCount}     ·     确认只表示已读，执行结果不变",17,true);
        var rows=failuresOnly?commands.Failures:commands.Recent;
        Pages(rows.Count);
        if(rows.Count==0)Text(36,255,1300,"暂无记录",18,true);
        for(int i=page*7;i<Math.Min(rows.Count,page*7+7);i++)
        {
            Receipt row=rows[i];
            float y=238+(i%7)*48;
            Text(34,y,95,"#"+row.Number,17,true);
            Text(133,y,133,$"{row.SentAt:F1} s",16,true);
            Text(271,y,232,Caption(row.Command));
            Text(505,y,255,Caption(Short(row.Subject)));
            Text(767,y,106,row.Status,17,false,row.Succeeded?FactoryGUI.Accent:warning);
            Text(878,y,469,row.Reason??Caption(row.Source),16,true);
            if(row.Accepted && row.Finished && !row.Succeeded && !row.Acknowledged)
            {
                if(Button(1356,y-2,134,"确认已读")){commands.Acknowledge(row,source);break;}
                FactoryGUI.Notice(1074,98+(y+5-182)*1.15f);
            }
        }
    }

    void Activity(FactoryHandlingMetrics m)
    {
        Text(32,192,1100,"人工装夹台     ·     累计仿真时间",19);
        Metric(28,236,"装夹",m.clamps+" 次");
        Metric(398,236,"卸夹",m.unclamps+" 次");
        Metric(768,236,"操作时长",$"{m.benchSeconds:F1} s");
        Metric(1138,236,"到台后等待",$"{m.benchWait:F1} s");
        Text(32,350,1100,"推车转运     ·     "+m.trips+" 趟     跨区 "+m.crossArea+" 趟     成品回库 "+m.returned+" 趟",19);
        Metric(28,397,"对接",$"{m.dockSeconds:F1} s");
        Metric(398,397,"推滑装卸",$"{m.slideSeconds:F1} s");
        Metric(768,397,"推行",$"{m.pushSeconds:F1} s");
        Metric(1138,397,"载盘等待",$"{m.cartWait:F1} s");
        Text(32,526,1430,"上次转运    "+(m.lastRoute==""?"暂无已完成转运":m.lastRoute),18);
        Text(32,582,1410,"装夹统计来自人工操作。载盘等待从装车完成计至目的地对接前，扣除推行时间。",16,true);
    }
}
