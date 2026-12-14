using System.Linq;
using UnityEngine;

// Compact live monitor. Expanding a row never changes the production state.
public class FactoryMachinePanel : MonoBehaviour
{
    public FactoryProductionLine line;
    public bool collapsed;
    public int selected=-1;
    static FactoryMachinePanel active;
    Font font;
    Texture2D pixel;
    GUIStyle text,small,heading,rowButton;
    FactoryMachineStation[] sceneStations;
    FactoryPalletTransfer palletTransfer;
    public FactoryMachineStation[] Stations=>sceneStations??line.stations;
    static readonly string[] states={"空闲","上料中","加工中","等待取件","下料中","故障"};
    readonly Color green=new Color(.56f,.81f,.76f),yellow=new Color(.87f,.70f,.43f),red=new Color(.94f,.53f,.38f);
    float Width=>264;
    float Height=>collapsed?44:52+Stations.Length*42+(selected>=0?176:0)+76;
    Rect PanelRect=>new Rect(1920-Width-24,24,Width,line?Height:34);
    void OnEnable(){active=this;}
    void OnDisable(){if(active==this)active=null;}
    void Awake(){font=Font.CreateDynamicFontFromOSFont("Microsoft YaHei",18);pixel=new Texture2D(1,1);pixel.SetPixel(0,0,Color.white);pixel.Apply();}
    void Start()
    {
        if(!line)return;
        var other=FindObjectsByType<FactoryMachineStation>(FindObjectsSortMode.None)
            .Where(station=>station && station.gameObject.scene==line.gameObject.scene && !line.stations.Contains(station)).OrderBy(station=>station.id);
        sceneStations=line.stations.Concat(other).ToArray();
        palletTransfer=FindAnyObjectByType<FactoryPalletTransfer>();
    }
    void OnDestroy(){if(pixel)Destroy(pixel);if(font)Destroy(font);}
    public static bool PointerOver(Vector2 screen)
    {
        if(!active||!active.enabled||!active.line)return false;
        float scale=Screen.width/1920f;
        return active.PanelRect.Contains(new Vector2(screen.x/scale,(Screen.height-screen.y)/scale));
    }
    public string Status(FactoryMachineStation station)
    {
        if(line.Failed && station.State!=FactoryStationState.Idle)return "已停止";
        if(station.HasFault||station.State==FactoryStationState.Fault)return "故障";
        if(line.Paused && station.State==FactoryStationState.Loading)return "暂停上料";
        if(line.Paused && station.State==FactoryStationState.Unloading)return "暂停下料";
        var value=states[(int)station.State];
        return line.Paused&&station.State==FactoryStationState.Processing?"暂停加工":value;
    }
    Color Tint(FactoryMachineStation s)=>line.Failed && s.State!=FactoryStationState.Idle || s.HasFault || s.State==FactoryStationState.Fault?red:s.State==FactoryStationState.Idle||s.State==FactoryStationState.Processing?green:yellow;
    void Fill(Rect rect,Color color){var old=GUI.color;GUI.color=color;GUI.DrawTexture(rect,pixel);GUI.color=old;}
    void Styles()
    {
        if(text!=null)return;
        text=new GUIStyle(GUI.skin.label){font=font,fontSize=17,normal={textColor=new Color(.94f,.96f,.98f)}};
        small=new GUIStyle(text){fontSize=16};heading=new GUIStyle(text){fontSize=18,fontStyle=FontStyle.Bold};
        rowButton=FactoryGUI.Button(font,17);rowButton.alignment=TextAnchor.MiddleLeft;
    }
    void OnGUI()
    {
        if(!line||line.stations==null)return;
        var oldMatrix=GUI.matrix;float scale=Screen.width/1920f;GUI.matrix=Matrix4x4.Scale(new Vector3(scale,scale,1));Styles();
        var panel=PanelRect;
        if(line.ControlError!=null)
        {
            panel.height=84;
            FactoryGUI.Panel(panel);
            GUI.Label(new Rect(panel.x+14,panel.y+10,238,26),line.Failed?"设备  /  已停线":"设备  /  通信中断",heading);
            GUI.Label(new Rect(panel.x+14,panel.y+43,242,28),"状态不可用，请查看产线监测",small);
            GUI.matrix=oldMatrix;
            return;
        }
        FactoryGUI.Panel(panel);
        GUI.Label(new Rect(panel.x+16,panel.y+10,180,26),"设备  /  "+Stations.Length.ToString("D2"),heading);
        if(GUI.Button(new Rect(panel.xMax-44,panel.y+9,30,25),collapsed?"＋":"－")){collapsed=!collapsed;}
        if(!collapsed)
        {
            float y=panel.y+50;
            for(int i=0;i<Stations.Length;i++)
            {
                var station=Stations[i];if(!station)continue;
                var row=new Rect(panel.x+9,y,Width-18,36);
                if(GUI.Button(row,"",rowButton))selected=selected==i?-1:i;
                if(selected==i)Fill(new Rect(row.x,row.y,3,row.height),FactoryGUI.Accent);
                Fill(new Rect(row.x+10,row.y+13,5,5),Tint(station));
                GUI.Label(new Rect(row.x+27,row.y+6,63,24),"CNC "+(station.id+1).ToString("D2"),text);
                GUI.Label(new Rect(row.x+99,row.y+6,90,24),Status(station),small);
                GUI.Label(new Rect(row.xMax-54,row.y+6,50,24),Mathf.RoundToInt(station.progress*100)+"%",small);
                Fill(new Rect(row.x+25,row.yMax-4,row.width-32,2),new Color(.19f,.23f,.25f));
                Fill(new Rect(row.x+25,row.yMax-4,(row.width-32)*Mathf.Clamp01(station.progress),2),Tint(station));
                y+=42;
            }
            if(selected>=0&&selected<Stations.Length)
            {
                var s=Stations[selected];Fill(new Rect(panel.x+10,y+4,Width-20,1),new Color(.35f,.4f,.44f));
                GUI.Label(new Rect(panel.x+13,y+11,Width-26,24),"机床 "+(s.id+1).ToString("D2")+" · "+Status(s),heading);
                GUI.Label(new Rect(panel.x+13,y+37,Width-26,24),"工件："+(s.Part?s.Part.Id:s.Pallet?s.Pallet.name:s.State==FactoryStationState.Loading?"等待到位":"无"),small);
                GUI.Label(new Rect(panel.x+13,y+62,Width-26,24),line.UsesPalletOrder?"本批加工完成 "+s.CompletedCount+" 道":"本批入库："+s.CompletedCount+" / 2 件",small);
                string remaining=s.State==FactoryStationState.Processing?"剩余约 "+Mathf.CeilToInt((1-s.progress)*s.processSeconds/WorkflowTiming.EffectiveSpeed)+" 秒":s.State==FactoryStationState.Ready?"加工完成，等待机械臂取件":"加工进度："+Mathf.RoundToInt(s.progress*100)+"%";
                GUI.Label(new Rect(panel.x+13,y+87,Width-26,24),remaining,small);
                GUI.Label(new Rect(panel.x+13,y+112,Width-26,24),s.Unavailable?"已停用 · 订单管理中恢复":s.HasFault?"报警：门到位异常":"报警：无",small);
                if(line.IsPalletOrder && GUI.Button(new Rect(panel.x+13,y+137,Width-26,27),"订单管理 / 指定机床",rowButton))
                    line.GetComponent<DirectFactoryControls>()?.ShowOrders(true);
                else if(!line.IsPalletOrder && palletTransfer && GUI.Button(new Rect(panel.x+13,y+137,Width-26,27),"自由演示 / 下一盘用此机床",rowButton))palletTransfer.TrySelectStation(s);
                y+=176;
            }
            Fill(new Rect(panel.x+10,y+4,Width-20,1),new Color(.35f,.4f,.44f));
            GUI.Label(new Rect(panel.x+13,y+13,Width-26,24),"待投 "+line.StockRemaining+"  ·  在制 "+line.WorkInProgress,small);
            GUI.Label(new Rect(panel.x+13,y+38,Width-26,24),line.UsesPalletOrder?$"已领取 {line.DeliveredCount} / {line.Target} 件":"已放置 "+line.PlacedOutput+"  ·  入库确认 "+line.DeliveredCount,small);
        }
        GUI.matrix=oldMatrix;
    }
}
