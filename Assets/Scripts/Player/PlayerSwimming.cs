using System;
using UnityEngine;

/// <summary>Where the player stands relative to the water.</summary>
public enum WaterState
{
    Dry,
    /// <summary>Feet in the water, ground under them: walking, slowed by the depth.</summary>
    Wading,
    /// <summary>Water deeper than chest height: floating at the surface.</summary>
    Swimming
}

/// <summary>
/// Water state and swim locomotion of the player. Driven by
/// <see cref="PlayerControllerCC"/>, which calls <see cref="UpdateWaterState"/>
/// every frame, then either walks (slowed by <see cref="WadeSpeedFactor"/>) or
/// applies <see cref="ComputeSwimDisplacement"/>.
///
/// - Swimming starts when the water is deeper than chest height and the feet
///   are well under the surface; it stops when the ground rises again
///   (hysteresis between <see cref="swimEnterDepth"/> and <see cref="swimExitDepth"/>).
/// - Buoyancy: a damped spring holds the feet <see cref="floatDepth"/> under the
///   surface (chest at the waterline, head above) with a gentle bob. No diving.
/// - Shore step-up: swimming into a ledge up to <see cref="maxStepUp"/> high lifts
///   the player onto it, so a steep bank never traps them in the water.
///
/// Effects (sound, particles, pose, torch) live in <see cref="PlayerSwimEffects"/>,
/// which listens to <see cref="StateChanged"/> and <see cref="Splashed"/>.
/// </summary>
[RequireComponent(typeof(CharacterController))]
public class PlayerSwimming : MonoBehaviour
{
    [Header("Depth thresholds (m of water above the ground)")]
    [Tooltip("Swimming starts when the water is deeper than this (about chest height)")]
    public float swimEnterDepth = 1.25f;
    [Tooltip("Swimming stops when the water gets shallower than this (lower than the enter depth: no flicker)")]
    public float swimExitDepth = 1.0f;
    [Tooltip("Shallower water than this is ignored (puddles, damp shore)")]
    public float wadeMinDepth = 0.15f;
    [Tooltip("To start swimming the feet must be at least this deep (a jump over deep water does not count)")]
    public float swimEntryImmersion = 0.9f;
    public LayerMask groundLayers = Physics.DefaultRaycastLayers;

    [Header("Wading")]
    [Tooltip("Walking speed multiplier when the water reaches the swim threshold (1 at ankle depth)")]
    [Range(0.2f, 1f)] public float wadeMinSpeedFactor = 0.55f;

    [Header("Swimming speed (fraction of the walk speed)")]
    [Range(0.1f, 1.5f)] public float swimSpeedFactor = 0.55f;
    [Tooltip("Shift held: faster, but drains stamina fast")]
    [Range(0.1f, 1.5f)] public float sprintSwimSpeedFactor = 0.85f;
    [Tooltip("Out of stamina: the player crawls to the shore (no drowning)")]
    [Range(0.05f, 1f)] public float exhaustedSpeedFactor = 0.22f;
    [Tooltip("Horizontal acceleration while stroking (m/s²)")]
    public float acceleration = 4f;
    [Tooltip("Horizontal deceleration when no key is held (m/s²): the body glides to a stop")]
    public float drag = 2.5f;

    [Header("Buoyancy")]
    [Tooltip("Feet depth under the surface while floating: chest at the waterline, head above")]
    public float floatDepth = 1.25f;
    [Tooltip("Spring pulling the body to its floating height")]
    public float buoyancyStiffness = 18f;
    [Tooltip("Damping of that spring (about 2·√stiffness = no bounce)")]
    public float buoyancyDamping = 6.5f;
    [Tooltip("Fastest sink speed kept when falling into the water (m/s): the water brakes the fall")]
    public float maxEntrySinkSpeed = 4f;
    public float bobAmplitude = 0.05f;
    [Tooltip("Bobs per second")]
    public float bobFrequency = 0.55f;

    [Header("Kick (Space)")]
    [Tooltip("Upward speed of a kick at the surface (m/s)")]
    public float kickVelocity = 2.2f;
    public float kickCooldown = 0.6f;

    [Header("Stamina drain (per second)")]
    public float treadStaminaDrain = 0.5f;
    public float swimStaminaDrain = 2f;
    public float sprintSwimStaminaDrain = 22f;
    public float kickStaminaCost = 4f;

