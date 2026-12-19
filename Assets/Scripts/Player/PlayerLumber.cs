using UnityEngine;

/// <summary>
/// The player's woodcutting (SPEC_bucheronnage §6), on the player's own GameObject (added by HuntInteraction), with
/// the same world requests as the NPC woodcutters (<see cref="LumberWorld"/>): the player is passed in, never
/// looked up (ADR 0003). With the woodcutter's axe owned (<see cref="LumberConfig.AxeId"/>, sold by the smiths):
///   - a fellable tree within reach: hold E « Abattre » (axe in hand, TreeChopping_Loop); the work is game time and
///     stays on the tree between two holds (<see cref="LumberWorld.AddChop"/>); when it gives, the player warns anyone
///     in the fall line like an NPC woodcutter (three times, then it falls) — the feller is never hurt by his tree;
///   - a lying trunk: hold E « Débiter » (Mining_Loop, a downward stroke) until the billets lie on the ground;
///   - a billet (no axe needed): E lifts it onto the shoulder (<see cref="ShoulderCarry"/>), out of the bag:
///     <see cref="LumberConfig.ShoulderSpeedFactor"/> walk, no sprint, no jump (read by <see cref="PlayerVitals"/>),
///     weapons put away; E puts it down in front, or, by a hamlet woodpile, into its stores
///     (<see cref="LumberWorld.DeliverBillet"/> → HamletStores.Add) with a little regard if the hamlet needs wood
///     (<see cref="ReputationSources.OnGiven"/>, capped a day). Swimming, climbing, a weapon taken or death drop it.
/// The hunt's E actions come first (HuntInteraction.HasOffer); while working or carrying, they give way to this.
/// Nothing saved here: a billet on the shoulder is saved by the world, at the player's feet.
/// Tools are not conjured (user decision 2026-12-16): the weapon in hand is put away first, then the axe comes out of
/// the bag with the gesture (<see cref="PlayerHandTool"/>), and the work starts only then; it goes back the same way.
/// An axe borrowed from a billet (<see cref="PlayerBorrowedTool"/>) does the work too, and stays in hand afterwards.
/// </summary>
[DisallowMultipleComponent]
public class PlayerLumber : MonoBehaviour
{
    const float ProbeInterval = 0.2f;
    const float CancelDistance = 2.5f;
    const float BlowSeconds = 0.97f;   // TreeChopping_Loop length
    const string ChopState = "TreeChopping_Loop", BuckState = "Mining_Loop";

    PlayerVitals vitals;
    PlayerControllerCC controller;
    PlayerWeapon weapon;
    PlayerWeaponAnimator anim;
    ShoulderCarry shoulder;
    LumberAimTarget aim;
    PlayerHandTool hands;
    string actState;
    bool axeAsked, bodyStarted;

    LumberTarget target;
    bool hasTarget;
    float nextProbe;
    bool acting;
    Vector3 actStart;
    float lastMinute = -1f;
    float nextBlow, nextFellTry;
    int warnings;
    uint carried;
    string heldBefore;
    bool weaponStowed;
    Transform promptOwner;
    string promptText;

    /// <summary>This player's id for the world's jobs (one player today, one id each in co-op).</summary>
    public string OwnerId => LumberConfig.PlayerOwner;

    /// <summary>A billet on the shoulder: slower, no sprint, no jump (PlayerVitals).</summary>
    public bool Carrying => carried != 0;

    /// <summary>Working (holding E) or carrying: the other E actions (HuntInteraction) give way.</summary>
    public bool Busy => acting || carried != 0;

    bool HasAxe => PlayerIdentity.EquipmentOf(this) != null && PlayerIdentity.EquipmentOf(this).Has(LumberConfig.AxeId) || BorrowedAxe;

    /// <summary>An axe taken from a billet is in hand (<see cref="PlayerBorrowedTool"/>).</summary>
    bool BorrowedAxe => Hands != null && Hands.Borrowed && Hands.ToolId == PlayerBorrowedTool.IdOf(ToolKind.Axe);

    PlayerHandTool Hands => hands != null ? hands : hands = GetComponent<PlayerHandTool>();

    /// <summary>A prompt of this component is up (a tree, a trunk, a billet, the shoulder): other E users give way.</summary>
    public bool Offering => promptText != null;

