using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 第一人称漫游控制器：鼠标环视、WASD 行走、Shift 疾跑、空格跳跃。
/// F 在第一人称与全景观察之间切换；Esc 释放鼠标，点击画面重新锁定；
/// 在第一人称里按 R 回到出生点。
/// </summary>
[RequireComponent(typeof(CharacterController))]
public class FirstPersonWalker : MonoBehaviour
{
    [Header("移动")]
    [Tooltip("常规行走速度（米/秒）")]
    public float walkSpeed = 2.4f;
    [Tooltip("按住 Shift 时的疾跑速度（米/秒）")]
    public float sprintSpeed = 6.0f;
    [Tooltip("水平速度趋近目标值的快慢，越大越跟手")]
    public float acceleration = 16f;
    [Tooltip("空中操控力度，0 表示完全无法在空中改变方向")]
    [Range(0f, 1f)] public float airControl = 0.35f;
    [Tooltip("跳跃高度（米）")]
    public float jumpHeight = 1.1f;
    [Tooltip("重力加速度，负数")]
    public float gravity = -22f;

    [Header("视角")]
    [Tooltip("第一人称相机（留空则自动用 firstPersonCamera）")]
    public Transform head;
    [Tooltip("鼠标灵敏度：鼠标每移动 1 像素转多少度")]
    public float mouseSensitivity = 0.13f;
    [Range(-89f, 0f)] public float minPitch = -85f;
    [Range(0f, 89f)] public float maxPitch = 85f;

    [Header("手持物体视角限制")]
    [SerializeField, InspectorName("开始减速位置"), Range(0f, .95f)]
    [Tooltip("0 是画面中心，1 是边缘。数值越大，越晚开始减速。")]
    float carryResistanceStart = .05f;
    [SerializeField, InspectorName("视角边缘限制"), Range(.1f, 1f)]
    [Tooltip("手持物体中心最多能偏离到画面的什么位置。")]
    float carryScreenEdge = .97f;
    [SerializeField, InspectorName("中段转动灵活度"), Range(0f, 1f)]
    [Tooltip("数值越大，从开始减速到边缘这段越容易拖动。")]
    float carryTurnResponse = .2f;

    [Header("与全景视图联动")]
    [Tooltip("第一人称相机，进入漫游时启用")]
    public Camera firstPersonCamera;
    [Tooltip("整线全景相机，进入漫游时停用（AudioListener 仍保留，声音不受影响）")]
    public Camera overviewCamera;
    [Tooltip("全景相机上的控制脚本（FactoryLayoutView）")]
    public Behaviour overviewControl;

    [Header("启动")]
    public bool startInFirstPerson = true;
    public bool lockCursorOnStart = true;

    const float CoyoteTime = 0.12f;      // 离开地面后仍可起跳的宽限
    const float JumpBufferTime = 0.12f;  // 落地前提前按跳的缓存

    CharacterController controller;
    Font font;
    internal Font HudFont=>font;

    Vector3 horizontalVelocity;
    float verticalVelocity;
    float yaw, pitch;
    float coyoteTimer, jumpBufferTimer;
    CollisionFlags lastFlags;
    bool firstPerson;
    public bool IsFirstPerson => firstPerson;
    public bool InteractionOpen { get; private set; }
    FactoryPlayerInteraction interaction;
    FactoryCarryInteraction carry;
    FactoryRestrictedZone[] equipmentZones;

    Vector3 spawnPosition;
    float spawnYaw;

    void Awake()
    {
        controller = GetComponent<CharacterController>();
        interaction=GetComponent<FactoryPlayerInteraction>();
        if(!interaction)interaction=gameObject.AddComponent<FactoryPlayerInteraction>();
        carry=GetComponent<FactoryCarryInteraction>();
        if(!carry)carry=gameObject.AddComponent<FactoryCarryInteraction>();
        equipmentZones=FindObjectsByType<FactoryRestrictedZone>(FindObjectsSortMode.None);
        if (head == null && firstPersonCamera != null) head = firstPersonCamera.transform;
        if (firstPersonCamera == null && head != null) firstPersonCamera = head.GetComponent<Camera>();

        if(firstPersonCamera)firstPersonCamera.GetUniversalAdditionalCameraData();

        yaw = transform.eulerAngles.y;
        if (head != null) pitch = NormalizePitch(head.localEulerAngles.x);

        spawnPosition = transform.position;
        spawnYaw = yaw;

        font = Font.CreateDynamicFontFromOSFont("Microsoft YaHei", 20);
    }

