using UnityEngine;

// The four identical lands are above the rollers, inside the plate perimeter.
public sealed class FactoryTrayRim : MonoBehaviour
{
    public Transform[] lands;
    public float halfThickness=.007f;
    public float releaseTravel=.055f;
    public const float Tolerance=.002f;

    public Transform Facing(Vector3 approach)
    {
        Transform best=null;
        float dot=.999f;
        foreach(var land in lands)
        {
            float alignment=Vector3.Dot(land.forward,-approach);
            if(alignment>dot){dot=alignment;best=land;}
        }
        return best;
    }

    public float ContactError(RobotGrabController robot,Transform land)
    {
        if(!land || robot.palletContacts?.Length!=2)return float.PositiveInfinity;
        var offset=land.up*halfThickness;
        return Mathf.Max(Vector3.Distance(robot.palletContacts[0].position,land.position-offset),
            Vector3.Distance(robot.palletContacts[1].position,land.position+offset));
    }
}