    void Awake()
    {
        vitals = GetComponent<PlayerVitals>();
        controller = GetComponent<PlayerControllerCC>();
        weapon = GetComponent<PlayerWeapon>();
        var go = new GameObject("LumberAim");
        go.transform.SetParent(transform, false);
        aim = go.AddComponent<LumberAimTarget>();
    }

    void OnEnable() { if (vitals != null) vitals.Damaged += OnDamaged; }

    void OnDisable()
    {
        if (vitals != null) vitals.Damaged -= OnDamaged;
        StopAct();
        if (carried != 0) PutDown();
        Prompt(null, null);
    }

    void OnDamaged(float amount, DamageCause cause) { if (acting) StopAct(); }

    Animator Body => controller != null && controller.animator != null ? controller.animator : GetComponentInChildren<Animator>();

    // ───────────────────────── Frame ─────────────────────────

    void Update()
    {
        if (anim == null) anim = GetComponent<PlayerWeaponAnimator>();
        LumberWorld w = LumberWorld.Instance;
        if (w == null) { Prompt(null, null); return; }
        bool blocked = vitals != null && vitals.IsDead || UnifiedUIManager.HudShouldHide(false)
                       || UIInputUtils.IsTypingInInputField() || TimeSkipDirector.IsBusy || NPCInteractionFocus.Any;

        if (carried != 0) { UpdateCarry(w, blocked); return; }
        if (blocked || !acting && PlayerIdentity.HuntOf(this)?.HasOffer == true) { StopAct(); Prompt(null, null); return; }
        if (acting) { UpdateAct(w); return; }

        if (Time.time >= nextProbe)
        {
            nextProbe = Time.time + ProbeInterval;
            hasTarget = w.TryFindPlayerTarget(transform.position, LumberConfig.PlayerReach, OwnerId, out target);
        }
        if (!hasTarget || target.kind != LumberTargetKind.Billet && !HasAxe) { Prompt(null, null); return; }

        aim.transform.position = target.point;
        aim.SetShape(target.shape);
        InteractionAim.Offer(aim, null);
        if (!InteractionAim.IsTarget(aim) || !InteractionAim.IsFacing(target.point)) { Prompt(null, null); return; }

        string text;
        switch (target.kind)
        {
            case LumberTargetKind.Billet: text = $"Porter la bille sur l'épaule ({InteractKey}) : {target.kg:F0} kg"; break;
            case LumberTargetKind.Trunk:
                text = target.refusal ?? $"Débiter le tronc en {target.billets} billes (maintenir {InteractKey})" + Percent(target.progress);
                break;
            default: text = target.refusal ?? $"Abattre l'arbre (maintenir {InteractKey})" + Percent(target.progress); break;
        }
        Prompt(aim.transform, text);
        if (target.refusal != null || !GameInput.Down(GameAction.Interact, HuntInteraction.Key)) return;
        if (target.kind == LumberTargetKind.Billet) Lift(w);
        else StartAct(w);
    }

    static string InteractKey => GameInput.Label(GameAction.Interact, "E");

    static string Percent(float p) => p > 0.005f ? $" : {Mathf.RoundToInt(p * 100f)} %" : "";

    // ───────────────────────── Felling, bucking ─────────────────────────

    void StartAct(LumberWorld w)
    {
        if (Hands != null && Hands.Borrowed && !BorrowedAxe)
        {
            NotificationManager.Instance?.ShowInfo($"Les mains sont prises : posez d'abord {Hands.Label} ({InteractKey})");
            return;
        }
        if (target.kind == LumberTargetKind.Tree && !w.TryReserveTree(target.id, OwnerId, transform, out string refusal))
        {
            NotificationManager.Instance?.ShowInfo(refusal);
            return;
        }
        acting = true;
        actStart = transform.position;
        lastMinute = -1f;
        warnings = 0;
        nextFellTry = 0f;
        StowWeapon();
        actState = target.kind == LumberTargetKind.Tree && HasBodyState(ChopState) ? ChopState : BuckState;
        axeAsked = bodyStarted = false;
    }

    /// <summary>
    /// Before the first stroke: the weapon put away, then the axe out of the bag (a borrowed one is already in hand),
    /// then the stroke animation. False while waiting (no work counted).
    /// </summary>
    bool ToolReady()
    {
        if (bodyStarted) return true;
        if (weapon != null && (weapon.Gesturing || weapon.Equipped != null)) return false;
        if (!axeAsked)
        {
            axeAsked = true;
            if (!BorrowedAxe && Hands != null) Hands.Draw(LumberConfig.AxeId, "la hache", PlayerHandTool.BuildAxe(), false, false);
            return false;
        }
        if (Hands != null && Hands.Busy) return false;
        bodyStarted = true;
        lastMinute = -1f;
        if (anim != null) anim.PlayBody(actState, 3600f);
        return true;
    }

