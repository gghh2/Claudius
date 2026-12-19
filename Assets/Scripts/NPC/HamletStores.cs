using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Resources a hamlet keeps in store (SPEC_survie §1.5, Lot 1 of the NPC plan). Fodder (hay, user decision of
/// 2026-12-16) only in a hamlet with a pen (<see cref="DomesticPen"/>): elsewhere its capacity is 0. New values go
/// at the end (the saves store the names, the arrays are indexed by value).
/// </summary>
public enum HamletResource { Food, Firewood, Hides, Herbs, Fodder }

/// <summary>
/// The stores of one hamlet (<see cref="NPCHamlet"/>), keyed by its zone id: the single source of
/// truth for what the hamlet has. Whole units only: fractional production (short or interrupted
/// chore bouts) accumulates per resource and only whole units enter the store.
///
/// Every change goes through <see cref="Add"/> / <see cref="TryTake"/> with a source reason, and is
/// published on <see cref="Changed"/>: the seam for the NPC day log and the fact exchange (Lot 3).
/// Producers: the chores (<see cref="ChoreYield"/>). Consumers: the hamlet fire
/// (<see cref="HamletStoresKeeper"/>), the NPC meals (Lot 2), the beasts of the pen (fodder, DomesticPen.Feed.cs).
/// A resource of capacity 0 (fodder without a pen) is never short (<see cref="Level01"/> = 1) and never listed.
/// </summary>
public class HamletStores
{
    public static readonly HamletResource[] Resources = (HamletResource[])Enum.GetValues(typeof(HamletResource));

    // Capacity: food in meals (2 days of 3 meals for the houses of the hamlet, at least 4 houses).
    const int FoodPerHome = 6, MinHomes = 4;
    const int FirewoodCapacity = 30;   // about 5 nights of fire
    const int HidesCapacity = 15, HerbsCapacity = 15;
    /// <summary>Bales of hay of a hamlet with a pen (a beast eats about one a day, DomesticPen.Feed.cs).</summary>
    public const int FodderCapacity = 20;
    const float ShortLevel = 0.2f, LowLevel = 0.4f;

    static readonly Dictionary<string, HamletStores> registry = new Dictionary<string, HamletStores>();

    /// <summary>(store, resource, whole units added (+) or taken (-), source reason).</summary>
    public static event Action<HamletStores, HamletResource, int, string> Changed;

    public string ZoneId { get; }
    public string DisplayName { get; }

    readonly int[] amount = new int[Resources.Length];
    readonly int[] capacity = new int[Resources.Length];
    readonly float[] pending = new float[Resources.Length];   // fractional production not yet a whole unit

    HamletStores(string zoneId, string displayName, int homes)
    {
        ZoneId = zoneId;
        DisplayName = displayName;
        int h = Mathf.Max(MinHomes, homes);
        capacity[(int)HamletResource.Food] = FoodPerHome * h;
        capacity[(int)HamletResource.Firewood] = FirewoodCapacity;
        capacity[(int)HamletResource.Hides] = HidesCapacity;
        capacity[(int)HamletResource.Herbs] = HerbsCapacity;
        capacity[(int)HamletResource.Fodder] = DomesticPen.AnyIn(zoneId) ? FodderCapacity : 0;
    }

    /// <summary>Raises the capacity of <paramref name="res"/> to <paramref name="value"/> (a pen found after the stores were built).</summary>
    public void EnsureCapacity(HamletResource res, int value)
    {
        if (capacity[(int)res] < value) capacity[(int)res] = value;
    }

    // ───────────────────────── Registry ─────────────────────────

    public static IEnumerable<HamletStores> All => registry.Values;

    /// <summary>Stores of the hamlet with this zone id, or null.</summary>
    public static HamletStores Get(string zoneId)
    {
        return !string.IsNullOrEmpty(zoneId) && registry.TryGetValue(zoneId, out HamletStores s) ? s : null;
    }

    /// <summary>Zone id used as the key of a hamlet (its ZoneId, its name when the id is empty).</summary>
    public static string KeyOf(NPCHamlet hamlet)
    {
        if (hamlet == null) return null;
        return string.IsNullOrEmpty(hamlet.ZoneId) ? hamlet.name : hamlet.ZoneId;
    }

    public static HamletStores ForHamlet(NPCHamlet hamlet) => Get(KeyOf(hamlet));

    /// <summary>Stores of the NPC's home hamlet (<see cref="NPCRoutine.HamletZoneId"/>), or null.</summary>
    public static HamletStores ForNpc(GameObject npc)
    {
        NPCRoutine routine = npc != null ? npc.GetComponent<NPCRoutine>() : null;
        return routine != null ? Get(routine.HamletZoneId) : null;
    }

    /// <summary>Creates the stores of <paramref name="hamlet"/> if missing (empty); returns them.</summary>
    public static HamletStores Ensure(NPCHamlet hamlet)
    {
        string key = KeyOf(hamlet);
        if (key == null) return null;
        if (!registry.TryGetValue(key, out HamletStores s))
        {
            registry[key] = s = new HamletStores(key, hamlet.name, hamlet.Homes.Count);
        }
        return s;
    }

    /// <summary>Forgets every store (new scene). The keeper rebuilds them.</summary>
    public static void ClearRegistry() => registry.Clear();

    /// <summary>True if the hamlet's fire has wood (see <see cref="HamletStoresKeeper.FireCanBurn"/>).</summary>
    public static bool FireCanBurn(NPCHamlet hamlet) => HamletStoresKeeper.FireCanBurn(hamlet);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { registry.Clear(); Changed = null; }

    // ───────────────────────── Stock ─────────────────────────

    public int Amount(HamletResource res) => amount[(int)res];
    public int Capacity(HamletResource res) => capacity[(int)res];
    /// <summary>Fill level 0..1; 1 for a resource the hamlet does not keep (capacity 0: nothing lacks).</summary>
    public float Level01(HamletResource res) => capacity[(int)res] > 0 ? (float)amount[(int)res] / capacity[(int)res] : 1f;
    public bool Has(HamletResource res) => amount[(int)res] > 0;

    /// <summary>
    /// Adds <paramref name="qty"/> (fractions accumulate; only whole units enter the store, up to the
    /// capacity). Returns the whole units actually stored.
    /// </summary>
    public int Add(HamletResource res, float qty, string source)
    {
        if (qty <= 0f) return 0;
        int i = (int)res;
        pending[i] += qty;
        int whole = Mathf.FloorToInt(pending[i]);
        if (whole <= 0) return 0;
        pending[i] -= whole;
        int stored = Mathf.Min(whole, capacity[i] - amount[i]);
        if (stored <= 0) { pending[i] = 0f; return 0; }   // full: the surplus is lost
        amount[i] += stored;
        Publish(res, stored, source);
        return stored;
    }

    /// <summary>Takes <paramref name="qty"/> whole units if the store has them all; false (nothing taken) otherwise.</summary>
    public bool TryTake(HamletResource res, int qty, string source)
    {
        if (qty <= 0) return true;
        int i = (int)res;
        if (amount[i] < qty) return false;
        amount[i] -= qty;
        Publish(res, -qty, source);
        return true;
    }

    /// <summary>Sets the level (0..1) directly: new game, console, save. Published as a change.</summary>
    public void SetLevel01(HamletResource res, float level01, string source)
    {
        SetAmount(res, Mathf.RoundToInt(Mathf.Clamp01(level01) * capacity[(int)res]), source);
    }

    public void SetAmount(HamletResource res, int value, string source)
    {
        int i = (int)res;
        int clamped = Mathf.Clamp(value, 0, capacity[i]);
        int delta = clamped - amount[i];
        amount[i] = clamped;
        pending[i] = 0f;
        if (delta != 0) Publish(res, delta, source);
    }

    void Publish(HamletResource res, int delta, string source)
    {
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[Hamlet] {DisplayName} {res} {(delta > 0 ? "+" : "")}{delta} ({source}) -> {Amount(res)}/{Capacity(res)}");
        Changed?.Invoke(this, res, delta, source);
    }

    // ───────────────────────── Text ─────────────────────────

    /// <summary>Short French note on what runs short (« le bois manque, les vivres sont bas »), or null if nothing.</summary>
    public string Describe()
    {
        var parts = new List<string>();
        foreach (HamletResource r in Resources)
        {
            if (capacity[(int)r] <= 0) continue;
            float level = Level01(r);
            if (level < ShortLevel) parts.Add(ShortText(r));
            else if (level < LowLevel) parts.Add(LowText(r));
        }
        return parts.Count > 0 ? string.Join(", ", parts) : null;
    }

    static string ShortText(HamletResource r)
    {
        switch (r)
        {
            case HamletResource.Food: return "les vivres manquent";
            case HamletResource.Firewood: return "le bois manque";
            case HamletResource.Hides: return "les peaux manquent";
            case HamletResource.Fodder: return "le fourrage manque";
            default: return "les herbes manquent";
        }
    }

    static string LowText(HamletResource r)
    {
        switch (r)
        {
            case HamletResource.Food: return "les vivres sont bas";
            case HamletResource.Firewood: return "le bois commence à manquer";
            case HamletResource.Hides: return "il reste peu de peaux";
            case HamletResource.Fodder: return "il reste peu de foin pour les bêtes";
            default: return "il reste peu d'herbes";
        }
    }

    /// <summary>French name of a resource (console, UI).</summary>
    public static string Label(HamletResource r)
    {
        switch (r)
        {
            case HamletResource.Food: return "vivres";
            case HamletResource.Firewood: return "bois";
            case HamletResource.Hides: return "peaux";
            case HamletResource.Fodder: return "fourrage";
            default: return "herbes";
        }
    }
}
