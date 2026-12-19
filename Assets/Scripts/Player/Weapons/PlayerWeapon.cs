using System;
using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;

[Serializable]
public class WeaponSaveData
{
    /// <summary>Weapon in hand (WeaponCatalog id), null = hands free.</summary>
    public string equipped;
}

/// <summary>
/// The weapon in the player's hand (SPEC_survie §1.9), added by PlayerControllerCC.
/// One at a time: keys 1-4 (knife, spear, bow, rod; the same key again = hands free), or the
/// wheel when the camera zoom does not use it. Taking out and putting away is a gesture of
/// <see cref="GestureSeconds"/> (user decision 2026-12-16): from the back (spear, bow, rod: the prop leaves the back
/// halfway through) or from the bag (knife); no attack meanwhile, and the same key again cancels it.
/// <see cref="Equip"/> stays instant (loads, butchering, ladders...). Left click attacks, aimed with the camera (screen
/// centre, see <see cref="WeaponHUD"/>):
///   - knife: slash at 1.5 m;
///   - spear: click = thrust at 2.2 m; hold then release = throw (25 m), to pick up (E) afterwards;
///   - bow: hold to draw (longer = faster, stronger arrow), release to shoot; uses « fleche »;
///   - key 4: the fishing rod (<see cref="WeaponCatalog.FishingRod"/>, BUG-20261215-224131), not a weapon: no click;
///     in hand, the line is cast where the view meets the water (E, <see cref="PlayerFishingAction"/>).
/// No change of hands while a line is out or a spear watch runs (<see cref="PlayerFishingAction.Active"/>).
/// Owning a weapon = owning the equipment of the same id; the knife is given at start (and to
/// old saves). Animations: <see cref="PlayerWeaponAnimator"/> (UAL clips). No firearm (user decision 2026-12-16).
/// </summary>
public class PlayerWeapon : MonoBehaviour
{
    // Own player's bag / equipment (ADR 0003: the weapon of THIS player; no static Instance, see PlayerRegistry.LocalWeapon).
    PlayerIdentity identity;
    PlayerIdentity Identity => identity != null ? identity : (identity = PlayerIdentity.Of(this));
    PlayerInventory OwnInventory => Identity != null ? Identity.Inventory : null;
    PlayerEquipment OwnEquipment => Identity != null ? Identity.Equipment : null;

    const float SpearThrowHold = 0.35f;
    const float BowMinDraw = 0.35f;
    const float BowFullDraw = 1.0f;
    const float ArrowSpeed = 50f;
    const float SpearSpeed = 24f;
    const float MeleeHalfAngle = 60f;
    const float MeleeHitDelay = 0.22f;
    const float AimHeight = 1.45f;
    /// <summary>The high third-person camera looks at the player: a screen-centre hit closer than this is ignored.</summary>
    const float MinAimDistance = 6f;

    public WeaponDefinition Equipped { get; private set; }
    /// <summary>The spear is out of hand (thrown, lying somewhere).</summary>
    public bool SpearThrown { get; private set; }
    /// <summary>Bow draw / spear wind-up, 0-1 (0 when not charging).</summary>
    public float Charge { get; private set; }

    /// <summary>The bow is being drawn (mouse held after the notch): an arrow is on the string (BUG-20261215-215829).</summary>
    public bool IsDrawingBow => charging && Equipped != null && Equipped.kind == WeaponKind.Bow;
    /// <summary>Where the weapon in hand points now (updated each frame; the reticle is drawn there).</summary>
    public Vector3 AimPoint { get; private set; }
    /// <summary>Time of the last melee blow (knife slash, spear thrust): first person plays the blow on the prop (FirstPersonHeldItem).</summary>
    public float StrikeStartedAt { get; private set; } = -10f;

    /// <summary>A live animal was struck by the player (any weapon).</summary>
    public event Action<DamageInfo, CreatureLife> Hit;
    /// <summary>Weapon changed, ammunition spent, spear thrown or recovered.</summary>
    public event Action Changed;

    PlayerVitals vitals;
    PlayerControllerCC controller;
    PlayerWeaponAnimator anim;
    HuntTarget self;
    PlayerEquipment equipment;
    float nextAttack;
    float pressTime = -1f;
    bool charging;
    bool handsHidden;
    PlayerHandTool handTool;

