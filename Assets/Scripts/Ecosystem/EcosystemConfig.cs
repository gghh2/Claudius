using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>What a species eats and how it lives in the food chain.</summary>
public enum EcosystemDiet { Herbivore, Carnivore, Omnivore }

/// <summary>How the members of a territory live together.</summary>
public enum EcosystemSociality { Herd, Pack, Solitary }

/// <summary>How the adults of a prey species react to a threat (the young always flee).</summary>
public enum EcosystemDefence
{
    /// <summary>Flee (rabbits, brachiosaurs).</summary>
    None,
    /// <summary>The herd faces the threat together and bites what comes close (protoceratops: too slow to flee).</summary>
    HerdStance,
    /// <summary>Threat display, then a short charge horns first (triceratops).</summary>
    Charge,
    /// <summary>Turns its back to the threat and swings the tail club (ankylosaurus).</summary>
    TailSwing
}

/// <summary>One prey species in a predator's diet.</summary>
[Serializable]
public class EcosystemDietEntry
{
    public CreatureSpeciesId prey;
    [Tooltip("Relative preference among the diet entries (abstract simulation and live target choice).")]
    [Min(0f)] public float weight = 1f;
    [Tooltip("Can this predator take healthy adults of this prey? Off = only juveniles and old animals.")]
    public bool adultsVulnerable = true;
}

/// <summary>
/// Tuning of one species of the ecosystem. Times are in game days (one game
/// day = 24 game hours of <see cref="GameClock"/>), hunger is 0 (full) to 1
/// (starving).
/// </summary>
[Serializable]
public class EcosystemSpeciesProfile
{
    public CreatureSpeciesId species;
    [Tooltip("Prefab spawned near the player (must have CreatureBrain, CreatureLocomotion, CreaturePerception, CreatureVoice).")]
    public GameObject prefab;
    public EcosystemDiet diet = EcosystemDiet.Herbivore;
    public EcosystemSociality sociality = EcosystemSociality.Herd;

    [Header("Territories")]
    [Tooltip("Territories wanted at startup: the scene's groups count, the missing ones are generated.")]
    [Min(0)] public int generatedTerritories = 3;
    [Tooltip("Animals per territory at startup (min, max).")]
    public Vector2Int initialGroupSize = new Vector2Int(2, 4);
    [Tooltip("Carrying capacity of one territory: no birth above, crowding reduces foraging.")]
    [Min(1)] public int capacityPerTerritory = 6;
    [Tooltip("Hard cap of the species over the whole world.")]
    [Min(1)] public int maxTotal = 40;
    [Tooltip("Roam radius (m) of the live animals around their territory center.")]
    [Min(1f)] public float territoryRadius = 30f;
    [Tooltip("Min distance (m) from settlements (quest zones / villages). Hunters stay in the wild.")]
    [Min(0f)] public float minDistanceFromSettlements = 60f;
    [Tooltip("Min distance (m) between two territories of this species.")]
    [Min(0f)] public float minTerritorySpacing = 120f;
    [Tooltip("Share of the generated territories placed near an anchor territory (the rest: anywhere valid).")]
    [Range(0f, 1f)] public float anchoredShare = 1f;
    [Tooltip("Generated territories are placed near territories of these species (empty = anywhere valid).")]
    public List<CreatureSpeciesId> anchorSpecies = new List<CreatureSpeciesId>();
    [Tooltip("Distance (m) to the anchor territory (min, max).")]
    public Vector2 anchorDistance = new Vector2(60f, 160f);
    [Tooltip("Share of the generated territories placed near a settlement, watchable from the hamlets (taken before the anchors).")]
    [Range(0f, 1f)] public float settlementShare = 0f;
    [Tooltip("Distance (m) to the settlement for those territories (min, max). minDistanceFromSettlements still applies.")]
    public Vector2 settlementDistance = new Vector2(150f, 250f);
    [Tooltip("Share of the generated territories that must have water within waterSearchDistance (drinking, clearings by the rivers).")]
    [Range(0f, 1f)] public float waterShare = 0f;
    [Min(10f)] public float waterSearchDistance = 60f;

