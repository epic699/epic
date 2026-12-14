using UnityEngine;
using UnityEngine.InputSystem;

public partial class FactoryCarryInteraction
{
    internal static float Scale=>Mathf.Min(Screen.width/1720f,Screen.height/970f);
    static float W=>Screen.width/Scale;
    static float H=>Screen.height/Scale;
    static readonly Color mint=new Color(.4f,1,.79f),alert=new Color(1,.75f,.34f);
    Texture2D trayIcon,rawIcon,finishedIcon,cartIcon;
    FactoryFixtureBench bench;
    FactoryPlayerInteraction interaction;
    int guideMode;
    float nextGuide;
    string stepHint,pointName;
    Transform point;
    Vector3 localPoint;
    GUIStyle hudStyle;

    void Label(Rect rect,string text,int size,bool center=false,Color? ink=null)
    {
        hudStyle??=new GUIStyle(GUI.skin.label){wordWrap=false,clipping=TextClipping.Clip};
        hudStyle.font=walker.HudFont;
        hudStyle.fontSize=size;
        hudStyle.alignment=center?TextAnchor.MiddleCenter:TextAnchor.MiddleLeft;
        hudStyle.normal.textColor=ink??Color.white;
        GUI.Label(rect,text,hudStyle);
    }

    void DrawInventory()
    {
        if(!trayIcon)
        {
            trayIcon=Resources.Load<Texture2D>("FactoryIcons/Tray");
            rawIcon=Resources.Load<Texture2D>("FactoryIcons/Raw");
            finishedIcon=Resources.Load<Texture2D>("FactoryIcons/Finished");
            cartIcon=Resources.Load<Texture2D>("FactoryIcons/Cart");
        }
        const float width=144,gap=6;
        float left=(W-inventory.Length*(width+gap)+gap)*.5f;
        for(int i=0;i<inventory.Length;i++)
        {
            var r=new Rect(left+i*(width+gap),H-106,width,67);
            FactoryGUI.Panel(r);
            var item=inventory[i];
            bool current=i==selectedSlot && !(held && held.groundOnly);
            Label(new Rect(r.x+7,r.y+4,21,24),(i+1).ToString(),17,true,current?mint:FactoryGUI.Muted);
            if(item)
            {
                var icon=item.Kind==FactoryCarryable.ItemKind.Tray?trayIcon:item.Operation>0?finishedIcon:rawIcon;
                if(icon)GUI.DrawTexture(new Rect(r.x+29,r.y+3,59,59),icon);
                if(item.HasCargo)
                {
                    var part=item.Cargo.Operation>0?finishedIcon:rawIcon;
                    if(part)GUI.DrawTexture(new Rect(r.x+68,r.y+8,24,24),part);
                }
            }
            string name=!item?"空":item.Kind==FactoryCarryable.ItemKind.Tray?
                (item.HasCargo?"托盘":"空盘"):item.IsFinishedPart?"成品":item.Operation>0?"半成品":"原料";
            Label(new Rect(r.x+90,r.y+10,50,24),name,16,true,item?Color.white:FactoryGUI.Muted);
            Label(new Rect(r.x+90,r.y+31,50,24),item && item.HasCargo?
                (item.IsFinishedPart?"待卸料":item.IsLoadSealed?"封存":"装夹"):current?"选中":"",14,true,mint);
            if(current)FactoryGUI.Fill(new Rect(r.x,r.yMax-3,width,3),mint);
        }
        bool cart=held && held.groundOnly;
        if(cart && cartIcon)GUI.DrawTexture(new Rect(left+605,H-106,67,67),cartIcon);
        Label(new Rect(left,H-36,594,28),cart?"推车中   ·   Q 松手滑行   ·   E 对齐交接":
            (held?"Q 放下   ·   ":"")+"1–4 切换槽位   ·   0 空手推车",17,true);
    }
    void DrawHint(string message,float height)
    {
        var r=new Rect(W*.5f-310,H*height,620,38);
        FactoryGUI.Panel(r);
        FactoryGUI.Fill(new Rect(r.x,r.y+7,3,24),IsTargetBlocked?alert:mint);
        Label(r,message,18,true);
    }

