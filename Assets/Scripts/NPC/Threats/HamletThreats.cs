using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Night raids of the predators on the hamlet stores, simulated (SPEC_menace_hameaux, lot M1):
/// once a night (<see cref="HamletThreatConfig.RaidHour"/>), at most one try in the whole world,
/// drawn by <see cref="HamletThreatRules"/> from the live hamlets (stores, fire, hunters, palisade)
/// and the live ecosystem (raptor and bear territories, their hunger). A try that gets in takes a
/// little food (and hides for a bear), never below the ADR 0002 floor, may bite a villager
/// (<see cref="NPCInjuries"/>), and becomes a day-log line and a fact for the residents; a try seen
/// off becomes a sighting. Then the hamlet has a few nights of respite.
///
/// Nights are counted on <see cref="GameClock.TotalMinutes"/>; a time skip resolves the nights it
/// covers (<see cref="HamletThreatsRunner"/>, skip order 160) and the player learns of them on waking.
/// Sleeping in a hamlet is always safe (the player is never a target). No raid is simulated on the
/// hamlet the awake player stands in (the live raid is lot M3).
/// </summary>
public static partial class HamletThreats
{
    public static bool Enabled = true;

    const int NoNight = int.MinValue;
    static int lastNight = NoNight;
    static readonly Dictionary<string, int> respiteUntil = new Dictionary<string, int>();
    static System.Random rng = new System.Random();
    static readonly List<string> pendingNews = new List<string>();

    // ───────── Stats since launch (« menace bilan ») ─────────

