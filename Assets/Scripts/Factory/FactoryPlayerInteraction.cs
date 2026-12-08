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
    Collider terminalCollider;
    readonly System.Collections.Generic.List<Collider> addedColliders=new System.Collections.Generic.List<Collider>();
    public Transform terminalAnchor,deskAnchor;
    public Transform Terminal=>terminal;
    public string CommandSource=>target?"MachineTerminal:CNC"+(target.id+1).ToString("D2"):"OriginalComputer";
    void Start()
    {
        walker=GetComponent<FirstPersonWalker>();
        line=FindFirstObjectByType<FactoryProductionLine>();
        if(!line)return;
        panel=line.GetComponent<FactoryMachinePanel>();
        font=Font.CreateDynamicFontFromOSFont("Microsoft YaHei",22);
        // Screen.001 and Keyboard.001 belong to this mesh in the original FBX.
        var original=GameObject.Find("临时11.7");
        if(terminalAnchor)
        {
            terminal=terminalAnchor;terminalCollider=Solid(terminal);
            if(deskAnchor)Solid(deskAnchor);
        }
        else if(original)
        {
            terminal=original.transform.Find("Cube.007");
            if(terminal)terminalCollider=Solid(terminal);
            var desk=original.transform.Find("Cube.010");
            if(desk)Solid(desk);
        }
    }
    Collider Solid(Transform item)
    {
        var existing=item.GetComponent<Collider>();if(existing)return existing;
        var mesh=item.GetComponent<MeshFilter>();if(!mesh || !mesh.sharedMesh)return null;
        var collider=item.gameObject.AddComponent<MeshCollider>();collider.sharedMesh=mesh.sharedMesh;
        addedColliders.Add(collider);return collider;
    }
    void Update()
    {
        if(!line || !walker.IsFirstPerson){if(open)Close();return;}
        var keyboard=Keyboard.current;
        if(open)
        {
            if(keyboard!=null && (keyboard.escapeKey.wasPressedThisFrame || keyboard.eKey.wasPressedThisFrame))Close();
            return;
        }
        if(Cursor.lockState!=CursorLockMode.Locked){target=null;terminalTarget=false;return;}
        var camera=walker.firstPersonCamera;if(!camera)return;
        var ray=camera.ViewportPointToRay(new Vector3(.5f,.5f,0));
        FindTarget(ray);
        if(keyboard!=null && keyboard.eKey.wasPressedThisFrame)TryInteract(ray);
    }
    void FindTarget(Ray ray)
    {
        target=null;terminalTarget=false;
        if(Physics.Raycast(ray,out var hit,3f,~0,QueryTriggerInteraction.Ignore))
        {
            terminalTarget=terminalCollider && hit.collider==terminalCollider;
            foreach(var station in line.stations)
                if(station && (hit.transform.IsChildOf(station.transform) || (station.frame && hit.transform.IsChildOf(station.frame)))){target=station;break;}
        }
    }
    public bool TryInteract(Ray ray)
    {
        if(!line || !walker.IsFirstPerson || open)return false;
        FindTarget(ray);if(!terminalTarget && !target)return false;
        open=true;walker.SetInteractionOpen(true);
        if(panel){panel.collapsed=false;panel.selected=target?System.Array.IndexOf(line.stations,target):-1;}
        return true;
    }
    public void Close(){open=false;if(walker)walker.SetInteractionOpen(false);}
    void OnDisable(){Close();}
    void OnDestroy()
    {
        // Only remove colliders owned by this component; preserve the imported model.
        foreach(var collider in addedColliders)if(collider)Destroy(collider);
        if(font)Destroy(font);
    }
    void OnGUI()
    {
        if(!line || !walker || !walker.IsFirstPerson)return;
        var matrix=GUI.matrix;float scale=Screen.width/1920f;GUI.matrix=Matrix4x4.Scale(new Vector3(scale,scale,1));
        var style=new GUIStyle(GUI.skin.label){font=font,fontSize=18,alignment=TextAnchor.MiddleCenter,normal={textColor=Color.white}};
        if(open)
        {
            FactoryGUI.Panel(new Rect(710,24,500,76));
            GUI.Label(new Rect(720,32,480,30),target?"机床 "+(target.id+1).ToString("D2")+" · 设备终端":"产线控制中心",style);
            GUI.Label(new Rect(720,65,480,24),"下方管理生产   ·   E / Esc 返回",style);
        }
        else if(terminalTarget || target)
        {
            FactoryGUI.Panel(new Rect(710,Screen.height/scale*.64f,500,44));
            GUI.Label(new Rect(710,Screen.height/scale*.64f,500,44),terminalTarget?"[ E ] 使用电脑管理流水产线":"[ E ] 查看机床状态及产线控制",style);
        }
        GUI.matrix=matrix;
    }
}