    void Awake()
    {
        vitals = GetComponent<PlayerVitals>();
        controller = GetComponent<PlayerControllerCC>();
        anim = GetComponent<PlayerWeaponAnimator>();
        if (anim == null) anim = gameObject.AddComponent<PlayerWeaponAnimator>();
        self = GetComponent<PlayerHuntTarget>();
        // The work tool in hand and the tools borrowed from the world (user decision 2026-12-16) ride along.
        handTool = GetComponent<PlayerHandTool>();
        if (handTool == null) handTool = gameObject.AddComponent<PlayerHandTool>();
        if (GetComponent<PlayerBorrowedTool>() == null) gameObject.AddComponent<PlayerBorrowedTool>();
    }

    void OnDestroy()
    {
        BindEquipment(null);
    }

    // ===== Ownership =====

    void BindEquipment(PlayerEquipment e)
    {
        if (equipment == e) return;
        if (equipment != null) equipment.OnEquipmentChanged -= OnEquipmentChanged;
        equipment = e;
        if (equipment != null)
        {
            equipment.OnEquipmentChanged += OnEquipmentChanged;
            EnsureKnife();
            // New Game scene (new game, or back from the menu): projectiles are gone, owned set is new.
            SpearThrown = false;
            if (Equipped != null && !OwnsHoldable(Equipped)) Equip(null);
            else RefreshHold();
        }
    }

    void OnEquipmentChanged(string id)
    {
        if (id != null) return;
        // A game was loaded: the knife is always there; a weapon no longer owned leaves the hand.
        EnsureKnife();
        if (Equipped != null && !OwnsHoldable(Equipped)) Equip(null);
    }

    void EnsureKnife()
    {
        if (equipment != null && !equipment.Has(WeaponCatalog.Knife)) equipment.Grant(WeaponCatalog.Knife);
    }

    public bool Owns(string id) { return equipment != null && equipment.Has(id); }

    /// <summary>The player owns <paramref name="w"/>: the weapon of that id, or either fishing line for the rod.</summary>
    bool OwnsHoldable(WeaponDefinition w)
    {
        if (w == null) return false;
        return w.kind == WeaponKind.Rod ? Owns(FishCatalog.Line) || Owns(FishCatalog.StrongLine) : Owns(w.id);
    }

    /// <summary>The fishing rod is in hand.</summary>
    public bool RodInHand => Equipped != null && Equipped.kind == WeaponKind.Rod;

    // ===== Equip =====

    /// <summary>
    /// Takes <paramref name="id"/> in hand at once, no gesture (null or unknown = hands free; either line = the rod):
    /// loads, butchering, ladders, fishing. False if not owned. The player's own choice goes through <see cref="RequestEquip"/>.
    /// </summary>
    public bool Equip(string id)
    {
        WeaponDefinition w = WeaponCatalog.Holdable(id);
        if (w != null && !OwnsHoldable(w)) return false;
        wanted = w;
        moving = null;
        SetHeld(w);
        return true;
    }

    void SetHeld(WeaponDefinition w)
    {
        CancelCharge();
        Equipped = w;
        nextAttack = Mathf.Max(nextAttack, Time.time + 0.25f);
        RefreshHold();
        if (Changed != null) Changed();
    }

    void SelectSlot(int slot)
    {
        WeaponDefinition w = WeaponCatalog.HoldableBySlot(slot);
        if (w == null) return;
        if (wanted == w) { Request(null); return; }   // the same key again: put away (while taking it out: cancelled)
        if (!OwnsHoldable(w))
        {
            Toast("Vous n'avez pas de " + w.displayName.ToLowerInvariant() + ".", true);
            return;
        }
        Request(w);
    }

    void CycleWeapon(int step)
    {
        var list = WeaponCatalog.Holdables;
        int count = list.Count + 1; // + hands free
        int current = wanted == null ? list.Count : IndexOf(wanted);
        for (int i = 1; i <= count; i++)
        {
            int k = ((current + step * i) % count + count) % count;
            if (k == list.Count) { Request(null); return; }
            if (OwnsHoldable(list[k])) { Request(list[k]); return; }
        }
    }

