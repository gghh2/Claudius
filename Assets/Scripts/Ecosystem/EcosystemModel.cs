using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Why an animal died.</summary>
// Serialized by index: append only. Hunted = killed by a human weapon (SPEC_survie §1.4).
public enum EcosystemDeathCause { OldAge, Starvation, Predation, Hunted }

/// <summary>One animal of the ecosystem, live (animated instance) or abstract.</summary>
[Serializable]
public class AnimalRecord
{
    public int id;
    public CreatureSpeciesId species;
    public int territoryId;
    public float ageDays;
    public float lifespanDays;
    [Tooltip("0 = full, 1 = starving.")]
    public float hunger;
    [Tooltip("1 = healthy. Starvation and bites lower it; 0 = dead.")]
    public float health = 1f;
    public Vector3 position;
    public bool hasPosition;

    /// <summary>Live instance (near the player), null when abstract.</summary>
    [NonSerialized] public CreatureLife live;
    [NonSerialized] public bool dead;

    public bool IsLive => live != null;
}

/// <summary>Odds of a hunt by NPCs on one species (NPC side: NPCHuntConfig).</summary>
public struct HumanHuntOdds
{
    /// <summary>Chance a hunt of <see cref="referenceHours"/> kills anything.</summary>
    public float success;
    /// <summary>Fewer hunters than this: no chance.</summary>
    public int minParty;
    /// <summary>Animals killed on a success (inclusive).</summary>
    public Vector2Int catches;
    public float referenceHours;
}

/// <summary>Outcome of <see cref="EcosystemModel.ResolveHumanHunt"/>.</summary>
public struct HumanHuntResult
{
    public CreatureSpeciesId species;
    public int kills;
    /// <summary>Sum of the kills' meat factors (1 per adult, less for a young one).</summary>
    public float adultEquivalents;
}

/// <summary>Home of a herd, pack or solitary animal: the animals roam and breed around it.</summary>
[Serializable]
public class EcosystemTerritory
{
    public int id;
    public CreatureSpeciesId species;
    public Vector3 center;
    public float radius;
    public bool hasWater;
    public Vector3 waterPoint;

    [NonSerialized] public readonly List<AnimalRecord> members = new List<AnimalRecord>();
}

/// <summary>
/// Abstract population model of the ecosystem: ages, hunger, starvation,
/// births (logistic, capped by the territory capacity), Holling type II
/// predation between territories, dispersal and recolonisation. No Unity scene
/// dependency (testable in edit mode). Live animals are skipped for vitals
/// and predation (their <see cref="CreatureLife"/> and brain do it) but still
/// breed and count.
/// </summary>
public class EcosystemModel
{
    public readonly List<EcosystemTerritory> Territories = new List<EcosystemTerritory>();
    public readonly List<AnimalRecord> Animals = new List<AnimalRecord>();
    public float Day;

    /// <summary>An animal died (abstract or live). Killer = Unknown unless predation.</summary>
    public event Action<AnimalRecord, EcosystemDeathCause, CreatureSpeciesId> Died;
    /// <summary>An animal was born (or arrived as a migrant) in a territory.</summary>
    public event Action<AnimalRecord, EcosystemTerritory> Born;

    /// <summary>Can migrants arrive in this territory now? (the manager refuses territories near the player.)</summary>
    public Func<EcosystemTerritory, bool> CanRecolonize;

    readonly EcosystemConfig config;
    readonly System.Random rng;
    readonly Dictionary<int, EcosystemTerritory> territoryById = new Dictionary<int, EcosystemTerritory>();
    readonly Dictionary<CreatureSpeciesId, float> extinctSince = new Dictionary<CreatureSpeciesId, float>();
    readonly Dictionary<CreatureSpeciesId, int> counts = new Dictionary<CreatureSpeciesId, int>();
    readonly List<AnimalRecord> scratch = new List<AnimalRecord>();
    int nextId = 1;

    public EcosystemConfig Config => config;
    public int NextId => nextId;

