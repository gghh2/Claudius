using UnityEngine;

/// <summary>
/// Weapon poses and actions of the player on the UAL clips, through two Animator layers built
/// by Tools/Claudius/Weapons/Player - Weapon Animator Layers (states named after their clips):
///   - <see cref="ArmsLayer"/> (upper body mask, override): hold pose of the weapon in hand
///     (Sword_Idle, Bow_Aim_Neutral, Pistol_Aim_Neutral: placeholder for the rifle, no rifle clip
///     in UAL) and the attacks (Sword_Regular_A, Sword_Attack, OverhandThrow, Bow_Notch / Bow_Shoot,
///     Pistol_Shoot / Pistol_Reload);
///   - <see cref="BodyLayer"/> (full body, override): kneeling actions (Fixing_Kneeling to butcher,
///     PickUp_Kneeling to pick up a spear or an arrow).
/// Without the layers (menu not run yet) every call is a no-op: the game works, unanimated.
/// </summary>
public class PlayerWeaponAnimator : MonoBehaviour
{
    public const string ArmsLayer = "WeaponArms";
    public const string BodyLayer = "BodyAction";
    public const string EmptyState = "Empty";

    const float FadeRate = 6f;
    const float CrossFade = 0.12f;

    Animator animator;
    int arms = -1, body = -1;
    bool armsOn, bodyOn;
    string hold;
    float actionUntil = -1f;
    float bodyUntil = -1f;

    void Start() { Bind(); }

    void Bind()
    {
        var player = GetComponent<PlayerControllerCC>();
        animator = player != null && player.animator != null ? player.animator : GetComponentInChildren<Animator>();
        if (animator == null || animator.runtimeAnimatorController == null) { arms = body = -1; return; }
        arms = animator.GetLayerIndex(ArmsLayer);
        body = animator.GetLayerIndex(BodyLayer);
    }

    public bool HasLayers { get { return arms >= 0; } }

    /// <summary>Pose kept while the weapon is in hand; null = hands free (layer faded out).</summary>
    public void SetHold(string state)
    {
        hold = state;
        if (Time.time >= actionUntil) Go(arms, hold);
        armsOn = hold != null;
    }

    /// <summary>One-shot action on the arms (attack, shot, reload), then back to the hold pose.</summary>
    public void PlayAction(string state, float seconds)
    {
        if (!Go(arms, state)) return;
        armsOn = true;
        actionUntil = Time.time + seconds;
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
