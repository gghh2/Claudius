using System;
using System.Collections.Generic;

/// <summary>
/// Hamlet stores in the save (<see cref="SaveGameManager"/>): whole units per hamlet and resource,
/// by name so that a resource added later reads as missing (kept at its new-game level), and a
/// hamlet unknown to the scene is skipped. A save without it (older than Lot 1) is null: the
/// new-game levels stay.
/// </summary>
[Serializable]
public class HamletStoresSaveData
{
    [Serializable]
    public class Entry
    {
        public string zoneId;
        public string resource;
        public int amount;
    }

    public List<Entry> entries = new List<Entry>();

    /// <summary>Current stores (null when the scene has none).</summary>
    public static HamletStoresSaveData Capture()
    {
        var data = new HamletStoresSaveData();
        foreach (HamletStores s in HamletStores.All)
            foreach (HamletResource r in HamletStores.Resources)
                data.entries.Add(new Entry { zoneId = s.ZoneId, resource = r.ToString(), amount = s.Amount(r) });
        return data.entries.Count > 0 ? data : null;
    }

    /// <summary>Restores the stores (now, or once the keeper has built them).</summary>
    public static void Apply(HamletStoresSaveData data) => HamletStoresKeeper.Restore(data);

    /// <summary>Writes the saved amounts into the live stores.</summary>
    public void ApplyTo()
    {
        if (entries == null) return;
        foreach (Entry e in entries)
        {
            HamletStores s = HamletStores.Get(e.zoneId);
            if (s == null || !Enum.TryParse(e.resource, out HamletResource r)) continue;
            s.SetAmount(r, e.amount, "chargement");
        }
    }
}