    public EcosystemModel(EcosystemConfig config, int seed)
    {
        this.config = config;
        rng = new System.Random(seed);
    }

    // ===== Building =====

    public EcosystemTerritory AddTerritory(CreatureSpeciesId species, Vector3 center, float radius, int forcedId = 0)
    {
        var t = new EcosystemTerritory { id = forcedId > 0 ? forcedId : nextId++, species = species, center = center, radius = radius };
        if (t.id >= nextId) nextId = t.id + 1;
        Territories.Add(t);
        territoryById[t.id] = t;
        return t;
    }

    public EcosystemTerritory Territory(int id)
    {
        EcosystemTerritory t;
        return territoryById.TryGetValue(id, out t) ? t : null;
    }

    /// <summary>Adds an animal of a random adult age (startup population).</summary>
    public AnimalRecord AddAdult(EcosystemTerritory territory)
    {
        EcosystemSpeciesProfile p = config.Profile(territory.species);
        float lifespan = RollLifespan(p);
        float age = Mathf.Lerp(p.maturityDays, lifespan * 0.7f, (float)rng.NextDouble());
        return AddAnimal(territory, age, lifespan, Range(0.05f, 0.35f));
    }

    public AnimalRecord AddAnimal(EcosystemTerritory territory, float ageDays, float lifespanDays, float hunger)
    {
        var a = new AnimalRecord
        {
            id = nextId++, species = territory.species, territoryId = territory.id,
            ageDays = ageDays, lifespanDays = lifespanDays, hunger = hunger, health = 1f
        };
        Register(a);
        return a;
    }

    /// <summary>Re-adds a saved animal (keeps its id).</summary>
    public void Restore(AnimalRecord a)
    {
        if (Territory(a.territoryId) == null) return;
        if (a.id >= nextId) nextId = a.id + 1;
        Register(a);
    }

    void Register(AnimalRecord a)
    {
        Animals.Add(a);
        Territory(a.territoryId).members.Add(a);
    }

    public void SetState(float day, int next)
    {
        Day = day;
        nextId = Mathf.Max(nextId, next);
    }

    // ===== Queries =====

    public int Count(CreatureSpeciesId species)
    {
        int n;
        return counts.TryGetValue(species, out n) ? n : 0;
    }

    public void RecountAll()
    {
        counts.Clear();
        for (int i = 0; i < Animals.Count; i++)
        {
            int n;
            counts.TryGetValue(Animals[i].species, out n);
            counts[Animals[i].species] = n + 1;
        }
    }

    public bool IsJuvenile(AnimalRecord a) => a.ageDays < config.Profile(a.species).maturityDays;

    public bool IsOld(AnimalRecord a) => a.ageDays > a.lifespanDays * config.Profile(a.species).oldAgeFraction;

    /// <summary>Can <paramref name="predator"/> take <paramref name="prey"/> (diet + adult vulnerability)?</summary>
    public bool CanEat(EcosystemSpeciesProfile predator, AnimalRecord prey)
    {
        EcosystemSpeciesProfile preyProfile = config.Profile(prey.species);
        if (preyProfile == null || preyProfile.invulnerable) return false;
        EcosystemDietEntry e = predator.DietEntry(prey.species);
        if (e == null || e.weight <= 0f) return false;
        return e.adultsVulnerable || IsJuvenile(prey) || IsOld(prey) || prey.health < 0.5f;
    }

    /// <summary>Food availability (plants) of a territory, 1 = plenty, 0 = overgrazed.</summary>
    public float FoodAvailability(EcosystemTerritory t)
    {
        EcosystemSpeciesProfile p = config.Profile(t.species);
        return Mathf.Clamp01(1.5f - t.members.Count / (float)p.capacityPerTerritory);
    }

    // ===== Simulation =====

