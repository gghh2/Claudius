using System.Collections.Generic;
using UnityEngine;

/// <summary>A raw or worked material (inventory item, id = InventoryItem.itemName). Data only.</summary>
public class MaterialDefinition
{
    public string id;            // snake_case
    public string displayName;   // French
    public string description;   // French, short
    public string iconName;      // ItemIconLibrary sprite (the UI agent provides the PNG)

    public MaterialDefinition(string id, string displayName, string description, string iconName)
    {
        this.id = id;
        this.displayName = displayName;
        this.description = description;
        this.iconName = iconName;
    }
}

/// <summary>What a gather node gives (Lot C1, SPEC_survie §2.1 « P3b »).</summary>
public enum GatherKind : byte { Branch = 0, Fibre = 1, Flint = 2, Herbs = 3, Resin = 4 }

/// <summary>How a gather kind yields and grows back. Data only.</summary>
public class GatherDefinition
{
    public GatherKind kind;
    public string itemId;
    public int minYield, maxYield;
    /// <summary>Game hours before an emptied node gives again (monotonic game time).</summary>
    public float regrowHours;
    public string verb;          // « Ramasser des branches »
    /// <summary>Only seen and gathered at night (the glowing herbs, BUG-20261215-093800): see <see cref="MaterialCatalog.IsNight"/>.</summary>
    public bool nightOnly;

    public GatherDefinition(GatherKind kind, string itemId, int minYield, int maxYield, float regrowHours, string verb)
    {
        this.kind = kind;
        this.itemId = itemId;
        this.minYield = minYield;
        this.maxYield = maxYield;
        this.regrowHours = regrowHours;
        this.verb = verb;
    }
}

/// <summary>
/// Materials of the craft (Lots C1 / C2): what the gather nodes give (branche, fibre_vegetale,
/// silex, herbes_medicinales, resine) and what the workbenches make that is neither food nor
/// equipment (cuir, fagots_de_bois). Same shape as the other catalogues (<see cref="ConsumableCatalog"/>,
/// <see cref="EquipmentCatalog"/>, <see cref="WeaponCatalog"/>); <see cref="ItemInfo"/> reads the
/// descriptions, <see cref="ConsumableCatalog.DisplayName"/> the names. Tune the gathering here only.
/// </summary>
public static class MaterialCatalog
{
    public const string Branch = "branche";
    public const string Fibre = "fibre_vegetale";
    public const string Flint = "silex";
    public const string Herbs = "herbes_medicinales";
    public const string Resin = "resine";
    public const string Leather = "cuir";
    public const string Faggot = "fagots_de_bois";

    /// <summary>Seconds E is held to gather a node (same action as butchering, kneeling).</summary>
    public const float GatherSeconds = 2.5f;

    static readonly List<MaterialDefinition> all = new List<MaterialDefinition>
    {
        new MaterialDefinition(Branch, "Branche", "Bois mort tombé : à fagoter, ou pour des flèches et une lance.", "Icon_Branch"),
        new MaterialDefinition(Fibre, "Fibre végétale", "Fibres de liane et de fougère, tressables : liens, bandages.", "Icon_Fiber"),
        new MaterialDefinition(Flint, "Silex", "Éclat de pierre dure, tranchant une fois taillé : pointes de flèche et de lance.", "Icon_FlintStone"),
        new MaterialDefinition(Herbs, "Herbes médicinales", "Plantes basses et lumineuses qui soignent : cataplasmes, infusions. On ne les trouve que la nuit, quand elles brillent (de 19 h à 6 h).", "Icon_Herbs"),
        new MaterialDefinition(Resin, "Résine", "Sève durcie de certains troncs : colle et poix.", "Icon_Resin"),
        new MaterialDefinition(Leather, "Cuir tanné", "Peaux tannées au séchoir du hameau : la base des pièces de cuir.", "Icon_Leather"),
        new MaterialDefinition(Faggot, "Fagot de bois", "Quatre branches liées : de quoi nourrir un feu une soirée.", "Icon_Firewood"),
        // Fishing (SPEC_peche §4.1): optional, one per cast, the fish bite sooner.
        new MaterialDefinition(FishCatalog.Bait, "Appât", "Morceaux de viande crue : le poisson mord plus vite (un par lancer).", "Icon_MeatRaw"),
    };

    static readonly GatherDefinition[] gathers =
    {
        new GatherDefinition(GatherKind.Branch, Branch, 1, 3, 24f, "Ramasser des branches"),
        new GatherDefinition(GatherKind.Fibre, Fibre, 1, 3, 18f, "Arracher des fibres"),
        new GatherDefinition(GatherKind.Flint, Flint, 1, 2, 72f, "Ramasser du silex"),
        new GatherDefinition(GatherKind.Herbs, Herbs, 1, 2, 36f, "Cueillir des herbes lumineuses") { nightOnly = true },
        new GatherDefinition(GatherKind.Resin, Resin, 1, 1, 48f, "Récolter de la résine"),
    };

    /// <summary>Night for the night-only gathering (glowing herbs): from <see cref="NightStartHour"/> to <see cref="NightEndHour"/>.</summary>
    public const float NightStartHour = 19f, NightEndHour = 6f;

    /// <summary>
    /// The game clock is between <see cref="NightStartHour"/> and <see cref="NightEndHour"/> (dusk to dawn,
    /// where <see cref="WorldDaylight.Night"/> is past half). Clock hours, so a time skip lands on a clear answer.
    /// No clock: day.
    /// </summary>
    public static bool IsNight
    {
        get
        {
            if (GameClock.Instance == null) return false;
            float h = GameClock.Instance.HourOfDay;
            return h >= NightStartHour || h < NightEndHour;
        }
    }

    /// <summary>Can a node of <paramref name="def"/> be seen and gathered at this hour?</summary>
    public static bool InSeason(GatherDefinition def) => def != null && (!def.nightOnly || IsNight);

    public static IReadOnlyList<MaterialDefinition> All => all;
    public static int GatherKindCount => gathers.Length;

    public static MaterialDefinition Get(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        for (int i = 0; i < all.Count; i++)
            if (all[i].id == id) return all[i];
        return null;
    }

    public static bool IsMaterial(string id) => Get(id) != null;

    public static GatherDefinition Gather(GatherKind kind)
    {
        int i = (int)kind;
        return i >= 0 && i < gathers.Length ? gathers[i] : null;
    }

    public static Sprite IconFor(string id)
    {
        MaterialDefinition d = Get(id);
        return d != null ? ItemIconLibrary.Get(d.iconName) : null;
    }
}
