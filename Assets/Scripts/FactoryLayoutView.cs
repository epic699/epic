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
    Vector2 previousPointer;
    int dragButton=-1;
    int previousButtons;
    void Awake(){viewCamera=GetComponent<Camera>();font=Font.CreateDynamicFontFromOSFont("Microsoft YaHei",20);View(0);}
    void View(int mode)
    {
        dragButton=-1;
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
        var m=Mouse.current;
        if(m!=null)
        {
            var position=m.position.ReadValue();
            bool overUI=PointerOver(position)||FactoryMachinePanel.PointerOver(position);
            int buttons=(m.rightButton.isPressed?1:0)|(m.middleButton.isPressed?2:0);
            int pressed=buttons & ~previousButtons;previousButtons=buttons;
            // Capture a drag where it begins. Absolute positions survive input delta resets.
            if((dragButton==1 && !m.rightButton.isPressed) || (dragButton==2 && !m.middleButton.isPressed))dragButton=-1;
            if(dragButton<0 && !overUI && pressed!=0)
            {dragButton=(pressed&1)!=0?1:2;previousPointer=position;}
            var d=position-previousPointer;previousPointer=position;
            if(dragButton==1){yaw+=d.x*.2f;pitch=Mathf.Clamp(pitch-d.y*.2f,8,89);}
            if(dragButton==2)focus+=(-transform.right*d.x-transform.up*d.y)*(viewCamera.orthographic?2*viewCamera.orthographicSize/Screen.height:distance*.001f);
            float wheel=overUI?0:m.scroll.ReadValue().y;if(Mathf.Abs(wheel)>10)wheel/=120;
            if(viewCamera.orthographic)viewCamera.orthographicSize=Mathf.Clamp(viewCamera.orthographicSize*Mathf.Exp(-wheel*.12f),2,40);
            else distance=Mathf.Clamp(distance*Mathf.Exp(-wheel*.12f),4,65);
        }
        var k=Keyboard.current;if(k!=null){if(k.digit1Key.wasPressedThisFrame||k.rKey.wasPressedThisFrame)View(0);if(k.digit2Key.wasPressedThisFrame)View(1);if(k.digit3Key.wasPressedThisFrame)View(2);if(k.digit4Key.wasPressedThisFrame)View(3);}
        if(k!=null)yaw+=((k.eKey.isPressed?1:0)-(k.qKey.isPressed?1:0))*60*Time.unscaledDeltaTime;
        Pose();
    }
    void OnDisable(){dragButton=-1;previousButtons=0;}
    void OnApplicationFocus(bool focused){if(!focused){dragButton=-1;previousButtons=0;}}
    public static bool PointerOver(Vector2 screen)
    {
        float scale=Screen.width/1920f;
        Vector2 point=new Vector2(screen.x/scale,(Screen.height-screen.y)/scale);
        return new Rect(24,24,792,104).Contains(point) || point.y>=Screen.height/scale-136;
    }
    void OnGUI()
    {
        var previous=GUI.matrix;float scale=Screen.width/1920f;GUI.matrix=Matrix4x4.Scale(new Vector3(scale,scale,1));
        FactoryGUI.Panel(new Rect(24,24,792,104));
        GUI.Label(new Rect(42,34,300,32),"EPIC  /  智造产线",FactoryGUI.Text(font,23));
        GUI.Label(new Rect(358,40,430,24),"右键 / Q E 旋转 · 中键平移 · 滚轮缩放",FactoryGUI.Text(font,16,true));
        string[] names={"全景  1","俯视  2","原料  3","成品  4"};
        for(int i=0;i<names.Length;i++)
            if(GUI.Button(new Rect(42+i*122,80,112,32),names[i],FactoryGUI.Button(font,17,viewMode==i)))View(i);
        if(GUI.Button(new Rect(568,80,228,32),"第一人称漫游  F",FactoryGUI.Button(font,17)))
            FindFirstObjectByType<FirstPersonWalker>().SetFirstPerson(true);
        GUI.matrix=previous;
    }
}