    /// <summary>Advances the model by <paramref name="dtDays"/> game days.</summary>
    public void Step(float dtDays)
    {
        if (dtDays <= 0f) return;
        // Large steps (fast-forward) are split so that the rates stay accurate.
        const float MaxStep = 0.02f;
        while (dtDays > 0f)
        {
            float dt = Mathf.Min(dtDays, MaxStep);
            dtDays -= dt;
            Day += dt;
            StepVitals(dt);
            StepPredation(dt);
            StepBirths(dt);
            StepDispersal(dt);
            RemoveDead();
            RecountAll();
            StepRecolonization();
        }
    }

    void StepVitals(float dt)
    {
        for (int i = 0; i < Animals.Count; i++)
        {
            AnimalRecord a = Animals[i];
            if (a.dead || a.IsLive) continue;
            EcosystemSpeciesProfile p = config.Profile(a.species);
            EcosystemTerritory t = Territory(a.territoryId);
            a.ageDays += dt;
            ApplyMetabolism(a, p, FoodAvailability(t), dt);
            if (a.health <= 0f) Kill(a, EcosystemDeathCause.Starvation, CreatureSpeciesId.Unknown);
            else if (a.ageDays >= a.lifespanDays) Kill(a, EcosystemDeathCause.OldAge, CreatureSpeciesId.Unknown);
        }
    }

    /// <summary>Hunger, foraging and health over <paramref name="dt"/> days (shared with the live animals).</summary>
    public static void ApplyMetabolism(AnimalRecord a, EcosystemSpeciesProfile p, float foodAvailability, float dt)
    {
        a.hunger += (p.hungerPerDay - p.foragePerDay * foodAvailability) * dt;
        a.hunger = Mathf.Clamp(a.hunger, -p.satietyReserve, 1f);
        if (a.hunger >= 0.999f) a.health -= p.starvationDamagePerDay * dt;
        else if (a.hunger < 0.8f) a.health = Mathf.Min(1f, a.health + p.healthRegenPerDay * dt);
    }

    void StepPredation(float dt)
    {
        for (int i = 0; i < Animals.Count; i++)
        {
            AnimalRecord hunter = Animals[i];
            if (hunter.dead || hunter.IsLive) continue;
            EcosystemSpeciesProfile p = config.Profile(hunter.species);
            if (!p.IsPredator || hunter.hunger < p.huntHunger) continue;

            EcosystemTerritory home = Territory(hunter.territoryId);
            CollectPreys(p, home.center, scratch);
            int n = scratch.Count;
            if (n == 0) continue;

            float chance = p.huntAttemptsPerDay * dt * n / (n + p.huntHalfSaturation);
            if (rng.NextDouble() >= chance) continue;

            AnimalRecord prey = PickWeighted(p, scratch);
            if (prey == null) continue;
            Kill(prey, EcosystemDeathCause.Predation, hunter.species);
            ShareMeat(config.Profile(prey.species).meat * MeatFactor(prey), hunter, home);
        }
    }

    /// <summary>Abstract preys of <paramref name="p"/> around <paramref name="center"/> (live ones are left to the live hunt).</summary>
    void CollectPreys(EcosystemSpeciesProfile p, Vector3 center, List<AnimalRecord> result)
    {
        result.Clear();
        float rangeSq = p.huntRange * p.huntRange;
        for (int t = 0; t < Territories.Count; t++)
        {
            EcosystemTerritory territory = Territories[t];
            if (p.DietEntry(territory.species) == null) continue;
            if (FlatSqr(territory.center, center) > rangeSq) continue;
            if (territory.members.Count <= config.preyRefugePerTerritory) continue;
            for (int m = 0; m < territory.members.Count; m++)
            {
                AnimalRecord prey = territory.members[m];
                if (!prey.dead && !prey.IsLive && CanEat(p, prey)) result.Add(prey);
            }
        }
    }

