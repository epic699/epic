using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

// Front faces the aisle (+X). Local X runs left to right for the operator.
public sealed class FactoryFinishedRack : MonoBehaviour
{
    [Serializable] public class Delivery
    {
        public string code,item,machine;
        public int slot;
        public double time;
        public bool dispatched;
    }
    readonly List<Delivery> records=new List<Delivery>();
    public IReadOnlyList<Delivery> Records=>records;
    public readonly FactoryItemSocket[] Seats=new FactoryItemSocket[12];
    readonly TextMesh[] labels=new TextMesh[12];
    readonly Renderer[] strips=new Renderer[12];
    readonly List<Material> materials=new List<Material>();
    FactoryProductionLine line;
    Material steel,edge,dark,mint;
    int focus=-1;
    const float Pitch=.31f, Rise=.39f, Base=.47f;
    public int Count=>Seats.Count(s=>s && s.Occupant);
    public FactoryItemSocket Free=>Seats.FirstOrDefault(s=>s && !s.Occupant);

    Material Finish(Color color)
    {
        var mat=new Material(Shader.Find("Universal Render Pipeline/Lit")){color=color};
        materials.Add(mat);
        return mat;
    }
    void OnDestroy(){foreach(var mat in materials)if(mat)Destroy(mat);}
    Renderer Box(string id,Vector3 at,Vector3 size,Material mat,bool solid=true)
    {
        var obj=GameObject.CreatePrimitive(PrimitiveType.Cube);
        obj.name=id;
        obj.transform.SetParent(transform,false);
        obj.transform.localPosition=at;
        obj.transform.localScale=size;
        obj.GetComponent<BoxCollider>().enabled=solid;
        var r=obj.GetComponent<Renderer>();
        r.sharedMaterial=mat;
        return r;
    }
    TextMesh Sign(string text,Vector3 at,float size)
    {
        var obj=new GameObject("标识");
        obj.transform.SetParent(transform,false);
        obj.transform.localPosition=at;
        var label=obj.AddComponent<TextMesh>();
        label.fontSize=64;label.characterSize=size;label.anchor=TextAnchor.MiddleCenter;
        label.alignment=TextAlignment.Center;label.color=Color.white;label.text=text;
        return label;
    }
    public void Build(FactoryProductionLine owner)
    {
        line=owner;
        transform.SetPositionAndRotation(new Vector3(-3.01f,0,-11.02f),Quaternion.Euler(0,-90,0));
        steel=Finish(new Color(.19f,.25f,.29f));
        edge=Finish(new Color(.42f,.51f,.55f));
        dark=Finish(new Color(.075f,.12f,.14f));
        mint=Finish(FactoryGUI.Accent);
        foreach(float x in new[]{-.65f,.65f})
        foreach(float z in new[]{-.165f,.165f})
        {
            Box("框架",new Vector3(x,.855f,z),new Vector3(.045f,1.71f,.045f),steel);
            Box("底脚",new Vector3(x,.024f,z),new Vector3(.085f,.048f,.085f),dark);
        }
        Box("背板",new Vector3(0,.96f,.185f),new Vector3(1.28f,1.34f,.025f),steel);
        Box("顶牌",new Vector3(0,1.635f,-.168f),new Vector3(1.3f,.15f,.05f),dark);
        Box("标记",new Vector3(-.59f,1.635f,-.196f),new Vector3(.028f,.094f,.005f),mint,false);
        Sign("FG   /   FINISHED PARTS",new Vector3(0,1.635f,-.198f),.011f);
        for(int i=0;i<12;i++)
        {
            float x=(i%4-1.5f)*Pitch,y=Base+i/4*Rise;
            if(i%4==0)Box("层板",new Vector3(0,y-.04f,0),new Vector3(1.26f,.06f,.38f),edge);
            Box("定位垫",new Vector3(x,y-.005f,0),new Vector3(.26f,.01f,.29f),dark);
            strips[i]=Box("状态条",new Vector3(x,y-.04f,-.197f),new Vector3(.303f,.061f,.016f),steel,false);
            labels[i]=Sign($"FG  {i+1:00}",new Vector3(x,y-.04f,-.208f),.0065f);
            var seat=new GameObject($"成品位 {i+1:00}").transform;
            seat.SetParent(transform,false);
            seat.localPosition=new Vector3(x,y,0);
            Seats[i]=seat.gameObject.AddComponent<FactoryItemSocket>();
            Seats[i].ConfigureOutput(i+1);
        }
    }
    public int Aim(Ray ray,Collider hit,float reach)
    {
        var local=new Ray(transform.InverseTransformPoint(ray.origin),transform.InverseTransformDirection(ray.direction));
        if(local.direction.z<=.01f)return -1;
        float t=(-.21f-local.origin.z)/local.direction.z;
        if(t<0 || t>reach)return -1;
        if(hit && !hit.transform.IsChildOf(transform) && hit.Raycast(ray,out var obstacle,t))return -1;
        var p=local.GetPoint(t);
        int col=Mathf.FloorToInt(p.x/Pitch+2),row=Mathf.FloorToInt((p.y-Base+.08f)/Rise);
        return col<0||col>3||row<0||row>2?-1:row*4+col;
    }
    public void Focus(int index)
    {
        if(focus==index)return;
        int before=focus;focus=index;
        if(before>=0)Paint(before);
        if(index>=0)Paint(index);
    }
    void Paint(int i)
    {
        bool occupied=Seats[i].Occupant;
        strips[i].sharedMaterial=occupied||focus==i?mint:steel;
        labels[i].color=occupied||focus==i?Color.black:Color.white;
        labels[i].text=occupied?line.Dispatch.Find(Seats[i].Occupant).Code:$"FG  {i+1:00}";
    }
    public bool Place(int index,FactoryCarryable item,string source="Player:E")
    {
        var job=line.Dispatch.Find(item);
        if(index<0||index>=12||!line.Running||line.Paused||line.Failed||!item||!item.IsHeld||
            job==null||!job.Claimed||job.Suspended||job.Delivered||!item.IsFinishedPart||Seats[index].Occupant)return false;
        var seat=Seats[index];
        var receipt=line.Commands.Submit("DeliverFinished",source,job.Code);
        if(!receipt.Accepted)return false;
        bool mounted=seat.TryMount(item);
        if(!line.Commands.Complete(receipt,mounted?seat.Readback(item,line):"成品未上架"))return false;
        job.Delivered=true;
        var row=new Delivery{code=job.Code,item=item.ItemId,slot=index+1,time=line.Simulation.Now,
            machine=job.Station?job.Station.name:"—"};
        records.Add(row);
        Paint(index);
        line.Record("FinishedStored",source,job.Code,JsonUtility.ToJson(row));
        line.ConfirmDelivery();
        return true;
    }
    public void DispatchBatch()
    {
        if(!line.Running||line.Failed||line.Paused||Count!=12||records.Count>=line.Target||
            Seats.Any(s=>s.Readback(s.Occupant,line)!=null))return;
        var cmd=line.Commands.Submit("ShipFinished","OriginalComputer","FG");
        if(!cmd.Accepted)return;
        for(int i=0;i<Seats.Length;i++)
        {
            var item=Seats[i].Occupant;
            if(!item.ShipFinished()){line.Commands.Complete(cmd,"出库登记失败");return;}
            var row=records.Last(r=>r.item==item.ItemId);
            row.dispatched=true;
            line.Record("FinishedShipped","OriginalComputer",row.code,JsonUtility.ToJson(row));
            Paint(i);
        }
        line.Commands.Complete(cmd,Count==0?null:"成品架未清空");
    }
}
