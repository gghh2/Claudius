using UnityEngine;

/// <summary>
/// The E actions of the hunt and of the wild, on the player (added by PlayerControllerCC), one
/// prompt at a time, in this order:
///   1. pick up a spear or an arrow at rest nearby (<see cref="WeaponProjectile"/>), at once;
///   2. butcher a carcass (<see cref="CarcassInteraction"/>): hold E 3 s, kneeling;
///   3. cook raw meat at a campfire (<see cref="CampfireCooking"/>): hold E 4 s per piece;
///   4. relight a fire out for want of wood with a fagot (BUG-20261214-195259): hold E 2 s;
///   5. gather a node (<see cref="GatherNodes"/>, Lot C1): branches, fibre, flint, herbs, resin,
///      hold E <see cref="MaterialCatalog.GatherSeconds"/>, kneeling like butchering;
///   6. fish (<see cref="PlayerFishingAction"/>, SPEC_peche): at the water with a line (hold E, release
///      at the bite) or knee-deep with a fish spear (hold E 3 s);
///   7. otherwise, near a fire that does not cook, a prompt says why (out, no wood, nothing raw),
///      with no action.
/// Releasing E, moving away or being hurt cancels a timed action. Never steals E from an
/// NPC in range (dialogue first). The prompt is shown above the object concerned.
/// <see cref="HasOffer"/>: an E action is offered, other E users nearby (the fire seat) give way.
/// </summary>
public class HuntInteraction : MonoBehaviour
{
    public const KeyCode Key = KeyCode.E;
    const float PickUpRadius = 2.2f;
    const float GatherReach = 1.8f;
    const float ProbeInterval = 0.2f;
    const float CancelDistance = 2.5f;

    enum ActionKind { None, PickUp, Butcher, Cook, Relight, Gather, Fish, FireInfo }

    static HuntInteraction instance;

    /// <summary>An E action (not a mere info line) is offered or running: the fire seat does not take E.</summary>
    public static bool HasOffer => instance != null && instance.offering;

    PlayerVitals vitals;
    PlayerWeaponAnimator anim;
    float nextProbe;

    ActionKind kind;
    WeaponProjectile projectile;
    Carcass carcass;
    Campfire fire;
    string rawMeat;
    string fireInfo;
    int gatherIndex = -1;
    GatherNodeTarget gatherTarget;
    PlayerFishingAction fishing;

    bool acting;
    bool offering;
    float actTimer;
    Vector3 actStart;
    Transform promptOwner;
    string promptText;

    void Awake()
    {
        instance = this;
        vitals = GetComponent<PlayerVitals>();
        anim = GetComponent<PlayerWeaponAnimator>();
        fishing = new PlayerFishingAction(transform);
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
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
        offering = false;
        fishing?.ClearOffer();
    }

    void OnDamaged(float amount, DamageCause cause)
    {
        if (acting) StopAction();
    }

