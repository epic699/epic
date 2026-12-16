using UnityEngine;
using UnityEngine.InputSystem;
public class DirectFactoryControls : MonoBehaviour
{
    public FactoryProductionLine line;
    static DirectFactoryControls active;
    static readonly Rect alarmRect=new Rect(24,146,760,330);
    Font font;
    readonly FactoryOrderPanel orders=new FactoryOrderPanel();
    readonly FactoryWarehousePanel inventory=new FactoryWarehousePanel();
    readonly FactoryMonitorPanel monitor=new FactoryMonitorPanel();
    readonly FactoryConsoleNotices notices=new FactoryConsoleNotices();
    FactoryPalletTransfer transfer;
    float nextNoticeScan;
    public int NoticeCount=>notices.Count;
    readonly FactorySchedulePanel schedule=new FactorySchedulePanel();
    FactoryLayoutView cameraViews;
    public static bool ConsoleVisible=>active && active.isActiveAndEnabled &&
        (!active.walker || !active.walker.IsFirstPerson || active.walker.InteractionOpen);
    public static bool PageVisible=>ConsoleVisible && (active.showMonitor ||
        (!active.line.faults.AnyActive && (active.showSchedule || active.showOrders || active.showWarehouse)));
    bool showSchedule;
    bool showMonitor;
    public static bool MonitorVisible=>active && active.showMonitor &&
        (!active.walker || !active.walker.IsFirstPerson || active.walker.InteractionOpen);
    public void ShowMonitor(bool visible){showMonitor=visible;showSchedule=showOrders=showWarehouse=false;}
    FactoryWarehouseTransfer warehouse;
    bool showOrders,showWarehouse;
    public void ShowOrders(bool visible){showOrders=visible;showSchedule=showMonitor=showWarehouse=false;}
    internal static void DismissPage(){if(active)active.ShowMonitor(false);}
    void Start()
    {
        cameraViews=FindAnyObjectByType<FactoryLayoutView>(FindObjectsInactive.Include);
        warehouse=FindAnyObjectByType<FactoryWarehouseTransfer>();
        transfer=FindAnyObjectByType<FactoryPalletTransfer>();
    }
    string Source=>walker && walker.IsFirstPerson?walker.GetComponent<FactoryPlayerInteraction>().CommandSource:"OverviewPanel";
    FirstPersonWalker walker;
    float lastRobotClick=-10;
    RobotGrabController pendingArm;
    static readonly float[] speeds={.5f,1f,1.5f,2f,3f};
    static readonly string[] speedNames={"0.5×","1×","1.5×","2×","3×"};
    void Awake(){active=this;walker=FindFirstObjectByType<FirstPersonWalker>();font=Font.CreateDynamicFontFromOSFont("Microsoft YaHei",21);var panel=GetComponent<FactoryMachinePanel>();if(!panel)panel=gameObject.AddComponent<FactoryMachinePanel>();panel.line=line;}
    void Update()
    {
        bool visible=!walker || !walker.IsFirstPerson || walker.InteractionOpen;
        if(line && line.Dispatch!=null)
        {
            bool reading=visible && showOrders && line.ControlError==null && !line.faults.AnyActive;
            var tickets=line.Dispatch.Tickets;
            notices.Observe(reading && orders.TicketIndex<tickets.Count?tickets[orders.TicketIndex]:null,Time.unscaledTime);
            if(Time.unscaledTime>=nextNoticeScan)
            {
                notices.Refresh(line,warehouse,transfer);
                nextNoticeScan=Time.unscaledTime+(visible?.16f:.5f);
            }
        }
        if(walker && walker.IsFirstPerson){pendingArm=null;return;}
        if(pendingArm && Time.unscaledTime-lastRobotClick>.38f)
        {
            if(!line.UsesPalletOrder && pendingArm==line.mover.robot && !pendingArm.IsDamaged && !line.Running && !line.Finished)
                line.StartOrder("RobotClick");
            pendingArm=null;
        }
        var k=Keyboard.current;if(k!=null && k.pKey.wasPressedThisFrame)line.SetPaused(!line.Paused,"Keyboard:P");
        if(k!=null && k.nKey.wasPressedThisFrame && line.Paused)line.StepSimulation("Keyboard:N");
    }
    public void RobotClick(Vector2 position)
    {
        if(Camera.main)RobotRay(Camera.main.ScreenPointToRay(position));
    }
    public void RobotRay(Ray ray)
    {
        RobotGrabController robot=null;
        float nearest=float.PositiveInfinity;
        foreach(var arm in line.Arms)
        {
            if(!arm)continue;
            float distance=arm.PickingDistance(ray);
            if(distance<nearest){nearest=distance;robot=arm;}
        }
        if(line.Arms.Length==0 && line.mover.robot.PickingDistance(ray)<nearest)robot=line.mover.robot;
        if(!robot || (robot!=line.mover.robot && System.Array.IndexOf(line.Arms,robot)<0))
        {pendingArm=null;return;}
        if(robot==pendingArm && Time.unscaledTime-lastRobotClick<=.38f)
        {
            pendingArm=null;
            line.ToggleArmFault(robot,"RobotDoubleClick");
        }
        else{lastRobotClick=Time.unscaledTime;pendingArm=robot;}
    }
    void OpenNotice(FactoryConsoleNotices.Entry entry)
    {
        if(entry.page==FactoryConsoleNotices.Page.Monitor)
        {
            ShowMonitor(true);
            monitor.Focus(entry.index);
        }
        else if(line.ControlError==null && !line.faults.AnyActive)
        {
            if(entry.page==FactoryConsoleNotices.Page.Orders)
            {
                ShowOrders(true);
                orders.Focus(entry);
            }
            else
            {
                showWarehouse=true;
                showSchedule=showOrders=showMonitor=false;
                inventory.Focus(entry.index);
            }
        }
    }
    void DrawNotices()
    {
        if(notices.Count==0){GUI.Label(new Rect(1746,46,130,32),"暂无待办",FactoryGUI.Text(font,17,true));return;}
        bool many=notices.Count>1;
        var entry=notices.Current;
        if(GUI.Button(new Rect(1430,39,many?350:444,44),"待办 "+notices.Count+"    ·    "+entry.title+"    查看",FactoryGUI.Button(font,17)))
            OpenNotice(entry);
        FactoryGUI.Notice(1438,43,13);
        if(many && GUI.Button(new Rect(1790,39,84,44),"下一条",FactoryGUI.Button(font,16)))notices.Next();
    }
    void OverviewGuide(FactoryRouteDemo demo)
    {
        if(PageVisible || line.faults.AnyActive || line.Dispatch==null || line.ControlError!=null)return;
        FactoryDispatch.Job focus=null;
        foreach(var ticket in line.Dispatch.Tickets)
        foreach(var job in ticket.Jobs)
            if(!job.Delivered && job.Material && (focus==null || job.Finished && !focus.Finished ||
                job.Committed && !focus.Committed && !focus.Finished))focus=job;
        focus??=line.Dispatch.Next;
        bool activeOrder=line.Running && focus!=null;
        FactoryGUI.Panel(new Rect(24,120,711,activeOrder?183:155));
        string title=line.Failed?"生产已停止":line.Finished?"本轮已交付":line.Paused?"已暂停":
            activeOrder?focus.DisplayName+"    /    "+focus.State:"柔性生产线    /    把原料加工成成品，送上交付架";
        GUI.Label(new Rect(44,135,679,32),title,FactoryGUI.Text(font,21));
        string goal=line.Failed?"看「产线监测」查原因，导出记录后可重新开始。":
            line.Finished?"查看下方交付数，点「导出运行记录」保存本轮。":
            line.Paused?"点「继续」让运输和加工恢复。":
            line.Target==0?"暂无订单。请在「订单派工」点「追加订单」。":
            !line.Running?(line.Dispatch.ActiveRule!=null?"已选固定规则 "+line.Dispatch.ActiveRule.name+"。要自动选规则，请到「调度管理」点「自动复评并执行」。":"初次体验建议点「启动全线自动」，看托盘流转。手动订单由你搬运。"):
            line.RouteMode?(demo && demo.Busy?"自动运行中 · 选「订单派工」追踪任意一件，交付以上架为准。":"查看底栏运行状态。"):
            "按 F 回到现场跟随引导。手动入库后到「仓储管理」选有货库位出库。";
        GUI.Label(new Rect(44,176,678,32),goal,FactoryGUI.Text(font,17));
        if(activeOrder)FactoryOrderPanel.DrawProgress(line,focus,font,44,211);
        int y=activeOrder?245:213;
        GUI.Label(new Rect(44,y,679,26),"调度管理 · 规则复评与回放     /     订单派工 · 插单与故障     /     底栏 · 导出记录",FactoryGUI.Text(font,16,true));
        GUI.Label(new Rect(44,y+25,676,26),"F 切换全景与现场    ·    Esc 关闭管理页    ·    成品上架后交付数增加",FactoryGUI.Text(font,16,true));
    }
    void OnGUI()
    {
        if(walker && walker.IsFirstPerson && !walker.InteractionOpen)return;
        var previous=GUI.matrix;float scale=Screen.width/1920f;float bottom=Screen.height/scale-116;
        GUI.matrix=Matrix4x4.Scale(new Vector3(scale,scale,1));
        FactoryGUI.Panel(new Rect(24,22,1872,78));
        bool monitoring=line.DeviceLink && line.Inspection;
        bool available=line.Dispatch!=null && !line.faults.AnyActive;
        string title=line.Failed?"监测 · 停线":line.ControlError!=null?"监测 · 通信中断":"产线监测";
        GUI.enabled=monitoring;
        if(GUI.Button(new Rect(42,35,190,52),title,FactoryGUI.Button(font,20,showMonitor)))ShowMonitor(!showMonitor);
        GUI.enabled=available && line.ControlError==null;
        if(GUI.Button(new Rect(244,35,190,52),"调度管理",FactoryGUI.Button(font,20,showSchedule)))
        {
            showSchedule=!showSchedule;
            showOrders=showWarehouse=showMonitor=false;
            if(showSchedule)schedule.Refresh(line);
        }
        GUI.enabled=available && warehouse && line.ControlError==null;
        if(GUI.Button(new Rect(446,35,190,52),"仓储管理",FactoryGUI.Button(font,20,showWarehouse)))
        {
            showWarehouse=!showWarehouse;
            showSchedule=showOrders=showMonitor=false;
        }
        GUI.enabled=available && line.ControlError==null;
        if(GUI.Button(new Rect(648,35,190,52),"订单派工",FactoryGUI.Button(font,20,showOrders)))ShowOrders(!showOrders);
        GUI.enabled=true;
        var demo=line.GetComponent<FactoryRouteDemo>();
        FactoryGUI.Fill(new Rect(863,39,1,44),FactoryGUI.Muted);
        if(demo && !demo.Enabled && !line.Finished && !line.Failed)
        {
            GUI.enabled=line.ControlError==null && line.Target>0;
            if(GUI.Button(new Rect(879,33,202,42),line.Running?"切换全线自动":"启动全线自动",FactoryGUI.Button(font,18,!line.Running)))
            {
                demo.StartDemo();
                if(demo.Busy)ShowMonitor(false);
            }
            if(!line.Running)
            {
                GUI.enabled=line.ControlError==null && line.Target>0;
                if(GUI.Button(new Rect(1094,33,202,42),"启动手动订单",FactoryGUI.Button(font,18)) && line.StartOrder(Source))
                {
                    DismissPage();
                    if(walker && !walker.IsFirstPerson)walker.SetFirstPerson(true);
                }
            }
            GUI.enabled=true;
            GUI.Label(new Rect(879,75,208,22),line.Running?"切换受阻时看底栏":"系统运输、加工、上架",FactoryGUI.Text(font,14,true));
            GUI.Label(new Rect(1094,75,238,22),line.Running?"":"自己装夹、搬运和派工",FactoryGUI.Text(font,14,true));
        }
        else if(demo && demo.Enabled)
        {
            if(demo.Busy)
            {
                if(GUI.Button(new Rect(879,26,164,30),"送料延迟 +20秒",FactoryGUI.Button(font,15)))demo.Delay();
                bool weak=demo.load.excitation<1;
                if(GUI.Button(new Rect(879,61,164,30),weak?"恢复励磁":"弱磁测试 50%",FactoryGUI.Button(font,15,weak)))
                    demo.load.excitation=weak?1f:.5f;
            }
            GUI.Label(new Rect(1054,28,365,30),FactoryDispatch.ExplainCodes(demo.Status),FactoryGUI.Text(font,16));
            GUI.Label(new Rect(1054,58,360,26),demo.Telemetry,FactoryGUI.Text(font,15,true));
        }
        else if(walker && walker.IsFirstPerson)
            GUI.Label(new Rect(905,45,480,36),"设备终端    /    E 或 Esc 返回现场",FactoryGUI.Text(font,19,true));
        else if(cameraViews && (!demo || (!demo.Enabled && (line.Running||line.Finished))))cameraViews.DrawViews(font);
        DrawNotices();
        OverviewGuide(demo);
        if(notices.HasMonitor || (monitoring && line.Inspection.Count>0))FactoryGUI.Notice(222,39);
        if(notices.HasWarehouse)FactoryGUI.Notice(626,39);
        if(notices.HasOrders)FactoryGUI.Notice(826,39);
        if(showMonitor && monitoring)monitor.Draw(line,font,bottom,Source);
        else if(line.faults.AnyActive)DrawAlarm();
        else if(available && line.ControlError==null)
        {
            if(showSchedule)schedule.Draw(line,font,bottom);
            else if(showOrders)orders.Draw(line,font,bottom,notices,Source);
            else if(showWarehouse && warehouse)inventory.Draw(warehouse,line,font,bottom,Source,notices);
        }
        if(PageVisible && GUI.Button(new Rect(1758,104,118,38),"关闭 · Esc",FactoryGUI.Button(font,16)))
        {
            if(walker && walker.InteractionOpen)walker.GetComponent<FactoryPlayerInteraction>()?.Close();
            else DismissPage();
        }
        FactoryGUI.Panel(new Rect(24,bottom,1872,94));
        string state=line.Failed?"安全停止":line.ControlError!=null?"通信中断":line.Finished?"订单完成":line.Paused?"已暂停":line.Running?"运行中":"待机";
        FactoryGUI.Fill(new Rect(46,bottom+22,8,8),line.Failed?new Color(.94f,.53f,.38f):FactoryGUI.Accent);
        string mode=line.RouteMode?"全线自动":line.IsPalletOrder?"手动订单":"生产订单";
        GUI.Label(new Rect(66,bottom+10,239,32),mode+"  ·  "+state,FactoryGUI.Text(font,20));
        GUI.Label(new Rect(312,bottom+12,172,30),$"投料  {line.CreatedCount} / {line.Target}",FactoryGUI.Text(font,18));
        int output=line.IsPalletOrder?line.Products.Records.Count:line.DeliveredCount;
        float progress=Mathf.Clamp01((float)output/Mathf.Max(1,line.Target));
        FactoryGUI.Fill(new Rect(491,bottom+40,145,2),new Color(.22f,.27f,.29f));
        FactoryGUI.Fill(new Rect(491,bottom+40,145*progress,2),FactoryGUI.Accent);
        GUI.Label(new Rect(492,bottom+12,174,30),(line.UsesPalletOrder?"交付  ":"入库  ")+output+" / "+line.Target,FactoryGUI.Text(font,18));
        GUI.Label(new Rect(676,bottom+12,116,30),$"{Mathf.FloorToInt(line.Elapsed/60):D2}:{Mathf.FloorToInt(line.Elapsed)%60:D2}",FactoryGUI.Text(font,18));
        GUI.enabled=!line.Running && !line.Finished && line.ControlError==null;
        var toggle=new GUIStyle(GUI.skin.toggle){font=font,fontSize=16,normal={textColor=FactoryGUI.Muted},onNormal={textColor=FactoryGUI.Accent}};
        bool exercise=GUI.Toggle(new Rect(800,bottom+14,116,29),line.faultsEnabled,"报警演练",toggle);
        if(exercise!=line.faultsEnabled)line.SetFaultExercise(exercise,Source);
        GUI.enabled=true;
        bool hasReply=!string.IsNullOrEmpty(line.LastCommandMessage) && Time.unscaledTime-line.LastCommandAt<6;
        var feedback=FactoryGUI.Text(font,17,true);feedback.wordWrap=true;
        if((hasReply && !line.LastCommandAccepted) || line.HasLogError)feedback.normal.textColor=new Color(.94f,.53f,.38f);
        string message=hasReply?line.LastCommandMessage:line.Failed?line.Task:line.mover.robot.IsDamaged?"机械臂故障 · 请复位后继续":line.Task;
        if(!hasReply && demo && !line.Running && !line.Finished && !line.Failed)
            message="在顶栏选择生产模式。订单可在「订单派工」里录入或管理。";
        if(demo && !line.Finished && !line.Failed && !demo.Enabled && !(hasReply && line.LastCommandMessage.StartsWith("已导出")) && demo.Status!="联动演示待启动")message=demo.Status;
        if(demo && demo.Busy && !line.Failed && !(hasReply && (!line.LastCommandAccepted || line.LastCommandMessage.StartsWith("已导出"))))
            message=$"{(demo.Adaptive?"自动复评 "+demo.ReviewCount+" 次":"固定规则")} · {line.Dispatch.ActiveRule?.name}   已完成 {demo.Operations} 道工序   已上架 {line.PlacedOutput}/{line.Target}";
        var damaged=line.DamagedArm;
        if(damaged && !line.Failed)
        {
            message=line.ArmName(damaged)+"已损坏 · 再次双击红色机械臂修复";
            feedback.normal.textColor=new Color(1f,.42f,.32f);
        }
        if(line.HasLogError)message="记录未保存，请修复后重试导出。 "+message;
        if(line.ControlError!=null)message=line.Failed?line.Task:"设备通信中断，已冻结生产。请在左上角「产线监测」恢复通信并全量同步。";
        GUI.Label(new Rect(44,bottom+46,damaged?718:880,44),FactoryDispatch.ExplainCodes(message),feedback);
        if(GUI.Button(new Rect(950,bottom+24,150,46),"导出运行记录",FactoryGUI.Button(font,17)))line.ExportRun(Source);
        GUI.enabled=line.ControlError==null;
        if(damaged && GUI.Button(new Rect(773,bottom+49,145,34),"复位机械臂",FactoryGUI.Button(font,17)))line.ToggleArmFault(damaged,Source);
        if(!line.Running && !line.Finished && !line.Paused)
        {
            if(!demo && GUI.Button(new Rect(1112,bottom+24,137,46),"启动订单",FactoryGUI.Button(font,18,true)))line.StartOrder(Source);
        }
        else
        {
            GUI.enabled=line.CanPauseSimulation;
            if(GUI.Button(new Rect(1112,bottom+24,137,46),line.Paused?"继续":"暂停",FactoryGUI.Button(font,18)))line.SetPaused(!line.Paused,Source);
        }
        GUI.enabled=true;
        if(GUI.Button(new Rect(1261,bottom+24,122,46),"重新开始",FactoryGUI.Button(font,17)))line.Restart(Source);
        GUI.enabled=line.ControlError==null;
        GUI.Label(new Rect(1414,bottom+33,65,31),"倍速",FactoryGUI.Text(font,18,true));
        for(int i=0;i<speeds.Length;i++)
            if(GUI.Button(new Rect(1478+i*80,bottom+24,73,46),speedNames[i],FactoryGUI.Button(font,17,Mathf.Approximately(WorkflowTiming.PlaybackSpeed,speeds[i]))))line.SetSpeed(speeds[i],Source);
        GUI.enabled=true;
        GUI.matrix=previous;
    }
    public static bool PointerOverAlarm(Vector2 screen)
    {
        if(!ConsoleVisible)return false;
        float scale=Screen.width/1920f;
        var point=new Vector2(screen.x/scale,(Screen.height-screen.y)/scale);
        return new Rect(24,22,1872,78).Contains(point) || (!PageVisible && new Rect(24,120,711,183).Contains(point)) ||
            (PageVisible && FactoryGUI.Workspace(Screen.height/scale-116).Contains(point)) ||
            (active.line.faults.AnyActive && alarmRect.Contains(point));
    }
    void DrawAlarm()
    {
        var alarm=line.faults.alarms.Find(a=>a.active);if(alarm==null)return;
        FactoryGUI.Panel(alarmRect);
        float x=alarmRect.x+20,y=alarmRect.y;
        GUI.Label(new Rect(x,y+12,720,30),"报警处置  /  "+alarm.Title+(alarm.station>=0?" / CNC "+(alarm.station+1).ToString("D2"):""),FactoryGUI.Text(font,20));
        var text=FactoryGUI.Text(font,17,true);text.wordWrap=true;
        GUI.Label(new Rect(x,y+48,720,50),alarm.Symptom,text);
        var options=alarm.Options;
        for(int i=0;i<options.Length;i++)
            if(GUI.Button(new Rect(x,y+105+i*46,720,38),options[i],FactoryGUI.Button(font,17)))line.ResolveAlarm(alarm,i,Source);
        GUI.Label(new Rect(x,y+250,720,68),string.IsNullOrEmpty(alarm.feedback)?"仿真处置确认：请选择措施。确认后仍须通过门与夹爪到位检查。":alarm.feedback,text);
    }
    void OnDestroy(){if(active==this)active=null;if(font)Destroy(font);}
}
