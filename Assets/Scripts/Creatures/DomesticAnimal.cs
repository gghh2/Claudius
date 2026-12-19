using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A hamlet beast of burden (protocératops domestiqué, BACKLOG « Proto domestique »): the same body and
/// species as the wild one, bound to a tame runtime copy of its profile
/// (<see cref="EcosystemSpeciesProfile.CloneAsDomestic"/>), outside the ecosystem model:
///   - never a prey (<see cref="CreatureLife.CanEat"/>), no fear of the player nor of the predators,
///     no defence stance, never runs in its pen, no snap at the curious; a blow still makes it bolt;
///   - wanders in its pen (<see cref="DomesticPen"/>: home point and radius) and follows the NPC who
///     leads it (<see cref="CreatureBrain.FollowLeader"/>);
///   - wounding or killing it costs the traveller the hamlet's regard (SPEC_reputation,
///     <see cref="ReputationReason.Livestock"/>, user decision of 2026-12-16: harsher): <see cref="WoundPenalty"/>
///     once per game hour and per animal, <see cref="KillPenalty"/> for a kill, and the keeper's own regard
///     (<see cref="KeeperBiasOnKill"/>, his personal bias, <see cref="HamletReputation.AddBias"/>).
/// Owned (bought from the keeper, DomesticPen.Trade.cs): its owner's id (world-side save, with its pen). It stays a
/// beast of the pen (home, hay), the keeper never takes it on his walks, its owner leads it or sends it back
/// (<see cref="PlayerBeasts"/>), it is not counted in the hamlet's herd (births), and hurting it costs no regard.
/// Placed in the scene (Tools/Claudius/World/Domestic Protoceratops - Place Pen At La Grange). Saved with its
/// pen (DomesticPen.Save.cs): a beast killed stays dead, health / hunger / age / position come back on load,
/// and a young one is born now and then. Its pack gear (« PackGear ») is hidden while it is young. An owned beast has
/// baskets of its own (DomesticAnimal.Pack.cs: its owner loads and unloads them, saved with it), shown filled
/// (DomesticAnimal.PackLoad.cs). Its owner can ride it (DomesticAnimal.Ride.cs).
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(CreatureBrain))]
public partial class DomesticAnimal : MonoBehaviour
{
    public const float WoundPenalty = 8f;
    public const float KillPenalty = 25f;
    public const float KeeperBiasOnKill = 10f;

    static readonly List<DomesticAnimal> all = new List<DomesticAnimal>();

    /// <summary>Hamlet beasts in the scene (iterate by index).</summary>
    public static IReadOnlyList<DomesticAnimal> All => all;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { all.Clear(); }

    [Tooltip("Its pen (home point and wander radius). Without it: wanders around where it was placed.")]
    [SerializeField] DomesticPen pen;
    [Tooltip("Hamlet that owns it when it has no pen (zone id, e.g. « grange »).")]
    [SerializeField] string hamletZoneId = "grange";
    [Tooltip("Wander radius (m) when it has no pen.")]
    [SerializeField] float wanderRadius = 5f;

    const string PackGearName = "PackGear";
    const float GearCheckSeconds = 5f;

    CreatureBrain brain;
    CreatureLife life;
    float lastWoundMinute = float.MinValue;
    /// <summary>Its slot in the pen (DomesticPen.Save.cs); -1: none yet.</summary>
    int slot = -1;
    bool born;
    Vector3 placedScale = Vector3.one;
    /// <summary>Saved state waiting for the binding (applied at the end of Start).</summary>
    DomesticBeastState pendingState;
    Transform packGear;
    float nextGearCheck;
    /// <summary>Id of the character who bought it (null: the hamlet's).</summary>
    string owner;
    /// <summary>Loaded as led by its owner: <see cref="PlayerBeasts"/> takes the lead again.</summary>
    bool resumeOwnerLead;
    /// <summary>Its pen knows of its death (DomesticPen.Restock.cs: the keeper's note, kept dead in the save).</summary>
    bool deathNoted;
    /// <summary>Killed by the traveller (the cause the keeper tells).</summary>
    bool killedByPlayer;

    public CreatureBrain Brain => brain;
    public CreatureLife Life => life;
    public DomesticPen Pen => pen;
    public string HamletZoneId => pen != null ? pen.HamletZoneId : hamletZoneId;
    public bool IsLed => brain != null && brain.Leader != null;
    public int Slot => slot;
    /// <summary>Born during the game (a copy spawned by its pen), not placed in the scene.</summary>
    public bool IsBorn => born;
    /// <summary>Scale it was placed at (before growth): the adult scale given to <see cref="CreatureLife.Bind"/>.</summary>
    public Vector3 PlacedScale => placedScale;
    /// <summary>Id of its owner (<see cref="DomesticPen.OwnerIdOf"/>), null: the hamlet's beast.</summary>
    public string OwnerId => owner;
    public bool IsOwned => !string.IsNullOrEmpty(owner);
    public bool OwnedBy(string ownerId) => IsOwned && owner == ownerId;
    public bool KilledByPlayer => killedByPlayer;

