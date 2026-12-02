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
        Piece("Computer screen",new Vector3(0,1.18f,.12f),new Vector3(.72f,.42f,.06f),new Color(.04f,.55f,.72f));
        var display=new GameObject("Computer live production display");
        display.transform.SetParent(terminal,false);
        display.transform.localPosition=new Vector3(0,1.18f,.086f);
        display.transform.localRotation=Quaternion.identity;
        screenText=display.AddComponent<TextMesh>();
        screenText.font=font;screenText.fontSize=32;screenText.characterSize=.014f;
        screenText.anchor=TextAnchor.MiddleCenter;screenText.alignment=TextAlignment.Center;
        screenText.color=new Color(.78f,.98f,1);
        display.GetComponent<MeshRenderer>().sharedMaterial=font.material;
        Piece("Keyboard",new Vector3(0,.84f,-.15f),new Vector3(.55f,.035f,.17f),Color.gray);
    }
    void Piece(string name,Vector3 position,Vector3 size,Color color)
    {
        var piece=GameObject.CreatePrimitive(PrimitiveType.Cube);piece.name=name;
        piece.transform.SetParent(terminal,false);piece.transform.localPosition=position;piece.transform.localScale=size;
        var material=new Material(Shader.Find("Universal Render Pipeline/Lit"));material.color=color;
        piece.GetComponent<Renderer>().sharedMaterial=material;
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
            GUI.Box(new Rect(600,32,720,100),"");
            GUI.Label(new Rect(610,42,700,34),target?"机床 "+(target.id+1).ToString("D2")+" · 设备终端":"产线控制中心 · OPERATOR CONSOLE",style);
            GUI.Label(new Rect(610,82,700,30),"下方管理生产 · 右侧查看机床 · E / Esc 退出",style);
        }
        else if(terminalTarget || target)
            GUI.Label(new Rect(550,Screen.height/scale*.64f,820,50),terminalTarget?"[ E ] 使用电脑管理流水产线":"[ E ] 查看机床状态及产线控制",style);
        GUI.matrix=matrix;
    }
}