    [Header("Life cycle (game days)")]
    [Min(0.1f)] public float lifespanDays = 6f;
    [Tooltip("Random spread of the lifespan (+/- fraction).")]
    [Range(0f, 0.5f)] public float lifespanJitter = 0.2f;
    [Min(0.01f)] public float maturityDays = 1f;
    [Tooltip("Fraction of the lifespan from which the animal counts as old (weak, vulnerable, no more births).")]
    [Range(0.5f, 1f)] public float oldAgeFraction = 0.85f;
    [Tooltip("Mean time between two litters of a well-fed adult, without crowding.")]
    [Min(0.05f)] public float breedIntervalDays = 2f;
    public Vector2Int litterSize = new Vector2Int(1, 1);
    [Tooltip("Max hunger to be able to breed.")]
    [Range(0f, 1f)] public float breedMaxHunger = 0.45f;
    [Tooltip("Hunger added to the parent by a birth.")]
    [Range(0f, 1f)] public float breedHungerCost = 0.15f;
    [Tooltip("A second adult of the species must be within this distance (m) for a birth (solitary species).")]
    [Min(0f)] public float mateRange = 600f;
    [Tooltip("Adult size varies between individuals by +/- this fraction.")]
    [Range(0f, 0.3f)] public float sizeVariation = 0.05f;
    [Tooltip("Non-uniform body scale (x width, y height, z length) applied on top of the size, e.g. a slightly longer bear.")]
    public Vector3 bodyProportions = Vector3.one;
    [Tooltip("Scale of a newborn relative to an adult (grows linearly until maturity).")]
    [Range(0.2f, 1f)] public float juvenileScale = 0.45f;

    [Header("Hunger (per game day)")]
    [Tooltip("Hunger gained per game day.")]
    [Min(0f)] public float hungerPerDay = 1f;
    [Tooltip("Hunger removed per game day by grazing / foraging plants (0 = pure carnivore). Reduced by crowding.")]
    [Min(0f)] public float foragePerDay = 0f;
    [Tooltip("How far below 0 hunger can go (a big meal lasts longer; 2 = two days of reserve at 1/day).")]
    [Min(0f)] public float satietyReserve = 0f;
    [Tooltip("Health lost per game day while starving (hunger = 1).")]
    [Min(0f)] public float starvationDamagePerDay = 0.8f;
    [Tooltip("Health regained per game day when not starving.")]
    [Min(0f)] public float healthRegenPerDay = 0.5f;

    [Header("Predation")]
    public List<EcosystemDietEntry> preys = new List<EcosystemDietEntry>();
    [Tooltip("Starts hunting above this hunger (active phase).")]
    [Range(0f, 1f)] public float huntHunger = 0.35f;
    [Tooltip("Hunting threshold during the rest phase (day for nocturnal species, night for the others).")]
    [Range(0f, 1f)] public float restHuntHunger = 0.7f;
    [Tooltip("Eats carcasses it did not kill (scavenger).")]
    public bool scavenger;
    [Tooltip("Abstract simulation: hunting attempts per game day of a hungry predator.")]
    [Min(0f)] public float huntAttemptsPerDay = 4f;
    [Tooltip("Abstract simulation: prey count in range for which an attempt succeeds half the time (Holling type II).")]
    [Min(0.1f)] public float huntHalfSaturation = 8f;
    [Tooltip("Abstract simulation: radius (m) around the territory in which preys are hunted.")]
    [Min(0f)] public float huntRange = 450f;
    [Tooltip("Damage of one bite (prey health is 1 for a healthy adult x its toughness).")]
    [Min(0f)] public float biteDamage = 1f;
    [Tooltip("Hunger removed per real second while eating a carcass (live animals).")]
    [Min(0.01f)] public float eatRatePerSecond = 0.08f;

