using System.Collections.Generic;
using UnityEngine;

/// <summary>Where a fish species lives (SPEC_peche §2), as factors of its capacity per kind of water.</summary>
public struct FishHabitat
{
    public float river, lake, reeds;
    /// <summary>Only in waters deeper than this (m); 0: any.</summary>
    public float minDepth;
    /// <summary>Only in waters wider than this (m²); 0: any.</summary>
    public float minArea;
}

/// <summary>One fish species of the planet (SPEC_peche §2). Data only; the stocks live in <see cref="FishStocks"/>.</summary>
public class FishSpecies
{
    public string id;               // snake_case: galet_gris
    public string displayName;      // « Galet-gris »
    public string plural;           // « galets-gris » (day log)
    public string description;      // French, short
    public float kg;
    /// <summary>Food portions one fish is worth (the grand dos-vert: 3).</summary>
    public int portions = 1;
    public FishHabitat habitat;
    /// <summary>Capacity of a water for this species, × the water's base capacity (<see cref="FishCatalog.BaseCapacity"/>).</summary>
    public float capacityFactor = 1f;
    /// <summary>Logistic growth rate per game day (SPEC_peche §3.2).</summary>
    public float growthPerDay = FishCatalog.DefaultGrowth;
    /// <summary>How much the line and the spear favour it.</summary>
    public float lineBias = 1f, spearBias = 1f;
    /// <summary>Sell value of one raw fish (credits at scarcity ×1.0); grilled × <see cref="FishCatalog.CookedFactor"/>.</summary>
    public int rawValue;
    /// <summary>Breaks a simple line (<see cref="FishCatalog.SimpleLineBreakChance"/>).</summary>
    public bool breaksWeakLine;
    /// <summary>Hours it bites best (<see cref="FishCatalog.HourFactor"/>).</summary>
    public FishHours hours;
    public string rawIcon = "Icon_FishRaw", cookedIcon = "Icon_FishCooked";

    public string RawId => FishCatalog.RawPrefix + id;
    public string CookedId => FishCatalog.CookedPrefix + id;
}

/// <summary>When a species bites best.</summary>
public enum FishHours { Day, MorningEvening, Night, Dusk, AllDay }

/// <summary>
/// The fishing data (SPEC_peche, « Décisions de l'utilisateur » 2026-12-15): five species, the items
/// they give (poisson_cru_&lt;id&gt;, poisson_grille_&lt;id&gt;, poisson_seche), the gear (lines, fish spear,
/// hooks, bait) and the tuning of the player's catch. Same shape as the other catalogues; tune here only.
/// The consumables are generated into <see cref="ConsumableCatalog"/> (exact ids, per species).
/// </summary>
public static class FishCatalog
{
    public const string RawPrefix = "poisson_cru_";
    public const string CookedPrefix = "poisson_grille_";
    public const string Dried = "poisson_seche";

    // Gear (EquipmentCatalog: the lines and the spear; WeaponCatalog item: the hooks; MaterialCatalog: the bait).
    public const string Line = "ligne_de_peche";
    public const string StrongLine = "ligne_renforcee";
    public const string FishSpear = "foene";
    public const string Hooks = "hamecons";
    public const string Bait = "appat";

    public const string GreenBack = "grand_dos_vert";
    /// <summary>
    /// "Deep" water for the grand dos-vert (SPEC_peche says &gt; 2 m, but the terrain floor stops the
    /// world's water at 1.5 m: the deepest beds count as deep).
    /// </summary>
    public const float DeepWater = 1.4f;

    /// <summary>Default logistic growth per game day.</summary>
    public const float DefaultGrowth = 0.35f;
    /// <summary>A stock never falls below this share of its capacity (refuges).</summary>
    public const float FloorShare = 0.15f;
    /// <summary>Grilled fish sells for this much more than raw.</summary>
    public const float CookedFactor = 1.5f;
    /// <summary>A simple line breaks on a big fish this often (the hook is lost).</summary>
    public const float SimpleLineBreakChance = 0.7f;
    /// <summary>Bait: the chance of a bite × this, once per cast.</summary>
    public const float BaitFactor = 1.3f;
    /// <summary>Spear catch: N/K × this, × <see cref="HuntingSpearFactor"/> with the hunting spear instead of the fish spear.</summary>
    public const float SpearChance = 0.5f;
    public const float HuntingSpearFactor = 0.6f;

