using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

public class RobotGrabController : MonoBehaviour
{
    public bool externalControl;
    public System.Action WorkflowPoseSample;
    public Transform[] joints;
    public Vector3[] axes;
    // Baked by the pose workbench. The authored joint transforms are the idle pose.
    [HideInInspector] public Quaternion[] poseOrigin,emptyPose,loadedPose;
    public Transform grip;
    public Transform[] fingers;
    public Transform[] palletContacts;
    public Vector3 palletGripOffset=new Vector3(-.059f,0,.067f);
    public Vector3[] fingerSlideAxes;
    public Rigidbody item;
    public string itemDisplayName = "圆柱体";
    public Camera viewCamera;
    public Transform machineApproach;
    public Transform machineHold;
    public RobotMachiningCycle machiningCycle;
    public bool IsHolding { get; private set; }
    public bool IsBusy { get; private set; }
    public bool IsDamaged { get; private set; }
    const float DoubleClickWindow = .32f;
    const float MotionSpeedMultiplier = 1.3f;
    bool clickPending;
    bool pendingGrab;
    float firstClickTime;
    Renderer[] robotRenderers;
    MaterialPropertyBlock[] originalAppearance;
    public string Status { get; private set; } = "Click the robot to pick up the cylinder";
    Quaternion[] home;
    Vector3[] fingerHome;
    Vector3[] fingerOpen;
    Vector3 restPosition;
    Quaternion restRotation;
    Font uiFont;
    Quaternion gripOrientation;
    readonly float[,] jacobian = new float[6, 6];
    readonly float[,] system = new float[6, 7];

    void Awake()
    {
        home = new Quaternion[joints.Length];
        for (int i = 0; i < joints.Length; i++) home[i] = joints[i].localRotation;
        fingerHome = new Vector3[fingers.Length];
        fingerOpen = new Vector3[fingers.Length];
        for (int i = 0; i < fingers.Length; i++)
        {
            fingerHome[i] = fingers[i].localPosition;
            fingerOpen[i] = fingerHome[i] + fingerSlideAxes[i] * (palletContacts?.Length==2?.006f:.035f);
        }
        if (item)
        {
            restPosition = item.position;
            restRotation = item.rotation;
        }
        gripOrientation = grip.rotation;
        uiFont = Font.CreateDynamicFontFromOSFont("Microsoft YaHei", 22);
        if (item)
            foreach (var collider in GetComponentsInChildren<Collider>())
                foreach (var itemCollider in item.GetComponentsInChildren<Collider>())
                    Physics.IgnoreCollision(collider, itemCollider);
        SetFingers(1);
        robotRenderers = GetComponentsInChildren<Renderer>();
        originalAppearance = new MaterialPropertyBlock[robotRenderers.Length];
        for (int i = 0; i < robotRenderers.Length; i++)
        {
            originalAppearance[i] = new MaterialPropertyBlock();
            robotRenderers[i].GetPropertyBlock(originalAppearance[i]);
        }
    }

    void Update()
    {
        if(externalControl)return;
        var mouse = Mouse.current;
        if (mouse != null && mouse.leftButton.wasPressedThisFrame && !mouse.rightButton.isPressed && !mouse.middleButton.isPressed)
        {
            Ray ray = viewCamera.ScreenPointToRay(mouse.position.ReadValue());
            bool clickedRobot = !RobotOrbitCamera.IsPointerOverControls(mouse.position.ReadValue())
                && Physics.Raycast(ray, out RaycastHit hit) && hit.transform.IsChildOf(transform);
            if (clickedRobot)
            {
                if (clickPending && Time.unscaledTime - firstClickTime <= DoubleClickWindow)
                {
                    clickPending = false;
                    ToggleDamage();
                }
                else
                {
                    clickPending = true;
                    pendingGrab = !IsBusy && !IsDamaged;
                    firstClickTime = Time.unscaledTime;
                }
            }
            else clickPending = false;
        }
        // Delay single-click action so the first half of a double-click cannot grab.
        if (clickPending && Time.unscaledTime - firstClickTime > DoubleClickWindow)
        {
            clickPending = false;
            if (pendingGrab) Toggle();
        }
    }

    public void Toggle()
    {
        if (machiningCycle) { if (!IsBusy && !IsDamaged) machiningCycle.StartCycle(); return; }
        if (!IsBusy && !IsDamaged) StartCoroutine(IsHolding ? Place() : Pick());
    }

