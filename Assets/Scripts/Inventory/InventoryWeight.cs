using System.Collections.Generic;
using UnityEngine;

/// <summary>Load level of the bag (<see cref="InventoryWeight.LoadOf"/>).</summary>
public enum LoadLevel { Normal, Overloaded, TooHeavy }

/// <summary>
/// Weight and capacity of what the player carries (F7 230645, user decision « option A »): the bag holds
/// <see cref="BagCapacity"/> kg, the back basket (hotte) raises it to <see cref="BasketCapacity"/> kg. A pack beast
/// carries in its own baskets (DomesticAnimal.Pack.cs, user decision of 2026-12-16): it no longer adds to the bag.
///   - over 100 % (<see cref="LoadLevel.Overloaded"/>): walk −25 %, no sprint, the needs drain as when exerting
///     (<see cref="PlayerVitals"/>);
///   - over <see cref="BlockRatio"/> (130 %, <see cref="LoadLevel.TooHeavy"/>): nothing more is taken — gathering
///     and buying are refused, anything else given goes on the ground in front of the player
///     (<see cref="GroundItem"/>, <see cref="PlayerInventory.AddItem(string,int,string,string)"/>).
/// Everything is computed from the player's own inventory and equipment: no state, no save data, no singleton.
/// One table of weights (kg), tuned here only (<see cref="Table"/>); the ids of the catalogues are read for
/// their families (meat, fish, arrows) and the AI-made items fall back on their shop category
/// (<see cref="ShopGoods.Classify"/>). Credits weigh nothing; owned equipment counts, the flask with its water.
/// </summary>
public static class InventoryWeight
{
    public const float BagCapacity = 20f;
    public const float BasketCapacity = 45f;
    public const float BlockRatio = 1.3f;
    /// <summary>Overloaded: walking speed factor (<see cref="PlayerVitals.SpeedFactor"/>).</summary>
    public const float OverloadSpeedFactor = 0.75f;

    /// <summary>Flask: the leather empty, and each draught of water (3 draughts = full, 1.2 kg).</summary>
    const float FlaskEmpty = 0.4f, FlaskPerCharge = 0.27f;
    /// <summary>A quest item, a note: unknown things of the story.</summary>
    const float QuestItem = 0.5f, Readable = 0.02f;

    static readonly Dictionary<string, float> Table = new Dictionary<string, float>
    {
        // Materials
        { MaterialCatalog.Branch, 0.5f }, { MaterialCatalog.Fibre, 0.05f }, { MaterialCatalog.Flint, 0.3f },
        { MaterialCatalog.Herbs, 0.05f }, { MaterialCatalog.Resin, 0.1f }, { MaterialCatalog.Leather, 1f },
        { MaterialCatalog.Faggot, 3f }, { MaterialCatalog.Stone, 0.8f }, { MaterialCatalog.StoneFlake, 0.1f },
        // Food, drink, care
        { ConsumableCatalog.TrailRations, 0.5f }, { ConsumableCatalog.SpringWater, 1f }, { ConsumableCatalog.TonicInfusion, 0.3f },
        { ConsumableCatalog.Bandage, 0.05f }, { ConsumableCatalog.Poultice, 0.1f }, { ConsumableCatalog.InnNight, 0f },
        { FishCatalog.Dried, 0.2f },
        // Hunt: ammunition and trophies
        { WeaponCatalog.Arrow, 0.05f }, { WeaponCatalog.IronArrow, 0.06f }, { WeaponCatalog.FlakeArrow, 0.05f },
        { FishCatalog.Hooks, 0.01f }, { FishCatalog.Bait, 0.05f },
        { "peau_lapin", 0.3f }, { "griffe_raptor", 0.1f }, { "peau_ours", 6f }, { "peau_protoceratops", 3f },
        { "corne_triceratops", 4f }, { "plaque_ankylosaure", 2f }, { "dent_trex", 0.5f },
        // Equipment (owned, carried) and weapons
        { EquipmentCatalog.Binoculars, 0.8f }, { EquipmentCatalog.OilLantern, 1.2f }, { EquipmentCatalog.Wetsuit, 2f },
        { EquipmentCatalog.NaturalistGuide, 0.6f }, { EquipmentCatalog.CarryBelt, 0.8f }, { EquipmentCatalog.DiggingShovel, 2f },
        { EquipmentCatalog.Pickaxe, 2.5f }, { EquipmentCatalog.Axe, LumberConfig.AxeKg }, { EquipmentCatalog.BackBasket, 1.5f }, { EquipmentCatalog.Tent, 4f },
        { EquipmentCatalog.Bedroll, 2f }, { EquipmentCatalog.FlintAndTinder, 0.2f },
        { FishCatalog.Line, 0.8f }, { FishCatalog.StrongLine, 1f }, { FishCatalog.FishSpear, 1.5f },
        { WeaponCatalog.Knife, 0.3f }, { WeaponCatalog.Spear, 1.5f }, { WeaponCatalog.Bow, 1f },
    };

    /// <summary>Raw meat a portion, grilled (lost water) a little less.</summary>
    const float RawMeat = 0.5f, CookedMeat = 0.4f;