    void Awake()
    {
        brain = GetComponent<CreatureBrain>();
        placedScale = transform.localScale;
        packGear = FindDeep(transform, PackGearName);
        // Before the ecosystem adopts the scene creatures (it skips any that already has a CreatureLife).
        life = GetComponent<CreatureLife>();
        if (life == null) life = gameObject.AddComponent<CreatureLife>();
        if (GetComponent<CreatureHuntTarget>() == null) gameObject.AddComponent<CreatureHuntTarget>();
    }

    void OnEnable()
    {
        all.Add(this);
        CreatureLife.HurtByHuman += OnHurt;
        CreatureLife.KilledByHuman += OnKilled;
    }

    void OnDisable()
    {
        all.Remove(this);
        CreatureLife.HurtByHuman -= OnHurt;
        CreatureLife.KilledByHuman -= OnKilled;
    }

    void Start()
    {
        if (life.IsBound) return;
        if (pen != null) pen.EnsureSlots();
        EcosystemConfig config = EcosystemConfig.Load();
        CreatureSpeciesId species = CreatureSpecies.Identify(name);
        EcosystemSpeciesProfile wild = config != null ? config.Profile(species) : null;
        if (wild == null)
        {
            Debug.LogWarning($"[Domestic] {name} : aucun profil d'écosystème pour {species}, bête inerte.");
            return;
        }
        EcosystemSpeciesProfile tame = wild.CloneAsDomestic();
        var record = new AnimalRecord
        {
            // Never an id of the ecosystem model (those are >= 0); stable in its pen (size variation).
            id = pen != null && slot >= 0 ? DomesticPen.RecordId(pen.Id, slot) : -1 - (GetInstanceID() & 0x3fffffff),
            species = species,
            territoryId = -1,
            ageDays = pendingState != null && pendingState.ageDays >= 0f ? pendingState.ageDays
                    : tame.maturityDays * 2f + 1f,       // a grown beast
            lifespanDays = 1e6f,                          // the hamlet keeps it: no old age here
            hunger = 0f,
            health = 1f,
            position = transform.position,
            hasPosition = true,
        };
        life.Bind(record, tame, null, placedScale.y);
        if (pen != null) brain.SetHome(pen.Centre, pen.WanderRadius);
        else brain.SetHome(transform.position, wanderRadius);
        if (pendingState != null) { ApplyNow(pendingState); pendingState = null; }
        UpdateGear();
    }

    void Update()
    {
        NoteDeath();
        UpdateRide();       // DomesticAnimal.Ride.cs: rider thrown off when hurt or in deep water, endurance
        SpillPackIfDead();  // DomesticAnimal.Pack.cs: dead, its baskets fall to the ground
        UpdatePackLoad();   // DomesticAnimal.PackLoad.cs: the baskets show what they hold
        if (packGear == null || Time.time < nextGearCheck) return;
        nextGearCheck = Time.time + GearCheckSeconds;
        UpdateGear();
    }

    /// <summary>Dead: its pen is told once (cause, keeper's note), even when the carcass goes in the same frame.</summary>
    void NoteDeath()
    {
        if (deathNoted || life == null || !life.IsDead) return;
        deathNoted = true;
        if (pen != null) pen.NoteDeath(this);
    }

    void OnDestroy() { NoteDeath(); }

    /// <summary>No saddle nor baskets on a young one.</summary>
    void UpdateGear()
    {
        if (packGear == null) return;
        bool show = life == null || !life.IsBound || !life.IsJuvenile;
        if (packGear.gameObject.activeSelf != show) packGear.gameObject.SetActive(show);
    }

    // ───────────────────────── Save (DomesticPen.Save.cs) ─────────────────────────

    internal void SetSlot(int index) { slot = index; }

    /// <summary>Sold (DomesticPen.TryBuyBeast) or loaded: <paramref name="ownerId"/>, null for the hamlet.</summary>
    internal void SetOwner(string ownerId) { owner = string.IsNullOrEmpty(ownerId) ? null : ownerId; }

    /// <summary>True once if it was saved while its owner led it (the lead is taken again).</summary>
    internal bool TakeResumeOwnerLead()
    {
        bool r = resumeOwnerLead && IsOwned;
        resumeOwnerLead = false;
        return r;
    }