    [Header("As a prey")]
    [Tooltip("Takes no damage at all (bites, weapons) and is never a prey, even in the far simulation (brachiosaurus).")]
    public bool invulnerable;
    [Tooltip("Number of bites (of damage 1) a healthy adult survives. Juveniles are weaker.")]
    [Min(0.1f)] public float toughness = 1f;
    [Tooltip("Food value of a carcass, in hunger units (1 = fills a starving animal).")]
    [Min(0f)] public float meat = 0.6f;
    [Tooltip("A carcass stays this many game days (if not eaten before).")]
    [Min(0.01f)] public float carcassDays = 0.25f;
    [Tooltip("Runs away from the predators that eat it within this distance (m).")]
    [Min(0f)] public float fleeRadius = 18f;
    [Tooltip("Also runs away from the player (rabbits).")]
    public bool fleesFromPlayer;
    [Min(0f)] public float playerFleeRadius = 8f;

    [Header("Defence (adults stand their ground instead of fleeing)")]
    public EcosystemDefence defence = EcosystemDefence.None;
    [Tooltip("A predator or the player closer than this (m) is faced. Predators hunting it count from fleeRadius.")]
    [Min(0f)] public float defendRadius = 10f;
    [Tooltip("Threat display (s) before a charge: time for the intruder to back off.")]
    [Min(0f)] public float defendDisplaySeconds = 2f;
    [Tooltip("Reach of a blow (m at scale 1): beyond the head for horns / beak, beyond the hips for the tail club. Damage: biteDamage.")]
    [Min(0.1f)] public float defendReach = 1f;
    [Tooltip("Max run (m) of a charge before the animal stops and displays again.")]
    [Min(0f)] public float chargeDistance = 25f;

    [Header("Day / night")]
    [Tooltip("Active at night, rests by day (otherwise the reverse).")]
    public bool nocturnal;
    [Tooltip("Pauses between two moves are this many times longer in the rest phase.")]
    [Min(1f)] public float restIdleMultiplier = 3f;
    [Tooltip("Chance that a roam goes to the territory's water point (if any).")]
    [Range(0f, 1f)] public float drinkChance = 0.15f;

    public bool IsPredator => preys != null && preys.Count > 0;

    /// <summary>
    /// Runtime copy of a profile for a hamlet beast (<see cref="DomesticAnimal"/>): never a prey, no fear,
    /// no defence stance, never hunts, no ageing. Never saved in the asset.
    /// </summary>
    [NonSerialized] public bool domestic;

    /// <summary>Copy of this profile for a domestic animal of the species (same body, tame behaviour).</summary>
    public EcosystemSpeciesProfile CloneAsDomestic()
    {
        var p = (EcosystemSpeciesProfile)MemberwiseClone();
        p.domestic = true;
        p.preys = new List<EcosystemDietEntry>();
        p.scavenger = false;
        p.fleeRadius = 0f;
        p.fleesFromPlayer = false;
        p.defence = EcosystemDefence.None;
        p.drinkChance = 0f;
        p.generatedTerritories = 0;
        p.lifespanJitter = 0f;
        p.sizeVariation = Mathf.Min(sizeVariation, 0.05f);
        return p;
    }

    /// <summary>
    /// Distance (m) from a quest zone within which this species still counts
    /// as living there: its territories keep minDistanceFromSettlements away
    /// from the villages, so wild species need a wider radius than rabbits.
    /// </summary>
    public float HabitatRadius(float minimum)
    {
        return Mathf.Max(minimum, minDistanceFromSettlements + territoryRadius + 80f);
    }
    public bool EatsMeat => diet != EcosystemDiet.Herbivore;

    public EcosystemDietEntry DietEntry(CreatureSpeciesId prey)
    {
        if (preys == null) return null;
        for (int i = 0; i < preys.Count; i++)
            if (preys[i] != null && preys[i].prey == prey) return preys[i];
        return null;
    }
}

