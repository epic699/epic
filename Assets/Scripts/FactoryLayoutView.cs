using UnityEngine;
using UnityEngine.InputSystem;

// Camera controls for the production-line scene.
public class FactoryLayoutView : MonoBehaviour
{
    public Vector3 focus=new Vector3(0,0,10);
    float yaw=-128,pitch=38,distance=36;
    Font font;
    Camera viewCamera;
    int viewMode;
    Vector2 previousPointer,pressPointer;
    int dragButton=-1,mouseControlId;
    bool dragged;
    DirectFactoryControls productionControls;
    void Awake(){viewCamera=GetComponent<Camera>();productionControls=FindFirstObjectByType<DirectFactoryControls>();font=Font.CreateDynamicFontFromOSFont("Microsoft YaHei",20);View(0);}
    void View(int mode)
    {
        CancelDrag();
        viewMode=mode;
        viewCamera.orthographic=mode==1;
        viewCamera.orthographicSize=16;
        focus=mode==3?new Vector3(0,1.05f,25.6f):mode==2?new Vector3(1,1,-1):new Vector3(0,0,10);
        yaw=mode==3?-155:mode==1?180:-128;pitch=mode==3?20:mode==1?89:38;distance=mode==3?6:mode==2?11:36;
        Pose();
    }
    void Pose(){transform.position=focus+Quaternion.Euler(-pitch,yaw,0)*Vector3.forward*distance;transform.LookAt(focus);}
    void LateUpdate()
    {
        var k=Keyboard.current;if(k!=null){if(k.digit1Key.wasPressedThisFrame||k.rKey.wasPressedThisFrame)View(0);if(k.digit2Key.wasPressedThisFrame)View(1);if(k.digit3Key.wasPressedThisFrame)View(2);if(k.digit4Key.wasPressedThisFrame)View(3);}
        if(k!=null)yaw+=((k.eKey.isPressed?1:0)-(k.qKey.isPressed?1:0))*60*Time.unscaledDeltaTime;
        Pose();
    }
    void CancelDrag()
    {
        if(mouseControlId!=0 && GUIUtility.hotControl==mouseControlId)GUIUtility.hotControl=0;
        dragButton=-1;dragged=false;
    }
    void OnDisable(){CancelDrag();}
    void OnApplicationFocus(bool focused){if(!focused)CancelDrag();}
    void MouseInput(Event e)
    {
        mouseControlId=GUIUtility.GetControlID(0x45FA,FocusType.Passive);
        var screen=new Vector2(e.mousePosition.x,Screen.height-e.mousePosition.y);
        bool overUI=PointerOver(screen)||FactoryMachinePanel.PointerOver(screen);
        if(e.type==EventType.MouseDown && e.button<=2 && !overUI && GUIUtility.hotControl==0)
        {
            GUIUtility.hotControl=mouseControlId;dragButton=e.button;dragged=false;
            pressPointer=previousPointer=e.mousePosition;e.Use();
        }
        else if(e.type==EventType.MouseDrag && dragButton>=0 && GUIUtility.hotControl==mouseControlId)
        {
            var delta=e.mousePosition-previousPointer;previousPointer=e.mousePosition;
            dragged|=(e.mousePosition-pressPointer).sqrMagnitude>16;
            if(dragged)
            {
                if(dragButton==0){yaw+=delta.x*.25f;pitch=Mathf.Clamp(pitch+delta.y*.25f,8,89);}
                else focus+=(-transform.right*delta.x+transform.up*delta.y)*(viewCamera.orthographic?2*viewCamera.orthographicSize/Screen.height:distance*.001f);
                Pose();
            }
            e.Use();
        }
        else if((e.type==EventType.MouseUp || e.type==EventType.Ignore) && dragButton>=0)
        {
            bool click=e.type==EventType.MouseUp && dragButton==0 && !dragged && !overUI;
            CancelDrag();if(click && productionControls)productionControls.RobotClick(screen);e.Use();
        }
        else if(e.type==EventType.ScrollWheel && !overUI && GUIUtility.hotControl==0)
        {
            float factor=Mathf.Exp(e.delta.y*.04f);
            if(viewCamera.orthographic)viewCamera.orthographicSize=Mathf.Clamp(viewCamera.orthographicSize*factor,2,40);
            else distance=Mathf.Clamp(distance*factor,4,65);
            Pose();e.Use();
        }
    }
    public static bool PointerOver(Vector2 screen)
    {
        float scale=Screen.width/1920f;
        Vector2 point=new Vector2(screen.x/scale,(Screen.height-screen.y)/scale);
        if(DirectFactoryControls.ConsoleVisible)
            return DirectFactoryControls.PointerOverAlarm(screen) || point.y>=Screen.height/scale-116;
        return new Rect(24,24,792,104).Contains(point);
    }
    public void DrawViews(Font face)
    {
        string[] labels={"全景 1","俯视 2","原料 3","成品 4"};
        for(int i=0;i<4;i++)
            if(GUI.Button(new Rect(892+i*95,39,88,44),labels[i],FactoryGUI.Button(face,17,viewMode==i)))View(i);
        if(GUI.Button(new Rect(1272,39,133,44),"第一人称 F",FactoryGUI.Button(face,17)))
            FindFirstObjectByType<FirstPersonWalker>()?.SetFirstPerson(true);
    }
    void OnGUI()
    {
        MouseInput(Event.current);
        if(productionControls && productionControls.isActiveAndEnabled)return;
        var previous=GUI.matrix;float scale=Screen.width/1920f;GUI.matrix=Matrix4x4.Scale(new Vector3(scale,scale,1));
        FactoryGUI.Panel(new Rect(24,24,792,104));
        GUI.Label(new Rect(42,34,300,32),"EPIC  /  智造产线",FactoryGUI.Text(font,23));
        GUI.Label(new Rect(358,40,430,24),"左键旋转 · 右/中键平移 · 滚轮缩放",FactoryGUI.Text(font,16,true));
        string[] names={"全景  1","俯视  2","原料  3","成品  4"};
        for(int i=0;i<names.Length;i++)
            if(GUI.Button(new Rect(42+i*122,80,112,32),names[i],FactoryGUI.Button(font,17,viewMode==i)))View(i);
        if(GUI.Button(new Rect(568,80,228,32),"第一人称漫游  F",FactoryGUI.Button(font,17)))
            FindFirstObjectByType<FirstPersonWalker>().SetFirstPerson(true);
        GUI.matrix=previous;
    }
}
