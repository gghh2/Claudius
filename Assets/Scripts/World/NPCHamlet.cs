using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A group of NPC homes around one settlement, with its campfire and lanterns.
/// Lighting is driven by the characters side: at dusk the hamlet goes dark
/// (<see cref="BeginEvening"/>, HamletNightLighting), then a villager back home lights
/// the fire and the lanterns one by one (<see cref="TryClaimLightJob"/> / <see cref="TryLight"/>,
/// NPCRoutine.Lighting.cs). In the morning a villager up puts the lanterns out one by one
/// (<see cref="TryClaimDouseJob"/> / <see cref="TryDouse"/>); the last one out, the hamlet goes back to
/// daylight (<see cref="TryEndNight"/>); HamletNightLighting does it one hour after sunrise at the latest.
/// Until something calls SetLit, the Campfire / NightLight children
/// keep their own daylight behaviour. Placed by Tools/Claudius/World/Place NPC Homes.
/// World state only (host side in multiplayer), not saved: re-derived from the hour and the villagers.
/// </summary>
[DisallowMultipleComponent]
public class NPCHamlet : MonoBehaviour
{
    static readonly List<NPCHamlet> all = new List<NPCHamlet>();
    public static IReadOnlyList<NPCHamlet> All => all;

    [SerializeField] string zoneId;
    [SerializeField] Transform gatheringPoint;      // around the campfire, where NPCs meet in the evening
    [SerializeField] Campfire campfire;
    [SerializeField] List<NightLight> lanterns = new List<NightLight>();
    [SerializeField] List<NPCHome> homes = new List<NPCHome>();
    [Tooltip("Zone ids of the hamlets merged into this one (Tools/Claudius/World/Hameaux/Village - fusionner) : " +
             "an older save keyed by them is migrated to this hamlet on load (HamletMerges).")]
    [SerializeField] List<string> mergedZoneIds = new List<string>();

    public string ZoneId => zoneId;
    /// <summary>Keys of the hamlets this one absorbed (village_fusion), for the save migration (<see cref="HamletMerges"/>).</summary>
    public IReadOnlyList<string> MergedZoneIds => mergedZoneIds;
    public Vector3 GatheringPoint => gatheringPoint != null ? gatheringPoint.position : transform.position;
    public Campfire Campfire => campfire;
    public IReadOnlyList<NightLight> Lanterns => lanterns;
    public IReadOnlyList<NPCHome> Homes => homes;

    /// <summary>
    /// null = automatic (daylight); false = evening, the fire not lit (yet); true = the fire lit
    /// (or, in a hamlet without a fire, its first lantern). Lanterns are lit one by one (<see cref="NightLight.ForceLit"/>).
    /// </summary>
    public bool? Lit { get; private set; }

    void OnEnable() { if (!all.Contains(this)) all.Add(this); }
    void OnDisable() { all.Remove(this); }

    /// <summary>
    /// Lights or puts out the hamlet's campfire and all its lanterns (true / false), or
    /// gives them back to the daylight cycle (null). Drops the lighting claims.
    /// </summary>
    public void SetLit(bool? lit)
    {
        Lit = lit;
        if (campfire != null) campfire.ForceLit = lit;
        foreach (NightLight l in lanterns) if (l != null) l.ForceLit = lit;
        lightClaims.Clear();
    }

    public static NPCHamlet Nearest(Vector3 p)
    {
        NPCHamlet best = null; float bd = float.MaxValue;
        foreach (NPCHamlet h in all) { float d = (h.transform.position - p).sqrMagnitude; if (d < bd) { bd = d; best = h; } }
        return best;
    }

    /// <summary>Editor placer only.</summary>
    public void Setup(string zone, Transform gathering, Campfire fire, List<NightLight> lamps, List<NPCHome> houses)
    {
        zoneId = zone; gatheringPoint = gathering; campfire = fire; lanterns = lamps; homes = houses;
    }

    /// <summary>Editor placers only (village_fusion): the keys of the hamlets merged into this one.</summary>
    public void SetMergedZoneIds(IEnumerable<string> ids)
    {
        mergedZoneIds = new List<string>();
        if (ids == null) return;
        foreach (string id in ids)
            if (!string.IsNullOrEmpty(id) && id != zoneId && !mergedZoneIds.Contains(id)) mergedZoneIds.Add(id);
    }

