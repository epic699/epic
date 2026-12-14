using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public class FactoryFaultManager : MonoBehaviour
{
    public const int RandomSeed=42;
    public bool enabledForOrder=true;
    public List<FactoryAlarm> alarms=new List<FactoryAlarm>();
    public int wrongAnswers,firstCorrect;
    FactoryProductionLine line;
    void Awake(){line=GetComponent<FactoryProductionLine>();}
    int[] triggers;
    bool[] emitted=new bool[3];
    public void ResetFaults(bool enabled)
    {
        enabledForOrder=enabled;alarms.Clear();wrongAnswers=firstCorrect=0;
        emitted=new bool[3];
        if(!line)line=GetComponent<FactoryProductionLine>();
        var simulation=line.Simulation;
        // Unity may restore an uninitialized array as empty after a script reload.
        if(enabled && (triggers==null || triggers.Length!=emitted.Length))
            triggers=new[]{1+simulation.NextRandom(2),4+simulation.NextRandom(2),8+simulation.NextRandom(2)};
    }
    public FactoryAlarm Trigger(FactoryFaultKind kind,int serial,int station=-1)
    {
        int i=(int)kind;
        if(!enabledForOrder || emitted[i] || serial!=triggers[i])return null;
        emitted[i]=true;var alarm=new FactoryAlarm{Id="AL-"+(alarms.Count+1).ToString("D3"),kind=kind,station=station};alarms.Add(alarm);line.Record("AlarmRaised","Device",alarm.Id,alarm.Title,true,alarm);return alarm;
    }
    public bool Blocked(FactoryFaultKind kind,int station=-1) => alarms.Any(a=>a.active && a.kind==kind && (station<0 || a.station==station));
    public bool AnyActive => alarms.Any(a=>a.active);
    internal bool Answer(FactoryAlarm alarm,int choice)
    {
        if(!alarm.active)return false;
        if(choice!=0){wrongAnswers++;alarm.firstTry=false;alarm.feedback="该措施不能解除联锁。请依据报警现象检查，相关动作保持联锁。";return false;}
        alarm.active=false;if(alarm.firstTry)firstCorrect++;
        alarm.feedback="已确认处置，后续动作仍须通过到位检查。";return true;
    }
}