    public void SetWorkflowState(bool busy, bool holding) { IsBusy = busy; IsHolding = holding; }
    public void SetGripOrientation(Quaternion orientation) { gripOrientation = orientation; }
    public bool Reached(Vector3 target) => Vector3.Distance(grip.position,target)<.006f && Quaternion.Angle(grip.rotation,gripOrientation)<2f;
    public IEnumerator WorkflowMove(Vector3 target,float duration,float actionSpeed=1f) { yield return MoveGrip(target,duration,actionSpeed); }
    public IEnumerator WorkflowFingers(bool open,float actionSpeed=1f) { yield return Fingers(open,actionSpeed); }
    // Include the finger supports, not only the small contact pads, when releasing.
    public IEnumerator WorkflowRelease(Transform part)
    {
        yield return Fingers(true);
        Vector3[] start=new Vector3[fingers.Length],target=new Vector3[fingers.Length];
        for(int i=0;i<fingers.Length;i++)
        {
            Vector3 outward=fingers[i].parent.TransformVector(fingerSlideAxes[i]).normalized;
            ProjectionRange(part,part.position,outward,out _,out float partOuter);
            ProjectionRange(fingers[i],part.position,outward,out float fingerInner,out _);
            start[i]=fingers[i].localPosition;
            target[i]=start[i]+fingers[i].parent.InverseTransformVector(outward*Mathf.Max(0,partOuter+.020f-fingerInner));
        }
        const float releaseDuration=.28f/MotionSpeedMultiplier;
        for(float t=0;t<releaseDuration;t+=WorkflowTiming.DeltaTime)
        {
            yield return WaitForRepair();
            for(int i=0;i<fingers.Length;i++)fingers[i].localPosition=Vector3.Lerp(start[i],target[i],Mathf.SmoothStep(0,1,t/releaseDuration));
            yield return null;
        }
        yield return WaitForRepair();
        for(int i=0;i<fingers.Length;i++)fingers[i].localPosition=target[i];
    }

    public static void ProjectionRange(Transform root,Vector3 origin,Vector3 direction,out float min,out float max)
    {
        min=float.PositiveInfinity;max=float.NegativeInfinity;
        foreach(var filter in root.GetComponentsInChildren<MeshFilter>())
        {
            Bounds bounds=filter.sharedMesh.bounds;
            for(int corner=0;corner<8;corner++)
            {
                Vector3 local=bounds.center+Vector3.Scale(bounds.extents,new Vector3((corner&1)==0?-1:1,(corner&2)==0?-1:1,(corner&4)==0?-1:1));
                float projection=Vector3.Dot(filter.transform.TransformPoint(local)-origin,direction);
                min=Mathf.Min(min,projection);max=Mathf.Max(max,projection);
            }
        }
    }
    public IEnumerator WorkflowHome() { yield return ReturnHome(); }

    // Pallet paths are timed in simulation seconds, including accelerated playback.
    const float PalletJointSpeed=80f;
    const float PalletStep=.02f;
    readonly Quaternion[] previousPose=new Quaternion[6];

    public IEnumerator PalletMove(Vector3 target,Quaternion orientation)
    {
        Vector3 start=grip.position;
        Quaternion from=grip.rotation;
        float duration=Mathf.Max(.45f,Vector3.Distance(start,target)/.85f,Quaternion.Angle(from,orientation)/65f);
        yield return PalletMotion(duration,phase=>
        {
            gripOrientation=Quaternion.Slerp(from,orientation,phase);
            Solve(Vector3.Lerp(start,target,phase));
        });
        gripOrientation=orientation;
    }

    public IEnumerator PalletTurn(float degrees,System.Action<float> moveRail=null)
    {
        if(Mathf.Abs(degrees)<.01f)yield break;
        var swing=joints[0];
        var start=swing.localRotation;
        // SmoothStep peaks at 1.5 times the average velocity. The pedestal stays fixed.
        float duration=Mathf.Max(.35f,1.5f*Mathf.Abs(degrees)/PalletJointSpeed);
        yield return PalletMotion(duration,phase=>
        {
            swing.localRotation=start*Quaternion.AngleAxis(degrees*phase,axes[0]);
            moveRail?.Invoke(phase);
        });
    }