    void Start()
    {
        SetFirstPerson(startInFirstPerson);
        if (startInFirstPerson && !lockCursorOnStart) UnlockCursor();
    }

    void OnDisable()
    {
        UnlockCursor();
    }

    void OnApplicationFocus(bool focused)
    {
        // 从别的窗口切回来时恢复锁定；切走时先释放，免得鼠标被“吃掉”
        if (!focused) UnlockCursor();
        else if (firstPerson && !InteractionOpen) LockCursor();
    }

    void Update()
    {
        var kb = Keyboard.current;
        var mouse = Mouse.current;

        if (kb != null)
        {
            if (kb.fKey.wasPressedThisFrame && !InteractionOpen) SetFirstPerson(!firstPerson);
            if (kb.escapeKey.wasPressedThisFrame)
            {
                if (InteractionOpen && interaction) interaction.Close();
                else if (!firstPerson) DirectFactoryControls.DismissPage();
                else UnlockCursor();
            }
        }

        if (!firstPerson || InteractionOpen) return;

        // 鼠标被释放后，点击画面重新锁定（不会误触发场景里的 UI）
        if (mouse != null && mouse.leftButton.wasPressedThisFrame && Cursor.lockState != CursorLockMode.Locked)
            LockCursor();

        if (mouse != null && Cursor.lockState == CursorLockMode.Locked)
            Look(mouse.delta.ReadValue());

        if (kb != null && kb.rKey.wasPressedThisFrame) Respawn();

        Move(kb);
    }

    public void SetInteractionOpen(bool open)
    {
        InteractionOpen=open;
        horizontalVelocity=Vector3.zero;
        if(open)UnlockCursor();else if(firstPerson)LockCursor();
    }

    // ---------------- 视角 ----------------

    void Look(Vector2 delta)
    {
        float nextYaw=yaw+delta.x*mouseSensitivity;
        float nextPitch=Mathf.Clamp(pitch-delta.y*mouseSensitivity,minPitch,maxPitch);
        if(head && firstPersonCamera && carry && carry.IsHolding)
        {
            float turn=nextYaw-yaw, tilt=nextPitch-pitch;
            if(turn*turn+tilt*tilt>.0000001f)
            {
                float screenEdge=carryScreenEdge;
                float resistanceStart=Mathf.Min(carryResistanceStart,screenEdge-.01f);
                float current=HeldScreenEdge(yaw,pitch,out _);
                float proposed=HeldScreenEdge(nextYaw,nextPitch,out float obstruction);
                if(proposed>current+.0001f)
                {
                    float midpoint=(current+Mathf.Min(proposed,screenEdge))*.5f;
                    float remaining=1f-Mathf.InverseLerp(resistanceStart,screenEdge,midpoint);
                    float fraction=remaining*Mathf.Lerp(remaining,1f,carryTurnResponse);
                    // Only damp motion away from the carried object. Turning back stays free.
                    fraction*=1f-.45f*obstruction*Mathf.SmoothStep(0,1,Mathf.Clamp01(midpoint/.32f));
                    float limit=Mathf.Max(current,screenEdge);
                    if(HeldScreenEdge(yaw+turn*fraction,pitch+tilt*fraction,out _)>limit)
                    {
                        float low=0f,high=fraction;
                        for(int i=0;i<7;i++)
                        {
                            float middle=(low+high)*.5f;
                            if(HeldScreenEdge(yaw+turn*middle,pitch+tilt*middle,out _)<=limit)low=middle;
                            else high=middle;
                        }
                        fraction=low;
                    }
                    nextYaw=yaw+turn*fraction;
                    nextPitch=pitch+tilt*fraction;
                }
            }
        }
        yaw=nextYaw;
        pitch=nextPitch;

        transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        if (head != null) head.localRotation = Quaternion.Euler(pitch, 0f, 0f);
    }