    // ===== Draw / stow gesture (user decision 2026-12-16) =====

    /// <summary>Length of taking out, or of putting away, one weapon (s). A change of weapon is both.</summary>
    public const float GestureSeconds = 0.5f;

    WeaponDefinition wanted;      // what the player asked to hold (null: hands free)
    WeaponDefinition moving;      // being taken out or put away (null: no gesture)
    float gestureProgress;        // 0 = on the back / in the bag, 1 = in hand; the prop changes place at 0.5
    int gestureDir;               // +1 taking out, -1 putting away

    /// <summary>A weapon is being taken out or put away: no attack.</summary>
    public bool Gesturing => moving != null;

    /// <summary>What the player asked to hold: <see cref="Equipped"/> once the gesture is over.</summary>
    public WeaponDefinition WantedInHand => wanted;

    /// <summary>The player's choice, with the gesture: <paramref name="id"/> in hand (null = hands free). False if not owned or the hands are taken.</summary>
    public bool RequestEquip(string id)
    {
        WeaponDefinition w = WeaponCatalog.Holdable(id);
        if (w != null && !OwnsHoldable(w)) return false;
        return Request(w);
    }

    /// <summary>Like the number key of <paramref name="id"/>: takes it out, or puts it away if it is in hand or coming.</summary>
    public bool RequestToggle(string id)
    {
        WeaponDefinition w = WeaponCatalog.Holdable(id);
        return RequestEquip(w != null && wanted == w ? null : id);
    }

    bool Request(WeaponDefinition w)
    {
        if (w != null && handTool != null && handTool.Holding)
        {
            Toast(handTool.Borrowed ? $"Les mains sont prises : posez d'abord {handTool.Label} ({GameInput.Label(GameAction.Interact, "E")})." : $"Les mains sont prises ({handTool.Label}).", true);
            return false;
        }
        wanted = w;
        return true;
    }

    /// <summary>Weapons with a back slot come off the back; the knife comes from the bag (belt).</summary>
    static bool FromBack(WeaponDefinition w)
    {
        BackItem item;
        switch (w.kind)
        {
            case WeaponKind.Spear: item = BackItem.Spear; break;
            case WeaponKind.Bow: item = BackItem.Bow; break;
            case WeaponKind.Rod: item = BackItem.Rod; break;
            default: return false;
        }
        return BackGearProps.Load().Find(item, false) != null;
    }

    void TickGesture()
    {
        if (moving == null)
        {
            if (wanted == Equipped) return;
            if (Equipped != null) BeginGesture(Equipped, -1);
            else if (OwnsHoldable(wanted)) BeginGesture(wanted, 1);
            else { wanted = null; return; }
            if (moving == null) return;
        }
        else if (gestureDir > 0 && wanted != moving) TurnGesture(-1);   // cancelled while taking it out: it goes back
        else if (gestureDir < 0 && wanted == moving) TurnGesture(1);    // asked again while putting it away
        gestureProgress += gestureDir * Time.deltaTime / GestureSeconds;
        bool inHand = gestureProgress >= 0.5f;
        if (inHand && Equipped != moving) SetHeld(moving);
        else if (!inHand && Equipped == moving) SetHeld(null);
        if (gestureProgress >= 1f || gestureProgress <= 0f) moving = null;
    }

    void BeginGesture(WeaponDefinition w, int dir)
    {
        // A thrown spear: nothing to take out or put away.
        if (w.kind == WeaponKind.Spear && SpearThrown) { SetHeld(dir > 0 ? w : null); return; }
        moving = w;
        gestureDir = dir;
        gestureProgress = dir > 0 ? 0f : 1f;
        CancelCharge();
        anim.PlayDraw(FromBack(w), GestureSeconds, dir < 0);
    }

    void TurnGesture(int dir)
    {
        gestureDir = dir;
        float left = dir > 0 ? 1f - gestureProgress : gestureProgress;
        anim.PlayDraw(FromBack(moving), left * GestureSeconds, dir < 0);
    }

    /// <summary>The hands are hidden (dead, swimming): what was asked is in hand at once, no gesture.</summary>
    void FinishGestureNow()
    {
        if (moving == null) return;
        moving = null;
        SetHeld(wanted != null && OwnsHoldable(wanted) ? wanted : null);
    }

