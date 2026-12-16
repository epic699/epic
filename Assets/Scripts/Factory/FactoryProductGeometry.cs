using System.Collections.Generic;
using UnityEngine;

// Profiles are fractions of the existing blank, with its seating and pickup
// envelope preserved. Axis is the source blank's local Z.
public sealed class FactoryProductGeometry : MonoBehaviour
{
    Mesh mesh;
    Material finish;
    public int Stage {get;private set;}
    public int Family {get;private set;}

    public void Build(Bounds blank,int family,int stage)
    {
        Family=family;Stage=stage;
        if(mesh)Destroy(mesh);
        if(!finish)
        {
            finish=new Material(Shader.Find("Universal Render Pipeline/Lit"));
            finish.color=new Color(.60f,.66f,.70f);
            finish.SetFloat("_Metallic",.78f);
            finish.SetFloat("_Smoothness",.62f);
        }
        // Points follow the section from the lower axis, along the outer
        // wall and back to the upper axis. Narrow lands retain the blank ends.
        Vector2[] profile;
        if(stage==1)
            profile=family==0?P(0,0, .67f,0, .72f,.03f, .72f,.66f, .94f,.68f, 1,.71f, 1,.97f, .94f,1, 0,1):
                family==1?P(0,0, .94f,0, 1,.03f, 1,.97f, .94f,1, 0,1):
                P(0,0, .72f,0, .77f,.03f, .77f,.27f, 1,.29f, 1,.60f, .77f,.63f, .77f,.97f, .72f,1, 0,1);
        else if(family==0)
            profile=P(0,0, .42f,0, .47f,.025f, .47f,.25f, .43f,.27f, .43f,.31f, .66f,.33f, .66f,.62f, .61f,.64f, .61f,.68f, .91f,.70f, .96f,.73f, .96f,.84f, .52f,.86f, .52f,.97f, .47f,1, 0,1);
        else if(family==1)
            // Annular end recess around a locating boss, leaving a solid
            // central lifting land at each end.
            profile=P(0,0, .31f,0, .31f,.13f, .61f,.13f, .61f,.035f, .67f,0, .94f,0, 1,.035f, 1,.18f, .85f,.21f, .85f,.79f, 1,.82f, 1,.965f, .94f,1, .67f,1, .61f,.965f, .61f,.87f, .31f,.87f, .31f,1, 0,1);
        else
            profile=P(0,0, .43f,0, .48f,.03f, .48f,.28f, .93f,.30f, 1,.34f, 1,.43f, .93f,.47f, .48f,.49f, .48f,.74f, .40f,.76f, .40f,.81f, .48f,.83f, .48f,.97f, .43f,1, 0,1);
        var vertices=new List<Vector3>();
        var normals=new List<Vector3>();
        var uv=new List<Vector2>();
        var indices=new List<int>();
        const int sides=80;
        for(int row=0;row<profile.Length-1;row++)
        {
            var a=profile[row];var b=profile[row+1];
            float radius=Mathf.Min(blank.extents.x,blank.extents.y);
            float dr=(b.x-a.x)*radius,dz=(b.y-a.y)*blank.size.z;
            float length=Mathf.Sqrt(dr*dr+dz*dz);
            for(int i=0;i<=sides;i++)
            {
                float t=i*(2*Mathf.PI/sides);
                var axis=new Vector3(Mathf.Cos(t),Mathf.Sin(t),0);
                foreach(var p in new[]{a,b})
                {
                    vertices.Add(blank.center+axis*(p.x*radius)+Vector3.forward*((p.y-.5f)*blank.size.z));
                    normals.Add((axis*dz-Vector3.forward*dr)/length);
                    uv.Add(new Vector2((float)i/sides,p.y));
                }
                if(i==sides)continue;
                int n=vertices.Count-2;
                indices.AddRange(new[]{n,n+2,n+1,n+1,n+2,n+3});
            }
        }
        mesh=new Mesh{name="工件 "+family+" OP"+stage};
        mesh.SetVertices(vertices);mesh.SetNormals(normals);mesh.SetUVs(0,uv);mesh.SetTriangles(indices,0);
        mesh.RecalculateBounds();
        var filter=GetComponent<MeshFilter>();
        if(!filter)filter=gameObject.AddComponent<MeshFilter>();
        filter.sharedMesh=mesh;
        var renderer=GetComponent<MeshRenderer>();
        if(!renderer)renderer=gameObject.AddComponent<MeshRenderer>();
        renderer.sharedMaterial=finish;
    }
    static Vector2[] P(params float[] pairs)
    {
        var points=new Vector2[pairs.Length/2];
        for(int i=0;i<points.Length;i++)points[i]=new Vector2(pairs[2*i],pairs[2*i+1]);
        return points;
    }
    void OnDestroy(){if(mesh)Destroy(mesh);if(finish)Destroy(finish);}
}
