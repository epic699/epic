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
    enum Step { Clamp, Store, Dispatch, Machine, Return, Deliver }
    static readonly string[] stages={"装夹","入库","出库","加工","取回","交付"};
    Step currentStep;
    string guideJob;
    bool FullRoute=>guideMode==0 && warehouse;
    void DrawRoute()
    {
        Label(new Rect(337,28,226,26),guideJob??"",16,true,mint);
        for(int i=0;i<stages.Length;i++)
        {
            bool skipped=!FullRoute && (i==1 || i==2) && i!=(int)currentStep;
            bool selected=i==(int)currentStep && !line.Finished;
            var color=selected?mint:skipped?FactoryGUI.Muted:Color.white;
            float x=36+92*i;
            if(selected)FactoryGUI.Fill(new Rect(x,59,86,33),new Color(.13f,.32f,.30f,.90f));
            FactoryGUI.Fill(new Rect(x,90,86,selected?3:1),selected?mint:FactoryGUI.Muted);
            Label(new Rect(x,60,86,29),skipped?stages[i]+" · 跳过":(i+1)+"  "+stages[i],16,true,color);
        }
    }

    void FocusTray(FactoryCarryable tray)
    {
        guideJob=tray && tray.HasCargo?line.Dispatch?.Find(tray.Cargo)?.DisplayName:null;
        currentStep=!tray || !tray.HasCargo?Step.Clamp:tray.IsFinishedPart?Step.Return:
            FullRoute && !tray.IsLoadSealed?Step.Store:Step.Machine;
    }

    void TickGuide()
    {
        if(!walker.IsFirstPerson || walker.InteractionOpen || !line || !line.UsesPalletOrder)return;
        if(Keyboard.current?.hKey.wasPressedThisFrame==true){guideMode=(guideMode+1)%3;nextGuide=0;}
        if(Time.unscaledTime<nextGuide)return;
        nextGuide=Time.unscaledTime+.12f;
        UpdateGuide();
    }

    void UpdateGuide()
    {
        SetGoal(null);
        guideJob=null;
        if(line.Finished){currentStep=Step.Return;return;}
        if(guideMode==2 || line.faults.AnyActive || (palletTransfer && palletTransfer.CanRecover))return;
        currentStep=Step.Clamp;
        if(NeedsMode){SetGoal(ModePrompt);return;}
        if(!interaction)interaction=FindAnyObjectByType<FactoryPlayerInteraction>();
        if(!bench)bench=FindAnyObjectByType<FactoryFixtureBench>();
        var socket=bench?bench.TraySocket:null;
        var mounted=socket?socket.Occupant:null;
        var table=socket?socket.transform:null;
        bool cart=held && held.groundOnly;
        var payload=cart?held.Cargo:held;
        if(clampAction!=null)
        {
            if(mounted)FocusTray(mounted);
            SetGoal("等待装卸完成，完成后可取走物品");
            return;
        }
        if(payload && payload.Kind==FactoryCarryable.ItemKind.RawMaterial)
        {
            if(payload.IsFinishedPart && line.IsPalletOrder)
            {
                currentStep=Step.Deliver;
                var seat=line.Products.Free;
                if(seat)SetGoal("瞄准成品架任一空格按 E 上架交付",seat.transform,"成品交付架");
                else Desk("架已满 · F → 仓储管理 → 成品交付 → 整架发运");
                return;
            }
            if(payload.IsFinishedPart){SetGoal("自由演示 · Q 放下成品");return;}
            if(mounted && !mounted.HasCargo)SetGoal("瞄准空托盘按 E 装夹原料",mounted.transform,"装夹原料");
            else SetGoal("切换物品栏，将空盘放在装夹台上",table,"人工装夹台");
            return;
        }
        if(payload)
        {
            FocusTray(payload);
            if(FullRoute && payload.HasCargo && (payload.IsFinishedPart?!payload.ReturnedToStock:!payload.IsLoadSealed))
            {
                if(warehouse.Busy){SetGoal("堆垛机忙，等待本次转运结束再入库");return;}
                var reason=warehouse.DepositError(held);
                if(reason!=null){Desk(reason);return;}
                SetGoal(payload.IsFinishedPart?"成品回库 · 对准入库口投影按 E，等待上架":"对准入库口投影按 E · 入库后原料锁定",
                    warehouse.GuidePoint(cart,false),payload.IsFinishedPart?"成品回库":"入库口");
                return;
            }
            if(payload.IsFinishedPart || !payload.HasCargo)
            {
                SetGoal(cart?"Q 松开推车，选空槽后按 E 取下托盘":mounted?"装夹台已占用，请先腾出位置":
                    payload.IsFinishedPart?"对准装夹台按 E 放盘，再瞄准成品按 E 卸夹":"对准装夹台按 E 放下空盘",
                    cart?payload.transform:table,cart?"取盘":"人工装夹台");
                return;
            }
            var machine=line.RequiredStation(payload);
            if(line.IsPalletOrder && (!machine || machine.HasFault))
            {Desk("F → 订单派工 · "+(machine?"机床停用，请改派":"选中本工件，再点可用机床"));return;}
            int area=machine && palletTransfer?palletTransfer.AreaOf(machine):1;
            string task=payload.Operation>0?"转序":"上料";
            SetGoal(task+" · 到 "+area+" 号区对准投影按 E 交接"+(machine?" → "+machine.name:""),
                palletTransfer?palletTransfer.GuidePoint(area,cart):null,area+" 号区 · "+(cart?"停车位":"交接台"));
            return;
        }
        if(warehouse && (warehouse.WaitingForPickup || warehouse.LoadingCart))
        {
            FocusTray(warehouse.AtOutlet);
            bool finishedPart=warehouse.AtOutlet && warehouse.AtOutlet.IsFinishedPart;
            currentStep=finishedPart?Step.Return:Step.Dispatch;
            SetGoal(warehouse.LoadingCart?"正在移到推车上，等托盘固定后再推车":cart?"推到绿色停车位，按 E 接盘":
                (selectedSlot<0?"先选空槽，":"")+"瞄准盘沿按 E 取盘，或推空车到投影处接盘",
                warehouse.GuidePoint(cart,true),finishedPart?"出库口 · 取回成品":"出库口 · 接盘");
            return;
        }
        if(!cart && mounted && mounted.IsFinishedPart)
        {
            FocusTray(mounted);
            SetGoal((selectedSlot<0?"选择空槽，":"")+"瞄准成品按 E 卸夹领取",mounted.Cargo.transform,"领取成品");return;
        }
        if(warehouse && warehouse.Busy)
        {
            var moving=warehouse.MovingTray;
            FocusTray(moving);
            bool outbound=warehouse.Dispatching;
            bool product=moving && moving.IsFinishedPart;
            currentStep=product?Step.Return:outbound?Step.Dispatch:Step.Store;
            string action=outbound?" 正在出库，去出库口接盘":" 正在上架，到位后按 F 打开仓储管理";
            SetGoal((product?"成品 · ":"")+warehouse.DestinationName+action,
                outbound?warehouse.OutputPoint:moving?moving.transform:null,outbound?"出库口":"堆垛机转运");
            return;
        }
        if(warehouse && warehouse.RejectedTray)
        {
            FocusTray(warehouse.RejectedTray);
            SetGoal("入库未成功 · 取回退盘，核对库位后重试",warehouse.RejectedTray.transform,"入库退盘");
            return;
        }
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
        if(!held && line.IsPalletOrder && line.DeliveredCount>line.Products.Records.Count)
        {
            foreach(var ticket in line.Dispatch.Tickets)
            foreach(var job in ticket.Jobs)
            {
                if(!job.Claimed || job.Delivered || !job.Material)continue;
                currentStep=Step.Deliver;
                if(job.Material.IsStowed)SetGoal("切换到持有成品的槽位，前往成品架交付");
                else SetGoal("拾取未交付的成品，送往成品架",job.Material.transform,"待交付成品");
                return;
            }
        }
        var ready=finished && (!mounted || !mounted.HasCargo)?finished:loaded;
        if(ready)
        {
            FocusTray(ready);
            if(ready.IsFinishedPart && mounted && (!FullRoute || ready.ReturnedToStock))
            {
                SetGoal("先把装夹台上的空盘收到空槽，再取成品盘",mounted.transform,"腾出装夹台");
                return;
            }
            int area=palletTransfer?palletTransfer.ReturnArea(ready):0;
            var owner=ready.MountedIn?ready.MountedIn.Owner:null;
            if(cart && area!=0)
            {
                SetGoal("推至 "+area+" 号区停车位，按 E 接回托盘",palletTransfer.GuidePoint(area,true),"接盘车位");return;
            }
            if(owner && owner.groundOnly)
            {
                string next=ready.IsFinishedPart?(FullRoute && !ready.ReturnedToStock?"送回仓库":"前往装夹台"):
                    currentStep==Step.Store?"前往入库口":"准备派工送料";
                SetGoal("已装车 · 瞄准车架按 E 推车，"+next,owner.transform,"已装车");return;
            }
            if(ready.IsFinishedPart)
            {
                SetGoal("瞄准盘沿按 E 取回，"+(FullRoute && !ready.ReturnedToStock?"送回线边仓库":"送到装夹台"),
                    ready.transform,"取回成品盘");return;
            }
            var station=line.RequiredStation(ready);
            if(line.IsPalletOrder && (!station || station.HasFault) && currentStep==Step.Machine)
            {Desk("F → 订单派工 · 选择可用机床");return;}
            SetGoal((cart?"Q 松车，":"")+"瞄准盘沿按 E 取盘，"+(currentStep==Step.Store?"送至入库口":"送往工作区"),
                ready.transform,ready.Operation>0?"待转序":"已装夹托盘");return;
        }
        if(warehouse && warehouse.StoredCount>0)
        {
            for(int i=0;i<warehouse.SlotCount;i++)
            {
                var stored=warehouse.Stored(i);
                if(!stored)continue;
                FocusTray(stored);
                currentStep=stored.IsFinishedPart?Step.Return:Step.Dispatch;
                Desk("F → 仓储管理 → "+warehouse.Slot(i).name+" → 指定出库"+(warehouse.CanStart && !stored.IsFinishedPart && line.Dispatch?.Next!=null?" · 也可继续备料":""));
                return;
            }
        }
        if(!cart)
        {
            if(!HandsEmpty){SetGoal("前方空间不足，退开后再取出物品");return;}
            for(int i=0;i<inventory.Length;i++)
            {
                var item=inventory[i];
                if(!item || !item.HasCargo)continue;
                FocusTray(item);
                SetGoal("按 "+(i+1)+" 取出"+item.InventoryLabel+"，继续转运");return;
            }
        }
        if(palletTransfer && palletTransfer.GuideDelivery(out var tray,out var cnc,out int workArea))
        {
            FocusTray(tray);
            bool returning=!cnc || tray && tray.IsFinishedPart;
            currentStep=returning?Step.Return:Step.Machine;
            if(palletTransfer.WaitingForStep!=null){SetGoal("分段执行 · F9 进入下一段，F8 恢复连续运行");return;}
            bool cutting=cnc && cnc.State==FactoryStationState.Processing;
            string action=returning?"正在归盘，等待交接台释放":cnc.HasFault?"机床故障，等待退盘后改派":
                cutting?"加工中 "+Mathf.RoundToInt(cnc.progress*100)+"% · 等待机器人取盘":"机器人转运中 · F 查看机床状态";
            SetGoal((cnc?cnc.name+" · ":"")+action,returning?palletTransfer.GuidePoint(workArea,cart):cnc.frame,
                returning?workArea+" 号区 · 等待归盘":cnc.name);return;
        }
        if(cart){SetGoal("Q 松开推车，选择空槽，准备装夹原料");return;}
        if(selectedSlot<0 && InventoryFull){SetGoal("物品栏已满 · 切换到占用槽，按 Q 放下");return;}
        if(line.IsPalletOrder && line.Dispatch.Next==null){SetGoal("等待加工和归盘 · F 查看各机床进度");return;}
        bool wantRaw=mounted && !mounted.HasCargo;
        for(int i=0;i<inventory.Length;i++)
        {
            var item=inventory[i];
            if(!item)continue;
            if(wantRaw?item.Kind==FactoryCarryable.ItemKind.RawMaterial && item.Operation==0:
                item.Kind==FactoryCarryable.ItemKind.Tray){SetGoal("按 "+(i+1)+" 取出"+item.InventoryLabel);return;}
        }
        var pick=wantRaw?raw:empty;
        if(pick)SetGoal((selectedSlot<0?"选择空槽，":"")+"瞄准"+(wantRaw?"原料":"空托盘")+"按 E 拾取",pick.transform,wantRaw?"原料":"空托盘");
        else if(wantRaw && line.IsPalletOrder && line.SupplyDue>0)Desk("附近无可取原料 · F → 订单派工 → 向原料架补料");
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