    public Quaternion PoseOrigin(int i) =>
        poseOrigin?.Length==6 ? poseOrigin[i] : joints[i].localRotation;

    public IEnumerator PalletHome(float heading=0f)=>BlendJoints(home,heading);

    public IEnumerator PalletEmpty(float heading)
    {
        if(emptyPose?.Length==6)yield return BlendJoints(emptyPose,heading);
    }

    // Reconstruct the saved wrist centre without changing live transforms.
    // The pickup fixes the tool orientation, so IK can level the last three
    // joints without rolling the attached pallet over during transit.
    public Vector3 LoadedGripPoint(float heading)
    {
        Matrix4x4 chain=joints[0].parent.localToWorldMatrix;
        for(int i=0;i<4;i++)
        {
            var q=loadedPose[i];
            if(i==0)q*=Quaternion.AngleAxis(heading,axes[0]);
            chain*=Matrix4x4.TRS(joints[i].localPosition,q,joints[i].localScale);
        }
        return chain.MultiplyPoint3x4(joints[4].localPosition)+(grip.position-joints[4].position);
    }

    IEnumerator BlendJoints(Quaternion[] pose,float heading)
    {
        var start=new Quaternion[joints.Length];
        var target=(Quaternion[])pose.Clone();
        target[0]*=Quaternion.AngleAxis(heading,axes[0]);
        float duration=0f;
        for(int i=0;i<joints.Length;i++)
        {
            start[i]=joints[i].localRotation;
            duration=Mathf.Max(duration,1.5f*Quaternion.Angle(start[i],target[i])/PalletJointSpeed);
        }
        yield return PalletMotion(duration,phase=>
        {
            for(int i=0;i<joints.Length;i++)joints[i].localRotation=Quaternion.Slerp(start[i],target[i],phase);
        });
    }

    IEnumerator PalletMotion(float duration,System.Action<float> applyPose)
    {
        // Bound retries on an unreachable pose. GripMove checks the actual endpoint.
        float progress=0f,spent=0f;
        while(progress<duration && spent<duration+5f)
        {
            while(IsDamaged || Time.timeScale==0)yield return null;
            float remaining=WorkflowTiming.DeltaTime;
            while(remaining>.000001f && progress<duration)
            {
                float dt=Mathf.Min(PalletStep,remaining);
                float next=Mathf.Min(duration,progress+dt);
                float phase=Mathf.SmoothStep(0,1,next/duration);
                for(int i=0;i<6;i++)previousPose[i]=joints[i].localRotation;
                applyPose(phase);
                float largest=0f;
                for(int i=0;i<6;i++)
                    largest=Mathf.Max(largest,Quaternion.Angle(previousPose[i],joints[i].localRotation));
                // Scale all six axes together to preserve the tool pose through a bend.
                float fraction=largest>dt*PalletJointSpeed?dt*PalletJointSpeed/largest:1f;
                if(fraction<1f)
                    for(int i=0;i<6;i++)
                        joints[i].localRotation=Quaternion.Slerp(previousPose[i],joints[i].localRotation,fraction);
                // Slow the path clock too, otherwise the target races ahead at tight bends.
                progress=Mathf.Lerp(progress,next,fraction);
                spent+=dt;
                remaining-=dt;
                WorkflowPoseSample?.Invoke();
                if(IsDamaged || Time.timeScale==0)break;
            }
            yield return null;
        }
        while(IsDamaged || Time.timeScale==0)yield return null;
    }

    // Pick visible links even if their physics colliders are disabled for pallet transfer.
    public float PickingDistance(Ray ray)
    {
        float best=float.PositiveInfinity;
        foreach(var part in robotRenderers)
        {
            if(!part || !part.enabled || !part.gameObject.activeInHierarchy || !part.bounds.IntersectRay(ray))continue;
            var t=part.transform;
            var local=new Ray(t.InverseTransformPoint(ray.origin),t.InverseTransformVector(ray.direction));
            if(part.localBounds.IntersectRay(local,out float distance))
                best=Mathf.Min(best,Vector3.Distance(ray.origin,t.TransformPoint(local.GetPoint(distance))));
        }
        return best;
    }

