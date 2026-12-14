using System.Collections.Generic;
using UnityEngine;

/// <summary>Something the player eats or drinks (an inventory item, id = InventoryItem.itemName). Data only.</summary>
public class ConsumableDefinition
{
    public string id;             // snake_case; for meat, the prefix (viande_crue_ + species)
    public string displayName;    // French
    public string description;    // French, short, shown in the shop
    public int basePrice;         // credits, before the per-shop +/-10 %
    public float satiety, hydration, energy, health;
    /// <summary>Chance of nausea (hydration -15, health -5) when eaten.</summary>
    public float nauseaChance;
    public string iconName;       // ItemIconLibrary sprite
    public string[] sellerRoleKeywords;
    /// <summary>A paid service, not eaten (the inn bed): no « Consommer » button.</summary>
    public bool isService;
    /// <summary>Id is a prefix (meat of any species).</summary>
    public bool isPrefix;

    public ConsumableDefinition(string id, string displayName, string description, int basePrice, string iconName,
        params string[] sellerRoleKeywords)
    {
        this.id = id;
        this.displayName = displayName;
        this.description = description;
        this.basePrice = basePrice;
        this.iconName = iconName;
        this.sellerRoleKeywords = sellerRoleKeywords;
    }
}

/// <summary>
/// Static table of food, drink and paid services (SPEC_survie §2.2), same shape as
/// <see cref="EquipmentCatalog"/>. Effects are applied by <see cref="PlayerVitals.Consume"/>.
/// Meat (P3, from skinning) is matched by prefix: viande_crue_raptor, viande_grillee_lapin...
/// </summary>
public static class ConsumableCatalog
{
    public const string TrailRations = "provisions_de_route";
    public const string SpringWater = "eau_de_source";
    public const string TonicInfusion = "infusion_tonique";
    public const string RawMeatPrefix = "viande_crue_";
    public const string CookedMeatPrefix = "viande_grillee_";
    /// <summary>A night in an inn bed (10 cr): sleeping near the innkeeper uses it, Shelter quality.</summary>
    public const string InnNight = "nuit_a_l_auberge";

    /// <summary>The tonic infusion gives energy at most this many times per game day.</summary>
    public const int TonicPerDay = 2;

    static readonly string[] FoodSellers =
    {
        "auberg", "tavern", "cuisin", "boulang", "epici", "épici", "marchand", "negociant", "négociant",
        "colporteu", "fermi", "eleveu", "éleveu", "boucher", "chasseu", "pecheu", "pêcheu"
    };

    static readonly string[] InnKeepers = { "auberg", "tavern", "hôte", "hote", "intendant", "logeu" };

    static readonly List<ConsumableDefinition> all = new List<ConsumableDefinition>
    {
        new ConsumableDefinition(TrailRations, "Provisions de route",
            "Pain dur, viande séchée et fruits secs : de quoi tenir une demi-journée.", 12, "Icon_Ration", FoodSellers)
            { satiety = 35f, hydration = -5f },
        new ConsumableDefinition(SpringWater, "Flasque d'eau de source",
            "Une flasque d'eau claire, bonne à boire.", 6, "Icon_Flask", FoodSellers)
            { hydration = 40f },
        new ConsumableDefinition(TonicInfusion, "Infusion tonique",
            "Herbes amères en sachet : chasse la fatigue un moment.", 15, "Icon_Flask",
            "herbori", "apothicai", "guerisseu", "guérisseu", "medecin", "médecin", "druide", "auberg", "tavern")
            { energy = 20f },
        new ConsumableDefinition(RawMeatPrefix, "Viande crue",
            "Mieux vaut la cuire au feu.", 6, "Icon_MeatRaw", "boucher", "chasseu")
            { satiety = 15f, nauseaChance = 0.25f, isPrefix = true },
        new ConsumableDefinition(CookedMeatPrefix, "Viande grillée",
            "Grillée au feu de bois, nourrissante.", 14, "Icon_MeatCooked", "boucher", "chasseu", "auberg", "tavern")
            { satiety = 40f, health = 5f, isPrefix = true },
        new ConsumableDefinition(InnNight, "Nuit à l'auberge",
            "Un lit pour la nuit, près de l'aubergiste. Dormez (H) sur place.", 10, "Icon_Bed", InnKeepers)
            { isService = true },
    };

    public static IReadOnlyList<ConsumableDefinition> All { get { return all; } }

    /// <summary>Definition of an item id (meat by prefix), or null.</summary>
    public static ConsumableDefinition Get(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        for (int i = 0; i < all.Count; i++)
        {
            ConsumableDefinition d = all[i];
            if (d.isPrefix ? id.StartsWith(d.id, System.StringComparison.Ordinal) : d.id == id) return d;
        }
        return null;
    }

    /// <summary>Eaten or drunk from the inventory (not the inn night).</summary>
    public static bool IsEdible(string id)
    {
        ConsumableDefinition d = Get(id);
        return d != null && !d.isService;
    }

    /// <summary>Lost in the death bag: everything edible (food, water, meat).</summary>
    public static bool GoesInDeathBag(string id) { return IsEdible(id); }

    public static Sprite IconFor(string id)
    {
        ConsumableDefinition d = Get(id);
        return d != null ? ItemIconLibrary.Get(d.iconName) : null;
    }

    /// <summary>
    /// « Viande crue (raptor) » for viande_crue_raptor; the display name otherwise; for any other
    /// item, the hunting catalogue (« Flèche », « Peau d'ours ») then FormatName.
    /// </summary>
    public static string DisplayName(string id)
    {
        ConsumableDefinition d = Get(id);
        if (d == null) return WeaponCatalog.DisplayName(id) ?? TextFormatter.FormatName(id); // ammunition, trophies (P3)
        if (!d.isPrefix || id.Length <= d.id.Length) return d.displayName;
        return d.displayName + " (" + id.Substring(d.id.Length).Replace('_', ' ') + ")";
    }

    /// <summary>Shop items: the fixed ids only (meat comes from hunting, P3).</summary>
    public static bool IsStockable(ConsumableDefinition d) { return !d.isPrefix; }
}
