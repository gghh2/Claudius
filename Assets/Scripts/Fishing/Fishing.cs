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

    static bool Owns(string id) => PlayerRegistry.LocalEquipment != null && PlayerRegistry.LocalEquipment.Has(id);

    /// <summary>The player owns a fishing line (simple or reinforced).</summary>
    public static bool HasRod() => Owns(FishCatalog.Line) || Owns(FishCatalog.StrongLine);

    /// <summary>The rod is in hand (key 4, BUG-20261215-224131): only then is a line cast.</summary>
    public static bool RodInHand => PlayerRegistry.LocalWeapon != null && PlayerRegistry.LocalWeapon.RodInHand;

    /// <summary>The line the rod in hand carries: the reinforced one when owned.</summary>
    public static string HeldLineId => HasStrongLine() ? FishCatalog.StrongLine : FishCatalog.Line;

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
        PlayerInventory inv = PlayerRegistry.LocalInventory;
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

    /// <summary>
    /// World request (ADR 0003, <see cref="RequestFeedback"/>): <paramref name="who"/> lands one <paramref name="species"/>
    /// out of <paramref name="water"/> (the bite and the fight were his own action). World: the water's stock, one fish less
    /// (<see cref="FishStocks.Take"/>). Character: the raw fish into his bag. False without a player or a fish.
    /// </summary>
    public static bool TryLand(PlayerIdentity who, FishWater water, FishSpecies species)
    {
        if (who == null || species == null) return false;
        FishStocks.Take(water, species, 1f);   // a network client: its copy of the stock, until the host's comes
        if (WorldRequests.Routes(who) && water != null) SendLand(water, species);
        if (who.Inventory != null) who.Inventory.AddItem(species.RawId, 1, "");
        return true;
    }

    // ───────────────────────── Network (lot mp_requetes_2) ─────────────────────────
    // The stocks are world, the catch is the angler's: a client keeps the fish he fought (his bag, his events at once)
    // and tells the host, whose stock loses it (never refused: like the solo, a stock at its floor still gives a fish).

    const string LandRequest = "fish.take";
    /// <summary>The client's avatar must stand within this distance of the water (m), else the stock is left alone.</summary>
    const float RemoteReach = 30f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void RegisterRequests() => WorldRequests.Register(LandRequest, HostLand);

    static void SendLand(FishWater water, FishSpecies species) =>
        WorldRequests.Send(LandRequest, new RequestArgs().S(water.id).S(species.id), reply => { });   // nothing to show

    /// <summary>Host: args (water id, species id): one fish less in that water.</summary>
    static void HostLand(RequestActor actor, RequestArgs args, RequestReply reply)
    {
        FishWater water = FishWaters.ById(args.Str(0));
        FishSpecies species = FishCatalog.Get(args.Str(1));
        if (water == null || species == null) { reply.Refuse(null); return; }
        if (!actor.TryGetPosition(out Vector3 p) || FishWaters.At(p, RemoteReach) != water) { reply.Refuse(null); return; }
        FishStocks.Take(water, species, 1f);
        reply.Done();
        NetWorldObjects.MarkDirty();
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
