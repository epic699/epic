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
        var previous=GUI.matrix;
        float scale=Screen.width/1920f;float bottom=Screen.height/scale-145;
        GUI.matrix=Matrix4x4.Scale(new Vector3(scale,scale,1));GUI.skin.font=font;
        var label=new GUIStyle(GUI.skin.label){fontSize=21};var button=FactoryGUI.Button(font,22);
        FactoryGUI.Panel(new Rect(20,bottom,1880,125));
        GUI.Label(new Rect(36,bottom+10,1500,30),"产线控制   /   "+(line.Failed?"安全停止":line.Finished?"订单完成":line.Paused?"已暂停":line.Running?"运行中":"待机")+"     已投料 "+line.CreatedCount+" / "+line.Target+"     已入库 "+line.DeliveredCount+" / "+line.Target+"     已运行 "+Mathf.FloorToInt(line.Elapsed/60).ToString("D2")+":"+(Mathf.FloorToInt(line.Elapsed)%60).ToString("D2"),label);
        GUI.Label(new Rect(36,bottom+44,1500,30),line.mover.robot.IsDamaged?"机械臂已损坏：双击机械臂修复，修复后继续任务":line.Task,label);
        GUI.Label(new Rect(1570,bottom+10,295,30),"订单完成进度  "+Mathf.RoundToInt(100f*line.DeliveredCount/line.Target)+"%",label);
        var tint=GUI.color;
        GUI.color=new Color(.13f,.24f,.30f);GUI.DrawTexture(new Rect(1570,bottom+48,295,8),Texture2D.whiteTexture);
        GUI.color=line.Failed?new Color(1,.48f,.26f):new Color(.14f,.74f,.80f);
        GUI.DrawTexture(new Rect(1570,bottom+48,295*Mathf.Clamp01(line.DeliveredCount/(float)line.Target),8),Texture2D.whiteTexture);
        GUI.color=tint;
        GUI.enabled=!line.Running && !line.Finished && !line.Failed;
        if(GUI.Button(new Rect(36,bottom+80,190,32),line.Running?"订单运行中":"启动订单",FactoryGUI.Button(font,22,true)))line.StartOrder();
        GUI.enabled=line.Running;

        if(GUI.Button(new Rect(240,bottom+80,190,32),line.Paused?"继续":"暂停",button))line.SetPaused(!line.Paused);
        GUI.enabled=true;
        if(GUI.Button(new Rect(444,bottom+80,190,32),"重新开始",button))line.Restart();
        GUI.Label(new Rect(660,bottom+80,650,32),walker && walker.InteractionOpen?"终端操作中 · E / Esc 关闭面板":"单击机械臂开始 · 双击损坏/修复 · P 暂停/继续",label);
        GUI.Label(new Rect(1320,bottom+80,80,32),"倍速",label);

        for(int i=0;i<speeds.Length;i++)
        {
            if(GUI.Button(new Rect(1400+i*94,bottom+80,86,32),speedNames[i],FactoryGUI.Button(font,20,Mathf.Approximately(WorkflowTiming.PlaybackSpeed,speeds[i]))))WorkflowTiming.SetPlaybackSpeed(speeds[i]);
        }
        GUI.matrix=previous;
    }
}
