using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Living predator / prey ecosystem of the Game scene.
///
/// Two levels of detail over the same population (<see cref="EcosystemModel"/>):
///   - far from the player, an abstract simulation of numbers per territory
///     (ages, hunger, births, Holling predation) ticked every few seconds;
///   - near the player, the territories' animals are real animated creatures
///     (<see cref="CreatureBrain"/> + <see cref="CreatureLife"/>) that graze,
///     flee, hunt, kill, leave carcasses and eat them. Spawned when the player
///     comes close, despawned (back to numbers) when he leaves; the number of
///     live animals is capped.
///
/// The creatures placed in the scene (Populate World) are adopted: their
/// groups become territories. Missing species (rabbits, bears) get generated
/// territories (<see cref="EcosystemTerritoryFinder"/>).
///
/// Self-bootstrapping: created when the Game scene loads (nothing to place).
/// Tuning: <see cref="EcosystemConfig"/> (Resources). Saved by
/// <see cref="SaveGameManager"/> (<see cref="CaptureSaveData"/>).
/// Debug: DebugSystem.Ecosystem (overlay with population curves, logs).
/// </summary>
[DefaultExecutionOrder(-100)]
public class EcosystemManager : MonoBehaviour, ITimeSkipListener
{
    public static EcosystemManager Instance { get; private set; }

    /// <summary>Ecosystem days elapsed during this frame (0 when paused).</summary>
    public static float DeltaDays { get; private set; }

