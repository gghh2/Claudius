using System;
using System.Collections.Generic;

/// <summary>How a shop item is restocked (<see cref="ShopStock"/>).</summary>
public enum ShopGoodKind
{
    /// <summary>Made from a hamlet resource: the restock draws on the shop's hamlet stores.</summary>
    Hamlet,
    /// <summary>Arrows, cartridges: a fixed restock (the smith's work, not modelled).</summary>
    Ammunition,
    /// <summary>Tools and gear (EquipmentCatalog): one on the shelf, one a day.</summary>
    Equipment,
    /// <summary>A flask of spring water: the well never runs dry, a fixed restock.</summary>
    Water,
    /// <summary>A service (the inn night): never runs out.</summary>
    Service,
    /// <summary>Anything else the catalogue made up (trinkets, cloth...): a small fixed restock.</summary>
    Other,
}

/// <summary>
/// The single table of the shop economy (Lot 4 of the NPC plan, SPEC_survie §1.11): which hamlet
/// resource a shop item is made of and how many store units one item is worth, what the player
/// can sell, and the fixed restocks. Matching is by words like <see cref="QuestStoreYield"/>
/// (accents, case and a plural « s » ignored), the first rule whose words all appear wins.
/// </summary>
public static class ShopGoods
{
    public struct Good
    {
        public ShopGoodKind kind;
        public HamletResource resource;   // Hamlet only
        public int units;                 // store units per item (Hamlet only)
    }

    struct Rule
    {
        public string[] words;
        public HamletResource resource;
        public int units;
    }

    // Specific first. Shop items AND what the player sells.
    static readonly Rule[] Rules =
    {
        R(HamletResource.Food, 6, "sac", "vivre"),
        R(HamletResource.Hides, 4, "peau", "ours"),        // a bear fur
        R(HamletResource.Food, 1, "viande"),
        R(HamletResource.Food, 1, "provision"),
        R(HamletResource.Food, 1, "ration"),
        R(HamletResource.Food, 1, "pain"),
        R(HamletResource.Food, 1, "galette"),
        R(HamletResource.Food, 1, "fromage"),
        R(HamletResource.Food, 1, "fruit"),
        R(HamletResource.Food, 1, "legume"),
        R(HamletResource.Food, 1, "poisson"),
        R(HamletResource.Food, 1, "racine"),
        R(HamletResource.Firewood, 1, "fagot"),
        R(HamletResource.Firewood, 1, "buche"),
        R(HamletResource.Firewood, 1, "bois"),
        R(HamletResource.Firewood, 1, "charbon"),
        R(HamletResource.Hides, 1, "peau"),
        R(HamletResource.Hides, 1, "cuir"),
        R(HamletResource.Hides, 1, "fourrure"),
        R(HamletResource.Herbs, 1, "infusion"),
        R(HamletResource.Herbs, 1, "tisane"),
        R(HamletResource.Herbs, 1, "herbe"),
        R(HamletResource.Herbs, 1, "onguent"),
        R(HamletResource.Herbs, 1, "baume"),
        R(HamletResource.Herbs, 1, "remede"),
        R(HamletResource.Herbs, 1, "plante"),
    };

    static Rule R(HamletResource res, int units, params string[] words) =>
        new Rule { words = words, resource = res, units = units };

    // ───────────────────────── Restock (per shop item) ─────────────────────────

    /// <summary>Herbs grow slowly: a herb shelf holds fewer and refills slower than other hamlet goods.</summary>
    const int HerbMaxOnShelf = 3, HerbRestockPerDay = 1;

    /// <summary>Items on a shelf at most for <paramref name="good"/> (herbs: <see cref="HerbMaxOnShelf"/>).</summary>
    public static int MaxOnShelf(Good good)
    {
        return good.kind == ShopGoodKind.Hamlet && good.resource == HamletResource.Herbs ? HerbMaxOnShelf : MaxOnShelf(good.kind);
    }

    /// <summary>Items coming back a day for <paramref name="good"/> (herbs: <see cref="HerbRestockPerDay"/>).</summary>
    public static int RestockPerDay(Good good)
    {
        return good.kind == ShopGoodKind.Hamlet && good.resource == HamletResource.Herbs ? HerbRestockPerDay : RestockPerDay(good.kind);
    }

