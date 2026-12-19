using UnityEngine;

/// <summary>
/// « Relever X » (multiplayer, lot mp_mort): next to a teammate who is down (<see cref="NetPlayerDowned"/>), hold E
/// <see cref="ReviveSeconds"/> s, kneeling, like the timed actions of <see cref="HuntInteraction"/> (releasing E, moving
/// away, being hurt or the teammate getting up cancels). At the end the request goes to the host, which checks it and
/// lifts the teammate on their machine (<see cref="PlayerDowned.ReviveBy"/>).
/// The body must be the aimed target (<see cref="InteractionAim"/>), or, when nothing else is aimed, in front of the
/// player (a body on the ground is a small target in third person).
/// On this machine's player, added by <see cref="NetPlayerDowned"/> the first time someone falls; idle in solo.
/// </summary>
public class PlayerReviveAction : MonoBehaviour
{
    public const float ReviveSeconds = 4f;
    const float CancelDistance = 1.5f;
    const float MaxHeightGap = 2f;

    PlayerVitals vitals;
    PlayerWeaponAnimator anim;
    NetPlayerDowned target;
    bool acting;
    float timer;
    Vector3 actStart;
    Transform promptOwner;
    string promptText;

    /// <summary>Adds the action to <paramref name="player"/> once (this machine's player).</summary>
    public static void EnsureOn(PlayerControllerCC player)
    {
        if (player != null && player.GetComponent<PlayerReviveAction>() == null)
            player.gameObject.AddComponent<PlayerReviveAction>();
    }

    void OnEnable()
    {
        vitals = PlayerIdentity.VitalsOf(this);
        if (vitals != null) vitals.Damaged += OnDamaged;
    }

    void OnDisable()
    {
        if (vitals != null) vitals.Damaged -= OnDamaged;
        StopAction();
        SetPrompt(null, null);
    }

    void OnDamaged(float amount, DamageCause cause)
    {
        if (acting) StopAction();
    }

    void Update()
    {
        if (NetPlayerDowned.All.Count == 0) { StopAction(); SetPrompt(null, null); return; }
        if (anim == null) anim = GetComponent<PlayerWeaponAnimator>();
        bool blocked = vitals != null && vitals.IsDead || UnifiedUIManager.HudShouldHide(false)
                       || UIInputUtils.IsTypingInInputField() || TimeSkipDirector.IsBusy || NPCInteractionFocus.Any;
        if (blocked) { StopAction(); SetPrompt(null, null); return; }

        if (acting) { UpdateAction(); return; }

        target = NearestDowned();
        if (target == null) { SetPrompt(null, null); return; }
        InteractionAim.Offer(target, null);
        bool aimed = InteractionAim.IsTarget(target)
                     || !InteractionAim.HasTarget && InteractionAim.IsFacing(target.transform.position);
        if (!aimed) { SetPrompt(null, null); return; }

        SetPrompt(target.transform, "Relever " + target.PlayerName + " (maintenir " + GameInput.Label(GameAction.Interact, "E")
                                    + ") — " + target.SecondsLeft + " s");
        if (GameInput.Down(GameAction.Interact, HuntInteraction.Key)) StartAction();
    }

    NetPlayerDowned NearestDowned()
    {
        Vector3 p = transform.position;
        NetPlayerDowned best = null;
        float bestSqr = NetPlayerDowned.ReviveReach * NetPlayerDowned.ReviveReach;
        foreach (NetPlayerDowned d in NetPlayerDowned.All)
        {
            if (d == null || d.IsOwner || !d.IsDown) continue;
            Vector3 to = d.transform.position - p;
            if (Mathf.Abs(to.y) > MaxHeightGap) continue;
            to.y = 0f;
            float sqr = to.sqrMagnitude;
            if (sqr <= bestSqr) { bestSqr = sqr; best = d; }
        }
        return best;
    }

    void StartAction()
    {
        acting = true;
        timer = 0f;
        actStart = transform.position;
        if (anim != null) anim.PlayBody("Fixing_Kneeling", ReviveSeconds + 0.3f);
    }

    void UpdateAction()
    {
        bool held = GameInput.Held(GameAction.Interact, HuntInteraction.Key);
        bool gone = target == null || !target.IsDown;
        bool tooFar = target != null && Horizontal(target.transform.position - transform.position) > NetPlayerDowned.ReviveReach + 0.5f;
        if (!held || gone || tooFar || (transform.position - actStart).sqrMagnitude > CancelDistance * CancelDistance)
        {
            StopAction();
            return;
        }
        timer += Time.deltaTime;
        SetPrompt(target.transform, "On relève " + target.PlayerName + "... " + Mathf.RoundToInt(100f * Mathf.Clamp01(timer / ReviveSeconds)) + " %");
        if (timer < ReviveSeconds) return;

        NetPlayerDowned lifted = target;
        StopAction();
        SetPrompt(null, null);
        lifted.RequestRevive();
        if (NotificationManager.Instance != null) NotificationManager.Instance.ShowInfo("Vous relevez " + lifted.PlayerName + ".");
    }

    static float Horizontal(Vector3 v) { v.y = 0f; return v.magnitude; }

    void StopAction()
    {
        if (!acting) return;
        acting = false;
        if (anim != null) anim.StopBody();
    }

    void SetPrompt(Transform owner, string text)
    {
        if (owner == promptOwner && text == promptText) return;
        if (promptOwner != null && promptOwner != owner) InteractionPrompt.HideIfCaller(promptOwner);
        promptOwner = owner;
        promptText = text;
        if (owner != null && text != null) InteractionPrompt.Show(text, owner);
        else if (owner != null) InteractionPrompt.HideIfCaller(owner);
    }
}
