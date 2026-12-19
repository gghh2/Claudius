using UnityEngine;

/// <summary>
/// Weapon poses and actions of the player on the UAL clips, through two Animator layers built
/// by Tools/Claudius/Weapons/Player - Weapon Animator Layers (states named after their clips):
///   - <see cref="ArmsLayer"/> (upper body mask, override): hold pose of the weapon in hand
///     (Sword_Idle, Bow_Aim_Neutral) and the attacks (Sword_Regular_A, Sword_Attack, OverhandThrow,
///     Bow_Notch / Bow_Shoot);
///   - <see cref="BodyLayer"/> (full body, override): kneeling actions (Fixing_Kneeling to butcher,
///     PickUp_Kneeling to pick up a spear or an arrow).
/// Taking out or putting away a weapon or a tool (user decision 2026-12-16, <see cref="PlayDraw"/>): from the back, UAL's
/// sword draw and sheathe (<see cref="DrawFromBackState"/> Sword_Enter, <see cref="StowToBackState"/> Sword_Exit, user
/// decision of the evening, 3rd series), played at the speed that fits the gesture (parameter <see cref="DrawSpeedParam"/>);
/// <see cref="DrawFromBagState"/> (the hand down to the hip) for the bag or the belt. Missing states (menu not run again):
/// the start of OverhandThrow, then Interact.
/// Without the layers (menu not run yet) every call is a no-op: the game works, unanimated.
/// </summary>
public class PlayerWeaponAnimator : MonoBehaviour
{
    public const string ArmsLayer = "WeaponArms";
    public const string BodyLayer = "BodyAction";
    public const string EmptyState = "Empty";

    /// <summary>Taking from the back: UAL's sword draw (the hand over the shoulder, the blade out).</summary>
    public const string DrawFromBackState = "Sword_Enter";
    /// <summary>Putting on the back: UAL's sword sheathe.</summary>
    public const string StowToBackState = "Sword_Exit";
    /// <summary>Float parameter (speed multiplier) of the two states above, set to fit the gesture's length.</summary>
    public const string DrawSpeedParam = "DrawSpeed";
    /// <summary>The former stand-in from the back: the wind-up of the overhand throw.</summary>
    const string BackFallbackState = "OverhandThrow";
    /// <summary>Length of Sword_Enter / Sword_Exit (s, UAL_clips.tsv) when the clip cannot be read.</summary>
    const float BackClipSeconds = 1.3f;
    /// <summary>Taking from / putting in the bag or the belt: the hand going down to a table.</summary>
    public const string DrawFromBagState = "PickUp_Table";
    /// <summary>Stand-in when one of the two is missing from the layer (menu not run again).</summary>
    const string DrawFallbackState = "Interact";

    const float FadeRate = 6f;
    const float CrossFade = 0.12f;

    Animator animator;
    int arms = -1, body = -1;
    bool armsOn, bodyOn;
    string hold;
    float actionUntil = -1f;
    float bodyUntil = -1f;
    bool hasDrawSpeed;
    readonly System.Collections.Generic.Dictionary<string, float> clipSeconds = new System.Collections.Generic.Dictionary<string, float>();

    void Start() { Bind(); }

    void Bind()
    {
        var player = GetComponent<PlayerControllerCC>();
        animator = player != null && player.animator != null ? player.animator : GetComponentInChildren<Animator>();
        if (animator == null || animator.runtimeAnimatorController == null) { arms = body = -1; return; }
        arms = animator.GetLayerIndex(ArmsLayer);
        body = animator.GetLayerIndex(BodyLayer);
        hasDrawSpeed = false;
        foreach (AnimatorControllerParameter p in animator.parameters)
            if (p.name == DrawSpeedParam && p.type == AnimatorControllerParameterType.Float) hasDrawSpeed = true;
        clipSeconds.Clear();
        foreach (AnimationClip c in animator.runtimeAnimatorController.animationClips)
            if (c != null && !clipSeconds.ContainsKey(c.name)) clipSeconds[c.name] = c.length;
    }

    public bool HasLayers { get { return arms >= 0; } }

    /// <summary>
    /// An arms action (attack, shot, throw, reload) or a body action (kneel, cast, strike) is playing: the fist
    /// follows the clip, the held props keep the fist's pose (no rest pose over it, PlayerHeldWeapon).
    /// </summary>
    public bool Acting => Time.time < actionUntil || bodyOn;