    /// <summary>Weight of one <paramref name="itemId"/> (kg). The flask: empty here (its water: <see cref="Carried"/>).</summary>
    public static float WeightOf(string itemId)
    {
        if (string.IsNullOrEmpty(itemId)) return 0f;
        if (itemId == EquipmentCatalog.Flask) return FlaskEmpty;
        if (Table.TryGetValue(itemId, out float kg)) return kg;
        if (itemId.StartsWith(ConsumableCatalog.RawMeatPrefix, System.StringComparison.Ordinal)) return RawMeat;
        if (itemId.StartsWith(ConsumableCatalog.CookedMeatPrefix, System.StringComparison.Ordinal)) return CookedMeat;
        FishSpecies fish = FishCatalog.OfItem(itemId);
        if (fish != null) return Mathf.Max(0.1f, FishCatalog.IsCookedFish(itemId) ? fish.kg * 0.8f : fish.kg);
        // Anything else (the AI's trinkets, cloth, tools): by its shop category.
        switch (ShopGoods.Classify(itemId).kind)
        {
            case ShopGoodKind.Equipment: return 1.5f;
            case ShopGoodKind.Ammunition: return 0.05f;
            case ShopGoodKind.Water: return 1f;
            case ShopGoodKind.Service: return 0f;
            case ShopGoodKind.Hamlet: return 0.5f;
            default: return 0.5f;
        }
    }

    /// <summary>Weight of one entry of the bag: a note weighs a sheet, a quest item its default.</summary>
    public static float WeightOf(InventoryItem item)
    {
        if (item == null) return 0f;
        if (!string.IsNullOrEmpty(item.readableContent)) return Readable;
        if (!string.IsNullOrEmpty(item.questId) && !Table.ContainsKey(item.itemName)) return QuestItem;
        return WeightOf(item.itemName);
    }

    /// <summary>The flask with <paramref name="charges"/> draughts of water (kg).</summary>
    public static float FlaskWeight(int charges) => FlaskEmpty + Mathf.Max(0, charges) * FlaskPerCharge;

    /// <summary>Everything carried (kg): the bag, the owned equipment, the water in the flask.</summary>
    public static float Carried(PlayerInventory inventory, PlayerEquipment equipment, PlayerVitals vitals)
    {
        float kg = 0f;
        if (inventory != null)
            foreach (InventoryItem it in inventory.items)
                if (it != null && it.quantity > 0) kg += WeightOf(it) * it.quantity;
        if (equipment != null)
            foreach (string id in equipment.Owned) kg += WeightOf(id);
        if (vitals != null && vitals.HasFlask) kg += vitals.FlaskCharges * FlaskPerCharge;
        return kg;
    }

    /// <summary>The capacity (kg): the bag, or the basket on the back.</summary>
    public static float Capacity(PlayerEquipment equipment) =>
        equipment != null && equipment.Has(EquipmentCatalog.BackBasket) ? BasketCapacity : BagCapacity;

    // The player's own (single player today: the instances; the parameters above keep the rule per player).
    public static float PlayerCarried => Carried(PlayerRegistry.LocalInventory, PlayerRegistry.LocalEquipment, PlayerRegistry.LocalVitals);
    public static float PlayerCapacity => Capacity(PlayerRegistry.LocalEquipment);
    public static float PlayerRatio => PlayerCarried / Mathf.Max(0.01f, PlayerCapacity);

    public static LoadLevel LoadOf(float ratio) =>
        ratio > BlockRatio ? LoadLevel.TooHeavy : ratio > 1f ? LoadLevel.Overloaded : LoadLevel.Normal;

    /// <summary>How many of <paramref name="itemId"/> the player can still take (up to <paramref name="wanted"/>) without passing 130 %.</summary>
    public static int Fits(string itemId, int wanted)
    {
        return FitsIn(PlayerCarried, PlayerCapacity, itemId, wanted);
    }

    /// <summary>Same, for the bag of a given player (the one who takes: ADR 0003).</summary>
    public static int Fits(PlayerInventory inventory, string itemId, int wanted)
    {
        PlayerIdentity id = PlayerIdentity.Of(inventory);
        PlayerEquipment eq = id != null ? id.Equipment : null;
        return FitsIn(Carried(inventory, eq, id != null ? id.Vitals : null), Capacity(eq), itemId, wanted);
    }

    static int FitsIn(float carried, float capacity, string itemId, int wanted)
    {
        if (wanted <= 0) return 0;
        float w = WeightOf(itemId);
        if (w <= 0f) return wanted;
        float room = BlockRatio * capacity - carried;
        if (room <= 0f) return 0;
        return Mathf.Clamp(Mathf.FloorToInt(room / w + 1e-4f), 0, wanted);
    }

    /// <summary>The player can take <paramref name="qty"/> of <paramref name="itemId"/> (no inventory: yes).</summary>
    public static bool CanTake(string itemId, int qty = 1) =>
        PlayerRegistry.LocalInventory == null || Fits(itemId, qty) >= qty;

    /// <summary>Same, for the bag of a given player (the one who takes, a world request: ADR 0003).</summary>
    public static bool CanTake(PlayerInventory inventory, string itemId, int qty = 1) =>
        inventory == null || Fits(inventory, itemId, qty) >= qty;

    /// <summary>« 1,2 kg », « 50 g ».</summary>
    public static string Format(float kg)
    {
        if (kg <= 0f) return "0 kg";
        if (kg < 1f) return Mathf.RoundToInt(kg * 1000f) + " g";
        return kg.ToString(kg < 10f ? "0.#" : "0", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',') + " kg";
    }

    public const string TooHeavyMessage = "Trop lourd : allégez votre sac (inventaire, « Poser au sol »)";
}