    /// <summary>Items on a shelf at most, and how many come back a day, by kind (Hamlet: drawn from the stores).</summary>
    public static int MaxOnShelf(ShopGoodKind kind)
    {
        switch (kind)
        {
            case ShopGoodKind.Hamlet: return 6;
            case ShopGoodKind.Ammunition: return 30;
            case ShopGoodKind.Equipment: return 1;
            case ShopGoodKind.Water: return 6;
            case ShopGoodKind.Other: return 3;
            default: return int.MaxValue;
        }
    }

    public static int RestockPerDay(ShopGoodKind kind)
    {
        switch (kind)
        {
            case ShopGoodKind.Hamlet: return 3;
            case ShopGoodKind.Ammunition: return 15;
            case ShopGoodKind.Equipment: return 1;
            case ShopGoodKind.Water: return 4;
            case ShopGoodKind.Other: return 1;
            default: return 0;
        }
    }

    /// <summary>What a shop item is (equipment and catalogue ids first, then the word rules).</summary>
    public static Good Classify(string itemId)
    {
        if (EquipmentCatalog.IsEquipment(itemId) || WeaponCatalog.Get(itemId) != null) return new Good { kind = ShopGoodKind.Equipment };
        if (itemId == WeaponCatalog.Arrow || itemId == WeaponCatalog.Cartridge) return new Good { kind = ShopGoodKind.Ammunition };
        ConsumableDefinition c = ConsumableCatalog.Get(itemId);
        if (c != null && c.isService) return new Good { kind = ShopGoodKind.Service };
        if (itemId == ConsumableCatalog.SpringWater) return new Good { kind = ShopGoodKind.Water };
        if (TryResolve(itemId, out HamletResource res, out int units)) return new Good { kind = ShopGoodKind.Hamlet, resource = res, units = units };
        return new Good { kind = ShopGoodKind.Other };
    }

    // ───────────────────────── What the player sells ─────────────────────────

    /// <summary>One sale to a shop: what it is worth (credits at scarcity ×1.0) and what it adds to the hamlet stores.</summary>
    public struct Sale
    {
        /// <summary>False for a trophy: the shop keeps it, the stores do not change.</summary>
        public bool toStore;
        public HamletResource resource;
        /// <summary>Store units added (fractions accumulate in the store: a branch is half a unit of firewood).</summary>
        public float units;
        public int value;
    }

    // Sell values (credits, at scarcity ×1.0), calibrated on a hunting trip: 2 rabbits + 1 raptor
    // (2×2 + 4 portions, 2 rabbit hides, 1 claw) = 62 cr = about 2 days of trail rations (4 × 12 cr)
    // plus 5 arrows (2 cr). Not derived from catalogue prices, which the AI makes up.

    /// <summary>Raw meat, per portion, by species word (viande_crue_ + word). Grilled: × <see cref="CookedMeatFactor"/>.</summary>
    static readonly Dictionary<string, int> MeatValues = new Dictionary<string, int>
    {
        { "lapin", 3 }, { "raptor", 8 }, { "ours", 10 }, { "trex", 10 },
        { "protoceratops", 4 }, { "triceratops", 6 }, { "ankylosaure", 6 },
    };
    const int DefaultMeatValue = 4;
    const float CookedMeatFactor = 1.5f;

    /// <summary>Hides of the hunt, per item (they also feed the hamlet's hides store).</summary>
    static readonly Dictionary<string, int> HideValues = new Dictionary<string, int>
    {
        { "peau_lapin", 5 }, { "peau_ours", 45 }, { "peau_protoceratops", 9 },
    };

    /// <summary>Trophies (WeaponCatalog), per item: bought by the shop, no hamlet resource.</summary>
    static readonly Dictionary<string, int> TrophyValues = new Dictionary<string, int>
    {
        { "griffe_raptor", 8 }, { "dent_trex", 40 }, { "corne_triceratops", 20 }, { "plaque_ankylosaure", 15 },
    };

    struct MaterialSale { public HamletResource resource; public float units; public int value; }

