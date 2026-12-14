using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// F11 console command « boutique » (DevConsole) on the shop shelves (Lot 4):
///   boutique                       lists the shops (owner, hamlet, items in stock)
///   boutique &lt;pnj&gt;                 stock and prices of one shop, and what it pays for meat, hides, wood, herbs
///   boutique &lt;pnj|tous&gt; reassort [jours]   restocks now (1 day by default)
/// </summary>
public static class ShopStockConsole
{
    const string Usage = "Usage : boutique | boutique <pnj> | boutique <pnj|tous> reassort [jours]";
    static readonly string[] SellProbes = { "viande_crue_lapin", "viande_crue_raptor", "viande_grillee_raptor", "viande_crue_ours", "peau_lapin", "peau_ours", "griffe_raptor", "fagot_de_bois", "herbes_medicinales" };

    public static string Run(string[] args)
    {
        List<Shop> shops = Find(args.Length > 0 ? args[0] : null);
        if (args.Length == 0)
        {
            if (shops.Count == 0) return "(aucune boutique)";
            var sb = new StringBuilder();
            foreach (Shop s in shops)
            {
                HamletStores store = ShopStock.StoreOf(s);
                int total = 0;
                ShopStock.Shelf shelf = ShopStock.ShelfOf(s);
                foreach (int q in shelf.quantities.Values) total += q;
                sb.Append(ShopStock.OwnerOf(s)).Append(" (").Append(store != null ? store.DisplayName : "sans hameau")
                  .Append(") : ").Append(s.catalog != null ? s.catalog.Count : 0).Append(" articles, ").Append(total).Append(" en rayon\n");
            }
            return sb.ToString().TrimEnd('\n');
        }
        if (shops.Count == 0) return $"Boutique inconnue : {args[0]}";

        if (args.Length >= 2)
        {
            if (!args[1].Equals("reassort", StringComparison.OrdinalIgnoreCase)) return Usage;
            int days = args.Length >= 3 && int.TryParse(args[2], out int d) ? Mathf.Clamp(d, 1, ShopStock.MaxCatchUpDays) : 1;
            foreach (Shop s in shops) ShopStock.ForceRestock(s, days);
        }

        var outSb = new StringBuilder();
        foreach (Shop s in shops)
        {
            ShopStock.ShelfOf(s);
            HamletStores store = ShopStock.StoreOf(s);
            outSb.Append(ShopStock.OwnerOf(s)).Append(" (").Append(store != null ? store.DisplayName : "sans hameau").Append(") : ")
                 .Append(ShopStock.Describe(s));
            var buys = new List<string>();
            foreach (string probe in SellProbes)
            {
                int p = ShopStock.SellPrice(s, probe, out string refusal);
                buys.Add(p >= 0 ? $"{probe} {p} cr" : $"{probe} non");
            }
            outSb.Append("\n  rachète : ").Append(string.Join(", ", buys)).Append('\n');
        }
        return outSb.ToString().TrimEnd('\n');
    }

    /// <summary>Shops whose owner name contains <paramref name="key"/> (all for null, « tous », « all »).</summary>
    static List<Shop> Find(string key)
    {
        var found = new List<Shop>();
        bool all = key == null || key.Equals("tous", StringComparison.OrdinalIgnoreCase) || key.Equals("all", StringComparison.OrdinalIgnoreCase);
        foreach (Shop s in UnityEngine.Object.FindObjectsByType<Shop>(FindObjectsSortMode.None))
        {
            if (s.catalog == null || s.catalog.Count == 0) continue;
            string owner = ShopStock.OwnerOf(s) ?? "";
            if (all || owner.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0) found.Add(s);
        }
        found.Sort((a, b) => string.Compare(ShopStock.OwnerOf(a), ShopStock.OwnerOf(b), StringComparison.Ordinal));
        return found;
    }
}