    float HeldScreenEdge(float candidateYaw,float candidatePitch,out float obstruction)
    {
        var body=Quaternion.Euler(0f,candidateYaw,0f);
        var view=body*Quaternion.Euler(Mathf.Clamp(candidatePitch,minPitch,maxPitch),0f,0f);
        var eye=transform.position+body*Vector3.Scale(head.localPosition,transform.lossyScale);
        var center=carry.ViewCenter(head.position,head.forward,eye,view*Vector3.forward,out obstruction);
        var local=Quaternion.Inverse(view)*(center-eye);
        if(local.z<=.001f)return float.PositiveInfinity;
        float halfHeight=local.z*Mathf.Tan(firstPersonCamera.fieldOfView*.5f*Mathf.Deg2Rad);
        return Mathf.Max(Mathf.Abs(local.x)/(halfHeight*firstPersonCamera.aspect),Mathf.Abs(local.y)/halfHeight);
    }

    // ---------------- 移动 ----------------

    void Move(Keyboard kb)
    {
        Vector2 input = Vector2.zero;
        if (kb != null)
        {
            if (kb.wKey.isPressed || kb.upArrowKey.isPressed) input.y += 1f;
            if (kb.sKey.isPressed || kb.downArrowKey.isPressed) input.y -= 1f;
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) input.x += 1f;
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) input.x -= 1f;
        }
        if (input.sqrMagnitude > 1f) input.Normalize();

        bool sprinting = kb != null && (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed);
        var tuning=carry && carry.UseFactoryHandling?FactoryHandlingSettings.Current:null;
        float speed = sprinting ? (tuning?tuning.sprint:sprintSpeed) : walkSpeed;
        if(carry)speed=Mathf.Min(speed,carry.WalkLimit);

        Vector3 wish = transform.right * input.x + transform.forward * input.y;
        Vector3 targetVelocity = wish * speed;

        bool onGround = controller.isGrounded || (lastFlags & CollisionFlags.Below) != 0;
        float accel = onGround ? acceleration : acceleration * airControl;
        if(tuning && onGround)accel=input.sqrMagnitude<.001f?tuning.braking:
            Vector3.Dot(horizontalVelocity,wish)<0f?tuning.turning:tuning.acceleration;
        horizontalVelocity = Vector3.MoveTowards(horizontalVelocity, targetVelocity, accel * Time.deltaTime);

        // 起跳：落地宽限 + 按键缓存，避免“明明按了却没跳”
        float dt = Time.deltaTime;
        if (onGround)
        {
            coyoteTimer = CoyoteTime;
            if (verticalVelocity < 0f) verticalVelocity = -2f;   // 贴地，避免台阶上抖动
        }
        else
        {
            coyoteTimer -= dt;
        }

        if (kb != null && kb.spaceKey.wasPressedThisFrame) jumpBufferTimer = JumpBufferTime;
        else jumpBufferTimer -= dt;

        if (jumpBufferTimer > 0f && coyoteTimer > 0f)
        {
            verticalVelocity = Mathf.Sqrt(2f * Mathf.Abs(gravity) * jumpHeight);
            jumpBufferTimer = 0f;
            coyoteTimer = 0f;
            onGround = false;
        }

        verticalVelocity = Mathf.Max(verticalVelocity + gravity * dt, -50f);

        Vector3 motion = horizontalVelocity + Vector3.up * verticalVelocity;
        var displacement=motion*dt;
        foreach(var zone in equipmentZones)if(zone && zone.isActiveAndEnabled)
            displacement=zone.Slide(transform.position,displacement);
        if(carry && carry.IsHolding)displacement=carry.LimitWalking(displacement);
        lastFlags = carry && carry.isActiveAndEnabled
            ? carry.MovePlayer(controller, displacement, onGround ? wish : Vector3.zero)
            : controller.Move(displacement);

        // 顶到天花板就把上升速度清掉
        if ((lastFlags & CollisionFlags.Above) != 0 && verticalVelocity > 0f) verticalVelocity = 0f;
    }

    void Respawn()
    {
        if(carry)carry.Release();
        controller.enabled = false;
        transform.position = spawnPosition;
        controller.enabled = true;
        yaw = spawnYaw;
        pitch = 0f;
        horizontalVelocity = Vector3.zero;
        verticalVelocity = 0f;
        transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        if (head != null) head.localRotation = Quaternion.identity;
    }

    // ---------------- 视图切换 ----------------

    public void SetFirstPerson(bool on)
    {
        if(carry)carry.Release();
        if(interaction)interaction.Close();
        firstPerson = on;

        // Unregister the outgoing camera before registering the selected one.
        // This also refreshes URP camera state after repeated view switches.
        if (firstPersonCamera != null) firstPersonCamera.enabled = false;
        if (overviewCamera != null) overviewCamera.enabled = false;
        if (overviewControl != null) overviewControl.enabled = !on;

        // 让 Camera.main 始终指向正在渲染的那台相机：场景里的点击检测（DirectFactoryControls）
        // 用的是 Camera.main，只停用相机而不改标签会让它变成 null 并抛空引用。
        if (firstPersonCamera != null && overviewCamera != null &&
            firstPersonCamera.gameObject != overviewCamera.gameObject)
        {
            firstPersonCamera.gameObject.tag = on ? "MainCamera" : "Untagged";
            overviewCamera.gameObject.tag = on ? "Untagged" : "MainCamera";
        }

        if(firstPersonCamera)firstPersonCamera.enabled=on;
        if(overviewCamera)overviewCamera.enabled=!on;
        if (on) LockCursor(); else UnlockCursor();
    }

    static void LockCursor()
    {
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    static void UnlockCursor()
    {
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    static float NormalizePitch(float angle)
    {
        angle %= 360f;
        return angle > 180f ? angle - 360f : angle;
    }

    // ---------------- 提示 ----------------

    void OnGUI()
    {
        if (!firstPerson || InteractionOpen) return;

        // 准星
        float cx = Screen.width * 0.5f, cy = Screen.height * 0.5f;
        GUI.color = new Color(0f, 0f, 0f, 0.55f);
        GUI.DrawTexture(new Rect(cx - 3f, cy - 3f, 6f, 6f), Texture2D.whiteTexture);
        GUI.color = carry && carry.IsTargetBlocked ? new Color(1f,.42f,.30f) :
            (carry && carry.HasTarget) || (interaction && interaction.HasInteractionTarget) ? new Color(.38f,.92f,.70f) : new Color(1f,1f,1f,.9f);
        GUI.DrawTexture(new Rect(cx - 2f, cy - 2f, 4f, 4f), Texture2D.whiteTexture);
        GUI.color = Color.white;

        // 操作提示（左下角，跟随分辨率缩放）
        float scale = FactoryCarryInteraction.Scale;
        Matrix4x4 previous = GUI.matrix;
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));

        float boxWidth = 509f;
        float boxHeight = 70f;
        float left = 20f;
        float top = Screen.height / scale - boxHeight - 20f;

        FactoryGUI.Panel(new Rect(left, top, boxWidth, boxHeight));
        var label = FactoryGUI.Text(font,17,true);
        bool locked = Cursor.lockState == CursorLockMode.Locked;
        GUI.Label(new Rect(left + 16f, top + 8f, boxWidth - 32f, 25f),
            "WASD 移动   ·   Shift 疾跑   ·   空格跳跃", label);
        GUI.Label(new Rect(left + 16f, top + 36f, boxWidth - 32f, 25f),
            locked ? "E 设备交互   ·   F 全景   ·   Esc 释放鼠标   ·   R 返回"
                   : "鼠标已释放 · 点击画面继续环视 · F 返回全景观察", label);

        GUI.matrix = previous;
    }
}
