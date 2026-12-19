using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// <summary>
/// Flying fauna of the Game scene: small bird flocks and pterosaur groups.
/// Installs itself when the Game scene loads (never in the main menu), from
/// every <see cref="FlyingCreatureConfig"/> in Resources/Flyers: nothing to
/// place in the scene.
///
/// Each frame: flocks step (full boids near the camera, path following far
/// away), threats are checked (player, predators, <see cref="FaunaAlarm"/>),
/// distant flocks are relocated around the player now and then, and each
/// species is drawn (GPU instancing). No allocation per frame.
/// Network (lot mp_ancres): the host decides for every player (the clients' avatars scare and gather the
/// flocks too) and sends its flocks, scatters and relocations (<see cref="NetFlyerSync"/>); a client only flies them.
/// </summary>
public class FlyerManager : MonoBehaviour
{
    const float ThreatInterval = 0.25f;
    const float RelocateInterval = 15f;
    const int MinNearFlocks = 2;          // per species, within NearShare of its render distance
    const float NearShare = 0.45f;        // beyond that (about 250 m), small birds are specks

    public static FlyerManager Instance { get; private set; }

    static bool hooked;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Instance = null;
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
        if (scene.name == SceneNames.Game) TryInstall(scene);
    }

    static void TryInstall(Scene scene)
    {
        if (Instance != null) return;
        if (FindFirstObjectByType<Terrain>() == null) return;
        FlyingCreatureConfig[] configs = FlyingCreatureConfig.LoadAll();
        bool any = false;
        foreach (FlyingCreatureConfig c in configs) if (c != null && c.spawnEnabled) any = true;
        if (!any) return;

        // Lives in the Game scene: goes away with it.
        var go = new GameObject("FlyingFauna");
        SceneManager.MoveGameObjectToScene(go, scene);
        go.AddComponent<FlyerManager>().configs = configs;
    }

    // ===== State (NonSerialized: a script hot reload rebuilds everything)

    [NonSerialized] FlyingCreatureConfig[] configs;
    [NonSerialized] bool ready;
    [NonSerialized] FlyerWorld world;
    [NonSerialized] FlyerContext ctx;
    [NonSerialized] FlyerRenderer[] renderers;
    [NonSerialized] readonly List<FlyerFlock> flocks = new List<FlyerFlock>();
    [NonSerialized] readonly List<Vector3> homes = new List<Vector3>();
    [NonSerialized] readonly Dictionary<int, bool> predatorCache = new Dictionary<int, bool>();
    [NonSerialized] Transform player;
    [NonSerialized] DayNightCycle dayNight;
    [NonSerialized] Light sun;
    [NonSerialized] float nextThreatCheck, nextRelocate, nextLookup;
    // Network host: the other players' avatars (threats, relocation); the anchors of a relocation.
    [NonSerialized] readonly List<Transform> remoteAnchors = new List<Transform>();
    [NonSerialized] readonly List<Vector3> anchorPos = new List<Vector3>();
    [NonSerialized] readonly List<Vector3> anchorFwd = new List<Vector3>();
    [NonSerialized] int[] nearCount = new int[4];
    // Network client: the host's flock index -> this machine's flock (null: species unknown here).
    [NonSerialized] readonly List<FlyerFlock> hostOrder = new List<FlyerFlock>();

    public IReadOnlyList<FlyerFlock> Flocks => flocks;
    public FlyerWorld World => world;
    /// <summary>Built and flying (a network client may then ask the host for its flocks).</summary>
    public bool IsReady => ready;

    static bool DebugOn => GlobalDebugManager.IsDebugEnabled(DebugSystem.Fauna);
    static void Log(string msg) { if (DebugOn) Debug.Log("[Fauna] " + msg); }

    void Start()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        Init();
    }

    void Init()
    {
        float t0 = Time.realtimeSinceStartup;
        if (configs == null) configs = FlyingCreatureConfig.LoadAll();
        world = new FlyerWorld();
        world.Build();
        if (!world.IsBuilt) { enabled = false; return; }

        FindSceneRefs();
        ctx = new FlyerContext { World = world, Daylight = Daylight() };
        ctx.Audio = gameObject.AddComponent<FlyerAudio>();
        Material splash = null;
        foreach (FlyingCreatureConfig c in configs) if (c != null && c.splashMaterial != null) splash = c.splashMaterial;
        ctx.Audio.Init(splash);

        var pool = new GameObject("Instances").transform;
        pool.SetParent(transform, false);
        renderers = new FlyerRenderer[configs.Length];
        for (int i = 0; i < configs.Length; i++)
        {
            FlyingCreatureConfig c = configs[i];
            if (c == null || !c.spawnEnabled) continue;
            int spawned = Spawn(c);
            renderers[i] = new FlyerRenderer(c, c.maxIndividuals, pool);
            Log($"{c.speciesId}: {spawned} individuals");
        }
        FaunaAlarm.Raised -= OnAlarm;
        FaunaAlarm.Raised += OnAlarm;
        ready = true;
        Log($"installed in {(Time.realtimeSinceStartup - t0) * 1000f:0} ms — water {world.WaterLevel:0.0}, " +
            $"perches trees {world.PerchCount(FlyerPerch.TreeCanopy)} / cliffs {world.PerchCount(FlyerPerch.CliffTop)} / " +
            $"high {world.PerchCount(FlyerPerch.HighTerrain)}, POI forest {world.HabitatPointCount(FlyerHabitat.Forest)} " +
            $"meadow {world.HabitatPointCount(FlyerHabitat.Meadow)} lake {world.HabitatPointCount(FlyerHabitat.Lake)} " +
            $"cliff {world.HabitatPointCount(FlyerHabitat.Cliff)} mountain {world.HabitatPointCount(FlyerHabitat.Mountain)}");
    }

    int Spawn(FlyingCreatureConfig c)
    {
        int flockCount = c.flockCount;
        IFlyingFaunaPopulation population = FlyingFaunaHooks.Population;
        if (population != null) flockCount = Mathf.Max(0, population.ResolveFlockCount(c.speciesId, flockCount));

        homes.Clear();
        bool saved = population != null && population.TryGetSavedHomes(c.speciesId, homes) && homes.Count > 0;
        Vector3 around = player != null ? player.position : world.WorldBounds.center;
        float worldRadius = world.WorldBounds.extents.magnitude;

        int remaining = c.maxIndividuals, spawned = 0;
        for (int f = 0; f < flockCount && remaining > 0; f++)
        {
            Vector3 home;
            if (saved && f < homes.Count) home = homes[f];
            else if (f < (flockCount + 1) / 2 && world.TryPointInRing(c.habitats, around, 40f, c.simulationRadius * 0.9f, out home)) { }
            else world.TryRandomPoint(c.habitats, world.WorldBounds.center, worldRadius, out home);

            int size = Mathf.Clamp(UnityEngine.Random.Range(c.flockSize.x, c.flockSize.y + 1), 1, remaining);
            var flock = new FlyerFlock(c, size, home, world, UnityEngine.Random.value < 0.4f, ctx.Daylight);
            flocks.Add(flock);
            remaining -= size;
            spawned += size;
        }
        ReportHomes(c);
        return spawned;
    }

    void ReportHomes(FlyingCreatureConfig c)
    {
        IFlyingFaunaPopulation population = FlyingFaunaHooks.Population;
        if (population == null) return;
        homes.Clear();
        for (int i = 0; i < flocks.Count; i++) if (flocks[i].Config == c) homes.Add(flocks[i].Home);
        population.ReportHomes(c.speciesId, homes);
    }

    void OnDestroy()
    {
        FaunaAlarm.Raised -= OnAlarm;
        if (renderers != null) foreach (FlyerRenderer r in renderers) if (r != null) r.Dispose();
        if (Instance == this) Instance = null;
    }

    // ===== Frame

    void Update()
    {
        if (!ready)
        {
            // Script hot reload in Play mode: the runtime state is gone, rebuild.
            Scene scene = gameObject.scene;
            if (Instance == this) Instance = null;
            Destroy(gameObject);
            Hook();
            if (Instance == null && scene.name == SceneNames.Game) TryInstall(scene);
            return;
        }

        if (Time.unscaledTime >= nextLookup) { nextLookup = Time.unscaledTime + 2f; FindSceneRefs(); }
        Camera cam = Camera.main;
        ctx.CameraPosition = cam != null ? cam.transform.position : (player != null ? player.position : Vector3.zero);
        ctx.ListenerPosition = AmbienceDirector.Instance != null ? AmbienceDirector.Instance.ListenerPosition : ctx.CameraPosition;
        ctx.Daylight = Daylight();
        ctx.StormGrounded = WeatherSystem.GroundsFlyers;

        float dt = Mathf.Min(Time.deltaTime, 0.1f);
        if (dt > 0f)
        {
            for (int i = 0; i < flocks.Count; i++) flocks[i].Step(dt, ctx);
            // A network client's flocks follow the host's scatters and relocations (NetFlyerSync).
            if (!NetFlyerSync.ClientFollowsHost)
            {
                if (Time.time >= nextThreatCheck) { nextThreatCheck = Time.time + ThreatInterval; CheckThreats(); }
                if (Time.time >= nextRelocate) { nextRelocate = Time.time + RelocateInterval; RelocateFarFlocks(); }
            }
        }
    }

    void LateUpdate()
    {
        if (!ready) return;
        Camera cam = Camera.main;
        float shadowDistance = 0f;
        var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (urp != null) shadowDistance = urp.shadowDistance;
        Vector3 sunFwd = sun != null && sun.isActiveAndEnabled ? sun.transform.forward : Vector3.down;
        for (int i = 0; i < renderers.Length; i++)
            if (renderers[i] != null) renderers[i].Draw(flocks, cam, world, shadowDistance, sunFwd);
    }

    void FindSceneRefs()
    {
        if (player == null)
        {
            var pc = PlayerRegistry.Local;
            if (pc != null) player = pc.transform;
        }
        if (dayNight == null) dayNight = FindFirstObjectByType<DayNightCycle>();
        if (sun == null) sun = dayNight != null && dayNight.sunLight != null ? dayNight.sunLight : RenderSettings.sun;
    }

    float Daylight()
    {
        if (dayNight != null) return dayNight.DaylightAmount;
        return AmbienceClock.Window(AmbienceClock.Hour, AmbienceClock.SunriseHour, AmbienceClock.SunsetHour, 1.5f);
    }

    // ===== Threats

    void CheckThreats()
    {
        IReadOnlyList<CreatureBrain> creatures = CreatureBrain.Active;
        remoteAnchors.Clear();
        PlayerAnchors.AddRemote(remoteAnchors);   // network host: the other players count (solo: none)
        for (int i = 0; i < flocks.Count; i++)
        {
            FlyerFlock flock = flocks[i];
            if (flock.State != FlockState.Perched && flock.State != FlockState.Landing) continue;
            FlyingCreatureConfig c = flock.Config;
            Vector3 centre = flock.Centre;
            if (!flock.Near && !NearRemote(centre, c.simulationRadius)) continue;
            // World: the nearest player scares the flock (ADR 0003; solo: the only one).
            Transform nearest = PlayerRegistry.NearestTransform(centre);
            Vector3 playerPos = nearest != null ? nearest.position : new Vector3(float.MaxValue, 0f, float.MaxValue);

            if (SqrHorizontal(playerPos, centre) < c.playerScatterRadius * c.playerScatterRadius
                && Mathf.Abs(playerPos.y - centre.y) < c.playerScatterRadius * 1.5f)
            {
                Scatter(flock, playerPos, "player");
                continue;
            }
            float pr2 = c.predatorScatterRadius * c.predatorScatterRadius;
            for (int k = 0; k < creatures.Count; k++)
            {
                CreatureBrain brain = creatures[k];
                if (brain == null) continue;
                Vector3 p = brain.transform.position;
                if (SqrHorizontal(p, centre) > pr2 || !IsPredator(brain)) continue;
                Scatter(flock, p, brain.name);
                break;
            }
        }
    }

    /// <summary>Network host: another player's avatar within <paramref name="radius"/> (flat) of <paramref name="p"/>.</summary>
    bool NearRemote(Vector3 p, float radius)
    {
        for (int i = 0; i < remoteAnchors.Count; i++)
            if (remoteAnchors[i] != null && SqrHorizontal(remoteAnchors[i].position, p) < radius * radius) return true;
        return false;
    }

    bool IsPredator(CreatureBrain brain)
    {
        int id = brain.GetInstanceID();
        bool predator;
        if (predatorCache.TryGetValue(id, out predator)) return predator;
        CreatureSpeciesId s = CreatureSpecies.Identify(brain);
        predator = s == CreatureSpeciesId.Velociraptor || s == CreatureSpeciesId.TRex || s == CreatureSpeciesId.Bear;
        predatorCache[id] = predator;
        return predator;
    }

    void OnAlarm(Vector3 position, float radius)
    {
        if (!ready || NetFlyerSync.ClientFollowsHost) return;   // the host's scatter comes by the network
        for (int i = 0; i < flocks.Count; i++)
        {
            FlyerFlock flock = flocks[i];
            float r = radius * flock.Config.alarmSensitivity;
            if ((flock.Centre - position).sqrMagnitude < r * r) Scatter(flock, position, "alarm");
        }
    }

    void Scatter(FlyerFlock flock, Vector3 from, string cause)
    {
        NetFlyerSync.HostScatter(flocks.IndexOf(flock), from);   // network host: the clients' flock too
        if (flock.Scatter(from))
        {
            if (flock.Near) flock.PlayScatterSounds(ctx);
            Log($"{flock.Config.speciesId} scattered by {cause} at {flock.Centre:F0}");
        }
    }

    static float SqrHorizontal(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x, dz = a.z - b.z;
        return dx * dx + dz * dz;
    }

    // ===== Keep the fauna around the player

    /// <summary>
    /// The farthest flock of each species, when well out of sight, gets a new
    /// home around the player: the population follows them wherever they travel.
    /// While fewer than <see cref="MinNearFlocks"/> flocks are within
    /// <see cref="NearShare"/> of the render distance (player far from the
    /// start), a flock out of sight gets a home at 12-35 % of it, preferably
    /// behind the camera so nothing pops in view; otherwise just beyond it.
    /// Network host: every player is an anchor (this machine's camera, the other players' avatars): the farthest
    /// flock is the one farthest from all of them, and it goes to the player with the fewest flocks around.
    /// </summary>
    void RelocateFarFlocks()
    {
        Camera cam = Camera.main;
        Vector3 camForward = cam != null ? cam.transform.forward : Vector3.forward;
        anchorPos.Clear();
        anchorFwd.Clear();
        anchorPos.Add(ctx.CameraPosition);
        anchorFwd.Add(camForward);
        remoteAnchors.Clear();
        PlayerAnchors.AddRemote(remoteAnchors);
        foreach (Transform t in remoteAnchors)
        {
            if (t == null) continue;
            anchorPos.Add(t.position);
            anchorFwd.Add(t.forward);
        }
        if (nearCount.Length < anchorPos.Count) nearCount = new int[anchorPos.Count];

        for (int ci = 0; ci < configs.Length; ci++)
        {
            FlyingCreatureConfig c = configs[ci];
            if (c == null || !c.spawnEnabled) continue;
            FlyerFlock farthest = null;
            float best = 0f;
            Array.Clear(nearCount, 0, anchorPos.Count);
            float near2 = c.renderDistance * NearShare * c.renderDistance * NearShare;
            for (int i = 0; i < flocks.Count; i++)
            {
                if (flocks[i].Config != c) continue;
                float d = float.MaxValue;
                for (int a = 0; a < anchorPos.Count; a++)
                {
                    float da = SqrHorizontal(flocks[i].Centre, anchorPos[a]);
                    if (da < near2) nearCount[a]++;
                    if (da < d) d = da;
                }
                if (d > best) { best = d; farthest = flocks[i]; }
            }
            int target = 0;   // the anchor with the fewest flocks around (solo: the camera)
            for (int a = 1; a < anchorPos.Count; a++)
                if (nearCount[a] < nearCount[target]) target = a;
            bool tooFew = nearCount[target] < Mathf.Min(MinNearFlocks, c.flockCount);
            float threshold = tooFew ? c.renderDistance + 50f : c.renderDistance + 700f;
            if (farthest == null || best < threshold * threshold) continue;
            Vector3 home;
            if (tooFew)
            {
                if (!TryHomeOutOfView(c, anchorPos[target], anchorFwd[target], out home)) continue;
            }
            else if (!world.TryPointInRing(c.habitats, anchorPos[target], c.renderDistance + 50f, c.renderDistance + 400f, out home)) continue;
            farthest.Relocate(home, ctx.Daylight);
            ReportHomes(c);
            NetFlyerSync.HostRelocate(flocks.IndexOf(farthest), home);
            Log($"{c.speciesId} flock relocated to {home:F0}");
        }
    }

    /// <summary>A habitat point at 12-35 % of the render distance from <paramref name="centre"/>, preferably behind the view.</summary>
    bool TryHomeOutOfView(FlyingCreatureConfig c, Vector3 centre, Vector3 camForward, out Vector3 home)
    {
        Vector3 fallback = Vector3.zero;
        bool hasFallback = false;
        for (int attempt = 0; attempt < 8; attempt++)
        {
            if (!world.TryPointInRing(c.habitats, centre, c.renderDistance * 0.12f, c.renderDistance * 0.35f, out home)) continue;
            Vector3 dir = home - centre; dir.y = 0f;
            Vector3 fwd = camForward; fwd.y = 0f;
            if (Vector3.Dot(dir.normalized, fwd.normalized) < 0f) return true;
            if (!hasFallback) { fallback = home; hasFallback = true; }
        }
        home = fallback;
        return hasFallback;
    }

    // ===== Network (NetFlyerSync)

    /// <summary>One flock as the host sends it to a client.</summary>
    public sealed class NetFlock
    {
        public string Species;
        public int Size;
        public Vector3 Home;
        public bool Perched;
    }

    /// <summary>Host: the flocks, in their order (the index of the scatter and relocation messages).</summary>
    public void NetCapture(List<NetFlock> into)
    {
        into.Clear();
        for (int i = 0; i < flocks.Count; i++)
            into.Add(new NetFlock
            {
                Species = flocks[i].Config.speciesId,
                Size = flocks[i].Count,
                Home = flocks[i].Home,
                Perched = flocks[i].State == FlockState.Perched
            });
    }

    /// <summary>Client: the host's flocks replace this machine's (once, on arrival in the game scene).</summary>
    public void NetRebuild(List<NetFlock> from)
    {
        foreach (FlyerFlock f in flocks) FlyerRenderer.Release(f.RenderData);
        flocks.Clear();
        hostOrder.Clear();
        var left = new Dictionary<FlyingCreatureConfig, int>();
        foreach (NetFlock n in from)
        {
            FlyingCreatureConfig c = null;
            foreach (FlyingCreatureConfig k in configs) if (k != null && k.spawnEnabled && k.speciesId == n.Species) { c = k; break; }
            if (c != null && !left.ContainsKey(c)) left[c] = c.maxIndividuals;
            int size = c != null ? Mathf.Min(n.Size, left[c]) : 0;
            if (size <= 0) { hostOrder.Add(null); continue; }
            left[c] -= size;
            var flock = new FlyerFlock(c, size, n.Home, world, n.Perched, ctx.Daylight);
            flocks.Add(flock);
            hostOrder.Add(flock);
        }
        Log($"{flocks.Count} flocks received from the host");
    }

    /// <summary>Client: the host scattered its flock <paramref name="index"/> from <paramref name="from"/>.</summary>
    public void NetScatter(int index, Vector3 from)
    {
        if (index < 0 || index >= hostOrder.Count || hostOrder[index] == null) return;
        Scatter(hostOrder[index], from, "host");
    }

    /// <summary>Client: the host gave its flock <paramref name="index"/> a new home.</summary>
    public void NetRelocate(int index, Vector3 home)
    {
        if (index < 0 || index >= hostOrder.Count || hostOrder[index] == null) return;
        hostOrder[index].Relocate(home, ctx.Daylight);
    }

    // ===== Debug

    public string Describe()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"daylight {ctx?.Daylight:0.00}, {flocks.Count} flocks");
        for (int i = 0; i < flocks.Count; i++)
        {
            float d = Mathf.Sqrt(SqrHorizontal(flocks[i].Centre, ctx.CameraPosition));
            sb.AppendLine($"#{i} {flocks[i].Describe()} dist {d:0}");
        }
        if (renderers != null)
            for (int i = 0; i < renderers.Length; i++)
                if (renderers[i] != null) sb.AppendLine($"{configs[i].speciesId} drawn {renderers[i].DrawnLastFrame}");
        return sb.ToString();
    }
}