    public static int Nights, Tries, Raids, FoodStolen, HidesStolen, Injuries, DefenceKills;
    public static float StatsSinceMinute;
    static readonly List<string> history = new List<string>();
    const int HistoryLength = 20;
    public static IReadOnlyList<string> History => history;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Enabled = true;
        ResetWorld();
        CreatureLife.KilledByHuman -= OnKilledByHuman;
        CreatureLife.KilledByHuman += OnKilledByHuman;
        CreatureLife.KilledByHuman -= OnRaiderKilled;
        CreatureLife.KilledByHuman += OnRaiderKilled;
        FaunaAlarm.Raised -= OnAlarm;
        FaunaAlarm.Raised += OnAlarm;
    }

    /// <summary>New world (scene loaded): no night resolved yet, no respite, nobody hurt, stats from zero.</summary>
    public static void ResetWorld()
    {
        lastNight = NoNight;
        respiteUntil.Clear();
        pendingNews.Clear();
        history.Clear();
        NPCInjuries.Clear();
        ResetLive();
        ResetWakeDraws();
        Nights = Tries = Raids = FoodStolen = HidesStolen = Injuries = DefenceKills = 0;
        StatsSinceMinute = NPCDayLogs.Now;
    }

    // ───────────────────────── Nights ─────────────────────────

    /// <summary>Index of the night whose raid minute is the last one at or before <paramref name="minute"/>.</summary>
    public static int NightIndex(float minute) => Mathf.FloorToInt((minute - HamletThreatConfig.RaidHour * 60f) / 1440f);

    public static float RaidMinute(int night) => night * 1440f + HamletThreatConfig.RaidHour * 60f;

    /// <summary>Live: resolves the raid minute(s) passed since the last frame.</summary>
    internal static void TickLive(float now)
    {
        int night = NightIndex(now);
        if (lastNight == NoNight) { lastNight = night; return; }   // never resolve the past of a fresh world
        while (lastNight < night) { lastNight++; ResolveNight(lastNight, true); }
    }

    /// <summary>Time skip: every raid minute in the skipped span, then the news for the waking player.</summary>
    internal static void CatchUp(TimeSkip skip)
    {
        FinishLive(true);   // a live raid in progress is resolved at once (SPEC §3.2)
        if (lastNight == NoNight) lastNight = NightIndex(skip.FromMinutes);
        int night = NightIndex(skip.ToMinutes);
        while (lastNight < night) { lastNight++; ResolveNight(lastNight, false); }
        drawnNights.Clear();   // drawn ahead for this skip (HamletThreats.Wake.cs); the night that woke the player is kept
        FlushNews();
    }

    static void ResolveNight(int night, bool live)
    {
        Nights++;
        if (!Enabled) return;
        List<NPCHamlet> hamlets;
        List<ThreatSite> sites = BuildSites(night, live, out hamlets);
        if (sites.Count == 0) return;
        // Drawn ahead at the start of a time skip (HamletThreats.Wake.cs), else now.
        if (!TakeDrawnNight(night, live, sites, out NightOutcome o, out bool forceLive))
            o = HamletThreatRules.ResolveNight(sites, night, rng);
        if (!o.attempted) return;
        // The awake player is there (or was woken by it): the raid is played in front of him (lot M3), never simulated.
        if (live && (sites[o.site].live || forceLive))
        {
            if (liveRaid == null && !StartLive(hamlets[o.site], sites[o.site], o, night) && forceLive) Apply(hamlets[o.site], sites[o.site], o, night, true);
            return;
        }
        Apply(hamlets[o.site], sites[o.site], o, night, live);
    }

    /// <summary>The console « menace simule »: a try on this hamlet now, with the same rules.</summary>
    public static string ForceTry(NPCHamlet hamlet, bool forceSuccess)
    {
        int night = lastNight == NoNight ? NightIndex(NPCDayLogs.Now) : lastNight;
        List<ThreatSite> sites = BuildSites(night, false, out List<NPCHamlet> hamlets);
        int i = hamlets.IndexOf(hamlet);
        if (i < 0) return "Ce hameau n'a pas de réserves";
        ThreatSite s = sites[i];
        if (forceSuccess) { s.fire = false; s.vigil = false; s.hunters = 0; s.palisade = false; }
        if (HamletThreatRules.Weight(s) <= 0f) { s.raptorDistance = 0f; }   // out of reach: raptors anyway
        NightOutcome o = HamletThreatRules.ResolveTry(s, i, rng);
        return Apply(hamlet, s, o, night, true);
    }

    // ───────────────────────── Sites ─────────────────────────

    struct Threat { public EcosystemTerritory territory; public float distance, hunger; }

    static readonly Dictionary<string, Threat> raptorOf = new Dictionary<string, Threat>();
    static readonly Dictionary<string, Threat> bearOf = new Dictionary<string, Threat>();

    /// <summary>One site per hamlet with stores, in <see cref="NPCHamlet.All"/> order (and the hamlets, same order).</summary>
    public static List<ThreatSite> BuildSites(int night, bool live, out List<NPCHamlet> hamlets)
    {
        var sites = new List<ThreatSite>();
        hamlets = new List<NPCHamlet>();
        raptorOf.Clear();
        bearOf.Clear();
        EcosystemModel model = EcosystemManager.Instance != null ? EcosystemManager.Instance.Model : null;

        foreach (NPCHamlet h in NPCHamlet.All)
        {
            HamletStores store = HamletStores.ForHamlet(h);
            if (h == null || store == null) continue;
            string key = store.ZoneId;
            Vector3 c = Center(h);
            Threat r = Nearest(model, c, CreatureSpeciesId.Velociraptor);
            Threat b = Nearest(model, c, CreatureSpeciesId.Bear);
            raptorOf[key] = r;
            bearOf[key] = b;

            int hunters = 0;
            foreach (NPCRoutine hunter in HunterRoster.Of(key))
                if (hunter != null && !NPCInjuries.IsInjured(hunter.NpcName)) hunters++;

            sites.Add(new ThreatSite
            {
                zoneId = key,
                raptorDistance = r.distance, bearDistance = b.distance,
                raptorHunger = r.hunger, bearHunger = b.hunger,
                food = store.Amount(HamletResource.Food), foodCapacity = store.Capacity(HamletResource.Food),
                foodFloor = ShopStock.Floor(store, HamletResource.Food),
                hides = store.Amount(HamletResource.Hides), hidesCapacity = store.Capacity(HamletResource.Hides),
                hidesFloor = ShopStock.Floor(store, HamletResource.Hides),
                fire = HamletStoresKeeper.FireCanBurn(h),
                vigil = HamletNightWatch.HasWatch(key),   // a guard or a hunter keeps the night watch (HamletNightWatch)
                hunters = hunters,
                palisade = HamletThreatConfig.HasPalisade(key),
                respiteUntilNight = respiteUntil.TryGetValue(key, out int until) ? until : int.MinValue,
                live = live && NearestPlayerPosition(c) is Vector3 player && Flat(player - c) < HamletThreatConfig.LivePlayerRadius,
            });
            hamlets.Add(h);
        }
        return sites;
    }

    static Threat Nearest(EcosystemModel model, Vector3 c, CreatureSpeciesId species)
    {
        var best = new Threat { distance = float.MaxValue };
        if (model == null) return best;
        foreach (EcosystemTerritory t in model.Territories)
        {
            if (t.species != species || t.members.Count == 0) continue;
            float d = Flat(t.center - c);
            if (d >= best.distance) continue;
            float hunger = 0f;
            foreach (AnimalRecord a in t.members) hunger += a.hunger;
            best = new Threat { territory = t, distance = d, hunger = hunger / t.members.Count };
        }
        return best;
    }

    public static Vector3 Center(NPCHamlet h) => h.Campfire != null ? h.Campfire.transform.position : h.GatheringPoint;

    static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }

    /// <summary>The local player (the news toast is shown on this screen).</summary>
    static Vector3? PlayerPosition()
    {
        PlayerControllerCC player = PlayerRegistry.Local;
        return player != null ? player.transform.position : (Vector3?)null;
    }

    /// <summary>World: the player nearest the hamlet (ADR 0003; solo: the only one; on a host, the clients' avatars too).</summary>
    static Vector3? NearestPlayerPosition(Vector3 near)
    {
        Transform player = PlayerAnchors.NearestTransform(near);
        return player != null ? player.position : (Vector3?)null;
    }

    // ───────────────────────── Outcome ─────────────────────────

    static string Apply(NPCHamlet hamlet, ThreatSite site, NightOutcome o, int night, bool live)
    {
        string key = site.zoneId;
        HamletStores store = HamletStores.Get(key);
        CreatureSpeciesId species = o.kind == ThreatKind.Bear ? CreatureSpeciesId.Bear : CreatureSpeciesId.Velociraptor;
        string place = HamletLabel.Of(key);
        float minute = Mathf.Max(RaidMinute(night), Mathf.Min(NPCDayLogs.Now, RaidMinute(night) + 60f));
        respiteUntil[key] = HamletThreatRules.RespiteUntil(o, night);
        Tries++;

        string who = o.kind == ThreatKind.Bear ? "un ours" : "des raptors";
        string bitten = null;
        if (o.success)
        {
            Raids++;
            int food = o.food > 0 && store != null && store.TryTake(HamletResource.Food, o.food, Source(o.kind)) ? o.food : 0;
            int hides = o.hides > 0 && store != null && store.TryTake(HamletResource.Hides, o.hides, Source(o.kind)) ? o.hides : 0;
            FoodStolen += food;
            HidesStolen += hides;
            FeedPredators(o.kind == ThreatKind.Bear ? bearOf : raptorOf, key, food);
            if (o.injury) bitten = BiteSomeone(key, species, minute);

            string loot = food > 0 ? $"{food} portion{(food > 1 ? "s" : "")} de vivres" : "presque rien";
            if (hides > 0) loot += $" et {hides} peau{(hides > 1 ? "x" : "")}";
            string line = (o.kind == ThreatKind.Bear ? "un ours a pillé" : "des raptors ont pillé") + " les réserves du hameau cette nuit"
                          + (food > 0 ? $" et emporté {loot}" : ", sans trouver grand-chose");
            TellResidents(key, "raid:" + night, (o.kind == ThreatKind.Bear ? "a appris qu'" : "a appris que ") + line, NPCFactKind.Event, species,
                          $"{who} {(o.kind == ThreatKind.Bear ? "a" : "ont")} pillé les réserves de {place}", minute, bitten);
            RaidEvents.RaiseRaid(key, species, food, hides);
            News(live, hamlet, RaidNews(who, o.kind == ThreatKind.Bear, place, food, hides, bitten));
        }
        else
        {
            TellResidents(key, "raid:" + night, $"a entendu {who} rôder autour du hameau cette nuit", NPCFactKind.Sighting, species,
                          $"{who} {(o.kind == ThreatKind.Bear ? "a" : "ont")} rôdé autour de {place}", minute, null);
        }

        OrderRiposte(key, (o.kind == ThreatKind.Bear ? bearOf : raptorOf).TryGetValue(key, out Threat pack) ? pack.territory : null, night);
        string entry = $"J{night + 1} {HourText()} {place} : {(o.success ? "raid" : "repoussé")} ({(o.kind == ThreatKind.Bear ? "ours" : "raptors")}, {Pct(o.chance)})"
                       + (o.success ? $" -{o.food}v{(o.hides > 0 ? $" -{o.hides}p" : "")}{(bitten != null ? $", {bitten} blessé" : "")}" : "");
        history.Add(entry);
        if (history.Count > HistoryLength) history.RemoveAt(0);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC)) Debug.Log("[Threat] " + entry);
        return entry;
    }

    static string HourText()
    {
        int h = Mathf.FloorToInt(HamletThreatConfig.RaidHour), m = Mathf.RoundToInt((HamletThreatConfig.RaidHour - h) * 60f);
        return $"{h:00}:{m:00}";
    }

    /// <summary>« 45 % » whatever the system culture.</summary>
    public static string Pct(float v) => Mathf.RoundToInt(v * 100f) + " %";

    static string Source(ThreatKind kind) => kind == ThreatKind.Bear ? "raid d'ours" : "raid de raptors";

    /// <summary>
    /// The player's toast, short (« Cette nuit, un ours a pillé les réserves de X : 3 vivres, 2 peaux.
    /// Y a été mordu. »): it must hold in a few lines of a notification.
    /// </summary>
    static string RaidNews(string who, bool bear, string place, int food, int hides, string bitten)
    {
        var parts = new List<string>();
        if (food > 0) parts.Add(food == 1 ? "1 portion de vivres" : $"{food} vivres");
        if (hides > 0) parts.Add($"{hides} peau{(hides > 1 ? "x" : "")}");
        string loot = parts.Count > 0 ? string.Join(", ", parts.ToArray()) : "presque rien";
        return $"Cette nuit, {who} {(bear ? "a" : "ont")} pillé les réserves de {place} : {loot}."
               + (bitten != null ? " " + BittenLine(bitten) : "");
    }

    /// <summary>
    /// « Y a été mordue. » after the NPC's gender (BACKLOG: accord en genre); unknown: « Y porte une morsure. »,
    /// which needs no agreement.
    /// </summary>
    static string BittenLine(string bitten)
    {
        string who = TextFormatter.FormatName(bitten);
        char g = NPCInjuries.GenderOf(bitten);
        return g == 'n' ? who + " porte une morsure." : who + " a été " + NPCInjuries.Agreed(g, "mordu") + ".";
    }

    /// <summary>The predators ate: the hunger of their territory drops (like a carcass).</summary>
    static void FeedPredators(Dictionary<string, Threat> of, string key, int food)
    {
        if (food <= 0 || !of.TryGetValue(key, out Threat t) || t.territory == null || t.territory.members.Count == 0) return;
        float each = food * HamletThreatConfig.HungerReliefPerPortion / t.territory.members.Count;
        foreach (AnimalRecord a in t.territory.members) EcosystemModel.Feed(a, each, 0f);
    }

    /// <summary>A villager who was outside (any resident not hurt yet) gets bitten; returns its name or null.</summary>
    static string BiteSomeone(string key, CreatureSpeciesId species, float minute)
    {
        var candidates = new List<NPCRoutine>();
        foreach (NPCRoutine r in HamletLabel.Residents(key))
            if (r != null && !NPCInjuries.IsInjured(r.NpcName)) candidates.Add(r);
        if (candidates.Count == 0) return null;
        NPCRoutine victim = candidates[rng.Next(candidates.Count)];
        if (!NPCInjuries.Injure(victim.NpcName, key, species, minute)) return null;
        Injuries++;
        string by = species == CreatureSpeciesId.Bear ? "un ours" : "un raptor";
        LogDay(victim.NpcName, "wound", $"s'est fait mordre par {by} cette nuit en défendant les réserves, et doit se reposer", true);
        return victim.NpcName;
    }

    static void TellResidents(string key, string logKey, string logText, NPCFactKind kind, CreatureSpeciesId species,
                              string factText, float minute, string except)
    {
        foreach (NPCRoutine r in HamletLabel.Residents(key))
        {
            if (r == null) continue;
            string name = r.NpcName;
            if (name != except) LogDay(name, logKey, logText, kind == NPCFactKind.Event);
            NPCFactBook.Learn(name, new NPCFact
            {
                kind = kind, zoneId = key, subject = species.ToString(), text = factText,
                gameMinute = minute, origin = name, hops = 0
            });
        }
    }

    /// <summary>A line in the NPC's day (third person, « a vu... »); notable lines go to its long memory.</summary>
    public static void LogDay(string npcName, string key, string text, bool notable)
    {
        NPCDayLog log = NPCDayLogs.For(npcName);
        if (log == null) return;
        log.Add(NPCDayLogs.Now, key, text, notable);
        if (notable && AIDialogueManager.Instance != null && GameClock.Instance != null)
            AIDialogueManager.Instance.Memory.AddSelfFact(npcName, $"Jour {GameClock.Instance.Day} : vous {NPCDayLog.ToSecondPerson(text)}.");
    }

    // ───────────────────────── News for the player ─────────────────────────

    static void News(bool live, NPCHamlet hamlet, string text)
    {
        if (!live) { pendingNews.Add(text); return; }
        if (hamlet != null) NetVisualFx.ShareToast(text, NotificationType.Warning, Center(hamlet), HamletThreatConfig.ToastRadius);   // clients' players near (mp_visuel)
        Vector3? p = PlayerPosition();
        if (p.HasValue && hamlet != null && Flat(p.Value - Center(hamlet)) < HamletThreatConfig.ToastRadius) Toast(text);
    }

    static void FlushNews()
    {
        if (pendingNews.Count == 0) return;
        // Several raids while away: the last one, then the count (« 3 raids en votre absence. »).
        string text = pendingNews.Count == 1 ? pendingNews[0] : pendingNews[pendingNews.Count - 1] + $" {pendingNews.Count} raids en votre absence.";
        Toast(text);
        NetVisualFx.ShareToast(text, NotificationType.Warning, null, 0f);   // every client's player was away too (mp_visuel)
        pendingNews.Clear();
    }

    static void Toast(string text)
    {
        if (NotificationManager.Instance != null) NotificationManager.Instance.ShowNotification(text, NotificationType.Warning, 6f);
    }

    // ───────────────────────── The player defends ─────────────────────────

    /// <summary>A raptor or bear the player kills by a hamlet at night defends it (reputation).</summary>
    static void OnKilledByHuman(CreatureLife victim, DamageInfo hit)
    {
        if (victim == null || hit.source != DamageSourceKind.Player) return;
        CreatureSpeciesId species = victim.Species;
        if (species != CreatureSpeciesId.Velociraptor && species != CreatureSpeciesId.Bear) return;
        GameClock clock = GameClock.Instance;
        if (clock == null) return;
        float h = clock.HourOfDay;
        if (h < HamletThreatConfig.NightStartHour && h >= HamletThreatConfig.NightEndHour) return;
        NPCHamlet hamlet = NPCHamlet.Nearest(victim.transform.position);
        if (hamlet == null || Flat(victim.transform.position - Center(hamlet)) > HamletThreatConfig.DefenceKillRadius) return;
        string key = HamletStores.KeyOf(hamlet);
        DefenceKills++;
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[Threat] le joueur a tué un {species} près de {HamletLabel.Of(key)} la nuit");
        RaidEvents.RaisePredatorKilled(key, species);
    }

    // ───────────────────────── Console helpers ─────────────────────────

    public static int RespiteNightsLeft(string key)
    {
        if (!respiteUntil.TryGetValue(key, out int until)) return 0;
        int tonight = NightIndex(NPCDayLogs.Now) + 1;
        return Mathf.Max(0, until - tonight);
    }

    /// <summary>Chance a try comes tonight, world-wide (now).</summary>
    public static float WorldChanceTonight(List<ThreatSite> sites)
    {
        return HamletThreatRules.AttemptChance(sites, NightIndex(NPCDayLogs.Now) + 1);
    }

    public static int LastNight => lastNight;

    // ───────────────────────── Save ─────────────────────────

    public static HamletThreatSaveData CaptureSaveData()
    {
        var data = new HamletThreatSaveData { lastNight = lastNight, hasLastNight = lastNight != NoNight, injuries = NPCInjuries.Capture() };
        CaptureLive(data);
        CaptureRipostes(data);
        foreach (KeyValuePair<string, int> kv in respiteUntil) data.respite.Add(new HamletRespite { zoneId = kv.Key, untilNight = kv.Value });
        return data;
    }

    /// <summary>Load (null for older saves: no respite, nobody hurt, nights counted from now).
    /// Applied at once if the runner exists, else when it starts (it resets a fresh world first).</summary>
    public static void ApplySaveData(HamletThreatSaveData data)
    {
        if (HamletThreatsRunner.Instance == null) { pendingSave = data; hasPendingSave = true; return; }
        ApplyNow(data);
    }

    internal static HamletThreatSaveData pendingSave;
    internal static bool hasPendingSave;

    internal static void ApplyNow(HamletThreatSaveData data)
    {
        ResetWorld();
        if (data == null) return;
        if (data.hasLastNight) lastNight = data.lastNight;
        if (data.respite != null) foreach (HamletRespite r in data.respite) if (r != null && r.zoneId != null) respiteUntil[r.zoneId] = r.untilNight;
        NPCInjuries.Restore(data.injuries);
        ApplyLive(data);
    }
}