    // ───────────────────────── Evening lighting by hand ─────────────────────────
    // Requests of the world (one validated method each, like HamletStores.Add / TryTake): a villager
    // claims the fire or a lantern (one villager per light), walks there, then lights it.

    /// <summary>Job index of the campfire (lanterns: their index in <see cref="Lanterns"/>).</summary>
    public const int FireJob = -1;
    /// <summary>A claim not honoured within this many real seconds is free again (the villager was held up).</summary>
    const float ClaimSeconds = 90f;

    struct Claim { public GameObject Who; public float Until; }
    readonly Dictionary<int, Claim> lightClaims = new Dictionary<int, Claim>();

    /// <summary>Dusk: dark until the villagers light it (fire out, lanterns off). No-op once the evening has begun.</summary>
    public void BeginEvening() { if (!Lit.HasValue) SetLit(false); }

    /// <summary>Back from a time skip or a load with villagers at home: fire and lanterns lit at once.</summary>
    public void LightAllNow() => SetLit(true);

    bool JobExists(int job)
    {
        if (job == FireJob) return campfire != null && HamletStores.FireCanBurn(this);
        return job >= 0 && job < lanterns.Count && lanterns[job] != null;
    }

    bool JobDone(int job) => job == FireJob ? Lit == true : lanterns[job].ForceLit == true;

    bool ClaimedByOther(int job, GameObject who)
    {
        if (!lightClaims.TryGetValue(job, out Claim c)) return false;
        if (c.Who == null || !c.Who.activeInHierarchy || Time.time > c.Until) { lightClaims.Remove(job); return false; }
        return c.Who != who;
    }

    bool Open(int job, GameObject who, ICollection<int> skip)
        => JobExists(job) && !JobDone(job) && (skip == null || !skip.Contains(job)) && !ClaimedByOther(job, who);

    /// <summary>A light still to do that nobody has claimed (<paramref name="skip"/>: jobs the asker could not reach).</summary>
    public bool HasOpenLightJob(GameObject who, ICollection<int> skip)
    {
        if (Lit == null) return true; // evening not begun: everything to do
        if (Open(FireJob, who, skip)) return true;
        for (int i = 0; i < lanterns.Count; i++) if (Open(i, who, skip)) return true;
        return false;
    }

    /// <summary>
    /// Request: the next light for <paramref name="who"/> (its previous claim dropped): the fire first, then
    /// the nearest lantern nobody has claimed. Begins the evening (dark) if it has not begun. False: nothing left.
    /// </summary>
    public bool TryClaimLightJob(GameObject who, Vector3 from, ICollection<int> skip, out int job)
    {
        job = int.MinValue;
        if (who == null) return false;
        ReleaseLightClaims(who);
        BeginEvening();
        if (Open(FireJob, who, skip)) job = FireJob;
        else
        {
            float best = float.MaxValue;
            for (int i = 0; i < lanterns.Count; i++)
            {
                if (!Open(i, who, skip)) continue;
                float d = (lanterns[i].transform.position - from).sqrMagnitude;
                if (d < best) { best = d; job = i; }
            }
        }
        if (job == int.MinValue) return false;
        lightClaims[job] = new Claim { Who = who, Until = Time.time + ClaimSeconds };
        return true;
    }

    /// <summary>Request: <paramref name="who"/> lights the job it claimed. False if the claim is not its own or the light is already on.</summary>
    public bool TryLight(GameObject who, int job)
    {
        if (who == null || !JobExists(job) || JobDone(job)) { lightClaims.Remove(job); return false; }
        if (!lightClaims.TryGetValue(job, out Claim c) || c.Who != who) return false;
        lightClaims.Remove(job);
        if (job == FireJob)
        {
            Lit = true;
            campfire.ForceLit = true; // HamletStoresKeeper keeps it so while there is firewood
        }
        else
        {
            lanterns[job].ForceLit = true;
            if (campfire == null) Lit = true;
        }
        return true;
    }