/// <summary>
/// All the tuning of the predator / prey ecosystem (<see cref="EcosystemManager"/>):
/// species, food chain, breeding, carrying capacity, simulation LOD.
/// Loaded from Resources ("EcosystemConfig"), the asset lives in
/// Assets/Settings/Ecosystem/Resources/. Created / reset by
/// Tools/Claudius/Ecosystem/Create Or Update Assets.
/// </summary>
[CreateAssetMenu(menuName = "Claudius/Ecosystem Config", fileName = "EcosystemConfig")]
public class EcosystemConfig : ScriptableObject
{
    public const string ResourcePath = "EcosystemConfig";

    [Header("Simulation")]
    [Tooltip("Off = no ecosystem at all (scene creatures keep their old decorative behaviour).")]
    public bool enabled = true;
    [Tooltip("Real seconds between two ticks of the abstract (far) simulation.")]
    [Min(0.1f)] public float abstractTickSeconds = 2f;
    [Tooltip("Speed of the ecosystem clock relative to the GameClock (debug fast-forward: 10, 100...).")]
    [Min(0f)] public float simulationSpeed = 1f;
    [Tooltip("Seed of the generated territories (same seed + same scene = same territories).")]
    public int seed = 1234;

    [Header("Level of detail")]
    [Tooltip("Territories closer than this (m) to the player get live, animated animals.")]
    [Min(10f)] public float spawnRadius = 170f;
    [Tooltip("Live animals farther than this (m) go back to the abstract simulation.")]
    [Min(10f)] public float despawnRadius = 230f;
    [Tooltip("Max live animated animals at once.")]
    [Min(1)] public int maxLiveAnimals = 50;
    [Tooltip("Real seconds between two LOD updates (spawn / despawn).")]
    [Min(0.1f)] public float lodIntervalSeconds = 1f;
    [Tooltip("Max animals spawned per LOD update (spreads the instantiation cost).")]
    [Min(1)] public int maxSpawnsPerUpdate = 4;

    [Header("Population safety")]
    [Tooltip("A species extinct for this many game days is recolonised (migrants) far from the player.")]
    [Min(0f)] public float recolonizeDelayDays = 1.5f;
    [Tooltip("Number of migrants of a recolonisation (capped by the territory capacity).")]
    [Min(1)] public int recolonizeGroupSize = 2;
    [Tooltip("Chance per game day that a well-populated territory sends a pair of young adults to an empty / almost empty one of its species.")]
    [Range(0f, 5f)] public float dispersalPerDay = 1.5f;
    [Tooltip("Abstract predation spares the last animals of a territory (burrows, hiding places): they keep breeding.")]
    [Min(0)] public int preyRefugePerTerritory = 2;

    [Header("Debug")]
    [Tooltip("Game days between two samples of the population history (debug overlay, logs).")]
    [Min(0.01f)] public float historySampleDays = 0.05f;
    [Min(10)] public int historyLength = 240;

    public List<EcosystemSpeciesProfile> species = new List<EcosystemSpeciesProfile>();

    public EcosystemSpeciesProfile Profile(CreatureSpeciesId id)
    {
        for (int i = 0; i < species.Count; i++)
            if (species[i] != null && species[i].species == id) return species[i];
        return null;
    }

    static EcosystemConfig cached;

    /// <summary>The config of the game (Resources), or null if missing.</summary>
    public static EcosystemConfig Load()
    {
        if (cached == null) cached = Resources.Load<EcosystemConfig>(ResourcePath);
        return cached;
    }

    // ===== Defaults (used by the editor builder and the tests) =====

    /// <summary>Default food chain: rabbits are preys, raptors and bears mid predators, T-rex apex; the brachiosaurus is invulnerable.</summary>
    public void ResetToDefaults()
    {
        enabled = true;
        abstractTickSeconds = 2f;
        simulationSpeed = 1f;
        spawnRadius = 170f;
        despawnRadius = 230f;
        maxLiveAnimals = 60;
        species = new List<EcosystemSpeciesProfile>
        {
            DefaultRabbit(), DefaultBrachiosaurus(), DefaultVelociraptor(), DefaultBear(), DefaultTRex(),
            DefaultProtoceratops(), DefaultTriceratops(), DefaultAnkylosaurus()
        };
    }

