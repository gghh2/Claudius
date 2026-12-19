using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Fish stocks in the save (SPEC_peche §3.2), by « water|species » key; and the player's line state.</summary>
[Serializable]
public class FishStocksSaveData
{
    public float gameMinute;
    public List<string> keys = new List<string>();
    public List<float> counts = new List<float>();
    /// <summary>Old saves only: the player's line lost its hook. Now <see cref="EquipmentSaveData.hookLost"/> (per character).</summary>
    public bool hookLost;
}

/// <summary>
/// Fish stocks per (water, species) (SPEC_peche §3.2): a count N and a capacity K
/// (<see cref="FishCatalog.Capacity"/>). N grows back logistically on continuous game time
/// (dN/dday = r N (1 − N/K), r 0.35, the grand dos-vert 0.1), never below
/// <see cref="FishCatalog.FloorShare"/> of K (refuges), minus a small abstract take by the pterosaurs
/// (<see cref="FlyerTakePerDay"/>) and their real dives near the player (<see cref="TakeByFlyer"/>).
/// A catch (player, NPC fisher) takes one fish. Time skip: <see cref="ITimeSkipListener"/>, order 110
/// (after the ecosystem, before the hamlet stores and the NPC chores that take their catch).
/// NPC fishers: <see cref="CreditFisher"/> (a bout ended) and <see cref="CreditHamlet"/> (time-skip
/// catch-up through <see cref="ChoreYield.Credit"/>): Food 1.3 / h worked × min(1, N/K × 1.4), each
/// portion one fish out of the water; day log tally, news (a water below 30 %, a big catch).
/// Saved (<see cref="FishStocksSaveData"/>); a new game starts full. Logs « [Fish] ».
/// </summary>
public class FishStocks : MonoBehaviour, ITimeSkipListener
{
    public const float NpcFoodPerHour = 1.3f;
    public const float NpcStockFactor = 1.4f;
    /// <summary>Abstract take of the pterosaurs, share of K per game day (lakes and rivers alike).</summary>
    public const float FlyerTakePerDay = 0.01f;
    /// <summary>A pterosaur dive near the player takes a fish this often.</summary>
    public const float FlyerDiveCatchChance = 0.4f;
    /// <summary>Below this share of its capacity a water « ne donne plus » (news); above <see cref="RecoveredShare"/> it is forgotten.</summary>
    public const float ShortageShare = 0.3f, RecoveredShare = 0.45f;
    const float StepDays = 0.25f;
    const float RefreshSeconds = 5f;
    const string FactPrefix = "Fish:";

    class Stock
    {
        public FishWater water;
        public FishSpecies species;
        public int capacity;
        public float count;
        public string Key => water.id + "|" + species.id;
    }

    static readonly List<Stock> stocks = new List<Stock>();
    static readonly Dictionary<string, Stock> byKey = new Dictionary<string, Stock>();
    static FishStocksSaveData pending;     // applied when the waters are built
    static float lastMinute = -1f;
    static bool ready;
    static FishStocks runner;
    static bool showMap;

