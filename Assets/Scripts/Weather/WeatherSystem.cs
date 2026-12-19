using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Weather felt at one place (SPEC_meteo §2.5): the regional state corrected by altitude, forest, water, valley and roof.</summary>
public struct WeatherLocal
{
    public float temp, dew, rh;        // °C, °C, %
    public float wind, gust;           // m/s at the place
    public float precip;               // mm/h reaching the ground there (0 under a roof)
    public float mist;                 // 0..1: the air at the dew point and calm
    public float sunRadiation;         // W/m² absorbed by a body in the open
    public float apparent;             // °C, Steadman (dry body)
    public bool roofed;
}

/// <summary>What surrounds a place (0..1 each). Unknown = 0.</summary>
public struct WeatherSite
{
    public float forest, water, valley;
    public bool roofed;
}

/// <summary>
/// The colony's weather, a WORLD state (ADR 0003, ADR 0004): one shared weather, computed by the host,
/// deterministic from a seed and <see cref="GameClock"/> (<see cref="WeatherModel"/>), saved on the world
/// side (<see cref="WeatherSaveData"/>). Installs itself in the Game scene, nothing to place.
///
/// Other systems ask simple questions (<see cref="IsStorm"/>, <see cref="KeepsPeopleIn"/>,
/// <see cref="LocalAt"/>...) and never depend on its internals. Its only integrated state is the
/// ground wetness and the rain totals (caught up in 10-minute steps after a time skip).
/// Logs « [WEATHER] » under GlobalDebugManager (DebugSystem.Weather) or « meteo log ».
/// </summary>
public class WeatherSystem : MonoBehaviour, ITimeSkipListener
{
    public static WeatherSystem Instance { get; private set; }

    // ───── World state (static: survives the scene load that a save load goes through) ─────
    static WeatherModel model;
    static float groundWetness;          // 0 dry .. 1 soaked
    static float rain24h;                // mm, exponentially decayed over a day (≈ last 24 h)
    static float rainTotal;              // mm since the start of the game
    static double mistForcedUntil = -1;  // console « meteo force brume »
    static bool consoleLog;
    static bool hasPendingLoad;

