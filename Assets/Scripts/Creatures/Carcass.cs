using System.Collections.Generic;
using UnityEngine;

/// <summary>What the player gets from butchering a carcass: item ids and quantities.</summary>
public class ButcherYield
{
    public readonly List<KeyValuePair<string, int>> items = new List<KeyValuePair<string, int>>();

    public bool IsEmpty { get { return items.Count == 0; } }

    public void Add(string id, int quantity)
    {
        if (!string.IsNullOrEmpty(id) && quantity > 0) items.Add(new KeyValuePair<string, int>(id, quantity));
    }
}

/// <summary>
/// Remains of a dead animal (added by <see cref="CreatureLife.Die"/> on the
/// same object). Meat eaten by its killer, its pack mates and scavengers
/// (<see cref="CreatureBrain"/>, state Eat); once empty or rotten (after
/// <c>carcassDays</c> of ecosystem time) it sinks into the ground and is
/// destroyed. Far from the player it is simply removed.
/// The player can butcher it once (<see cref="Butcher"/>, SPEC_survie §1.4): raw meat in
/// proportion to what is left, plus a trophy if a human killed it. Afterwards:
///   - small game (<see cref="SmallGameMaxPortions"/>, the rabbit) shrinks away at once, nothing is left;
///   - big game becomes skinned remains: darker, a little smaller, with scraps for the scavengers,
///     gone after <see cref="RemainsHours"/> of game time (or as soon as the player is far).
/// Carcasses are not saved (a loaded game starts without any).
/// </summary>
public class Carcass : MonoBehaviour
{
    static readonly List<Carcass> active = new List<Carcass>();

    public static IReadOnlyList<Carcass> Active => active;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { active.Clear(); }

    const float SinkSeconds = 4f;

    /// <summary>A species giving at most this many portions is small game: butchered, nothing is left.</summary>
    public const int SmallGameMaxPortions = 2;
    /// <summary>Small game: seconds to shrink away after butchering.</summary>
    const float VanishSeconds = 1.2f;
    /// <summary>Big game: the skinned remains last this long (game hours) at most.</summary>
    public const float RemainsHours = 6f;
    /// <summary>Big game: share of the meat left on the remains for the scavengers.</summary>
    const float ScrapsShare = 0.25f;
    /// <summary>Big game: the remains turn to this tint (skinned flesh) and shrink to this scale, over a second.</summary>
    static readonly Color RemainsTint = new Color(0.45f, 0.3f, 0.28f, 1f);
    const float RemainsScale = 0.85f;
    const float RemainsTurnSeconds = 1f;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

    public CreatureSpeciesId Species { get; private set; }
    public float Meat { get; private set; }
    public CreatureSpeciesId KillerSpecies { get; private set; }
    public int KillerTerritoryId { get; private set; } = -1;
    public Vector3 Position => transform.position;
    /// <summary>Killed by the player or an NPC hunter (weapon), not by a predator or old age.</summary>
    public bool KilledByHuman { get; private set; }
    public bool Butchered { get; private set; }
    /// <summary>Meat of a whole adult of the species (butchering yield reference).</summary>
    public float FullMeat { get; private set; }

    /// <summary>
    /// A network client's copy of a host carcass (lot mp_requetes_2): it only offers « Dépecer » (the butchering runs on
    /// the host, <see cref="CarcassInteraction"/>) and shows the skinned remains; no ageing, sinking nor eating here.
    /// </summary>
    public bool NetCopy { get; private set; }
    /// <summary>Network id of the creature it lies on (<see cref="NetPuppets"/>), for a copy.</summary>
    public ushort NetId { get; private set; }

    float daysLeft;
    float sinkTimer = -1f;
    float sinkDepth;
    float vanishTimer = -1f;   // small game shrinking away after butchering
    float remainsTimer = -1f;  // big game turning into skinned remains
    Vector3 startScale;

    public void Init(CreatureSpeciesId species, float meat, float days, CreatureSpeciesId killer, int killerTerritoryId)
    {
        Species = species;
        Meat = meat;
        FullMeat = Mathf.Max(0.01f, meat);
        daysLeft = days;
        KillerSpecies = killer;
        KillerTerritoryId = killerTerritoryId;
        sinkDepth = 2f * CreatureRig.BodyScale(transform) + 1f;
    }

    /// <summary>Set by <see cref="CreatureLife.Die"/> right after <see cref="Init"/>.</summary>
    public void SetOrigin(float fullMeat, bool killedByHuman)
    {
        FullMeat = Mathf.Max(0.01f, fullMeat);
        KilledByHuman = killedByHuman;
    }

    /// <summary>Worth butchering: not done yet, a species with a yield, meat left.</summary>
    public bool CanButcher => !Butchered && sinkTimer < 0f && vanishTimer < 0f && Meat > 0.05f * FullMeat && WeaponCatalog.YieldOf(Species) != null;