    /// <summary>
    /// Adds what a newer version of the defaults has and this asset lacks, without touching any tuning:
    /// the missing species profiles, and in the existing profiles the diet entries on those new species.
    /// Returns a short report (empty: nothing added).
    /// </summary>
    public string AppendMissingDefaults()
    {
        var defaults = CreateInstance<EcosystemConfig>();
        defaults.ResetToDefaults();
        var added = new List<CreatureSpeciesId>();
        var report = new System.Text.StringBuilder();
        foreach (EcosystemSpeciesProfile d in defaults.species)
        {
            if (Profile(d.species) != null) continue;
            species.Add(d);
            added.Add(d.species);
            report.Append(" +").Append(d.species);
        }
        foreach (EcosystemSpeciesProfile d in defaults.species)
        {
            EcosystemSpeciesProfile mine = Profile(d.species);
            if (mine == null || mine == d || d.preys == null) continue;
            if (mine.preys == null) mine.preys = new List<EcosystemDietEntry>();
            foreach (EcosystemDietEntry e in d.preys)
            {
                if (!added.Contains(e.prey) || mine.DietEntry(e.prey) != null) continue;
                mine.preys.Add(Eats(e.prey, e.weight, e.adultsVulnerable));
                report.Append(' ').Append(d.species).Append(" eats ").Append(e.prey);
            }
        }
        if (Application.isPlaying) Destroy(defaults); else DestroyImmediate(defaults);
        return report.ToString().Trim();
    }

    static EcosystemDietEntry Eats(CreatureSpeciesId prey, float weight, bool adults)
    {
        return new EcosystemDietEntry { prey = prey, weight = weight, adultsVulnerable = adults };
    }

    static EcosystemSpeciesProfile DefaultRabbit()
    {
        return new EcosystemSpeciesProfile
        {
            species = CreatureSpeciesId.Rabbit, diet = EcosystemDiet.Herbivore, sociality = EcosystemSociality.Herd,
            generatedTerritories = 30, initialGroupSize = new Vector2Int(4, 7), capacityPerTerritory = 10, maxTotal = 300,
            territoryRadius = 14f, minDistanceFromSettlements = 30f, minTerritorySpacing = 55f,
            settlementShare = 0.3f, settlementDistance = new Vector2(40f, 140f), waterShare = 0.6f, waterSearchDistance = 60f,
            anchorSpecies = new List<CreatureSpeciesId> { CreatureSpeciesId.Velociraptor, CreatureSpeciesId.Brachiosaurus, CreatureSpeciesId.Bear },
            anchorDistance = new Vector2(50f, 140f), anchoredShare = 0.7f,
            lifespanDays = 4f, maturityDays = 0.5f, breedIntervalDays = 0.7f, litterSize = new Vector2Int(1, 3),
            breedMaxHunger = 0.5f, breedHungerCost = 0.1f, mateRange = 150f, juvenileScale = 0.5f, sizeVariation = 0.12f,
            hungerPerDay = 1f, foragePerDay = 2.2f, starvationDamagePerDay = 1f, healthRegenPerDay = 1f,
            toughness = 1f, meat = 0.45f, carcassDays = 0.15f, fleeRadius = 16f, fleesFromPlayer = true, playerFleeRadius = 7f,
            nocturnal = false, restIdleMultiplier = 2f, drinkChance = 0.1f
        };
    }

