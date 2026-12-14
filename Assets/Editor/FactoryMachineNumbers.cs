using System;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class FactoryMachineNumbers
{
    [MenuItem("EPIC/按 Machine identifier 同步机床编号")]
    public static void Sync()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("请在编辑模式下同步机床编号");
        var scene=SceneManager.GetActiveScene();
        var roots=scene.GetRootGameObjects();
        var line=roots.SelectMany(r=>r.GetComponentsInChildren<FactoryProductionLine>(true)).Single();
        var appearance=line.GetComponent<FactorySceneAppearance>();
        var machines=roots.SelectMany(r=>r.GetComponentsInChildren<FactoryMachineStation>(true)).ToArray();
        var labels=roots.SelectMany(r=>r.GetComponentsInChildren<TextMesh>(true))
            .Where(t=>t.name.StartsWith("Machine identifier",StringComparison.OrdinalIgnoreCase)).ToArray();
        if(!appearance || machines.Length==0 || labels.Length!=machines.Length)
            throw new InvalidOperationException("请确保每台机床上方恰有一个 Machine identifier 文本");
        var ordered=new FactoryMachineStation[machines.Length];
        var signs=new Transform[machines.Length];
        var seats=new FactoryItemSocket[machines.Length];
        foreach(var label in labels)
        {
            var match=Regex.Match(label.text.Trim(),@"^CNC\s*([0-9]+)$",RegexOptions.IgnoreCase);
            if(!match.Success || !int.TryParse(match.Groups[1].Value,out int n) || n<1 || n>ordered.Length || ordered[n-1])
                throw new InvalidOperationException("编号需从 CNC 01 连续排列且不能重复，请检查 "+label.name);
            // Imported prefab roots have offsets. The actual table is directly below the sign.
            float Distance(FactoryMachineStation m)=>Vector3.ProjectOnPlane(
                m.machine.carriage.position-label.transform.position,Vector3.up).magnitude;
            var nearby=machines.OrderBy(Distance).ToArray();
            if(Distance(nearby[0])>2 || (nearby.Length>1 && Distance(nearby[1])-Distance(nearby[0])<.5f)
                || ordered.Contains(nearby[0]))
                throw new InvalidOperationException("标牌未与工作台一一对应，请检查 "+label.text);
            ordered[n-1]=nearby[0];
            seats[n-1]=nearby[0].machine.carriage.GetComponentsInChildren<FactoryItemSocket>(true).Single();
            signs[n-1]=label.transform;
        }
        Undo.IncrementCurrentGroup();
        int group=Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("同步机床编号");
        void Change(UnityEngine.Object obj,Action edit)
        {
            Undo.RecordObject(obj,"同步机床编号");
            edit();
            if(PrefabUtility.IsPartOfPrefabInstance(obj))PrefabUtility.RecordPrefabInstancePropertyModifications(obj);
        }
        try
        {
            for(int i=0;i<ordered.Length;i++)
            {
                string number=(i+1).ToString("D2");
                var m=ordered[i];
                var sign=signs[i];
                var seat=seats[i];
                Change(m,()=>m.id=i);
                Change(m.gameObject,()=>m.name="CNC "+number);
                Change(sign.gameObject,()=>sign.name="Machine identifier "+number);
                var mesh=sign.GetComponent<TextMesh>();
                Change(mesh,()=>mesh.text=m.name);
                var socket=new SerializedObject(seat);
                socket.FindProperty("slotId").stringValue="CNC-"+number+"-SEAT";
                socket.ApplyModifiedProperties();
                Change(seat.gameObject,()=>seat.name=m.name+" 工作台托盘位");
            }
            Change(line,()=>line.stations=line.stations.OrderBy(m=>m.id).ToArray());
            var settings=new SerializedObject(appearance);
            var array=settings.FindProperty("placedLabels");
            array.arraySize=signs.Length;
            for(int i=0;i<signs.Length;i++)array.GetArrayElementAtIndex(i).objectReferenceValue=signs[i];
            settings.ApplyModifiedProperties();
            EditorSceneManager.MarkSceneDirty(scene);
            Undo.CollapseUndoOperations(group);
            Debug.Log("已同步 "+ordered.Length+" 台机床、工作台槽位和全景标牌");
        }
        catch{Undo.RevertAllDownToGroup(group);throw;}
    }
}