    void SetGoal(string message,Transform destination=null,string label=null)
    {
        stepHint=message;
        point=destination;
        pointName=label;
        localPoint=Vector3.zero;
        if(!point)return;
        if(point.TryGetComponent<FactoryCarryable>(out var item))localPoint=item.LocalBounds.center;
        else if(point.TryGetComponent<Renderer>(out var surface))localPoint=point.InverseTransformPoint(surface.bounds.center);
    }
    void Desk(string hint)=>SetGoal(hint,interaction?interaction.Terminal:null,"控制电脑 · E");
    void TickGuide()
    {
        if(!walker.IsFirstPerson || walker.InteractionOpen || !line || !line.UsesPalletOrder)return;
        if(Keyboard.current?.hKey.wasPressedThisFrame==true){guideMode=(guideMode+1)%3;nextGuide=0;}
        if(Time.unscaledTime<nextGuide)return;
        nextGuide=Time.unscaledTime+.15f;
        SetGoal(null);
        if(guideMode==2 || NeedsMode || line.Finished || line.faults.AnyActive || (palletTransfer && palletTransfer.CanRecover))return;
        if(palletTransfer && palletTransfer.StepMode && palletTransfer.HasControl)
        {SetGoal("分段执行 · F9 进入下一段，F8 恢复连续运行");return;}
        if(!interaction)interaction=FindAnyObjectByType<FactoryPlayerInteraction>();
        if(!bench)bench=FindAnyObjectByType<FactoryFixtureBench>();
        var socket=bench?bench.TraySocket:null;
        var mounted=socket?socket.Occupant:null;
        bool cart=held && held.groundOnly;
        var payload=cart?held.Cargo:held;
        if(clampAction!=null){SetGoal("等待装卸完成，完成后可取走物品");return;}
        if(payload && payload.Kind==FactoryCarryable.ItemKind.RawMaterial)
        {
            if(payload.Operation>0){SetGoal("已领取成品 · Q 放下或切换槽位继续");return;}
            if(mounted && !mounted.HasCargo)SetGoal("指向空托盘，按 E 把原料装入托盘",mounted.transform,"装夹原料");
            else SetGoal("先切换空槽，将空托盘放在装夹台上",socket?socket.transform:null,"人工装夹台");
            return;
        }
        if(payload)
        {
            if(payload.IsFinishedPart || !payload.HasCargo)
            {
                SetGoal(cart?"Q 松开推车，选空槽并按 E 取下托盘":mounted?"装夹台已占用，请先腾出位置":
                    payload.IsFinishedPart?"放上装夹台，再瞄准成品按 E 卸料":"将空盘对准装夹台，按 E 放置",
                    cart?payload.transform:socket?socket.transform:null,cart?"取盘":"人工装夹台");
                return;
            }
            if(guideMode==1 && !payload.IsLoadSealed && warehouse)
            {
                SetGoal("对准绿色投影按 E 入库，入库后锁定原料",warehouse.GuidePoint(cart,false),"入库口");
                return;
            }
            var machine=line.RequiredStation(payload);
            if(line.IsPalletOrder && (!machine || machine.HasFault))
            {Desk("F → 订单管理 · "+(machine?"机床停用，请改派":"为已装夹工件指定机床"));return;}
            int area=machine && palletTransfer?palletTransfer.AreaOf(machine):1;
            SetGoal("前往 "+area+" 号区，对准投影按 E 交接"+(machine?" → "+machine.name:""),
                palletTransfer?palletTransfer.GuidePoint(area,cart):null,area+" 号区 · "+(cart?"停车位":"交接台"));
            return;
        }
        if(warehouse && warehouse.WaitingForPickup)
        {SetGoal(warehouse.DockHint,warehouse.GuidePoint(cart,true),"出库口");return;}
        if(!cart && mounted && mounted.IsFinishedPart)
        {SetGoal((selectedSlot<0?"选择空槽，":"")+"瞄准成品按 E 卸料领取",mounted.Cargo.transform,"领取成品");return;}
        FactoryCarryable empty=null,raw=null,loaded=null,finished=null;
        foreach(var item in line.RegisteredItems.Values)
        {
            if(!item || item.groundOnly || !item.CanPickUp)continue;
            if(item.Kind==FactoryCarryable.ItemKind.RawMaterial)
            {
                if(!item.MountedIn && item.Operation==0)Nearer(ref raw,item);
            }
            else if(item.IsFinishedPart)Nearer(ref finished,item);
            else if(item.HasCargo)Nearer(ref loaded,item);
            else Nearer(ref empty,item);
        }
        if(cart)
        {
            if(finished && finished.MountedIn && !finished.MountedIn.Owner)
                SetGoal("推空车到交接位，按 E 接回成品",finished.transform,"归盘位置");
            else if(warehouse && warehouse.StoredCount>0)Desk("F → 仓储管理 · 选择槽位出库，空车接盘");
            else SetGoal("Q 松手后可取盘，或推车去出库口等候",warehouse?warehouse.GuidePoint(true,true):null,"出库停车位");
            return;
        }
        if(!HandsEmpty)return;
        if(selectedSlot<0 && InventoryFull){SetGoal("物品栏已满 · 切换至已占用槽，按 Q 放下");return;}
        if(finished && !mounted){SetGoal("取回成品托盘，送至装夹台卸料",finished.transform,"取回成品盘");return;}
        if(loaded)
        {
            var station=line.RequiredStation(loaded);
            if(line.IsPalletOrder && (!station || station.HasFault) && (guideMode==0 || loaded.IsLoadSealed))
            {Desk("F → 订单管理 · 为工件选择可用机床");return;}
            SetGoal("瞄准托盘边缘按 E 取盘，可手送或装车",loaded.transform,"已装夹托盘");return;
        }
        if(warehouse && warehouse.StoredCount>0){Desk("F → 仓储管理 · 选中有货槽位并申请出库");return;}
        if(warehouse && warehouse.Busy){SetGoal("堆垛机转运中 · 等待到位");return;}
        if(line.IsPalletOrder && line.Dispatch.Next==null){SetGoal("等待加工和归盘 · F 查看各机床进度");return;}
        bool wantRaw=mounted && !mounted.HasCargo;
        for(int i=0;i<inventory.Length;i++)
        {
            var item=inventory[i];
            if(!item)continue;
            if(item.HasCargo || (wantRaw?item.Kind==FactoryCarryable.ItemKind.RawMaterial && item.Operation==0:
                item.Kind==FactoryCarryable.ItemKind.Tray)){SetGoal("按 "+(i+1)+" 取出"+item.InventoryLabel);return;}
        }
        var pick=wantRaw?raw:empty;
        if(pick)SetGoal((selectedSlot<0?"选择空槽，":"")+"瞄准"+(wantRaw?"原料":"空托盘")+"按 E 拾取",pick.transform,wantRaw?"原料":"空托盘");
        else Desk("请检查库存或待归还的托盘");
    }
    void Nearer(ref FactoryCarryable best,FactoryCarryable candidate)
    {
        if(!best || (candidate.transform.position-transform.position).sqrMagnitude<
            (best.transform.position-transform.position).sqrMagnitude)best=candidate;
    }