    [Header("Shore step-up")]
    [Tooltip("Highest ledge (m above the feet) the swimmer climbs onto automatically")]
    public float maxStepUp = 0.9f;
    [Tooltip("Rise speed while climbing onto a ledge (m/s)")]
    public float stepUpSpeed = 2.5f;
    [Tooltip("How far ahead of the body the ledge is looked for (m)")]
    public float stepProbeDistance = 0.35f;

    public WaterState State { get; private set; }
    public bool IsSwimming => State == WaterState.Swimming;
    public bool IsInWater => State != WaterState.Dry;
    /// <summary>Water depth above the ground under the player (m).</summary>
    public float Depth { get; private set; }
    /// <summary>Horizontal swim speed (m/s).</summary>
    public float HorizontalSpeed => horizontalVelocity.magnitude;
    /// <summary>Horizontal swim speed relative to the normal swim speed (1 = normal stroke, ~1.5 = sprint).</summary>
    public float SwimSpeedNormalized { get; private set; }
    public bool IsSprintSwimming { get; private set; }
    /// <summary>True while the swimmer is being lifted onto a ledge.</summary>
    public bool IsClimbingOut => stepUpTimer > 0f;

    /// <summary>Walking speed multiplier for the current depth (1 when dry or swimming).</summary>
    public float WadeSpeedFactor
    {
        get
        {
            if (State != WaterState.Wading) return 1f;
            float t = Mathf.InverseLerp(wadeMinDepth, swimEnterDepth, Depth);
            return Mathf.Lerp(1f, wadeMinSpeedFactor, t);
        }
    }

    /// <summary>Stamina spent per second in the current state (0 out of the water).</summary>
    public float StaminaDrainPerSecond
    {
        get
        {
            if (!IsSwimming) return 0f;
            if (IsSprintSwimming) return sprintSwimStaminaDrain;
            return SwimSpeedNormalized > 0.15f ? swimStaminaDrain : treadStaminaDrain;
        }
    }

    /// <summary>Raised on every state change (previous, new).</summary>
    public event Action<WaterState, WaterState> StateChanged;
    /// <summary>Raised when the body hits the water hard enough to splash (strength 0..1).</summary>
    public event Action<float> Splashed;

    CharacterController controller;
    Vector3 horizontalVelocity;
    float verticalVelocity;
    float bobPhase;
    float stepUpTimer;
    float kickTimer;

    void Awake()
    {
        controller = GetComponent<CharacterController>();
    }

    /// <summary>
    /// Re-evaluates the water state at the player's position. Call once per
    /// frame, before moving. <paramref name="walkVerticalVelocity"/> and
    /// <paramref name="walkVelocity"/> are the walking motion, carried into the
    /// water on entry (a jump from a bank splashes harder than a slow wade).
    /// </summary>
    public void UpdateWaterState(float walkVerticalVelocity, Vector3 walkVelocity)
    {
        if (!WaterLevel.IsAvailable)
        {
            Depth = 0f;
            if (State != WaterState.Dry) SetState(WaterState.Dry);
            return;
        }

        Vector3 position = transform.position;
        Depth = WaterLevel.DepthAt(position, groundLayers, transform);
        float feetImmersion = WaterLevel.Height - position.y;

        WaterState next;
        switch (State)
        {
            case WaterState.Swimming:
                next = Depth >= swimExitDepth ? WaterState.Swimming
                     : Depth > wadeMinDepth ? WaterState.Wading : WaterState.Dry;
                break;
            case WaterState.Wading:
                if (Depth > swimEnterDepth && feetImmersion > swimEntryImmersion) next = WaterState.Swimming;
                // Small hysteresis: a hop while wading does not flicker to dry.
                else next = Depth > wadeMinDepth * 0.5f && feetImmersion > -0.5f ? WaterState.Wading : WaterState.Dry;
                break;
            default:
                if (Depth > swimEnterDepth && feetImmersion > swimEntryImmersion) next = WaterState.Swimming;
                else next = Depth > wadeMinDepth && feetImmersion > 0f ? WaterState.Wading : WaterState.Dry;
                break;
        }

        if (next == State) return;

        if (next == WaterState.Swimming)
        {
            verticalVelocity = Mathf.Max(walkVerticalVelocity, -maxEntrySinkSpeed);
            horizontalVelocity = Vector3.ProjectOnPlane(walkVelocity, Vector3.up);
            stepUpTimer = 0f;
            float strength = Mathf.Clamp01(Mathf.Max(0.25f, -walkVerticalVelocity / 8f));
            SetState(next);
            Splashed?.Invoke(strength);
            return;
        }
        SetState(next);
    }

