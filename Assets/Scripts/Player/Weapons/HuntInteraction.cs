using UnityEngine;

/// <summary>
/// The E actions of the hunt and of the wild, on the player (added by PlayerControllerCC), one
/// prompt at a time, in this order:
///   1. pick up a spear or an arrow at rest nearby (<see cref="WeaponProjectile"/>), at once;
///   2. butcher a carcass (<see cref="CarcassInteraction"/>): hold E 3 s, kneeling;
///   3. cook raw meat at a campfire (<see cref="CampfireCooking"/>): hold E 4 s per piece; or « Cuire » in the
///      inventory (<see cref="RequestCook"/>, BUG-20261217-213129): the chosen stack, piece after piece, E not held;
///   4. relight a fire out for want of wood with a fagot (BUG-20261214-195259): hold E 2 s;
///   5. gather a node (<see cref="GatherNodes"/>, Lot C1): branches, fibre, flint, herbs, resin, and
///      from the world itself the lianas of a trunk and stones (lot « ressources »),
///      hold E <see cref="MaterialCatalog.GatherSeconds"/>, kneeling like butchering (standing for the lianas);
///      a big rock needs the pickaxe (<see cref="GatherDefinition.tool"/>): without it, only a line saying so;
///   6. fish (<see cref="PlayerFishingAction"/>, SPEC_peche): at the water with the rod in hand, the view on
///      the water (hold E, release at the bite; with the rod in hand this comes before gathering), or
///      knee-deep with a fish spear (hold E 3 s);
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

    /// <summary>An E action (not a mere info line) is offered or running: the fire seat does not take E.</summary>
    public bool HasOffer => offering;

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
    /// <summary>The aimed node needs a tool the player lacks (a big rock, no pickaxe): an explanation, E stays free.</summary>
    bool gatherLocked;
    /// <summary>Butchering took the knife in hand (BUG-20261215-230344): what was held before comes back at the end.</summary>
    bool knifeTaken;
    string heldBeforeKnife;
    PlayerFishingAction fishing;
    /// <summary>This player's fishing (its bobber is shown on the other machines, lot mp_visuel).</summary>
    public PlayerFishingAction FishingAction => fishing;

    bool acting;
    bool offering;
    float actTimer;
    Vector3 actStart;
    Transform promptOwner;
    string promptText;

    PlayerLumber lumber;

    /// <summary>Cooking asked from the inventory (<see cref="RequestCook"/>): started once the panel is closed.</summary>
    string queuedCook;
    float queuedAt;
    /// <summary>The running cook came from the inventory: E need not be held, only the chosen stack is cooked.</summary>
    bool autoCook;
    /// <summary>Pieces asked from the inventory (« Cuire 1 »: 1; « Cuire tout »: 0 = the whole stack).</summary>
    int queuedCookCount;
    /// <summary>Pieces still to cook in the running inventory cook (0 = until the stack is empty).</summary>
    int autoCookLeft;
    const float QueuedCookTimeout = 1f;

    /// <summary>
    /// « Cuire » from the inventory (BUG-20261217-213129): the stack <paramref name="rawId"/> goes on the burning fire
    /// within reach, piece after piece (<see cref="CampfireCooking.CookOne"/>, the same request as holding E at the fire),
    /// without holding E. Starts at the first frame the panel no longer blocks; a blow, moving away, a panel or E stops it.
    /// <paramref name="count"/>: pieces to cook (« Cuire 1 »: 1), 0 = the whole stack (« Cuire tout »).
    /// False when there is nothing raw of that kind or no burning fire within reach.
    /// </summary>
    public bool RequestCook(string rawId, int count = 0)
    {
        PlayerInventory inv = PlayerIdentity.InventoryOf(this);
        if (!CampfireCooking.IsRaw(rawId) || inv == null || inv.GetItemQuantity(rawId, "") <= 0
            || CampfireCooking.FindFire(transform.position) == null) return false;
        queuedCook = rawId;
        queuedCookCount = Mathf.Max(0, count);
        queuedAt = Time.unscaledTime;
        return true;
    }

    void StartQueuedCook()
    {
        string id = queuedCook;
        queuedCook = null;
        if (Time.unscaledTime - queuedAt > QueuedCookTimeout) return;
        Campfire f = CampfireCooking.FindFire(transform.position);
        PlayerInventory inv = PlayerIdentity.InventoryOf(this);
        if (f == null || inv == null || inv.GetItemQuantity(id, "") <= 0) return;
        kind = ActionKind.Cook;
        fire = f;
        rawMeat = id;
        autoCook = true;
        autoCookLeft = queuedCookCount;
        StartAction();
    }

    void Awake()
    {
        vitals = GetComponent<PlayerVitals>();
        anim = GetComponent<PlayerWeaponAnimator>();
        fishing = new PlayerFishingAction(transform);
        if (GetComponent<PlayerLumber>() == null) lumber = gameObject.AddComponent<PlayerLumber>();   // SPEC_bucheronnage §6
        else lumber = GetComponent<PlayerLumber>();
    }

    void OnEnable()
    {
        if (vitals != null) vitals.Damaged += OnDamaged;
        PlayerVitals.Consumed += OnConsumed;
    }

    void OnDisable()
    {
        if (vitals != null) vitals.Damaged -= OnDamaged;
        PlayerVitals.Consumed -= OnConsumed;
        StopAction();
        SetPrompt(null, null);
        offering = false;
        fishing?.ClearOffer();
    }

    void OnDamaged(float amount, DamageCause cause)
    {
        if (acting) StopAction();
    }

    /// <summary>
    /// Eating or drinking from the inventory is seen (BUG-20261215-220219): the arms only (Consume, Drink), so the
    /// legs keep standing, walking or sitting at the fire. Not for a sip at the water's edge (its own pose), nor
    /// while a timed action holds the body.
    /// </summary>
    void OnConsumed(string id)
    {
        if (anim == null || acting || id == PlayerVitals.WaterSipId) return;
        if (vitals != null && vitals.IsDead) return;
        ConsumableDefinition d = ConsumableCatalog.Resolve(id);
        bool drink = id == EquipmentCatalog.Flask || d != null && d.hydration > d.satiety;
        anim.PlayAction(drink ? "Drink" : "Consume", drink ? 2f : 1.4f);
    }

    /// <summary>
    /// Pose of a timed action. Cooking at the fire is done standing over it (arms only: seated at the fire, the
    /// player stays seated), not kneeling (BUG-20261215-220219); the lianas standing; the rest kneeling.
    /// </summary>
    void PlayActionPose(float seconds)
    {
        if (anim == null) return;
        if (kind == ActionKind.Cook) { anim.PlayAction("Interact", seconds); return; }
        if (PlayerIdentity.FireSeatOf(this)?.IsSeated == true) return;
        // The lianas are pulled off a trunk standing, a big rock is broken with the pickaxe swung (states added by
        // Weapons/Player - Weapon Animator Layers; absent, nothing plays).
        GatherDefinition def = kind == ActionKind.Gather ? GatherDefinitionNow() : null;
        if (def != null && def.kind == GatherKind.Boulder)
        {
            // The pickaxe comes off the back first, then the strokes (user decision 2026-12-16, PlayerHandTool).
            PlayerHandTool hands = GetComponent<PlayerHandTool>();
            if (hands != null && !hands.Holding && hands.Draw(EquipmentCatalog.Pickaxe, "la pioche", PlayerHandTool.BuildPickaxe(), true, false,
                    whenReady: () => { if (acting && anim != null) anim.PlayBody("Mining_Loop", seconds); })) return;
            anim.PlayBody("Mining_Loop", seconds);
            return;
        }
        bool standing = def != null && def.standing;
        anim.PlayBody(standing ? "Farm_PickingTree" : "Fixing_Kneeling", seconds);
    }

    void Update()
    {
        offering = false;
        if (anim == null) anim = GetComponent<PlayerWeaponAnimator>();
        bool blocked = vitals != null && vitals.IsDead || UnifiedUIManager.HudShouldHide(false)
                       || UIInputUtils.IsTypingInInputField() || TimeSkipDirector.IsBusy || NPCInteractionFocus.Any
                       || lumber != null && lumber.Busy;   // felling, bucking or a billet on the shoulder
        if (blocked) { StopAction(); SetPrompt(null, null); fishing.ClearOffer(); return; }

        if (queuedCook != null && !acting) StartQueuedCook();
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
                SetPrompt(fire.transform, "Griller : " + ConsumableCatalog.DisplayName(rawMeat).ToLowerInvariant() + " (maintenir " + GameInput.Label(GameAction.Interact, "E") + ")");
                aimed = fire;
                break;
            case ActionKind.Relight:
                SetPrompt(fire.transform, "Le feu est éteint (pas de bois) : ranimer avec un fagot (maintenir " + GameInput.Label(GameAction.Interact, "E") + ")");
                aimed = fire;
                break;
            case ActionKind.FireInfo: SetPrompt(fire.transform, fireInfo); aimed = fire; break;
            case ActionKind.Gather:
                gatherTarget = GatherNodes.Instance.TargetFor(gatherIndex);   // a trunk or a rock: follows the view
                GatherDefinition gather = GatherDefinitionNow();
                gatherLocked = !gather.HasTool;
                SetPrompt(gatherTarget.transform, gatherLocked ? gather.toolMissing : gather.verb + " (maintenir " + GameInput.Label(GameAction.Interact, "E") + ")");
                aimed = gatherTarget;
                break;
            case ActionKind.Fish:
                // The water is aimed by the probe itself (reticle on the water, or the view toward it).
                SetPrompt(fishing.Anchor, fishing.OfferText);
                if (fishing.InfoOnly) return;   // no hook left: an explanation, E stays free
                offering = true;
                if (GameInput.Down(GameAction.Interact, Key)) StartAction();
                return;
            default: SetPrompt(null, null); return;
        }

        // The arrow, carcass, fire or node must be under the reticle, in both views (it keeps its own prompt text).
        InteractionAim.Offer(aimed, null);
        // Third person: also roughly toward it (BUG-20261214-140845).
        if (!InteractionAim.IsTarget(aimed) || !InteractionAim.IsFacing(aimed.transform.position)) { SetPrompt(null, null); return; }
        // On the ground (a node, an arrow or a spear stuck in, a carcass): looked at, not just underfoot
        // (BUG-20261215-204959), every frame. The fire stays on the facing rule (a big target).
        if ((kind == ActionKind.Gather || kind == ActionKind.PickUp || kind == ActionKind.Butcher)
            && !InteractionAim.IsAimedAt(aimed)) { SetPrompt(null, null); return; }

        if (kind == ActionKind.FireInfo) return;   // a reason, not an action: E stays free (the seat)
        if (kind == ActionKind.Gather && gatherLocked) return;   // « Il faudrait une pioche »: no action either
        offering = true;
        if (!GameInput.Down(GameAction.Interact, Key)) return;
        if (kind == ActionKind.PickUp) { projectile.TryPickUp(PlayerIdentity.Of(this)); kind = ActionKind.None; nextProbe = 0f; return; }
        StartAction();
    }

    void Probe()
    {
        Vector3 p = transform.position;
        kind = ActionKind.None;

        // Each kind only when it is the thing under the reticle (BUG-20261217-222842): the fire near a stump
        // looked at no longer takes E from the seat, a node looked at near a fire is gathered.
        projectile = WeaponProjectile.Nearest(p, PickUpRadius);
        if (projectile != null && InteractionAim.CouldTarget(projectile)) { kind = ActionKind.PickUp; return; }

        carcass = CarcassInteraction.FindButcherable(p);
        if (carcass != null && InteractionAim.CouldTarget(carcass)) { kind = ActionKind.Butcher; return; }

        // Fires, lit or not (BUG-20261214-195259: the player must always know why it does not cook).
        fire = CampfireCooking.FindAnyFire(p);
        if (fire != null && !InteractionAim.CouldTarget(fire)) fire = null;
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

        // The rod in hand and the view on the water: fishing first, a stone of the bank does not take E
        // (BUG-20261215-224131).
        if (Fishing.RodInHand && fishing.TryOffer() && !fishing.InfoOnly) { kind = ActionKind.Fish; return; }

        // Gather nodes before the info line: the action wins over the explanation. Only a node the
        // view is on, not merely one at the feet (BUG-20261215-204959); the most centred one.
        GatherNodes nodes = GatherNodes.Instance;
        gatherIndex = nodes != null ? nodes.FindBest(p, GatherReach, InteractionAim.AimAngle) : -1;
        if (gatherIndex >= 0)
        {
            // A rock that needs the pickaxe is only an explanation: fishing from it wins.
            GatherDefinition def = nodes.DefinitionOf(gatherIndex);
            if (def != null && !def.HasTool && fishing.TryOffer()) { kind = ActionKind.Fish; return; }
            gatherTarget = nodes.TargetFor(gatherIndex);
            kind = ActionKind.Gather;
            return;
        }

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
            case ActionKind.Gather:
                GatherDefinition def = GatherDefinitionNow();
                return def != null && def.seconds > 0f ? def.seconds : MaterialCatalog.GatherSeconds;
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
        if (kind == ActionKind.Butcher) TakeKnife();
        PlayActionPose(TotalSeconds() + 0.3f);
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
            if ((transform.position - actStart).sqrMagnitude > CancelDistance * CancelDistance || !fishing.Tick(GameInput.Held(GameAction.Interact, Key), anim))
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
        // From the inventory, E is not held: a new press stops it instead.
        bool held = autoCook ? !GameInput.Down(GameAction.Interact, Key) : GameInput.Held(GameAction.Interact, Key);
        if (!held || targetGone || (transform.position - actStart).sqrMagnitude > CancelDistance * CancelDistance)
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
            case ActionKind.Gather: verb = GatherDefinitionNow()?.doing ?? "Ramassage"; break;
            default: verb = "Cuisson"; break;
        }
        SetPrompt(ActionTransform(), verb + "... " + Mathf.RoundToInt(100f * Mathf.Clamp01(actTimer / total)) + " %"
                                     + (autoCook ? "  (" + GameInput.Label(GameAction.Interact, "E") + " ou s'éloigner : arrêter)" : ""));
        if (actTimer < total) return;

        switch (kind)
        {
            case ActionKind.Butcher:
                CarcassInteraction.Butcher(carcass, PlayerIdentity.Of(this));
                StopAction();
                return;
            case ActionKind.Relight:
                CampfireCooking.Relight(fire, PlayerIdentity.Of(this));
                StopAction();
                return;
            case ActionKind.Gather:
                if (GatherNodes.Instance != null) GatherNodes.Instance.Gather(gatherIndex, PlayerIdentity.Of(this));
                StopAction();
                return;
        }

        CampfireCooking.CookOne(rawMeat, PlayerIdentity.Of(this));
        // Still holding E with raw meat left: the next piece goes on the fire. From the inventory: the same stack only.
        if (!autoCook) rawMeat = CampfireCooking.FirstRawMeat();
        else if (PlayerIdentity.InventoryOf(this) == null || PlayerIdentity.InventoryOf(this).GetItemQuantity(rawMeat, "") <= 0
                 || (autoCookLeft > 0 && --autoCookLeft == 0)) rawMeat = null;
        if (rawMeat == null) { StopAction(); return; }
        actTimer = 0f;
        PlayActionPose(CampfireCooking.CookSeconds + 0.3f);
    }

    /// <summary>
    /// Butchering is done knife in hand (BUG-20261215-230344): the hunting knife, owned (it is given at start), is
    /// taken for the gesture; without it the player still butchers bare-handed, as before.
    /// </summary>
    void TakeKnife()
    {
        PlayerWeapon pw = PlayerIdentity.WeaponOf(this);
        if (pw == null || !pw.Owns(WeaponCatalog.Knife)) return;
        if (pw.Equipped != null && pw.Equipped.id == WeaponCatalog.Knife) return;   // already in hand: it stays
        heldBeforeKnife = pw.Equipped != null ? pw.Equipped.id : null;
        knifeTaken = pw.Equip(WeaponCatalog.Knife);
    }

    /// <summary>After butchering, what was in hand before comes back (hands free stays free), unless the player changed it.</summary>
    void PutKnifeBack()
    {
        if (!knifeTaken) return;
        knifeTaken = false;
        PlayerWeapon pw = PlayerIdentity.WeaponOf(this);
        if (pw != null && pw.Equipped != null && pw.Equipped.id == WeaponCatalog.Knife) pw.Equip(heldBeforeKnife);
        heldBeforeKnife = null;
    }

    void StopAction()
    {
        autoCook = false;
        autoCookLeft = 0;
        if (!acting) return;
        acting = false;
        if (anim != null) anim.StopBody();
        PlayerHandTool hands = GetComponent<PlayerHandTool>();
        if (hands != null && hands.ToolId == EquipmentCatalog.Pickaxe) hands.Stow(true);   // back on the back (gesture)
        PutKnifeBack();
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