    public void ToggleDamage()
    {
        IsDamaged = !IsDamaged;
        for (int i = 0; i < robotRenderers.Length; i++)
        {
            if (!IsDamaged) robotRenderers[i].SetPropertyBlock(originalAppearance[i]);
            else
            {
                var warning = new MaterialPropertyBlock();
                robotRenderers[i].GetPropertyBlock(warning);
                warning.SetColor("_BaseColor", new Color(.85f, .045f, .025f));
                warning.SetColor("_Color", new Color(.85f, .045f, .025f));
                robotRenderers[i].SetPropertyBlock(warning);
            }
        }
        Debug.Log("[RobotGrab] " + (IsDamaged ? "DAMAGED" : "REPAIRED") + ": busy=" + IsBusy + " holding=" + IsHolding);
    }

    IEnumerator WaitForRepair()
    {
        while (IsDamaged || Time.timeScale==0) yield return null;
    }

    IEnumerator Pick()
    {
        IsBusy = true;
        Status = "Reaching for cylinder...";
        Vector3 target = item.position;
        if (machineApproach) yield return MoveGrip(machineApproach.position, .65f);
        yield return MoveGrip(target + Vector3.up * (machineApproach ? .12f : .25f), .65f);
        yield return MoveGrip(target, .55f);
        if (Vector3.Distance(grip.position, target) > .006f || Quaternion.Angle(grip.rotation, gripOrientation) > 2f)
        {
            Status = "Target out of reach. Click to retry.";
            yield return ReturnHome();
            IsBusy = false;
            yield break;
        }
        yield return Fingers(false);
        Vector3 attachmentPosition = item.transform.position;
        Quaternion attachmentRotation = item.transform.rotation;
        item.interpolation = RigidbodyInterpolation.None;
        item.isKinematic = true;
        item.transform.SetPositionAndRotation(attachmentPosition, attachmentRotation);
        item.transform.SetParent(grip, true);
        IsHolding = true;
        if (machineApproach)
        {
            yield return MoveGrip(target + Vector3.up * .12f, .45f);
            yield return MoveGrip(machineApproach.position, .7f);
            yield return MoveGrip(machineHold.position, .5f);
        }
        else yield return MoveGrip(target + Vector3.up * .5f, .7f);
        Status = "Holding cylinder - click the robot to place it down";
        Debug.Log("[RobotGrab] PICKED: contact error="+Vector3.Distance(grip.position,item.transform.position)+" grip="+grip.position+" item="+item.transform.position+" local="+item.transform.localPosition);
        IsBusy = false;
    }

    IEnumerator Place()
    {
        IsBusy = true;
        Status = "Placing cylinder...";
        if (machineApproach)
        {
            yield return MoveGrip(machineApproach.position, .6f);
            yield return MoveGrip(restPosition + Vector3.up * .12f, .7f);
        }
        yield return MoveGrip(restPosition, .8f);
        if (Vector3.Distance(grip.position, restPosition) > .006f || Quaternion.Angle(grip.rotation, gripOrientation) > 2f)
        {
            Status = "Cannot reach placement point. Click to retry.";
            IsBusy = false;
            yield break;
        }
        item.transform.SetParent(null, true);
        item.isKinematic = false;
        item.linearVelocity = Vector3.zero;
        item.angularVelocity = Vector3.zero;
        item.interpolation = RigidbodyInterpolation.Interpolate;
        IsHolding = false;
        yield return Fingers(true);
        yield return MoveGrip(restPosition + Vector3.up * (machineApproach ? .12f : .25f), .5f);
        if (machineApproach) yield return MoveGrip(machineApproach.position, .7f);
        yield return ReturnHome();
        Status = "Cylinder placed - click the robot to pick it up again";
        Debug.Log("[RobotGrab] PLACED: cylinder released, physics restored");
        IsBusy = false;
    }

    IEnumerator MoveGrip(Vector3 target, float duration,float actionSpeed=1f)
    {
        if(externalControl || (machiningCycle && machiningCycle.rail)){yield return StableMove(target,duration,actionSpeed);yield break;}
        yield return WaitForRepair();
        Vector3 start = grip.position;
        Quaternion startOrientation=grip.rotation;
        Quaternion targetOrientation=gripOrientation;
        // Interpolate the orientation target too: otherwise IK turns the wrist
        // immediately while only the position follows the timed trajectory.
        duration=Mathf.Max(duration,Quaternion.Angle(startOrientation,targetOrientation)/75f);
        duration/=MotionSpeedMultiplier;
        for (float elapsed = 0; elapsed < duration; elapsed += WorkflowTiming.DeltaTime)
        {
            yield return WaitForRepair();
            float phase=Mathf.SmoothStep(0,1,elapsed/duration);
            gripOrientation=Quaternion.Slerp(startOrientation,targetOrientation,phase);
            Solve(Vector3.Lerp(start,target,phase));
            yield return null;
        }
        gripOrientation=targetOrientation;
        for (int i = 0; i < 60 && (Vector3.Distance(grip.position, target) > .001f || Quaternion.Angle(grip.rotation, gripOrientation) > .3f); i++)
        {
            yield return WaitForRepair();
            Solve(target);
            yield return null;
        }
        yield return WaitForRepair();
    }