    /// <summary>A copy spawned by its pen: slot, and the adult scale of the beast it copies (not its grown size).</summary>
    internal void InitBorn(int index, Vector3 scale)
    {
        slot = index;
        born = true;
        placedScale = scale;
        transform.localScale = scale;
        if (packGear != null) packGear.gameObject.SetActive(false);
    }

    internal DomesticBeastState CaptureState(int index, bool isBorn)
    {
        var s = new DomesticBeastState
        {
            slot = index, born = isBorn,
            position = transform.position, yaw = transform.eulerAngles.y,
            owner = owner ?? "", ownerLed = IsOwned && IsLed,   // the keeper never leads an owned beast
            pack = CapturePack(),
        };
        if (life != null && life.IsBound)
        {
            s.health = life.Record.health;
            s.hunger = life.Record.hunger;
            s.ageDays = life.Record.ageDays;
        }
        else if (pendingState != null)
        {
            s.health = pendingState.health;
            s.hunger = pendingState.hunger;
            s.ageDays = pendingState.ageDays;
        }
        return s;
    }

    /// <summary>Saved state (a living beast): now if bound, else at the end of Start.</summary>
    internal void ApplyState(DomesticBeastState s)
    {
        if (s == null) return;
        SetOwner(s.owner);   // older saves: none
        resumeOwnerLead = IsOwned && s.ownerLed;
        ApplyPack(s.pack);   // older saves: empty baskets
        if (life == null || !life.IsBound) { pendingState = s; Place(s); return; }
        ApplyNow(s);
    }

    void ApplyNow(DomesticBeastState s)
    {
        EndRide("chargement");   // DomesticAnimal.Ride.cs: a load puts the rider on the ground beside it
        if (brain != null) brain.FollowLeader(null);
        AnimalRecord r = life.Record;
        r.health = Mathf.Clamp(s.health, 0.05f, 1f);   // alive: never 0 (that would be a death)
        r.hunger = s.hunger;
        if (s.ageDays >= 0f) r.ageDays = s.ageDays;
        Place(s);
        UpdateGear();
    }

    void Place(DomesticBeastState s)
    {
        transform.SetPositionAndRotation(s.position, Quaternion.Euler(0f, s.yaw, 0f));
        var locomotion = GetComponent<CreatureLocomotion>();
        if (locomotion != null && locomotion.isActiveAndEnabled)
        {
            locomotion.Stop();
            locomotion.SnapToGround();
        }
    }

    static Transform FindDeep(Transform root, string childName)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == childName) return t;
        return null;
    }

    /// <summary>Puts it in <paramref name="newPen"/> (editor placer, or a hamlet that takes it in).</summary>
    public void AssignPen(DomesticPen newPen)
    {
        pen = newPen;
        if (pen != null && brain != null && life != null && life.IsBound) brain.SetHome(pen.Centre, pen.WanderRadius);
    }

    // ───────────────────────── Reputation ─────────────────────────

    void OnHurt(CreatureLife victim, DamageInfo hit)
    {
        if (victim != life || hit.source != DamageSourceKind.Player) return;
        if (IsOwned) return;   // the traveller's own beast: the hamlet does not mind (one player today: its owner)
        float now = NowMinutes;
        if (now - lastWoundMinute < 60f) return;
        lastWoundMinute = now;
        string zone = HamletZoneId;
        HamletReputation.Add(zone, -WoundPenalty, ReputationReason.Livestock,
            $"le voyageur a blessé une bête de bât de « {HamletLabel.Of(zone)} »", KeeperName());
    }

    void OnKilled(CreatureLife victim, DamageInfo hit)
    {
        if (victim != life || hit.source != DamageSourceKind.Player) return;
        killedByPlayer = true;
        if (IsOwned) { if (brain != null) brain.FollowLeader(null); return; }   // its own beast: no regard lost
        string zone = HamletZoneId;
        string keeper = KeeperName();
        HamletReputation.Add(zone, -KillPenalty, ReputationReason.Livestock,
            $"le voyageur a abattu une bête de bât de « {HamletLabel.Of(zone)} »", keeper);
        if (!string.IsNullOrEmpty(keeper)) HamletReputation.AddBias(keeper, -KeeperBiasOnKill);
        if (brain != null) brain.FollowLeader(null);
    }

    string KeeperName()
    {
        NPCRoutine keeper = pen != null ? pen.Keeper : null;
        return keeper != null ? keeper.NpcName : null;
    }

    static float NowMinutes => GameClock.Instance != null ? GameClock.Instance.TotalMinutes : Time.time / 60f;
}