    static EcosystemSaveData pendingSave;
    static bool hooked;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Instance = null;
        DeltaDays = 0f;
        pendingSave = null;
        hooked = false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Hook()
    {
        if (hooked) return;
        hooked = true;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != SceneNames.Game || Instance != null) return;
        if (NetCreatureSync.ClientReceivesFauna) return;   // network client: the host's animals arrive as puppets (lot mp_faune)
        EcosystemConfig config = EcosystemConfig.Load();
        if (config == null || !config.enabled) return;
        var go = new GameObject("EcosystemManager");
        SceneManager.MoveGameObjectToScene(go, scene);
        go.AddComponent<EcosystemManager>();
    }

    // ===== State =====

    public struct HistorySample
    {
        public float Day;
        public int[] Counts;  // index = position in Config.species
        public int[] Live;
    }

    public class SpeciesStats
    {
        public int Births, OldAge, Starved, Eaten, Kills, Hunted;
    }

    EcosystemConfig config;
    EcosystemModel model;
    EcosystemWorld world;
    Transform liveRoot;
    Transform player;
    DayNightCycle dayNight;
    bool initialized;
    float tickTimer;
    float lodTimer;
    float pendingAbstractDays;
    float nextSampleDay;
    readonly List<AnimalRecord> liveRecords = new List<AnimalRecord>();
    readonly List<EcosystemTerritory> sortedTerritories = new List<EcosystemTerritory>();
    readonly List<HistorySample> history = new List<HistorySample>();
    readonly Dictionary<CreatureSpeciesId, SpeciesStats> stats = new Dictionary<CreatureSpeciesId, SpeciesStats>();
    readonly List<string> news = new List<string>();

    public EcosystemConfig Config => config;
    public EcosystemModel Model => model;
    /// <summary>Terrain / water / settlement queries captured at scene load (null before init).</summary>
    public EcosystemWorld World => world;
    public bool Initialized => initialized;
    public IReadOnlyList<HistorySample> History => history;
    public IReadOnlyList<string> News => news;
    public int LiveCount => liveRecords.Count;

    /// <summary>Debug fast-forward of the ecosystem clock (1 = GameClock speed).</summary>
    public float SimulationSpeed { get; set; } = 1f;

    public SpeciesStats Stats(CreatureSpeciesId species)
    {
        SpeciesStats s;
        if (!stats.TryGetValue(species, out s)) stats[species] = s = new SpeciesStats();
        return s;
    }

    // ===== Static helpers used by the live animals =====

    public static bool IsDaytime
    {
        get
        {
            EcosystemManager m = Instance;
            if (m != null && m.dayNight != null) return m.dayNight.IsDaytime;
            if (GameClock.Instance != null) return GameClock.Instance.Hour >= 6 && GameClock.Instance.Hour < 18;
            return true;
        }
    }

    public static float FoodAvailability(EcosystemTerritory territory)
    {
        EcosystemManager m = Instance;
        return m != null && m.model != null && territory != null ? m.model.FoodAvailability(territory) : 1f;
    }

    public static bool IsFarFromPlayer(Vector3 position)
    {
        EcosystemManager m = Instance;
        if (m == null || m.config == null) return false;
        Vector3 p;
        if (!m.TryGetNearestPlayerPosition(position, out p)) return false;
        return FlatSqr(position, p) > m.config.despawnRadius * m.config.despawnRadius;
    }

    /// <summary>A live animal died (predation, starvation, old age): the record leaves the model.</summary>
    public static void NotifyLiveDeath(CreatureLife life, EcosystemDeathCause cause, CreatureSpeciesId killer)
    {
        EcosystemManager m = Instance;
        if (m == null || m.model == null || life.Record == null) return;
        AnimalRecord record = life.Record;
        m.liveRecords.Remove(record);
        m.model.Kill(record, cause, killer);  // still live here: the news knows it was seen
        record.live = null;
        m.model.RemoveDead();
        m.model.RecountAll();
        if (life.transform.parent == null || life.transform.parent != m.liveRoot) life.transform.SetParent(m.liveRoot, true);
    }

    // ===== Lifecycle =====

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        config = EcosystemConfig.Load();
        SimulationSpeed = config != null ? config.simulationSpeed : 1f;
        liveRoot = new GameObject("LiveAnimals").transform;
        liveRoot.SetParent(transform, false);
        gameObject.AddComponent<EcosystemDebugOverlay>();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        DeltaDays = 0f;
    }

    void OnEnable() { TimeSkipBus.Register(this); }

    void OnDisable() { TimeSkipBus.Unregister(this); }

    // ===== Time skip (SPEC_survie §1.1, order 100) =====

    /// <summary>Largest model step while catching up a skip (24 h = 20 steps).</summary>
    const float SkipSubstepDays = 0.05f;

    public int SkipOrder { get { return 100; } }

    /// <summary>
    /// The skipped hours in one block, never frame by frame: every live animal goes back
    /// to its record (and forgets where it stood: it will reappear somewhere in its
    /// territory), the abstract model steps the elapsed days in small sub-steps (ages,
    /// hunger, births, predation, recolonisation), carcasses age, footprints vanish, then
    /// the animals around the player are spawned again at once, in their state of the
    /// arrival hour (active / resting phase follows the clock).
    /// </summary>
    public void OnTimeSkipped(TimeSkip skip)
    {
        if (!initialized || model == null) return;
        float days = skip.Days * SimulationSpeed;
        if (days <= 0f) return;

        SyncLivePositions();
        for (int i = liveRecords.Count - 1; i >= 0; i--)
        {
            AnimalRecord r = liveRecords[i];
            Despawn(r);
            r.hasPosition = false;
        }

        if (pendingAbstractDays > 0f) { model.Step(pendingAbstractDays); pendingAbstractDays = 0f; }
        for (float left = days; left > 0.0001f; left -= SkipSubstepDays)
            model.Step(Mathf.Min(SkipSubstepDays, left));
        tickTimer = 0f;

        Carcass.AgeAll(days);
        FootprintPool.ClearAll();
        UpdateLod(int.MaxValue); // the whole neighbourhood at once, behind the fade
        SnapLiveAnimals();

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Ecosystem))
            Debug.Log("[Ecosystem] Saut de temps : " + days.ToString("F2") + " j rattrapes, " + liveRecords.Count + " animaux autour du joueur.");
    }

    /// <summary>
    /// After the catch-up spawn: every live animal feet on the ground (ray cast, terrain fallback)
    /// in a free, dry spot within 3 m — never inside a rock, a house or another animal.
    /// </summary>
    void SnapLiveAnimals()
    {
        Physics.SyncTransforms(); // the animals just spawned/moved must be seen by the overlap tests
        System.Func<Vector3, bool> dry = p => !world.IsUnderWater(p);
        for (int i = 0; i < liveRecords.Count; i++)
        {
            CreatureLife life = liveRecords[i].live;
            if (life == null || life.IsDead) continue;
            Transform t = life.transform;
            Collider solid = null;
            foreach (Collider c in t.GetComponentsInChildren<Collider>())
                if (c.enabled && !c.isTrigger) { solid = c; break; }
            float radius, bodyHeight;
            GroundSnap.BodySize(solid, out radius, out bodyHeight);

            Vector3 feet;
            GroundSnap.FindSpot(t.position, radius, bodyHeight, t, GroundSnap.DefaultSearchRadius, dry, out feet);
            t.position = feet; // creature pivot = feet
            Rigidbody rb = t.GetComponent<Rigidbody>();
            if (rb != null) rb.position = feet;
            Physics.SyncTransforms();
        }
    }

    void Start()
    {
        dayNight = FindFirstObjectByType<DayNightCycle>();
        world = EcosystemWorld.Capture();
        if (pendingSave != null)
        {
            EcosystemSaveData data = pendingSave;
            pendingSave = null;
            Restore(data);
        }
        else
        {
            BuildNewWorld();
        }
        initialized = true;
        UpdateLod();
    }

    void BuildNewWorld()
    {
        model = NewModel(config.seed);
        AdoptSceneCreatures();
        EcosystemTerritoryFinder.GenerateMissing(model, world, new System.Random(config.seed));
        EcosystemTerritoryFinder.FindWaterPoints(model, world);
        model.RecountAll();
        nextSampleDay = 0f;
        Log($"Monde initialise : {model.Territories.Count} territoires, {model.Animals.Count} animaux ({CountsLine()})");
    }

    EcosystemModel NewModel(int seed)
    {
        var m = new EcosystemModel(config, seed);
        m.Died += OnDied;
        m.Born += OnBorn;
        m.Recolonized += OnRecolonized;
        m.CanRecolonize = t => !IsNearPlayer(t.center, config.despawnRadius);
        return m;
    }

    /// <summary>
    /// The creatures of the scene become the first animals: one territory per
    /// group (parent RaptorPack_ / TRex_ / BrachioHerd_...), or per cluster of
    /// hand-placed creatures. They stay live (despawned later if far).
    /// </summary>
    void AdoptSceneCreatures()
    {
        const float ClusterRadius = 60f;
        var byGroup = new Dictionary<Transform, EcosystemTerritory>();
        foreach (CreatureBrain brain in FindObjectsByType<CreatureBrain>(FindObjectsSortMode.None))
        {
            CreatureSpeciesId species = CreatureSpecies.Identify(brain);
            EcosystemSpeciesProfile p = config.Profile(species);
            if (p == null || brain.GetComponent<CreatureLife>() != null) continue;
            // Hunters only live in the wild: a hunter placed by hand near a village keeps its old behaviour.
            if (p.IsPredator && world.DistanceToSettlements(brain.transform.position) < p.minDistanceFromSettlements)
            {
                Log($"{brain.name} ({brain.transform.position:F0}) trop pres d'un village : non adopte");
                continue;
            }

            Transform group = brain.transform.parent;
            bool isGroup = group != null && group.GetComponentInParent<WorldPopulationRoot>() != null && group.name.Contains("_");
            EcosystemTerritory territory = null;
            if (isGroup) byGroup.TryGetValue(group, out territory);
            if (territory == null && !isGroup)
            {
                foreach (EcosystemTerritory t in model.Territories)
                    if (t.species == species && FlatSqr(t.center, brain.transform.position) < ClusterRadius * ClusterRadius) { territory = t; break; }
            }
            if (territory == null)
            {
                Vector3 center = isGroup ? group.position : brain.transform.position;
                Vector3 ground, n;
                if (world.TryGround(center.x, center.z, out ground, out n)) center = ground;
                territory = model.AddTerritory(species, center, p.territoryRadius);
                if (isGroup) byGroup[group] = territory;
            }

            AnimalRecord record = model.AddAdult(territory);
            record.position = brain.transform.position;
            record.hasPosition = true;
            SnapToGround(brain.transform);
            Attach(brain.gameObject, record, p, territory, brain.transform.localScale.y);
        }
    }

    void Update()
    {
        if (!initialized || model == null) { DeltaDays = 0f; return; }

        float minutesPerSecond = GameClock.Instance != null ? GameClock.Instance.MinutesPerRealSecond : 1f;
        // A time-lapse is visual only: the skipped time comes in one block (OnTimeSkipped).
        bool paused = GameClock.Instance != null && (GameClock.Instance.isPaused || GameClock.Instance.IsSkipping);
        DeltaDays = paused ? 0f : Time.deltaTime * minutesPerSecond / 1440f * SimulationSpeed;

        // The model's clock follows the frames; the abstract animals are stepped in batches.
        pendingAbstractDays += DeltaDays;
        tickTimer += Time.deltaTime;
        if (tickTimer >= config.abstractTickSeconds)
        {
            tickTimer = 0f;
            SyncLivePositions();
            model.Step(pendingAbstractDays);
            pendingAbstractDays = 0f;
        }

        lodTimer += Time.unscaledDeltaTime;
        if (lodTimer >= config.lodIntervalSeconds)
        {
            lodTimer = 0f;
            UpdateLod();
        }

        if (model.Day >= nextSampleDay)
        {
            nextSampleDay = model.Day + config.historySampleDays;
            SampleHistory();
        }
    }

    // ===== Level of detail =====

    bool TryGetPlayerPosition(out Vector3 position)
    {
        if (player == null)
        {
            PlayerControllerCC pc = PlayerRegistry.Local;
            if (pc != null) player = pc.transform;
        }
        if (player != null && player.gameObject.activeInHierarchy) { position = player.position; return true; }
        Camera cam = Camera.main;
        if (cam != null) { position = cam.transform.position; return true; }
        position = Vector3.zero;
        return false;
    }

    /// <summary>
    /// World question "is a player near this point?": the nearest player (ADR 0003, solo: the only one),
    /// the camera when there is none. The LOD below still runs around a single anchor (étape 0.6).
    /// </summary>
    bool TryGetNearestPlayerPosition(Vector3 from, out Vector3 position)
    {
        PlayerControllerCC nearest = PlayerRegistry.Nearest(from);
        bool found = nearest != null && nearest.gameObject.activeInHierarchy;
        if (found) position = nearest.transform.position;
        else found = TryGetPlayerPosition(out position);
        // Network host: the other players' avatars count too (lot mp_faune); solo: nothing changes.
        return NetCreatureSync.NearerRemotePlayer(from, ref position, found) || found;
    }

    bool IsNearPlayer(Vector3 p, float radius)
    {
        Vector3 player;
        return TryGetNearestPlayerPosition(p, out player) && FlatSqr(p, player) < radius * radius;
    }

    void UpdateLod() { UpdateLod(config.maxSpawnsPerUpdate); }

    void UpdateLod(int spawnBudget)
    {
        Vector3 p;
        if (!TryGetPlayerPosition(out p)) return;
        // Anchors of the live bubble: this player, plus the other players' avatars on a network host (lot mp_faune).
        lodAnchors.Clear();
        lodAnchors.Add(p);
        NetCreatureSync.AddRemoteAnchors(lodAnchors);

        // Despawn far (or destroyed) live animals.
        float despawnSq = config.despawnRadius * config.despawnRadius;
        for (int i = liveRecords.Count - 1; i >= 0; i--)
        {
            AnimalRecord r = liveRecords[i];
            if (r.live == null) { liveRecords.RemoveAt(i); continue; }
            if (AnchorSqr(r.live.transform.position) > despawnSq) Despawn(r);
        }

        // Spawn the animals of the closest territories, within the budget.
        float spawnSq = config.spawnRadius * config.spawnRadius;
        sortedTerritories.Clear();
        foreach (EcosystemTerritory t in model.Territories)
            if (t.members.Count > 0 && AnchorSqr(t.center) < spawnSq) sortedTerritories.Add(t);
        sortedTerritories.Sort((a, b) => AnchorSqr(a.center).CompareTo(AnchorSqr(b.center)));

        int spawned = 0;
        foreach (EcosystemTerritory t in sortedTerritories)
        {
            for (int i = 0; i < t.members.Count; i++)
            {
                if (liveRecords.Count >= config.maxLiveAnimals || spawned >= spawnBudget) return;
                AnimalRecord r = t.members[i];
                if (r.dead || r.IsLive) continue;
                if (Spawn(r, t) != null) spawned++;
            }
        }
    }

    readonly List<Vector3> lodAnchors = new List<Vector3>();

    /// <summary>Flat squared distance to the nearest LOD anchor (solo: the player only, as before).</summary>
    float AnchorSqr(Vector3 position)
    {
        float best = float.MaxValue;
        for (int i = 0; i < lodAnchors.Count; i++) best = Mathf.Min(best, FlatSqr(position, lodAnchors[i]));
        return best;
    }

    CreatureLife Spawn(AnimalRecord record, EcosystemTerritory territory)
    {
        EcosystemSpeciesProfile p = config.Profile(record.species);
        if (p == null || p.prefab == null) return null;

        Vector3 position;
        if (!PickSpawnPosition(record, territory, out position)) return null;
        Quaternion rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
        GameObject go = Instantiate(p.prefab, position, rotation, liveRoot);
        go.name = $"{p.prefab.name}_{record.id}";
        return Attach(go, record, p, territory, p.prefab.transform.localScale.y);
    }

    CreatureLife Attach(GameObject go, AnimalRecord record, EcosystemSpeciesProfile p, EcosystemTerritory territory, float adultScale)
    {
        CreatureLife life = go.GetComponent<CreatureLife>();
        if (life == null) life = go.AddComponent<CreatureLife>();
        if (go.GetComponent<CreatureHuntTarget>() == null) go.AddComponent<CreatureHuntTarget>();
        life.Bind(record, p, territory, adultScale);

        CreatureBrain brain = go.GetComponent<CreatureBrain>();
        if (brain != null) brain.SetHome(territory.center, territory.radius, life.LeashRadius);
        liveRecords.Add(record);
        return life;
    }

    bool PickSpawnPosition(AnimalRecord record, EcosystemTerritory territory, out Vector3 position)
    {
        if (record.hasPosition && FlatSqr(record.position, territory.center) < territory.radius * territory.radius * 4f)
        {
            Vector3 g, n;
            if (world.TryGround(record.position.x, record.position.z, out g, out n) && !world.IsUnderWater(g))
            {
                position = g;
                return true;
            }
        }
        for (int attempt = 0; attempt < 10; attempt++)
        {
            Vector2 offset = Random.insideUnitCircle * territory.radius * 0.7f;
            if (world.TryWalkable(territory.center.x + offset.x, territory.center.z + offset.y, 0.75f, out position)) return true;
        }
        Vector3 normal;
        return world.TryGround(territory.center.x, territory.center.z, out position, out normal);
    }

    void Despawn(AnimalRecord record)
    {
        CreatureLife life = record.live;
        liveRecords.Remove(record);
        if (life == null) return;
        life.Unbind();
        Destroy(life.gameObject);
    }

    void SyncLivePositions()
    {
        for (int i = 0; i < liveRecords.Count; i++)
        {
            AnimalRecord r = liveRecords[i];
            if (r.live == null) continue;
            r.position = r.live.transform.position;
            r.hasPosition = true;
        }
    }

    void SnapToGround(Transform t)
    {
        Vector3 g, n;
        if (world.TryGround(t.position.x, t.position.z, out g, out n)) t.position = g;
    }

    // ===== Model events =====

    void OnDied(AnimalRecord a, EcosystemDeathCause cause, CreatureSpeciesId killer)
    {
        SpeciesStats s = Stats(a.species);
        switch (cause)
        {
            case EcosystemDeathCause.OldAge: s.OldAge++; break;
            case EcosystemDeathCause.Starvation: s.Starved++; break;
            case EcosystemDeathCause.Hunted: s.Hunted++; break;
            default: s.Eaten++; break;
        }
        if (killer != CreatureSpeciesId.Unknown) Stats(killer).Kills++;

        bool notable = cause == EcosystemDeathCause.Predation && (a.species == CreatureSpeciesId.Brachiosaurus
            || a.species == CreatureSpeciesId.TRex || a.species == CreatureSpeciesId.Bear || killer == CreatureSpeciesId.TRex);
        if (notable || a.IsLive)
        {
            string where = FaunaLore.DescribeLocation(a.hasPosition ? a.position : model.Territory(a.territoryId).center);
            if (cause == EcosystemDeathCause.Hunted && a.species != CreatureSpeciesId.Rabbit)
                AddNews($"Un chasseur a abattu {CreatureSpecies.WithArticle(a.species)} {where}");
            if (cause == EcosystemDeathCause.Predation)
                AddNews($"{Capitalize(CreatureSpecies.WithArticle(killer))} a tué {CreatureSpecies.WithArticle(a.species)} {where}");
        }
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Ecosystem) && (a.IsLive || cause != EcosystemDeathCause.Predation || notable))
            Log($"Mort : {a.species} #{a.id} ({cause}{(killer != CreatureSpeciesId.Unknown ? " par " + killer : "")}, {a.ageDays:0.0} j){(a.IsLive ? " [vivant]" : "")}");
    }

    void OnBorn(AnimalRecord baby, EcosystemTerritory territory)
    {
        Stats(baby.species).Births++;
    }

    void OnRecolonized(CreatureSpeciesId species, EcosystemTerritory territory)
    {
        AddNews($"Des {CreatureSpecies.PluralName(species)} sont revenus {FaunaLore.DescribeLocation(territory.center)}");
        Log($"Recolonisation : {species} au territoire #{territory.id}");
    }

    void AddNews(string line)
    {
        news.Add(line);
        if (news.Count > 6) news.RemoveAt(0);
    }

    // ===== History / trends =====

    void SampleHistory()
    {
        int n = config.species.Count;
        var sample = new HistorySample { Day = model.Day, Counts = new int[n], Live = new int[n] };
        for (int i = 0; i < n; i++)
        {
            if (config.species[i] == null) continue;
            sample.Counts[i] = model.Count(config.species[i].species);
        }
        foreach (AnimalRecord r in liveRecords)
        {
            int i = SpeciesIndex(r.species);
            if (i >= 0) sample.Live[i]++;
        }
        history.Add(sample);
        if (history.Count > config.historyLength) history.RemoveAt(0);

        DetectTrends(sample);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Ecosystem) && history.Count % 5 == 1)
            Log($"Jour {model.Day:0.00} (x{SimulationSpeed:0}) | {CountsLine()} | vivants {liveRecords.Count}");
    }

    /// <summary>Booms, collapses and extinctions over the last game day (lore / news).</summary>
    void DetectTrends(HistorySample now)
    {
        HistorySample? before = SampleAround(now.Day - 1f);
        if (before == null) return;
        for (int i = 0; i < now.Counts.Length; i++)
        {
            if (config.species[i] == null) continue;
            int was = before.Value.Counts[i], isNow = now.Counts[i];
            CreatureSpeciesId sp = config.species[i].species;
            if (was > 0 && isNow == 0)
                AddNews($"Plus aucun {CreatureSpecies.SingularName(sp)} n'a été vu dans la région");
            else if (was >= 6 && isNow >= was * 1.6f && !RecentNewsAbout(sp))
                AddNews($"Les {CreatureSpecies.PluralName(sp)} pullulent ces temps-ci");
            else if (was >= 6 && isNow <= was * 0.5f && !RecentNewsAbout(sp))
                AddNews($"Les {CreatureSpecies.PluralName(sp)} se font rares");
        }
    }

    bool RecentNewsAbout(CreatureSpeciesId species)
    {
        string plural = CreatureSpecies.PluralName(species);
        for (int i = news.Count - 1; i >= 0 && i >= news.Count - 2; i--)
            if (news[i].Contains(plural)) return true;
        return false;
    }

    HistorySample? SampleAround(float day)
    {
        if (history.Count < 2 || history[0].Day > day) return null;
        for (int i = history.Count - 1; i >= 0; i--)
            if (history[i].Day <= day) return history[i];
        return null;
    }

    public int SpeciesIndex(CreatureSpeciesId species)
    {
        for (int i = 0; i < config.species.Count; i++)
            if (config.species[i] != null && config.species[i].species == species) return i;
        return -1;
    }

    public int LiveCountOf(CreatureSpeciesId species)
    {
        int n = 0;
        foreach (AnimalRecord r in liveRecords) if (r.species == species) n++;
        return n;
    }

    public string CountsLine()
    {
        var parts = new List<string>();
        foreach (EcosystemSpeciesProfile p in config.species)
            if (p != null) parts.Add($"{p.species} {model.Count(p.species)}");
        return string.Join(", ", parts);
    }

    /// <summary>Population history as CSV (day, one column per species).</summary>
    public string HistoryCsv()
    {
        var sb = new System.Text.StringBuilder("day");
        foreach (EcosystemSpeciesProfile p in config.species) sb.Append(',').Append(p != null ? p.species.ToString() : "?");
        sb.AppendLine();
        foreach (HistorySample s in history)
        {
            sb.Append(s.Day.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
            foreach (int c in s.Counts) sb.Append(',').Append(c);
            sb.AppendLine();
        }
        return sb.ToString();
    }

    // ===== Save / load =====

    /// <summary>Population state for the save (null if there is no ecosystem in this scene).</summary>
    public static EcosystemSaveData CaptureSaveData()
    {
        EcosystemManager m = Instance;
        if (m == null || m.model == null) return null;
        m.SyncLivePositions();
        var data = new EcosystemSaveData { day = m.model.Day, nextId = m.model.NextId };
        data.territories.AddRange(m.model.Territories);
        data.animals.AddRange(m.model.Animals);
        return data;
    }

    /// <summary>
    /// Replaces the population with the saved one (null = old save without
    /// ecosystem: the world generated at scene load is kept).
    /// </summary>
    public static void ApplySaveData(EcosystemSaveData data)
    {
        if (data == null || data.territories == null || data.territories.Count == 0) return;
        EcosystemManager m = Instance;
        if (m == null || !m.initialized) { pendingSave = data; return; }
        m.Restore(data);
        m.UpdateLod();
    }

    void Restore(EcosystemSaveData data)
    {
        // The live animals (scene creatures included) are replaced by the saved population.
        for (int i = liveRecords.Count - 1; i >= 0; i--) Despawn(liveRecords[i]);
        // The hamlet beasts (DomesticAnimal, outside the model: saved with their pen) stay: F7 BUG-20261218-111939,
        // every load destroyed them and the next save wrote them dead.
        foreach (CreatureBrain brain in FindObjectsByType<CreatureBrain>(FindObjectsSortMode.None))
            if (brain.GetComponent<DomesticAnimal>() == null && config.Profile(CreatureSpecies.Identify(brain)) != null) Destroy(brain.gameObject);
        for (int i = liveRoot.childCount - 1; i >= 0; i--) Destroy(liveRoot.GetChild(i).gameObject);

        model = NewModel(config.seed + Mathf.RoundToInt(data.day * 1000f));
        foreach (EcosystemTerritory t in data.territories)
        {
            EcosystemTerritory copy = model.AddTerritory(t.species, t.center, t.radius, t.id);
            copy.hasWater = t.hasWater;
            copy.waterPoint = t.waterPoint;
        }
        foreach (AnimalRecord a in data.animals)
        {
            a.live = null;
            a.dead = false;
            model.Restore(a);
        }
        model.SetState(data.day, data.nextId);
        // Old save: the profiles may now want more territories (denser fauna) -> add the missing ones.
        int restoredTerritories = model.Territories.Count;
        EcosystemTerritoryFinder.GenerateMissing(model, world, new System.Random(config.seed + restoredTerritories));
        if (model.Territories.Count > restoredTerritories)
        {
            EcosystemTerritoryFinder.FindWaterPoints(model, world, restoredTerritories);
            Log($"Sauvegarde completee : {model.Territories.Count - restoredTerritories} territoires ajoutes");
        }
        model.RecountAll();
        history.Clear();
        nextSampleDay = model.Day;
        Log($"Population restauree : {CountsLine()}");
    }

    /// <summary>
    /// Spawns <paramref name="record"/> at <paramref name="position"/>, facing <paramref name="facing"/>
    /// (live raid on a hamlet, HamletThreats.Live.cs). An animal already live is moved there. Null if it
    /// cannot be (dead, no prefab). The LOD despawns it as usual once far from the player.
    /// </summary>
    public CreatureLife SpawnRecordAt(AnimalRecord record, EcosystemTerritory territory, Vector3 position, Vector3 facing)
    {
        if (record == null || record.dead || territory == null) return null;
        facing.y = 0f;
        Quaternion rotation = facing.sqrMagnitude > 0.001f ? Quaternion.LookRotation(facing) : Quaternion.identity;
        if (record.IsLive)
        {
            record.live.transform.SetPositionAndRotation(position, rotation);
            return record.live;
        }
        EcosystemSpeciesProfile p = config.Profile(record.species);
        if (p == null || p.prefab == null) return null;
        record.position = position;
        record.hasPosition = true;
        GameObject go = Instantiate(p.prefab, position, rotation, liveRoot);
        go.name = $"{p.prefab.name}_{record.id}";
        return Attach(go, record, p, territory, p.prefab.transform.localScale.y);
    }

    // ===== Debug =====

    /// <summary>Debug: sets the hunger of every live animal of a species (to provoke a hunt).</summary>
    public void DebugSetHunger(CreatureSpeciesId species, float hunger)
    {
        foreach (AnimalRecord r in liveRecords)
            if (r.species == species) r.hunger = hunger;
    }

    /// <summary>Debug: spawns a live animal of a species at a position (new territory member of the closest territory).</summary>
    public CreatureLife DebugSpawn(CreatureSpeciesId species, Vector3 position, float ageDays = -1f)
    {
        EcosystemSpeciesProfile p = config.Profile(species);
        if (p == null) return null;
        EcosystemTerritory best = null;
        foreach (EcosystemTerritory t in model.Territories)
            if (t.species == species && (best == null || FlatSqr(t.center, position) < FlatSqr(best.center, position))) best = t;
        if (best == null) best = model.AddTerritory(species, position, p.territoryRadius);
        AnimalRecord r = ageDays >= 0f
            ? model.AddAnimal(best, ageDays, model.RollLifespan(p), 0.2f)
            : model.AddAdult(best);
        r.position = position;
        r.hasPosition = true;
        model.RecountAll();
        Vector3 g, n;
        if (world.TryGround(position.x, position.z, out g, out n)) position = g;
        GameObject go = Instantiate(p.prefab, position, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f), liveRoot);
        go.name = $"{p.prefab.name}_{r.id}";
        return Attach(go, r, p, best, p.prefab.transform.localScale.y);
    }

    static void Log(string message)
    {
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Ecosystem)) Debug.Log("[Ecosystem] " + message);
    }

    static string Capitalize(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

    static float FlatSqr(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x, dz = a.z - b.z;
        return dx * dx + dz * dz;
    }
}