    static int IndexOf(WeaponDefinition w)
    {
        var list = WeaponCatalog.Holdables;
        for (int i = 0; i < list.Count; i++) if (list[i] == w) return i;
        return list.Count;
    }

    void RefreshHold()
    {
        if (handsHidden || Equipped == null) { anim.SetHold(null); return; }
        switch (Equipped.kind)
        {
            case WeaponKind.Spear: anim.SetHold(SpearThrown ? null : "Sword_Idle"); break;
            case WeaponKind.Rod: anim.SetHold("Sword_Idle"); break;          // the rod held up in front, like the spear
            default: anim.SetHold(null); break;                               // knife, bow: arms free until used
        }
    }

    // ===== Input =====

    void Update()
    {
        if (equipment != OwnEquipment) BindEquipment(OwnEquipment);
        if (GamePause.IsPaused) return;

        bool hide = vitals != null && vitals.IsDead || controller != null && controller.IsSwimming();
        if (hide != handsHidden) { handsHidden = hide; CancelCharge(); RefreshHold(); }
        if (hide) FinishGestureNow();
        bool blocked = hide || UnifiedUIManager.HudShouldHide(false) || UIInputUtils.IsTypingInInputField() || TimeSkipDirector.IsBusy;
        if (blocked) { CancelCharge(); return; }
        // On a ladder both hands hold the rungs: no slot key, no wheel, no attack (BUG-20261215-234307).
        if (controller != null && controller.IsClimbing) { CancelCharge(); return; }
        // A line out or a spear watch: the hands stay as they are (the rod would leave with its line).
        if (PlayerFishingAction.Active) return;

        for (int slot = 1; slot <= 4; slot++)
            if (Input.GetKeyDown(KeyCode.Alpha0 + slot) || Input.GetKeyDown(KeyCode.Keypad0 + slot)) SelectSlot(slot);
        float wheel = Input.mouseScrollDelta.y + GameInput.PadWheel(GameAction.PreviousWeapon, GameAction.NextWeapon);
        if (Mathf.Abs(wheel) > 0.01f && WheelIsFree()) CycleWeapon(wheel > 0f ? -1 : 1);
        TickGesture();

        if (Equipped == null || Gesturing) return;   // no attack while taking out or putting away
        Vector3 o, d;
        Aim(AimRange(Equipped), out o, out d);
        switch (Equipped.kind)
        {
            case WeaponKind.Knife:
                if (AttackDown()) TryAttack();
                break;
            case WeaponKind.Spear: UpdateSpear(); break;
            case WeaponKind.Bow: UpdateBow(); break;
        }
    }

    // Mouse (not over a UI) or the pad's right trigger.
    static bool AttackDown() => Input.GetMouseButtonDown(0) && !PointerOverUI() || GameInput.PadDown(GameAction.Attack);
    static bool AttackHeld() => Input.GetMouseButton(0) || GameInput.PadHeld(GameAction.Attack);

    static bool PointerOverUI()
    {
        return EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
    }

    static bool WheelIsFree()
    {
        Camera cam = Camera.main;
        CameraFollow follow = cam != null ? cam.GetComponent<CameraFollow>() : null;
        return follow == null || follow.lockZoom || !follow.enableZoom || follow.Mode == CameraFollow.ViewMode.FirstPerson;
    }

    void UpdateSpear()
    {
        if (AttackDown() && Time.time >= nextAttack)
        {
            if (SpearThrown) { Toast($"Votre lance est plus loin : ramassez-la ({GameInput.Label(GameAction.Interact, "E")}).", true); return; }
            pressTime = Time.time;
            charging = true;
        }
        if (!charging) return;
        float held = Time.time - pressTime;
        Charge = Mathf.Clamp01((held - SpearThrowHold) / (BowFullDraw - SpearThrowHold));
        if (AttackHeld()) return;
        charging = false;
        Charge = 0f;
        if (held < SpearThrowHold) Thrust();
        else ThrowSpear(Mathf.Clamp01((held - SpearThrowHold) / (BowFullDraw - SpearThrowHold)));
    }

