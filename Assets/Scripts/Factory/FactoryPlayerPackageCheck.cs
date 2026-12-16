using System;
using System.Linq;
using UnityEngine;

static class FactoryPlayerPackageCheck
{
    // Exercise the player entry scene and its shipped data without taking over an order.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Check()
    {
        if(Application.isEditor || !Environment.GetCommandLineArgs().Contains("-epic-check-player"))return;
        try
        {
            var line=UnityEngine.Object.FindAnyObjectByType<FactoryProductionLine>();
            if(!line || line.Dispatch==null)throw new InvalidOperationException("FactoryLayout 未正确初始化");
            var input=FactorySchedulePanel.Snapshot(line,true);
            var archived=FactorySchedulePanel.ArchivedRules();
            int replayCases=FactorySchedulePanel.ArchivedReplayCount();
            var review=new FactorySchedule.Review(input,archived);
            if(!input.liveRoute || input.jobs.Length==0 || archived.Length==0 || review.Candidates.Count==0 ||
                review.Winner==null || review.Winner.bars.Count!=input.jobs.Sum(j=>j.route.Length))
                throw new InvalidOperationException("独立版的现场复评未得到完整方案");
            Debug.Log($"EPIC_PLAYER_OK scene={line.gameObject.scene.name} stations={input.machines.Length} jobs={input.jobs.Length} " +
                $"operations={review.Winner.bars.Count} archive={archived.Length} candidates={review.Candidates.Count} " +
                $"replays={replayCases} rule={review.Winner.rule.name}");
            Application.Quit(0);
        }
        catch(Exception error)
        {
            Debug.LogError("EPIC_PLAYER_FAIL "+error);
            Application.Quit(1);
        }
    }
}
