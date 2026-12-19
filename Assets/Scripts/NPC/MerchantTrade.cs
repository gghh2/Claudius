using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// The travelling merchants move goods between hamlets (Lot 4 of the NPC plan): at each halt the
/// merchant first sells from his cargo what the village lacks, then buys what it has in surplus
/// (abstract transfers through <see cref="HamletStores"/>, source « marchand »). He also notes the
/// village's shortages and surpluses as news (<see cref="NPCFact"/>, origin: himself) and tells
/// the residents what he learnt elsewhere: merchants carry news from hamlet to hamlet. His chat
/// context cites the real shortages (<see cref="RoadNewsLines"/>). Tuning lives here only.
/// </summary>
public static class MerchantTrade
{
    public const string Source = "marchand";
    /// <summary>Below this level a village buys from the merchant, who tops it up to <see cref="SellUpToLevel"/>.</summary>
    public const float ShortLevel = 0.4f, SellUpToLevel = 0.5f;
    /// <summary>Above this level a village sells its surplus to the merchant, down to <see cref="BuyDownToLevel"/>.</summary>
    public const float SurplusLevel = 0.7f, BuyDownToLevel = 0.6f;
    /// <summary>Units of each resource a merchant's mule carries.</summary>
    public const int MaxCargo = 10;
    public const int NewsToldPerHalt = 2;
    public const int NewsLinesInChat = 3;

    static readonly Dictionary<string, int[]> cargo = new Dictionary<string, int[]>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { cargo.Clear(); }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Subscribe()
    {
        SceneManager.sceneUnloaded -= OnSceneUnloaded;
        SceneManager.sceneUnloaded += OnSceneUnloaded;
    }

    static void OnSceneUnloaded(Scene scene)
    {
        if (NPCHamlet.All.Count == 0) cargo.Clear();
    }

    public static IEnumerable<KeyValuePair<string, int[]>> AllCargo => cargo;

    public static void RestoreCargo(Dictionary<string, int[]> saved)
    {
        cargo.Clear();
        if (saved != null) foreach (var kv in saved) cargo[kv.Key] = kv.Value;
    }

    public static int[] CargoOf(string merchant)
    {
        if (!cargo.TryGetValue(merchant, out int[] c)) cargo[merchant] = c = new int[HamletStores.Resources.Length];
        return c;
    }