[Serializable]
public class HamletRespite
{
    public string zoneId;
    public int untilNight;
}

[Serializable]
public class HamletThreatSaveData
{
    public int lastNight;
    public bool hasLastNight;
    public List<HamletRespite> respite = new List<HamletRespite>();
    public List<NPCInjury> injuries = new List<NPCInjury>();
    /// <summary>Live raid in progress at save time (zone empty: none): what it would still take, applied on load.</summary>
    public string liveRaidZone;
    public bool liveRaidBear;
    public int liveRaidFood, liveRaidHides;
    /// <summary>Hunters' ripostes ordered after a raid (lot M4).</summary>
    public List<SavedRiposte> ripostes = new List<SavedRiposte>();
}

/// <summary>
/// Drives <see cref="HamletThreats"/> in the hamlets' scene: the live nights, and the time skips
/// (<see cref="ITimeSkipListener"/>, order 160: after the stores at 150, before the needs at 180).
/// Installs itself with the hamlets, like <see cref="HamletStoresKeeper"/>.
/// </summary>
public class HamletThreatsRunner : MonoBehaviour, ITimeSkipListener
{
    public static HamletThreatsRunner Instance { get; private set; }

    public int SkipOrder => 160;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        TryInstall();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Instance = null; }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => TryInstall();

    static void TryInstall()
    {
        if (Instance != null || NPCHamlet.All.Count == 0) return;
        var go = new GameObject("HamletThreats");
        SceneManager.MoveGameObjectToScene(go, NPCHamlet.All[0].gameObject.scene);
        go.AddComponent<HamletThreatsRunner>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(this); return; }
        Instance = this;
        // A new world starts clean; a save applied before this runner existed is applied now.
        HamletThreats.ResetWorld();
        if (HamletThreats.hasPendingSave)
        {
            HamletThreatSaveData data = HamletThreats.pendingSave;
            HamletThreats.pendingSave = null;
            HamletThreats.hasPendingSave = false;
            HamletThreats.ApplyNow(data);
        }
    }

    void OnEnable() => TimeSkipBus.Register(this);
    void OnDisable() => TimeSkipBus.Unregister(this);

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    void Update()
    {
        GameClock clock = GameClock.Instance;
        if (clock == null || clock.IsSkipping || HamletStoresKeeper.Instance == null) return;
        if (NetSession.IsClientOnly) return;   // the host's raids: news, bubbles and shouts relayed (NetVisualFx, mp_visuel)
        HamletThreats.TickLive(clock.TotalMinutes);
        HamletThreats.TickLiveRaid();
        HamletAlarm.Tick();
    }

    public void OnTimeSkipped(TimeSkip skip)
    {
        if (NetSession.IsClientOnly) return;   // the host draws the nights (mp_visuel)
        HamletThreats.CatchUp(skip);
    }
}
