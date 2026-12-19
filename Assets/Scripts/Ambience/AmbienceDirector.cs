using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Root of the runtime ambience: soundscape, night fireflies and morning mist.
/// Installs itself in any scene that has the player and a terrain (so never in
/// the main menu): nothing to place in the scene, like PlayerEars.
///
/// Samples the biomes around the listener twice a second, smooths them, and
/// exposes the time-of-day windows the children use.
/// </summary>
public class AmbienceDirector : MonoBehaviour
{
    const float SampleInterval = 0.5f;
    const float VillageRefreshInterval = 30f;

    public static AmbienceDirector Instance { get; private set; }

    public AmbienceProfile Profile { get; private set; }
    public AmbienceBiomeSampler Sampler { get; private set; }
    /// <summary>Smoothed biome weights at the listener.</summary>
    public BiomeWeights Biomes { get; private set; }
    /// <summary>Where the world is heard from (PlayerEars, else the player).</summary>
    public Transform Listener { get; private set; }
    public Transform Player { get; private set; }

    BiomeWeights targetBiomes;
    float nextSampleTime;
    float nextVillageRefresh;
    float nextDebugLog;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        TryInstall();
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => TryInstall();

    static void TryInstall()
    {
        if (Instance != null) return;
        var player = PlayerRegistry.Local;
        var terrain = FindFirstObjectByType<Terrain>();
        if (player == null || terrain == null) return;

        // No asset yet: run with defaults (silent soundscape, procedural materials).
        AmbienceProfile profile = AmbienceProfile.Active;
        if (profile == null) profile = AmbienceProfile.CreateDefaults();

        // Lives in the terrain's scene (the player itself is DontDestroyOnLoad):
        // it goes away with the world, so it never leaks into the main menu.
        var go = new GameObject("Ambience");
        SceneManager.MoveGameObjectToScene(go, terrain.gameObject.scene);
        var director = go.AddComponent<AmbienceDirector>();
        director.Init(profile, player.transform);
    }

    void Init(AmbienceProfile profile, Transform player)
    {
        Instance = this;
        Profile = profile;
        Player = player;
        Sampler = new AmbienceBiomeSampler(profile);
        Sampler.Build();
        ResolveListener();
        targetBiomes = Sampler.Sample(ListenerPosition);
        Biomes = targetBiomes;

        gameObject.AddComponent<AmbienceSoundscape>();
        if (profile.firefliesEnabled) CreateChild<FireflyField>("Fireflies");
        if (profile.mistEnabled) CreateChild<MorningMist>("MorningMist");

        Log($"installed — profile '{profile.name}', {Sampler.PlantCount} plants indexed, water level {Sampler.WaterLevel:0.0}");
    }