    AnimalRecord PickWeighted(EcosystemSpeciesProfile p, List<AnimalRecord> candidates)
    {
        float total = 0f;
        for (int i = 0; i < candidates.Count; i++) total += p.DietEntry(candidates[i].species).weight;
        float roll = (float)rng.NextDouble() * total;
        for (int i = 0; i < candidates.Count; i++)
        {
            roll -= p.DietEntry(candidates[i].species).weight;
            if (roll <= 0f) return candidates[i];
        }
        return candidates.Count > 0 ? candidates[candidates.Count - 1] : null;
    }

    /// <summary>
    /// A hunt by <paramref name="hunters"/> NPCs on <paramref name="t"/> lasting <paramref name="hours"/>
    /// (SPEC_survie §1.6, §2.4): abstract animals only (the live ones are left to the live world), never an
    /// invulnerable species, never more than <paramref name="maxKills"/> (the colony's quota), and the
    /// territory always keeps <c>preyRefugePerTerritory + 1</c> animals. The dead are Hunted (stats, news).
    /// <paramref name="riposte"/> (hunters after the pack of a raid, lot M4): one animal at most, below the
    /// refuge, but never the last one of the territory.
    /// </summary>
    public HumanHuntResult ResolveHumanHunt(EcosystemTerritory t, int hunters, float hours, HumanHuntOdds odds, int maxKills, bool riposte = false)
    {
        var result = new HumanHuntResult { species = t != null ? t.species : CreatureSpeciesId.Unknown };
        if (t == null || hunters < Mathf.Max(1, odds.minParty) || maxKills <= 0 || hours <= 0f) return result;
        EcosystemSpeciesProfile p = config.Profile(t.species);
        if (p == null || p.invulnerable) return result;
        int spare = riposte ? Mathf.Min(1, t.members.Count - 1) : t.members.Count - (config.preyRefugePerTerritory + 1);
        if (spare <= 0) return result;

        float effort = odds.referenceHours > 0f ? Mathf.Clamp(hours / odds.referenceHours, 0.5f, 1.25f) : 1f;
        if (rng.NextDouble() >= Mathf.Clamp01(odds.success * effort)) return result;

        int want = Mathf.Min(rng.Next(odds.catches.x, Mathf.Max(odds.catches.x, odds.catches.y) + 1), spare, maxKills);
        scratch.Clear();
        for (int i = 0; i < t.members.Count; i++)
            if (!t.members[i].dead && !t.members[i].IsLive) scratch.Add(t.members[i]);
        while (want > 0 && scratch.Count > 0)
        {
            int pick = rng.Next(scratch.Count);
            AnimalRecord a = scratch[pick];
            scratch.RemoveAt(pick);
            result.adultEquivalents += MeatFactor(a);
            Kill(a, EcosystemDeathCause.Hunted, CreatureSpeciesId.Unknown);
            result.kills++;
            want--;
        }
        if (result.kills > 0) { RemoveDead(); RecountAll(); }
        return result;
    }

    /// <summary>Animals of <paramref name="t"/> a hunt could take now (abstract ones above the refuge).</summary>
    public int HuntableCount(EcosystemTerritory t)
    {
        if (t == null) return 0;
        EcosystemSpeciesProfile p = config.Profile(t.species);
        if (p == null || p.invulnerable) return 0;
        int abstractCount = 0;
        for (int i = 0; i < t.members.Count; i++)
            if (!t.members[i].dead && !t.members[i].IsLive) abstractCount++;
        return Mathf.Max(0, Mathf.Min(abstractCount, t.members.Count - (config.preyRefugePerTerritory + 1)));
    }

    /// <summary>A young or small animal gives less meat.</summary>
    public float MeatFactor(AnimalRecord a)
    {
        EcosystemSpeciesProfile p = config.Profile(a.species);
        return Mathf.Lerp(p.juvenileScale, 1f, Mathf.Clamp01(a.ageDays / p.maturityDays));
    }