    /// <summary>Pose kept while the weapon is in hand; null = hands free (layer faded out).</summary>
    public void SetHold(string state)
    {
        hold = state;
        if (Time.time >= actionUntil) Go(arms, hold);
        armsOn = hold != null || Time.time < actionUntil;   // an action playing (the draw gesture) keeps the layer until it ends
    }

    /// <summary>One-shot action on the arms (attack, shot, reload), then back to the hold pose. False if the state is missing.</summary>
    public bool PlayAction(string state, float seconds)
    {
        if (!Go(arms, state)) return false;
        armsOn = true;
        actionUntil = Time.time + seconds;
        return true;
    }

    /// <summary>
    /// The gesture of taking out (<paramref name="stow"/> false) or putting away for <paramref name="seconds"/>, on the
    /// arms: from / to the back (sword draw / sheathe, whole clip fitted to the time) or the bag / belt (the hand to the
    /// hip, both ways). Nothing if no state is there.
    /// </summary>
    public void PlayDraw(bool fromBack, float seconds, bool stow = false)
    {
        if (seconds <= 0.01f) return;
        if (fromBack)
        {
            string state = stow ? StowToBackState : DrawFromBackState;
            if (hasDrawSpeed)
            {
                float length = clipSeconds.TryGetValue(state, out float l) && l > 0.01f ? l : BackClipSeconds;
                animator.SetFloat(DrawSpeedParam, Mathf.Clamp(length / seconds, 0.5f, 6f));
            }
            if (PlayAction(state, seconds)) return;
            if (PlayAction(BackFallbackState, seconds)) return;
        }
        else if (PlayAction(DrawFromBagState, seconds)) return;
        PlayAction(DrawFallbackState, seconds);
    }

    /// <summary>
    /// A looping work on the arms (sweeping, raking, mowing with a borrowed tool, <see cref="PlayerToolWork"/>): call it
    /// every frame while working; the clip starts once and runs on, <paramref name="seconds"/> after the last call it
    /// fades back to the hold pose. False if the state is missing.
    /// </summary>
    public bool KeepAction(string state, float seconds)
    {
        if (animator == null || arms < 0) return false;
        if (!(Time.time < actionUntil && IsIn(arms, state)) && !Go(arms, state)) return false;
        armsOn = true;
        actionUntil = Time.time + seconds;
        return true;
    }

    /// <summary>The same on the whole body (kneeling at the hide rack).</summary>
    public bool KeepBody(string state, float seconds)
    {
        if (animator == null || body < 0) return false;
        if (!(bodyOn && IsIn(body, state)) && !Go(body, state)) return false;
        bodyOn = true;
        bodyUntil = Time.time + seconds;
        return true;
    }

    bool IsIn(int layer, string state)
    {
        int hash = Animator.StringToHash(state);
        return animator.GetCurrentAnimatorStateInfo(layer).shortNameHash == hash
               || animator.IsInTransition(layer) && animator.GetNextAnimatorStateInfo(layer).shortNameHash == hash;
    }

    /// <summary>Full-body action (kneel) for <paramref name="seconds"/>, looping if the clip loops.</summary>
    public void PlayBody(string state, float seconds)
    {
        if (!Go(body, state)) return;
        bodyOn = true;
        bodyUntil = Time.time + seconds;
    }

    public void StopBody()
    {
        bodyUntil = -1f;
        bodyOn = false;
    }

    bool Go(int layer, string state)
    {
        if (animator == null || layer < 0) return false;
        int hash = Animator.StringToHash(string.IsNullOrEmpty(state) ? EmptyState : state);
        if (!animator.HasState(layer, hash)) return false;
        animator.CrossFadeInFixedTime(hash, CrossFade, layer);
        return true;
    }

    void Update()
    {
        if (animator == null) return;
        if (actionUntil > 0f && Time.time >= actionUntil)
        {
            actionUntil = -1f;
            Go(arms, hold);
            armsOn = hold != null;
        }
        if (bodyOn && Time.time >= bodyUntil) StopBody();
        Fade(arms, armsOn);
        Fade(body, bodyOn);
    }

    void Fade(int layer, bool on)
    {
        if (layer < 0 || layer >= animator.layerCount) return;
        float w = Mathf.MoveTowards(animator.GetLayerWeight(layer), on ? 1f : 0f, FadeRate * Time.deltaTime);
        animator.SetLayerWeight(layer, w);
    }
}
