using System;
using System.IO;
using UnityEditor;
using UnityEngine;

// Preview offsets always use the original rig, even after the idle pose is saved.
public sealed class FactoryRobotPoseWindow : EditorWindow
{
    [Serializable]
    sealed class PoseDraft
    {
        public string pose;
        public float[] degrees;
        public Quaternion[] localRotations;
    }

    static readonly string[] Names={"待机","空载移动","负载转运"};
    static readonly string[] Keys={"Idle","Empty","Loaded"};
    static readonly string[] Labels={"J1  转台","J2  大臂","J3  肘部","J4  前臂旋转","J5  腕部俯仰","J6  夹爪旋转"};
    static readonly float[][] Examples={
        new float[]{0,-25,36,0,-11,0},
        new float[]{0,-35,25,0,10,0},
        new float[]{11,-43,19,25.42f,22.14f,68.77f}
    };
    static string PathFor(int i)=>"Assets/Settings/RobotPose_"+Keys[i]+".json";

    [SerializeField] int slot;
    [SerializeField] float[] angles;
    [SerializeField] float yaw=-16,pitch=8,zoom=1;
    [SerializeField] bool showWristAxis;
    readonly Vector3[] pivots=new Vector3[6];
    readonly Matrix4x4[] corrections=new Matrix4x4[7];
    RobotGrabController robot;
    MeshRenderer[] parts;
    int[] depth;
    Transform gripLand;
    MeshRenderer[] trayParts;
    float fingerGap;
    bool inspectContact;
    PreviewRenderUtility preview;
    Matrix4x4 tool;
    string notice;

    [MenuItem("EPIC/机械臂姿势工作台")]
    public static void Open()
    {
        var w=GetWindow<FactoryRobotPoseWindow>(true,"机械臂姿势工作台");
        w.minSize=new Vector2(490,650);
        w.Show();
        w.Focus();
    }

    void OnEnable()
    {
        if(angles==null || angles.Length!=18)
        {
            angles=new float[18];
            for(int i=0;i<3;i++)Load(i);
        }
        EditorApplication.playModeStateChanged+=ChangeMode;
    }
    void OnDisable()
    {
        EditorApplication.playModeStateChanged-=ChangeMode;
        Release();
    }
    void ChangeMode(PlayModeStateChange state){Release();Repaint();}
    void Release()
    {
        preview?.Cleanup();
        preview=null;
        robot=null;
    }

    void Load(int index)
    {
        var path=PathFor(index);
        var values=File.Exists(path)?JsonUtility.FromJson<PoseDraft>(File.ReadAllText(path))?.degrees:null;
        Array.Copy(values?.Length==6?values:Examples[index],0,angles,index*6,6);
    }
    void Save()
    {
        var draft=new PoseDraft{pose=Keys[slot],degrees=new float[6],localRotations=new Quaternion[6]};
        Array.Copy(angles,slot*6,draft.degrees,0,6);
        for(int i=0;i<6;i++)
            draft.localRotations[i]=robot.PoseOrigin(i)*Quaternion.AngleAxis(draft.degrees[i],robot.axes[i]);
        string path=PathFor(slot);
        File.WriteAllText(path,JsonUtility.ToJson(draft,true));
        AssetDatabase.ImportAsset(path);
        ApplySaved();
        Release();
        notice="已应用「"+Names[slot]+"」到三台机械臂。"+(slot==0?"场景已更新。":"下次运行时生效。");
        Repaint();
    }

    public static void ApplySaved()
    {
        const string path="Assets/Prefabs/Robots/Rail Robot.prefab";
        var root=PrefabUtility.LoadPrefabContents(path);
        try
        {
            var rig=root.GetComponentInChildren<RobotGrabController>(true);
            if(rig.poseOrigin?.Length!=6)
                rig.poseOrigin=Array.ConvertAll(rig.joints,j=>j.localRotation);
            for(int index=0;index<Names.Length;index++)
            {
                if(!File.Exists(PathFor(index)))continue;
                var draft=JsonUtility.FromJson<PoseDraft>(File.ReadAllText(PathFor(index)));
                if(draft?.pose!=Keys[index] || draft.degrees?.Length!=6)
                    throw new InvalidDataException("无效的机械臂姿势文件 "+PathFor(index));
                var pose=new Quaternion[6];
                for(int j=0;j<6;j++)
                    pose[j]=rig.poseOrigin[j]*Quaternion.AngleAxis(draft.degrees[j],rig.axes[j]);
                if(index==0)
                    for(int j=0;j<6;j++)rig.joints[j].localRotation=pose[j];
                else if(index==1)rig.emptyPose=pose;
                else rig.loadedPose=pose;
            }
            PrefabUtility.SaveAsPrefabAsset(root,path,out bool saved);
            if(!saved)throw new IOException("无法保存机械臂预制体");
        }
        finally{PrefabUtility.UnloadPrefabContents(root);}
    }