    /// <summary>The hunter eats first, then its hungry pack / herd mates.</summary>
    void ShareMeat(float meat, AnimalRecord hunter, EcosystemTerritory home)
    {
        float reserve = config.Profile(hunter.species).satietyReserve;
        // Pack / herd mates first get what they need to reach 0, then the hunter gorges.
        meat = Feed(hunter, meat, 0f);
        for (int i = 0; i < home.members.Count && meat > 0.01f; i++)
        {
            AnimalRecord mate = home.members[i];
            if (mate != hunter && !mate.dead && !mate.IsLive) meat = Feed(mate, meat, 0f);
        }
        if (meat > 0.01f) Feed(hunter, meat, reserve);
    }

    /// <summary>Feeds <paramref name="a"/> with up to <paramref name="meat"/> (down to -<paramref name="reserve"/>); returns what is left.</summary>
    public static float Feed(AnimalRecord a, float meat, float reserve)
    {
        float eaten = Mathf.Clamp(a.hunger + reserve, 0f, meat);
        a.hunger -= eaten;
        return meat - eaten;
    }

    void StepBirths(float dt)
    {
        for (int t = 0; t < Territories.Count; t++)
        {
            EcosystemTerritory territory = Territories[t];
            EcosystemSpeciesProfile p = config.Profile(territory.species);
            int members = territory.members.Count;
            if (members == 0 || members >= p.capacityPerTerritory) continue;
            if (!HasMate(territory, p)) continue;

            float crowding = 1f - members / (float)p.capacityPerTerritory;
            for (int m = 0; m < territory.members.Count; m++)
            {
                AnimalRecord parent = territory.members[m];
                if (!CanBreed(parent, p)) continue;
                if (rng.NextDouble() >= dt / p.breedIntervalDays * crowding) continue;

                int litter = rng.Next(p.litterSize.x, p.litterSize.y + 1);
                for (int k = 0; k < litter; k++)
                {
                    if (territory.members.Count >= p.capacityPerTerritory || Count(territory.species) >= p.maxTotal) break;
                    AnimalRecord baby = AddAnimal(territory, 0f, RollLifespan(p), 0.2f);
                    if (parent.hasPosition) { baby.position = parent.position; baby.hasPosition = true; }
                    counts[territory.species] = Count(territory.species) + 1;
                    Born?.Invoke(baby, territory);
                }
                parent.hunger = Mathf.Clamp01(parent.hunger + p.breedHungerCost);
            }
        }
    }

    bool CanBreed(AnimalRecord a, EcosystemSpeciesProfile p)
    {
        return !a.dead && a.ageDays >= p.maturityDays && !IsOld(a) && a.hunger <= p.breedMaxHunger && a.health > 0.5f;
    }

    /// <summary>Another adult of the species in the territory, or (solitary species) within mate range.</summary>
    bool HasMate(EcosystemTerritory territory, EcosystemSpeciesProfile p)
    {
        int adults = 0;
        for (int i = 0; i < territory.members.Count; i++)
            if (territory.members[i].ageDays >= p.maturityDays && ++adults >= 2) return true;
        if (adults == 0 || p.mateRange <= 0f) return false;

        float rangeSq = p.mateRange * p.mateRange;
        for (int t = 0; t < Territories.Count; t++)
        {
            EcosystemTerritory other = Territories[t];
            if (other == territory || other.species != territory.species) continue;
            if (FlatSqr(other.center, territory.center) > rangeSq) continue;
            for (int i = 0; i < other.members.Count; i++)
                if (other.members[i].ageDays >= p.maturityDays) return true;
        }
        return false;
    }