    void Update()
    {
        offering = false;
        if (anim == null) anim = GetComponent<PlayerWeaponAnimator>();
        bool blocked = vitals != null && vitals.IsDead || UnifiedUIManager.HudShouldHide(false)
                       || UIInputUtils.IsTypingInInputField() || TimeSkipDirector.IsBusy || NPCInteractionFocus.Any;
        if (blocked) { StopAction(); SetPrompt(null, null); fishing.ClearOffer(); return; }

        if (acting) { offering = true; UpdateAction(); return; }

        if (Time.time >= nextProbe)
        {
            nextProbe = Time.time + ProbeInterval;
            Probe();
        }
        // Between two probes the object may have gone (picked up, sunk, fire put out, node emptied).
        if (kind == ActionKind.PickUp && (projectile == null || !projectile.Recoverable)
            || kind == ActionKind.Butcher && (carcass == null || !carcass.CanButcher)
            || kind == ActionKind.Cook && (fire == null || rawMeat == null)
            || (kind == ActionKind.Relight || kind == ActionKind.FireInfo) && fire == null
            || kind == ActionKind.Gather && !GatherStillThere()
            || kind == ActionKind.Fish && !fishing.StillValid())
            kind = ActionKind.None;
        if (kind != ActionKind.Fish) fishing.ClearOffer();

        Component aimed;
        switch (kind)
        {
            case ActionKind.PickUp: SetPrompt(projectile.transform, projectile.PickUpLabel); aimed = projectile; break;
            case ActionKind.Butcher: SetPrompt(carcass.transform, CarcassInteraction.Prompt(carcass)); aimed = carcass; break;
            case ActionKind.Cook:
                SetPrompt(fire.transform, "Griller : " + ConsumableCatalog.DisplayName(rawMeat).ToLowerInvariant() + " (maintenir E)");
                aimed = fire;
                break;
            case ActionKind.Relight:
                SetPrompt(fire.transform, "Le feu est éteint (pas de bois) : ranimer avec un fagot (maintenir E)");
                aimed = fire;
                break;
            case ActionKind.FireInfo: SetPrompt(fire.transform, fireInfo); aimed = fire; break;
            case ActionKind.Gather:
                SetPrompt(gatherTarget.transform, GatherDefinitionNow().verb + " (maintenir E)");
                aimed = gatherTarget;
                break;
            case ActionKind.Fish:
                // The water is aimed by the probe itself (reticle on the water, or the view toward it).
                SetPrompt(fishing.Anchor, fishing.OfferText);
                if (fishing.InfoOnly) return;   // no hook left: an explanation, E stays free
                offering = true;
                if (Input.GetKeyDown(Key)) StartAction();
                return;
            default: SetPrompt(null, null); return;
        }

        // First person: the arrow, carcass, fire or node must be under the reticle (it keeps its own prompt text).
        InteractionAim.Offer(aimed, null);
        // Third person: only when looking roughly toward it (BUG-20261214-140845).
        if (!InteractionAim.IsTarget(aimed) || !InteractionAim.IsFacing(aimed.transform.position)) { SetPrompt(null, null); return; }

        if (kind == ActionKind.FireInfo) return;   // a reason, not an action: E stays free (the seat)
        offering = true;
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

        // Fires, lit or not (BUG-20261214-195259: the player must always know why it does not cook).
        fire = CampfireCooking.FindAnyFire(p);
        rawMeat = null;
        fireInfo = null;
        if (fire != null)
        {
            CampfireCooking.FireState state = CampfireCooking.StateOf(fire);
            if (state == CampfireCooking.FireState.Lit)
            {
                rawMeat = CampfireCooking.FirstRawMeat();
                if (rawMeat != null) { kind = ActionKind.Cook; return; }
                string other = CampfireCooking.FirstNonRawFood();
                if (other != null)
                    fireInfo = "Rien à griller : seuls la viande et le poisson crus se cuisent ("
                               + ConsumableCatalog.DisplayName(other).ToLowerInvariant() + " se mange telle quelle)";
            }
            else if (state == CampfireCooking.FireState.OutCovered)
                fireInfo = "Le feu est éteint : les villageois l'ont couvert";
            else if (CampfireCooking.HasFagot()) { kind = ActionKind.Relight; return; }
            else
                fireInfo = state == CampfireCooking.FireState.PlayerFireOut
                    ? "Votre feu est éteint : un fagot le ranime (sinon il disparaît dans "
                      + Mathf.CeilToInt(Mathf.Max(0f, PlayerCampfires.HoursUntilRemoved(fire))) + " h)"
                    : "Le feu est éteint (pas de bois) : apportez un fagot";
        }

        // Gather nodes before the info line: the action wins over the explanation.
        GatherNodes nodes = GatherNodes.Instance;
        gatherIndex = nodes != null ? nodes.FindNearest(p, GatherReach) : -1;
        if (gatherIndex >= 0) { gatherTarget = nodes.TargetFor(gatherIndex); kind = ActionKind.Gather; return; }

        // Fishing after gathering, before the fire's explanation (SPEC_peche §4.2).
        if (fishing.TryOffer()) { kind = ActionKind.Fish; return; }

        if (fireInfo != null) kind = ActionKind.FireInfo;
    }

