using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Runs the hamlet stores (<see cref="HamletStores"/>) over game time, one per Game scene:
///   - start: one store per <see cref="NPCHamlet"/>, filled 40-70 % (new game) or restored from the save;
///   - the hamlet fire burns firewood while it blazes; with no firewood it stays out (no vigil,
///     <see cref="HamletStores.FireCanBurn"/>);
///   - time skip (<see cref="ITimeSkipListener"/>, order 150, before the NPC routines): production
///     of the chores and burning of the fire resolved in one block over the skipped span, day by day;
///   - remembers the recent skips so a chore bout spanning one is not paid twice
///     (<see cref="SkippedMinutesSince"/>).
/// Every quantity runs on <see cref="GameClock.TotalMinutes"/> (monotonic) and
/// <see cref="GameClock.SimulationDeltaMinutes"/> (0 while paused or skipping).
/// </summary>
public class HamletStoresKeeper : MonoBehaviour, ITimeSkipListener
{
    /// <summary>Firewood a blazing hamlet fire burns per game hour: a base fire, bigger with more villagers
    /// (2 villagers: 2.5 a night of 10 h, 6 villagers: 4.5).</summary>
    const float FireBaseBurn = 0.15f, FireBurnPerVillager = 0.05f;
    const int FireMaxVillagers = 8;
    const float VillagerRecount = 10f;   // s between recounts of the villagers per hamlet
    const float NightStartHour = 20f, NightEndHour = 6f;   // fire hours assumed during a time skip
    const float AutoFireNightLevel = 0.5f;                 // a fire on automatic blazes from this darkness
    static readonly Vector2 NewGameLevel = new Vector2(0.4f, 0.7f);
    const string FireSource = "feu du hameau";

    public static HamletStoresKeeper Instance { get; private set; }

    public int SkipOrder => 150;

    struct Span { public float from, to; }
    static readonly List<Span> recentSkips = new List<Span>();
    static HamletStoresSaveData pendingSave;

    readonly Dictionary<NPCHamlet, float> burnDebt = new Dictionary<NPCHamlet, float>();
    static readonly Dictionary<string, int> villagers = new Dictionary<string, int>();
    float nextRecount;

    /// <summary>Firewood the fire of <paramref name="hamlet"/> burns per game hour while it blazes.</summary>
    public static float FireBurnPerHour(NPCHamlet hamlet)
    {
        return FireBaseBurn + FireBurnPerVillager * Mathf.Min(FireMaxVillagers, Villagers(HamletStores.KeyOf(hamlet)));
    }

    /// <summary>NPCs living in the hamlet (last count).</summary>
    public static int Villagers(string zoneId)
    {
        return zoneId != null && villagers.TryGetValue(zoneId, out int n) ? n : 0;
    }

    static void CountVillagers()
    {
        villagers.Clear();
        foreach (NPCRoutine r in NPCRoutine.Active)
        {
            string zone = r != null ? r.HamletZoneId : null;
            if (zone == null) continue;
            villagers.TryGetValue(zone, out int n);
            villagers[zone] = n + 1;
        }
    }

