using System;
using UnityEngine;

// Illustrative force ratings for this virtual cell, not hardware test data.
// Available pull is proportional to current squared, derated by effective gap.
[Serializable]
public sealed class FactoryHoistLoad
{
    [Min(0)] public float trayKg=22,blankKg=13.3f,productKg=8;
    [Min(0)] public float poleNewtons=320,headNewtons=520;
    [Range(0,1)] public float excitation=1;
    [Min(0)] public float airGapMm=.05f;
    public float Mass {get;private set;}
    public float Holding {get;private set;}
    public float Required {get;private set;}
    public bool Blocked=>Mass>0 && Holding<Required;

    public bool Check(FactoryCarryable item,float vertical,float lateral)
    {
        bool tray=item.Kind==FactoryCarryable.ItemKind.Tray;
        var part=tray?item.Cargo:item;
        Mass=(tray?trayKg:0)+(part?(part.IsFinishedPart?productKg:blankKg):0);
        float field=Mathf.Clamp01(excitation)/(1+Mathf.Max(0,airGapMm)/.6f);
        Holding=(tray?4*poleNewtons:headNewtons)*field*field;
        // Include the normal force needed to resist slip, with a 2x reserve.
        Required=2*Mass*(9.81f+vertical+lateral/.45f);
        return !Blocked;
    }
    public void Release(){Mass=Holding=Required=0;}
}
