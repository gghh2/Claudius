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
/// One at a time: keys 1-4 (knife, spear, bow, rifle; the same key again = hands free), or the
/// wheel when the camera zoom does not use it. Left click attacks, aimed with the camera (screen
/// centre, see <see cref="WeaponHUD"/>):
///   - knife: slash at 1.5 m;
///   - spear: click = thrust at 2.2 m; hold then release = throw (25 m), to pick up (E) afterwards;
///   - bow: hold to draw (longer = faster, stronger arrow), release to shoot; uses « fleche »;
///   - rifle: one shot (60 m, ray), then reload; uses « cartouche »; the shot is heard far away
///     and scares the fauna (<see cref="Gunshot"/>).
/// Owning a weapon = owning the equipment of the same id; the knife is given at start (and to
/// old saves). Animations: <see cref="PlayerWeaponAnimator"/> (UAL clips, Pistol_* for the rifle).
/// </summary>
public class PlayerWeapon : MonoBehaviour
{
    public static PlayerWeapon Instance { get; private set; }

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
    /// <summary>Where the weapon in hand points now (updated each frame; the reticle is drawn there).</summary>
    public Vector3 AimPoint { get; private set; }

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

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(this); return; }
        Instance = this;
        vitals = GetComponent<PlayerVitals>();
        controller = GetComponent<PlayerControllerCC>();
        anim = GetComponent<PlayerWeaponAnimator>();
        if (anim == null) anim = gameObject.AddComponent<PlayerWeaponAnimator>();
        self = GetComponent<PlayerHuntTarget>();
    }

    void OnDestroy()
    {
        BindEquipment(null);
        if (Instance == this) Instance = null;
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
            if (Equipped != null && !Owns(Equipped.id)) Equip(null);
            else RefreshHold();
        }
    }

    void OnEquipmentChanged(string id)
    {
        if (id != null) return;
        // A game was loaded: the knife is always there; a weapon no longer owned leaves the hand.
        EnsureKnife();
        if (Equipped != null && !Owns(Equipped.id)) Equip(null);
    }

    void EnsureKnife()
    {
        if (equipment != null && !equipment.Has(WeaponCatalog.Knife)) equipment.Grant(WeaponCatalog.Knife);
    }

    public bool Owns(string id) { return equipment != null && equipment.Has(id); }

    // ===== Equip =====

    /// <summary>Takes <paramref name="id"/> in hand (null or unknown = hands free). False if not owned.</summary>
    public bool Equip(string id)
    {
        WeaponDefinition w = WeaponCatalog.Get(id);
        if (w != null && !Owns(w.id)) return false;
        CancelCharge();
        Equipped = w;
        nextAttack = Mathf.Max(nextAttack, Time.time + 0.25f);
        RefreshHold();
        if (Changed != null) Changed();
        return true;
    }

    void SelectSlot(int slot)
    {
        WeaponDefinition w = WeaponCatalog.BySlot(slot);
        if (w == null) return;
        if (Equipped == w) { Equip(null); return; }
        if (!Owns(w.id))
        {
            Toast("Vous n'avez pas de " + w.displayName.ToLowerInvariant() + ".", true);
            return;
        }
        Equip(w.id);
    }

    void CycleWeapon(int step)
    {
        var list = WeaponCatalog.Weapons;
        int count = list.Count + 1; // + hands free
        int current = Equipped == null ? list.Count : IndexOf(Equipped);
        for (int i = 1; i <= count; i++)
        {
            int k = ((current + step * i) % count + count) % count;
            if (k == list.Count) { Equip(null); return; }
            if (Owns(list[k].id)) { Equip(list[k].id); return; }
        }
    }

    static int IndexOf(WeaponDefinition w)
    {
        var list = WeaponCatalog.Weapons;
        for (int i = 0; i < list.Count; i++) if (list[i] == w) return i;
        return list.Count;
    }

    void RefreshHold()
    {
        if (handsHidden || Equipped == null) { anim.SetHold(null); return; }
        switch (Equipped.kind)
        {
            case WeaponKind.Spear: anim.SetHold(SpearThrown ? null : "Sword_Idle"); break;
            case WeaponKind.Rifle: anim.SetHold("Pistol_Aim_Neutral"); break; // placeholder: no rifle clip in UAL
            default: anim.SetHold(null); break;                               // knife, bow: arms free until used
        }
    }

    // ===== Input =====

    void Update()
    {
        if (equipment != PlayerEquipment.Instance) BindEquipment(PlayerEquipment.Instance);
        if (Time.timeScale <= 0f) return;

        bool hide = vitals != null && vitals.IsDead || controller != null && controller.IsSwimming();
        if (hide != handsHidden) { handsHidden = hide; CancelCharge(); RefreshHold(); }
        bool blocked = hide || UnifiedUIManager.HudShouldHide(false) || UIInputUtils.IsTypingInInputField() || TimeSkipDirector.IsBusy;
        if (blocked) { CancelCharge(); return; }

        for (int slot = 1; slot <= 4; slot++)
            if (Input.GetKeyDown(KeyCode.Alpha0 + slot) || Input.GetKeyDown(KeyCode.Keypad0 + slot)) SelectSlot(slot);
        float wheel = Input.mouseScrollDelta.y;
        if (Mathf.Abs(wheel) > 0.01f && WheelIsFree()) CycleWeapon(wheel > 0f ? -1 : 1);

        if (Equipped == null) return;
        Vector3 o, d;
        Aim(AimRange(Equipped), out o, out d);
        switch (Equipped.kind)
        {
            case WeaponKind.Knife:
            case WeaponKind.Rifle:
                if (Input.GetMouseButtonDown(0) && !PointerOverUI()) TryAttack();
                break;
            case WeaponKind.Spear: UpdateSpear(); break;
            case WeaponKind.Bow: UpdateBow(); break;
        }
    }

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
        if (Input.GetMouseButtonDown(0) && !PointerOverUI() && Time.time >= nextAttack)
        {
            if (SpearThrown) { Toast("Votre lance est plus loin : ramassez-la (E).", true); return; }
            pressTime = Time.time;
            charging = true;
        }
        if (!charging) return;
        float held = Time.time - pressTime;
        Charge = Mathf.Clamp01((held - SpearThrowHold) / (BowFullDraw - SpearThrowHold));
        if (Input.GetMouseButton(0)) return;
        charging = false;
        Charge = 0f;
        if (held < SpearThrowHold) Thrust();
        else ThrowSpear(Mathf.Clamp01((held - SpearThrowHold) / (BowFullDraw - SpearThrowHold)));
    }

    void UpdateBow()
    {
        if (Input.GetMouseButtonDown(0) && !PointerOverUI() && Time.time >= nextAttack)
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
        if (Input.GetMouseButton(0)) return;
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
    /// Instant primary attack of the weapon in hand: slash, thrust, full-draw arrow, rifle shot.
    /// False if none (hands free, cooldown, no ammunition, spear thrown).
    /// </summary>
    public bool TryAttack()
    {
        if (Equipped == null || Time.time < nextAttack) return false;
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
            case WeaponKind.Rifle: return FireRifle();
        }
        return false;
    }

    // ===== Attacks =====

    void Slash()
    {
        nextAttack = Time.time + Equipped.cooldown;
        anim.PlayAction("Sword_Regular_A", 0.45f);
        StartCoroutine(MeleeAfter(MeleeHitDelay, Equipped.range, Equipped.damage));
    }

    void Thrust()
    {
        nextAttack = Time.time + Equipped.cooldown;
        anim.PlayAction("Sword_Attack", 0.9f);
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
        float ammoFactor = arrowId == WeaponCatalog.IronArrow ? WeaponCatalog.IronArrowDamageFactor : 1f;
        Arrow.Shoot(start, (dir + Vector3.up * 0.02f).normalized * ArrowSpeed * k, Equipped.damage * k * ammoFactor, self, transform, arrowId);
        anim.PlayAction("Bow_Shoot", 0.6f);
        WeaponFxLibrary lib = WeaponFx.Library;
        if (lib != null) WeaponFx.Play(lib.bowRelease, start, 0.8f, 25f);
        if (Changed != null) Changed();
        return true;
    }

    bool FireRifle()
    {
        if (!TakeAmmo(Equipped)) { Toast("Plus de cartouches.", true); return false; }
        nextAttack = Time.time + Equipped.cooldown;
        Vector3 origin, dir;
        Aim(Equipped.range, out origin, out dir);
        Vector3 muzzle = origin + dir * 0.6f;
        WeaponFx.MuzzleFlash(muzzle, dir);
        Gunshot.Fire(muzzle);
        CameraShake.GroundImpulse(transform.position, 0.18f, 5f);

        RaycastHit hit;
        if (RayFromPlayer(origin, dir, Equipped.range, out hit))
        {
            CreatureLife life = WeaponHits.AnimalOf(hit.collider);
            StrikeResult r = life != null ? WeaponHits.Strike(life, hit.point, transform.position, Equipped.damage, true, self) : StrikeResult.NotAnimal;
            WeaponFx.Impact(hit.point, hit.normal, hit.collider, r == StrikeResult.Hurt || r == StrikeResult.Killed);
        }

        StartCoroutine(RifleRecoilAndReload());
        if (Changed != null) Changed();
        return true;
    }

    IEnumerator RifleRecoilAndReload()
    {
        anim.PlayAction("Pistol_Shoot", 0.6f);
        yield return new WaitForSeconds(0.55f);
        if (Equipped == null || Equipped.kind != WeaponKind.Rifle) yield break;
        anim.PlayAction("Pistol_Reload", 1.2f);
        WeaponFxLibrary lib = WeaponFx.Library;
        if (lib != null) WeaponFx.Play(lib.rifleReload, transform.position + Vector3.up, 0.7f, 15f);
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
        origin = transform.position + Vector3.up * AimHeight * Mathf.Max(0.5f, transform.lossyScale.y);
        Camera cam = Camera.main;
        if (cam == null) { dir = transform.forward; return; }
        Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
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

    /// <summary>Ammunition for <paramref name="w"/> (-1: none needed). The bow counts plain and iron-tipped arrows.</summary>
    public int AmmoCount(WeaponDefinition w)
    {
        if (w == null || string.IsNullOrEmpty(w.ammoId)) return -1;
        PlayerInventory inv = PlayerInventory.Instance;
        if (inv == null) return 0;
        int n = inv.GetItemQuantity(w.ammoId, "");
        if (w.ammoId == WeaponCatalog.Arrow) n += inv.GetItemQuantity(WeaponCatalog.IronArrow, "");
        return n;
    }

    /// <summary>Takes one arrow, iron-tipped first (Lot C2); <paramref name="arrowId"/>: the one taken.</summary>
    bool TakeArrow(out string arrowId)
    {
        arrowId = WeaponCatalog.IronArrow;
        PlayerInventory inv = PlayerInventory.Instance;
        if (inv == null) return false;
        if (inv.RemoveItem(WeaponCatalog.IronArrow, 1, "")) return true;
        arrowId = WeaponCatalog.Arrow;
        return inv.RemoveItem(WeaponCatalog.Arrow, 1, "");
    }

    bool HasAmmo(WeaponDefinition w) { return w == null || string.IsNullOrEmpty(w.ammoId) || AmmoCount(w) > 0; }

    bool TakeAmmo(WeaponDefinition w)
    {
        if (w == null || string.IsNullOrEmpty(w.ammoId)) return true;
        return PlayerInventory.Instance != null && PlayerInventory.Instance.RemoveItem(w.ammoId, 1, "");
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
        BindEquipment(PlayerEquipment.Instance);
        EnsureKnife();
        Equip(data != null ? data.equipped : null);
    }
}
