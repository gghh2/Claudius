using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Fall damage (BUG-20261218-110109 « il faut des dégâts de chute »). Lives on the player's GameObject (added by
/// <see cref="PlayerVitals"/>), reads <see cref="PlayerControllerCC"/> after its Update and hurts
/// <see cref="PlayerVitals"/> (<see cref="DamageCause.Fall"/>: blood on the screen, flinch, « Chute mortelle »).
///
/// Height fallen = highest point since leaving the ground - landing point (a jump off a ledge counts its apex).
/// No damage up to <see cref="SafeHeight"/>, then growing, lethal at about <see cref="LethalHeight"/> on full health.
/// Landing in wading water halves it; deep water (swimming) cancels the fall.
///
/// A ladder holds the body like the ground (letting go high up hurts). No false positives: the tracking is disarmed
/// when swimming, seated, riding, dead, during a time skip or a
/// respawn, and on any jump of the body a fall cannot explain (teleport, loading, unstuck, spawn). Once disarmed it
/// only re-arms when the feet touch the ground. While the controls are off (a panel, a dialogue) the fall is
/// frozen, not forgotten: opening the inventory mid-air does not cancel it.
/// NPCs never get this component (they never die).
/// </summary>
[DisallowMultipleComponent]
public class PlayerFallDamage : MonoBehaviour
{
    /// <summary>Height (m) below which a fall does nothing.</summary>
    public const float SafeHeight = 4f;
    /// <summary>Height (m) at which a fall takes a full-health body down.</summary>
    public const float LethalHeight = 18f;
    const float Exponent = 1.3f;            // 6 m: ~8, 10 m: ~32, 14 m: ~64 (out of 100)
    const float WadingFactor = 0.5f;
    const float GraceSeconds = 1f;          // after a scene load / enable: the body settles
    const float MinTeleportStep = 6f;       // m in one frame: no fall goes that fast at 60 fps...
    const float MaxFallSpeed = 45f;         // ...nor faster than this (m/s) on a long frame
    const float MaxRiseStep = 1.5f;         // m up in one frame: a jump never does that

    PlayerControllerCC controller;
    PlayerVitals vitals;
    PlayerSwimming swimming;

    bool armed;          // tracking a fall (re-armed on the ground only)
    bool airborne;
    float peakY;
    Vector3 lastPosition;
    bool hasLast;
    float graceUntil;

    /// <summary>Height of the fall in progress (m), 0 on the ground or when not tracked. For the debug console.</summary>
    public float CurrentDrop => armed && airborne ? Mathf.Max(0f, peakY - transform.position.y) : 0f;

    void Awake()
    {
        controller = GetComponent<PlayerControllerCC>();
        vitals = GetComponent<PlayerVitals>();
        swimming = GetComponent<PlayerSwimming>();
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    void OnDestroy() { SceneManager.sceneLoaded -= OnSceneLoaded; }

    void OnEnable() { Disarm(GraceSeconds); }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode) { Disarm(GraceSeconds); }

    void Disarm(float grace = 0f)
    {
        armed = false;
        airborne = false;
        hasLast = false;
        if (grace > 0f) graceUntil = Mathf.Max(graceUntil, Time.time + grace);
    }

    void LateUpdate()
    {
        if (controller == null) controller = GetComponent<PlayerControllerCC>();
        if (vitals == null) vitals = GetComponent<PlayerVitals>();
        if (swimming == null) swimming = GetComponent<PlayerSwimming>();
        if (controller == null || vitals == null) return;

        float dt = Time.deltaTime;
        if (dt <= 0f) return;   // paused: nothing moves, nothing is decided

        if (MustForget()) { Disarm(); return; }

        // On a ladder: it holds the body like the ground. Letting go high up is a fall from the rung
        // (PlayerLadderClimb: « a fall from high hurts, as any fall »).
        if (controller.IsClimbing)
        {
            Vector3 rung = transform.position;
            if (Time.time >= graceUntil) { armed = true; }
            airborne = false;
            peakY = rung.y;
            lastPosition = rung;
            hasLast = true;
            return;
        }

        // Controls off (panel, dialogue, cutscene): the body does not move, the fall waits. A teleport done
        // meanwhile is caught by the jump check below when the controls come back.
        if (!controller.enabled || !controller.ControlsEnabled || DevConsole.Instance != null && DevConsole.Instance.IsOpen)
            return;

        Vector3 p = transform.position;
        if (hasLast)
        {
            Vector3 step = p - lastPosition;
            float maxStep = Mathf.Max(MinTeleportStep, MaxFallSpeed * dt);
            if (step.magnitude > maxStep || step.y > MaxRiseStep)
            {
                Disarm();
                lastPosition = p;
                hasLast = true;
                return;
            }
        }
        lastPosition = p;
        hasLast = true;

        bool grounded = controller.IsGrounded;
        if (!armed)
        {
            // Re-arm only standing on the ground, after the grace period.
            if (grounded && Time.time >= graceUntil) { armed = true; airborne = false; peakY = p.y; }
            return;
        }

        if (!grounded)
        {
            if (!airborne) { airborne = true; peakY = p.y; }
            else if (p.y > peakY) peakY = p.y;
            return;
        }

        if (airborne)
        {
            airborne = false;
            Land(peakY - p.y);
        }
        peakY = p.y;
    }

    /// <summary>States in which a fall must not count (and is forgotten).</summary>
    bool MustForget()
    {
        if (Time.time < graceUntil) return true;
        if (vitals.IsDead || PlayerRespawn.IsProtectedFor(this)) return true;
        if (controller.IsSwimming()) return true;
        if (PlayerIdentity.FireSeatOf(this)?.IsSeated == true || PlayerIdentity.BodyStatesOf(this)?.IsGettingUp == true) return true;
        if (PlayerRiding.IsRiding(gameObject)) return true;
        if (TimeSkipDirector.IsBusy) return true;
        return false;
    }

    void Land(float height)
    {
        float damage = DamageFor(height);
        if (damage > 0f && swimming != null && swimming.State == WaterState.Wading) damage *= WadingFactor;
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player) && height > 1f)
            Debug.Log($"[Player] Chute de {height:F1} m : {damage:F0} PV.");
        if (damage <= 0f) return;
        vitals.TakeDamage(damage, DamageCause.Fall);
    }

    /// <summary>Damage (health points out of <see cref="PlayerVitals.MaxHealth"/>) for a fall of <paramref name="height"/> m.</summary>
    public static float DamageFor(float height)
    {
        if (height <= SafeHeight) return 0f;
        float t = (height - SafeHeight) / (LethalHeight - SafeHeight);
        return PlayerVitals.MaxHealth * Mathf.Pow(t, Exponent);
    }
}
