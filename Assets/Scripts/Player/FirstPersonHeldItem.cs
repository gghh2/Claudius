using UnityEngine;

/// <summary>
/// First-person view: places what the hands hold at a point of the view, instead of on the animated hands, which sit
/// at the hip, out of the first-person frame. In third person nothing is touched. Runs after PlayerTorch,
/// PlayerHeldWeapon and PlayerHandTool (they put the props back in the fists every frame).
///   - the torch (<see cref="HandTorch"/>), lower left, the flame upright;
///   - the weapon (<see cref="PlayerHeldWeapon"/>: knife, spear, bow, fishing rod), lower right (BUG-20261214-200039);
///   - the work tool in the fist (<see cref="PlayerHandTool"/>: axe, pickaxe, borrowed hammer, broom...), lower right
///     (BUG-20261217-214155).
/// Everything follows the swing of its hand (<see cref="ArmFollow"/>: the hand's motion around its mean position), so the
/// blows show (user decision 2026-12-17: weapons like tools). The knife's slash and the spear's thrust add a blow of
/// their own (<see cref="StrikeMotion"/>, from <see cref="PlayerWeapon.StrikeStartedAt"/>), whatever the clip does.
/// The aim stays still: no swing while the bow is drawn or shoots, nor while the spear is wound up for a throw.
/// A tool or a weapon rises into the view when it shows. Every field is tunable in Play on the player's component.
/// Added on the player by <see cref="CameraFollow"/> with <see cref="FirstPersonBody"/>.
/// </summary>
[DefaultExecutionOrder(100)]
public class FirstPersonHeldItem : MonoBehaviour
{
    /// <summary>How a prop follows the swing of its hand (hand position relative to its mean, player space, m).</summary>
    [System.Serializable]
    public class ArmFollow
    {
        [Tooltip("How much the prop follows the arm: 0 = still in the view.")]
        [Range(0f, 2f)] public float follow = 1f;
        [Tooltip("Share of the hand's swing (x right, y up, z forward) passed on to the prop's place in the view.")]
        public Vector3 positionGain = new Vector3(0.3f, 0.6f, 0.3f);
        [Tooltip("Prop pitch per meter the hand rises or falls (degrees; the head tips down when the hand goes down).")]
        public float pitchPerMeter = 140f;
        [Tooltip("Prop yaw per meter the hand moves sideways (degrees).")]
        public float yawPerMeter = 0f;

        public ArmFollow() { }

        public ArmFollow(float follow, Vector3 positionGain, float pitchPerMeter, float yawPerMeter)
        {
            this.follow = follow;
            this.positionGain = positionGain;
            this.pitchPerMeter = pitchPerMeter;
            this.yawPerMeter = yawPerMeter;
        }
    }

    /// <summary>
    /// A blow played on the prop in the view: wind-up toward <see cref="fromPosition"/>, strike toward
    /// <see cref="toPosition"/>, back to rest; offsets in camera space, added to the hold pose.
    /// </summary>
    [System.Serializable]
    public class StrikeMotion
    {
        [Tooltip("Length of the blow (s), like the clip (PlayerWeapon).")]
        public float seconds = 0.45f;
        [Tooltip("Wind-up offset (camera space, m).")]
        public Vector3 fromPosition;
        [Tooltip("Wind-up rotation offset (degrees).")]
        public Vector3 fromEuler;
        [Tooltip("Strike offset at the end of the blow (camera space, m).")]
        public Vector3 toPosition;
        [Tooltip("Strike rotation offset (degrees).")]
        public Vector3 toEuler;
        [Tooltip("Share of the blow spent winding up (0-1).")]
        [Range(0f, 1f)] public float windUp = 0.2f;
        [Tooltip("Share of the blow at which the strike reaches its end (0-1); the hit lands about there.")]
        [Range(0f, 1f)] public float strikeEnd = 0.5f;
        [Tooltip("Share of the blow at which the prop starts going back to rest (0-1).")]
        [Range(0f, 1f)] public float returnStart = 0.65f;

        public StrikeMotion() { }

        public StrikeMotion(float seconds, Vector3 fromPosition, Vector3 fromEuler, Vector3 toPosition, Vector3 toEuler,
                            float windUp, float strikeEnd, float returnStart)
        {
            this.seconds = seconds;
            this.fromPosition = fromPosition;
            this.fromEuler = fromEuler;
            this.toPosition = toPosition;
            this.toEuler = toEuler;
            this.windUp = windUp;
            this.strikeEnd = strikeEnd;
            this.returnStart = returnStart;
        }

