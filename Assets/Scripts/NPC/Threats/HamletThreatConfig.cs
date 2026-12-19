/// <summary>
/// Tuning of the night raids on the hamlets (SPEC_menace_hameaux, user decisions of 2026-12-15).
/// Pure C# (no UnityEngine): shared with the headless balance simulation.
///
/// Balance target: about one raid that gets into the stores every 1 to 2 days in the whole world,
/// never draining a hamlet (ADR 0002 floor: 2 days of meals stay in store), see
/// <see cref="HamletThreatRules"/> and the console « menace bilan ».
/// </summary>
public static class HamletThreatConfig
{
    // ───────── When ─────────

    /// <summary>Game hour of the nightly draw (the villagers are asleep: no vigil any more).</summary>
    public const float RaidHour = 2.5f;
    /// <summary>Chance that some predator tries a hamlet tonight, before the hunger factor (one raid per night world-wide).</summary>
    public const float WorldAttemptChance = 1f;

    // ───────── Who and where ─────────

    /// <summary>A predator territory this close to the hamlet weighs fully; none past the far distance.</summary>
    public const float ProximityFullMeters = 450f, ProximityZeroMeters = 1000f;
    /// <summary>Weight of a bear territory against a raptor one (bears are fewer and less bold).</summary>
    public const float BearWeight = 0.6f;
    /// <summary>Weight of sated predators (hunger 0); hungry ones (hunger &gt;= HungerFull) weigh 1.</summary>
    public const float HungerFloorFactor = 0.7f, HungerFull = 0.6f;
    /// <summary>Scent of the stores: base + food level × weight, more if hides are drying.</summary>
    public const float ScentBase = 0.5f, ScentFood = 0.5f, ScentHides = 0.3f, HidesScentLevel = 0.3f;
    public const int RaptorPackMin = 2, RaptorPackMax = 3;

    // ───────── Guard (multiplies the chance a try gets into the stores) ─────────

    public const float FireGuard = 0.85f;       // the hamlet fire burns (it has firewood)
    public const float VigilGuard = 0.7f;       // the hamlet keeps a night watch (HamletNightWatch: a fit guard or hunter)
    public const float HunterGuard = 0.9f;      // per hunter home and fit...
    public const float MinHunterGuard = 0.7f;   // ...at most this much together
    public const float PalisadeGuard = 0.75f;    // a palisade faces the wild (PalisadedHamlets)

    // ───────── Respite ─────────

    /// <summary>Nights a hamlet is left alone after a raid (the predators remember the noise).</summary>
    public const int RespiteNightsAfterRaid = 5;
    /// <summary>Nights a hamlet is left alone after a try that failed (seen off by the fire or the hunters).</summary>
    public const int RespiteNightsAfterAttempt = 2;

    // ───────── Theft (never below the ADR 0002 floor) ─────────

    public const int RaptorFoodMin = 2, RaptorFoodMax = 3;
    public const int BearFoodMin = 2, BearFoodMax = 4;
    public const int BearHidesMin = 1, BearHidesMax = 2;
    /// <summary>A raid never takes more than this share of the food (or hides) in store.</summary>
    public const float MaxFoodShare = 0.15f, MaxHidesShare = 0.2f;
    /// <summary>Predator hunger relieved per stolen food portion (split over the pack).</summary>
    public const float HungerReliefPerPortion = 0.15f;

    // ───────── Injuries ─────────

    /// <summary>Chance a raid that got in leaves one villager bitten (never killed, ADR 0001).</summary>
    public const float InjuryChance = 0.2f;
    /// <summary>Rest of a bitten villager (game hours); the player's bandage halves what is left.</summary>
    public const float InjuryHours = 24f;
    public const float BandageHealFactor = 0.5f;
    /// <summary>Walking speed factor of a wounded villager.</summary>
    public const float InjuredPaceFactor = 0.7f;

    // ───────── Player ─────────

    /// <summary>No simulated raid on a hamlet the awake player is this close to (the live raid is lot M3).</summary>
    public const float LivePlayerRadius = 80f; 
    /// <summary>The player hears of a raid at once (toast) within this distance; else when he wakes up.</summary>
    public const float ToastRadius = 400f;
    /// <summary>A raptor or bear the player kills this close to a hamlet at night counts as a defence.</summary>
    public const float DefenceKillRadius = 200f;
    public const float NightStartHour = 20f, NightEndHour = 6f;

    // ───────── Palisades (decision 7: the most exposed hamlets) ─────────

    /// <summary>
    /// Hamlets with a palisade facing the wild, and the direction (x, z) it faces: the nearest raptor
    /// or bear territory of the default world (seed 1234, territories read from the saves of 2026-12-14).
    /// Ranking by distance to the nearest predator territory: L'Oratoire 446 m, poste de garde 503 m,
    /// Ancien labyrinthe 613 m, Temple 615 m. Placed by Tools/Claudius/World/Hamlet palisades - Place;
    /// the console « menace expo » prints the live ranking.
    /// </summary>
    public static readonly PalisadeSite[] PalisadedHamlets =
    {
        new PalisadeSite("L'Oratoire", 738f, -7f),
        new PalisadeSite("poste_de_garde", 738f, -7f),
        new PalisadeSite("Ancien labyrinthe", 738f, -7f),
    };

    public static bool HasPalisade(string zoneId)
    {
        if (zoneId == null) return false;
        foreach (PalisadeSite s in PalisadedHamlets) if (s.zoneId == zoneId) return true;
        return false;
    }
}

/// <summary>A palisaded hamlet and the point (x, z) its palisade faces.</summary>
public readonly struct PalisadeSite
{
    public readonly string zoneId;
    public readonly float threatX, threatZ;
    public PalisadeSite(string zoneId, float threatX, float threatZ) { this.zoneId = zoneId; this.threatX = threatX; this.threatZ = threatZ; }
}
