using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Puts food, water and the inn night (<see cref="ConsumableCatalog"/>) on the shelves of the
/// AI-generated shops, like <see cref="EquipmentStock"/> does for equipment: deterministic
/// (role keywords, stable hash of the NPC name), never left to the LLM (exact ids matter).
/// Idempotent; called by EquipmentStock.Stock / StockAll, so old saves are upgraded too.
/// </summary>
public static class ConsumableStock
{
    const int MaxConsumablesPerShop = 2;
    const int MaxCatalogSize = 8;
    const float PriceSpread = 0.10f;

    public static void Stock(NPC npc, Shop shop)
    {
        if (npc == null || shop == null || shop.catalog == null || shop.catalog.Count == 0) return;

        int already = 0;
        foreach (ShopItem it in shop.catalog)
        {
            ConsumableDefinition d = ConsumableCatalog.Get(it.itemName);
            if (d == null) continue;
            already++;
            Normalize(npc, it, d);
        }
        if (already > 0) return;

        string role = (npc.npcRole ?? "").ToLowerInvariant();
        var picks = new List<ConsumableDefinition>();
        foreach (ConsumableDefinition d in ConsumableCatalog.All)
        {
            if (!ConsumableCatalog.IsStockable(d)) continue;
            foreach (string k in d.sellerRoleKeywords)
                if (role.Contains(k)) { picks.Add(d); break; }
        }
        picks.Sort((a, b) => StableHash(npc.npcName + a.id).CompareTo(StableHash(npc.npcName + b.id)));
        // The inn night first for an innkeeper: it is the reason to visit one.
        int inn = picks.FindIndex(d => d.id == ConsumableCatalog.InnNight);
        if (inn > 0) { ConsumableDefinition d = picks[inn]; picks.RemoveAt(inn); picks.Insert(0, d); }

        for (int i = 0; i < picks.Count && i < MaxConsumablesPerShop; i++) Add(npc, shop, picks[i]);
    }

    /// <summary>Every stockable item is sold somewhere: missing ones go to the shop nearest the player.</summary>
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

        foreach (ConsumableDefinition d in ConsumableCatalog.All)
        {
            if (!ConsumableCatalog.IsStockable(d)) continue;
            bool stocked = false;
            foreach (var s in sellers)
                if (s.Value.catalog.Exists(it => it.itemName == d.id)) { stocked = true; break; }
            if (!stocked) Add(sellers[0].Key, sellers[0].Value, d);
        }
    }

    static void Add(NPC npc, Shop shop, ConsumableDefinition d)
    {
        while (shop.catalog.Count >= MaxCatalogSize)
        {
            int idx = shop.catalog.FindLastIndex(it => AmmoStock.IsGeneratedItem(it.itemName)); // never equipment, food or ammunition
            if (idx < 0) break;
            shop.catalog.RemoveAt(idx);
        }
        shop.catalog.Add(new ShopItem { itemName = d.id, price = PriceFor(npc, d), description = d.description });
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Quest))
            Debug.Log("[ConsumableStock] " + npc.npcName + " (" + npc.npcRole + ") vend " + d.id);
    }

    static void Normalize(NPC npc, ShopItem it, ConsumableDefinition d)
    {
        if (d.isPrefix) return;
        int min = Mathf.RoundToInt(d.basePrice * (1f - PriceSpread)) - 1;
        int max = Mathf.RoundToInt(d.basePrice * (1f + PriceSpread)) + 1;
        if (it.price < min || it.price > max) it.price = PriceFor(npc, d);
        if (string.IsNullOrEmpty(it.description)) it.description = d.description;
    }

    static int PriceFor(NPC npc, ConsumableDefinition d)
    {
        float t = (StableHash(npc.npcName + "|price|" + d.id) % 1000u) / 999f;
        return Mathf.Max(1, Mathf.RoundToInt(d.basePrice * (1f - PriceSpread + 2f * PriceSpread * t)));
    }

    /// <summary>NPCs within <paramref name="radius"/> of <paramref name="position"/> who sell <paramref name="itemId"/>.</summary>
    public static NPC NearestSeller(string itemId, Vector3 position, float radius)
    {
        NPC best = null;
        float bestSq = radius * radius;
        foreach (NPC n in Object.FindObjectsByType<NPC>(FindObjectsSortMode.None))
        {
            Shop s = n.GetComponent<Shop>();
            if (s == null || s.catalog == null || !s.catalog.Exists(it => it.itemName == itemId)) continue;
            Vector3 d = n.transform.position - position;
            d.y = 0f;
            if (d.sqrMagnitude < bestSq) { bestSq = d.sqrMagnitude; best = n; }
        }
        return best;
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