    // NPC fishers: today's catch per NPC (day log, Tab overlay) and the water of each hamlet.
    class FisherDay { public int day; public string waterId; public float hours; public readonly Dictionary<string, int> fish = new Dictionary<string, int>(); public float carry; public bool trophyTold; }
    static readonly Dictionary<string, FisherDay> fishers = new Dictionary<string, FisherDay>();
    static readonly Dictionary<string, string> hamletWater = new Dictionary<string, string>();
    static readonly Dictionary<string, float> hamletCarry = new Dictionary<string, float>();
    static readonly HashSet<string> shortWaters = new HashSet<string>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Clear();
        runner = null;
        pending = null;
        showMap = false;
    }

    static void Clear()
    {
        stocks.Clear();
        byKey.Clear();
        fishers.Clear();
        hamletWater.Clear();
        hamletCarry.Clear();
        shortWaters.Clear();
        lastMinute = -1f;
        ready = false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode != LoadSceneMode.Single) return;
        if (scene.name == SceneNames.MainMenu) { Clear(); pending = null; return; }   // the next game starts full
        if (scene.name != SceneNames.Game) return;
        Clear();   // the waters are rebuilt for this scene; a pending load is applied then
        if (runner == null) runner = new GameObject("FishStocks").AddComponent<FishStocks>();
    }

    void OnEnable() => TimeSkipBus.Register(this);
    void OnDisable() => TimeSkipBus.Unregister(this);

    void OnDestroy()
    {
        if (runner == this) runner = null;
    }

    float nextRefresh;

    void Update()
    {
        if (Time.time < nextRefresh) return;
        nextRefresh = Time.time + RefreshSeconds;
        Advance();
    }

    public int SkipOrder => 110;

    public void OnTimeSkipped(TimeSkip skip) => Advance();

    static float Now => GameClock.Instance != null ? GameClock.Instance.TotalMinutes : 0f;

    // ───────────────────────── Build and growth ─────────────────────────

    static void EnsureReady()
    {
        if (ready) return;
        ready = true;
        foreach (FishWater w in FishWaters.All)
            foreach (FishSpecies s in FishCatalog.Species)
            {
                int k = FishCatalog.Capacity(s, w);
                if (k <= 0) continue;
                var st = new Stock { water = w, species = s, capacity = k, count = k };
                stocks.Add(st);
                byKey[st.Key] = st;
            }
        lastMinute = Now;
        if (pending != null) { ApplyNow(pending); pending = null; }
    }

    /// <summary>Brings every stock to the current game minute (growth, pterosaurs).</summary>
    public static void Advance()
    {
        EnsureReady();
        float now = Now;
        if (lastMinute < 0f || now < lastMinute) { lastMinute = now; return; }
        float days = (now - lastMinute) / 1440f;
        if (days <= 0f) return;
        lastMinute = now;
        int steps = Mathf.Max(1, Mathf.CeilToInt(days / StepDays));
        float dt = days / steps;
        foreach (Stock s in stocks)
        {
            float n = s.count, k = s.capacity, floor = k * FishCatalog.FloorShare;
            for (int i = 0; i < steps; i++)
            {
                n += s.species.growthPerDay * n * (1f - n / k) * dt - FlyerTakePerDay * k * dt;
                n = Mathf.Clamp(n, floor, k);
            }
            s.count = n;
        }
    }

    // ───────────────────────── Queries ─────────────────────────

    /// <summary>N / K of a species in a water (0 if absent).</summary>
    public static float Ratio(FishWater w, FishSpecies s)
    {
        EnsureReady();
        return w != null && s != null && byKey.TryGetValue(w.id + "|" + s.id, out Stock st) ? st.count / st.capacity : 0f;
    }

    /// <summary>ΣN / ΣK of a water (0 without fish).</summary>
    public static float WaterRatio(FishWater w)
    {
        EnsureReady();
        if (w == null) return 0f;
        float n = 0f, k = 0f;
        foreach (Stock s in stocks) if (s.water == w) { n += s.count; k += s.capacity; }
        return k > 0f ? n / k : 0f;
    }

    /// <summary>The species of a water with their stock (N, K).</summary>
    public static List<KeyValuePair<FishSpecies, Vector2>> SpeciesIn(FishWater w)
    {
        EnsureReady();
        var list = new List<KeyValuePair<FishSpecies, Vector2>>();
        foreach (Stock s in stocks)
            if (s.water == w) list.Add(new KeyValuePair<FishSpecies, Vector2>(s.species, new Vector2(s.count, s.capacity)));
        return list;
    }

    /// <summary>
    /// Draws the species of a catch in <paramref name="w"/>: weight N × hour factor × the gear's bias
    /// (<paramref name="spear"/>), the grand dos-vert only on the line in water at least
    /// <paramref name="castDepth"/> 1.2 m deep (else ×0.2). Null if the water holds no fish for that gear.
    /// </summary>
    public static FishSpecies PickSpecies(FishWater w, bool spear, float castDepth, float hour)
    {
        EnsureReady();
        float total = 0f;
        var weights = new List<KeyValuePair<FishSpecies, float>>();
        foreach (Stock s in stocks)
        {
            if (s.water != w) continue;
            float bias = spear ? s.species.spearBias : s.species.lineBias;
            if (!spear && s.species.habitat.minDepth > 0f && castDepth < FishCatalog.DeepWater - 0.2f) bias *= 0.2f;
            float weight = s.count * FishCatalog.HourFactor(s.species, hour) * bias;
            if (weight <= 0f) continue;
            weights.Add(new KeyValuePair<FishSpecies, float>(s.species, weight));
            total += weight;
        }
        if (total <= 0f) return null;
        float roll = UnityEngine.Random.value * total;
        foreach (var kv in weights)
        {
            roll -= kv.Value;
            if (roll <= 0f) return kv.Key;
        }
        return weights[weights.Count - 1].Key;
    }

    /// <summary>
    /// How good the fishing is in <paramref name="w"/> for the gear at this hour (0..1): the stock
    /// share weighted by the bias and the hour of each species (<paramref name="hour"/> &lt; 0: the hour ignored,
    /// the spear's plain N / K, SPEC_peche §4.2).
    /// </summary>
    public static float Quality(FishWater w, bool spear, float hour)
    {
        EnsureReady();
        float n = 0f, k = 0f;
        foreach (Stock s in stocks)
        {
            if (s.water != w) continue;
            float b = (spear ? s.species.spearBias : s.species.lineBias) * (hour < 0f ? 1f : FishCatalog.HourFactor(s.species, hour));
            n += s.count * b;
            k += s.capacity * Mathf.Max(0.0001f, spear ? s.species.spearBias : s.species.lineBias);
        }
        return k > 0f ? Mathf.Clamp01(n / k * WeatherSystem.FishingFactor(spear)) : 0f; // weather (SPEC_meteo §4.4)
    }

    /// <summary>Takes <paramref name="n"/> fish of a species (never below the floor). Returns what was taken.</summary>
    public static float Take(FishWater w, FishSpecies s, float n)
    {
        EnsureReady();
        if (w == null || s == null || n <= 0f || !byKey.TryGetValue(w.id + "|" + s.id, out Stock st)) return 0f;
        float floor = st.capacity * FishCatalog.FloorShare;
        float taken = Mathf.Min(n, Mathf.Max(0f, st.count - floor));
        st.count -= taken;
        return taken;
    }

    // ───────────────────────── Player line state ─────────────────────────

    /// <summary>
    /// Transition only (ADR 0003 step 0.3b): the local player's line state, now <see cref="PlayerEquipment.HookLost"/>
    /// (PlayerIdentity.EquipmentOf(who).HookLost). Do not use in new code.
    /// </summary>
    public static bool HookLost
    {
        get { PlayerEquipment e = PlayerRegistry.LocalEquipment; return e != null && e.HookLost; }
        set { PlayerEquipment e = PlayerRegistry.LocalEquipment; if (e != null) e.HookLost = value; }
    }

    // ───────────────────────── Pterosaurs ─────────────────────────

    /// <summary>A pterosaur skimmed the water at <paramref name="p"/> (near the player): sometimes takes a fish (not a dos-vert).</summary>
    public static void TakeByFlyer(Vector3 p)
    {
        if (UnityEngine.Random.value > FlyerDiveCatchChance) return;
        FishWater w = FishWaters.At(p, 16f);
        if (w == null) return;
        FishSpecies s = PickSpecies(w, false, 0f, GameClock.Instance != null ? GameClock.Instance.HourOfDay : 12f);
        if (s == null || s.id == FishCatalog.GreenBack) return;
        Take(w, s, 1f);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
            Debug.Log($"[Fish] un ptérosaure prend un {s.displayName.ToLowerInvariant()} dans {w.label}");
    }

    // ───────────────────────── NPC fishers ─────────────────────────

    /// <summary>The water a hamlet fishes in (nearest within <see cref="NPCWorkplaces.MaxCommute"/> of its fire), or null.</summary>
    public static FishWater WaterOfHamlet(string zoneId)
    {
        if (string.IsNullOrEmpty(zoneId)) return null;
        if (hamletWater.TryGetValue(zoneId, out string id)) return id != null ? FishWaters.ById(id) : null;
        FishWater w = null;
        foreach (NPCHamlet h in NPCHamlet.All)
            if (h != null && HamletStores.KeyOf(h) == zoneId) { w = FishWaters.Nearest(h.GatheringPoint, NPCWorkplaces.MaxCommute); break; }
        hamletWater[zoneId] = w != null ? w.id : null;
        return w;
    }

    /// <summary>
    /// A fisher's bout ended (<paramref name="hours"/> worked at <paramref name="spot"/>): food for the
    /// hamlet, fish out of the water, today's tally for the day log.
    /// </summary>
    public static void CreditFisher(HamletStores store, string npcName, Vector3 spot, float hours, string source)
    {
        if (store == null || hours <= 0f) return;
        Advance();
        FishWater w = FishWaters.Nearest(spot, 40f) ?? WaterOfHamlet(store.ZoneId);
        FisherDay day = Tally(npcName, w);
        day.hours += hours;
        if (w == null) return;
        float portions = NpcFoodPerHour * hours * Mathf.Min(1f, WaterRatio(w) * NpcStockFactor) + day.carry;
        int whole = Mathf.FloorToInt(portions);
        day.carry = portions - whole;
        int food = CatchPortions(w, whole, day.fish, npcName, store.ZoneId);
        if (food > 0) store.Add(HamletResource.Food, food, source);
        CheckShortage(w);
    }

    /// <summary>Time-skip catch-up of a fisher (<see cref="ChoreYield.Credit"/>): same yield, at the hamlet's water, no tally.</summary>
    public static void CreditHamlet(HamletStores store, float hours, string source)
    {
        if (store == null || hours <= 0f) return;
        Advance();
        FishWater w = WaterOfHamlet(store.ZoneId);
        if (w == null) return;
        hamletCarry.TryGetValue(store.ZoneId, out float carry);
        float portions = NpcFoodPerHour * hours * Mathf.Min(1f, WaterRatio(w) * NpcStockFactor) + carry;
        int whole = Mathf.FloorToInt(portions);
        hamletCarry[store.ZoneId] = portions - whole;
        int food = CatchPortions(w, whole, null, null, store.ZoneId);
        if (food > 0) store.Add(HamletResource.Food, food, source);
        CheckShortage(w);
    }

    /// <summary>Takes fish worth <paramref name="portions"/> food out of <paramref name="w"/>; returns the food actually caught.</summary>
    static int CatchPortions(FishWater w, int portions, Dictionary<string, int> tally, string npcName, string zoneId)
    {
        float hour = GameClock.Instance != null ? GameClock.Instance.HourOfDay : 8f;
        int food = 0;
        for (int i = 0; i < portions * 2 && food < portions; i++)   // a few draws may land on an empty species
        {
            FishSpecies s = PickSpecies(w, false, w.maxDepth, hour);
            if (s == null) break;
            if (Take(w, s, 1f) < 0.5f) continue;
            food += s.portions;
            if (tally != null) { tally.TryGetValue(s.id, out int c); tally[s.id] = c + 1; }
            if (s.id == FishCatalog.GreenBack && npcName != null) BigCatchNews(npcName, zoneId, w);
        }
        return food;
    }

    static FisherDay Tally(string npcName, FishWater w)
    {
        int today = GameClock.Instance != null ? GameClock.Instance.Day : 0;
        string key = npcName ?? "";
        if (!fishers.TryGetValue(key, out FisherDay d) || d.day != today)
            fishers[key] = d = new FisherDay { day = today };
        if (w != null) d.waterId = w.id;
        return d;
    }

    /// <summary>
    /// Day log line of a fisher (NPCDayLogFeeder): « a pêché 4 écailles-cuivre et 1 galet-gris à « Étang aux
    /// roseaux » (environ 3 h) », or « a pêché environ 2 h à …, mais ça ne mordait pas ». Null if no fishing today.
    /// </summary>
    public static string DayLogLine(string npcName, float hours)
    {
        if (!fishers.TryGetValue(npcName ?? "", out FisherDay d) || GameClock.Instance == null || d.day != GameClock.Instance.Day) return null;
        FishWater w = d.waterId != null ? FishWaters.ById(d.waterId) : null;
        string where = w != null ? " à " + w.label : "";
        float rounded = Mathf.Max(0.5f, Mathf.Round(hours * 2f) / 2f);
        if (d.fish.Count == 0) return $"a pêché environ {rounded:0.#} h{where}, mais ça ne mordait pas";
        var parts = new List<string>();
        foreach (var kv in d.fish)
        {
            FishSpecies s = FishCatalog.Get(kv.Key);
            if (s == null) continue;
            parts.Add(kv.Value == 1 ? "un " + s.displayName.ToLowerInvariant() : kv.Value + " " + s.plural);
        }
        string list = parts.Count > 1 ? string.Join(", ", parts.GetRange(0, parts.Count - 1)) + " et " + parts[parts.Count - 1] : parts[0];
        return $"a pêché {list}{where} (environ {rounded:0.#} h)";
    }

    /// <summary>True if the fisher caught a grand dos-vert today (a notable day log line).</summary>
    public static bool CaughtTrophyToday(string npcName)
    {
        return fishers.TryGetValue(npcName ?? "", out FisherDay d) && GameClock.Instance != null && d.day == GameClock.Instance.Day
               && d.fish.ContainsKey(FishCatalog.GreenBack);
    }

    /// <summary>True once per day after a grand dos-vert (the long memory of the fisher, NPCDayLogFeeder).</summary>
    public static bool TakeTrophyNews(string npcName)
    {
        if (!CaughtTrophyToday(npcName)) return false;
        FisherDay d = fishers[npcName ?? ""];
        if (d.trophyTold) return false;
        d.trophyTold = true;
        return true;
    }

    /// <summary>« (Étang aux roseaux, 4 prises) » for the Tab overlay, or "".</summary>
    public static string TabSuffix(string npcName)
    {
        if (!fishers.TryGetValue(npcName ?? "", out FisherDay d) || GameClock.Instance == null || d.day != GameClock.Instance.Day) return "";
        FishWater w = d.waterId != null ? FishWaters.ById(d.waterId) : null;
        int n = 0;
        foreach (int c in d.fish.Values) n += c;
        return $" ({(w != null ? w.label + ", " : "")}{n} prise{(n > 1 ? "s" : "")})";
    }

    // ───────────────────────── News ─────────────────────────

    static void CheckShortage(FishWater w)
    {
        float ratio = WaterRatio(w);
        if (ratio < ShortageShare && shortWaters.Add(w.id))
        {
            foreach (string zone in HamletsFishing(w))
                Seed(zone, NPCFactKind.Shortage, FactPrefix + w.id, $"{Capitalize(w.label)} est vidé de ses poissons : ça ne mord plus");
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC)) Debug.Log($"[Fish] {w.label} surpêché ({ratio * 100f:0} %)");
        }
        else if (ratio >= RecoveredShare && shortWaters.Remove(w.id))
        {
            foreach (string zone in HamletsFishing(w))
                foreach (NPCRoutine r in HamletLabel.Residents(zone))
                    NPCFactBook.Forget(r.NpcName, NPCFactKind.Shortage, zone, FactPrefix + w.id);
        }
    }

    static void BigCatchNews(string npcName, string zoneId, FishWater w)
    {
        if (string.IsNullOrEmpty(zoneId)) return;
        int day = GameClock.Instance != null ? GameClock.Instance.Day : 0;
        Seed(zoneId, NPCFactKind.Event, "FishTrophy:" + npcName + ":" + day, $"{npcName} a sorti un grand dos-vert de {w.label}");
    }

    static void Seed(string zoneId, NPCFactKind kind, string subject, string text)
    {
        float now = NPCDayLogs.Now;
        foreach (NPCRoutine r in HamletLabel.Residents(zoneId))
            NPCFactBook.Learn(r.NpcName, new NPCFact { kind = kind, zoneId = zoneId, subject = subject, text = text, gameMinute = now, origin = r.NpcName, hops = 0 });
    }

    static List<string> HamletsFishing(FishWater w)
    {
        var zones = new List<string>();
        foreach (NPCHamlet h in NPCHamlet.All)
        {
            string key = HamletStores.KeyOf(h);
            if (key != null && WaterOfHamlet(key) == w) zones.Add(key);
        }
        return zones;
    }

    static string Capitalize(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

    // ───────────────────────── Dialogue ─────────────────────────

    /// <summary>
    /// For the NPC context of a fisher (<see cref="NPCWorkplaces.IsFisherRole"/>): the best water within
    /// 600 m right now, and whether its own water is overfished. Null for other roles.
    /// </summary>
    public static string FisherLine(string role, Vector3? position)
    {
        if (!NPCWorkplaces.IsFisherRole(role) || !position.HasValue) return null;
        Advance();
        FishWater best = null;
        float bestRatio = -1f;
        foreach (FishWater w in FishWaters.All)
        {
            float ratio = WaterRatio(w);
            if (ratio <= bestRatio || !Within(w, position.Value, 600f)) continue;
            best = w;
            bestRatio = ratio;
        }
        if (best == null) return null;
        bool woman = QuestTokenDetector.NormalizeForMatch(role).Contains("pecheuse");
        var sb = new StringBuilder("Pêche : vous êtes ").Append(woman ? "pêcheuse" : "pêcheur").Append(" de métier. ");
        if (NearPost(position.Value))
            sb.Append("Vous pêchez d'habitude depuis le ponton du hameau, matin et soir, quand ça mord. ");
        sb.Append("En ce moment, le meilleur coin à moins d'une demi-heure de marche est ");
        sb.Append(best.label).Append(bestRatio > 0.7f ? " (ça mord bien)" : bestRatio > 0.4f ? " (ça mord un peu)" : " (même là, ça mord mal)");
        FishWater mine = FishWaters.Nearest(position.Value, NPCWorkplaces.MaxCommute);
        if (mine != null && mine != best && WaterRatio(mine) < ShortageShare)
            sb.Append(" ; ").Append(mine.label).Append(" ne donne presque plus rien");
        sb.Append(". Le voyageur peut pêcher à la ligne (canne, hameçons) ou à la foëne ; vous pouvez le conseiller s'il demande.");
        return sb.ToString();
    }

    static bool NearPost(Vector3 p)
    {
        float sq = NPCWorkplaces.MaxCommute * NPCWorkplaces.MaxCommute;
        foreach (FishingPost post in FishingPost.All)
        {
            if (post == null) continue;
            float dx = post.StandPoint.x - p.x, dz = post.StandPoint.z - p.z;
            if (dx * dx + dz * dz <= sq) return true;
        }
        return false;
    }

    static bool Within(FishWater w, Vector3 p, float distance)
    {
        var q = new Vector2(p.x, p.z);
        float sq = distance * distance;
        foreach (Vector2 c in w.cells) if ((c - q).sqrMagnitude <= sq) return true;
        return false;
    }

    // ───────────────────────── Console ─────────────────────────

    /// <summary>Sets every stock of <paramref name="waterId"/> (« tous »: all) to <paramref name="share"/> of K (floor kept).</summary>
    public static int SetShare(string waterId, float share)
    {
        Advance();
        int n = 0;
        foreach (Stock s in stocks)
        {
            if (waterId != "tous" && s.water.id != waterId) continue;
            s.count = Mathf.Clamp(s.capacity * share, s.capacity * FishCatalog.FloorShare, s.capacity);
            n++;
        }
        shortWaters.Clear();
        return n;
    }

    public static string Describe()
    {
        Advance();
        var sb = new StringBuilder();
        IReadOnlyList<FishWater> all = FishWaters.All;
        sb.AppendLine($"{all.Count} plans d'eau (ligne cassée : {(HookLost ? "oui" : "non")}) :");
        foreach (FishWater w in all)
        {
            sb.Append($"{w.id} ({(w.kind == FishWaterKind.River ? "rivière" : "lac")}, {w.area:0} m², prof. {w.maxDepth:0.0} m{(w.reeds ? ", roseaux" : "")}) {WaterRatio(w) * 100f:0} % : ");
            var parts = new List<string>();
            foreach (var kv in SpeciesIn(w)) parts.Add($"{kv.Key.id} {kv.Value.x:0.#}/{kv.Value.y:0}");
            sb.Append(parts.Count > 0 ? string.Join(", ", parts) : "aucun poisson");
            var who = new List<string>();
            foreach (var f in fishers)
                if (f.Value.waterId == w.id && GameClock.Instance != null && f.Value.day == GameClock.Instance.Day) who.Add(f.Key);
            if (who.Count > 0) sb.Append(" ; pêcheurs du jour : ").Append(string.Join(", ", who));
            sb.AppendLine();
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>« peche carte »: draws the waters as gizmos (Scene view, Game view with Gizmos on).</summary>
    public static bool ToggleMap() { showMap = !showMap; return showMap; }

    void OnDrawGizmos()
    {
        if (!showMap || !FishWaters.IsBuilt) return;
        foreach (FishWater w in FishWaters.All)
        {
            float ratio = WaterRatio(w);
            Gizmos.color = Color.HSVToRGB((w.index * 0.137f) % 1f, 0.8f, 1f);
            Vector3 size = new Vector3(FishWaters.CellSize * 0.9f, 0.2f, FishWaters.CellSize * 0.9f);
            foreach (Vector2 c in w.cells) Gizmos.DrawCube(new Vector3(c.x, w.center.y + 0.2f, c.y), size);
            Gizmos.color = Color.Lerp(Color.red, Color.green, ratio);
            Gizmos.DrawSphere(w.center + Vector3.up * 3f, 2f);
        }
    }

    // ───────────────────────── Save ─────────────────────────

    public static FishStocksSaveData Capture()
    {
        var data = new FishStocksSaveData();   // the hook is the character's now (EquipmentSaveData.hookLost)
        if (!ready && pending != null) return pending;   // loaded but never used: keep it as it was
        Advance();
        data.gameMinute = lastMinute;
        foreach (Stock s in stocks)
        {
            if (s.count >= s.capacity - 0.01f) continue;   // full: the default
            data.keys.Add(s.Key);
            data.counts.Add(s.count);
        }
        return data;
    }

    /// <summary>Replaces the stocks (load). Null (save older than the fishing): every water full.</summary>
    public static void Apply(FishStocksSaveData data)
    {
        // Old save: the hook lost was kept with the waters; it goes to the (solo) player's line, loaded just before.
        if (data != null && data.hookLost)
        {
            if (PlayerRegistry.LocalEquipment != null) PlayerRegistry.LocalEquipment.HookLost = true;
            data.hookLost = false;   // migrated: not written back with the waters
        }
        if (!ready) { pending = data ?? new FishStocksSaveData(); return; }
        ApplyNow(data ?? new FishStocksSaveData());
    }

    static void ApplyNow(FishStocksSaveData data)
    {
        foreach (Stock s in stocks) s.count = s.capacity;
        if (data.keys != null && data.counts != null)
        {
            int n = Mathf.Min(data.keys.Count, data.counts.Count);
            for (int i = 0; i < n; i++)
                if (byKey.TryGetValue(data.keys[i], out Stock s))   // a water that no longer exists is dropped
                    s.count = Mathf.Clamp(data.counts[i], s.capacity * FishCatalog.FloorShare, s.capacity);
        }
        lastMinute = data.gameMinute > 0f ? data.gameMinute : Now;
        shortWaters.Clear();
        fishers.Clear();
        hamletCarry.Clear();
        Advance();   // the clock may already be ahead of the save's minute
    }
}