    void CreateChild<T>(string childName) where T : Component
    {
        var child = new GameObject(childName);
        child.transform.SetParent(transform, false);
        child.AddComponent<T>();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    public Vector3 ListenerPosition
    {
        get
        {
            if (Listener != null && Listener.gameObject.activeInHierarchy) return Listener.position;
            if (Player != null) return Player.position + Vector3.up * 1.6f;
            return Camera.main != null ? Camera.main.transform.position : Vector3.zero;
        }
    }

    void ResolveListener()
    {
        Listener = null;
        foreach (AudioListener l in FindObjectsByType<AudioListener>(FindObjectsSortMode.None))
            if (l.isActiveAndEnabled) { Listener = l.transform; break; }
    }

    /// <summary>False after a script hot-reload in Play mode (non-serialized state lost).</summary>
    public bool IsReady => Profile != null && Sampler != null;

    void Update()
    {
        if (!IsReady)
        {
            // Hot reload wiped the runtime state: rebuild from scratch.
            Destroy(gameObject);
            if (Instance == this || Instance == null) { Instance = null; TryInstall(); }
            return;
        }
        if (Listener == null || !Listener.gameObject.activeInHierarchy) ResolveListener();

        if (Time.unscaledTime >= nextVillageRefresh)
        {
            nextVillageRefresh = Time.unscaledTime + VillageRefreshInterval;
            Sampler.RefreshVillages();
        }
        if (Time.unscaledTime >= nextSampleTime)
        {
            nextSampleTime = Time.unscaledTime + SampleInterval;
            targetBiomes = Sampler.Sample(ListenerPosition);
        }
        Biomes = BiomeWeights.MoveTowards(Biomes, targetBiomes, Time.unscaledDeltaTime / Profile.biomeFadeSeconds);

        if (DebugOn && Time.unscaledTime >= nextDebugLog)
        {
            nextDebugLog = Time.unscaledTime + 10f;
            Log($"{AmbienceClock.Hour:00.00}h — {Biomes}");
        }
    }

    // ===== Time of day =====

    /// <summary>Weight (0..1) of a time slot now, crossfaded at the boundaries.</summary>
    public float SlotWeight(AmbienceTimeSlot slot)
    {
        float h = AmbienceClock.Hour;
        float rise = AmbienceClock.SunriseHour, set = AmbienceClock.SunsetHour;
        float fade = Profile.slotCrossfadeHours;
        switch (slot)
        {
            case AmbienceTimeSlot.Dawn: return AmbienceClock.Window(h, rise - 1f, rise + 2f, fade);
            case AmbienceTimeSlot.Day: return AmbienceClock.Window(h, rise + 2f, set, fade);
            case AmbienceTimeSlot.Dusk: return AmbienceClock.Window(h, set, set + 3f, fade);
            case AmbienceTimeSlot.Night: return AmbienceClock.Window(h, set + 3f, rise - 1f + 24f, fade);
            default: return 0f;
        }
    }

    /// <summary>1 from a bit after sunset to a bit before sunrise.</summary>
    public float NightFactor =>
        AmbienceClock.Window(AmbienceClock.Hour, AmbienceClock.SunsetHour + 1f, AmbienceClock.SunriseHour - 0.5f + 24f, 1.5f);

    /// <summary>Mist amount: from the weather's dew point when there is weather (SPEC_meteo §2.4), else the dawn window.</summary>
    public float MistFactor => WeatherLayer.MistActive ? WeatherLayer.Mist :
        AmbienceClock.Window(AmbienceClock.Hour,
            AmbienceClock.SunriseHour + Profile.mistStartOffset,
            AmbienceClock.SunriseHour + Profile.mistEndOffset,
            Profile.mistFadeHours);

    // ===== Logs =====

    public static bool DebugOn => GlobalDebugManager.IsDebugEnabled(DebugSystem.Ambience);

    public static void Log(string message)
    {
        if (DebugOn) Debug.Log($"[Ambience] {message}");
    }
}

/// <summary>Game time helpers (GameClock + DayNightCycle sunrise/sunset).</summary>
public static class AmbienceClock
{
    static DayNightCycle cycle;
    static GameClock clock;
    static float nextClockSearch;

    /// <summary>Fractional hour 0..24 (noon when there is no clock).</summary>
    public static float Hour
    {
        get
        {
            GameClock c = Clock;
            return c != null ? (c.TotalMinutes % (24f * 60f)) / 60f : 12f;
        }
    }

    /// <summary>GameClock.Instance, or a scene search (the static is lost after a hot reload).</summary>
    static GameClock Clock
    {
        get
        {
            if (GameClock.Instance != null) return GameClock.Instance;
            if (clock == null && Time.unscaledTime >= nextClockSearch)
            {
                nextClockSearch = Time.unscaledTime + 2f;
                clock = Object.FindFirstObjectByType<GameClock>();
            }
            return clock;
        }
    }

    static DayNightCycle Cycle
    {
        get
        {
            if (cycle == null) cycle = Object.FindFirstObjectByType<DayNightCycle>();
            return cycle;
        }
    }

    public static float SunriseHour => Cycle != null ? Cycle.sunriseHour : 6f;
    public static float SunsetHour => Cycle != null ? Cycle.sunsetHour : 18f;

    /// <summary>
    /// Trapezoid: 1 inside [start, end] (hours, end may exceed 24), linear ramps of
    /// <paramref name="fade"/> hours centred on each edge, wrapping around midnight.
    /// Adjacent windows sharing an edge crossfade to a constant sum of 1.
    /// </summary>
    public static float Window(float hour, float start, float end, float fade)
    {
        float best = 0f;
        for (int k = -1; k <= 1; k++)
        {
            float h = hour + 24f * k;
            float half = Mathf.Max(0.01f, fade * 0.5f);
            float up = Mathf.InverseLerp(start - half, start + half, h);
            float down = Mathf.InverseLerp(end + half, end - half, h);
            best = Mathf.Max(best, Mathf.Min(up, down));
        }
        return best;
    }
}
