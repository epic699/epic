using UnityEngine;
using UnityEngine.InputSystem;

// Layout-only preview: native mouse gestures, independent of production controls.
public class LayoutPatchPreviewCamera : MonoBehaviour
{
    public Bounds layoutBounds;
    public Transform[] zones,labels;
    Camera view;
    Font font;
    Vector3 focus;
    float yaw=-135,pitch=42,distance;
    int drag=-1,controlId;
    Vector2 previous;
    bool top;
    void Awake(){view=GetComponent<Camera>();font=Font.CreateDynamicFontFromOSFont("Microsoft YaHei",21);foreach(var label in labels){label.GetComponent<TextMesh>().font=font;label.GetComponent<MeshRenderer>().sharedMaterial=font.material;}SetView(0);}
    public void SetView(int index)
    {
        if(!view)view=GetComponent<Camera>();
        top=index==1;view.orthographic=top;focus=layoutBounds.center;focus.y=1;
        yaw=top?180:-135;pitch=top?89.9f:42;distance=layoutBounds.size.magnitude*1.15f;
        view.orthographicSize=Mathf.Max(layoutBounds.size.z*.57f,layoutBounds.size.x*.65f);
        if(index>=2 && index-2<zones.Length){focus=zones[index-2].position+Vector3.up;pitch=32;distance=13;}
        Pose();
    }
    void Pose()
    {
        transform.position=focus+Quaternion.Euler(-pitch,yaw,0)*Vector3.forward*distance;transform.LookAt(focus);
        foreach(var label in labels)if(label){label.gameObject.SetActive(top);if(top)label.rotation=Quaternion.LookRotation(label.position-transform.position,transform.up);}
    }
    void Cancel(){if(GUIUtility.hotControl==controlId)GUIUtility.hotControl=0;drag=-1;}
    void OnDisable(){Cancel();}
    void OnApplicationFocus(bool focused){if(!focused)Cancel();}
    void Update()
    {
        var keyboard=Keyboard.current;if(keyboard==null)return;
        if(keyboard.digit1Key.wasPressedThisFrame || keyboard.rKey.wasPressedThisFrame)SetView(0);
        if(keyboard.digit2Key.wasPressedThisFrame)SetView(1);
        if(keyboard.digit3Key.wasPressedThisFrame)SetView(2);
        if(keyboard.digit4Key.wasPressedThisFrame)SetView(3);
        if(keyboard.digit5Key.wasPressedThisFrame)SetView(4);
    }
    void OnGUI()
    {
        var e=Event.current;float scale=Screen.width/1920f;float height=Screen.height/scale;
        var header=new Rect(24,24,980,118);var footer=new Rect(24,height-72,1872,48);
        var point=e.mousePosition/scale;bool over=header.Contains(point)||footer.Contains(point);
        controlId=GUIUtility.GetControlID(0x127FA,FocusType.Passive);
        if(e.type==EventType.MouseDown && e.button<=2 && !over && GUIUtility.hotControl==0){GUIUtility.hotControl=controlId;drag=e.button;previous=e.mousePosition;e.Use();}
        else if(e.type==EventType.MouseDrag && drag>=0 && GUIUtility.hotControl==controlId)
        {
            var delta=e.mousePosition-previous;previous=e.mousePosition;
            if(drag==0){yaw+=delta.x*.25f;pitch=Mathf.Clamp(pitch+delta.y*.25f,8,89.9f);}
            else focus+=(-transform.right*delta.x+transform.up*delta.y)*(top?2*view.orthographicSize/Screen.height:distance*.001f);
            Pose();e.Use();
        }
        else if((e.type==EventType.MouseUp || e.type==EventType.Ignore) && drag>=0){Cancel();e.Use();}
        else if(e.type==EventType.ScrollWheel && !over && GUIUtility.hotControl==0)
        {
            float factor=Mathf.Exp(e.delta.y*.04f);
            if(top)view.orthographicSize=Mathf.Clamp(view.orthographicSize*factor,2,60);else distance=Mathf.Clamp(distance*factor,3,100);
            Pose();e.Use();
        }
        var matrix=GUI.matrix;GUI.matrix=Matrix4x4.Scale(new Vector3(scale,scale,1));
        FactoryGUI.Panel(header);GUI.Label(new Rect(44,34,920,32),"12.7 整体布局预览   /   7 台机床 · 3 套机械臂",FactoryGUI.Text(font,23));
        string[] names={"全景  1","俯视  2","分区 1  /  3","分区 2  /  4","分区 3  /  5"};
        for(int i=0;i<names.Length;i++)if(GUI.Button(new Rect(44+i*184,82,174,36),names[i],FactoryGUI.Button(font,17)))SetView(i);
        FactoryGUI.Panel(footer);GUI.Label(new Rect(44,height-61,1820,30),"布局确认预览 · 生产动作尚未接入     |     左键旋转 · 右/中键平移 · 滚轮缩放",FactoryGUI.Text(font,18,true));
        GUI.matrix=matrix;
    }
    void OnDestroy(){if(font)Destroy(font);}
}
