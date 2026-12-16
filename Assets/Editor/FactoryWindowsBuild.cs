using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class FactoryWindowsBuild
{
    [MenuItem("EPIC/打包 Windows 演示版")]
    public static void Build()
    {
        var args=Environment.GetCommandLineArgs();
        int outputIndex=Array.IndexOf(args,"-epicOutput");
        string output=Path.GetFullPath(outputIndex>=0
            ?args[outputIndex+1]:Path.Combine("Builds","EPIC-Windows-x64-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")));
        if(Directory.Exists(output) && Directory.GetFileSystemEntries(output).Length>0)
            throw new IOException("构建目录已有文件，请指定一个空目录。 "+output);

        string reports=Path.Combine("ValidationReports","Scheduling");
        var files=new[] {
            (source:Path.Combine(reports,"knowledge.json"),name:"knowledge.json"),
            (source:Path.Combine(reports,"study.json"),name:"study.json"),
            (source:Path.Combine(reports,"evolution-compare.json"),name:"evolution-compare.json"),
            (source:Path.Combine("Documentation","SeEvo-replay.json"),name:"review-paired.json")
        };
        foreach(var entry in files)
            if(!File.Exists(entry.source))throw new FileNotFoundException("缺少演示所需的调度资料",entry.source);

        if(!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone,BuildTarget.StandaloneWindows64))
            throw new InvalidOperationException("当前 Unity 缺少 Windows x64 构建支持");

        Directory.CreateDirectory(output);
        string executable=Path.Combine(output,"EPIC.exe");
        int previousWidth=PlayerSettings.defaultScreenWidth,previousHeight=PlayerSettings.defaultScreenHeight;
        var previousMode=PlayerSettings.fullScreenMode;
        try
        {
            PlayerSettings.defaultScreenWidth=1280;
            PlayerSettings.defaultScreenHeight=720;
            PlayerSettings.fullScreenMode=FullScreenMode.Windowed;
            var built=BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                scenes=new[]{"Assets/Scenes/FactoryLayout.unity"},
                locationPathName=executable,target=BuildTarget.StandaloneWindows64,
                options=BuildOptions.CompressWithLz4HC
            });
            if(built.summary.result!=BuildResult.Succeeded)
                throw new InvalidOperationException($"Windows 打包失败 · {built.summary.result} · {built.summary.totalErrors} 个错误");
            var bundled=Path.Combine(output,"EPIC_Data","StreamingAssets","ValidationReports","Scheduling");
            Directory.CreateDirectory(bundled);
            foreach(var entry in files)File.Copy(entry.source,Path.Combine(bundled,entry.name),true);
            string archive=Path.Combine("Documentation","Preliminary","附录_运行记录");
            foreach(string path in Directory.GetFiles(archive,"rerun-*.json"))
                if(!path.EndsWith("-decisions.json"))File.Copy(path,Path.Combine(bundled,Path.GetFileName(path)),true);
            string discovery=Path.Combine(reports,"discover.json");
            if(File.Exists(discovery))File.Copy(discovery,Path.Combine(bundled,"discover.json"),true);
            Debug.Log($"EPIC_BUILD_OK {executable} {built.summary.totalSize} bytes");
        }
        finally
        {
            PlayerSettings.defaultScreenWidth=previousWidth;
            PlayerSettings.defaultScreenHeight=previousHeight;
            PlayerSettings.fullScreenMode=previousMode;
        }
    }
}
