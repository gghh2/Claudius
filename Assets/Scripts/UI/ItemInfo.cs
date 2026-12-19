using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Player-facing description and characteristics of an item or equipment id, read
/// from the catalogues (food and drink, equipment, weapons, hunting items) and, for
/// items sold by the AI shops, from the shop shelves. Presentation only: used by the
/// inventory cells' tooltip and detail pane.
/// </summary>
public static class ItemInfo
{
    /// <summary>Short French description, or null when no catalogue knows the item.</summary>
    public static string Description(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        ConsumableDefinition food = ConsumableCatalog.Get(id);
        if (food != null && !string.IsNullOrEmpty(food.description)) return food.description;
        EquipmentDefinition equip = EquipmentCatalog.Get(id);
        if (equip != null && !string.IsNullOrEmpty(equip.description)) return equip.description;
        HuntItemDefinition hunt = WeaponCatalog.GetItem(id);
        if (hunt != null && !string.IsNullOrEmpty(hunt.description)) return hunt.description;
        MaterialDefinition material = MaterialCatalog.Get(id);
        if (material != null && !string.IsNullOrEmpty(material.description)) return material.description;
        return ShopDescription(id);
    }

    /// <summary>One line per characteristic: effects of food, weapon figures, how to use equipment.</summary>
    public static List<string> Specs(string id)
    {
        var lines = new List<string>();
        if (string.IsNullOrEmpty(id)) return lines;

        ConsumableDefinition food = ConsumableCatalog.Resolve(id);   // AI shop food too
        if (food != null && !food.isService)
        {
            Effect(lines, "Satiété", food.satiety);
            Effect(lines, "Hydratation", food.hydration);
            Effect(lines, "Énergie", food.energy);
            Effect(lines, "Santé", food.health);
            if (food.healOverTime > 0.5f)
                lines.Add($"Santé +{Mathf.RoundToInt(food.healOverTime)} en {food.healHours:0.#} h");
            if (food.nauseaChance > 0f)
                lines.Add($"Risque de nausée : {Mathf.RoundToInt(food.nauseaChance * 100f)} %");
        }

        WeaponDefinition weapon = WeaponCatalog.Get(id);
        if (weapon != null)
        {
            lines.Add($"Dégâts : {Mathf.RoundToInt(weapon.damage * 100f)}");
            lines.Add($"Portée : {weapon.range:0.#} m");
            if (weapon.throwRange > 0f)
                lines.Add($"Lancer : {Mathf.RoundToInt(weapon.throwDamage * 100f)} de dégâts, {weapon.throwRange:0} m");
            if (weapon.cooldown > 0f) lines.Add($"Entre deux coups : {weapon.cooldown:0.#} s");
            if (!string.IsNullOrEmpty(weapon.ammoId))
                lines.Add("Munitions : " + ConsumableCatalog.DisplayName(weapon.ammoId).ToLowerInvariant());
            lines.Add(weapon.silent ? "Silencieux" : "Bruyant : la faune l'entend");
        }

        if (id == WeaponCatalog.IronArrow)
            lines.Add($"Dégâts à l'arc ×{WeaponCatalog.IronArrowDamageFactor:0.0#}, tirée en premier");
        if (id == WeaponCatalog.FlakeArrow)
            lines.Add($"Dégâts à l'arc ×{WeaponCatalog.FlakeArrowDamageFactor:0.0#}, tirée en dernier ; "
                      + $"se récupère {Mathf.RoundToInt(WeaponCatalog.FlakeArrowRecoverChance * 100f)} % du temps (silex : {Mathf.RoundToInt(WeaponCatalog.ArrowRecoverChance * 100f)} %)");

        EquipmentDefinition equip = EquipmentCatalog.Get(id);
        if (equip != null && !string.IsNullOrEmpty(equip.usageHint))
            lines.Add("Usage : " + equip.UsageHint);

        string usedIn = CraftingCatalog.UsedInLabel(id);   // « Sert à : Fagot, Flèches » (Lot C2)
        if (usedIn != null) lines.Add(usedIn);

        // Weight of one (F7 230645): the bag holds 20 kg, 45 with the basket (InventoryWeight).
        float kg = InventoryWeight.WeightOf(id);
        if (kg > 0f) lines.Add("Poids : " + InventoryWeight.Format(kg) + (id == EquipmentCatalog.Flask ? " vide, 1,2 kg pleine" : ""));
        return lines;
    }

    static void Effect(List<string> lines, string label, float value)
    {
        if (Mathf.Abs(value) < 0.5f) return;
        lines.Add($"{label} {(value > 0f ? "+" : "−")}{Mathf.RoundToInt(Mathf.Abs(value))}");
    }

    // Items from the AI shop catalogues (« Viande Sèche ») are known only by the shelf they came from.
    static string ShopDescription(string id)
    {
        foreach (Shop shop in Object.FindObjectsByType<Shop>(FindObjectsSortMode.None))
        {
            if (shop.catalog == null) continue;
            foreach (ShopItem item in shop.catalog)
                if (item != null && item.itemName == id && !string.IsNullOrEmpty(item.description))
                    return item.description;
        }
        return null;
    }
}
