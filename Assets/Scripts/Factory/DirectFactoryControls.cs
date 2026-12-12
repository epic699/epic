using UnityEngine;
using UnityEngine.InputSystem;
public class DirectFactoryControls : MonoBehaviour
{
    public FactoryProductionLine line;
    static DirectFactoryControls active;
    static readonly Rect alarmRect=new Rect(24,146,760,330);
    Font font;
    readonly FactoryOrderPanel orders=new FactoryOrderPanel();
    bool showOrders;
    public void ShowOrders(bool visible)=>showOrders=visible;
    string Source=>walker && walker.IsFirstPerson?walker.GetComponent<FactoryPlayerInteraction>().CommandSource:"OverviewPanel";
    FirstPersonWalker walker;
    float lastRobotClick=-10;
    bool clickPending;
    static readonly float[] speeds={.5f,1f,1.5f,2f,3f};
    static readonly string[] speedNames={"0.5×","1×","1.5×","2×","3×"};
    void Awake(){active=this;walker=FindFirstObjectByType<FirstPersonWalker>();font=Font.CreateDynamicFontFromOSFont("Microsoft YaHei",21);var panel=GetComponent<FactoryMachinePanel>();if(!panel)panel=gameObject.AddComponent<FactoryMachinePanel>();panel.line=line;}
    void Update()
    {
        if(walker && walker.IsFirstPerson){clickPending=false;return;}
        if(clickPending && Time.unscaledTime-lastRobotClick>.32f){clickPending=false;line.StartOrder("RobotClick");}
        var k=Keyboard.current;if(k!=null && k.pKey.wasPressedThisFrame)line.SetPaused(!line.Paused,"Keyboard:P");
        if(k!=null && k.nKey.wasPressedThisFrame && line.Paused)line.StepSimulation("Keyboard:N");
    }
    public void RobotClick(Vector2 position)
    {
        if(!Camera.main || !Physics.Raycast(Camera.main.ScreenPointToRay(position),out var hit) || !hit.transform.IsChildOf(line.mover.robot.transform))return;
        if(Time.unscaledTime-lastRobotClick<.32f){clickPending=false;lastRobotClick=-10;line.ToggleRobotFault("RobotDoubleClick");}
        else{lastRobotClick=Time.unscaledTime;clickPending=true;}
    }
    void OnGUI()
    {
        if(walker && walker.IsFirstPerson && !walker.InteractionOpen)return;
        var previous=GUI.matrix;float scale=Screen.width/1920f;float bottom=Screen.height/scale-136;
        GUI.matrix=Matrix4x4.Scale(new Vector3(scale,scale,1));
        DrawAlarm();
        if(line.Dispatch!=null && !line.faults.AnyActive)
        {
            if(GUI.Button(new Rect(1370,36,218,44),showOrders?"收起订单管理":"订单管理  /  手动派工",FactoryGUI.Button(font,18,true)))showOrders=!showOrders;
            if(showOrders)orders.Draw(line,font,bottom);
        }
        FactoryGUI.Panel(new Rect(24,bottom,1872,112));
        string state=line.Failed?"安全停止":line.Finished?"订单完成":line.Paused?"已暂停":line.Running?"运行中":"待机";
        FactoryGUI.Fill(new Rect(44,bottom+21,6,6),line.Failed?new Color(.94f,.53f,.38f):FactoryGUI.Accent);
        GUI.Label(new Rect(62,bottom+10,310,30),"生产订单   /   "+state,FactoryGUI.Text(font,20));
        GUI.Label(new Rect(430,bottom+11,190,28),"投料  "+line.CreatedCount.ToString("D2")+" / "+line.Target,FactoryGUI.Text(font,19));
        GUI.Label(new Rect(650,bottom+11,190,28),(line.UsesPalletOrder?"领取  ":"入库  ")+line.DeliveredCount.ToString("D2")+" / "+line.Target,FactoryGUI.Text(font,19));
        GUI.Label(new Rect(875,bottom+12,260,26),"运行  "+Mathf.FloorToInt(line.Elapsed/60).ToString("D2")+":"+(Mathf.FloorToInt(line.Elapsed)%60).ToString("D2"),FactoryGUI.Text(font,17,true));
        if(GUI.Button(new Rect(1200,bottom+9,130,30),"导出运行记录",FactoryGUI.Button(font,16)))line.ExportRun(Source);
        GUI.enabled=!line.Running && !line.Finished && !line.Failed;
        var toggle=new GUIStyle(GUI.skin.toggle){font=font,fontSize=15,normal={textColor=FactoryGUI.Muted},onNormal={textColor=FactoryGUI.Accent},hover={textColor=Color.white},onHover={textColor=Color.white}};
        bool exercise=GUI.Toggle(new Rect(1340,bottom+11,96,26),line.faultsEnabled,"报警演练",toggle);
        if(exercise!=line.faultsEnabled)line.SetFaultExercise(exercise,Source);
        GUI.enabled=true;
        GUI.Label(new Rect(1440,bottom+11,110,26),Mathf.RoundToInt(100f*line.DeliveredCount/line.Target)+"% 完成",FactoryGUI.Text(font,17,true));
        FactoryGUI.Fill(new Rect(1560,bottom+23,310,3),new Color(.22f,.27f,.29f));
        FactoryGUI.Fill(new Rect(1560,bottom+23,310*Mathf.Clamp01(line.DeliveredCount/(float)line.Target),3),FactoryGUI.Accent);
        FactoryGUI.Fill(new Rect(44,bottom+48,1832,1),new Color(.19f,.23f,.25f));
        bool hasReply=!string.IsNullOrEmpty(line.LastCommandMessage) && Time.unscaledTime-line.LastCommandAt<6;
        var feedback=FactoryGUI.Text(font,17,true);feedback.wordWrap=true;
        if((hasReply && !line.LastCommandAccepted) || line.HasLogError)feedback.normal.textColor=new Color(.94f,.53f,.38f);
        string message=hasReply?line.LastCommandMessage:line.Failed?line.Task:line.mover.robot.IsDamaged?"机械臂故障 · 请复位后继续":line.Task;
        if(line.HasLogError)message="记录未保存，请修复后重试导出。 "+message;
        GUI.Label(new Rect(44,bottom+60,line.mover.robot.IsDamaged?710:900,44),message,feedback);
        if(line.mover.robot.IsDamaged)
        {
            GUI.enabled=!line.Failed;
            if(GUI.Button(new Rect(770,bottom+65,190,32),"复位机械臂",FactoryGUI.Button(font,17)))line.ToggleRobotFault(Source);
        }
        GUI.enabled=!line.Running && !line.Finished && !line.Failed;
        if(GUI.Button(new Rect(980,bottom+65,130,32),line.Running?"运行中":"启动订单",FactoryGUI.Button(font,18,true)))line.StartOrder(Source);
        GUI.enabled=line.CanPauseSimulation;
        if(GUI.Button(new Rect(1120,bottom+65,110,32),line.Paused?"继续":"暂停",FactoryGUI.Button(font,18)))line.SetPaused(!line.Paused,Source);
        GUI.enabled=true;
        if(GUI.Button(new Rect(1240,bottom+65,110,32),"重新开始",FactoryGUI.Button(font,17)))line.Restart(Source);
        GUI.Label(new Rect(1390,bottom+69,64,24),"倍速",FactoryGUI.Text(font,16,true));
        for(int i=0;i<speeds.Length;i++)
            if(GUI.Button(new Rect(1460+i*84,bottom+65,76,32),speedNames[i],FactoryGUI.Button(font,17,Mathf.Approximately(WorkflowTiming.PlaybackSpeed,speeds[i]))))line.SetSpeed(speeds[i],Source);
        GUI.matrix=previous;
    }
    public static bool PointerOverAlarm(Vector2 screen)
    {
        if(!active || (active.walker && active.walker.IsFirstPerson && !active.walker.InteractionOpen))return false;
        float scale=Screen.width/1920f;
        var point=new Vector2(screen.x/scale,(Screen.height-screen.y)/scale);
        if(active.line.faults.AnyActive)return alarmRect.Contains(point);
        return active.line.Dispatch!=null && (new Rect(1370,36,218,44).Contains(point)
            || (active.showOrders && new Rect(42,108,1532,726).Contains(point)));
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
