using UnityEngine;

/// <summary>
/// Drives an NPC body's humanoid Animator from what the NPC does:
/// - Speed / LocoSpeed / MoveAnimSpeed from the ground speed actually travelled:
///   LocoSpeed (body scale removed) drives the walk / jog blend tree of the UAL clips
///   (<see cref="UALLocomotion"/>), MoveAnimSpeed speeds it up beyond the jog;
/// - the LanternArm layer (right arm raised) while the NPC carries a lantern
///   (<see cref="NPCLanterns.IsCarrying"/>);
/// - IsTalking in a dialogue with the player (<see cref="NPCMovement.IsInDialogue"/>)
///   or in a chat set by <see cref="NPCRoutine"/> through <see cref="SetAttention"/>:
///   the NPC turns to its interlocutor and looks at them (head IK).
/// - Pose (<see cref="BodyPose"/>): seated on a stump or on the ground, lying, set by
///   <see cref="NPCRoutine"/> (evening vigil at the hamlet fire, night outdoors). Seated, the
///   body is raised / lowered so the hips land on the seat, the feet IK is off and the NPC does
///   not turn on the spot (the head look-at does the work);
/// - the LanternArm layer is held at a partial weight that drops while walking, so the arm
///   keeps some of the walk swing instead of a stiff raised arm.
/// Out of dialogue the head glances at a player passing close by.
/// Added by <see cref="NPCAppearance"/> on the model (same GameObject as the
/// Animator, required for OnAnimatorIK).
/// </summary>
[RequireComponent(typeof(Animator))]
public class NPCAnimator : MonoBehaviour
{
    static readonly int SpeedId = Animator.StringToHash("Speed");
    static readonly int LocoSpeedId = Animator.StringToHash(UALLocomotion.LocoSpeedParam);
    static readonly int MoveAnimSpeedId = Animator.StringToHash(UALLocomotion.MoveRateParam);
    static readonly int IsTalkingId = Animator.StringToHash("IsTalking");
    static readonly int PoseId = Animator.StringToHash(UALLocomotion.PoseParam);

    const float TurnSpeed = 6f;          // slerp rate when facing the interlocutor
    const float SpeedSmoothing = 10f;    // exp. smoothing rate of the measured speed
    const float LookAtBlendRate = 3f;    // look-at weight change per second
    const float EyeHeight = 1.6f;        // look-at point above a character's pivot
    const float LanternIdleWeight = 0.8f;   // lantern pose weight standing still
    const float LanternWalkWeight = 0.45f;  // ... at a walk and above: the walk swing shows through
    const float SeatOffsetRate = 1.5f;      // m/s of the seat height adjustment

    NPCAppearanceConfig config;
    Animator animator;
    Transform root;
    NPCMovement movement;
    NPCRoutine routine;
    int lanternLayer = -1;
    RuntimeAnimatorController layersReadFrom; // the controller may be assigned after Awake
    Transform player;
    Vector3 lastPosition;
    float smoothedSpeed;
    float lookAtWeight;
    Transform attentionTarget;
    bool attentionTalking;
    bool hasPoseParam;
    BodyPose pose;
    float seatHeight;
    Vector3 baseLocalPosition;
    bool baseCaptured;
    float seatOffset;
    FootPlantIK footIK;
    Shop shop;

    public void Init(NPCAppearanceConfig appearanceConfig)
    {
        config = appearanceConfig;
    }

    /// <summary>
    /// Turn to and look at <paramref name="target"/> (null = none); with
    /// <paramref name="talking"/>, play the talk state. A dialogue with the player overrides it.
    /// </summary>
    public void SetAttention(Transform target, bool talking)
    {
        attentionTarget = target;
        attentionTalking = target != null && talking;
    }

    /// <summary>Body pose; <paramref name="seatSurfaceHeight"/> = height of the seat above the feet (SitSeat).</summary>
    public void SetPose(BodyPose newPose, float seatSurfaceHeight = 0f)
    {
        pose = newPose;
        seatHeight = seatSurfaceHeight;
    }