    void DrawGuide()
    {
        var view=walker.firstPersonCamera;
        if(!point || !view || !view.enabled || !line || line.Paused || line.Failed || Event.current.type!=EventType.Repaint)return;
        var world=point.TransformPoint(localPoint);
        float distanceTo=Vector3.Distance(view.transform.position,world);
        if(distanceTo<1.45f && (target || placementTarget))return;
        var projected=view.WorldToViewportPoint(world);
        var center=new Vector2(W,H)*.5f;
        var delta=new Vector2((projected.x-.5f)*W,(.5f-projected.y)*H);
        if(projected.z<=0)delta=new Vector2(delta.x<=0?W:-W,0);
        float ratio=Mathf.Max(1,Mathf.Max(Mathf.Abs(delta.x)/(center.x-384),Mathf.Abs(delta.y)/(center.y-227)));
        var pos=center+delta/ratio;
        bool edge=ratio>1;
        float pulse=.5f+.5f*Mathf.Sin(Time.unscaledTime*4);
        var glow=new Color(mint.r,mint.g,mint.b,.1f+pulse*.15f);
        if(!edge)
        {
            foreach(int x in signs)foreach(int y in signs)
            {
                float l=pos.x+x*31,t=pos.y+y*31;
                FactoryGUI.Fill(new Rect(l-(x>0?15:0),t-1,15,3),mint);
                FactoryGUI.Fill(new Rect(l-1,t-(y>0?15:0),3,15),mint);
            }
        }
        Vector2 arrow=edge?pos:pos-Vector2.up*(46+pulse*7);
        var old=GUI.matrix;
        float direction=edge?Mathf.Atan2(delta.y,delta.x)*Mathf.Rad2Deg-90:0;
        foreach(int sign in signs)
        {
            GUI.matrix=old*Matrix4x4.TRS(arrow,Quaternion.Euler(0,0,direction+sign*48),Vector3.one)*Matrix4x4.Translate(-arrow);
            FactoryGUI.Fill(new Rect(arrow.x-6,arrow.y-22,12,26),glow);
            FactoryGUI.Fill(new Rect(arrow.x-2,arrow.y-19,4,21),mint);
        }
        GUI.matrix=old;
        var tag=new Rect(pos.x-115,pos.y-(edge?63:101),230,32);
        FactoryGUI.Panel(tag);
        Label(tag,pointName+"   "+distanceTo.ToString("F1")+" m",17,true,mint);
    }
    static readonly int[] signs={-1,1};
}
