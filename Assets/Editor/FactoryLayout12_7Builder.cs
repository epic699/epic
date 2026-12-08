using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class FactoryLayout12_7Builder
{
    public const string ScenePath="Assets/Scenes/FactoryLayout12_7.unity";
    static string Key(string name)=>Regex.Replace(name.ToLowerInvariant(),"[^a-z0-9]","");
    static Bounds BoundsOf(GameObject item){var renderers=item.GetComponentsInChildren<Renderer>();var bounds=renderers[0].bounds;foreach(var r in renderers)bounds.Encapsulate(r.bounds);return bounds;}
    static Transform Find(Transform root,string name)=>root.GetComponentsInChildren<Transform>(true).First(t=>t.name==name);
    static void Layers(GameObject root,int layer){foreach(var t in root.GetComponentsInChildren<Transform>(true))t.gameObject.layer=layer;}
    static Material steel;
    static GameObject Box(string name,Transform parent,Vector3 position,Vector3 size)
    {
        var go=GameObject.CreatePrimitive(PrimitiveType.Cube);go.name=name;go.transform.SetParent(parent,true);go.transform.position=position;go.transform.localScale=size;go.layer=8;go.GetComponent<Renderer>().sharedMaterial=steel;return go;
    }
    static Transform Table(string name,Transform parent,Vector3 position,float top)
    {
        var root=new GameObject(name).transform;root.SetParent(parent,true);root.position=new Vector3(position.x,0,position.z);
        Box("桌面",root,new Vector3(position.x,top-.04f,position.z),new Vector3(1.5f,.08f,1.8f));
        foreach(int x in new[]{-1,1})foreach(int z in new[]{-1,1})Box("支腿",root,new Vector3(position.x+x*.57f,(top-.08f)*.5f,position.z+z*.7f),new Vector3(.06f,top-.08f,.06f));
        return root;
    }
    [MenuItem("EPIC/生成12.7三单元产线")]
    public static void Build()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode)throw new Exception("Exit Play mode before building the layout.");
        if(AssetDatabase.IsValidFolder("Assets/Preview12_7") && !AssetDatabase.IsValidFolder("Assets/Layout12_7"))AssetDatabase.MoveAsset("Assets/Preview12_7","Assets/Layout12_7");
        var legacy=EditorSceneManager.OpenScene("Assets/Scenes/FactoryLayout.unity");
        var original=UnityEngine.Object.FindFirstObjectByType<FactoryProductionLine>();var sourceMover=original.mover;var sourceStation=original.stations[0];
        var oldMachine=sourceStation.machine;var oldCabinet=Find(oldMachine.transform,"37-4532-DEF");
        var baseShapes=sourceMover.carriage.GetComponentsInChildren<Renderer>().Where(r=>!r.transform.IsChildOf(sourceMover.robot.transform)).ToArray();
        var machineKeys=oldMachine.GetComponentsInChildren<MeshFilter>().Select(m=>Key(m.name)).ToArray();
        var oldComputer=GameObject.Find("临时11.7").transform.Find("Cube.007");var oldDesk=GameObject.Find("临时11.7").transform.Find("Cube.010");
        var oldWalker=UnityEngine.Object.FindFirstObjectByType<FirstPersonWalker>();var oldAudio=original.GetComponent<FactoryMachiningAudio>();
        var scene=EditorSceneManager.OpenScene("Assets/Scenes/12.7整体布局预览.unity",OpenSceneMode.Additive);SceneManager.SetActiveScene(scene);
        var imported=scene.GetRootGameObjects().Single(g=>g.name=="12.7 原始整体布局");
        foreach(var go in scene.GetRootGameObjects().Where(g=>g.GetComponent<LayoutPatchPreviewCamera>() || g.name.StartsWith("PreviewLabel")))UnityEngine.Object.DestroyImmediate(go);
        var meshes=imported.GetComponentsInChildren<MeshRenderer>();var transforms=imported.GetComponentsInChildren<Transform>();
        var rawRobots=transforms.Where(t=>t.name.StartsWith("Robot_Arm__Click_to_Grab_")).OrderBy(t=>t.position.x<0?0:1).ThenBy(t=>t.position.z).ToArray();
        var panels=meshes.Where(r=>r.name.StartsWith("PENDANT_BODY")).OrderBy(r=>r.transform.position.x<0?0:1).ThenBy(r=>r.transform.position.z).ToArray();
        var cabinets=meshes.Where(r=>Regex.IsMatch(r.name,@"^_37_4532_DEF(_\d+)?$")).ToArray();
        if(rawRobots.Length!=3 || panels.Length!=7)throw new Exception("Expected seven machines and three robots.");
        var root=new GameObject("三单元生产控制");var line=root.AddComponent<FactoryProductionLine>();line.importedLayout=true;line.directStockPickup=true;line.faultsEnabled=false;line.Target=12;line.treads=Array.Empty<Transform>();
        line.faults=root.AddComponent<FactoryFaultManager>();root.AddComponent<DirectFactoryControls>().line=line;
        var audio=root.AddComponent<FactoryMachiningAudio>();audio.line=line;audio.machiningLoop=oldAudio.machiningLoop;
        line.partsRoot=new GameObject("在制与成品").transform;line.partsRoot.SetParent(root.transform,false);
        var templates=new GameObject("工件模板").transform;templates.SetParent(root.transform,false);
        line.blankTemplate=UnityEngine.Object.Instantiate(original.blankTemplate,templates);line.blankTemplate.name="毛坯模板";line.blankTemplate.SetActive(false);
        line.shaftTemplate=UnityEngine.Object.Instantiate(original.shaftTemplate,templates);line.shaftTemplate.name="阶梯轴模板";line.shaftTemplate.SetActive(false);
        line.blankRotation=original.blankRotation;line.outputRotation=original.outputRotation;
        var dummy=new GameObject("机器人模板物体");dummy.transform.SetParent(templates,false);var dummyBody=dummy.AddComponent<Rigidbody>();dummyBody.isKinematic=true;
        steel=new Material(Shader.Find("Universal Render Pipeline/Lit"));steel.color=new Color(.20f,.27f,.30f);steel.SetFloat("_Metallic",.4f);steel.SetFloat("_Smoothness",.32f);
        AssetDatabase.CreateAsset(steel,"Assets/Layout12_7/Materials/CellSteel.mat");
        var camera=UnityEngine.Object.Instantiate(sourceMover.robot.viewCamera.gameObject).GetComponent<Camera>();camera.name="产线全景相机";camera.tag="MainCamera";
        var view=camera.GetComponent<FactoryLayoutView>();camera.enabled=true;
        var moverList=new List<FactoryRobotExecutor>();var stationList=new List<FactoryMachineStation>();var outputList=new List<Transform>();
        var railMeshes=meshes.Where(r=>r.name.StartsWith("HGR45")).ToArray();
        int hiddenBase=0,hiddenMachines=0;
        foreach(var raw in rawRobots)
        {
            foreach(var renderer in meshes.Where(m=>m.gameObject.activeSelf && !m.transform.IsChildOf(raw)))
            {
                bool match=baseShapes.Any(source=>
                {
                    if(Vector3.Distance(source.bounds.size,renderer.bounds.size)>.035f)return false;
                    var offset=source.bounds.center-sourceMover.robot.transform.position;
                    return Vector3.Distance(renderer.bounds.center,raw.position+offset)<.05f || Vector3.Distance(renderer.bounds.center,raw.position+Quaternion.Euler(0,180,0)*offset)<.05f;
                });
                if(match){renderer.gameObject.SetActive(false);hiddenBase++;}
            }
            raw.gameObject.SetActive(false);
        }
        foreach(var renderer in meshes)
        {
            string key=Key(renderer.name);
            if(machineKeys.Any(k=>key==k || (key.StartsWith(k) && Regex.IsMatch(key.Substring(k.Length),@"^\d+$")))){renderer.gameObject.SetActive(false);hiddenMachines++;}
        }
        for(int cell=0;cell<3;cell++)
        {
            var raw=rawRobots[cell];float x=raw.position.x;bool negative=x<0;float facing=negative?180:0;Quaternion turn=Quaternion.Euler(0,facing,0);
            var unit=new GameObject("单元 "+(cell+1)).transform;unit.SetParent(root.transform,true);
            var guides=railMeshes.Where(r=>Mathf.Abs(r.bounds.center.x-x)<.45f && (negative || (cell==1?r.bounds.center.z<9.7f:r.bounds.center.z>9.7f))).ToArray();
            float start=guides.Min(r=>r.bounds.min.z)+.5f,end=guides.Max(r=>r.bounds.max.z)-.5f;
            var carriage=UnityEngine.Object.Instantiate(sourceMover.carriage.gameObject).transform;carriage.name="单元滑台 "+(cell+1);carriage.SetParent(unit,true);carriage.localScale=sourceMover.carriage.lossyScale;
            var robot=carriage.GetComponentInChildren<RobotGrabController>();
            carriage.rotation=turn*sourceMover.carriage.rotation;carriage.position=raw.position-turn*(sourceMover.robot.transform.position-sourceMover.carriage.position);
            Layers(carriage.gameObject,9);robot.item=dummyBody;robot.viewCamera=camera;robot.externalControl=true;robot.machiningCycle=null;
            var railFrame=new GameObject("轨道坐标与行程").transform;railFrame.SetParent(unit,true);railFrame.position=new Vector3(carriage.position.x,carriage.position.y,start);
            var mover=unit.gameObject.AddComponent<FactoryRobotExecutor>();EditorUtility.CopySerialized(sourceMover,mover);
            mover.line=line;mover.cellWorkflow=true;mover.cellId=cell+1;mover.robot=robot;mover.carriage=carriage;mover.railFrame=railFrame;mover.MinRail=0;mover.MaxRail=end-start;mover.RailPosition=railFrame.InverseTransformPoint(carriage.position).z;mover.FacingYaw=0;mover.outputAtRailEnd=false;mover.tieredOutput=false;
            mover.entryRotation=turn*sourceMover.entryRotation;mover.transportPoint=turn*sourceMover.transportPoint;
            var shaftMesh=original.shaftTemplate.GetComponentInChildren<MeshFilter>();var extents=shaftMesh.sharedMesh.bounds.extents;
            Vector3 axis=extents.x>extents.y && extents.x>extents.z?Vector3.right:extents.y>extents.z?Vector3.up:Vector3.forward;
            mover.outputRotation=Quaternion.FromToRotation(shaftMesh.transform.TransformDirection(axis),Vector3.forward)*original.shaftTemplate.transform.rotation;
            var localPanels=panels.Where(p=>negative?p.transform.position.x<0:p.transform.position.x>0 && (cell==1?p.transform.position.z<10:p.transform.position.z>=10)).ToArray();
            foreach(var panel in localPanels)
            {
                var cabinet=cabinets.OrderBy(c=>Vector3.Distance(c.transform.position,panel.transform.position)).First();
                Vector3 from=Find(oldMachine.transform,"PENDANT BODY").position-oldCabinet.position;from.y=0;Vector3 to=panel.transform.position-cabinet.transform.position;to.y=0;Quaternion rotation=Quaternion.FromToRotation(from,to);Vector3 shift=cabinet.transform.position-rotation*oldCabinet.position;
                var machineObject=UnityEngine.Object.Instantiate(oldMachine.gameObject);machineObject.name="CNC "+(stationList.Count+1).ToString("D2");machineObject.transform.SetParent(unit,true);machineObject.transform.localScale=oldMachine.transform.lossyScale;machineObject.transform.SetPositionAndRotation(rotation*oldMachine.transform.position+shift,rotation*oldMachine.transform.rotation);
                var machine=machineObject.GetComponent<MachineOperationController>();machine.robot=robot;machine.independentWorkflow=true;machine.relativeMotion=true;
                Vector3 Local(Vector3 point)=>machine.transform.InverseTransformPoint(rotation*point+shift);
                machine.doorClosed=Local(oldMachine.doorClosed);machine.doorOpen=Local(oldMachine.doorOpen);machine.doorClearance=Local(oldMachine.doorClearance);machine.carriageLoading=Local(oldMachine.carriageLoading);machine.carriageProcessing=Local(oldMachine.carriageProcessing);machine.toolRest=Local(oldMachine.toolRest);machine.toolLoading=Local(oldMachine.toolLoading);
                var frame=new GameObject("上料与撤离挂点").transform;frame.SetParent(machine.transform,true);frame.SetPositionAndRotation(rotation*sourceStation.frame.position+shift,rotation*sourceStation.frame.rotation);
                var station=machineObject.AddComponent<FactoryMachineStation>();EditorUtility.CopySerialized(sourceStation,station);station.id=stationList.Count;station.executor=mover;station.machine=machine;station.frame=frame;station.line=line;station.Part=null;station.State=FactoryStationState.Idle;station.StartedCount=station.CompletedCount=0;
                station.spindle=machine.transform.Find(AnimationUtility.CalculateTransformPath(sourceStation.spindle,oldMachine.transform));station.railPosition=mover.Coordinate(station.Point(station.loadPoint));Layers(machineObject,8);stationList.Add(station);
            }
            int quota=negative?6:3;float side=negative?-1:1;
            float workZ=stationList.Where(s=>s.executor==mover).Select(s=>s.Point(s.loadPoint).z).OrderBy(z=>z).Take(2).Average();
            var input=Table("单元上下料台",unit,new Vector3(x+side*1.2f,0,workZ),1.1f);mover.inputRoot=input;
            for(int i=0;i<quota;i++)
            {
                var marker=new GameObject("库存原料").transform;marker.SetParent(input,true);marker.position=new Vector3(x+side*(i%2==0?1.45f:1.7f),1.1f,input.position.z+(i/2-(quota>3?1:0))*.28f);marker.rotation=line.blankRotation;
                var sample=UnityEngine.Object.Instantiate(line.blankTemplate,marker);sample.transform.localPosition=Vector3.zero;sample.transform.localRotation=Quaternion.identity;sample.SetActive(true);marker.position+=Vector3.up*(1.102f-BoundsOf(sample).min.y);UnityEngine.Object.DestroyImmediate(sample);
            }
            var output=input;var slots=new List<Transform>();
            for(int i=0;i<quota;i++){var slot=new GameObject("成品落位 "+(i+1)).transform;slot.SetParent(output,true);slot.position=new Vector3(x+side*(i%2==0?.7f:1.0f),1.1f,output.position.z+(i/2-(quota>3?1:0))*.52f);slots.Add(slot);outputList.Add(slot);}
            mover.cellOutputs=slots.ToArray();moverList.Add(mover);
            var clearance=unit.gameObject.AddComponent<FactoryClearance>();clearance.line=line;clearance.executor=mover;
            // Fill only short joints inside this cell; the separation between cells stays clear.
            foreach(bool right in new[]{false,true})
            {
                var row=guides.Where(g=>(g.bounds.center.x>x)==right).OrderBy(g=>g.bounds.min.z).ToArray();
                for(int i=1;i<row.Length;i++)if(row[i].bounds.min.z-row[i-1].bounds.max.z>.002f)
                {
                    var a=row[i-1].bounds;var b=row[i].bounds;Box("导轨接缝",unit,new Vector3((a.center.x+b.center.x)*.5f,(a.center.y+b.center.y)*.5f,(a.max.z+b.min.z)*.5f),new Vector3(.03f,.025f,b.min.z-a.max.z));
                }
            }
        }
        line.movers=moverList.ToArray();line.mover=line.movers[0];line.stations=stationList.ToArray();line.outputSlots=outputList.ToArray();
        foreach(var renderer in imported.GetComponentsInChildren<MeshRenderer>())
        {
            renderer.gameObject.layer=8;var mesh=renderer.GetComponent<MeshFilter>();if(mesh && mesh.sharedMesh && !renderer.GetComponent<Collider>())renderer.gameObject.AddComponent<MeshCollider>().sharedMesh=mesh.sharedMesh;
        }
        var controlDesk=new GameObject("原电脑操作台").transform;Vector3 deskShift=new Vector3(0,oldDesk.GetComponent<Renderer>().bounds.center.y,-7)-oldDesk.GetComponent<Renderer>().bounds.center;
        var computer=UnityEngine.Object.Instantiate(oldComputer,controlDesk,true);computer.name=oldComputer.name;computer.localScale=oldComputer.lossyScale;computer.position+=deskShift;var desk=UnityEngine.Object.Instantiate(oldDesk,controlDesk,true);desk.name=oldDesk.name;desk.localScale=oldDesk.lossyScale;desk.position+=deskShift;
        var walker=UnityEngine.Object.Instantiate(oldWalker.gameObject).GetComponent<FirstPersonWalker>();walker.name="第一人称操作员";walker.overviewCamera=camera;walker.overviewControl=view;walker.startInFirstPerson=false;
        walker.transform.position=new Vector3(2,0,-7);walker.transform.rotation=Quaternion.Euler(0,-90,0);var interaction=walker.GetComponent<FactoryPlayerInteraction>();if(!interaction)interaction=walker.gameObject.AddComponent<FactoryPlayerInteraction>();interaction.terminalAnchor=computer;interaction.deskAnchor=desk;
        view.rawTarget=line.mover.inputRoot;view.outputTarget=line.mover.cellOutputs[0];
        EditorSceneManager.CloseScene(legacy,true);SceneManager.SetActiveScene(scene);EditorSceneManager.SaveScene(scene,ScenePath);AssetDatabase.SaveAssets();
        Directory.CreateDirectory("ValidationReports");File.WriteAllText("ValidationReports/layout-12-7-build.txt","Machines="+line.stations.Length+" Robots="+line.movers.Length+" Stock=12 Outputs="+line.outputSlots.Length+" Replaced machine meshes="+hiddenMachines+" Replaced base meshes="+hiddenBase);
        Debug.Log("[Layout integration] built "+ScenePath+" machines="+line.stations.Length+" robots="+line.movers.Length);
    }
    public static void BuildBatch(){Build();EditorApplication.Exit(0);}
    public static void BuildAndCalibrate(){Build();FactoryLayout12_7Validation.Calibrate();}
}