    /// <summary>
    /// Swim motion for this frame, to apply with CharacterController.Move.
    /// <paramref name="wishDirection"/>: horizontal world direction from the
    /// input (magnitude 0..1). <paramref name="walkSpeed"/>: the player's walk speed.
    /// </summary>
    public Vector3 ComputeSwimDisplacement(Vector3 wishDirection, bool sprint, bool exhausted, float walkSpeed, float deltaTime)
    {
        wishDirection.y = 0f;
        bool stroking = wishDirection.sqrMagnitude > 0.01f;

        float factor = exhausted ? exhaustedSpeedFactor : sprint ? sprintSwimSpeedFactor : swimSpeedFactor;
        Vector3 targetVelocity = Vector3.ClampMagnitude(wishDirection, 1f) * walkSpeed * factor;
        horizontalVelocity = Vector3.MoveTowards(horizontalVelocity, targetVelocity,
            (stroking ? acceleration : drag) * deltaTime);

        if (stepUpTimer <= 0f && stroking && (controller.collisionFlags & CollisionFlags.Sides) != 0)
            TryStartStepUp(wishDirection);

        if (stepUpTimer > 0f)
        {
            stepUpTimer -= deltaTime;
            verticalVelocity = stepUpSpeed;
        }
        else
        {
            bobPhase += deltaTime * bobFrequency * 2f * Mathf.PI;
            float targetY = WaterLevel.Height - floatDepth + Mathf.Sin(bobPhase) * bobAmplitude;
            float springAcceleration = buoyancyStiffness * (targetY - transform.position.y) - buoyancyDamping * verticalVelocity;
            verticalVelocity = Mathf.Clamp(verticalVelocity + springAcceleration * deltaTime, -maxEntrySinkSpeed, kickVelocity * 1.5f);
        }
        if (kickTimer > 0f) kickTimer -= deltaTime;

        float normalSwimSpeed = Mathf.Max(0.01f, walkSpeed * swimSpeedFactor);
        SwimSpeedNormalized = horizontalVelocity.magnitude / normalSwimSpeed;
        IsSprintSwimming = sprint && !exhausted && stroking;

        return (horizontalVelocity + Vector3.up * verticalVelocity) * deltaTime;
    }

    /// <summary>Kick upwards at the surface. Returns false while on cooldown or not swimming.</summary>
    public bool Kick()
    {
        if (!IsSwimming || kickTimer > 0f) return false;
        kickTimer = kickCooldown;
        verticalVelocity = kickVelocity;
        Splashed?.Invoke(0.5f);
        return true;
    }

    /// <summary>Ledge in front of a swimmer pushing against something: lift them onto it if low enough.</summary>
    void TryStartStepUp(Vector3 direction)
    {
        float feetY = transform.position.y;
        float probeTop = feetY + maxStepUp + 0.2f;
        Vector3 origin = transform.position + direction.normalized * (controller.radius + stepProbeDistance);
        origin.y = probeTop;

        RaycastHit hit;
        if (!Physics.Raycast(origin, Vector3.down, out hit, maxStepUp + 0.5f, groundLayers, QueryTriggerInteraction.Ignore))
            return;
        if (hit.collider.transform.IsChildOf(transform) || hit.collider is CharacterController) return;

        float rise = hit.point.y - feetY;
        if (rise <= 0.05f || rise > maxStepUp || hit.normal.y < 0.6f) return;

        stepUpTimer = (rise + 0.1f) / stepUpSpeed;
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
            Debug.Log($"[Swim] Climbing onto a ledge {rise:F2} m high");
    }

    void SetState(WaterState next)
    {
        WaterState previous = State;
        State = next;
        if (next != WaterState.Swimming)
        {
            SwimSpeedNormalized = 0f;
            IsSprintSwimming = false;
            stepUpTimer = 0f;
        }
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
            Debug.Log($"[Swim] {previous} -> {next} (depth {Depth:F2} m)");
        StateChanged?.Invoke(previous, next);
    }

    /// <summary>Back to dry land state (teleport, respawn).</summary>
    public void ResetState()
    {
        horizontalVelocity = Vector3.zero;
        verticalVelocity = 0f;
        Depth = 0f;
        if (State != WaterState.Dry) SetState(WaterState.Dry);
    }
}