    static EcosystemSpeciesProfile DefaultBrachiosaurus()
    {
        return new EcosystemSpeciesProfile
        {
            species = CreatureSpeciesId.Brachiosaurus, diet = EcosystemDiet.Herbivore, sociality = EcosystemSociality.Herd,
            generatedTerritories = 6, initialGroupSize = new Vector2Int(4, 6), capacityPerTerritory = 8, maxTotal = 48,
            territoryRadius = 35f, minDistanceFromSettlements = 120f, minTerritorySpacing = 250f,
            settlementShare = 0.3f, settlementDistance = new Vector2(150f, 250f), invulnerable = true,
            lifespanDays = 30f, maturityDays = 5f, breedIntervalDays = 4f, litterSize = new Vector2Int(1, 1),
            breedMaxHunger = 0.5f, breedHungerCost = 0.2f, mateRange = 0f, juvenileScale = 0.3f,
            hungerPerDay = 0.6f, foragePerDay = 1.4f, starvationDamagePerDay = 0.3f, healthRegenPerDay = 0.4f,
            toughness = 6f, meat = 4f, carcassDays = 1f, fleeRadius = 25f, fleesFromPlayer = false,
            nocturnal = false, restIdleMultiplier = 2.5f, drinkChance = 0.25f
        };
    }

    static EcosystemSpeciesProfile DefaultVelociraptor()
    {
        return new EcosystemSpeciesProfile
        {
            species = CreatureSpeciesId.Velociraptor, diet = EcosystemDiet.Carnivore, sociality = EcosystemSociality.Pack,
            generatedTerritories = 4, initialGroupSize = new Vector2Int(2, 4), capacityPerTerritory = 7, maxTotal = 35,
            territoryRadius = 30f, minDistanceFromSettlements = 300f, minTerritorySpacing = 250f,
            lifespanDays = 10f, maturityDays = 1.5f, breedIntervalDays = 1.6f, litterSize = new Vector2Int(1, 2),
            breedMaxHunger = 0.4f, breedHungerCost = 0.2f, mateRange = 0f, juvenileScale = 0.5f,
            hungerPerDay = 0.9f, foragePerDay = 0f, satietyReserve = 0.3f, starvationDamagePerDay = 0.6f, healthRegenPerDay = 0.5f,
            preys = new List<EcosystemDietEntry>
            {
                Eats(CreatureSpeciesId.Rabbit, 1f, true),
                Eats(CreatureSpeciesId.Protoceratops, 1.2f, true)
            },
            huntHunger = 0.35f, restHuntHunger = 0.65f, scavenger = false,
            huntAttemptsPerDay = 5f, huntHalfSaturation = 10f, huntRange = 400f, biteDamage = 1f, eatRatePerSecond = 0.08f,
            toughness = 2f, meat = 0.8f, carcassDays = 0.3f, fleeRadius = 22f,
            nocturnal = true, restIdleMultiplier = 3f, drinkChance = 0.1f
        };
    }

    static EcosystemSpeciesProfile DefaultBear()
    {
        return new EcosystemSpeciesProfile
        {
            species = CreatureSpeciesId.Bear, diet = EcosystemDiet.Omnivore, sociality = EcosystemSociality.Solitary,
            generatedTerritories = 3, initialGroupSize = new Vector2Int(1, 2), capacityPerTerritory = 3, maxTotal = 10,
            territoryRadius = 35f, minDistanceFromSettlements = 300f, minTerritorySpacing = 300f,
            anchorSpecies = new List<CreatureSpeciesId> { CreatureSpeciesId.Velociraptor },
            anchorDistance = new Vector2(150f, 320f),
            lifespanDays = 16f, maturityDays = 3f, breedIntervalDays = 4f, litterSize = new Vector2Int(1, 2),
            breedMaxHunger = 0.45f, breedHungerCost = 0.2f, mateRange = 700f, juvenileScale = 0.45f,
            sizeVariation = 0.07f, bodyProportions = new Vector3(0.97f, 0.97f, 1.08f),
            hungerPerDay = 0.8f, foragePerDay = 0.7f, satietyReserve = 0.3f, starvationDamagePerDay = 0.4f, healthRegenPerDay = 0.4f,
            preys = new List<EcosystemDietEntry> { Eats(CreatureSpeciesId.Rabbit, 1f, true), Eats(CreatureSpeciesId.Protoceratops, 0.4f, false) },
            huntHunger = 0.4f, restHuntHunger = 0.75f, scavenger = true,
            huntAttemptsPerDay = 3f, huntHalfSaturation = 10f, huntRange = 300f, biteDamage = 1.5f, eatRatePerSecond = 0.06f,
            toughness = 4f, meat = 2f, carcassDays = 0.6f, fleeRadius = 20f,
            nocturnal = false, restIdleMultiplier = 3f, drinkChance = 0.2f
        };
    }