    IEnumerator StableMove(Vector3 target,float duration,float actionSpeed=1f)
    {
        yield return WaitForRepair();
        Vector3 start=grip.position;Quaternion from=grip.rotation,to=gripOrientation;
        duration=Mathf.Max(duration,Quaternion.Angle(from,to)/75f)/MotionSpeedMultiplier/Mathf.Max(.1f,actionSpeed);
        float elapsed=0,solved=0;
        while(solved<duration)
        {
            yield return WaitForRepair();elapsed=Mathf.Min(duration,elapsed+WorkflowTiming.DeltaTime);
            while(solved+.02f<=elapsed || (elapsed>=duration && solved<duration))
            {
                solved=Mathf.Min(duration,solved+.02f);float phase=Mathf.SmoothStep(0,1,solved/duration);
                gripOrientation=Quaternion.Slerp(from,to,phase);Solve(Vector3.Lerp(start,target,phase));WorkflowPoseSample?.Invoke();
                if(Time.timeScale==0 || IsDamaged)break;
            }
            yield return null;
        }
        yield return WaitForRepair();gripOrientation=to;
        for(int i=0;i<60 && !Reached(target);i++){yield return WaitForRepair();Solve(target);WorkflowPoseSample?.Invoke();yield return null;}
        yield return WaitForRepair();
    }

    public void ConfigurePose(Vector3 target)
    {
        gripOrientation = grip.rotation;
        for (int i = 0; i < 150; i++) Solve(target);
        Debug.Log("[RobotGrab] Initial pose error=" + Vector3.Distance(grip.position, target));
    }

    void Solve(Vector3 target)
    {
        // Damped least squares solves position AND orientation; the cylinder stays
        // upright and the contact frame no longer rolls away from the item.
        const float orientationWeight = .35f;
        for (int pass = 0; pass < 10; pass++)
        {
            Vector3 errorPosition = target - grip.position;
            Quaternion errorRotation = gripOrientation * Quaternion.Inverse(grip.rotation);
            errorRotation.ToAngleAxis(out float angle, out Vector3 direction);
            if (angle > 180) angle -= 360;
            Vector3 errorOrientation = Mathf.Abs(angle) < .001f ? Vector3.zero : direction * angle * Mathf.Deg2Rad * orientationWeight;
            for (int i = 0; i < 6; i++)
            {
                Vector3 axis = joints[i].TransformDirection(axes[i]).normalized;
                Vector3 positionDerivative = Vector3.Cross(axis, grip.position - joints[i].position);
                for (int row = 0; row < 3; row++)
                {
                    jacobian[row, i] = positionDerivative[row];
                    jacobian[row + 3, i] = axis[row] * orientationWeight;
                }
            }
            for (int row = 0; row < 6; row++)
            {
                for (int col = 0; col < 6; col++)
                {
                    float value = row == col ? .001f : 0;
                    for (int k = 0; k < 6; k++) value += jacobian[row, k] * jacobian[col, k];
                    system[row, col] = value;
                }
                system[row, 6] = row < 3 ? errorPosition[row] : errorOrientation[row - 3];
            }
            // Partial-pivot Gaussian elimination of (J J^T + damping I).
            for (int col = 0; col < 6; col++)
            {
                int pivot = col;
                for (int row = col + 1; row < 6; row++) if (Mathf.Abs(system[row, col]) > Mathf.Abs(system[pivot, col])) pivot = row;
                for (int k = col; k <= 6; k++) { float v = system[col, k]; system[col, k] = system[pivot, k]; system[pivot, k] = v; }
                float divisor = system[col, col];
                for (int k = col; k <= 6; k++) system[col, k] /= divisor;
                for (int row = 0; row < 6; row++)
                {
                    if (row == col) continue;
                    float multiplier = system[row, col];
                    for (int k = col; k <= 6; k++) system[row, k] -= multiplier * system[col, k];
                }
            }
            for (int i = 0; i < 6; i++)
            {
                float increment = 0;
                for (int row = 0; row < 6; row++) increment += jacobian[row, i] * system[row, 6];
                joints[i].Rotate(axes[i], Mathf.Clamp(increment * Mathf.Rad2Deg, -4, 4), Space.Self);
            }
        }
    }

