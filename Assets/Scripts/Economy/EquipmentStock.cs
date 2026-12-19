using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// Puts functional equipment (EquipmentCatalog) on the shelves of AI-generated
/// shops. Deterministic, NOT left to the LLM: small local models would mangle
/// the exact ids. Choices depend on the NPC role (keywords) and, as a
/// fallback, on a stable hash of the NPC name, so a given NPC always sells
/// the same things at the same price, save after save.
///
/// Idempotent: a shop that already lists equipment is left alone (except for
/// its price being brought back into the expected band). Old saves, whose
/// catalogues predate equipment, are upgraded the first time StockAll runs.
/// </summary>
public static class EquipmentStock
{
    const int MaxEquipmentPerShop = 2;
    const int MaxCatalogSize = 7;       // what ShopUI shows comfortably
    const float PriceSpread = 0.10f;    // +/- 10 % around basePrice

    static readonly string[] GenericMerchantKeywords =
    {
        "marchand", "negociant", "négociant", "commer", "vendeu", "trader", "merchant", "colporteu", "itinérant", "itinerant"
    };

    /// <summary>Stocks every shop in the scene, then makes sure each item is sold somewhere.</summary>
    public static void StockAll()
    {
        var npcs = Object.FindObjectsByType<NPC>(FindObjectsSortMode.None);
        foreach (var npc in npcs)
        {
            var shop = npc.GetComponent<Shop>();
            if (shop != null) Stock(npc, shop);
        }
        EnsureCoverage(npcs);
        ConsumableStock.EnsureCoverage(npcs); // food, water, inn night (SPEC_survie P2)
        AmmoStock.EnsureCoverage(npcs);       // arrows, hooks (SPEC_survie P3)
    }

    /// <summary>Adds 0-2 equipment items to one shop (only if it already sells something).</summary>
    public static void Stock(NPC npc, Shop shop)
    {
        if (npc == null || shop == null || shop.catalog == null || shop.catalog.Count == 0) return;

        // The knife is given, never sold: an AI item that happens to carry its id leaves the shelf. So does a firearm
        // or its cartridges (no firearm in the colony, 2026-12-16), from an old save or made up by the AI.
        shop.catalog.RemoveAll(it => { var d = EquipmentCatalog.Get(it.itemName); return d != null && d.notSold || ItemIdMigration.IsRetired(it.itemName); });
        if (shop.catalog.Count == 0) return;
        NormalizeExistingEquipment(npc, shop);
        ConsumableStock.Stock(npc, shop); // food, water, inn night: independent of the equipment below
        AmmoStock.Stock(npc, shop);       // arrows, hooks: by role, independent too
        if (shop.catalog.Any(it => EquipmentCatalog.IsEquipment(it.itemName))) return;

        string role = (npc.npcRole ?? "").ToLowerInvariant();
        uint seed = StableHash(npc.npcName);

        var sold = EquipmentCatalog.All.Where(def => !def.notSold).ToList();
        var picks = sold
            .Where(def => def.sellerRoleKeywords.Any(k => role.Contains(k)))
            .OrderBy(def => StableHash(npc.npcName + def.id))
            .Take(MaxEquipmentPerShop)
            .ToList();

        // Generic merchants with no specific match still carry one item.
        if (picks.Count == 0 && GenericMerchantKeywords.Any(k => role.Contains(k)))
            picks.Add(sold[(int)(seed % (uint)sold.Count)]);

        foreach (var def in picks) Add(npc, shop, def);
    }

    /// <summary>Every item must be buyable somewhere: missing ones go to the nearest shops with room.</summary>
    static void EnsureCoverage(NPC[] npcs)
    {
        var sellers = npcs
            .Select(n => new { npc = n, shop = n.GetComponent<Shop>() })
            .Where(x => x.shop != null && x.shop.catalog != null && x.shop.catalog.Count > 0)
            .ToList();
        if (sellers.Count == 0) return;

        var player = PlayerRegistry.Local;
        Vector3 origin = player != null ? player.transform.position : Vector3.zero;

        foreach (var def in EquipmentCatalog.All)
        {
            if (def.notSold) continue;
            bool stocked = sellers.Any(x => x.shop.catalog.Any(it => it.itemName == def.id));
            if (stocked) continue;

            var target = sellers
                .OrderBy(x => x.shop.catalog.Count(it => EquipmentCatalog.IsEquipment(it.itemName)))
                .ThenBy(x => (x.npc.transform.position - origin).sqrMagnitude)
                .First();
            Add(target.npc, target.shop, def);
        }
    }

    static void Add(NPC npc, Shop shop, EquipmentDefinition def)
    {
        // Make room: drop the last AI-generated (non-equipment) item.
        while (shop.catalog.Count >= MaxCatalogSize)
        {
            // Drop an AI-generated item, never equipment nor the survival goods (ConsumableStock).
            int idx = shop.catalog.FindLastIndex(it => AmmoStock.IsGeneratedItem(it.itemName));
            if (idx < 0) break;
            shop.catalog.RemoveAt(idx);
        }

        shop.catalog.Add(new ShopItem
        {
            itemName = def.id,
            price = PriceFor(npc, def),
            description = def.description
        });

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Quest))
            Debug.Log($"[EquipmentStock] {npc.npcName} ({npc.npcRole}) sells {def.id}");
    }

    /// <summary>The LLM may have invented an item with an equipment id: keep its price sensible.</summary>
    static void NormalizeExistingEquipment(NPC npc, Shop shop)
    {
        foreach (var it in shop.catalog)
        {
            var def = EquipmentCatalog.Get(it.itemName);
            if (def == null) continue;
            int min = Mathf.RoundToInt(def.basePrice * (1f - PriceSpread));
            int max = Mathf.RoundToInt(def.basePrice * (1f + PriceSpread));
            if (it.price < min || it.price > max) it.price = PriceFor(npc, def);
            if (string.IsNullOrWhiteSpace(it.description)) it.description = def.description;
        }
    }

    static int PriceFor(NPC npc, EquipmentDefinition def)
    {
        float t = (StableHash(npc.npcName + "|price|" + def.id) % 1000u) / 999f; // 0..1
        float price = def.basePrice * (1f - PriceSpread + 2f * PriceSpread * t);
        return Mathf.Max(5, Mathf.RoundToInt(price / 5f) * 5);
    }

    /// <summary>FNV-1a: stable across runs and platforms (string.GetHashCode is not guaranteed to be).</summary>
    static uint StableHash(string s)
    {
        unchecked
        {
            uint h = 2166136261;
            if (s != null)
                foreach (char c in s) { h ^= c; h *= 16777619; }
            return h;
        }
    }
}