    void UpdateBow()
    {
        if (AttackDown() && Time.time >= nextAttack)
        {
            if (!HasAmmo(Equipped)) { Toast("Plus de flèches.", true); return; }
            pressTime = Time.time;
            charging = true;
            anim.PlayAction("Bow_Notch", 0.45f);
            anim.SetHold("Bow_Aim_Neutral");
        }
        if (!charging) return;
        float draw = Mathf.Clamp01((Time.time - pressTime) / BowFullDraw);
        Charge = draw;
        if (AttackHeld()) return;
        charging = false;
        Charge = 0f;
        anim.SetHold(null);
        if (Time.time - pressTime >= BowMinDraw) ShootArrow(draw);
    }

    void CancelCharge()
    {
        if (!charging) return;
        charging = false;
        Charge = 0f;
        RefreshHold();
    }

    /// <summary>
    /// Instant primary attack of the weapon in hand: slash, thrust, full-draw arrow.
    /// False if none (hands free, cooldown, no ammunition, spear thrown).
    /// </summary>
    public bool TryAttack()
    {
        if (Equipped == null || Gesturing || Time.time < nextAttack) return false;
        switch (Equipped.kind)
        {
            case WeaponKind.Knife: Slash(); return true;
            case WeaponKind.Spear:
                if (SpearThrown) return false;
                Thrust();
                return true;
            case WeaponKind.Bow:
                if (!HasAmmo(Equipped)) { Toast("Plus de flèches.", true); return false; }
                return ShootArrow(1f);
        }
        return false;
    }

    // ===== Attacks =====

    void Slash()
    {
        nextAttack = Time.time + Equipped.cooldown;
        anim.PlayAction("Sword_Regular_A", 0.45f);
        StrikeStartedAt = Time.time;
        StartCoroutine(MeleeAfter(MeleeHitDelay, Equipped.range, Equipped.damage));
    }

    void Thrust()
    {
        nextAttack = Time.time + Equipped.cooldown;
        anim.PlayAction("Sword_Attack", 0.9f);
        StrikeStartedAt = Time.time;
        StartCoroutine(MeleeAfter(MeleeHitDelay + 0.15f, Equipped.range, Equipped.damage));
    }

    IEnumerator MeleeAfter(float delay, float range, float damage)
    {
        yield return new WaitForSeconds(delay);
        Vector3 origin, dir;
        Aim(range, out origin, out dir);
        CreatureLife target = MeleeTarget(origin, dir, range);
        if (target == null) yield break;
        Collider body = NPCHuntTarget.FindSolidCollider(target.transform);
        Vector3 point = body != null ? body.ClosestPoint(origin) : target.transform.position + Vector3.up * 0.5f;
        StrikeResult r = WeaponHits.Strike(target, point, transform.position, damage, false, self);
        WeaponFx.Impact(point, (origin - point).normalized, body, r != StrikeResult.Immune);
    }

    /// <summary>Nearest live animal in front, within reach of its body.</summary>
    CreatureLife MeleeTarget(Vector3 origin, Vector3 dir, float range)
    {
        Vector3 flatDir = dir;
        flatDir.y = 0f;
        if (flatDir.sqrMagnitude < 0.0001f) flatDir = transform.forward;
        flatDir.Normalize();
        CreatureLife best = null;
        float bestDist = float.MaxValue;
        var all = CreatureLife.Active;
        for (int i = 0; i < all.Count; i++)
        {
            CreatureLife l = all[i];
            if (l == null || l.IsDead || !l.IsBound) continue;
            Vector3 to = l.transform.position - transform.position;
            to.y = 0f;
            Collider body = NPCHuntTarget.FindSolidCollider(l.transform);
            float reach = body != null ? Vector3.Distance(body.ClosestPoint(origin), origin) : to.magnitude;
            if (reach > range) continue;
            if (to.sqrMagnitude > 0.01f && Vector3.Angle(flatDir, to) > MeleeHalfAngle && reach > 0.6f) continue;
            if (reach < bestDist) { bestDist = reach; best = l; }
        }
        return best;
    }