    /// <summary>
    /// Gathered and crafted materials (Lots C1 / C2), exact: what they add to the stores and pay.
    /// A fagot is 4 branches = 2 firewood units. Fibre, flint and resin are not bought (craft only).
    /// </summary>
    static readonly Dictionary<string, MaterialSale> MaterialSales = new Dictionary<string, MaterialSale>
    {
        { MaterialCatalog.Branch, new MaterialSale { resource = HamletResource.Firewood, units = 0.5f, value = 1 } },
        { MaterialCatalog.Faggot, new MaterialSale { resource = HamletResource.Firewood, units = 2f, value = 5 } },
        { MaterialCatalog.Herbs, new MaterialSale { resource = HamletResource.Herbs, units = 1f, value = 4 } },
        { MaterialCatalog.Leather, new MaterialSale { resource = HamletResource.Hides, units = 2f, value = 14 } },
    };

    /// <summary>Any other wood, herbs, hides or food the player gathered, per store unit.</summary>
    static int UnitSellValue(HamletResource res)
    {
        switch (res)
        {
            case HamletResource.Food: return 4;
            case HamletResource.Firewood: return 3;
            case HamletResource.Hides: return 6;
            default: return 8;   // herbs
        }
    }

    /// <summary>
    /// What a shop with hamlet stores pays for <paramref name="itemId"/>: meat (raw or grilled, any
    /// species), hides, trophies, wood, herbs. Never equipment, ammunition, the fixed consumables, nor
    /// anything a shop has on its catalogue (no buy-here, sell-there loop). Quest items are filtered
    /// by the caller.
    /// </summary>
    public static bool TrySale(string itemId, out Sale sale)
    {
        sale = default(Sale);
        if (string.IsNullOrEmpty(itemId) || EquipmentCatalog.IsEquipment(itemId) || WeaponCatalog.Get(itemId) != null) return false;
        if (itemId == WeaponCatalog.Arrow || itemId == WeaponCatalog.Cartridge || itemId == WeaponCatalog.IronArrow) return false;

        if (MaterialSales.TryGetValue(itemId, out MaterialSale m))
        {
            sale = new Sale { toStore = true, resource = m.resource, units = m.units, value = m.value };
            return true;
        }
        if (MaterialCatalog.IsMaterial(itemId)) return false;   // fibre, flint, resin: craft only

        // Fish (SPEC_peche): 60-80 % of meat by weight, the grand dos-vert dear (a trophy that also feeds 3).
        if (FishCatalog.TrySale(itemId, out int fishValue, out float fishUnits))
        {
            sale = new Sale { toStore = true, resource = HamletResource.Food, units = fishUnits, value = fishValue };
            return true;
        }

        ConsumableDefinition c = ConsumableCatalog.Get(itemId);
        if (c != null)
        {
            if (!c.isPrefix) return false;   // trail rations, infusions: bought goods
            string word = itemId.Substring(c.id.Length);
            int raw = MeatValues.TryGetValue(word, out int v) ? v : DefaultMeatValue;
            bool cooked = c.id == ConsumableCatalog.CookedMeatPrefix;
            sale = new Sale { toStore = true, resource = HamletResource.Food, units = 1,
                              value = cooked ? Math.Max(1, (int)Math.Round(raw * CookedMeatFactor)) : raw };
            return true;
        }
        if (TrophyValues.TryGetValue(itemId, out int trophy))
        {
            sale = new Sale { toStore = false, value = trophy };
            return true;
        }
        if (!TryResolve(itemId, out HamletResource res, out int units)) return false;
        if (HideValues.TryGetValue(itemId, out int hide))
        {
            sale = new Sale { toStore = true, resource = res, units = units, value = hide };
            return true;
        }
        if (ShopStock.SoldByAnyShop(itemId)) return false;
        sale = new Sale { toStore = true, resource = res, units = units, value = UnitSellValue(res) * Math.Max(1, units) };
        return true;
    }

    /// <summary>True if a shop buys <paramref name="itemId"/> from the player (see <see cref="TrySale"/>).</summary>
    public static bool IsSellable(string itemId)
    {
        return TrySale(itemId, out _);
    }

    // ───────────────────────── Matching ─────────────────────────

    public static bool TryResolve(string itemId, out HamletResource resource, out int units)
    {
        resource = HamletResource.Food;
        units = 0;
        if (string.IsNullOrEmpty(itemId)) return false;
        List<string> tokens = ItemWords.Tokens(itemId);
        foreach (Rule rule in Rules)
        {
            if (!ItemWords.ContainsAll(tokens, rule.words)) continue;
            resource = rule.resource;
            units = rule.units;
            return true;
        }
        return false;
    }
}
