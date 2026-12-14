using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Whole-body states of the player on the UAL clips, through two Animator layers built by
/// Tools/Claudius/Characters/Player - Body States (states named after their clips), on top of
/// the weapon layers of <see cref="PlayerWeaponAnimator"/>:
///   - <see cref="HitLayer"/> (upper body, override): a short flinch when hurt by a creature or
///     a fall (<see cref="PlayerVitals.Damaged"/>; hunger / thirst / exhaustion do not flinch);
///   - <see cref="BodyLayer"/> (full body, override): death (<see cref="PlayerVitals.Died"/>,
///     held until <see cref="PlayerVitals.Revive"/> under the black fade of PlayerDeathFlow),
///     lying down during a Sleep time-lapse and sitting on the ground during a Wait one
///     (<see cref="TimeSkipDirector"/>), then getting up once the lapse is over.
/// Also seated at a hamlet fire (<see cref="PlayerFireSeat"/>: Sitting clips on a stump,
/// GroundSit clips on the ground), held through a time skip, then the matching exit clip.
/// Jump / fall / land live in the base layer (same menu; Jump trigger, IsGrounded, Falling).
/// Without the layers every call is a no-op. Installs itself on the player.
/// </summary>
public class PlayerBodyStates : MonoBehaviour
{
    public const string HitLayer = "HitReact";
    public const string BodyLayer = "BodyState";
    public const string EmptyState = "Empty";

    static readonly string[] HitClips = { "Hit_Chest", "Hit_Stomach", "Hit_Shoulder_L", "Hit_Shoulder_R", "Hit_Head" };
    static readonly string[] DeathClips = { "Death01", "Death02" };
    const string LieDownState = "IdleToLay";
    const string GetUpState = "LayToIdle";
    const string SitDownState = "GroundSit_Enter";   // chains to GroundSit_Idle_Loop in the controller
    const string StandUpState = "GroundSit_Exit";
    const string SeatDownState = "Sitting_Enter";    // chains to Sitting_Idle_Loop in the controller
    const string SeatUpState = "Sitting_Exit";

    const float HitWeight = 0.85f;
    const float HitSeconds = 0.55f;
    const float CrossFade = 0.15f;
    const float FadeIn = 6f;    // weight per second
    const float FadeOut = 3f;

    enum Mode { None, Dead, Lying, Sitting, GettingUp, Seated }

    static PlayerBodyStates instance;

    /// <summary>
    /// Sits down by a fire (<see cref="PlayerFireSeat"/>): on a stump (Sitting clips) or on the
    /// ground (GroundSit clips). Held through a time skip (no other pose replaces it). False when
    /// the clips are missing or the body is busy (dead, lying...).
    /// </summary>
    public static bool SitAtFire(bool onStump)
    {
        if (instance == null || instance.mode != Mode.None) return false;
        if (!instance.Go(instance.bodyLayer, onStump ? SeatDownState : SitDownState)) return false;
        instance.mode = Mode.Seated;
        instance.seatedOnStump = onStump;
        return true;
    }

    /// <summary>Gets up from the fire seat (exit clip, then back to the normal layers).</summary>
    public static void StandFromFire()
    {
        if (instance == null || instance.mode != Mode.Seated) return;
        instance.StandUp(instance.seatedOnStump ? SeatUpState : StandUpState);
    }

    /// <summary>True while getting up from any pose (lapse or fire seat): controls wait for it.</summary>
    public static bool IsGettingUp => instance != null && instance.mode == Mode.GettingUp;

    bool seatedOnStump;

    void Awake() { instance = this; }