    void UpdateAct(LumberWorld w)
    {
        if (!GameInput.Held(GameAction.Interact, HuntInteraction.Key) || (transform.position - actStart).sqrMagnitude > CancelDistance * CancelDistance)
        {
            StopAct();
            return;
        }
        if (!ToolReady()) return;
        GameClock clock = GameClock.Instance;
        float minutes = 0f;
        if (clock != null && !clock.IsSkipping)
        {
            float now = clock.TotalMinutes;
            if (lastMinute >= 0f) minutes = Mathf.Max(0f, now - lastMinute);
            lastMinute = now;
        }
        if (Time.time >= nextBlow)
        {
            nextBlow = Time.time + BlowSeconds;
            LumberAudio.Play(LumberAudio.Kind.Chop, target.point);
        }

        if (target.kind == LumberTargetKind.Trunk)
        {
            if (w.AddBuck(target.id, OwnerId, minutes)) { StopAct(); return; }
            float p = w.BuckProgress(target.id);
            if (p < 0f) { StopAct(); return; }
            Prompt(aim.transform, "Débitage..." + Percent(Mathf.Max(0.01f, p)));
            return;
        }

        bool ready = w.AddChop(target.id, OwnerId, minutes);
        float progress = w.ChopProgress(target.id);
        if (progress < 0f) { StopAct(); return; }   // gone (felled by someone else, reservation lost)
        Prompt(aim.transform, "Abattage..." + Percent(Mathf.Max(0.01f, progress)));
        if (!ready || Time.time < nextFellTry) return;
        switch (w.TryFell(target.id, transform, warnings >= LumberConfig.WarnTries))
        {
            case FellResult.Felled:
                SpeechBubbles.Show(transform, "Ça tombe !", 2.5f);
                StopAct();
                break;
            case FellResult.Occupied:
                // the same rule as an NPC woodcutter: warn, wait, three times, then it falls
                warnings++;
                nextFellTry = Time.time + LumberConfig.WarnSeconds;
                SpeechBubbles.Show(transform, LumberConfig.WarnLine, LumberConfig.WarnSeconds - 0.5f);
                break;
            case FellResult.Failed:
                NotificationManager.Instance?.ShowInfo("Impossible de le faire tomber sans dégâts : il faudra un autre arbre");
                StopAct();
                break;
        }
    }

    void StopAct()
    {
        if (!acting) return;
        acting = false;
        if (anim != null) anim.StopBody();
        // The own axe back in the bag (gesture); a borrowed one stays in hand.
        if (axeAsked && !BorrowedAxe && Hands != null && Hands.ToolId == LumberConfig.AxeId) Hands.Stow(false);
        axeAsked = bodyStarted = false;
        RestoreWeapon();
        nextProbe = 0f;
    }

    bool HasBodyState(string state)
    {
        Animator a = Body;
        if (a == null || a.runtimeAnimatorController == null) return false;
        int layer = a.GetLayerIndex(PlayerWeaponAnimator.BodyLayer);
        return layer >= 0 && a.HasState(layer, Animator.StringToHash(state));
    }

    // ───────────────────────── Carrying ─────────────────────────

    void Lift(LumberWorld w)
    {
        uint id = target.id;
        if (!w.BilletSize(id, out float radius, out float length)) return;
        GameObject view = w.TakeBillet(id, OwnerId);
        if (view == null) return;
        StowWeapon();
        Animator a = Body;
        if (shoulder == null && a != null)
        {
            shoulder = a.GetComponent<ShoulderCarry>();
            if (shoulder == null) shoulder = a.gameObject.AddComponent<ShoulderCarry>();
        }
        if (shoulder != null) shoulder.Carry(view, radius, length);
        else { view.transform.SetParent(transform, false); view.transform.localPosition = new Vector3(0.2f, 1.6f, 0f); }
        carried = id;
        hasTarget = false;
    }

