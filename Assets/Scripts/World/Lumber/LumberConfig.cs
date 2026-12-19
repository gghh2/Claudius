using UnityEngine;

/// <summary>
/// Tuning of the woodcutting (SPEC_bucheronnage), in one place, like <see cref="ChoreYield"/>. Adapted from the
/// user's Kingdoms project (TreeConfig, LumberjackConfig): only adult trees are felled, one feller reserves a
/// tree, the stump waits then a young tree grows back to an adult that can be felled again; all in game time.
/// Game time runs 1 game minute per real second at the default clock (a game day = 24 real minutes).
/// </summary>
public static class LumberConfig
{
    // ───────── Which trees ─────────

    /// <summary>Terrain tree prototypes that can be felled (prefab name prefix; the baked « _TR » copies match too).</summary>
    public static readonly string[] FellablePrefixes = { "RealTree_", "JunglePalm", "JungleTreeFern" };
    /// <summary>Adults only, no giant: instance height scale in this range.</summary>
    public const float MinHeightScale = 0.6f, MaxHeightScale = 1.35f;
    /// <summary>Trunk taller than this (m): left standing (a giant, whatever its prototype).</summary>
    public const float MaxTreeHeight = 24f;

    /// <summary>Keep-outs: from a house (m), from the hamlet's gathering point (m), from a path's centre line (m).</summary>
    public const float HouseClearance = 22f, HamletClearance = 40f, PathClearance = 7f;
    /// <summary>The fallen tree's tip must stay this far from a path (m), and the fall line clear of any solid thing.</summary>
    public const float TipPathClearance = 3f;
    /// <summary>Ring around home where a woodcutter looks for a tree (m).</summary>
    public const float SearchMin = 25f, SearchMax = 150f;
    /// <summary>Forest edge only (BUG-20261218-140632): the tree's foot this close to a path (m), the way in from the
    /// path walkable (no wall of trunks or rocks across it, <see cref="ApproachStep"/> apart).</summary>
    public const float MaxFromPath = 30f, ApproachStep = 1.5f;

    // ───────── Quotas (no clear-cutting) ─────────

    /// <summary>A new tree is felled only while the hamlet's firewood (stores + billets lying) is under this level.</summary>
    public const float FellBelowLevel = 0.8f;
    /// <summary>At most this many trees felled per hamlet and game day.</summary>
    public const int MaxTreesPerHamletPerDay = 2;
    /// <summary>A reserved tree nobody worked on for this long (game minutes) is free again.</summary>
    public const float ReservationMinutes = 36f * 60f;

    // ───────── Work ─────────

    /// <summary>Axe work to fell (game minutes per decimetre of trunk diameter), and its bounds.</summary>
    public const float ChopMinutesPerDm = 14f, MinChopMinutes = 40f, MaxChopMinutes = 180f;
    /// <summary>Work to cut one billet off the trunk (game minutes per decimetre of diameter), and its floor.</summary>
    public const float BuckMinutesPerDm = 3f, MinBuckMinutes = 10f;
    /// <summary>Length of a billet (m) and the count bounds per tree.</summary>
    public const float BilletLength = 1.2f;
    public const int MinBillets = 2, MaxBillets = 8;
    /// <summary>A billet's radius is capped (the big trunks are split lengthwise to be carried).</summary>
    public const float MaxBilletRadius = 0.17f, MinBilletRadius = 0.07f;
    /// <summary>Firewood units of a billet brought to the hamlet (≈ 9 for a 6-billet tree, about a day of the old chore).</summary>
    public const float FirewoodPerBillet = 1.5f;
    public const string DeliverySource = "bûcheronnage : bille apportée";
    /// <summary>Wood density for the billet's weight (kg/m³, green tropical hardwood).</summary>
    public const float WoodDensity = 650f;

    /// <summary>Usable trunk (bole) as a share of the tree's height, by prototype family.</summary>
    public static float BoleShare(string prefabName)
    {
        if (prefabName.StartsWith("JunglePalm", System.StringComparison.Ordinal)) return 0.75f;
        if (prefabName.StartsWith("JungleTreeFern", System.StringComparison.Ordinal)) return 0.65f;
        return 0.5f;
    }

    // ───────── Fall ─────────

    /// <summary>Cut height above the ground (m): the stump's height.</summary>
    public const float StumpHeight = 0.45f;
    /// <summary>Starting lean of the fall (degrees) and a small rebound at the impact.</summary>
    public const float FallStartDeg = 2.5f, FallRebound = 0.12f;
    /// <summary>Crushing damage of a falling trunk to the player (health points, scaled by the trunk's diameter in dm / 4).</summary>
    public const float CrushDamage = 35f;
    /// <summary>Feller's warning: waits this long when someone stands in the fall line, this many times, then fells anyway.</summary>
    public const float WarnSeconds = 4f;
    public const int WarnTries = 3;
    public const string WarnLine = "Attention, l'arbre va tomber ! Écartez-vous !";

    // ───────── Regrowth (game days) ─────────

    /// <summary>The stump stays this long, then a young tree comes out at the same place.</summary>
    public const float StumpDays = 3f;
    /// <summary>Growth by stages of scale (share of the adult's), each lasting <see cref="StageDays"/>; then adult again.</summary>
    public static readonly float[] SaplingStages = { 0.15f, 0.35f, 0.6f, 0.85f };
    public const float StageDays = 2f;
    /// <summary>A trunk never bucked rots away (disappears) this long after the fall.</summary>
    public const float AbandonedTrunkDays = 5f;
    /// <summary>World refresh of the stages (real seconds).</summary>
    public const float RefreshSeconds = 5f;

    // ───────── Terrain collider ─────────

    /// <summary>
    /// The tile's TerrainCollider reads the run-time copy too, so a felled tree loses its trunk capsule (one height
    /// field rebuild per tile, the first time a tree of it falls). False: the capsule stays where the stump is.
    /// </summary>
    public const bool SwapTerrainCollider = true;

    public const float MinutesPerDay = 24f * 60f;

    // ───────── Player (SPEC_bucheronnage §6) ─────────

    /// <summary>
    /// Owner id of the player's jobs (reservation, billets). One player today; in co-op each player gets its own id
    /// (ADR 0003): only <see cref="PlayerLumber.OwnerId"/> reads it.
    /// </summary>
    public const string PlayerOwner = "joueur";
    /// <summary>Reach of the axe and of the hands (m, from the player to the trunk's surface or the billet).</summary>
    public const float PlayerReach = 1.6f;
    /// <summary>With a billet on the shoulder: walking speed factor; no sprint, no jump.</summary>
    public const float ShoulderSpeedFactor = 0.65f;
    /// <summary>A woodpile this close (m) takes the billet (« Déposer au tas de bois »).</summary>
    public const float PlayerDepositReach = 3.5f;
    /// <summary>A woodpile belongs to the hamlet whose centre is this close (m).</summary>
    public const float WoodpileHamletRadius = 150f;
    /// <summary>Axe and its weight (kg): sold by the smiths (EquipmentCatalog).</summary>
    public const string AxeId = "hache_de_bucheron";
    public const float AxeKg = 1.8f;

    /// <summary>Weight (kg) of a billet of this radius and length.</summary>
    public static float BilletKg(float radius, float length) => Mathf.PI * radius * radius * length * WoodDensity;
}
