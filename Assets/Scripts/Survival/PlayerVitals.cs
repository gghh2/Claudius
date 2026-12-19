using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

public enum DamageCause { Hunger, Thirst, Exhaustion, CreatureBite, Fall, Drowning, Other }

/// <summary>Saved state of the player's body and of what is tied to it (SPEC_survie §1.8).</summary>
[Serializable]
public class PlayerVitalsSaveData
{
    public float health = PlayerVitals.MaxHealth;
    public NeedsState needs = NeedsState.Full;
    public int flaskCharges = PlayerVitals.FlaskMaxCharges;
    public int tonicDay = -1;
    public int tonicCount;
    /// <summary>Poultice (Lot C2): health still to come back, and how fast (HP per game hour).</summary>
    public float healOverTimeLeft;
    public float healOverTimeRate;

    public bool hasRestPoint;
    public Vector3 restPoint;
    public float restYaw;
    public int restQuality;

    public bool hasCamp;
    public Vector3 campPosition;
    public float campYaw;

    public bool hasDeathBag;
    public Vector3 deathBagPosition;
    public List<DeathBagItem> deathBagItems = new List<DeathBagItem>();
}

/// <summary>
/// The player's body (SPEC_survie §1.3): health 0..100 and the three needs.
///
/// Time comes from the game clock (<see cref="GameClock.SimulationDeltaMinutes"/>), never from
/// <c>Time.deltaTime</c>; over a time skip the hours are integrated in one block
/// (<see cref="ITimeSkipListener"/>, order 50) with the same maths (<see cref="NeedsModel"/>).
/// Empty gauges hurt (3 / 6 / 2 HP per hour), bites hurt (raptor 25, bear 40, T-rex 90).
/// At 0 HP the death flow takes over (<see cref="PlayerDeathFlow"/>).
///
/// <see cref="PlayerControllerCC"/> only reads the multipliers below: no survival logic there.
/// Added at run time by PlayerControllerCC, like PlayerHuntTarget.
/// </summary>
public class PlayerVitals : MonoBehaviour, ITimeSkipListener
{
    public const float MaxHealth = 100f;
    public const int FlaskMaxCharges = 3;
    public const float FlaskSip = 25f;
    public const float BiteInvulnerability = 1.5f;
    /// <summary>Needs level where a wait or a sleep stops by itself (§2.1).</summary>
    public const float SkipStopLevel = 10f;
    public const float RespawnHealth = 50f;
    public const float RespawnNeeds = 40f;

    // Own player's bag / equipment (ADR 0003: the state of THIS player, not of « the » player).
    PlayerIdentity identity;
    PlayerIdentity Identity => identity != null ? identity : (identity = PlayerIdentity.Of(this));
    PlayerInventory OwnInventory => Identity != null ? Identity.Inventory : null;
    PlayerEquipment OwnEquipment => Identity != null ? Identity.Equipment : null;

    /// <summary>Console « vitalspeed N »: needs run N times faster (tests). Not saved.</summary>
    public static float DebugRate = 1f;

    float health = MaxHealth;
    NeedsState needs = NeedsState.Full;
    bool isDead;
    float biteInvulnerableUntil;
    int flaskCharges = FlaskMaxCharges;
    int tonicDay = -1;
    int tonicCount;
    float healLeft, healRate;   // poultice: HP still to come back, HP per game hour

    bool hasRestPoint;
    Vector3 restPoint;
    float restYaw;
    SleepQuality restQuality;

    PlayerControllerCC controller;
    readonly float[] zeroHours = new float[3];

    public float Health { get { return health; } }
    public NeedsState Needs { get { return needs; } }
    public bool IsDead { get { return isDead; } }
    public int FlaskCharges { get { return flaskCharges; } }
    /// <summary>Health a poultice still gives back (HUD, craft panel).</summary>
    public float HealingLeft { get { return healLeft; } }
    public NeedsProfile Profile { get { return NeedsProfile.Player; } }

    public bool HasRestPoint { get { return hasRestPoint; } }
    public Vector3 RestPoint { get { return restPoint; } }
    public float RestYaw { get { return restYaw; } }
    public SleepQuality RestQuality { get { return restQuality; } }