    // Nutrition: a grilled portion feeds ~70 % of a grilled meat portion (40, the rabbit's).
    public const float GrilledSatiety = 28f, GrilledHealth = 3f;
    public const float RawSatiety = 10f, RawNausea = 0.25f;   // raw fish: same rule as raw meat
    public const float DriedSatiety = 25f;

    static readonly List<FishSpecies> species = new List<FishSpecies>
    {
        new FishSpecies
        {
            id = "galet_gris", displayName = "Galet-gris", plural = "galets-gris", kg = 0.3f, rawValue = 2,
            description = "Poisson de fond plat, tacheté comme un caillou. Rivières et gués ; le plus facile.",
            habitat = new FishHabitat { river = 1f, lake = 0.4f, reeds = 0.3f }, hours = FishHours.Day,
            lineBias = 1f, spearBias = 1.5f,
        },
        new FishSpecies
        {
            id = "ecaille_cuivre", displayName = "Écaille-cuivre", plural = "écailles-cuivre", kg = 0.8f, rawValue = 3,
            description = "Argenté à reflets cuivrés, il vit en bancs dans l'eau libre des lacs et pique en surface.",
            habitat = new FishHabitat { river = 0.2f, lake = 1f, reeds = 0.4f }, hours = FishHours.MorningEvening,
            lineBias = 1.2f, spearBias = 0.5f,
        },
        new FishSpecies
        {
            id = "barbe_lune", displayName = "Barbe-lune", plural = "barbes-lune", kg = 1.2f, rawValue = 3,
            description = "Poisson-chat des eaux calmes et vaseuses ; ses barbillons pâles luisent faiblement la nuit.",
            habitat = new FishHabitat { river = 0f, lake = 0.5f, reeds = 1f }, hours = FishHours.Night,
            capacityFactor = 0.5f, lineBias = 1f, spearBias = 0.6f,
        },
        new FishSpecies
        {
            id = "anguille_roseau", displayName = "Anguille des roseaux", plural = "anguilles des roseaux", kg = 1f, rawValue = 3,
            description = "Longue anguille vert olive des roselières ; elle se prend surtout à la foëne, au crépuscule.",
            habitat = new FishHabitat { river = 0.1f, lake = 0f, reeds = 1f }, hours = FishHours.Dusk,
            capacityFactor = 0.6f, lineBias = 0.4f, spearBias = 2f,
        },
        new FishSpecies
        {
            id = GreenBack, displayName = "Grand dos-vert", plural = "grands dos-vert", kg = 4f, rawValue = 20, portions = 3,
            description = "Un poisson lourd au dos vert mousse, des eaux profondes. Il casse les lignes faibles. Un trophée.",
            habitat = new FishHabitat { river = 0.5f, lake = 1f, reeds = 0f, minDepth = DeepWater, minArea = 10000f }, hours = FishHours.AllDay,
            capacityFactor = 0.06f, growthPerDay = 0.1f, lineBias = 1f, spearBias = 0f, breaksWeakLine = true,
            rawIcon = "Icon_FishTrophy", cookedIcon = "Icon_FishCooked",
        },
    };

    public static IReadOnlyList<FishSpecies> Species => species;

    public static FishSpecies Get(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        for (int i = 0; i < species.Count; i++)
            if (species[i].id == id) return species[i];
        return null;
    }

    /// <summary>Species of a raw or grilled fish item id, or null.</summary>
    public static FishSpecies OfItem(string itemId)
    {
        if (string.IsNullOrEmpty(itemId)) return null;
        if (itemId.StartsWith(RawPrefix, System.StringComparison.Ordinal)) return Get(itemId.Substring(RawPrefix.Length));
        if (itemId.StartsWith(CookedPrefix, System.StringComparison.Ordinal)) return Get(itemId.Substring(CookedPrefix.Length));
        return null;
    }

    public static bool IsRawFish(string itemId) => itemId != null && itemId.StartsWith(RawPrefix, System.StringComparison.Ordinal);
    public static bool IsCookedFish(string itemId) => itemId != null && itemId.StartsWith(CookedPrefix, System.StringComparison.Ordinal);
    public static bool IsFish(string itemId) => OfItem(itemId) != null || itemId == Dried;

