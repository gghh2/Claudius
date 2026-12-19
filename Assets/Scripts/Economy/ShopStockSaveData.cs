using System;
using System.Collections.Generic;

/// <summary>
/// Shop shelves and merchant cargo in the save (<see cref="SaveGameManager"/>), by owner name.
/// A save older than Lot 4 has none (null): every shop then opens with a first restock.
/// </summary>
[Serializable]
public class ShopStockSaveData
{
    [Serializable]
    public class ShelfEntry
    {
        public string owner;
        public int day;
        public List<string> items = new List<string>();
        public List<int> quantities = new List<int>();
    }

    [Serializable]
    public class CargoEntry
    {
        public string merchant;
        public List<string> resources = new List<string>();
        public List<int> amounts = new List<int>();
    }

    public List<ShelfEntry> shelves = new List<ShelfEntry>();
    public List<CargoEntry> cargo = new List<CargoEntry>();
    /// <summary>The hamlets' cash boxes (<see cref="HamletPurse"/>, BUG-20261217-221720); absent from older saves: full boxes.</summary>
    public List<HamletPurse.Purse> purses = new List<HamletPurse.Purse>();

    public static ShopStockSaveData Capture()
    {
        var data = new ShopStockSaveData();
        foreach (ShopStock.Shelf s in ShopStock.All)
        {
            var e = new ShelfEntry { owner = s.owner, day = s.day };
            foreach (var kv in s.quantities) { e.items.Add(kv.Key); e.quantities.Add(kv.Value); }
            data.shelves.Add(e);
        }
        foreach (var kv in MerchantTrade.AllCargo)
        {
            var c = new CargoEntry { merchant = kv.Key };
            foreach (HamletResource r in HamletStores.Resources) { c.resources.Add(r.ToString()); c.amounts.Add(kv.Value[(int)r]); }
            data.cargo.Add(c);
        }
        foreach (HamletPurse.Purse p in HamletPurse.All)
            data.purses.Add(new HamletPurse.Purse { zoneId = p.zoneId, credits = p.credits, day = p.day });
        return data;
    }

    /// <summary>Restores shelves and cargo; null (old save) leaves the shops to their first restock.</summary>
    public static void Apply(ShopStockSaveData data)
    {
        if (data == null) return;
        var restored = new List<ShopStock.Shelf>();
        if (data.shelves != null)
            foreach (ShelfEntry e in data.shelves)
            {
                if (e == null || string.IsNullOrEmpty(e.owner)) continue;
                var s = new ShopStock.Shelf { owner = e.owner, day = e.day };
                for (int i = 0; e.items != null && i < e.items.Count && e.quantities != null && i < e.quantities.Count; i++)
                    s.quantities[e.items[i]] = e.quantities[i];
                restored.Add(s);
            }
        ShopStock.Restore(restored);

        var cargo = new Dictionary<string, int[]>();
        if (data.cargo != null)
            foreach (CargoEntry c in data.cargo)
            {
                if (c == null || string.IsNullOrEmpty(c.merchant)) continue;
                int[] amounts = new int[HamletStores.Resources.Length];
                for (int i = 0; c.resources != null && i < c.resources.Count && c.amounts != null && i < c.amounts.Count; i++)
                    if (Enum.TryParse(c.resources[i], out HamletResource r)) amounts[(int)r] = c.amounts[i];
                cargo[c.merchant] = amounts;
            }
        MerchantTrade.RestoreCargo(cargo);
        HamletPurse.Restore(data.purses);
    }
}