    /// <summary>Any change (HUD).</summary>
    public event Action Changed;
    /// <summary>A need went down a level (Ok → Low → Critical → Empty): toasts, pulses.</summary>
    public event Action<NeedKind, NeedLevel> LevelCrossed;
    /// <summary>Health lost (amount, cause): red flash.</summary>
    public event Action<float, DamageCause> Damaged;
    public event Action<DamageCause> Died;

    // ===== Effects read by PlayerControllerCC (§2.1) =====

    /// <summary>Exhausted (energy at 0): walking speed -30 %; overloaded (F7 230645, <see cref="InventoryWeight"/>): -25 %;
    /// a billet on the shoulder (PlayerLumber): -35 %.</summary>
    public float SpeedFactor
    {
        get
        {
            float f = !isDead && needs.energy <= 0.001f ? 0.7f : 1f;
            if (Shouldering) f *= LumberConfig.ShoulderSpeedFactor;
            return Overloaded ? f * InventoryWeight.OverloadSpeedFactor : f;
        }
    }

    /// <summary>Exhausted (energy critical) or overloaded: no sprint.</summary>
    public bool CanSprint { get { return !isDead && needs.energy >= Profile.criticalThreshold && !Overloaded && !Shouldering; } }

    /// <summary>A billet on the shoulder (PlayerLumber, SPEC_bucheronnage §6): -35 % walk, no sprint, no jump.</summary>
    public bool CanJump => !Shouldering;

    PlayerLumber lumber;
    bool Shouldering
    {
        get
        {
            if (lumber == null) lumber = GetComponent<PlayerLumber>();
            return lumber != null && lumber.Carrying;
        }
    }

    // ===== Load (F7 230645): from this player's bag and equipment, once a frame =====

    int loadFrame = -1;
    float loadRatio;

    /// <summary>Carried weight over capacity (1 = full; over <see cref="InventoryWeight.BlockRatio"/>: nothing more taken).</summary>
    public float LoadRatio
    {
        get
        {
            if (loadFrame != Time.frameCount)
            {
                loadFrame = Time.frameCount;
                PlayerEquipment eq = OwnEquipment;
                loadRatio = InventoryWeight.Carried(OwnInventory, eq, this) / Mathf.Max(0.01f, InventoryWeight.Capacity(eq));
            }
            return loadRatio;
        }
    }

    public LoadLevel Load => InventoryWeight.LoadOf(LoadRatio);

    /// <summary>Over 100 %: slower, no sprint, the needs drain as when exerting.</summary>
    public bool Overloaded => !isDead && LoadRatio > 1f;

    /// <summary>A critical need: max stamina -25 %.</summary>
    public float MaxStaminaFactor
    {
        get
        {
            float c = Profile.criticalThreshold;
            return needs.satiety < c || needs.hydration < c || needs.energy < c ? 0.75f : 1f;
        }
    }

    /// <summary>Thirsty: stamina regeneration -20 %; overloaded: -50 % (the load wears the breath).</summary>
    public float StaminaRegenFactor
    {
        get
        {
            float f = needs.hydration < Profile.lowThreshold ? 0.8f : 1f;
            f *= WeatherStaminaFactor; // cold or heat (SPEC_meteo §4.1)
            return Overloaded ? f * 0.5f : f;
        }
    }

    PlayerWeatherExposure weatherExposure;
    float WeatherStaminaFactor
    {
        get
        {
            if (weatherExposure == null) weatherExposure = GetComponent<PlayerWeatherExposure>();
            return weatherExposure != null ? weatherExposure.StaminaRegenFactor : 1f;
        }
    }

    /// <summary>
    /// Extra drain from the weather (<see cref="PlayerWeatherExposure"/>: heat dries, cold tires), in points.
    /// Same level crossings and toasts as the normal drain.
    /// </summary>
    public void ApplyWeatherDrain(float hydration, float energy)
    {
        if (isDead || (hydration <= 0f && energy <= 0f)) return;
        NeedsState before = needs;
        needs.hydration = Mathf.Max(0f, needs.hydration - Mathf.Max(0f, hydration));
        needs.energy = Mathf.Max(0f, needs.energy - Mathf.Max(0f, energy));
        ReportCrossings(before, needs);
        RaiseChanged();
    }

    // ===== Lifecycle =====

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { DebugRate = 1f; }