    static EcosystemSpeciesProfile DefaultTRex()
    {
        return new EcosystemSpeciesProfile
        {
            species = CreatureSpeciesId.TRex, diet = EcosystemDiet.Carnivore, sociality = EcosystemSociality.Solitary,
            generatedTerritories = 2, initialGroupSize = new Vector2Int(1, 1), capacityPerTerritory = 2, maxTotal = 4,
            territoryRadius = 50f, minDistanceFromSettlements = 300f, minTerritorySpacing = 400f,
            anchorSpecies = new List<CreatureSpeciesId> { CreatureSpeciesId.Brachiosaurus },
            anchorDistance = new Vector2(180f, 400f),
            lifespanDays = 40f, maturityDays = 8f, breedIntervalDays = 10f, litterSize = new Vector2Int(1, 1),
            breedMaxHunger = 0.4f, breedHungerCost = 0.25f, mateRange = 1500f, juvenileScale = 0.4f,
            hungerPerDay = 0.25f, foragePerDay = 0f, satietyReserve = 2f, starvationDamagePerDay = 0.2f, healthRegenPerDay = 0.3f,
            preys = new List<EcosystemDietEntry>
            {
                Eats(CreatureSpeciesId.Velociraptor, 0.4f, true),
                Eats(CreatureSpeciesId.Bear, 0.4f, true),
                Eats(CreatureSpeciesId.Triceratops, 0.6f, true),
                Eats(CreatureSpeciesId.Protoceratops, 0.2f, true),
                Eats(CreatureSpeciesId.Ankylosaurus, 0.1f, false)
            },
            huntHunger = 0.35f, restHuntHunger = 0.7f, scavenger = true,
            huntAttemptsPerDay = 2f, huntHalfSaturation = 3f, huntRange = 900f, biteDamage = 3f, eatRatePerSecond = 0.04f,
            toughness = 12f, meat = 6f, carcassDays = 1.5f, fleeRadius = 0f,
            nocturnal = false, restIdleMultiplier = 3f, drinkChance = 0.15f
        };
    }

    /// <summary>Slow (0.3 / 0.64 m/s) stocky herbivore in herds: cannot outrun a raptor, the herd stands and bites.</summary>
    static EcosystemSpeciesProfile DefaultProtoceratops()
    {
        return new EcosystemSpeciesProfile
        {
            species = CreatureSpeciesId.Protoceratops, diet = EcosystemDiet.Herbivore, sociality = EcosystemSociality.Herd,
            generatedTerritories = 8, initialGroupSize = new Vector2Int(4, 8), capacityPerTerritory = 10, maxTotal = 80,
            territoryRadius = 25f, minDistanceFromSettlements = 80f, minTerritorySpacing = 150f,
            settlementShare = 0.3f, settlementDistance = new Vector2(150f, 300f), waterShare = 0.4f, waterSearchDistance = 60f,
            anchorSpecies = new List<CreatureSpeciesId> { CreatureSpeciesId.Velociraptor },
            anchorDistance = new Vector2(150f, 350f), anchoredShare = 0.4f,
            lifespanDays = 12f, maturityDays = 1.5f, breedIntervalDays = 1.5f, litterSize = new Vector2Int(1, 3),
            breedMaxHunger = 0.5f, breedHungerCost = 0.15f, mateRange = 0f, juvenileScale = 0.4f, sizeVariation = 0.08f,
            hungerPerDay = 1f, foragePerDay = 1.8f, starvationDamagePerDay = 0.6f, healthRegenPerDay = 0.6f,
            biteDamage = 0.6f,
            toughness = 2f, meat = 1.2f, carcassDays = 0.4f, fleeRadius = 22f, fleesFromPlayer = false,
            defence = EcosystemDefence.HerdStance, defendRadius = 8f, defendDisplaySeconds = 1f, defendReach = 0.6f, chargeDistance = 0f,
            nocturnal = false, restIdleMultiplier = 2.5f, drinkChance = 0.2f
        };
    }

