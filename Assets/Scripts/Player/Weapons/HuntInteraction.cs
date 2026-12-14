using UnityEngine;

/// <summary>
/// The E actions of the hunt, on the player (added by PlayerControllerCC), one prompt at a
/// time, in this order:
///   1. pick up a spear or an arrow at rest nearby (<see cref="WeaponProjectile"/>), at once;
///   2. butcher a carcass (<see cref="CarcassInteraction"/>): hold E 3 s, kneeling;
///   3. cook raw meat at a campfire (<see cref="CampfireCooking"/>): hold E 4 s per piece.
/// Releasing E, moving away or being hurt cancels a timed action. Never steals E from an
/// NPC in range (dialogue first). The prompt is shown above the object concerned.
/// </summary>
public class HuntInteraction : MonoBehaviour
{
    public const KeyCode Key = KeyCode.E;
    const float PickUpRadius = 2.2f;
    const float ProbeInterval = 0.2f;
    const float CancelDistance = 2.5f;

    enum ActionKind { None, PickUp, Butcher, Cook }

    PlayerVitals vitals;
    PlayerWeaponAnimator anim;
    float nextProbe;

    ActionKind kind;
    WeaponProjectile projectile;
    Carcass carcass;
    Campfire fire;
    string rawMeat;

    bool acting;
    float actTimer;
    Vector3 actStart;
    Transform promptOwner;
    string promptText;

    void Awake()
    {
        vitals = GetComponent<PlayerVitals>();
        anim = GetComponent<PlayerWeaponAnimator>();
    }

    void OnEnable()
    {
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
        if (anim == null) anim = GetComponent<PlayerWeaponAnimator>();
        bool blocked = vitals != null && vitals.IsDead || UnifiedUIManager.HudShouldHide(false)
                       || UIInputUtils.IsTypingInInputField() || TimeSkipDirector.IsBusy || NPCInteractionFocus.Any;
        if (blocked) { StopAction(); SetPrompt(null, null); return; }

        if (acting) { UpdateAction(); return; }

        if (Time.time >= nextProbe)
        {
            nextProbe = Time.time + ProbeInterval;
            Probe();
        }
        // Between two probes the object may have gone (picked up, sunk, fire put out).
        if (kind == ActionKind.PickUp && (projectile == null || !projectile.Recoverable)
            || kind == ActionKind.Butcher && (carcass == null || !carcass.CanButcher)
            || kind == ActionKind.Cook && (fire == null || rawMeat == null))
            kind = ActionKind.None;

        switch (kind)
        {
            case ActionKind.PickUp: SetPrompt(projectile.transform, projectile.PickUpLabel); break;
            case ActionKind.Butcher: SetPrompt(carcass.transform, CarcassInteraction.Prompt(carcass)); break;
            case ActionKind.Cook:
                SetPrompt(fire.transform, "Griller : " + ConsumableCatalog.DisplayName(rawMeat).ToLowerInvariant() + " (maintenir E)");
                break;
            default: SetPrompt(null, null); return;
        }

        // First person: the arrow, carcass or fire must be under the reticle (it keeps its own prompt text).
        Component aimed = kind == ActionKind.PickUp ? (Component)projectile : kind == ActionKind.Butcher ? (Component)carcass : fire;
        InteractionAim.Offer(aimed, null);
        // Third person: only when looking roughly toward it (BUG-20261214-140845).
        if (!InteractionAim.IsTarget(aimed) || !InteractionAim.IsFacing(aimed.transform.position)) { SetPrompt(null, null); return; }

        if (!Input.GetKeyDown(Key)) return;
        if (kind == ActionKind.PickUp) { projectile.PickUp(); kind = ActionKind.None; nextProbe = 0f; return; }
        StartAction();
    }

    void Probe()
    {
        Vector3 p = transform.position;
        kind = ActionKind.None;

        projectile = WeaponProjectile.Nearest(p, PickUpRadius);
        if (projectile != null) { kind = ActionKind.PickUp; return; }

        carcass = CarcassInteraction.FindButcherable(p);
        if (carcass != null) { kind = ActionKind.Butcher; return; }

        fire = CampfireCooking.FindFire(p);
        rawMeat = fire != null ? CampfireCooking.FirstRawMeat() : null;
        if (fire != null && rawMeat != null) kind = ActionKind.Cook;
    }

    void StartAction()
    {
        acting = true;
        actTimer = 0f;
        actStart = transform.position;
        if (kind == ActionKind.Butcher)
        {
            if (anim != null) anim.PlayBody("Fixing_Kneeling", CarcassInteraction.ButcherSeconds + 0.3f);
            WeaponFxLibrary lib = WeaponFx.Library;
            if (lib != null) WeaponFx.Play(lib.butcher, carcass.transform.position, 0.8f, 15f);
        }
        else
        {
            if (anim != null) anim.PlayBody("Fixing_Kneeling", CampfireCooking.CookSeconds + 0.3f);
            WeaponFxLibrary lib = WeaponFx.Library;
            if (lib != null) WeaponFx.Play(lib.sizzle, fire.transform.position, 0.7f, 12f);
        }
    }

    void UpdateAction()
    {
        bool targetGone = kind == ActionKind.Butcher ? carcass == null || !carcass.CanButcher : fire == null;
        if (!Input.GetKey(Key) || targetGone || (transform.position - actStart).sqrMagnitude > CancelDistance * CancelDistance)
        {
            StopAction();
            return;
        }

        float total = kind == ActionKind.Butcher ? CarcassInteraction.ButcherSeconds : CampfireCooking.CookSeconds;
        actTimer += Time.deltaTime;
        string verb = kind == ActionKind.Butcher ? "Dépeçage" : "Cuisson";
        SetPrompt(kind == ActionKind.Butcher ? carcass.transform : fire.transform,
                  verb + "... " + Mathf.RoundToInt(100f * Mathf.Clamp01(actTimer / total)) + " %");
        if (actTimer < total) return;

        if (kind == ActionKind.Butcher)
        {
            CarcassInteraction.Butcher(carcass);
            StopAction();
            return;
        }

        CampfireCooking.CookOne(rawMeat);
        // Still holding E with raw meat left: the next piece goes on the fire.
        rawMeat = CampfireCooking.FirstRawMeat();
        if (rawMeat == null) { StopAction(); return; }
        actTimer = 0f;
        if (anim != null) anim.PlayBody("Fixing_Kneeling", CampfireCooking.CookSeconds + 0.3f);
    }

    void StopAction()
    {
        if (!acting) return;
        acting = false;
        if (anim != null) anim.StopBody();
        kind = ActionKind.None;
        nextProbe = 0f;
    }

    void SetPrompt(Transform owner, string text)
    {
        if (owner == promptOwner && text == promptText) return;
        if (promptOwner != null && promptOwner != owner) InteractionPrompt.HideIfCaller(promptOwner);
        promptOwner = owner;
        promptText = text;
        if (owner != null && text != null) InteractionPrompt.Show(text, owner); // default offset only
        else if (owner != null) InteractionPrompt.HideIfCaller(owner);
    }
}