    /// <summary>
    /// Butchers the carcass (once): raw meat portions in proportion to the meat left (a young
    /// or half-eaten animal gives less, at least 1), the trophy if a human killed it. Small game
    /// then vanishes; big game becomes skinned remains with a few scraps for the scavengers.
    /// </summary>
    public ButcherYield Butcher()
    {
        var y = new ButcherYield();
        HuntYield table = WeaponCatalog.YieldOf(Species);
        if (!CanButcher || table == null) return y;
        Butchered = true;
        int portions = Mathf.Clamp(Mathf.RoundToInt(table.portions * Meat / FullMeat), 1, table.portions);
        y.Add(table.RawMeatId, portions);
        if (KilledByHuman) y.Add(table.trophyId, 1);

        startScale = transform.localScale;
        if (table.portions <= SmallGameMaxPortions)
        {
            Meat = 0f;
            active.Remove(this);   // nothing left for the scavengers
            vanishTimer = 0f;
        }
        else
        {
            Meat *= ScrapsShare;
            daysLeft = Mathf.Min(daysLeft, RemainsHours / 24f);
            remainsTimer = 0f;
        }
        return y;
    }

    /// <summary>Client: a butcherable copy on the puppet <paramref name="go"/> of a host carcass.</summary>
    internal static Carcass AddNetCopy(GameObject go, CreatureSpeciesId species, ushort netId)
    {
        Carcass c = go.GetComponent<Carcass>();
        if (c == null) c = go.AddComponent<Carcass>();
        c.NetCopy = true;
        c.NetId = netId;
        c.Species = species;
        c.Meat = c.FullMeat = 1f;
        c.daysLeft = float.MaxValue;
        return c;
    }

    /// <summary>Client copy: butchered on the host (by anyone): no longer offered; big game turns to remains.</summary>
    internal void NetMarkButchered()
    {
        if (!NetCopy || Butchered) return;
        Butchered = true;
        HuntYield table = WeaponCatalog.YieldOf(Species);
        startScale = transform.localScale;
        if (table != null && table.portions > SmallGameMaxPortions) remainsTimer = 0f;   // small game: the host removes the body
    }

    void OnEnable() { if (vanishTimer < 0f) active.Add(this); }

    void OnDisable() { active.Remove(this); }

    /// <summary>Takes up to <paramref name="amount"/> of meat; returns what was really taken.</summary>
    public float TakeMeat(float amount)
    {
        float taken = Mathf.Min(Meat, Mathf.Max(0f, amount));
        Meat -= taken;
        return taken;
    }

    /// <summary>
    /// Time skip: every carcass ages by <paramref name="days"/> at once; the rotten or
    /// eaten ones disappear (no sinking animation, the jump is hidden by a fade).
    /// </summary>
    public static void AgeAll(float days)
    {
        if (days <= 0f) return;
        for (int i = active.Count - 1; i >= 0; i--)
        {
            Carcass c = active[i];
            if (c == null || c.NetCopy) continue;   // a client's copy: the host's body ages, its puppet follows
            c.daysLeft -= days;
            if (c.sinkTimer >= 0f || c.daysLeft <= 0f || c.Meat <= 0.01f)
            {
                active.RemoveAt(i);
                Destroy(c.gameObject);
            }
        }
    }

    void Update()
    {
        if (NetCopy)
        {
            if (remainsTimer >= 0f && remainsTimer < RemainsTurnSeconds) TurnToRemains();
            return;
        }
        if (vanishTimer >= 0f)
        {
            vanishTimer += Time.deltaTime;
            float k = Mathf.Clamp01(vanishTimer / VanishSeconds);
            transform.localScale = startScale * (1f - k * k);
            if (k >= 1f) Destroy(gameObject);
            return;
        }

        if (sinkTimer >= 0f)
        {
            sinkTimer += Time.deltaTime;
            transform.position += Vector3.down * (sinkDepth / SinkSeconds) * Time.deltaTime;
            if (sinkTimer >= SinkSeconds) Destroy(gameObject);
            return;
        }

        if (remainsTimer >= 0f && remainsTimer < RemainsTurnSeconds) TurnToRemains();

        daysLeft -= EcosystemManager.DeltaDays;
        if (Meat <= 0.01f || daysLeft <= 0f || EcosystemManager.IsFarFromPlayer(transform.position))
        {
            if (EcosystemManager.IsFarFromPlayer(transform.position)) { Destroy(gameObject); return; }
            active.Remove(this);
            sinkTimer = 0f;
        }
    }

    /// <summary>Big game after butchering: the body darkens to skinned flesh and shrinks a little.</summary>
    void TurnToRemains()
    {
        remainsTimer += Time.deltaTime;
        float k = Mathf.Clamp01(remainsTimer / RemainsTurnSeconds);
        transform.localScale = startScale * Mathf.Lerp(1f, RemainsScale, k);
        Color tint = Color.Lerp(Color.white, RemainsTint, k);
        var block = new MaterialPropertyBlock();
        foreach (Renderer r in GetComponentsInChildren<Renderer>())
        {
            Material m = r.sharedMaterial;
            if (m == null || !m.HasProperty(BaseColorId)) continue;
            Color own = m.GetColor(BaseColorId);   // the material's own tint (fur shells, eyes) is kept, darkened
            r.GetPropertyBlock(block);
            block.SetColor(BaseColorId, new Color(own.r * tint.r, own.g * tint.g, own.b * tint.b, own.a));
            r.SetPropertyBlock(block);
        }
    }
}