    public BodyPose Pose => pose;

    /// <summary>Seat surface height of the current pose (network replication, lot mp_pnj).</summary>
    public float SeatHeight => seatHeight;

    /// <summary>Who the NPC faces in a dialogue held by a network client (host side, lot mp_pnj); null: the local player.</summary>
    public Transform DialogueFocus { get; set; }

    /// <summary>The root was moved by script (seat snap, teleport): no fake speed spike.</summary>
    public void Teleported()
    {
        lastPosition = root.position;
        smoothedSpeed = 0f;
    }

    void Awake()
    {
        animator = GetComponent<Animator>();
        footIK = GetComponent<FootPlantIK>();
        root = transform.parent != null ? transform.parent : transform;
        movement = root.GetComponent<NPCMovement>();
        routine = root.GetComponent<NPCRoutine>();
        shop = root.GetComponent<Shop>();
        lastPosition = root.position;
    }

    void Start()
    {
        PlayerControllerCC pc = PlayerRegistry.Local;
        if (pc != null) player = pc.transform;
    }

    void Update()
    {
        if (animator == null || config == null) return;
        // The dialogue panel pauses the game (timeScale 0): the NPC still turns to the player,
        // stands up and looks at them, on unscaled time (animator included) for the whole talk.
        bool inDialogue = movement != null && movement.IsInDialogue;
        UseUnscaledTime(inDialogue);
        float dt = inDialogue ? Time.unscaledDeltaTime : Time.deltaTime;
        if (dt <= 0f) return;

        Vector3 delta = root.position - lastPosition;
        delta.y = 0f;
        lastPosition = root.position;

        Transform focus = inDialogue ? (DialogueFocus != null ? DialogueFocus : player) : attentionTarget;
        bool talking = inDialogue || attentionTalking;

        float speed = talking ? 0f : delta.magnitude / dt;
        smoothedSpeed = Mathf.Lerp(smoothedSpeed, speed, 1f - Mathf.Exp(-SpeedSmoothing * dt));

        float bodyScale = Mathf.Max(0.01f, transform.lossyScale.y);
        animator.SetFloat(SpeedId, smoothedSpeed);
        float locoSpeed = smoothedSpeed / bodyScale;
        animator.SetFloat(LocoSpeedId, locoSpeed);
        animator.SetFloat(MoveAnimSpeedId, UALLocomotion.RateAbove(locoSpeed, UALLocomotion.JogSpeed));
        animator.SetBool(IsTalkingId, talking);
        if (layersReadFrom != animator.runtimeAnimatorController)
        {
            layersReadFrom = animator.runtimeAnimatorController;
            lanternLayer = layersReadFrom != null ? animator.GetLayerIndex(UALLocomotion.LanternLayer) : -1;
            hasPoseParam = false;
            if (layersReadFrom != null)
                foreach (AnimatorControllerParameter p in animator.parameters)
                    if (p.nameHash == PoseId && p.type == AnimatorControllerParameterType.Int) hasPoseParam = true;
        }
        UpdateLantern(dt, locoSpeed);
        UpdatePose(dt, bodyScale);

        if (focus != null && smoothedSpeed < 0.3f && pose == BodyPose.Stand) Face(focus, dt);

        float targetWeight = 0f;
        Transform passer;
        if (focus != null) targetWeight = config.talkLookAtWeight;
        else if (AtCounter())
            targetWeight = config.talkLookAtWeight; // a keeper looks at the customer at its counter (head and chest)
        else if (config.glanceDistance > 0f
                 && (passer = PlayerRegistry.NearestTransform(root.position)) != null   // world: the nearest player (ADR 0003)
                 && (passer.position - root.position).sqrMagnitude < config.glanceDistance * config.glanceDistance
                 && IsInFront(passer.position))
            targetWeight = config.talkLookAtWeight * 0.6f;
        lookAtWeight = Mathf.MoveTowards(lookAtWeight, targetWeight, LookAtBlendRate * dt);
    }