        /// <summary>Offsets at <paramref name="t"/> (0-1 of the blow).</summary>
        public void Sample(float t, out Vector3 position, out Vector3 euler)
        {
            float envelope = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / Mathf.Max(windUp, 0.01f)))
                           * (1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - returnStart) / Mathf.Max(1f - returnStart, 0.01f))));
            float strike = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - windUp) / Mathf.Max(strikeEnd - windUp, 0.01f)));
            position = Vector3.Lerp(fromPosition, toPosition, strike) * envelope;
            euler = Vector3.Lerp(fromEuler, toEuler, strike) * envelope;
        }
    }

    [Header("Torch")]
    [Tooltip("Torch base position in camera space (x right, y up, z forward), in meters.")]
    public Vector3 torchViewPosition = new Vector3(-0.62f, -0.6f, 0.75f);
    [Tooltip("Forward tilt of the torch (degrees), like PlayerTorch.")]
    public float torchTilt = 15f;
    [Tooltip("The torch follows its hand (position only: the flame stays upright).")]
    public ArmFollow torchFollow = new ArmFollow(0.5f, new Vector3(0.3f, 0.5f, 0.3f), 0f, 0f);

    [Header("Weapons (PlayerHeldWeapon)")]
    [Tooltip("Knife grip position in camera space (x right, y up, z forward), in meters.")]
    public Vector3 knifeViewPosition = new Vector3(0.32f, -0.30f, 0.55f);
    [Tooltip("Knife rotation relative to the view (degrees): the blade points along its +Z.")]
    public Vector3 knifeViewEuler = new Vector3(-15f, -20f, -70f); // rolled: the flat of the blade shows
    [Tooltip("Spear grip position in camera space, in meters.")]
    public Vector3 spearViewPosition = new Vector3(0.42f, -0.55f, 0.55f);
    [Tooltip("Spear rotation relative to the view (degrees).")]
    public Vector3 spearViewEuler = new Vector3(-45f, -8f, 0f);
    [Tooltip("Fishing rod grip position in camera space, in meters.")]
    public Vector3 rodViewPosition = new Vector3(0.36f, -0.45f, 0.5f);
    [Tooltip("Fishing rod rotation relative to the view (degrees): the rod rises ahead, its tip in sight.")]
    public Vector3 rodViewEuler = new Vector3(-30f, -6f, 0f);
    [Tooltip("Bow grip position in camera space, in meters (left hand; mirrored in x when it is in the right hand).")]
    public Vector3 bowViewPosition = new Vector3(-0.26f, -0.16f, 0.85f);
    [Tooltip("Bow rotation relative to the view (degrees): limbs upright, string toward the eye.")]
    public Vector3 bowViewEuler = new Vector3(-80f, 140f, 0f);   // turned so the curve and the string show

    [Tooltip("Knife: follow of the right arm.")]
    public ArmFollow knifeFollow = new ArmFollow(1f, new Vector3(0.5f, 0.5f, 0.4f), 80f, 60f);
    [Tooltip("Spear: follow of the right arm (mostly forward: the thrust).")]
    public ArmFollow spearFollow = new ArmFollow(1f, new Vector3(0.3f, 0.3f, 0.8f), 30f, 0f);
    [Tooltip("Fishing rod: follow of the right arm (the cast).")]
    public ArmFollow rodFollow = new ArmFollow(1f, new Vector3(0.3f, 0.5f, 0.3f), 60f, 0f);
    [Tooltip("Bow: follow of the holding arm, out of the aim (none while drawn or shooting).")]
    public ArmFollow bowFollow = new ArmFollow(0.5f, new Vector3(0.3f, 0.4f, 0.3f), 30f, 0f);
    [Tooltip("Knife and spear outside a blow: share of their follow (walking sway); a blow takes it to 1.")]
    [Range(0f, 1f)] public float weaponIdleFollow = 0.4f;
    [Tooltip("Knife slash, played on the knife in the view: from up right to down left, across the view.")]
    public StrikeMotion knifeSlash = new StrikeMotion(0.45f,
        new Vector3(0.06f, 0.12f, -0.04f), new Vector3(-25f, 20f, 15f),
        new Vector3(-0.22f, -0.08f, 0.14f), new Vector3(25f, -45f, -10f),
        0.25f, 0.55f, 0.65f);
    [Tooltip("Spear thrust, played on the spear in the view: pulled back, then driven forward toward the view's centre, the tip lowered to the aim.")]
    public StrikeMotion spearThrust = new StrikeMotion(0.9f,
        new Vector3(0.02f, -0.03f, -0.12f), new Vector3(8f, 0f, 0f),
        new Vector3(-0.14f, 0.12f, 0.42f), new Vector3(32f, 6f, 0f),
        0.18f, 0.42f, 0.55f);

    [Header("Work tools (PlayerHandTool)")]
    [Tooltip("Short tool grip position in camera space, in meters (hammer, axe, pickaxe, sickle, scraper).")]
    public Vector3 toolViewPosition = new Vector3(0.38f, -0.48f, 0.6f);
    [Tooltip("Short tool rotation relative to the view (degrees): the head (+Z) rises ahead, a little inward.")]
    public Vector3 toolViewEuler = new Vector3(-55f, -15f, 0f);
    [Tooltip("Long tool grip position in camera space, in meters (broom, rake, pitchfork, scythe).")]
    public Vector3 longToolViewPosition = new Vector3(0.32f, -0.38f, 0.5f);
    [Tooltip("Long tool rotation relative to the view (degrees): the head (-Z) goes down ahead, toward the ground.")]
    public Vector3 longToolViewEuler = new Vector3(-145f, -12f, 0f);
    [Tooltip("Work tools: follow of the right arm (chopping, hammering, raking).")]
    public ArmFollow toolFollow = new ArmFollow(1f, new Vector3(0.3f, 0.6f, 0.3f), 140f, 0f);

    [Header("Common")]
    [Tooltip("A tool or a weapon rises into the view over this time when it shows in the fist (s).")]
    public float raiseSeconds = 0.2f;
    [Tooltip("Time for the follow to fade in or out (aim, blow, gesture), in seconds.")]
    public float followBlendSeconds = 0.25f;

    const float HandRestSeconds = 0.8f;   // the arm's mean position, the swing is measured from it
    const float SwingMax = 0.4f;          // m
    const float SwingTiltMax = 50f;       // degrees
    const float RaiseDrop = 0.35f;        // m below its place when it starts rising

    /// <summary>One hand's swing around its mean position (player space), measured once per frame.</summary>
    class Hand
    {
        public readonly HumanBodyBones bone;
        public Transform transform;
        public Vector3 rest, swing;
        public bool restSet;
        public Hand(HumanBodyBones bone) { this.bone = bone; }
    }

    readonly Hand right = new Hand(HumanBodyBones.RightHand);
    readonly Hand left = new Hand(HumanBodyBones.LeftHand);
    Animator animator;

    FirstPersonBody body;
    HandTorch torch;
    Camera cam;
    PlayerHandTool hands;
    PlayerWeaponAnimator weaponAnimator;
    Transform tool, toolParent;
    Vector3 toolLocalPosition;
    Quaternion toolLocalRotation;
    float toolShownAt;
    Transform weapon;
    float weaponShownAt, weaponWeight;

    void Awake() => body = GetComponent<FirstPersonBody>();

    void OnDisable() => RestoreTool();

    void LateUpdate()
    {
        if (body == null || !body.HeadHidden) { RestoreTool(); right.restSet = left.restSet = false; return; }
        if (cam == null) cam = Camera.main;
        if (cam == null) return;
        Transform view = cam.transform;

        PlayerWeapon pw = PlayerIdentity.WeaponOf(this);
        bool striking = Striking(pw, out _);
        MeasureSwing(right, striking);   // a blow is measured from the stance before it
        MeasureSwing(left, false);
        bool steadyAim = SteadyAim(pw);

        PlaceWeapon(view, pw, steadyAim);
        PlaceTool(view);
        PlaceTorch(view, steadyAim);
    }

    // ===== Torch =====

    void PlaceTorch(Transform view, bool steadyAim)
    {
        if (torch == null) torch = GetComponentInChildren<HandTorch>(true);
        if (torch == null || !torch.IsVisible) return;
        Vector3 flatForward = Vector3.ProjectOnPlane(view.forward, Vector3.up);
        if (flatForward.sqrMagnitude < 1e-4f) flatForward = transform.forward;
        Quaternion yaw = Quaternion.LookRotation(flatForward.normalized, Vector3.up);
        Vector3 position = torchViewPosition;
        Vector3 unusedEuler = Vector3.zero;
        if (!steadyAim) ApplyFollow(left.swing, torchFollow, 1f, ref position, ref unusedEuler);
        // Position follows the view (pitch included) and the hand; the flame stays upright.
        torch.transform.SetPositionAndRotation(view.TransformPoint(position), yaw * Quaternion.Euler(torchTilt, 0f, 0f));
    }

    // ===== Weapons =====

    /// <summary>The weapon prop shown in this player's hand (ADR 0003 step 0.3b: no static facade).</summary>
    PlayerHeldWeapon HeldWeapon => PlayerIdentity.HeldWeaponOf(this);

    void PlaceWeapon(Transform view, PlayerWeapon pw, bool steadyAim)
    {
        PlayerHeldWeapon held = HeldWeapon;
        Transform shown = held != null ? held.Shown : null;
        WeaponKind kind = held != null ? held.ShownKind : WeaponKind.Knife;
        bool striking = Striking(pw, out float strikeAge);
        // Follow weight: none while aiming or taking out / putting away, full during a blow, a share otherwise.
        float wanted = steadyAim || pw != null && pw.Gesturing ? 0f
                     : kind == WeaponKind.Knife || kind == WeaponKind.Spear ? (striking ? 1f : weaponIdleFollow)
                     : 1f;
        if (shown != weapon)
        {
            weapon = shown;
            weaponShownAt = Time.time;
            weaponWeight = wanted;
        }
        if (shown == null) return;
        weaponWeight = Mathf.MoveTowards(weaponWeight, wanted, Time.deltaTime / Mathf.Max(followBlendSeconds, 0.01f));

        Vector3 position, euler;
        ArmFollow follow;
        Hand hand = right;
        switch (kind)
        {
            case WeaponKind.Bow:
                position = bowViewPosition;
                euler = bowViewEuler;
                follow = bowFollow;
                if (held.ShownHand == HumanBodyBones.RightHand) position.x = -position.x;
                else hand = left;
                break;
            case WeaponKind.Rod:
                position = rodViewPosition; euler = rodViewEuler; follow = rodFollow;
                break;
            case WeaponKind.Spear:
                position = spearViewPosition; euler = spearViewEuler; follow = spearFollow;
                break;
            default:
                position = knifeViewPosition; euler = knifeViewEuler; follow = knifeFollow;
                break;
        }
        ApplyFollow(hand.swing, follow, weaponWeight, ref position, ref euler);

        // The blow itself, whatever the clip does with the fist.
        StrikeMotion blow = kind == WeaponKind.Knife ? knifeSlash : kind == WeaponKind.Spear ? spearThrust : null;
        if (blow != null && striking && blow.seconds > 0.01f && strikeAge < blow.seconds)
        {
            blow.Sample(strikeAge / blow.seconds, out Vector3 dp, out Vector3 de);
            position += dp;
            euler += de;
        }

        position.y -= RaiseOffset(weaponShownAt);
        shown.SetPositionAndRotation(view.TransformPoint(position), view.rotation * Quaternion.Euler(euler));

        if (kind == WeaponKind.Bow)
        {
            // The nocked arrow points where the shot goes: the reticle's aim point (BUG-20261215-230138).
            Transform arrow = held.NockedArrow;
            if (arrow != null && pw != null)
            {
                Vector3 to = pw.AimPoint - arrow.position;
                if (to.sqrMagnitude < 1f) to = view.forward;
                arrow.rotation = Quaternion.LookRotation(to.normalized, view.up);
            }
        }
    }

    /// <summary>A knife slash or a spear thrust is under way (age in seconds since it started).</summary>
    bool Striking(PlayerWeapon pw, out float age)
    {
        age = pw != null ? Time.time - pw.StrikeStartedAt : float.MaxValue;
        PlayerHeldWeapon held = HeldWeapon;
        if (pw == null || held == null || held.Shown == null) return false;
        WeaponKind kind = held.ShownKind;
        float seconds = kind == WeaponKind.Knife ? knifeSlash.seconds : kind == WeaponKind.Spear ? spearThrust.seconds : 0f;
        return age >= 0f && age < seconds;
    }

    /// <summary>
    /// The aim must stay still: bow drawn, bow shooting (its clip moves the arms), spear wound up for a throw.
    /// </summary>
    bool SteadyAim(PlayerWeapon pw)
    {
        if (pw == null) return false;
        if (pw.IsDrawingBow || pw.Charge > 0f) return true;
        PlayerHeldWeapon held = HeldWeapon;
        if (held == null || held.Shown == null || held.ShownKind != WeaponKind.Bow) return false;
        if (weaponAnimator == null) weaponAnimator = GetComponent<PlayerWeaponAnimator>();
        return weaponAnimator != null && weaponAnimator.Acting && !pw.Gesturing;
    }

    // ===== Work tools =====

    /// <summary>
    /// The work tool of <see cref="PlayerHandTool"/> at a point of the view (BUG-20261217-214155). It rises into the
    /// view when it shows in the fist, and follows the arm: the blows of the axe, the hammer or the pickaxe, the strokes
    /// of the rake show. Its pose in the fist is restored when the view goes back to third person.
    /// </summary>
    void PlaceTool(Transform view)
    {
        if (hands == null) hands = GetComponent<PlayerHandTool>();
        Transform prop = hands != null ? hands.Prop : null;
        if (prop != tool)
        {
            RestoreTool();
            if (prop == null) return;
            tool = prop;
            toolParent = prop.parent;
            toolLocalPosition = prop.localPosition;
            toolLocalRotation = prop.localRotation;
            toolShownAt = Time.time;
            right.restSet = false;
            MeasureSwing(right, false);   // the swing starts from where the hand is now
        }
        if (tool == null) return;

        bool longTool = IsLongTool(hands.HeldId);
        Vector3 position = longTool ? longToolViewPosition : toolViewPosition;
        Vector3 euler = longTool ? longToolViewEuler : toolViewEuler;
        ApplyFollow(right.swing, toolFollow, 1f, ref position, ref euler);
        position.y -= RaiseOffset(toolShownAt);

        tool.SetPositionAndRotation(view.TransformPoint(position), view.rotation * Quaternion.Euler(euler));
    }

    /// <summary>Back to its pose in the fist, if it is still in the fist (a tool laid on the ground keeps its place).</summary>
    void RestoreTool()
    {
        if (tool != null && toolParent != null && tool.parent == toolParent)
        {
            tool.localPosition = toolLocalPosition;
            tool.localRotation = toolLocalRotation;
        }
        tool = null;
        toolParent = null;
    }

    // ===== Arm follow (shared) =====

    /// <summary>Adds the hand's swing to a pose in the view: position offset, pitch from the height, yaw from the side.</summary>
    static void ApplyFollow(Vector3 swing, ArmFollow follow, float weight, ref Vector3 position, ref Vector3 euler)
    {
        if (follow == null) return;
        Vector3 s = swing * (follow.follow * weight);
        position += Vector3.Scale(s, follow.positionGain);
        euler.x += Mathf.Clamp(-s.y * follow.pitchPerMeter, -SwingTiltMax, SwingTiltMax);
        euler.y += Mathf.Clamp(s.x * follow.yawPerMeter, -SwingTiltMax, SwingTiltMax);
    }

    /// <summary>How far below its place the prop still is, rising into the view after it showed (m).</summary>
    float RaiseOffset(float shownAt)
    {
        float raise = raiseSeconds > 0f ? Mathf.Clamp01((Time.time - shownAt) / raiseSeconds) : 1f;
        return (1f - Mathf.SmoothStep(0f, 1f, raise)) * RaiseDrop;
    }

    /// <summary>
    /// The hand's position relative to its mean position (player space, m, clamped), kept in <see cref="Hand.swing"/>.
    /// <paramref name="freezeRest"/>: the mean does not move (a blow is measured from the stance before it).
    /// </summary>
    void MeasureSwing(Hand hand, bool freezeRest)
    {
        if (hand.transform == null)
        {
            if (animator == null)
            {
                PlayerControllerCC controller = GetComponent<PlayerControllerCC>();
                animator = controller != null && controller.animator != null ? controller.animator : GetComponentInChildren<Animator>();
            }
            if (animator != null && animator.isHuman) hand.transform = animator.GetBoneTransform(hand.bone);
            if (hand.transform == null) { hand.swing = Vector3.zero; return; }
        }
        Vector3 local = transform.InverseTransformPoint(hand.transform.position);
        if (!hand.restSet) { hand.rest = local; hand.restSet = true; }
        if (!freezeRest) hand.rest = Vector3.Lerp(hand.rest, local, 1f - Mathf.Exp(-Time.deltaTime / HandRestSeconds));
        hand.swing = Vector3.ClampMagnitude(local - hand.rest, SwingMax);
    }

    /// <summary>Broom, rake, pitchfork, scythe: held through the fist, head below it (NPCChoreTools).</summary>
    static bool IsLongTool(string id)
    {
        const string prefix = "outil:";
        if (string.IsNullOrEmpty(id) || !id.StartsWith(prefix)) return false;
        ToolKind kind;
        if (!System.Enum.TryParse(id.Substring(prefix.Length), out kind)) return false;
        return kind == ToolKind.Broom || kind == ToolKind.Rake || kind == ToolKind.Pitchfork || kind == ToolKind.Scythe;
    }
}
