using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Cooking raw meat at a burning campfire (SPEC_survie §2.3), driven by the player's
/// <see cref="HuntInteraction"/>: hold E for <see cref="CookSeconds"/> within
/// <see cref="Radius"/> of a fire: one viande_crue_X becomes one viande_grillee_X.
/// A fire put out by the villagers (<see cref="Campfire.ForceLit"/> false) does not cook.
/// </summary>
public static class CampfireCooking
{
    public const float CookSeconds = 4f;
    public const float Radius = 3f;
    const float RescanSeconds = 5f;

    static readonly List<Campfire> fires = new List<Campfire>();
    static float nextScan = -1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { fires.Clear(); nextScan = -1f; }

    public static Campfire FindFire(Vector3 position)
    {
        if (Time.time >= nextScan)
        {
            nextScan = Time.time + RescanSeconds;
            fires.Clear();
            fires.AddRange(Object.FindObjectsByType<Campfire>(FindObjectsSortMode.None));
        }
        for (int i = 0; i < fires.Count; i++)
        {
            Campfire f = fires[i];
            if (f == null || !f.isActiveAndEnabled || f.ForceLit == false) continue;
            Vector3 d = f.transform.position - position;
            d.y = 0f;
            if (d.sqrMagnitude <= Radius * Radius) return f;
        }
        return null;
    }

    /// <summary>First raw meat item of the inventory, or null.</summary>
    public static string FirstRawMeat()
    {
        PlayerInventory inv = PlayerInventory.Instance;
        if (inv == null) return null;
        foreach (InventoryItem it in inv.GetAllItems())
            if (it != null && it.quantity > 0 && it.itemName != null
                && it.itemName.StartsWith(ConsumableCatalog.RawMeatPrefix, System.StringComparison.Ordinal))
                return it.itemName;
        return null;
    }

    /// <summary>viande_crue_raptor -> viande_grillee_raptor.</summary>
    public static string CookedId(string rawId)
    {
        return ConsumableCatalog.CookedMeatPrefix + rawId.Substring(ConsumableCatalog.RawMeatPrefix.Length);
    }

    /// <summary>Cooks one piece of <paramref name="rawId"/>; false if there is none left.</summary>
    public static bool CookOne(string rawId)
    {
        PlayerInventory inv = PlayerInventory.Instance;
        if (inv == null || string.IsNullOrEmpty(rawId) || !inv.RemoveItem(rawId, 1, "")) return false;
        string cooked = CookedId(rawId);
        inv.AddItem(cooked, 1, "");
        if (NotificationManager.Instance != null)
            NotificationManager.Instance.ShowSuccess(ConsumableCatalog.DisplayName(cooked) + " : à point.");
        return true;
    }
}