    bool GatherStillThere()
    {
        GatherNodes nodes = GatherNodes.Instance;
        return nodes != null && gatherTarget != null && nodes.CanGather(gatherIndex);   // grown back, and at night for the herbs
    }

    GatherDefinition GatherDefinitionNow() => GatherNodes.Instance.DefinitionOf(gatherIndex);

    float TotalSeconds()
    {
        switch (kind)
        {
            case ActionKind.Butcher: return CarcassInteraction.ButcherSeconds;
            case ActionKind.Relight: return CampfireCooking.RelightSeconds;
            case ActionKind.Gather: return MaterialCatalog.GatherSeconds;
            default: return CampfireCooking.CookSeconds;
        }
    }

    Transform ActionTransform()
    {
        switch (kind)
        {
            case ActionKind.Butcher: return carcass != null ? carcass.transform : null;
            case ActionKind.Gather: return gatherTarget != null ? gatherTarget.transform : null;
            default: return fire != null ? fire.transform : null;
        }
    }

    void StartAction()
    {
        acting = true;
        actTimer = 0f;
        actStart = transform.position;
        if (kind == ActionKind.Fish) { fishing.Begin(anim); return; }
        if (anim != null) anim.PlayBody("Fixing_Kneeling", TotalSeconds() + 0.3f);
        WeaponFxLibrary lib = WeaponFx.Library;
        if (lib == null) return;
        if (kind == ActionKind.Butcher) WeaponFx.Play(lib.butcher, carcass.transform.position, 0.8f, 15f);
        else if (kind == ActionKind.Cook) WeaponFx.Play(lib.sizzle, fire.transform.position, 0.7f, 12f);
    }

    void UpdateAction()
    {
        if (kind == ActionKind.Fish)
        {
            // Its own rules: E is released at the bite (the reflex), not to cancel.
            if ((transform.position - actStart).sqrMagnitude > CancelDistance * CancelDistance || !fishing.Tick(Input.GetKey(Key), anim))
            {
                StopAction();
                return;
            }
            SetPrompt(fishing.Anchor, fishing.Status);
            return;
        }
        bool targetGone;
        switch (kind)
        {
            case ActionKind.Butcher: targetGone = carcass == null || !carcass.CanButcher; break;
            case ActionKind.Gather: targetGone = !GatherStillThere(); break;
            default: targetGone = fire == null; break;
        }
        if (!Input.GetKey(Key) || targetGone || (transform.position - actStart).sqrMagnitude > CancelDistance * CancelDistance)
        {
            StopAction();
            return;
        }

        float total = TotalSeconds();
        actTimer += Time.deltaTime;
        string verb;
        switch (kind)
        {
            case ActionKind.Butcher: verb = "Dépeçage"; break;
            case ActionKind.Relight: verb = "On ranime le feu"; break;
            case ActionKind.Gather: verb = "Ramassage"; break;
            default: verb = "Cuisson"; break;
        }
        SetPrompt(ActionTransform(), verb + "... " + Mathf.RoundToInt(100f * Mathf.Clamp01(actTimer / total)) + " %");
        if (actTimer < total) return;

        switch (kind)
        {
            case ActionKind.Butcher:
                CarcassInteraction.Butcher(carcass);
                StopAction();
                return;
            case ActionKind.Relight:
                CampfireCooking.Relight(fire);
                StopAction();
                return;
            case ActionKind.Gather:
                if (GatherNodes.Instance != null) GatherNodes.Instance.Gather(gatherIndex);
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
        if (kind == ActionKind.Fish) fishing.End();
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
