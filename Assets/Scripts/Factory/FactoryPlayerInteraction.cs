using UnityEngine;
using UnityEngine.InputSystem;

// Nearby, line-of-sight interactions reuse the existing production scheduler.
public class FactoryPlayerInteraction : MonoBehaviour
{
    FirstPersonWalker walker;
    FactoryCarryInteraction carry;
    FactoryProductionLine line;
    FactoryMachinePanel panel;
    DirectFactoryControls console;
    Transform terminal;
    FactoryMachineStation target;
    bool terminalTarget, open;
    Font font;
    Collider terminalCollider;
    Renderer[] passages=System.Array.Empty<Renderer>();
    Renderer currentPassage;
    float nextPositionReport;
    [SerializeField,Min(.1f)] float positionReportInterval=.5f;
    readonly System.Collections.Generic.List<Collider> addedColliders=new System.Collections.Generic.List<Collider>();
    public Transform Terminal=>terminal;
    public bool HasInteractionTarget=>terminalTarget || target;
    public string CommandSource=>target?"MachineTerminal:CNC"+(target.id+1).ToString("D2"):"OriginalComputer";
    void Start()
    {
        walker=GetComponent<FirstPersonWalker>();
        carry=GetComponent<FactoryCarryInteraction>();
        line=FindFirstObjectByType<FactoryProductionLine>();
        if(!line)return;
        line.ReportResource("operator-01","Operator",transform);
        panel=line.GetComponent<FactoryMachinePanel>();
        console=line.GetComponent<DirectFactoryControls>();
        var hall=FindFirstObjectByType<FactoryHallEnvironment>();
        if(hall)passages=System.Array.FindAll(hall.GetComponentsInChildren<Renderer>(),r=>r.name=="Pedestrian lane");
        font=Font.CreateDynamicFontFromOSFont("Microsoft YaHei",22);
        // Screen.001 and Keyboard.001 belong to this mesh in the original FBX.
        var original=GameObject.Find("临时11.7");
        if(original)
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
        ReportOperatorPosition();
        var keyboard=Keyboard.current;
        if(line.Paused && keyboard!=null && keyboard.nKey.wasPressedThisFrame)line.StepSimulation("Keyboard:N");
        if(open)
        {
            if(keyboard!=null && (keyboard.escapeKey.wasPressedThisFrame || keyboard.eKey.wasPressedThisFrame))Close();
            return;
        }
        if(Cursor.lockState!=CursorLockMode.Locked){target=null;terminalTarget=false;return;}
        var camera=walker.firstPersonCamera;if(!camera)return;
        var ray=camera.ViewportPointToRay(new Vector3(.5f,.5f,0));
        bool pressed=keyboard!=null && keyboard.eKey.wasPressedThisFrame;
        if(carry && carry.HandleInput(ray,pressed)){target=null;terminalTarget=false;return;}
        FindTarget(ray);
        if(pressed)TryInteract(ray);
    }

    void ReportOperatorPosition()
    {
        var point=transform.position;
        if(Time.unscaledTime>=nextPositionReport)
        {
            nextPositionReport=Time.unscaledTime+positionReportInterval;
            line.ReportResource("operator-01","Operator",transform);
            line.Record("OperatorPosition","Player","operator-01",FormattablePosition(point));
        }
        Renderer passage=null;
        foreach(var lane in passages)
        {
            if(!lane || !lane.gameObject.activeInHierarchy)continue;
            var bounds=lane.bounds;
            if(point.x<bounds.min.x || point.x>bounds.max.x || point.z<bounds.min.z || point.z>bounds.max.z)continue;
            passage=lane;
            break;
        }
        if(passage==currentPassage)return;
        string position=FormattablePosition(point);
        if(currentPassage)line.Record("PassageExited","Player","operator-01",FactoryObjectIdentity.PathFor(currentPassage.transform)+" "+position);
        currentPassage=passage;
        if(passage)line.Record("PassageEntered","Player","operator-01",FactoryObjectIdentity.PathFor(passage.transform)+" "+position);
    }

    static string FormattablePosition(Vector3 point)
        => System.FormattableString.Invariant($"x={point.x:F3} y={point.y:F3} z={point.z:F3}");
    void FindTarget(Ray ray)
    {
        target=null;terminalTarget=false;
        if(Physics.Raycast(ray,out var hit,3f,~0,QueryTriggerInteraction.Ignore))
        {
            terminalTarget=terminalCollider && hit.collider==terminalCollider;
            foreach(var station in panel?panel.Stations:line.stations)
                if(station && (hit.transform.IsChildOf(station.transform) || (station.frame && hit.transform.IsChildOf(station.frame)))){target=station;break;}
        }
    }
    public bool TryInteract(Ray ray)
    {
        if(!line || !walker.IsFirstPerson || open)return false;
        FindTarget(ray);if(!terminalTarget && !target)return false;
        open=true;walker.SetInteractionOpen(true);
        line.GetComponent<DirectFactoryControls>()?.ShowOrders(terminalTarget);
        if(panel){panel.collapsed=false;panel.selected=target?System.Array.IndexOf(panel.Stations,target):-1;}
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
            int count=terminalTarget && console?console.NoticeCount:0;
            string hint=terminalTarget?"[ E ] 使用电脑管理流水产线":"[ E ] 查看机床状态及产线控制";
            GUI.Label(new Rect(710,Screen.height/scale*.64f,500,44),count>0?hint+"   ·   "+count+" 条待办":hint,style);
            if(count>0)FactoryGUI.Notice(1198,Screen.height/scale*.64f+9);
        }
        GUI.matrix=matrix;
    }
}