    bool Bind()
    {
        var work=UnityEngine.Object.FindAnyObjectByType<FactoryPalletTransfer>();
        if(!work)return false;
        var source=(RobotGrabController)new SerializedObject(work).FindProperty("arm1.robot").objectReferenceValue;
        if(!source || source.joints.Length!=6 || source.axes.Length!=6 || !source.grip)return false;
        Release();
        robot=source;
        parts=robot.GetComponentsInChildren<MeshRenderer>();
        depth=new int[parts.Length];
        for(int i=0;i<parts.Length;i++)
            for(int j=0;j<6;j++)
                if(parts[i].transform.IsChildOf(robot.joints[j]))depth[i]=j+1;
        var fixture=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Fixture/Fixture.prefab");
        var rim=fixture?fixture.GetComponent<FactoryTrayRim>():null;
        gripLand=rim && rim.lands?.Length>0?rim.lands[0]:null;
        trayParts=fixture?fixture.GetComponentsInChildren<MeshRenderer>():null;
        preview=new PreviewRenderUtility();
        preview.camera.clearFlags=CameraClearFlags.SolidColor;
        preview.camera.backgroundColor=new Color(.15f,.18f,.22f);
        preview.camera.orthographic=true;
        preview.camera.nearClipPlane=.05f;
        preview.camera.farClipPlane=30;
        preview.lights[0].intensity=1.3f;
        preview.lights[0].transform.rotation=Quaternion.Euler(38,-32,0);
        preview.lights[1].intensity=.8f;
        preview.lights[1].transform.rotation=Quaternion.Euler(10,140,0);
        return true;
    }

    void Calculate()
    {
        corrections[0]=Matrix4x4.Rotate(Quaternion.Euler(0,180,0))*Matrix4x4.Translate(-robot.transform.position);
        for(int i=0;i<6;i++)
        {
            var t=robot.joints[i];
            pivots[i]=corrections[i].MultiplyPoint3x4(t.position);
            var turn=Quaternion.Inverse(t.localRotation)*robot.PoseOrigin(i)*Quaternion.AngleAxis(angles[slot*6+i],robot.axes[i]);
            corrections[i+1]=corrections[i]*t.localToWorldMatrix*Matrix4x4.Rotate(turn)*t.worldToLocalMatrix;
        }
        tool=corrections[6]*robot.grip.localToWorldMatrix;
    }

    void DrawRobot(Rect rect)
    {
        var e=Event.current;
        int id=GUIUtility.GetControlID(FocusType.Passive);
        if(e.type==EventType.MouseDown && rect.Contains(e.mousePosition) && e.button==0)
        {GUIUtility.hotControl=id;e.Use();}
        if(GUIUtility.hotControl==id && e.type==EventType.MouseDrag)
        {
            yaw-=e.delta.x*.5f;pitch=Mathf.Clamp(pitch+e.delta.y*.5f,-78,78);
            e.Use();Repaint();
        }
        if(GUIUtility.hotControl==id && e.type==EventType.MouseUp){GUIUtility.hotControl=0;e.Use();}
        if(e.type==EventType.ScrollWheel && rect.Contains(e.mousePosition))
        {zoom=Mathf.Clamp(zoom*Mathf.Exp(e.delta.y*.05f),.45f,2.2f);e.Use();Repaint();}
        if(e.type!=EventType.Repaint)return;
        preview.BeginPreview(rect,GUIStyle.none);
        var camera=preview.camera;
        camera.orthographicSize=1.68f*zoom;
        var look=Quaternion.Euler(pitch,yaw,0);
        var focus=new Vector3(slot==2?.82f:.42f,1.36f,0);
        if(slot==2 && inspectContact)
        {
            focus=tool.MultiplyPoint3x4(Vector3.zero)+tool.rotation*(robot.palletGripOffset+Vector3.right*.046f);
            look=tool.rotation*Quaternion.LookRotation(new Vector3(-.1f,-1,.25f),Vector3.right)*look;
            camera.orthographicSize=.15f*zoom;
        }
        camera.transform.SetPositionAndRotation(focus-look*Vector3.forward*9f,look);
        for(int i=0;i<parts.Length;i++)
        {
            var part=parts[i];
            var mesh=part.GetComponent<MeshFilter>().sharedMesh;
            var materials=part.sharedMaterials;
            var matrix=corrections[depth[i]]*part.localToWorldMatrix;
            if(slot==2 && fingerGap>0)
                for(int k=0;k<robot.fingers.Length;k++)
                    if(part.transform.IsChildOf(robot.fingers[k]))
                    {
                        var axis=robot.fingers[k].parent.TransformVector(robot.fingerSlideAxes[k]);
                        matrix=Matrix4x4.Translate(corrections[6].MultiplyVector(axis)*(.001f*fingerGap))*matrix;
                    }
            for(int j=0;j<Mathf.Min(mesh.subMeshCount,materials.Length);j++)
                preview.DrawMesh(mesh,matrix,materials[j],j);
        }
        if(slot==2 && gripLand)
        {
            var target=Matrix4x4.TRS(tool.MultiplyPoint3x4(Vector3.zero)+tool.rotation*robot.palletGripOffset,
                tool.rotation*Quaternion.LookRotation(Vector3.back,Vector3.right),Vector3.one)*gripLand.worldToLocalMatrix;
            foreach(var part in trayParts)
            {
                if(!part || !part.enabled || !part.TryGetComponent<MeshFilter>(out var filter) || !filter.sharedMesh)continue;
                var mats=part.sharedMaterials;
                for(int j=0;j<Mathf.Min(filter.sharedMesh.subMeshCount,mats.Length);j++)
                    preview.DrawMesh(filter.sharedMesh,target*part.localToWorldMatrix,mats[j],j);
            }
        }
        preview.Render(true);
        preview.EndAndDrawPreview(rect);
        if(showWristAxis)
        {
            // Project the actual driven pivot, including the upstream joint rotations.
            Vector3 axis=corrections[5].MultiplyVector(robot.joints[4].TransformDirection(robot.axes[4])).normalized;
            Vector2 Project(Vector3 point)
            {
                Vector3 v=Quaternion.Inverse(look)*(point-focus);
                return rect.center+new Vector2(v.x,-v.y)*(rect.height/(2*camera.orthographicSize));
            }
            var mid=Project(pivots[4]);
            var a=Project(pivots[4]-.23f*axis);
            var b=Project(pivots[4]+.23f*axis);
            GUI.BeginClip(rect);
            var previous=Handles.color;
            Handles.color=Color.cyan;
            Handles.DrawAAPolyLine(3f,a-rect.position,b-rect.position);
            Handles.DrawSolidDisc(mid-rect.position,Vector3.forward,4f);
            Handles.color=previous;
            GUI.EndClip();
        }
    }