    // ───────────────────────── Install ─────────────────────────

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        TryInstall();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Instance = null; recentSkips.Clear(); pendingSave = null; villagers.Clear(); }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => TryInstall();

    static void TryInstall()
    {
        if (Instance != null || NPCHamlet.All.Count == 0) return;
        // Lives in the hamlets' scene: it goes away with the world, never leaks into the menu.
        var go = new GameObject("HamletStores");
        SceneManager.MoveGameObjectToScene(go, NPCHamlet.All[0].gameObject.scene);
        go.AddComponent<HamletStoresKeeper>();
        go.AddComponent<HamletStoresDisplay>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(this); return; }
        Instance = this;
        recentSkips.Clear();
        HamletStores.ClearRegistry();
        foreach (NPCHamlet h in NPCHamlet.All)
        {
            HamletStores s = HamletStores.Ensure(h);
            if (s == null) continue;
            foreach (HamletResource r in HamletStores.Resources)
                s.SetLevel01(r, Random.Range(NewGameLevel.x, NewGameLevel.y), "nouvelle partie");
        }
        if (pendingSave != null) { HamletStoresSaveData data = pendingSave; pendingSave = null; data.ApplyTo(); }
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[Hamlet] {NPCHamlet.All.Count} hameaux, réserves prêtes");
    }

    void OnEnable() => TimeSkipBus.Register(this);
    void OnDisable() => TimeSkipBus.Unregister(this);

    void OnDestroy()
    {
        if (Instance != this) return;
        Instance = null;
        HamletStores.ClearRegistry();
    }

    // ───────────────────────── Save ─────────────────────────

    /// <summary>Restores the save now if the stores exist, else when they are built (save applied before the keeper).</summary>
    public static void Restore(HamletStoresSaveData data)
    {
        if (data == null) return;   // old save: the new-game levels stay
        if (Instance != null) data.ApplyTo();
        else pendingSave = data;
    }

    // ───────────────────────── Live: the fire ─────────────────────────

    void LateUpdate()
    {
        GameClock clock = GameClock.Instance;
        float dtHours = clock != null ? clock.SimulationDeltaMinutes / 60f : 0f;
        if (Time.time >= nextRecount) { nextRecount = Time.time + VillagerRecount; CountVillagers(); }
        HealerRemedies.Tick(dtHours);   // the healers' afternoon: the herb sink
        foreach (NPCHamlet h in NPCHamlet.All)
        {
            if (h == null) continue;
            HamletStores store = HamletStores.ForHamlet(h);
            if (store == null) continue;
            if (dtHours > 0f) GatherDeadwood(store, dtHours);
            if (h.Campfire == null) continue;

            // No firewood: the fire stays out whatever the villagers or the daylight want.
            bool? wanted = store.Has(HamletResource.Firewood) ? h.Lit : false;
            if (h.Campfire.ForceLit != wanted) h.Campfire.ForceLit = wanted;

            bool blazing = wanted == true || (wanted == null && WorldDaylight.Night >= AutoFireNightLevel);
            if (blazing && dtHours > 0f) Burn(h, store, dtHours);
        }
    }

    void Burn(NPCHamlet hamlet, HamletStores store, float hours)
    {
        burnDebt.TryGetValue(hamlet, out float debt);
        debt += FireBurnPerHour(hamlet) * hours;
        int logs = Mathf.FloorToInt(debt);
        if (logs > 0)
        {
            int taken = Mathf.Min(logs, store.Amount(HamletResource.Firewood));
            if (taken > 0) store.TryTake(HamletResource.Firewood, taken, FireSource);
            debt = taken < logs ? 0f : debt - logs;   // ran dry: the fire dies, no debt carried
        }
        burnDebt[hamlet] = debt;
    }

    static void GatherDeadwood(HamletStores store, float hours)
    {
        int n = Villagers(store.ZoneId);
        if (n > 0) store.Add(HamletResource.Firewood, n * ChoreYield.DeadwoodPerDay * hours / 24f, ChoreYield.DeadwoodSource);
    }

    /// <summary>True if the hamlet's fire has wood to burn (else: out, no vigil). True without stores (no hamlet economy).</summary>
    public static bool FireCanBurn(NPCHamlet hamlet)
    {
        HamletStores store = HamletStores.ForHamlet(hamlet);
        return store == null || store.Has(HamletResource.Firewood);
    }

    // ───────────────────────── Time skip ─────────────────────────

    public void OnTimeSkipped(TimeSkip skip)
    {
        recentSkips.Add(new Span { from = skip.FromMinutes, to = skip.ToMinutes });
        float keepAfter = skip.ToMinutes - 2f * ChoreYield.MaxBoutMinutes;
        recentSkips.RemoveAll(s => s.to < keepAfter);
        CountVillagers();

        // Day by day: the chores fill the stores, then the night fire draws on them.
        float from = skip.FromMinutes;
        while (from < skip.ToMinutes)
        {
            float dayEnd = (Mathf.Floor(from / 1440f) + 1f) * 1440f;
            float to = Mathf.Min(skip.ToMinutes, dayEnd);
            ProduceDuring(from, to);
            foreach (NPCHamlet h in NPCHamlet.All)
            {
                HamletStores store = HamletStores.ForHamlet(h);
                if (store == null) continue;
                GatherDeadwood(store, (to - from) / 60f);
                float fireHours = HoursInWindow(from, to, NightStartHour, NightEndHour);
                if (fireHours > 0f && store.Has(HamletResource.Firewood)) Burn(h, store, fireHours);
            }
            from = to;
        }
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[Hamlet] saut de {skip.Hours:F1} h rattrapé : {Summary()}");
    }

    static void ProduceDuring(float from, float to)
    {
        foreach (NPCRoutine r in NPCRoutine.Active)
        {
            if (r == null) continue;
            HamletStores store = HamletStores.Get(r.HamletZoneId);
            if (store == null) continue;
            // Day already planned: its chore; else the trade's, or the expected draw of an NPC without trade.
            int day = 1 + Mathf.FloorToInt(from / 1440f);
            ChoreKind kind = r.ChoreDay == day ? r.TodaysChore : r.TradeChore;
            float start = r.WorkStartHour, end = r.WorkEndHour;
            if (end <= start) { start = 7.75f; end = 17.25f; }   // hours not drawn yet: the usual window
            if (r.MorningChoreOnly) end = Mathf.Min(end, ChoreYield.MorningChoreEndHour);   // healers, foragers: the morning
            // A wounded NPC rests (NPCInjuries): its wounded hours produce nothing (BACKLOG, menace M2).
            float worked = Mathf.Max(0f, HoursInWindow(from, to, start, end) - NPCInjuries.InjuredHoursIn(r.NpcName, from, to, start, end))
                           * ChoreYield.BoutDuty;
            if (kind == ChoreKind.Fish)
            {
                NPCInjuries.InjuredSpan(r.NpcName, from, to, out float hurtFrom, out float hurtTo);
                worked = Mathf.Max(0f, ChoreYield.FishingHoursIn(from, to) - ChoreYield.FishingHoursIn(hurtFrom, hurtTo)) * ChoreYield.BoutDuty;   // mornings and evenings
            }
            // Felling: the wood of the skip comes from the billets of the trees really felled (LumberWorld.SkipWork, order 145,
            // and NPCRoutine.LumberSkip for the hours without a tree): not paid here (bois_saut, user decision of 2026-12-16).
            if (kind == ChoreKind.Woodcut && LumberWorld.Instance != null && LumberWorld.Instance.isActiveAndEnabled) continue;
            if (kind != ChoreKind.None) ChoreYield.Credit(store, kind, worked, ChoreYield.SourceOf(kind), r.HerbFocus);
            else if (r.ChoreDay != day && r.DrawsUntypedChores) ChoreYield.CreditUntypedExpectation(store, worked);
        }
        // Then the healers' afternoon remedies (after the day's gathering is in the stores).
        foreach (NPCRoutine r in NPCRoutine.Active)
        {
            if (r == null || !HealerRemedies.IsHealer(r)) continue;
            float start = r.WorkStartHour, end = r.WorkEndHour;
            if (end <= start) { start = 7.75f; end = 17.25f; }
            float afternoonStart = Mathf.Max(start, ChoreYield.MorningChoreEndHour);
            float afternoon = HoursInWindow(from, to, afternoonStart, end) - NPCInjuries.InjuredHoursIn(r.NpcName, from, to, afternoonStart, end);
            HealerRemedies.CatchUp(r, HamletStores.Get(r.HamletZoneId), Mathf.Max(0f, afternoon));
        }
    }

    /// <summary>Game minutes skipped since <paramref name="minute"/> (a chore bout started then is paid for the rest only).</summary>
    public static float SkippedMinutesSince(float minute)
    {
        float total = 0f;
        foreach (Span s in recentSkips)
            if (s.to > minute) total += s.to - Mathf.Max(s.from, minute);
        return total;
    }

    /// <summary>
    /// Hours of the span [fromMin, toMin) (monotonic game minutes) that fall in the daily window
    /// [startHour, endHour) (wraps past midnight when endHour &lt; startHour).
    /// </summary>
    public static float HoursInWindow(float fromMin, float toMin, float startHour, float endHour)
    {
        if (toMin <= fromMin) return 0f;
        if (endHour < startHour) return HoursInWindow(fromMin, toMin, startHour, 24f) + HoursInWindow(fromMin, toMin, 0f, endHour);
        float total = 0f;
        for (float day = Mathf.Floor(fromMin / 1440f) * 1440f; day < toMin; day += 1440f)
        {
            float a = Mathf.Max(fromMin, day + startHour * 60f);
            float b = Mathf.Min(toMin, day + endHour * 60f);
            if (b > a) total += b - a;
        }
        return total / 60f;
    }

    static string Summary()
    {
        var parts = new List<string>();
        foreach (HamletStores s in HamletStores.All)
            parts.Add($"{s.DisplayName} {s.Amount(HamletResource.Food)}v/{s.Amount(HamletResource.Firewood)}b");
        return string.Join(", ", parts);
    }
}
