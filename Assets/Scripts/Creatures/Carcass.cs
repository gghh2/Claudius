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
/// proportion to what is left, plus a trophy if a human killed it; the remains stay for
/// the scavengers.
/// </summary>
public class Carcass : MonoBehaviour
{
    static readonly List<Carcass> active = new List<Carcass>();

    public static IReadOnlyList<Carcass> Active => active;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { active.Clear(); }

    const float SinkSeconds = 4f;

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

    float daysLeft;
    float sinkTimer = -1f;
    float sinkDepth;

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
    public bool CanButcher => !Butchered && sinkTimer < 0f && Meat > 0.05f * FullMeat && WeaponCatalog.YieldOf(Species) != null;

    /// <summary>
    /// Butchers the carcass (once): raw meat portions in proportion to the meat left (a young
    /// or half-eaten animal gives less, at least 1), the trophy if a human killed it. The
    /// carcass keeps its meat for the scavengers.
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
        return y;
    }

    void OnEnable() { active.Add(this); }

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
            if (c == null) continue;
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
        if (sinkTimer >= 0f)
        {
            sinkTimer += Time.deltaTime;
            transform.position += Vector3.down * (sinkDepth / SinkSeconds) * Time.deltaTime;
            if (sinkTimer >= SinkSeconds) Destroy(gameObject);
            return;
        }

        daysLeft -= EcosystemManager.DeltaDays;
        if (Meat <= 0.01f || daysLeft <= 0f || EcosystemManager.IsFarFromPlayer(transform.position))
        {
            if (EcosystemManager.IsFarFromPlayer(transform.position)) { Destroy(gameObject); return; }
            active.Remove(this);
            sinkTimer = 0f;
        }
    }
}
