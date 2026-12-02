using UnityEngine;
using UnityEngine.InputSystem;
public class DirectFactoryControls : MonoBehaviour
{
    public FactoryProductionLine line;
    Font font;
    FirstPersonWalker walker;
    float lastRobotClick=-10;
    bool clickPending;
    static readonly float[] speeds={.5f,1f,1.5f,2f,3f};
    static readonly string[] speedNames={"0.5×","1×","1.5×","2×","3×"};
    void Awake(){walker=FindFirstObjectByType<FirstPersonWalker>();font=Font.CreateDynamicFontFromOSFont("Microsoft YaHei",21);var panel=GetComponent<FactoryMachinePanel>();if(!panel)panel=gameObject.AddComponent<FactoryMachinePanel>();panel.line=line;}
    void Update()
    {
        if(walker && walker.IsFirstPerson){clickPending=false;return;}
        var m=Mouse.current;
        if(m!=null && !FactoryMachinePanel.PointerOver(m.position.ReadValue()) && m.leftButton.wasPressedThisFrame && m.position.ReadValue().y>150f*Screen.width/1920f && m.position.ReadValue().y<Screen.height-170f*Screen.width/1920f)
            if(Camera.main && Physics.Raycast(Camera.main.ScreenPointToRay(m.position.ReadValue()),out var hit) && hit.transform.IsChildOf(line.mover.robot.transform))
            {
                if(Time.unscaledTime-lastRobotClick<.32f){clickPending=false;lastRobotClick=-10;line.mover.robot.ToggleDamage();}
                else {lastRobotClick=Time.unscaledTime;clickPending=true;}
            }
        if(clickPending && Time.unscaledTime-lastRobotClick>.32f){clickPending=false;line.StartOrder();}
        var k=Keyboard.current;if(k!=null && k.pKey.wasPressedThisFrame)line.SetPaused(!line.Paused);
    }
    void OnGUI()
    {
        if(walker && walker.IsFirstPerson && !walker.InteractionOpen)return;
        var previous=GUI.matrix;float scale=Screen.width/1920f;float bottom=Screen.height/scale-136;
        GUI.matrix=Matrix4x4.Scale(new Vector3(scale,scale,1));
        FactoryGUI.Panel(new Rect(24,bottom,1872,112));
        string state=line.Failed?"安全停止":line.Finished?"订单完成":line.Paused?"已暂停":line.Running?"运行中":"待机";
        FactoryGUI.Fill(new Rect(44,bottom+21,6,6),line.Failed?new Color(.94f,.53f,.38f):FactoryGUI.Accent);
        GUI.Label(new Rect(62,bottom+10,310,30),"生产订单   /   "+state,FactoryGUI.Text(font,20));
        GUI.Label(new Rect(430,bottom+11,190,28),"投料  "+line.CreatedCount.ToString("D2")+" / "+line.Target,FactoryGUI.Text(font,19));
        GUI.Label(new Rect(650,bottom+11,190,28),"入库  "+line.DeliveredCount.ToString("D2")+" / "+line.Target,FactoryGUI.Text(font,19));
        GUI.Label(new Rect(875,bottom+12,260,26),"运行  "+Mathf.FloorToInt(line.Elapsed/60).ToString("D2")+":"+(Mathf.FloorToInt(line.Elapsed)%60).ToString("D2"),FactoryGUI.Text(font,17,true));
        GUI.Label(new Rect(1440,bottom+11,110,26),Mathf.RoundToInt(100f*line.DeliveredCount/line.Target)+"% 完成",FactoryGUI.Text(font,17,true));
        FactoryGUI.Fill(new Rect(1560,bottom+23,310,3),new Color(.22f,.27f,.29f));
        FactoryGUI.Fill(new Rect(1560,bottom+23,310*Mathf.Clamp01(line.DeliveredCount/(float)line.Target),3),FactoryGUI.Accent);
        FactoryGUI.Fill(new Rect(44,bottom+48,1832,1),new Color(.19f,.23f,.25f));
        GUI.Label(new Rect(44,bottom+67,900,28),line.mover.robot.IsDamaged?"机械臂故障 · 双击机械臂修复":line.Task,FactoryGUI.Text(font,17,true));
        GUI.enabled=!line.Running && !line.Finished && !line.Failed;
        if(GUI.Button(new Rect(980,bottom+65,130,32),line.Running?"运行中":"启动订单",FactoryGUI.Button(font,18,true)))line.StartOrder();
        GUI.enabled=line.Running;
        if(GUI.Button(new Rect(1120,bottom+65,110,32),line.Paused?"继续":"暂停",FactoryGUI.Button(font,18)))line.SetPaused(!line.Paused);
        GUI.enabled=true;
        if(GUI.Button(new Rect(1240,bottom+65,110,32),"重新开始",FactoryGUI.Button(font,17)))line.Restart();
        GUI.Label(new Rect(1390,bottom+69,64,24),"倍速",FactoryGUI.Text(font,16,true));
        for(int i=0;i<speeds.Length;i++)
            if(GUI.Button(new Rect(1460+i*84,bottom+65,76,32),speedNames[i],FactoryGUI.Button(font,17,Mathf.Approximately(WorkflowTiming.PlaybackSpeed,speeds[i]))))WorkflowTiming.SetPlaybackSpeed(speeds[i]);
        GUI.matrix=previous;
    }
}