    /// <summary>
    /// A well-populated territory sends a pair of young adults to an empty (or
    /// lonely) territory of its species: emptied warrens / dens are
    /// recolonised (abstract animals only).
    /// </summary>
    void StepDispersal(float dt)
    {
        if (config.dispersalPerDay <= 0f) return;
        for (int t = 0; t < Territories.Count; t++)
        {
            EcosystemTerritory from = Territories[t];
            EcosystemSpeciesProfile p = config.Profile(from.species);
            if (from.members.Count < Mathf.Max(4, p.capacityPerTerritory / 2)) continue;
            if (rng.NextDouble() >= config.dispersalPerDay * dt) continue;
            EcosystemTerritory to = LeastCrowded(from.species, from, 2);
            if (to == null) continue;

            int moved = 0;
            for (int i = from.members.Count - 1; i >= 0 && moved < 2; i--)
            {
                AnimalRecord a = from.members[i];
                if (a.IsLive || a.dead || a.ageDays < p.maturityDays || IsOld(a)) continue;
                from.members.RemoveAt(i);
                to.members.Add(a);
                a.territoryId = to.id;
                a.hasPosition = false;
                moved++;
            }
        }
    }

    EcosystemTerritory LeastCrowded(CreatureSpeciesId species, EcosystemTerritory except, float below)
    {
        EcosystemTerritory best = null;
        for (int t = 0; t < Territories.Count; t++)
        {
            EcosystemTerritory c = Territories[t];
            if (c == except || c.species != species || c.members.Count >= below) continue;
            if (best == null || c.members.Count < best.members.Count) best = c;
        }
        return best;
    }

    /// <summary>A species extinct for a while comes back with a few migrants (never extinct forever).</summary>
    void StepRecolonization()
    {
        for (int s = 0; s < config.species.Count; s++)
        {
            EcosystemSpeciesProfile p = config.species[s];
            if (p == null) continue;
            if (Count(p.species) > 0) { extinctSince.Remove(p.species); continue; }

            float since;
            if (!extinctSince.TryGetValue(p.species, out since)) { extinctSince[p.species] = Day; continue; }
            if (Day - since < config.recolonizeDelayDays) continue;

            EcosystemTerritory target = RandomTerritory(p.species);
            if (target == null) continue;
            int group = Mathf.Min(config.recolonizeGroupSize, p.capacityPerTerritory);
            for (int i = 0; i < group; i++)
            {
                AnimalRecord migrant = AddAnimal(target, p.maturityDays * Range(1f, 1.5f), RollLifespan(p), 0.3f);
                Born?.Invoke(migrant, target);
            }
            extinctSince.Remove(p.species);
            RecountAll();
            Recolonized?.Invoke(p.species, target);
        }
    }

    /// <summary>A species came back after an extinction.</summary>
    public event Action<CreatureSpeciesId, EcosystemTerritory> Recolonized;

    EcosystemTerritory RandomTerritory(CreatureSpeciesId species)
    {
        var options = new List<EcosystemTerritory>();
        for (int t = 0; t < Territories.Count; t++)
            if (Territories[t].species == species && (CanRecolonize == null || CanRecolonize(Territories[t])))
                options.Add(Territories[t]);
        return options.Count == 0 ? null : options[rng.Next(options.Count)];
    }

    /// <summary>Marks an animal dead (removed at the end of the step, or at once with <see cref="RemoveDead"/>).</summary>
    public void Kill(AnimalRecord a, EcosystemDeathCause cause, CreatureSpeciesId killer)
    {
        if (a == null || a.dead) return;
        a.dead = true;
        Died?.Invoke(a, cause, killer);
    }

    public void RemoveDead()
    {
        for (int i = Animals.Count - 1; i >= 0; i--)
        {
            AnimalRecord a = Animals[i];
            if (!a.dead) continue;
            Animals.RemoveAt(i);
            EcosystemTerritory t = Territory(a.territoryId);
            if (t != null) t.members.Remove(a);
        }
    }

    // ===== Utilities =====

    public float RollLifespan(EcosystemSpeciesProfile p) =>
        p.lifespanDays * (1f + Range(-p.lifespanJitter, p.lifespanJitter));

    public float Range(float min, float max) => min + (float)rng.NextDouble() * (max - min);

    public int RandomInt(int minInclusive, int maxExclusive) => rng.Next(minInclusive, maxExclusive);

    static float FlatSqr(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x, dz = a.z - b.z;
        return dx * dx + dz * dz;
    }
}
