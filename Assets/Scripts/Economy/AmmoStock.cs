using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Puts arrows and cartridges (<see cref="WeaponCatalog.Items"/>) on the shelves, like
/// <see cref="ConsumableStock"/> does for food: deterministic (role keywords, stable hash of
/// the NPC name), never left to the LLM. Idempotent; called by EquipmentStock.Stock / StockAll,
/// so old saves are upgraded too. Trophies are not stocked (they are sold by the player, P3b).
/// </summary>
public static class AmmoStock
{
    const int MaxCatalogSize = 8;
    const float PriceSpread = 0.10f;

    static readonly string[] AmmoIds = { WeaponCatalog.Arrow, WeaponCatalog.Cartridge, FishCatalog.Hooks };

    /// <summary>An AI-generated item (may be dropped to make room): not equipment, food, hunting goods nor craft materials.</summary>
    public static bool IsGeneratedItem(string id)
    {
        return !EquipmentCatalog.IsEquipment(id) && ConsumableCatalog.Get(id) == null && WeaponCatalog.GetItem(id) == null
               && !MaterialCatalog.IsMaterial(id);
    }

    public static void Stock(NPC npc, Shop shop)
    {
        if (npc == null || shop == null || shop.catalog == null || shop.catalog.Count == 0) return;
        string role = (npc.npcRole ?? "").ToLowerInvariant();
        foreach (string id in AmmoIds)
        {
            if (Sells(shop, id)) continue;
            HuntItemDefinition d = WeaponCatalog.GetItem(id);
            if (d == null) continue;
            foreach (string k in d.sellerRoleKeywords)
                if (role.Contains(k)) { Add(npc, shop, d); break; }
        }
    }

    /// <summary>Each ammunition is sold somewhere: first where its weapon is sold, else at the shop nearest the player.</summary>
    public static void EnsureCoverage(NPC[] npcs)
    {
        var sellers = new List<KeyValuePair<NPC, Shop>>();
        foreach (NPC n in npcs)
        {
            Shop s = n != null ? n.GetComponent<Shop>() : null;
            if (s != null && s.catalog != null && s.catalog.Count > 0) sellers.Add(new KeyValuePair<NPC, Shop>(n, s));
        }
        if (sellers.Count == 0) return;

        PlayerControllerCC player = Object.FindFirstObjectByType<PlayerControllerCC>();
        Vector3 origin = player != null ? player.transform.position : Vector3.zero;
        sellers.Sort((a, b) => (a.Key.transform.position - origin).sqrMagnitude.CompareTo((b.Key.transform.position - origin).sqrMagnitude));

        foreach (string id in AmmoIds)
        {
            bool stocked = false;
            foreach (var s in sellers)
                if (Sells(s.Value, id)) { stocked = true; break; }
            if (stocked) continue;

            string weapon = id == WeaponCatalog.Arrow ? WeaponCatalog.Bow : id == FishCatalog.Hooks ? FishCatalog.Line : WeaponCatalog.Rifle;
            KeyValuePair<NPC, Shop> target = sellers[0];
            foreach (var s in sellers)
                if (Sells(s.Value, weapon)) { target = s; break; }
            Add(target.Key, target.Value, WeaponCatalog.GetItem(id));
        }
    }

    static bool Sells(Shop shop, string id)
    {
        return shop.catalog.Exists(it => it.itemName == id);
    }

    static void Add(NPC npc, Shop shop, HuntItemDefinition d)
    {
        if (d == null) return;
        while (shop.catalog.Count >= MaxCatalogSize)
        {
            int idx = shop.catalog.FindLastIndex(it => IsGeneratedItem(it.itemName));
            if (idx < 0) break;
            shop.catalog.RemoveAt(idx);
        }
        shop.catalog.Add(new ShopItem { itemName = d.id, price = PriceFor(npc, d), description = d.description });
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Quest))
            Debug.Log("[AmmoStock] " + npc.npcName + " (" + npc.npcRole + ") vend " + d.id);
    }

    static int PriceFor(NPC npc, HuntItemDefinition d)
    {
        float t = (StableHash(npc.npcName + "|price|" + d.id) % 1000u) / 999f;
        return Mathf.Max(1, Mathf.RoundToInt(d.basePrice * (1f - PriceSpread + 2f * PriceSpread * t)));
    }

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
