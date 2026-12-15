using System;
using UnityEngine;

/// <summary>How a fish was caught.</summary>
public enum FishingMethod { Line, Spear }

/// <summary>One fish the player caught (<see cref="Fishing.FishCaught"/>).</summary>
public struct FishCatch
{
    public string speciesId;     // galet_gris, grand_dos_vert...
    public string itemId;        // poisson_cru_galet_gris (added to the inventory, questId "")
    public string waterId;       // FishWater.id: etang_aux_roseaux, eau_3...
    public FishingMethod method;
    public Vector3 position;     // where the player stood
}

/// <summary>
/// The fishing API for the other systems (quests, tutorial: SPEC_debut_de_partie). Read-only queries
/// and events; the mechanics live in <see cref="PlayerFishingAction"/>, the stocks in <see cref="FishStocks"/>.
///   - <see cref="FishCaught"/>: the player landed a fish (after it is in the inventory);
///   - <see cref="FishLost"/>: a bite was missed or the line broke (reason in French);
///   - <see cref="HasRod"/>, <see cref="HasFishSpear"/>, <see cref="HasFishingGear"/>: what the player owns;
///   - <see cref="IsFishing"/>: a cast or a spear watch is running;
///   - <see cref="CountFish"/>: raw and grilled fish in the inventory (one species, or all).
/// </summary>
public static class Fishing
{
    /// <summary>The player caught a fish (it is in the inventory already).</summary>
    public static event Action<FishCatch> FishCaught;
    /// <summary>Same moment as <see cref="FishCaught"/>, the item id only (poisson_cru_&lt;species&gt;).</summary>
    public static event Action<string> FishCaughtItem;
    /// <summary>A bite was missed, the fish escaped or the line broke (French reason, as toasted).</summary>
    public static event Action<string> FishLost;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { FishCaught = null; FishCaughtItem = null; FishLost = null; }

    static bool Owns(string id) => PlayerEquipment.Instance != null && PlayerEquipment.Instance.Has(id);

    /// <summary>The player owns a fishing line (simple or reinforced).</summary>
    public static bool HasRod() => Owns(FishCatalog.Line) || Owns(FishCatalog.StrongLine);

    /// <summary>The player owns the reinforced line (it does not break on the grand dos-vert).</summary>
    public static bool HasStrongLine() => Owns(FishCatalog.StrongLine);

    /// <summary>The player owns the fish spear (foëne).</summary>
    public static bool HasFishSpear() => Owns(FishCatalog.FishSpear);

    /// <summary>Line, fish spear, or the hunting spear (it fishes too, less well).</summary>
    public static bool HasFishingGear() => HasRod() || HasFishSpear() || Owns(WeaponCatalog.Spear);

    /// <summary>A cast or a spear watch is running right now.</summary>
    public static bool IsFishing => PlayerFishingAction.Active;

    /// <summary>Raw and grilled fish the player owns (not quest items); <paramref name="speciesId"/> null: every species.</summary>
    public static int CountFish(string speciesId = null)
    {
        PlayerInventory inv = PlayerInventory.Instance;
        if (inv == null) return 0;
        int n = 0;
        foreach (InventoryItem it in inv.GetAllItems())
        {
            if (it == null || it.quantity <= 0 || !string.IsNullOrEmpty(it.questId)) continue;
            FishSpecies s = FishCatalog.OfItem(it.itemName);
            if (s != null && (speciesId == null || s.id == speciesId)) n += it.quantity;
        }
        return n;
    }

    internal static void RaiseCaught(FishCatch c)
    {
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
            Debug.Log($"[Fish] prise : {c.speciesId} ({c.method}) dans {c.waterId}");
        FishCaught?.Invoke(c);
        FishCaughtItem?.Invoke(c.itemId);
    }

    internal static void RaiseLost(string reason) => FishLost?.Invoke(reason);
}
