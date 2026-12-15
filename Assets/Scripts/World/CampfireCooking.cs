using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Cooking raw meat at a burning campfire (SPEC_survie §2.3), driven by the player's
/// <see cref="HuntInteraction"/>: hold E for <see cref="CookSeconds"/> within
/// <see cref="Radius"/> of a fire: one viande_crue_X becomes one viande_grillee_X, one poisson_cru_X one
/// poisson_grille_X (SPEC_peche §4.3).
/// A fire put out by the villagers (<see cref="Campfire.ForceLit"/> false) does not cook.
///
/// Since BUG-20261214-195259 the player is always told why a fire does not cook
/// (<see cref="StateOf"/>): out for want of wood (a fagot relights it, <see cref="Relight"/>),
/// covered by the villagers, or nothing raw to grill. Also the Fire station of the craft (Lot C2).
/// </summary>
public static class CampfireCooking
{
    public const float CookSeconds = 4f;
    public const float Radius = 3f;
    const float RescanSeconds = 5f;

    /// <summary>Firewood units a fagot puts in a hamlet's stores (4 branches, see <see cref="ShopGoods"/>).</summary>
    public const int FagotFirewood = 2;
    public const float RelightSeconds = 2f;
    public const string RelightSource = "fagot du voyageur";

    /// <summary>Why a fire near the player cooks or not.</summary>
    public enum FireState
    {
        /// <summary>Burning (or smouldering by day): cooks.</summary>
        Lit,
        /// <summary>A hamlet fire out because the stores have no firewood: a fagot relights it.</summary>
        OutNoWood,
        /// <summary>A hamlet fire covered by the villagers (they have wood): nothing to do.</summary>
        OutCovered,
        /// <summary>The player's own fire, burnt out: a fagot relights it.</summary>
        PlayerFireOut,
    }

    static readonly List<Campfire> fires = new List<Campfire>();
    static float nextScan = -1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { fires.Clear(); nextScan = -1f; }

    /// <summary>Forces a rescan of the fires at the next lookup (a fire was placed or removed).</summary>
    public static void Invalidate() { nextScan = -1f; }

    /// <summary>A fire that cooks within <see cref="Radius"/> (not put out), or null.</summary>
    public static Campfire FindFire(Vector3 position) => Find(position, true);

    /// <summary>Any fire within <see cref="Radius"/>, lit or out, or null (to say why it does not cook).</summary>
    public static Campfire FindAnyFire(Vector3 position) => Find(position, false);

    static Campfire Find(Vector3 position, bool litOnly)
    {
        if (Time.time >= nextScan)
        {
            nextScan = Time.time + RescanSeconds;
            fires.Clear();
            fires.AddRange(Object.FindObjectsByType<Campfire>(FindObjectsSortMode.None));
        }
        Campfire best = null;
        float bestSq = Radius * Radius;
        for (int i = 0; i < fires.Count; i++)
        {
            Campfire f = fires[i];
            if (f == null || !f.isActiveAndEnabled || litOnly && f.ForceLit == false) continue;
            Vector3 d = f.transform.position - position;
            d.y = 0f;
            float sq = d.sqrMagnitude;
            if (sq <= bestSq) { bestSq = sq; best = f; }
        }
        return best;
    }

    /// <summary>The hamlet whose fire this is, or null (the player's fire, a vignette fire).</summary>
    public static NPCHamlet HamletOf(Campfire fire)
    {
        if (fire == null) return null;
        foreach (NPCHamlet h in NPCHamlet.All)
            if (h != null && h.Campfire == fire) return h;
        return null;
    }

    public static FireState StateOf(Campfire fire)
    {
        if (fire == null || fire.ForceLit != false) return FireState.Lit;
        if (PlayerCampfires.IsPlayerFire(fire)) return FireState.PlayerFireOut;
        NPCHamlet h = HamletOf(fire);
        HamletStores store = h != null ? HamletStores.ForHamlet(h) : null;
        return store != null && !store.Has(HamletResource.Firewood) ? FireState.OutNoWood : FireState.OutCovered;
    }

    /// <summary>The player carries a fagot to relight a fire.</summary>
    public static bool HasFagot()
    {
        return PlayerInventory.Instance != null && PlayerInventory.Instance.GetItemQuantity(MaterialCatalog.Faggot, "") > 0;
    }

    /// <summary>
    /// Puts one of the player's fagots on <paramref name="fire"/>: a hamlet fire gets
    /// <see cref="FagotFirewood"/> firewood in its stores (its keeper lights it again, ADR 0002),
    /// the player's own fire burns again for <see cref="PlayerCampfires.BurnHours"/>.
    /// False (nothing taken) if the fire needs no wood or there is no fagot.
    /// </summary>
    public static bool Relight(Campfire fire)
    {
        FireState state = StateOf(fire);
        if (state != FireState.OutNoWood && state != FireState.PlayerFireOut) return false;
        PlayerInventory inv = PlayerInventory.Instance;
        if (inv == null || !inv.RemoveItem(MaterialCatalog.Faggot, 1, "")) return false;

        string where;
        if (state == FireState.PlayerFireOut)
        {
            PlayerCampfires.Refuel(fire);
            where = "votre feu";
        }
        else
        {
            NPCHamlet h = HamletOf(fire);
            HamletStores store = HamletStores.ForHamlet(h);
            if (store != null) store.Add(HamletResource.Firewood, FagotFirewood, RelightSource);
            where = "le feu du hameau";
        }
        if (NotificationManager.Instance != null)
            NotificationManager.Instance.ShowSuccess("Vous ranimez " + where + " avec un fagot.");
        return true;
    }

    /// <summary>The player carries food that is not raw meat (dried meat, grilled meat, bread): it does not grill.</summary>
    public static string FirstNonRawFood()
    {
        PlayerInventory inv = PlayerInventory.Instance;
        if (inv == null) return null;
        foreach (InventoryItem it in inv.GetAllItems())
        {
            if (it == null || it.quantity <= 0 || string.IsNullOrEmpty(it.itemName)) continue;
            if (it.itemName.StartsWith(ConsumableCatalog.RawMeatPrefix, System.StringComparison.Ordinal)
                || it.itemName.StartsWith(ConsumableCatalog.CookedMeatPrefix, System.StringComparison.Ordinal)
                || FishCatalog.IsRawFish(it.itemName) || FishCatalog.IsCookedFish(it.itemName)) continue;
            if (it.itemName.Contains("viande") || it.itemName.Contains("poisson")) return it.itemName;
        }
        return null;
    }

    /// <summary>First raw meat or raw fish item of the inventory (the player's own, not a quest's), or null.</summary>
    public static string FirstRawMeat()
    {
        PlayerInventory inv = PlayerInventory.Instance;
        if (inv == null) return null;
        foreach (InventoryItem it in inv.GetAllItems())
            if (it != null && it.quantity > 0 && it.itemName != null && string.IsNullOrEmpty(it.questId)
                && (it.itemName.StartsWith(ConsumableCatalog.RawMeatPrefix, System.StringComparison.Ordinal) || FishCatalog.IsRawFish(it.itemName)))
                return it.itemName;
        return null;
    }

    /// <summary>viande_crue_raptor -> viande_grillee_raptor; poisson_cru_galet_gris -> poisson_grille_galet_gris.</summary>
    public static string CookedId(string rawId)
    {
        if (FishCatalog.IsRawFish(rawId)) return FishCatalog.CookedPrefix + rawId.Substring(FishCatalog.RawPrefix.Length);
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
