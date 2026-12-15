using UnityEngine;

// Shared restrained palette for the production console.
public static class FactoryGUI
{
    static Texture2D idle,hover,pressed;
    static Texture2D dot;
    public static void Notice(float x,float y,float size=14)
    {
        if(Event.current.type!=EventType.Repaint)return;
        if(!dot)
        {
            dot=new Texture2D(32,32,TextureFormat.RGBA32,false)
                {hideFlags=HideFlags.HideAndDontSave,wrapMode=TextureWrapMode.Clamp};
            for(int j=0;j<32;j++)
            for(int i=0;i<32;i++)
            {
                float r=new Vector2(i-15.5f,j-15.5f).magnitude;
                var c=Color.Lerp(new Color(1,.29f,.32f),new Color(.12f,.08f,.09f),Mathf.Clamp01(r-12));
                c.a=Mathf.Clamp01(16-r);
                dot.SetPixel(i,j,c);
            }
            dot.Apply(false,true);
        }
        GUI.DrawTexture(new Rect(x-size/2,y-size/2,size,size),dot);
    }
    static GUIStyle panelStyle;
    static Texture2D Background(Color color)
    {
        var texture=new Texture2D(16,16){hideFlags=HideFlags.HideAndDontSave,wrapMode=TextureWrapMode.Clamp};
        for(int y=0;y<16;y++)for(int x=0;x<16;x++)
        {
            var center=new Vector2(Mathf.Clamp(x,6,9),Mathf.Clamp(y,6,9));
            var pixel=color;pixel.a*=Mathf.Clamp01(6.5f-Vector2.Distance(new Vector2(x,y),center));texture.SetPixel(x,y,pixel);
        }
        texture.Apply();return texture;
    }
    public static readonly Color Accent=new Color(.56f,.81f,.76f),Muted=new Color(.58f,.63f,.67f);
    public static void Fill(Rect rect,Color color)
    {
        var previous=GUI.color;GUI.color=color;GUI.DrawTexture(rect,Texture2D.whiteTexture);GUI.color=previous;
    }
    public static GUIStyle Text(Font font,int size,bool muted=false)
    {
        return new GUIStyle(GUI.skin.label){font=font,fontSize=size,normal={textColor=muted?Muted:new Color(.90f,.92f,.93f)}};
    }
    public static Rect Workspace(float bottom)
    {
        float scale=Mathf.Clamp((bottom-142f)/722f,.05f,1872f/1528f);
        return new Rect(960-764*scale,121+(bottom-142-722*scale)/2,1528*scale,722*scale);
    }
    // All console pages share the same margins, central gutter and input coordinates.
    public static void Columns(float bottom,float split)
    {
        Rect r=Workspace(bottom);
        GUI.matrix*=Matrix4x4.TRS(r.position,Quaternion.identity,Vector3.one*(r.width/1528));
        Panel(new Rect(0,0,split-8,722));
        Panel(new Rect(split+8,0,1520-split,722));
    }
    public static void Panel(Rect rect)
    {
        if(panelStyle==null)panelStyle=new GUIStyle{normal={background=Background(new Color(.075f,.09f,.105f,.95f))},border=new RectOffset(6,6,6,6)};
        GUI.Box(rect,GUIContent.none,panelStyle);
    }
    public static GUIStyle Button(Font font,int size,bool selected=false)
    {
        if(!idle)
        {
            idle=Background(new Color(.15f,.175f,.19f));
            hover=Background(new Color(.23f,.29f,.30f));
            pressed=Background(Accent);
        }
        var style=new GUIStyle(GUI.skin.button){font=font,fontSize=size,border=new RectOffset(6,6,6,6),alignment=TextAnchor.MiddleCenter};
        style.normal.background=selected?pressed:idle;style.normal.textColor=selected?new Color(.08f,.15f,.15f):new Color(.78f,.83f,.85f);
        style.hover.background=hover;style.hover.textColor=Color.white;
        style.active.background=pressed;style.active.textColor=new Color(.08f,.15f,.15f);
        return style;
    }
}