    /// <summary>Drops every claim of <paramref name="who"/> (interrupted, gave up).</summary>
    public void ReleaseLightClaims(GameObject who)
    {
        if (lightClaims.Count == 0) return;
        var mine = new List<int>();
        foreach (var kv in lightClaims) if (kv.Value.Who == who || kv.Value.Who == null) mine.Add(kv.Key);
        foreach (int j in mine) lightClaims.Remove(j);
    }

    /// <summary>World position of the light of <paramref name="job"/> (the fire, a lantern).</summary>
    public Vector3 LightPosition(int job)
    {
        if (job == FireJob) return campfire != null ? campfire.transform.position : GatheringPoint;
        return job >= 0 && job < lanterns.Count && lanterns[job] != null ? lanterns[job].transform.position : GatheringPoint;
    }

    /// <summary>Lantern facing (its forward), to stand in front of it; zero for the fire.</summary>
    public Vector3 LightForward(int job)
    {
        if (job == FireJob || job < 0 || job >= lanterns.Count || lanterns[job] == null) return Vector3.zero;
        return lanterns[job].transform.forward;
    }

    // ───────────────────────── Morning: the lanterns put out by hand ─────────────────────────
    // Same claims as the evening (one villager per lantern). The fire is not put out: back to daylight
    // it smoulders by day (Campfire), as before.

    /// <summary>A lantern of the hamlet still lit from the night.</summary>
    public bool AnyLanternLit
    {
        get
        {
            foreach (NightLight l in lanterns) if (l != null && l.ForceLit == true) return true;
            return false;
        }
    }

    bool DouseOpen(int job, GameObject who, ICollection<int> skip)
        => job >= 0 && job < lanterns.Count && lanterns[job] != null && lanterns[job].ForceLit == true
           && (skip == null || !skip.Contains(job)) && !ClaimedByOther(job, who);

    /// <summary>Morning: a lantern still lit that nobody has claimed (<paramref name="skip"/>: those the asker could not reach).</summary>
    public bool HasOpenDouseJob(GameObject who, ICollection<int> skip)
    {
        if (!Lit.HasValue) return false;
        for (int i = 0; i < lanterns.Count; i++) if (DouseOpen(i, who, skip)) return true;
        return false;
    }

    /// <summary>
    /// Request: the next lantern to put out for <paramref name="who"/> (its previous claim dropped): the nearest lit
    /// one nobody has claimed. False: nothing left (or the hamlet is back to daylight already).
    /// </summary>
    public bool TryClaimDouseJob(GameObject who, Vector3 from, ICollection<int> skip, out int job)
    {
        job = int.MinValue;
        if (who == null || !Lit.HasValue) return false;
        ReleaseLightClaims(who);
        float best = float.MaxValue;
        for (int i = 0; i < lanterns.Count; i++)
        {
            if (!DouseOpen(i, who, skip)) continue;
            float d = (lanterns[i].transform.position - from).sqrMagnitude;
            if (d < best) { best = d; job = i; }
        }
        if (job == int.MinValue) return false;
        lightClaims[job] = new Claim { Who = who, Until = Time.time + ClaimSeconds };
        return true;
    }

    /// <summary>
    /// Request: <paramref name="who"/> puts out the lantern it claimed. The last one out, the hamlet goes back to
    /// daylight (<see cref="TryEndNight"/>). False if the claim is not its own or the lantern is already out.
    /// </summary>
    public bool TryDouse(GameObject who, int job)
    {
        if (who == null || !Lit.HasValue || job < 0 || job >= lanterns.Count || lanterns[job] == null || lanterns[job].ForceLit != true)
        {
            if (lightClaims.TryGetValue(job, out Claim mine) && mine.Who == who) lightClaims.Remove(job);
            return false;
        }
        if (!lightClaims.TryGetValue(job, out Claim c) || c.Who != who) return false;
        lightClaims.Remove(job);
        lanterns[job].ForceLit = false;
        TryEndNight();
        return true;
    }

    /// <summary>
    /// Morning request: no lantern left lit, the hamlet goes back to daylight (fire to its day smoulder, lanterns to
    /// the daylight cycle). True if it is (or already was) back to daylight; false while a lantern is still lit.
    /// </summary>
    public bool TryEndNight()
    {
        if (!Lit.HasValue) return true;
        if (AnyLanternLit) return false;
        SetLit(null);
        return true;
    }
}