    void UpdateCarry(LumberWorld w, bool blocked)
    {
        if (NetSession.IsClientOnly && !w.NetCarries(carried))
        {
            // The host gave this billet to another (lot mp_requetes_2): nothing on the shoulder any more.
            carried = 0;
            if (shoulder != null) shoulder.Release();
            RestoreWeapon();
            nextProbe = 0f;
            Prompt(null, null);
            return;
        }
        bool mustDrop = vitals != null && vitals.IsDead
                        || controller != null && (controller.IsSwimming() || controller.IsClimbing)
                        || weapon != null && weapon.WantedInHand != null;   // a weapon taken in hand: the billet goes down
        if (mustDrop) { PutDown(); Prompt(null, null); return; }
        if (blocked) { Prompt(null, null); return; }   // in a dialogue: still on the shoulder

        bool atPile = w.TryNearestWoodpile(transform.position, LumberConfig.PlayerDepositReach, out Vector3 pile, out HamletStores store);
        if (atPile)
        {
            aim.transform.position = pile + Vector3.up * 0.8f;
            Prompt(aim.transform, $"Déposer la bille au tas de bois ({InteractKey}) : bois pour {store.DisplayName}");
        }
        else Prompt(transform, $"Poser la bille ({InteractKey})");
        if (!GameInput.Down(GameAction.Interact, HuntInteraction.Key)) return;
        if (atPile) Deliver(w, store);
        else PutDown();
    }

    void Deliver(LumberWorld w, HamletStores store)
    {
        // The world request (ADR 0003): checked then applied for this player.
        PlayerIdentity who = PlayerIdentity.Of(this);
        if (!w.TryDeliverBillet(who, carried, store, out int stored, out string refusal) && refusal != null)
        {
            // full: the billet stays on the shoulder (E elsewhere puts it down)
            RequestFeedback.Info(who, refusal);
            return;
        }
        // (refused without a reason: the billet is not in the world any more; off the shoulder, as before)
        carried = 0;
        if (shoulder != null) shoulder.Release();
        if (stored >= 0) RequestFeedback.Success(who, $"+{stored} bois pour {store.DisplayName}");   // -1: the host answers
        RestoreWeapon();
        nextProbe = 0f;
    }

    /// <summary>The billet goes down in front of the player (on the ground again, anyone may take it).</summary>
    void PutDown()
    {
        if (carried == 0) return;
        uint id = carried;
        carried = 0;
        if (shoulder != null) shoulder.Release();
        if (LumberWorld.Instance != null) LumberWorld.Instance.DropBillet(id, transform.position + transform.forward * 0.9f, transform.forward);
        if (weapon == null || weapon.WantedInHand == null) RestoreWeapon(); else { weaponStowed = false; heldBefore = null; }
        nextProbe = 0f;
    }

    // ───────────────────────── Weapon ─────────────────────────

    void StowWeapon()
    {
        if (weaponStowed || weapon == null || weapon.WantedInHand == null) return;
        heldBefore = weapon.WantedInHand.id;
        weaponStowed = weapon.RequestEquip(null);   // put away with the gesture (user decision 2026-12-16)
    }

    void RestoreWeapon()
    {
        if (!weaponStowed || carried != 0 || acting) return;
        weaponStowed = false;
        if (weapon != null && weapon.WantedInHand == null && !string.IsNullOrEmpty(heldBefore)) weapon.RequestEquip(heldBefore);
        heldBefore = null;
    }

    // ───────────────────────── Prompt ─────────────────────────

    void Prompt(Transform owner, string text)
    {
        if (owner == promptOwner && text == promptText) return;
        if (promptOwner != null && promptOwner != owner) InteractionPrompt.HideIfCaller(promptOwner);
        promptOwner = owner;
        promptText = text;
        if (owner != null && text != null) InteractionPrompt.Show(text, owner);
        else if (owner != null) InteractionPrompt.HideIfCaller(owner);
    }
}

/// <summary>
/// The aim shape of what the player can cut or carry (a terrain trunk, a lying trunk, a billet): no collider of its own,
/// so the first-person reticle is tested against this shape (<see cref="IAimShape"/>, like the gather nodes).
/// </summary>
public class LumberAimTarget : MonoBehaviour, IAimShape
{
    Bounds shape;
    bool hasShape;

    public void SetShape(Bounds b) { shape = b; hasShape = true; }

    public bool TryGetAimShape(out Bounds b)
    {
        b = shape;
        return hasShape;
    }
}