    void UpdateLantern(float dt, float locoSpeed)
    {
        if (lanternLayer < 0 || lanternLayer >= animator.layerCount) return;
        bool carrying = routine != null && NPCLanterns.IsCarrying(routine);
        float walk = Mathf.Clamp01(locoSpeed / UALLocomotion.WalkSpeed);
        float target = carrying ? Mathf.Lerp(LanternIdleWeight, LanternWalkWeight, walk) : 0f;
        animator.SetLayerWeight(lanternLayer, Mathf.MoveTowards(animator.GetLayerWeight(lanternLayer), target, 4f * dt));
    }

    void UpdatePose(float dt, float bodyScale)
    {
        BodyPose shown = hasPoseParam ? pose : BodyPose.Stand;
        if (hasPoseParam) animator.SetInteger(PoseId, (int)shown);
        if (footIK != null) footIK.enabled = shown == BodyPose.Stand;

        // Seated: hips on the seat surface (the clip's own seat height differs from the stump's).
        float targetOffset = shown == BodyPose.SitSeat ? seatHeight - UALLocomotion.SeatHipsHeight * bodyScale : 0f;
        targetOffset = Mathf.Clamp(targetOffset, -0.4f, 0.4f);
        if (seatOffset == 0f && targetOffset == 0f) { baseCaptured = false; return; } // standing: hands off the transform
        if (!baseCaptured) { baseLocalPosition = transform.localPosition; baseCaptured = true; }
        seatOffset = Mathf.MoveTowards(seatOffset, targetOffset, SeatOffsetRate * dt);
        transform.localPosition = baseLocalPosition + Vector3.up * (seatOffset / Mathf.Max(0.01f, root.lossyScale.y));
    }

    /// <summary>Animator on unscaled time during a dialogue (game paused), back to its own mode after.</summary>
    void UseUnscaledTime(bool on)
    {
        if (on == unscaledForDialogue) return;
        unscaledForDialogue = on;
        if (on)
        {
            modeBeforeDialogue = animator.updateMode;
            animator.updateMode = AnimatorUpdateMode.UnscaledTime;
        }
        else animator.updateMode = modeBeforeDialogue;
    }

    bool unscaledForDialogue;
    AnimatorUpdateMode modeBeforeDialogue = AnimatorUpdateMode.Normal;

    void Face(Transform target, float dt)
    {
        Vector3 to = target.position - root.position;
        to.y = 0f;
        if (to.sqrMagnitude < 0.01f) return;
        root.rotation = Quaternion.Slerp(root.rotation, Quaternion.LookRotation(to), 1f - Mathf.Exp(-TurnSpeed * dt));
    }

    /// <summary>A keeper with something to sell, the player at its counter and not behind it (the head cannot turn that far).</summary>
    bool AtCounter()
    {
        if (shop == null || player == null || !shop.HasCatalog || !shop.PlayerInRange) return false;
        Vector3 to = player.position - root.position;
        to.y = 0f;
        return to.sqrMagnitude > 0.01f && Vector3.Dot(root.forward, to.normalized) > -0.3f;
    }

    bool IsInFront(Vector3 point)
    {
        Vector3 to = point - root.position;
        to.y = 0f;
        return Vector3.Dot(root.forward, to.normalized) > 0.2f;
    }

    Transform LookTarget
    {
        get
        {
            if (movement != null && movement.IsInDialogue) return DialogueFocus != null ? DialogueFocus : player;
            return attentionTarget != null ? attentionTarget : player;
        }
    }

    void OnAnimatorIK(int layerIndex)
    {
        Transform target = LookTarget;
        if (target == null || lookAtWeight <= 0.001f)
        {
            animator.SetLookAtWeight(0f);
            return;
        }
        animator.SetLookAtWeight(lookAtWeight, 0.15f, 0.8f, 1f, 0.6f);
        animator.SetLookAtPosition(target.position + Vector3.up * EyeHeight * Mathf.Max(0.5f, target.lossyScale.y));
    }
}
