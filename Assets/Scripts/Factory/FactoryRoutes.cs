using System;
using System.Linq;
using UnityEngine;

// Machine numbers in the resource are the one-based numbers on the console.
[Serializable] internal sealed class FactoryRoutes
{
    [Serializable] internal class Step { public float seconds=0; public int[] machines=null; }
    [Serializable] internal class Product { public string name=null; public Step[] steps=null; }
    public Product[] products=null;
    public float[] extraSeconds=null;
    static FactoryRoutes current;
    public static FactoryRoutes Load()
    {
        if(current!=null)return current;
        var file=Resources.Load<TextAsset>("FactoryRoutes");
        var data=file?JsonUtility.FromJson<FactoryRoutes>(file.text):null;
        if(data?.products?.Length!=3 || data.extraSeconds?.Length!=7 ||
            data.extraSeconds.Any(x=>!(x>=0 && x<=3600)) ||
            data.products.Any(p=>p==null || string.IsNullOrWhiteSpace(p.name) ||
                p.steps==null || p.steps.Length<1 || p.steps.Length>3 ||
                p.steps.Any(s=>s==null || !(s.seconds>0 && s.seconds<=86400) ||
                    s.machines==null || s.machines.Length==0 || s.machines.Any(m=>m<1 || m>7))))
            throw new FormatException("请检查 FactoryRoutes.json 的产品、工时与候选机床");
        return current=data;
    }
    public static Product For(FactoryDispatch.Job job)=>Load().products[FactoryRouteDemo.TypeOf(job)];

    // Closed surfaces of revolution in the original finished part's local envelope.
    static readonly Mesh[] models=new Mesh[3];
    public static void Shape(GameObject visual,int type)
    {
        if(!visual)return;
        var filter=visual.GetComponentInChildren<MeshFilter>();
        if(!filter || !filter.sharedMesh)return;
        if(models[type]){filter.sharedMesh=models[type];return;}
        var b=filter.sharedMesh.bounds;
        Vector2[] rings=type==0?
            new Vector2[]{new(-1,0),new(-1,.56f),new(-.4f,.56f),new(-.4f,1),new(.25f,1),new(.25f,.75f),new(1,.75f),new(1,0)}:
            type==1?new Vector2[]{new(-1,.55f),new(-1,1),new(1,1),new(1,.55f),new(-1,.55f)}:
            new Vector2[]{new(-1,0),new(-1,1),new(-.72f,1),new(-.72f,.48f),new(.72f,.48f),new(.72f,1),new(1,1),new(1,0)};
        const int n=48;
        var v=new System.Collections.Generic.List<Vector3>();
        var triangles=new System.Collections.Generic.List<int>();
        Vector3 Point(Vector2 p,int k)
        {
            float a=k*2*Mathf.PI/n;
            return b.center+Vector3.Scale(b.extents,new Vector3(p.x,p.y*Mathf.Cos(a),p.y*Mathf.Sin(a)));
        }
        for(int i=1;i<rings.Length;i++)
        for(int j=0;j<n;j++)
        {
            int a=v.Count;
            v.Add(Point(rings[i-1],j));v.Add(Point(rings[i-1],j+1));
            v.Add(Point(rings[i],j+1));v.Add(Point(rings[i],j));
            if(rings[i-1].y>0)triangles.AddRange(new[]{a,a+1,a+2});
            if(rings[i].y>0)triangles.AddRange(new[]{a,a+2,a+3});
        }
        var mesh=new Mesh{name="Factory product "+type};
        mesh.SetVertices(v);mesh.SetTriangles(triangles,0);mesh.RecalculateNormals();mesh.RecalculateBounds();
        filter.sharedMesh=models[type]=mesh;
    }
}