    void ThrowSpear(float power)
    {
        nextAttack = Time.time + Equipped.cooldown;
        Vector3 origin, dir;
        Aim(Equipped.throwRange, out origin, out dir);
        Vector3 start = origin + dir * 0.8f + transform.right * 0.15f;
        Vector3 v = (dir + Vector3.up * 0.05f).normalized * SpearSpeed * Mathf.Lerp(0.75f, 1f, power);
        ThrownSpear.Throw(start, v, Equipped.throwDamage, self, transform);
        SpearThrown = true;
        anim.PlayAction("OverhandThrow", 0.9f);
        WeaponFxLibrary lib = WeaponFx.Library;
        if (lib != null) WeaponFx.Play(lib.spearThrow, start, 0.9f, 30f);
        RefreshHold();
        if (Changed != null) Changed();
    }

    /// <summary>Called by <see cref="ThrownSpear"/> when picked up.</summary>
    public void OnSpearRecovered()
    {
        SpearThrown = false;
        anim.PlayBody("PickUp_Kneeling", 1.2f);
        RefreshHold();
        if (Changed != null) Changed();
    }

    bool ShootArrow(float draw)
    {
        string arrowId;
        if (!TakeArrow(out arrowId)) { Toast("Plus de flèches.", true); return false; }
        nextAttack = Time.time + Equipped.cooldown;
        Vector3 origin, dir;
        Aim(Equipped.range, out origin, out dir);
        Vector3 start = origin + dir * 0.7f;
        float k = Mathf.Lerp(0.55f, 1f, draw);
        float ammoFactor = WeaponCatalog.ArrowDamageFactor(arrowId);
        Arrow.Shoot(start, (dir + Vector3.up * 0.02f).normalized * ArrowSpeed * k, Equipped.damage * k * ammoFactor, self, transform, arrowId);
        anim.PlayAction("Bow_Shoot", 0.6f);
        WeaponFxLibrary lib = WeaponFx.Library;
        if (lib != null) WeaponFx.Play(lib.bowRelease, start, 0.8f, 25f);
        if (Changed != null) Changed();
        return true;
    }

    // ===== Aim =====

    static float AimRange(WeaponDefinition w)
    {
        return w.kind == WeaponKind.Spear ? w.throwRange : w.kind == WeaponKind.Knife ? 15f : w.range;
    }

