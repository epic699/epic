using UnityEngine;

// Flat button states shared by the camera, production and monitoring panels.
public static class FactoryGUI
{
    static Texture2D idle,hover,pressed;
    static Texture2D Background(Color color)
    {
        var texture=new Texture2D(1,1){hideFlags=HideFlags.HideAndDontSave};
        texture.SetPixel(0,0,color);texture.Apply();return texture;
    }
    public static void Panel(Rect rect)
    {
        var color=GUI.color;
        GUI.color=new Color(.045f,.075f,.12f,.97f);GUI.DrawTexture(rect,Texture2D.whiteTexture);
        GUI.color=new Color(.10f,.67f,.78f);GUI.DrawTexture(new Rect(rect.x,rect.y,rect.width,2),Texture2D.whiteTexture);
        GUI.color=color;
    }
    public static GUIStyle Button(Font font,int size,bool selected=false)
    {
        if(!idle)
        {
            idle=Background(new Color(.13f,.20f,.28f));
            hover=Background(new Color(.18f,.36f,.45f));
            pressed=Background(new Color(.10f,.48f,.58f));
        }
        var style=new GUIStyle(GUI.skin.button){font=font,fontSize=size,border=new RectOffset(0,0,0,0),alignment=TextAnchor.MiddleCenter};
        style.normal.background=selected?pressed:idle;style.normal.textColor=new Color(.87f,.94f,1);
        style.hover.background=hover;style.hover.textColor=Color.white;
        style.active.background=pressed;style.active.textColor=Color.white;
        return style;
    }
}
