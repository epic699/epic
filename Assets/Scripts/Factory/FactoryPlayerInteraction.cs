using UnityEngine;
using UnityEngine.InputSystem;

// Nearby, line-of-sight interactions reuse the existing production scheduler.
public class FactoryPlayerInteraction : MonoBehaviour
{
    FirstPersonWalker walker;
    FactoryProductionLine line;
    FactoryMachinePanel panel;
    Transform terminal;
    FactoryMachineStation target;
    bool terminalTarget, open;
    Font font;
    TextMesh screenText;
    void Start()
    {
        walker=GetComponent<FirstPersonWalker>();
        line=FindFirstObjectByType<FactoryProductionLine>();
        if(!line)return;
        panel=line.GetComponent<FactoryMachinePanel>();
        font=Font.CreateDynamicFontFromOSFont("Microsoft YaHei",22);
        // A dedicated operator desk near the entrance, away from the machine bay.
        var position=transform.position+transform.forward*3+transform.right*2;
        if(Physics.Raycast(position+Vector3.up*2,Vector3.down,out var floor,10f,~0,QueryTriggerInteraction.Ignore))position.y=floor.point.y;
        else position.y=0;
        var desk=new GameObject("Production control computer");terminal=desk.transform;
        terminal.position=position;terminal.rotation=transform.rotation;
        Piece("Desk",new Vector3(0,.78f,0),new Vector3(1.2f,.08f,.65f),new Color(.13f,.18f,.24f));
        for(int i=-1;i<=1;i+=2)Piece("Desk leg",new Vector3(i*.48f,.38f,0),new Vector3(.06f,.76f,.5f),Color.gray);
        Piece("Monitor stand",new Vector3(0,.94f,.12f),new Vector3(.08f,.30f,.08f),Color.gray);
        Piece("Computer screen",new Vector3(0,1.18f,.12f),new Vector3(.72f,.42f,.06f),new Color(.025f,.04f,.055f));
        var display=new GameObject("Computer live production display");
        display.transform.SetParent(terminal,false);
        display.transform.localPosition=new Vector3(0,1.18f,.076f);
        display.transform.localRotation=Quaternion.identity;
        screenText=display.AddComponent<TextMesh>();
        screenText.font=font;screenText.fontSize=32;screenText.characterSize=.018f;
        screenText.anchor=TextAnchor.MiddleCenter;screenText.alignment=TextAlignment.Center;
        screenText.color=new Color(.78f,.98f,1);
        display.GetComponent<MeshRenderer>().sharedMaterial=font.material;
        Piece("Keyboard",new Vector3(-.08f,.84f,-.15f),new Vector3(.46f,.025f,.17f),new Color(.08f,.11f,.14f));
        Detail("Inset screen",new Vector3(0,1.18f,.083f),new Vector3(.67f,.365f,.008f),new Color(.015f,.11f,.16f));
        Detail("Monitor foot",new Vector3(0,.84f,.12f),new Vector3(.24f,.025f,.18f),new Color(.12f,.16f,.20f));
        Detail("Display status LED",new Vector3(.31f,.99f,.084f),new Vector3(.015f,.006f,.008f),new Color(.12f,.9f,.65f));
        Detail("Desktop edge trim",new Vector3(0,.79f,-.327f),new Vector3(1.16f,.018f,.006f),new Color(.15f,.65f,.76f));
        Detail("Desk cross brace",new Vector3(0,.25f,.18f),new Vector3(.96f,.045f,.045f),new Color(.18f,.23f,.28f));
        Detail("Computer enclosure",new Vector3(.38f,.38f,.13f),new Vector3(.18f,.52f,.36f),new Color(.07f,.10f,.14f));
        for(int i=0;i<6;i++)Detail("PC ventilation "+i,new Vector3(.38f,.42f+i*.025f,-.054f),new Vector3(.13f,.006f,.005f),new Color(.22f,.28f,.33f));
        Detail("Mouse pad",new Vector3(.32f,.831f,-.16f),new Vector3(.18f,.006f,.20f),new Color(.055f,.09f,.12f));
        Detail("Mouse",new Vector3(.32f,.849f,-.16f),new Vector3(.055f,.03f,.09f),new Color(.20f,.26f,.31f));
        for(int row=0;row<4;row++)for(int col=0;col<12;col++)
            Detail("Keyboard key "+row+" "+col,new Vector3(-.28f+col*.036f,.857f,-.207f+row*.036f),new Vector3(.029f,.007f,.027f),new Color(.27f,.34f,.39f));
    }
    void Detail(string name,Vector3 position,Vector3 size,Color color)
    {
        var piece=Piece(name,position,size,color);
        Destroy(piece.GetComponent<Collider>());
    }
    Transform Piece(string name,Vector3 position,Vector3 size,Color color)
    {
        var piece=GameObject.CreatePrimitive(PrimitiveType.Cube);piece.name=name;
        piece.transform.SetParent(terminal,false);piece.transform.localPosition=position;piece.transform.localScale=size;
        var material=new Material(Shader.Find("Universal Render Pipeline/Lit"));material.color=color;
        material.SetFloat("_Smoothness",.38f);
        piece.GetComponent<Renderer>().sharedMaterial=material;
        return piece.transform;
    }
    void Update()
    {
        if(screenText && line)screenText.text="EPIC / LINE CONTROL\n"+(line.Paused?"PAUSED":line.Running?"PRODUCTION LIVE":"READY")+"\nOUTPUT "+line.DeliveredCount+" / "+line.Target;
        if(!line || !walker.IsFirstPerson){if(open)Close();return;}
        var keyboard=Keyboard.current;
        if(open)
        {
            if(keyboard!=null && (keyboard.escapeKey.wasPressedThisFrame || keyboard.eKey.wasPressedThisFrame))Close();
            return;
        }
        target=null;terminalTarget=false;
        if(Cursor.lockState!=CursorLockMode.Locked)return;
        var camera=walker.firstPersonCamera;
        if(camera && Physics.Raycast(camera.ViewportPointToRay(new Vector3(.5f,.5f,0)),out var hit,3f,~0,QueryTriggerInteraction.Ignore))
        {
            terminalTarget=terminal && hit.transform.IsChildOf(terminal);
            foreach(var station in line.stations)
                if(station && (hit.transform.IsChildOf(station.transform) || (station.frame && hit.transform.IsChildOf(station.frame)))){target=station;break;}
        }
        if(keyboard!=null && keyboard.eKey.wasPressedThisFrame && (terminalTarget || target))
        {
            open=true;walker.SetInteractionOpen(true);
            if(panel){panel.collapsed=false;panel.selected=target?System.Array.IndexOf(line.stations,target):-1;}
        }
    }
    public void Close(){open=false;if(walker)walker.SetInteractionOpen(false);}
    void OnDisable(){Close();}
    void OnDestroy()
    {
        if(terminal)
        {
            foreach(var renderer in terminal.GetComponentsInChildren<Renderer>())
                if(renderer.GetComponent<TextMesh>()==null)Destroy(renderer.sharedMaterial);
            Destroy(terminal.gameObject);
        }
        if(font)Destroy(font);
    }
    void OnGUI()
    {
        if(!line || !walker || !walker.IsFirstPerson)return;
        var matrix=GUI.matrix;float scale=Screen.width/1920f;GUI.matrix=Matrix4x4.Scale(new Vector3(scale,scale,1));
        var style=new GUIStyle(GUI.skin.label){font=font,fontSize=24,alignment=TextAnchor.MiddleCenter,normal={textColor=Color.white}};
        if(open)
        {
            FactoryGUI.Panel(new Rect(600,32,720,100));
            GUI.Label(new Rect(610,42,700,34),target?"机床 "+(target.id+1).ToString("D2")+" · 设备终端":"产线控制中心 · OPERATOR CONSOLE",style);
            GUI.Label(new Rect(610,82,700,30),"生产指令在下方 · 右侧查看设备 · E / Esc 退出",style);
        }
        else if(terminalTarget || target)
        {
            FactoryGUI.Panel(new Rect(690,Screen.height/scale*.64f,540,50));
            GUI.Label(new Rect(550,Screen.height/scale*.64f,820,50),terminalTarget?"[ E ] 使用电脑管理流水产线":"[ E ] 查看机床状态及产线控制",style);
        }
        GUI.matrix=matrix;
    }
}