    /// <summary>
    /// From the player's chest toward what the screen centre shows (camera aim), ignoring the
    /// player's body and anything between the camera and the player. When that point is at the
    /// player's feet (the follow camera looks down on the player), the shot goes level, along the
    /// camera's heading. The result is kept in <see cref="AimPoint"/> for the reticle.
    /// </summary>
    void Aim(float range, out Vector3 origin, out Vector3 dir)
    {
        Camera cam = Camera.main;
        // First person (BUG-20261215-230138): the shot leaves the eye along the view, through the reticle at the
        // screen centre, near or far, up or down. The chest origin and the « too close: go level » rule below are
        // for the high follow camera only: in first person they bent the arrow off the reticle (level under 6 m,
        // and from 0.2-0.3 m under the eye).
        if (cam != null && InteractionAim.FirstPerson)
        {
            origin = cam.transform.position;
            dir = cam.transform.forward;
            Vector3 aimed = origin + dir * range;
            float nearest = float.MaxValue;
            foreach (RaycastHit h in Physics.RaycastAll(origin, dir, range, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (h.collider.transform.IsChildOf(transform)) continue;
                if (h.distance < nearest) { nearest = h.distance; aimed = h.point; }
            }
            AimPoint = aimed;
            return;
        }
        // Crouched (sneaking), the bow is lower with the body: the shot leaves from there, not from over
        // the head (BUG-20261215-215758).
        origin = transform.position + Vector3.up * (AimHeight * Mathf.Max(0.5f, transform.lossyScale.y) - (PlayerIdentity.CrouchOf(this)?.HeightDrop ?? 0f));
        if (cam == null) { dir = transform.forward; return; }
        Ray ray = InteractionAim.AimRay(cam);
        float skip = Mathf.Max(0f, Vector3.Dot(origin - ray.origin, ray.direction));
        float far = skip + range;
        Vector3 target = ray.GetPoint(far);
        RaycastHit[] all = Physics.RaycastAll(ray, far, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i].distance < skip || all[i].collider.transform.IsChildOf(transform)) continue;
            if (all[i].distance < best) { best = all[i].distance; target = all[i].point; }
        }
        Vector3 flat = target - origin;
        flat.y = 0f;
        if (flat.magnitude < MinAimDistance)
        {
            Vector3 heading = cam.transform.forward;
            heading.y = 0f;
            heading = heading.sqrMagnitude > 0.0001f ? heading.normalized : transform.forward;
            target = origin + heading * range;
            RaycastHit hit;
            if (RayFromPlayer(origin, heading, range, out hit)) target = hit.point;
        }
        AimPoint = target;
        dir = target - origin;
        dir = dir.sqrMagnitude > 0.0001f ? dir.normalized : transform.forward;
    }

    /// <summary>
    /// Recomputes <see cref="AimPoint"/> from the camera's current pose. For the reticle, drawn after
    /// the camera moved (LateUpdate): <see cref="Update"/> aims with last frame's camera.
    /// </summary>
    public void RefreshAimPoint()
    {
        if (Equipped == null) return;
        Vector3 o, d;
        Aim(AimRange(Equipped), out o, out d);
    }

    bool RayFromPlayer(Vector3 origin, Vector3 dir, float range, out RaycastHit best)
    {
        best = default(RaycastHit);
        RaycastHit[] all = Physics.RaycastAll(origin, dir, range, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float bestDist = float.MaxValue;
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i].collider.transform.IsChildOf(transform)) continue;
            if (all[i].distance < bestDist) { bestDist = all[i].distance; best = all[i]; }
        }
        return bestDist < float.MaxValue;
    }

    // ===== Ammunition =====

    /// <summary>Ammunition for <paramref name="w"/> (-1: none needed). The bow counts every arrow (<see cref="WeaponCatalog.ArrowIds"/>).</summary>
    public int AmmoCount(WeaponDefinition w)
    {
        if (w == null || string.IsNullOrEmpty(w.ammoId)) return -1;
        PlayerInventory inv = OwnInventory;
        if (inv == null) return 0;
        if (w.ammoId != WeaponCatalog.Arrow) return inv.GetItemQuantity(w.ammoId, "");
        int n = 0;
        foreach (string id in WeaponCatalog.ArrowIds) n += inv.GetItemQuantity(id, "");
        return n;
    }

    /// <summary>
    /// Takes one arrow, the best first: iron-tipped (Lot C2), flint, stone flake (lot « ressources »);
    /// <paramref name="arrowId"/>: the one taken.
    /// </summary>
    bool TakeArrow(out string arrowId)
    {
        arrowId = WeaponCatalog.Arrow;
        PlayerInventory inv = OwnInventory;
        if (inv == null) return false;
        foreach (string id in WeaponCatalog.ArrowIds)
            if (inv.RemoveItem(id, 1, "")) { arrowId = id; return true; }
        return false;
    }

    bool HasAmmo(WeaponDefinition w) { return w == null || string.IsNullOrEmpty(w.ammoId) || AmmoCount(w) > 0; }

    bool TakeAmmo(WeaponDefinition w)
    {
        if (w == null || string.IsNullOrEmpty(w.ammoId)) return true;
        PlayerInventory inv = OwnInventory;
        return inv != null && inv.RemoveItem(w.ammoId, 1, "");
    }

    // ===== Events / save =====

    /// <summary>Raised by <see cref="WeaponHits.Strike"/>.</summary>
    public void RaiseHit(DamageInfo hit, CreatureLife life)
    {
        if (Hit != null) Hit(hit, life);
    }

    static void Toast(string text, bool warning)
    {
        if (NotificationManager.Instance == null) return;
        if (warning) NotificationManager.Instance.ShowWarning(text);
        else NotificationManager.Instance.ShowInfo(text);
    }

    public WeaponSaveData GetSaveData()
    {
        return new WeaponSaveData { equipped = Equipped != null ? Equipped.id : null };
    }

    /// <summary>Old saves (null): hands free. A thrown spear is back in hand (projectiles are not saved).</summary>
    public void LoadSaveData(WeaponSaveData data)
    {
        SpearThrown = false;
        BindEquipment(OwnEquipment);
        EnsureKnife();
        Equip(data != null ? data.equipped : null);
    }
}
