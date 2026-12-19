using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// The cash box of each hamlet (BUG-20261217-221720: « on ne voit pas les crédits des marchands »; there was
/// none, every shop paid without limit). World state, keyed by the hamlet's store zone id, shared by every
/// shop of the hamlet (the hunter, the smith and a travelling merchant at its halt all pay from it):
///   - full at first sight: <see cref="Capacity"/> = <see cref="BaseCredits"/> + <see cref="PerHomeCredits"/>
///     per house (the food capacity of <see cref="HamletStores"/> counts them), at most <see cref="MaxCredits"/>;
///   - refills by <see cref="RefillShare"/> of it each game day (the hamlet trades with the merchants on
///     the road), caught up lazily when looked at, never above the capacity by refill;
///   - pays what the traveller sells (<see cref="ShopStock.Sell"/>), receives what he buys (up to twice the capacity).
/// Saved with the shelves (<see cref="ShopStockSaveData"/>): an older save starts every box full.
/// </summary>
public static class HamletPurse
{
    public const int BaseCredits = 60, PerHomeCredits = 15, MaxCredits = 240;
    public const float RefillShare = 0.5f;
    const int FoodPerHome = 6, MinHomes = 4;   // as HamletStores

    [System.Serializable]
    public class Purse
    {
        public string zoneId;
        public int credits;
        public int day = -1;
    }

    static readonly Dictionary<string, Purse> purses = new Dictionary<string, Purse>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { purses.Clear(); }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Subscribe()
    {
        SceneManager.sceneUnloaded -= OnSceneUnloaded;
        SceneManager.sceneUnloaded += OnSceneUnloaded;
    }

    static void OnSceneUnloaded(Scene scene)
    {
        if (NPCHamlet.All.Count == 0) purses.Clear();   // the world goes away (same rule as the shelves)
    }

    static int Today => GameClock.Instance != null ? GameClock.Instance.Day : 1;

    public static IEnumerable<Purse> All => purses.Values;

    /// <summary>Credits the box of <paramref name="store"/> holds when full.</summary>
    public static int Capacity(HamletStores store)
    {
        if (store == null) return 0;
        int homes = Mathf.Max(MinHomes, store.Capacity(HamletResource.Food) / FoodPerHome);
        return Mathf.Min(MaxCredits, BaseCredits + PerHomeCredits * homes);
    }

    static Purse Of(HamletStores store)
    {
        if (store == null || string.IsNullOrEmpty(store.ZoneId)) return null;
        int cap = Capacity(store);
        if (!purses.TryGetValue(store.ZoneId, out Purse p))
            purses[store.ZoneId] = p = new Purse { zoneId = store.ZoneId, credits = cap, day = Today };
        int days = Today - p.day;
        if (days > 0)
        {
            if (p.credits < cap) p.credits = Mathf.Min(cap, p.credits + Mathf.RoundToInt(cap * RefillShare * days));
            p.day = Today;
        }
        return p;
    }

    /// <summary>Credits in the box of <paramref name="store"/> now (0 without a hamlet).</summary>
    public static int Credits(HamletStores store)
    {
        Purse p = Of(store);
        return p != null ? p.credits : 0;
    }

    public static bool CanPay(HamletStores store, int amount) => amount <= 0 || Credits(store) >= amount;

    /// <summary>The hamlet pays <paramref name="amount"/> (false and nothing paid if the box is short).</summary>
    public static bool TryPay(HamletStores store, int amount)
    {
        Purse p = Of(store);
        if (p == null) return false;
        if (amount <= 0) return true;
        if (p.credits < amount) return false;
        p.credits -= amount;
        return true;
    }

    /// <summary>The traveller paid the hamlet <paramref name="amount"/> (a purchase): into the box, up to twice its capacity.</summary>
    public static void Receive(HamletStores store, int amount)
    {
        Purse p = Of(store);
        if (p == null || amount <= 0) return;
        p.credits = Mathf.Min(2 * Capacity(store), p.credits + amount);
    }

    /// <summary>Replaces every box (load). Null or empty (older save): every box starts full when first seen.</summary>
    public static void Restore(IEnumerable<Purse> saved)
    {
        purses.Clear();
        if (saved == null) return;
        foreach (Purse p in saved)
            if (p != null && !string.IsNullOrEmpty(p.zoneId)) purses[p.zoneId] = p;
    }
}