    static WeatherState now;
    static bool hasNow;
    static bool peopleIn, flyersDown;
    static WeatherRegime lastLoggedRegime = (WeatherRegime)(-1);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Instance = null;
        model = null;
        groundWetness = rain24h = rainTotal = 0f;
        mistForcedUntil = -1;
        consoleLog = false;
        hasPendingLoad = false;
        hasNow = false;
        peopleIn = flyersDown = false;
        lastLoggedRegime = (WeatherRegime)(-1);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        TryInstall(SceneManager.GetActiveScene());
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name == SceneNames.MainMenu)
        {
            // Back to the menu: the next game (new or loaded) draws its own weather.
            if (!hasPendingLoad) { model = null; groundWetness = rain24h = rainTotal = 0f; mistForcedUntil = -1; hasNow = false; }
            return;
        }
        TryInstall(scene);
    }

    static void TryInstall(Scene scene)
    {
        if (Instance != null || scene.name != SceneNames.Game) return;
        var go = new GameObject("WeatherSystem");
        SceneManager.MoveGameObjectToScene(go, scene);
        go.AddComponent<WeatherSystem>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        hasPendingLoad = false;
        EnsureModel();
        // Presenters (lot 2): sky / fog / wind layer, rain, lightning, sound.
        gameObject.AddComponent<WeatherVisuals>();
        gameObject.AddComponent<WeatherAudio>();
        gameObject.AddComponent<LightningFx>();
        new GameObject("Rain").AddComponent<RainParticles>().transform.SetParent(transform, false);
    }

    void OnDestroy() { if (Instance == this) Instance = null; }
    void OnEnable() { TimeSkipBus.Register(this); }
    void OnDisable() { TimeSkipBus.Unregister(this); }

    static void EnsureModel()
    {
        if (model != null) return;
        ulong seed = WeatherHash.SplitMix((ulong)System.DateTime.Now.Ticks ^ (ulong)System.Environment.TickCount);
        model = new WeatherModel(seed);
    }

    static double Minutes => GameClock.Instance != null ? GameClock.Instance.TotalMinutes : 8.0 * 60.0;

    // ───────────────────────── Tick ─────────────────────────

    void Update()
    {
        EnsureModel();
        GameClock clock = GameClock.Instance;
        if (clock == null) return;
        now = model.Sample(clock.TotalMinutes);
        hasNow = true;
        UpdateFlags();
        // The body's side (lot 3): on the player's own GameObject, next to its vitals (character state).
        PlayerVitals v = PlayerRegistry.LocalVitals;
        if (v != null && v.GetComponent<PlayerWeatherExposure>() == null) v.gameObject.AddComponent<PlayerWeatherExposure>();
        float dt = clock.SimulationDeltaMinutes;
        if (dt > 0f) Integrate(now, dt);
        LogChanges();
    }

    static void UpdateFlags()
    {
        // Hysteresis: villagers do not run in and out of their houses on every shower cell.
        if (peopleIn) { if (now.storm < 0.15f && now.precip30 < 2f) peopleIn = false; }
        else if (now.storm >= 0.4f || now.precip30 >= 5f) peopleIn = true;
        if (flyersDown) { if (now.storm < 0.1f && now.gust < 11f && now.precip30 < 3f) flyersDown = false; }
        else if (now.storm >= 0.25f || now.gust >= 15f || now.precip30 >= 6f) flyersDown = true;
    }

    /// <summary>Ground wetness and rain totals over <paramref name="minutes"/> of weather <paramref name="s"/>.</summary>
    static void Integrate(WeatherState s, float minutes)
    {
        float hours = minutes / 60f;
        float mm = s.precip * hours;
        rainTotal += mm;
        rain24h = rain24h * Mathf.Exp(-minutes / 1440f) + mm;
        // Wetting: 2 mm soak the topsoil. Drying: vapour pressure deficit, wind, sun.
        float vpd = WeatherPhysics.VapourPressureDeficit(s.temp, s.dew);
        float sun = WeatherPhysics.SunFactor((float)((s.minutes / 60.0) % 24.0)) * (1f - 0.8f * s.cloud);
        float dry = (0.03f + 0.22f * vpd * (1f + 0.15f * s.wind)) * (1f + 1.5f * sun);
        groundWetness = Mathf.Clamp01(groundWetness + mm / 2f - dry * hours * (s.precip > 0.2f ? 0.2f : 1f));
    }

    // ───────────────────────── Time skip ─────────────────────────

    public int SkipOrder => 90; // before the ecosystem (100) and the NPCs (200): they read the new weather

    public void OnTimeSkipped(TimeSkip skip)
    {
        EnsureModel();
        const float step = 10f;
        for (double m = skip.FromMinutes; m < skip.ToMinutes; m += step)
        {
            float dt = (float)System.Math.Min(step, skip.ToMinutes - m);
            Integrate(model.Sample(m), dt);
        }
        now = model.Sample(skip.ToMinutes);
        hasNow = true;
        // No hysteresis carried over a jump: decide from the new weather.
        peopleIn = now.storm >= 0.4f || now.precip30 >= 5f;
        flyersDown = now.storm >= 0.25f || now.gust >= 15f || now.precip30 >= 6f;
        Log($"saut de {skip.Hours:0.#} h : {Describe(now)}, sol {groundWetness:P0}, pluie 24 h {rain24h:0.#} mm");
    }

    // ───────────────────────── Queries ─────────────────────────

    public static bool HasWeather => Instance != null && hasNow;

    /// <summary>Regional weather now (sea level, open ground). Fair default without a weather system.</summary>
    public static WeatherState Now
    {
        get
        {
            if (hasNow) return now;
            return new WeatherState { regime = WeatherRegime.Clear, cloud = 0.2f, wind = 2f, gust = 2.5f, windFromDeg = 90f, pressure = 1012f, temp = 27f, dew = 21f };
        }
    }

    public static float GroundWetness => groundWetness;
    public static float Rain24h => rain24h;
    public static float RainTotal => rainTotal;
    public static ulong Seed { get { EnsureModel(); return model.Seed; } }
    public static WeatherModel Model { get { EnsureModel(); return model; } }

    public static bool IsRaining => HasWeather && now.precip >= 0.3f;
    public static bool IsHeavyRain => HasWeather && now.precip30 >= 4f;
    public static bool IsStorm => HasWeather && now.storm >= 0.4f;
    /// <summary>Storm or heavy rain (with hysteresis): villagers go in, hunts and fishing wait (SPEC_meteo §4.4).</summary>
    public static bool KeepsPeopleIn => HasWeather && peopleIn;
    /// <summary>The hamlet's evening vigil does not happen in this rain.</summary>
    public static bool VigilRainedOut => HasWeather && (now.precip30 >= 2f || now.storm >= 0.3f);
    /// <summary>Birds and pterosaurs land and wait (storm, strong gusts, downpour).</summary>
    public static bool GroundsFlyers => HasWeather && flyersDown;
    /// <summary>Pauses of the ground fauna: longer in rain, much longer in a storm.</summary>
    public static float FaunaIdleMultiplier => HasWeather ? 1f + 1.5f * now.storm + 0.12f * Mathf.Min(now.precip30, 5f) : 1f;
    public static bool HuntsHeldBack => KeepsPeopleIn;

    /// <summary>
    /// Fishing quality factor (SPEC_meteo §4.4): fish bite better before a front (falling barometer) and
    /// in a light rain, poorly in a storm; the spear needs clear water (rain makes it muddy).
    /// </summary>
    public static float FishingFactor(bool spear)
    {
        if (!HasWeather) return 1f;
        float f = 1f;
        if (now.pressureTrend < -1.2f) f *= 1.2f;
        if (now.precip > 0.3f && now.precip < 3f && now.storm < 0.1f) f *= 1.1f;
        f *= 1f - 0.5f * now.storm;
        if (spear) f *= 1f - 0.4f * Mathf.Clamp01(rain24h / 25f);
        return f;
    }

    /// <summary>Sea level of the world (water plane), for the altitude lapse.</summary>
    public static float SeaLevel
    {
        get
        {
            AmbienceDirector a = AmbienceDirector.Instance;
            return a != null && a.IsReady ? a.Sampler.WaterLevel : 1.5f;
        }
    }

    /// <summary>The weather felt at <paramref name="position"/> in <paramref name="site"/> (SPEC_meteo §2.5).</summary>
    public static WeatherLocal LocalAt(Vector3 position, WeatherSite site)
    {
        WeatherState s = Now;
        float hour = (float)((System.Math.Max(0.0, s.minutes) / 60.0) % 24.0);
        float shape = WeatherPhysics.DiurnalShape(hour);
        float sun = WeatherPhysics.SunFactor(hour);
        float half = WeatherClimate.HalfRange(s.season, s.cloud);
        float dz = position.y - SeaLevel;

        float t = s.temp - WeatherPhysics.LapseRate * dz;
        float td = s.dew - WeatherPhysics.DewLapseRate * dz;
        // Water: a damped daily range. Forest: shade by day, a lid at night. Valley: cold air pools on clear calm nights.
        t -= site.water * 0.25f * half * shape;
        t += site.forest * (-1.5f * Mathf.Max(0f, shape) * sun + 0.8f * Mathf.Max(0f, -shape));
        t -= site.valley * 3f * (1f - s.cloud) * Mathf.Clamp01(1f - s.wind / 3f) * Mathf.Max(0f, -shape);
        td = Mathf.Min(td, t);

        float exposure = Mathf.Clamp(1f + dz / 300f, 0.8f, 1.6f) * (1f - 0.65f * site.forest);
        var l = new WeatherLocal
        {
            temp = t,
            dew = td,
            rh = WeatherPhysics.RelativeHumidity(t, td),
            wind = s.wind * exposure,
            gust = s.gust * exposure,
            roofed = site.roofed,
            precip = site.roofed ? 0f : s.precip * (1f - 0.35f * site.forest),
        };
        float spread = t - td;
        l.mist = Mathf.Clamp01((1.2f - spread) / 1.2f) * Mathf.Clamp01((3f - l.wind) / 2.5f) * (1f - 0.5f * Mathf.Clamp01(s.precip / 3f));
        if (s.minutes < mistForcedUntil) l.mist = 1f;
        l.sunRadiation = site.roofed ? 0f : 100f * sun * (1f - 0.8f * s.cloud) * (1f - 0.85f * site.forest);
        l.apparent = WeatherPhysics.ApparentTemperature(t, td, l.wind, l.sunRadiation);
        return l;
    }

    /// <summary>Is there a roof (or an overhang) above <paramref name="position"/>? Ignores <paramref name="self"/>'s colliders.</summary>
    public static bool IsRoofed(Vector3 position, Transform self = null, float startHeight = 2.2f, float maxHeight = 15f)
    {
        Vector3 origin = position + Vector3.up * startHeight;
        int n = Physics.RaycastNonAlloc(origin, Vector3.up, roofHits, maxHeight, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Collider c = roofHits[i].collider;
            if (c == null) continue;
            if (self != null && c.transform.IsChildOf(self)) continue;
            return true;
        }
        return false;
    }
    static readonly RaycastHit[] roofHits = new RaycastHit[8];

    /// <summary>Valley depth 0..1 around <paramref name="p"/>: the mean ground 60 m around is up to 15 m higher.</summary>
    public static float ValleyAt(Vector3 p)
    {
        Terrain t = Terrain.activeTerrain;
        if (t == null) return 0f;
        float here = t.SampleHeight(p);
        float sum = 0f;
        for (int i = 0; i < 4; i++)
        {
            float a = i * Mathf.PI * 0.5f;
            sum += t.SampleHeight(p + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 60f);
        }
        return Mathf.Clamp01((sum / 4f - here) / 15f);
    }

    /// <summary>Rain that reaches a fire at <paramref name="position"/> (mm/h, the last 30 minutes), 0 under a roof.</summary>
    public static float RainOnFire(Vector3 position, bool roofed) => !HasWeather || roofed ? 0f : now.precip30;

    // ───────────────────────── Words (prompt, chatter, console) ─────────────────────────

    static string WindWords(float wind)
    {
        if (wind < 1.5f) return "pas un souffle de vent";
        if (wind < 4f) return "une petite brise";
        if (wind < 8f) return "du vent";
        if (wind < 13f) return "un vent fort";
        return "un vent violent";
    }

    static string FromWords(float fromDeg)
    {
        string[] dirs = { "du nord", "du nord-est", "de l'est", "du sud-est", "du sud", "du sud-ouest", "de l'ouest", "du nord-ouest" };
        return dirs[Mathf.RoundToInt(Mathf.Repeat(fromDeg, 360f) / 45f) % 8];
    }

    static string HeatWords(float apparent)
    {
        if (apparent >= 41f) return "une chaleur écrasante";
        if (apparent >= 34f) return "chaud et lourd";
        if (apparent >= 27f) return "doux et humide";
        if (apparent >= 21f) return "frais";
        return "froid pour le pays";
    }

    static string SkyWords(WeatherState s)
    {
        if (s.storm >= 0.4f) return "un orage éclate";
        if (s.precip >= 6f) return "il pleut à verse";
        if (s.precip >= 1.5f) return "il pleut";
        if (s.precip >= 0.3f) return "il bruine";
        if (s.cloud >= 0.85f) return "le ciel est couvert";
        if (s.cloud >= 0.45f) return "le ciel est nuageux";
        return "le ciel est dégagé";
    }

    /// <summary>What the sky says is coming (the colonists' weather lore: barometer-like signs, the next regime).</summary>
    public static string TrendWords()
    {
        if (!HasWeather) return null;
        double m = now.minutes;
        double change = model.NextChangeAfter(m);
        WeatherRegime next = model.NaturalRegimeAt(change + 1.0);
        bool soon = change - m < 180.0;
        if (soon && next == WeatherRegime.Storm && now.storm < 0.2f) return "le ciel se charge, un orage menace";
        if (soon && (next == WeatherRegime.Rain || next == WeatherRegime.Showers) && now.precip < 0.3f) return "la pluie ne va pas tarder";
        if (now.precip >= 0.3f && soon && (next == WeatherRegime.Clear || next == WeatherRegime.Cloudy)) return "ça devrait se calmer bientôt";
        if (now.pressureTrend <= -1.5f) return "le temps se gâte";
        if (now.pressureTrend >= 1.5f) return "le temps se lève";
        return null;
    }

    /// <summary>Line of the dialogue context (NPCWorldContext): weather, feeling, trend, season. Words, no instruments.</summary>
    public static string PromptLine(Vector3? position)
    {
        if (!HasWeather) return null;
        WeatherLocal l = position.HasValue ? LocalAt(position.Value, default) : LocalAt(Vector3.up * SeaLevel, default);
        var sb = new StringBuilder("Temps qu'il fait : ").Append(SkyWords(now));
        sb.Append(", ").Append(HeatWords(l.apparent));
        sb.Append(", ").Append(WindWords(l.wind));
        if (l.wind >= 1.5f) sb.Append(' ').Append(FromWords(now.windFromDeg));
        if (l.mist > 0.5f) sb.Append(", une brume couvre les creux et l'eau");
        if (rain24h >= 15f && now.precip < 0.3f) sb.Append(", le sol est détrempé par la pluie");
        else if (groundWetness < 0.05f && rain24h < 0.5f && now.season < 0.3f) sb.Append(", tout est sec");
        string trend = TrendWords();
        if (trend != null) sb.Append(" ; ").Append(trend);
        sb.Append(". Saison : ").Append(WeatherClimate.SeasonLabel(now.minutes)).Append('.');
        return sb.ToString();
    }

    /// <summary>A weather subject worth chatting about, or null when the weather is unremarkable.</summary>
    public static string ChatterTopic()
    {
        if (!HasWeather) return null;
        if (now.storm >= 0.3f) return "l'orage qui gronde";
        if (now.precip30 >= 4f) return "la pluie qui ne s'arrête pas";
        if (rain24h >= 25f) return "toute cette pluie depuis hier";
        string trend = TrendWords();
        if (trend != null && trend.Contains("orage")) return "l'orage qui se prépare";
        if (trend != null && trend.Contains("pluie")) return "la pluie qui arrive";
        WeatherLocal l = LocalAt(Vector3.up * SeaLevel, default);
        if (l.apparent >= 40f) return "cette chaleur écrasante";
        if (l.mist > 0.6f) return "la brume de ce matin";
        if (now.season < 0.15f && rain24h < 0.2f && WeatherClimate.SeasonWetness(now.minutes + 2880.0) > 0.2f) return "les pluies qui tardent";
        return null;
    }

    /// <summary>One short fact line for the chatter AI prompt (always, when there is weather).</summary>
    public static string ChatterFact()
    {
        if (!HasWeather) return null;
        string trend = TrendWords();
        return "temps : " + SkyWords(now) + (trend != null ? ", " + trend : "");
    }

    public static string Describe(WeatherState s) =>
        $"{WeatherClimate.RegimeLabel(s.regime)}{(s.forced ? " (forcé)" : "")} {s.temp:0.0} °C, rosée {s.dew:0.0} °C, HR {s.RelativeHumidity:0} %, " +
        $"pluie {s.precip:0.0} mm/h, vent {s.wind:0.0} m/s (rafale {s.gust:0.0}) {FromWords(s.windFromDeg)}, {s.pressure:0} hPa ({s.pressureTrend:+0.0;-0.0} en 3 h), " +
        $"nuages {s.cloud:P0}, orage {s.storm:0.00}";

    // ───────────────────────── Console helpers ─────────────────────────

    public static void ForceRegime(WeatherRegime regime, float hours)
    {
        EnsureModel();
        double m = Minutes;
        model.Force(regime, m, m + hours * 60.0);
        Log($"forcé : {WeatherClimate.RegimeLabel(regime)} pendant {hours:0.#} h");
    }

    public static void ForceMist(float hours)
    {
        EnsureModel();
        double m = Minutes;
        model.Force(WeatherRegime.Clear, m, m + hours * 60.0);
        mistForcedUntil = m + hours * 60.0;
        Log($"forcé : brume pendant {hours:0.#} h");
    }

    public static void StopForce()
    {
        EnsureModel();
        model.ClearForce(Minutes);
        mistForcedUntil = -1;
    }

    public static void SetSeed(ulong seed)
    {
        WeatherModel old = model;
        model = new WeatherModel(seed);
        if (old != null && old.HasForce) model.Force(old.ForcedRegime, old.ForceStart, old.ForceEnd);
    }

    public static bool MistForced => model != null && Minutes < mistForcedUntil;

    // ───────────────────────── Save (world side) ─────────────────────────

    public static WeatherSaveData Capture()
    {
        EnsureModel();
        return new WeatherSaveData
        {
            seed = model.Seed.ToString(),
            groundWetness = groundWetness,
            rain24h = rain24h,
            rainTotal = rainTotal,
            forced = model.HasForce && model.ForceEnd > Minutes,
            forcedRegime = (int)model.ForcedRegime,
            forceStart = model.ForceStart,
            forceEnd = model.ForceEnd,
            mistForcedUntil = mistForcedUntil,
        };
    }

    /// <summary>Null (older save): keeps the weather drawn for this session (saved from now on).</summary>
    public static void Apply(WeatherSaveData d)
    {
        if (d == null) { EnsureModel(); return; }
        ulong seed;
        if (!ulong.TryParse(d.seed, out seed)) seed = 1;
        model = new WeatherModel(seed);
        if (d.forced) model.Force((WeatherRegime)Mathf.Clamp(d.forcedRegime, 0, 4), d.forceStart, d.forceEnd);
        groundWetness = Mathf.Clamp01(d.groundWetness);
        rain24h = Mathf.Max(0f, d.rain24h);
        rainTotal = Mathf.Max(0f, d.rainTotal);
        mistForcedUntil = d.mistForcedUntil;
        hasNow = false;
        hasPendingLoad = Instance == null; // applied from the menu before the Game scene: keep it through the load
        lastLoggedRegime = (WeatherRegime)(-1);
    }

    /// <summary>
    /// Network client (mp_temps): the host's weather. The model is rebuilt only when the seed or the forced
    /// regime changed (the regimes are deterministic from them and the shared clock); the ground state is taken as is.
    /// </summary>
    public static void ApplyNetState(WeatherSaveData d)
    {
        if (d == null) return;
        ulong seed;
        if (!ulong.TryParse(d.seed, out seed)) return;
        bool sameForce = model != null && model.HasForce == d.forced
                         && (!d.forced || (model.ForcedRegime == (WeatherRegime)d.forcedRegime && model.ForceStart == d.forceStart && model.ForceEnd == d.forceEnd));
        if (model == null || model.Seed != seed || !sameForce)
        {
            model = new WeatherModel(seed);
            if (d.forced) model.Force((WeatherRegime)Mathf.Clamp(d.forcedRegime, 0, 4), d.forceStart, d.forceEnd);
            lastLoggedRegime = (WeatherRegime)(-1);
        }
        groundWetness = Mathf.Clamp01(d.groundWetness);
        rain24h = Mathf.Max(0f, d.rain24h);
        rainTotal = Mathf.Max(0f, d.rainTotal);
        mistForcedUntil = d.mistForcedUntil;
    }

    // ───────────────────────── Logs ─────────────────────────

    public static bool LogOn => consoleLog || GlobalDebugManager.IsDebugEnabled(DebugSystem.Weather);
    public static bool ConsoleLog { get => consoleLog; set => consoleLog = value; }

    public static void Log(string msg)
    {
        if (LogOn) Debug.Log("[WEATHER] " + msg);
    }

    static void LogChanges()
    {
        if (now.regime == lastLoggedRegime) return;
        lastLoggedRegime = now.regime;
        Log($"{GameClock.Instance?.FormatNow()} — {Describe(now)} — {WeatherClimate.SeasonLabel(now.minutes)}");
    }
}

/// <summary>World side of the save (ADR 0003): the seed, the forced regime, the integrated ground state.</summary>
[System.Serializable]
public class WeatherSaveData
{
    /// <summary>ulong as text (JsonUtility has no ulong).</summary>
    public string seed;
    public float groundWetness;
    public float rain24h;
    public float rainTotal;
    public bool forced;
    public int forcedRegime;
    public double forceStart;
    public double forceEnd;
    public double mistForcedUntil = -1;
}