    /// <summary>
    /// Base capacity of a water from its area (m²): a small pond ≈ 25, a big lake ≈ 120 (the galet-gris
    /// at factor 1, SPEC_peche §3.2).
    /// </summary>
    public static float BaseCapacity(float areaM2) => Mathf.Clamp(25f + (areaM2 - 1000f) / 300f, 25f, 120f);

    /// <summary>Capacity of <paramref name="s"/> in a water (0: absent).</summary>
    public static int Capacity(FishSpecies s, FishWater w)
    {
        if (s == null || w == null) return 0;
        if (s.habitat.minDepth > 0f && w.maxDepth < s.habitat.minDepth) return 0;
        if (s.habitat.minArea > 0f && w.area < s.habitat.minArea) return 0;
        float h = w.reeds ? Mathf.Max(s.habitat.reeds, w.kind == FishWaterKind.River ? s.habitat.river : s.habitat.lake)
                          : (w.kind == FishWaterKind.River ? s.habitat.river : s.habitat.lake);
        if (h <= 0f) return 0;
        int k = Mathf.RoundToInt(BaseCapacity(w.area) * h * s.capacityFactor);
        if (s.id == GreenBack) k = Mathf.Max(k, 2);   // a deep water always hides a couple
        return k >= 2 ? k : 0;
    }

    /// <summary>How well <paramref name="s"/> bites at <paramref name="hour"/> (0.2 to 1).</summary>
    public static float HourFactor(FishSpecies s, float hour)
    {
        if (s == null) return 0f;
        switch (s.hours)
        {
            case FishHours.Day: return hour >= 7f && hour < 19f ? 1f : 0.3f;
            case FishHours.MorningEvening: return hour >= 5f && hour < 10f || hour >= 17f && hour < 21f ? 1f : 0.35f;
            case FishHours.Night: return hour >= 20f || hour < 5f ? 1f : 0.2f;
            case FishHours.Dusk: return hour >= 18f && hour < 22f || hour >= 4f && hour < 7f ? 1f : 0.35f;
            default: return 0.6f;
        }
    }

    /// <summary>« Galet-gris (cru) » / « Galet-gris (grillé) » / « Poisson séché »; null if not a fish item.</summary>
    public static string DisplayName(string itemId)
    {
        if (itemId == Dried) return "Poisson séché";
        FishSpecies s = OfItem(itemId);
        if (s == null) return null;
        return s.displayName + (IsRawFish(itemId) ? " (cru)" : " (grillé)");
    }

    /// <summary>The consumables of the fish (two per species, plus the dried fish), for <see cref="ConsumableCatalog"/>.</summary>
    public static IEnumerable<ConsumableDefinition> Consumables()
    {
        foreach (FishSpecies s in species)
        {
            // Never on a shop shelf (craftOnly): the player catches them, the shops buy them (ShopGoods.TrySale).
            yield return new ConsumableDefinition(s.RawId, s.displayName + " (cru)",
                s.description + " Mieux vaut le griller au feu.", s.rawValue, s.rawIcon)
                { satiety = RawSatiety * s.portions, nauseaChance = RawNausea, craftOnly = true };
            yield return new ConsumableDefinition(s.CookedId, s.displayName + " (grillé)",
                "Grillé au feu de bois." + (s.portions > 1 ? " De quoi nourrir trois personnes." : ""),
                Mathf.RoundToInt(s.rawValue * CookedFactor), s.cookedIcon)
                { satiety = GrilledSatiety * s.portions, health = GrilledHealth * s.portions, craftOnly = true };
        }
        yield return new ConsumableDefinition(Dried, "Poisson séché",
            "Filets de poisson fumés au feu : ils se gardent longtemps.", 4, "Icon_FishDried")
            { satiety = DriedSatiety, hydration = -5f, craftOnly = true };
    }

    /// <summary>What a shop pays for a fish item (credits at scarcity ×1.0) and the store units it adds; false if not fish.</summary>
    public static bool TrySale(string itemId, out int value, out float units)
    {
        value = 0;
        units = 0f;
        if (itemId == Dried) { value = 4; units = 1f; return true; }
        FishSpecies s = OfItem(itemId);
        if (s == null) return false;
        value = IsCookedFish(itemId) ? Mathf.Max(1, Mathf.RoundToInt(s.rawValue * CookedFactor)) : s.rawValue;
        units = s.portions;
        return true;
    }
}