    void Awake()
    {
        controller = GetComponent<PlayerControllerCC>();
        // Chutes (BUG-20261218-110109) : le corps se blesse en tombant de haut.
        if (GetComponent<PlayerFallDamage>() == null) gameObject.AddComponent<PlayerFallDamage>();
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    void OnEnable() { TimeSkipBus.Register(this); }
    void OnDisable() { TimeSkipBus.Unregister(this); }

    /// <summary>Back to the main menu: the next game (new or loaded) starts from a fresh body.</summary>
    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name == SceneNames.MainMenu) LoadSaveData(null);
    }

    void Update()
    {
        if (isDead) return;
        GameClock clock = GameClock.Instance;
        if (clock == null) return;
        // Live: the needs keep their real-time pace (0.5 game min/s), not the clock's day/night speed.
        float minutes = clock.NeedsDeltaMinutes;
        if (minutes <= 0f) return;

        // Walking overloaded is an effort too (F7 230645): the needs drain as when sprinting.
        bool exerting = controller != null && (controller.IsSprinting() || controller.IsSwimming() || Overloaded && controller.IsMoving());
        Advance(minutes / 60f * Mathf.Max(0f, DebugRate), exerting ? NeedsActivity.Exerting : NeedsActivity.Awake, SleepQuality.None);
    }

    // ===== Time =====

    public int SkipOrder { get { return 50; } }

    /// <summary>
    /// The skipped hours in one block: asleep (with the place's quality) or awake.
    /// A long skip never kills (BACKLOG « long saut de temps mortel »): Wait / Sleep are already cut where a need
    /// would reach <see cref="SkipStopLevel"/> (TimeSkipDirector.AllowedHours); a Debug skip (console « skip »,
    /// the +6 h of a respawn) is not cut, so it leaves the player at 1 HP at worst. Console « vitalspeed 0 » freezes
    /// the needs through a skip too (a faster rate is not applied to a skip: the cut above does not know it).
    /// </summary>
    public void OnTimeSkipped(TimeSkip skip)
    {
        if (isDead) return;
        float hours = skip.Hours * Mathf.Clamp01(DebugRate);
        if (skip.Kind == TimeSkipKind.Sleep)
            Advance(hours, NeedsActivity.Sleeping, TimeSkipDirector.CurrentSleepQuality, false);
        else
            Advance(hours, NeedsActivity.Awake, SleepQuality.None, false);
    }

    /// <summary>
    /// Needs, health regeneration and damage over <paramref name="hours"/> game hours. <paramref name="canKill"/> false
    /// (a time skip): the damage stops at 1 HP.
    /// </summary>
    void Advance(float hours, NeedsActivity activity, SleepQuality quality, bool canKill = true)
    {
        if (hours <= 0f) return;
        NeedsProfile p = Profile;
        NeedsState before = needs;
        needs = NeedsModel.Integrate(needs, p, hours, activity, quality, zeroHours);

        // Regeneration while the three needs stay fine (better in a bed or a tent).
        float low = p.lowThreshold;
        bool fine = needs.satiety >= low && needs.hydration >= low && needs.energy >= low;
        float regen = 0f;
        if (fine)
        {
            regen = 3f;
            if (activity == NeedsActivity.Sleeping)
            {
                if (quality == SleepQuality.Shelter) regen = 8f;
                else if (quality == SleepQuality.Camp) regen = 6f;
            }
        }

        float damage = 0f;
        DamageCause cause = DamageCause.Other;
        float worst = 0f;
        if (SurvivalSettings.NeedsHurt)
        {
            for (int i = 0; i < 3; i++)
            {
                float d = zeroHours[i] * p.DamagePerHourAtZero((NeedKind)i);
                damage += d;
                if (d > worst) { worst = d; cause = CauseOf((NeedKind)i); }
            }
        }

        // Poultice (Lot C2): a steady heal over its hours, whatever the needs.
        float healed = 0f;
        if (healLeft > 0f && !isDead)
        {
            healed = Mathf.Min(healLeft, healRate * hours);
            healLeft -= healed;
            if (healLeft <= 0.01f) { healLeft = 0f; healRate = 0f; }
        }

        health = Mathf.Clamp(health + regen * hours + healed - damage, 0f, MaxHealth);
        if (!canKill && health < 1f) health = 1f;   // a time skip never kills
        ReportCrossings(before, needs);
        if (damage > 0f && Damaged != null) Damaged(damage, cause);
        RaiseChanged();
        if (health <= 0f) Die(cause);
    }

    static DamageCause CauseOf(NeedKind k)
    {
        switch (k)
        {
            case NeedKind.Satiety: return DamageCause.Hunger;
            case NeedKind.Hydration: return DamageCause.Thirst;
            default: return DamageCause.Exhaustion;
        }
    }

    void ReportCrossings(NeedsState before, NeedsState after)
    {
        if (LevelCrossed == null) return;
        NeedsProfile p = Profile;
        foreach (NeedKind k in NeedsModel.Kinds)
        {
            NeedLevel a = NeedsModel.Level(before.Get(k), p);
            NeedLevel b = NeedsModel.Level(after.Get(k), p);
            if (b > a) LevelCrossed(k, b);
        }
    }

    /// <summary>
    /// How long a wait or a sleep can last before a need reaches <see cref="SkipStopLevel"/> (10):
    /// the skip stops there by itself (§2.1). <paramref name="limiting"/> = the need that stops it.
    /// </summary>
    public float PredictSafeHours(float hours, TimeSkipKind kind, SleepQuality quality, out NeedKind limiting)
    {
        limiting = NeedKind.Hydration;
        if (kind == TimeSkipKind.Debug) return hours;
        NeedsActivity a = kind == TimeSkipKind.Sleep ? NeedsActivity.Sleeping : NeedsActivity.Awake;
        SleepQuality q = kind == TimeSkipKind.Sleep ? quality : SleepQuality.None;
        float safe = hours;
        foreach (NeedKind k in NeedsModel.Kinds)
        {
            float h = NeedsModel.HoursUntil(needs, Profile, k, SkipStopLevel, a, q);
            if (h < safe) { safe = h; limiting = k; }
        }
        return Mathf.Max(0f, safe);
    }

    // ===== Damage and care =====

    public void TakeDamage(float amount, DamageCause cause)
    {
        if (isDead || amount <= 0f) return;
        health = Mathf.Max(0f, health - amount);
        if (Damaged != null) Damaged(amount, cause);
        RaiseChanged();
        if (health <= 0f) Die(cause);
    }

    /// <summary>
    /// A creature's jaws close on the player. False when nothing happens (dead, respawning,
    /// just bitten: 1.5 s of grace). True = bitten: the creature gives up for a while.
    /// </summary>
    public bool TakeBite(CreatureBrain biter)
    {
        if (isDead || PlayerRespawn.IsProtectedFor(this) || Time.time < biteInvulnerableUntil) return false;
        biteInvulnerableUntil = Time.time + BiteInvulnerability;
        float damage = BiteDamage(CreatureSpecies.Identify(biter));
        if (biter != null) Knockback(biter.transform.position);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Creature))
            Debug.Log("[Vitals] Morsure de " + (biter != null ? biter.name : "?") + " : -" + damage + " PV");
        TakeDamage(damage, DamageCause.CreatureBite);
        return true;
    }

    /// <summary>Bite damage per species (§2.3).</summary>
    public static float BiteDamage(CreatureSpeciesId species)
    {
        switch (species)
        {
            case CreatureSpeciesId.Velociraptor: return 25f;
            case CreatureSpeciesId.Bear: return 40f;
            case CreatureSpeciesId.TRex: return 90f;
            case CreatureSpeciesId.Protoceratops: return 10f;   // beak, herd stance
            // Defence blows (BACKLOG 2026-12-15, to judge in game): a herbivore warns, it does not hunt;
            // 4 horn blows / 3 club blows from full health, time to back off between two.
            case CreatureSpeciesId.Triceratops: return 30f;     // horns, charge
            case CreatureSpeciesId.Ankylosaurus: return 35f;    // tail club
            default: return 20f;
        }
    }

    void Knockback(Vector3 from)
    {
        CharacterController cc = GetComponent<CharacterController>();
        if (cc == null || !cc.enabled) return;
        Vector3 away = transform.position - from;
        away.y = 0f;
        if (away.sqrMagnitude < 0.01f) away = -transform.forward;
        cc.Move(away.normalized * 0.8f);
    }

    public void Heal(float amount)
    {
        if (isDead || amount <= 0f) return;
        health = Mathf.Min(MaxHealth, health + amount);
        RaiseChanged();
    }

    /// <summary>
    /// Gives back <paramref name="amount"/> HP over <paramref name="hours"/> game hours (poultice, Lot C2).
    /// A second one adds to what is left, at the faster of the two rates.
    /// </summary>
    public void HealOverTime(float amount, float hours)
    {
        if (isDead || amount <= 0f) return;
        float rate = amount / Mathf.Max(0.1f, hours);
        healLeft += amount;
        healRate = Mathf.Max(healRate, rate);
        RaiseChanged();
    }

    public void Drink(float hydration)
    {
        if (isDead || hydration <= 0f) return;
        needs.hydration = Mathf.Min(100f, needs.hydration + hydration);
        RaiseChanged();
    }

    /// <summary>
    /// The player ate or drank something (after the effects): an inventory item id (<see cref="Consume"/>),
    /// <see cref="EquipmentCatalog.Flask"/> for a sip of the flask, <see cref="WaterSipId"/> for a sip at the
    /// water's edge (WaterDrinkInteraction). For the guided start and the quests.
    /// </summary>
    public static event Action<string> Consumed;

    /// <summary>Id raised by <see cref="Consumed"/> for a sip of water at the water's edge.</summary>
    public const string WaterSipId = "eau";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetConsumed() { Consumed = null; }

    /// <summary>Raises <see cref="Consumed"/> (drinking at the water is not an item: WaterDrinkInteraction calls this).</summary>
    public static void NotifyConsumed(string id) { if (!string.IsNullOrEmpty(id)) Consumed?.Invoke(id); }

    /// <summary>Eats or drinks one <paramref name="itemId"/> from the inventory (ConsumableCatalog).</summary>
    public bool Consume(string itemId)
    {
        if (isDead) return false;
        ConsumableDefinition d = ConsumableCatalog.Resolve(itemId);   // AI shop food too (BUG-20261214-195259)
        if (d == null || d.isService) return false;
        PlayerInventory inv = OwnInventory;
        if (inv == null || !inv.RemoveItem(itemId, 1, "")) return false;

        NeedsState s = needs;
        s.Set(NeedKind.Satiety, s.satiety + d.satiety);
        s.Set(NeedKind.Hydration, s.hydration + d.hydration);

        string extra = null;
        if (d.energy > 0f)
        {
            int day = GameClock.Instance != null ? GameClock.Instance.Day : 0;
            if (day != tonicDay) { tonicDay = day; tonicCount = 0; }
            if (tonicCount < ConsumableCatalog.TonicPerDay) { s.Set(NeedKind.Energy, s.energy + d.energy); tonicCount++; }
            else extra = "Sans effet : trop d'infusions aujourd'hui.";
        }
        needs = s;
        if (d.health > 0f) health = Mathf.Min(MaxHealth, health + d.health);
        if (d.healOverTime > 0f) HealOverTime(d.healOverTime, d.healHours);

        if (d.nauseaChance > 0f && UnityEngine.Random.value < d.nauseaChance)
        {
            needs.Set(NeedKind.Hydration, needs.hydration - 15f);
            extra = FishCatalog.IsRawFish(itemId) ? "Nausée : le poisson cru passe mal." : "Nausée : la viande crue passe mal.";
            TakeDamage(5f, DamageCause.Other);
        }
        RaiseChanged();

        if (NotificationManager.Instance != null)
        {
            NotificationManager.Instance.ShowInfo(ConsumableCatalog.DisplayName(itemId) + " consommé.");
            if (extra != null) NotificationManager.Instance.ShowWarning(extra);
        }
        NotifyConsumed(itemId);
        return true;
    }

    // ===== Flask (equipment « gourde ») =====

    public bool HasFlask { get { PlayerEquipment eq = OwnEquipment; return eq != null && eq.Has(EquipmentCatalog.Flask); } }

    public bool SipFlask()
    {
        if (isDead || !HasFlask || flaskCharges <= 0) return false;
        flaskCharges--;
        Drink(FlaskSip);
        NotifyConsumed(EquipmentCatalog.Flask);
        return true;
    }

    /// <summary>Pours one charge of the flask into a recipe (the infusion, Lot C2). False: no flask or empty.</summary>
    public bool UseFlaskCharge()
    {
        if (isDead || !HasFlask || flaskCharges <= 0) return false;
        flaskCharges--;
        RaiseChanged();
        return true;
    }

    /// <summary>Sets the flask's charges (0 to <see cref="FlaskMaxCharges"/>): the guided start hands an empty flask.</summary>
    public void SetFlaskCharges(int charges)
    {
        flaskCharges = Mathf.Clamp(charges, 0, FlaskMaxCharges);
        RaiseChanged();
    }

    public void RefillFlask()
    {
        if (flaskCharges == FlaskMaxCharges) return;
        flaskCharges = FlaskMaxCharges;
        RaiseChanged();
    }

    // ===== Rest point, death =====

    /// <summary>The last bed, camp or fire where the player slept 4 h or more: the respawn point.</summary>
    public void SetRestPoint(Vector3 position, float yaw, SleepQuality quality)
    {
        hasRestPoint = true;
        restPoint = position;
        restYaw = yaw;
        restQuality = quality;
    }

    void Die(DamageCause cause)
    {
        if (isDead) return;
        isDead = true;
        health = 0f;
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
            Debug.Log("[Vitals] Mort : " + cause);
        if (Died != null) Died(cause);
        RaiseChanged();
        PlayerDeathFlow.Begin(this, cause);
    }

    /// <summary>Back to life after a death (respawn): health 50, needs 40.</summary>
    public void Revive()
    {
        isDead = false;
        health = RespawnHealth;
        healLeft = healRate = 0f;
        needs = new NeedsState(RespawnNeeds, RespawnNeeds, RespawnNeeds);
        biteInvulnerableUntil = 0f;
        RaiseChanged();
    }

    /// <summary>
    /// Lifted by a teammate while down (multiplayer, <see cref="PlayerDowned"/>): back up with <paramref name="hp"/> health,
    /// needs and bag as they were.
    /// </summary>
    public void ReviveDowned(float hp)
    {
        if (!isDead) return;
        isDead = false;
        health = Mathf.Clamp(hp, 1f, MaxHealth);
        biteInvulnerableUntil = 0f;
        RaiseChanged();
    }

    /// <summary>Console: sets the needs (and health) directly.</summary>
    public void DebugSet(float satiety, float hydration, float energy, float hp)
    {
        needs = new NeedsState(Mathf.Clamp(satiety, 0f, 100f), Mathf.Clamp(hydration, 0f, 100f), Mathf.Clamp(energy, 0f, 100f));
        if (hp >= 0f) health = Mathf.Clamp(hp, 1f, MaxHealth);
        RaiseChanged();
    }

    void RaiseChanged() { if (Changed != null) Changed(); }

    // ===== Save =====

    public PlayerVitalsSaveData GetSaveData()
    {
        var d = new PlayerVitalsSaveData
        {
            health = isDead ? RespawnHealth : health,
            needs = needs,
            flaskCharges = flaskCharges,
            tonicDay = tonicDay,
            tonicCount = tonicCount,
            healOverTimeLeft = healLeft,
            healOverTimeRate = healRate,
            hasRestPoint = hasRestPoint,
            restPoint = restPoint,
            restYaw = restYaw,
            restQuality = (int)restQuality,
        };
        PlayerCamp.WriteSave(this, d);
        DeathBag.WriteSave(d);
        return d;
    }

    /// <summary>Null (old save, new game) = full health and needs, no rest point, no camp, no bag.</summary>
    public void LoadSaveData(PlayerVitalsSaveData d)
    {
        if (d == null) d = new PlayerVitalsSaveData();
        isDead = false;
        health = Mathf.Clamp(d.health, 1f, MaxHealth);
        needs = d.needs;
        flaskCharges = Mathf.Clamp(d.flaskCharges, 0, FlaskMaxCharges);
        tonicDay = d.tonicDay;
        tonicCount = d.tonicCount;
        healLeft = Mathf.Max(0f, d.healOverTimeLeft);
        healRate = healLeft > 0f ? Mathf.Max(0.1f, d.healOverTimeRate) : 0f;
        hasRestPoint = d.hasRestPoint;
        restPoint = d.restPoint;
        restYaw = d.restYaw;
        restQuality = (SleepQuality)d.restQuality;
        biteInvulnerableUntil = 0f;
        PlayerCamp.ReadSave(this, d);
        DeathBag.ReadSave(d);
        PlayerDeathFlow.Abort();
        RaiseChanged();
    }
}