    IEnumerator ReturnHome()
    {
        Quaternion[] start = new Quaternion[joints.Length];
        for (int i = 0; i < joints.Length; i++) start[i] = joints[i].localRotation;
        float duration=1f;
        for(int i=0;i<joints.Length;i++)duration=Mathf.Max(duration,Quaternion.Angle(start[i],home[i])/60f);
        duration/=MotionSpeedMultiplier;
        for (float t = 0; t < duration; t += WorkflowTiming.DeltaTime)
        {
            yield return WaitForRepair();
            for (int i = 0; i < joints.Length; i++)
                joints[i].localRotation = Quaternion.Slerp(start[i], home[i], Mathf.SmoothStep(0, 1, t / duration));
            yield return null;
        }
        yield return WaitForRepair();
        for (int i = 0; i < joints.Length; i++) joints[i].localRotation = home[i];
    }

    void SetFingers(float open)
    {
        for (int i = 0; i < fingers.Length; i++) fingers[i].localPosition = Vector3.Lerp(fingerHome[i], fingerOpen[i], open);
    }
    IEnumerator Fingers(bool open,float actionSpeed=1f)
    {
        float duration=.32f/MotionSpeedMultiplier/Mathf.Max(.1f,actionSpeed);
        Vector3[] start=new Vector3[fingers.Length];
        for(int i=0;i<fingers.Length;i++)start[i]=fingers[i].localPosition;
        for (float t = 0; t < duration; t += WorkflowTiming.DeltaTime)
        {
            yield return WaitForRepair();
            float phase=Mathf.SmoothStep(0,1,t/duration);
            for(int i=0;i<fingers.Length;i++)fingers[i].localPosition=Vector3.Lerp(start[i],open?fingerOpen[i]:fingerHome[i],phase);
            yield return null;
        }
        yield return WaitForRepair();
        SetFingers(open ? 1 : 0);
    }

    void OnGUI()
    {
        if(externalControl)return;
        Matrix4x4 previous = GUI.matrix;
        GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(Screen.width / 1280f, Screen.height / 720f, 1));
        var title = new GUIStyle(GUI.skin.box) { font = uiFont, fontSize = 24, alignment = TextAnchor.UpperLeft, padding = new RectOffset(18, 18, 12, 8) };
        var label = new GUIStyle(GUI.skin.label) { font = uiFont, fontSize = 21 };
        GUI.Box(new Rect(24, 564, 1120, 132), machineApproach ? "机床上下料演示" : "机械臂抓取演示", title);
        string text = IsBusy ? (Status.StartsWith("Placing") ? "正在放回台面，请稍候…" : "正在抓取并抬起，请稍候…")
            : IsHolding ? "已抓取：再次点击机械臂，将圆柱体放回台面" : "点击机械臂抓取圆柱体，再次点击放下";
        if (Status.Contains("reach")) text = "目标暂时不可达，请再次点击机械臂重试";
        if (machineApproach) text = text.Replace("台面", "机床加工台");
        text = text.Replace("圆柱体", itemDisplayName);
        if (machiningCycle) text = machiningCycle.Message;
        if (IsDamaged) text = "机械臂已损坏，抓放已暂停：再次双击机械臂修复";
        GUI.color = IsDamaged ? new Color(1, .35f, .25f) : Color.white;
        GUI.Label(new Rect(42, 608, 1060, 38), text, label);
        GUI.color = Color.white;
        label.fontSize = 18;
        GUI.Label(new Rect(42, 651, 1060, 35), machiningCycle ? "单击开始加工循环 · 双击损坏/修复 · 右键旋转 · 滚轮缩放 · 中键平移" : "单击抓放 · 双击损坏/修复 · 右键旋转 · 滚轮缩放 · 中键平移 · R 复位视角", label);
        GUI.matrix = previous;
    }
}