    static bool DebugOn => GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC);

    // ───────────────────────── At a halt ─────────────────────────

    /// <summary>The merchant halts in <paramref name="village"/> (live arrival or time skip): trade, then news.</summary>
    public static void OnHalt(string merchant, string village)
    {
        if (string.IsNullOrEmpty(merchant) || string.IsNullOrEmpty(village)) return;
        QuestZone zone = WorldRouteGraph.Current != null ? WorldRouteGraph.Current.GetVillageZone(village) : null;
        HamletStores store = HamletTrade.MarketStore(zone);
        if (store == null) return;

        // What he sees on arrival is the news he carries away (before his own trade eases it).
        NoteVillage(merchant, store);
        TellResidents(merchant, store.ZoneId);

        int[] load = CargoOf(merchant);
        var log = new List<string>();
        foreach (HamletResource r in HamletStores.Resources)
        {
            if (r == HamletResource.Fodder) continue;   // the pen's hay stays home: no fodder trade
            int i = (int)r;
            // Sell what the village lacks.
            if (store.Level01(r) < ShortLevel && load[i] > 0)
            {
                int give = Mathf.Min(load[i], Mathf.CeilToInt(store.Capacity(r) * SellUpToLevel) - store.Amount(r));
                int stored = give > 0 ? store.Add(r, give, Source) : 0;
                load[i] -= stored;
                if (stored > 0) log.Add($"vend {stored} {HamletStores.Label(r)}");
            }
            // Buy what it has too much of (never its own share).
            else if (store.Level01(r) > SurplusLevel && load[i] < MaxCargo)
            {
                int spare = store.Amount(r) - Mathf.Max(Mathf.CeilToInt(store.Capacity(r) * BuyDownToLevel), ShopStock.Floor(store, r));
                int take = Mathf.Min(MaxCargo - load[i], spare);
                if (take > 0 && store.TryTake(r, take, Source)) { load[i] += take; log.Add($"achète {take} {HamletStores.Label(r)}"); }
            }
        }
        if (DebugOn && log.Count > 0) Debug.Log($"[Merchant] {merchant} à {store.DisplayName} : {string.Join(", ", log)}");
    }

    /// <summary>The merchant sees the village's shortages and surpluses himself (fresh news, 0 hop).</summary>
    static void NoteVillage(string merchant, HamletStores store)
    {
        float now = NPCDayLogs.Now;
        string hamlet = HamletLabel.Of(store.ZoneId);
        foreach (HamletResource r in HamletStores.Resources)
        {
            if (r == HamletResource.Fodder) continue;   // not news on the road (no fodder trade)
            string subject = r.ToString();
            float level = store.Level01(r);
            if (level < NPCFactSeeder.ShortageLevel)
                NPCFactBook.Learn(merchant, new NPCFact { kind = NPCFactKind.Shortage, zoneId = store.ZoneId, subject = subject,
                    text = $"on manque {Partitive(r, false)} à « {hamlet} »", gameMinute = now, origin = merchant, hops = 0 });
            else if (level >= NPCFactSeeder.RecoveredLevel)
                NPCFactBook.Forget(merchant, NPCFactKind.Shortage, store.ZoneId, subject);

            if (level > NPCFactSeeder.SurplusLevel)
                NPCFactBook.Learn(merchant, new NPCFact { kind = NPCFactKind.Surplus, zoneId = store.ZoneId, subject = subject,
                    text = $"« {hamlet} » a {Partitive(r, true)} à revendre", gameMinute = now, origin = merchant, hops = 0 });
            else
                NPCFactBook.Forget(merchant, NPCFactKind.Surplus, store.ZoneId, subject);
        }
    }

    /// <summary>The residents hear the merchant's freshest news about other places.</summary>
    static void TellResidents(string merchant, string zoneId)
    {
        List<NPCFact> news = NPCFactBook.Freshest(merchant, NewsToldPerHalt, f => f.zoneId == zoneId || f.hops >= NPCFactBook.MaxHops);
        if (news.Count == 0) return;
        foreach (NPCRoutine r in HamletLabel.Residents(zoneId))
            foreach (NPCFact f in news) NPCFactBook.Learn(r.NpcName, f.ToldBy(merchant));
    }

    // ───────────────────────── Chat ─────────────────────────

    /// <summary>Chat context lines: the shortages and surpluses the merchant knows on his road, or null.</summary>
    public static string RoadNewsLines(string merchant)
    {
        List<NPCFact> news = NPCFactBook.Freshest(merchant, NewsLinesInChat,
            f => f.kind != NPCFactKind.Shortage && f.kind != NPCFactKind.Surplus);
        if (news.Count == 0) return null;
        var sb = new StringBuilder("- CE QUI MANQUE OU ABONDE SUR VOTRE CIRCUIT (vous en faites commerce) :\n");
        foreach (NPCFact f in news)
            sb.Append("  • ").Append(f.text).Append(f.hops > 0 && !string.IsNullOrEmpty(f.origin) ? $" (d'après {f.origin})" : "").Append(".\n");
        return sb.ToString().TrimEnd('\n');
    }

    /// <summary>« du bois / des vivres » (affirmative) or « de bois / d'herbes » (after « manque »).</summary>
    static string Partitive(HamletResource r, bool affirmative)
    {
        switch (r)
        {
            case HamletResource.Food:     return affirmative ? "des vivres" : "de vivres";
            case HamletResource.Firewood: return affirmative ? "du bois" : "de bois";
            case HamletResource.Hides:    return affirmative ? "des peaux" : "de peaux";
            case HamletResource.Herbs:    return affirmative ? "des herbes" : "d'herbes";
            default:                      return (affirmative ? "des " : "de ") + HamletStores.Label(r);
        }
    }
}