    /// <summary>Big horned herbivore in herds: displays, then charges what comes too close.</summary>
    static EcosystemSpeciesProfile DefaultTriceratops()
    {
        return new EcosystemSpeciesProfile
        {
            species = CreatureSpeciesId.Triceratops, diet = EcosystemDiet.Herbivore, sociality = EcosystemSociality.Herd,
            generatedTerritories = 4, initialGroupSize = new Vector2Int(3, 6), capacityPerTerritory = 7, maxTotal = 30,
            territoryRadius = 40f, minDistanceFromSettlements = 200f, minTerritorySpacing = 300f, waterShare = 0.3f,
            anchorSpecies = new List<CreatureSpeciesId> { CreatureSpeciesId.Brachiosaurus },
            anchorDistance = new Vector2(150f, 400f), anchoredShare = 0.5f,
            lifespanDays = 25f, maturityDays = 4f, breedIntervalDays = 4f, litterSize = new Vector2Int(1, 1),
            breedMaxHunger = 0.45f, breedHungerCost = 0.2f, mateRange = 0f, juvenileScale = 0.3f, sizeVariation = 0.06f,
            hungerPerDay = 0.7f, foragePerDay = 1.5f, starvationDamagePerDay = 0.3f, healthRegenPerDay = 0.4f,
            biteDamage = 2.5f,
            toughness = 8f, meat = 3.5f, carcassDays = 1f, fleeRadius = 30f, fleesFromPlayer = false,
            defence = EcosystemDefence.Charge, defendRadius = 12f, defendDisplaySeconds = 2f, defendReach = 1.2f, chargeDistance = 25f,
            nocturnal = false, restIdleMultiplier = 2.5f, drinkChance = 0.25f
        };
    }

    /// <summary>Armoured, slow, solitary: never flees, swings its tail club at what comes behind it.</summary>
    static EcosystemSpeciesProfile DefaultAnkylosaurus()
    {
        return new EcosystemSpeciesProfile
        {
            species = CreatureSpeciesId.Ankylosaurus, diet = EcosystemDiet.Herbivore, sociality = EcosystemSociality.Solitary,
            generatedTerritories = 4, initialGroupSize = new Vector2Int(1, 2), capacityPerTerritory = 3, maxTotal = 14,
            territoryRadius = 30f, minDistanceFromSettlements = 200f, minTerritorySpacing = 300f, waterShare = 0.3f,
            lifespanDays = 30f, maturityDays = 5f, breedIntervalDays = 6f, litterSize = new Vector2Int(1, 1),
            breedMaxHunger = 0.45f, breedHungerCost = 0.2f, mateRange = 900f, juvenileScale = 0.35f, sizeVariation = 0.06f,
            hungerPerDay = 0.6f, foragePerDay = 1.4f, starvationDamagePerDay = 0.3f, healthRegenPerDay = 0.4f,
            biteDamage = 3f,
            toughness = 12f, meat = 3f, carcassDays = 1f, fleeRadius = 20f, fleesFromPlayer = false,
            defence = EcosystemDefence.TailSwing, defendRadius = 6f, defendDisplaySeconds = 1f, defendReach = 2.5f, chargeDistance = 0f,
            nocturnal = false, restIdleMultiplier = 3f, drinkChance = 0.2f
        };
    }
}