    Animator animator;
    int hitLayer = -1, bodyLayer = -1;
    PlayerVitals vitals;
    TimeSkipDirector director;
    Mode mode;
    bool wasDead;
    float hitUntil = -1f;
    int exitHash;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        TryInstall();
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode loadMode) => TryInstall();

    static void TryInstall()
    {
        var player = FindFirstObjectByType<PlayerControllerCC>();
        if (player == null || player.GetComponent<PlayerBodyStates>() != null) return;
        player.gameObject.AddComponent<PlayerBodyStates>();
    }

    void Start()
    {
        var player = GetComponent<PlayerControllerCC>();
        animator = player != null && player.animator != null ? player.animator : GetComponentInChildren<Animator>();
        if (animator == null || animator.runtimeAnimatorController == null) return;
        hitLayer = animator.GetLayerIndex(HitLayer);
        bodyLayer = animator.GetLayerIndex(BodyLayer);
        // Death / sleep must override a drawn weapon: BodyState has to be above the weapon layers.
        int weapons = Mathf.Max(animator.GetLayerIndex(PlayerWeaponAnimator.ArmsLayer), animator.GetLayerIndex(PlayerWeaponAnimator.BodyLayer));
        if (bodyLayer >= 0 && bodyLayer < weapons)
            Debug.LogWarning($"[Player] Calque {BodyLayer} sous les calques d'arme : menu Tools/Claudius/Characters/Player - Body State Layers On Top.");
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
        if (vitals != null) { vitals.Damaged -= OnDamaged; vitals.Died -= OnDied; }
        if (director != null) director.Completed -= OnSkipCompleted;
    }

    void Hook()
    {
        if (vitals == null && PlayerVitals.Instance != null)
        {
            vitals = PlayerVitals.Instance;
            vitals.Damaged += OnDamaged;
            vitals.Died += OnDied;
            wasDead = vitals.IsDead;
        }
        if (director == null && TimeSkipDirector.Instance != null)
        {
            director = TimeSkipDirector.Instance;
            director.Completed += OnSkipCompleted;
        }
    }

    void OnDamaged(float amount, DamageCause cause)
    {
        if (cause != DamageCause.CreatureBite && cause != DamageCause.Fall && cause != DamageCause.Other) return;
        if (mode != Mode.None || vitals == null || vitals.IsDead) return;
        if (Go(hitLayer, HitClips[Random.Range(0, HitClips.Length)])) hitUntil = Time.time + HitSeconds;
    }

    void OnDied(DamageCause cause)
    {
        hitUntil = -1f;
        if (Go(bodyLayer, DeathClips[Random.Range(0, DeathClips.Length)])) mode = Mode.Dead;
    }

    void OnSkipCompleted(TimeSkip skip)
    {
        if (mode == Mode.Lying) StandUp(GetUpState);
        else if (mode == Mode.Sitting) StandUp(StandUpState);
    }

    void StandUp(string state)
    {
        if (Go(bodyLayer, state)) { mode = Mode.GettingUp; exitHash = Animator.StringToHash(state); }
        else mode = Mode.None;
    }

    void Update()
    {
        if (animator == null || (hitLayer < 0 && bodyLayer < 0)) return;
        Hook();

        // Back to life (respawn under the black fade): drop the death pose at once.
        bool dead = vitals != null && vitals.IsDead;
        if (wasDead && !dead && mode == Mode.Dead)
        {
            mode = Mode.None;
            Go(bodyLayer, EmptyState, 0f);
            if (bodyLayer >= 0) animator.SetLayerWeight(bodyLayer, 0f);
        }
        wasDead = dead;

        if (mode == Mode.None && !dead && TimeSkipDirector.IsLapsing && director != null)
        {
            if (director.CurrentKind == TimeSkipKind.Sleep && Go(bodyLayer, LieDownState)) mode = Mode.Lying;
            else if (director.CurrentKind == TimeSkipKind.Wait && Go(bodyLayer, SitDownState)) mode = Mode.Sitting;
        }

        if (mode == Mode.GettingUp && bodyLayer >= 0)
        {
            AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(bodyLayer);
            if (!animator.IsInTransition(bodyLayer) && (info.shortNameHash != exitHash || info.normalizedTime >= 0.95f))
                mode = Mode.None;
        }

        Fade(hitLayer, Time.time < hitUntil ? HitWeight : 0f);
        Fade(bodyLayer, mode != Mode.None ? 1f : 0f);
    }

    bool Go(int layer, string state, float crossFade = CrossFade)
    {
        if (layer < 0) return false;
        int hash = Animator.StringToHash(state);
        if (!animator.HasState(layer, hash)) return false;
        animator.CrossFadeInFixedTime(hash, crossFade, layer);
        return true;
    }

    void Fade(int layer, float target)
    {
        if (layer < 0 || layer >= animator.layerCount) return;
        float w = animator.GetLayerWeight(layer);
        float rate = target > w ? FadeIn : FadeOut;
        animator.SetLayerWeight(layer, Mathf.MoveTowards(w, target, rate * Time.deltaTime));
    }
}
