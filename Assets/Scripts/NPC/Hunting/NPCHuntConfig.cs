using UnityEngine;

/// <summary>
/// Tuning of the NPC hunts (Lot 5 of the NPC plan, SPEC_survie §1.6 and §2.4): when a hamlet sends
/// its hunters out, what each game species gives, the human quotas and the hunter slots.
/// Balance (EcosystemConfig, 14 Dec.): rabbits breed every 0.7 day, 1-3 young, 10 per warren at
/// most, so a warren above its refuge refills in about a day; raptors (7 per pack, 1.6 days) and
/// bears (3 per den, 4 days) are slow, hence their small quotas. A hunt never leaves a territory
/// below <c>preyRefugePerTerritory + 1</c> animals (<see cref="EcosystemModel.ResolveHumanHunt"/>).
/// Tuning lives here only.
/// </summary>
public static class NPCHuntConfig
{
    // ───────── When ─────────

    /// <summary>Hunters set off between these hours (after waking up, before the working day).</summary>
    public const float DepartFromHour = 5.5f, DepartToHour = 8.5f;
    /// <summary>The hamlet hunts only when its food is below this level.</summary>
    public const float HuntBelowFoodLevel = 0.6f;
    /// <summary>Game hours spent away (drawn per party).</summary>
    public static readonly Vector2 AbsenceHours = new Vector2(2f, 4f);
    /// <summary>A hunter of the hamlet may still join a party this long after it formed (game minutes).</summary>
    public const float JoinWindowMinutes = 60f;
    /// <summary>Time skip: a dawn hunt of a skipped day is resolved at this hour.</summary>
    public const float AbstractHuntHour = 9f;

    // ───────── Where ─────────

    /// <summary>Territories farther than this from the hamlet fire are not hunted (m).</summary>
    public const float HuntRadius = 500f;
    /// <summary>The hunters walk this far along the way before they are out of sight (m).</summary>
    public const float OutOfSightDistance = 80f;

    // ───────── Hunter slots (HamletCapacity) ─────────

    /// <summary>Game counted around the hamlet fire for its hunter slots (m).</summary>
    public const float GameRadius = 250f;
    /// <summary>One hunter per this much weighted game.</summary>
    public const float GamePerHunter = 12f;
    /// <summary>Weight of the new day's count in the smoothed game (the rest is yesterday's).</summary>
    public const float GameSmoothing = 0.5f;
    /// <summary>A hamlet of this many residents or more keeps at least <see cref="BigHamletMinHunters"/>.</summary>
    public const int BigHamletResidents = 5;
    public const int BigHamletMinHunters = 2;

    public const string Source = "chasse";

    /// <summary>One game species for the hunters.</summary>
    public struct Game
    {
        public CreatureSpeciesId species;
        /// <summary>Hunters needed to try it at all.</summary>
        public int minParty;
        /// <summary>Chance a 3 h hunt kills anything.</summary>
        public float success;
        /// <summary>Animals killed on a success (inclusive).</summary>
        public Vector2Int catches;
        /// <summary>Hides per animal, for the hamlet's store.</summary>
        public float hides;
        /// <summary>Animals the whole colony may take per day (fractions add up over days).</summary>
        public float dailyQuota;
        /// <summary>Weight in the hamlet's standing game (herbivores only, HamletCapacity).</summary>
        public float gameWeight;

        /// <summary>Food portions per adult animal (a young one gives less): the player's butchering table (WeaponCatalog).</summary>
        public float Portions { get { HuntYield y = WeaponCatalog.YieldOf(species); return y != null ? y.portions : 0f; } }

        public HumanHuntOdds Odds => new HumanHuntOdds { success = success, minParty = minParty, catches = catches, referenceHours = 3f };
    }

    // Brachiosaurs are never game (invulnerable); the T-rex is for the player only.
    static readonly Game[] table =
    {
        new Game { species = CreatureSpeciesId.Rabbit, minParty = 1, success = 0.75f, catches = new Vector2Int(1, 3),
                   hides = 0.25f, dailyQuota = 6f, gameWeight = 1f },
        new Game { species = CreatureSpeciesId.Velociraptor, minParty = 3, success = 0.45f, catches = new Vector2Int(1, 1),
                   hides = 1f, dailyQuota = 1f, gameWeight = 0f },
        new Game { species = CreatureSpeciesId.Bear, minParty = 3, success = 0.4f, catches = new Vector2Int(1, 1),
                   hides = 2f, dailyQuota = 0.5f, gameWeight = 0f },
        // Slow herds that stand their ground: a party of two picks off one at the edge.
        new Game { species = CreatureSpeciesId.Protoceratops, minParty = 2, success = 0.6f, catches = new Vector2Int(1, 2),
                   hides = 1f, dailyQuota = 2f, gameWeight = 1.5f },
        // Big game: a large party, often in vain (the herd charges).
        new Game { species = CreatureSpeciesId.Triceratops, minParty = 4, success = 0.3f, catches = new Vector2Int(1, 1),
                   hides = 2f, dailyQuota = 0.3f, gameWeight = 0f },
        new Game { species = CreatureSpeciesId.Ankylosaurus, minParty = 5, success = 0.15f, catches = new Vector2Int(1, 1),
                   hides = 1f, dailyQuota = 0.1f, gameWeight = 0f },
    };

    public static bool TryGet(CreatureSpeciesId species, out Game game)
    {
        foreach (Game g in table)
            if (g.species == species) { game = g; return true; }
        game = default;
        return false;
    }

    public static Game[] All => table;
}