    void OnGUI()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode || (!robot && !Bind()))
        {
            EditorGUILayout.HelpBox("请在编辑模式下打开 FactoryLayout 场景。",MessageType.Info);
            return;
        }
        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField("1 号臂    /    独立预览",EditorStyles.boldLabel);
        int next=GUILayout.Toolbar(slot,Names,GUILayout.Height(26));
        if(next!=slot){slot=next;notice=null;}
        Calculate();
        var rect=GUILayoutUtility.GetRect(1,Mathf.Max(220,position.height-(slot==2?362:336)),GUILayout.ExpandWidth(true));
        DrawRobot(rect);
        using(new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Label("拖动旋转视角    滚轮缩放",EditorStyles.miniLabel);
            if(slot==2 && GUILayout.Button(inspectContact?"查看整臂":"夹持特写",GUILayout.Width(78)))
            {inspectContact=!inspectContact;yaw=pitch=0;zoom=1;}
            showWristAxis=GUILayout.Toggle(showWristAxis,"显示 J5 轴",GUILayout.Width(95));
            if(GUILayout.Button("侧视",GUILayout.Width(60))){yaw=pitch=0;zoom=1;}
            if(GUILayout.Button("复位视角",GUILayout.Width(80))){yaw=-16;pitch=8;zoom=1;}
        }
        var elbow=Vector3.Angle(pivots[1]-pivots[2],pivots[4]-pivots[2]);
        var tip=tool.MultiplyPoint3x4(Vector3.zero);
        float tilt=Vector3.Angle(Vector3.up,tool.rotation*Vector3.right);
        if(slot==2)fingerGap=EditorGUILayout.Slider("单侧张开量 (mm)",fingerGap,0,6);
        EditorGUILayout.LabelField($"肘部夹角  {elbow:F1}°     水平伸距  {Vector3.ProjectOnPlane(tip-pivots[1],Vector3.up).magnitude:F2} m"+
            (slot==2?$"     盘面倾角  {tilt:F1}°":""),EditorStyles.boldLabel);
        EditorGUILayout.LabelField("相对原姿势的偏转角度（°）    建议先调 J2、J3，再调 J5",EditorStyles.miniLabel);
        EditorGUI.BeginChangeCheck();
        for(int i=0;i<6;i++)
        {
            int k=slot*6+i;
            angles[k]=EditorGUILayout.Slider(Labels[i],angles[k],-180,180);
        }
        if(EditorGUI.EndChangeCheck()){notice=null;Repaint();}
        using(new EditorGUILayout.HorizontalScope())
        {
            if(GUILayout.Button("原始姿势")){Array.Clear(angles,slot*6,6);notice=null;}
            if(GUILayout.Button("参考姿势")){Array.Copy(Examples[slot],0,angles,slot*6,6);notice=null;}
            using(new EditorGUI.DisabledScope(!File.Exists(PathFor(slot))))
                if(GUILayout.Button("恢复已存")){Load(slot);notice=null;}
        }
        if(GUILayout.Button("保存并应用"+Names[slot]+"姿势",GUILayout.Height(28)))Save();
        EditorGUILayout.HelpBox(notice??(slot==2?"绿色盘显示手动姿势。实际转运沿用腕部位置，自动调平托盘。":"保存后更新共用预制体。待机姿势在场景中可见，移动姿势在运行时生效。"),MessageType.Info);
    }
}
