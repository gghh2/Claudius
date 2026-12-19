using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// One shared world time (lot mp_temps, ETUDE_MULTIJOUEUR §5 step 3/4): in a network session the host's
/// <see cref="GameClock"/> and <see cref="WeatherSystem"/> are the authority.
/// - Host: every second (and at once when a client asks, on arrival) it sends the clock (minutes, speed) and the
///   weather (seed, forced regime, ground wetness, rain totals) to the clients.
/// - Client: <see cref="GameClock.ApplyRemoteState"/> (the clock follows the host smoothly and no longer advances
///   alone), <see cref="WeatherSystem.ApplyNetState"/> (same seed + same clock = same sky, same rain).
/// The day, the season, the sun and the weather regimes all derive from these two states.
///
/// Uses NGO named messages (no network prefab). Solo: <see cref="NetSession.IsActive"/> is false, nothing runs.
/// The time skip vote (<see cref="NetTimeSkip"/>) rides on the same driver.
/// </summary>
public static class NetWorldTime
{
    internal const string StateMessage = "claudius.time.state";
    internal const string HelloMessage = "claudius.time.hello";
    const float SendInterval = 1f;
    const string LogTag = "[NET]";

    static CustomMessagingManager registered;
    static float nextSend;
    static bool helloSent;
    static GameObject driver;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        registered = null;
        nextSend = 0f;
        helloSent = false;
        driver = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Install()
    {
        if (driver != null) return;
        driver = new GameObject("NetWorldTime");
        driver.hideFlags = HideFlags.HideInHierarchy;
        Object.DontDestroyOnLoad(driver);
        driver.AddComponent<NetWorldTimeDriver>();
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode != LoadSceneMode.Single) return;
        helloSent = false; // a client asks the host for the time again in each game scene
        nextSend = 0f;
    }

    /// <summary>The network session runs (host or client) with its NetworkManager listening.</summary>
    internal static NetworkManager Manager
    {
        get
        {
            if (!NetSession.IsActive) return null;
            NetworkManager nm = NetworkManager.Singleton;
            return nm != null && nm.IsListening && !nm.ShutdownInProgress && nm.CustomMessagingManager != null ? nm : null;
        }
    }

    internal static bool Verbose => GlobalDebugManager.IsDebugEnabled(DebugSystem.Player);

    /// <summary>Called every frame by <see cref="NetWorldTimeDriver"/>.</summary>
    internal static void Tick()
    {
        NetworkManager nm = Manager;
        if (nm == null)
        {
            if (registered != null) registered = null; // the manager is gone with its handlers
            GameClock idle = GameClock.Instance;
            if (idle != null && idle.IsRemoteDriven && !NetSession.IsActive) idle.ClearRemote();
            NetTimeSkip.ResetLocal();
            return;
        }
        if (registered != nm.CustomMessagingManager) Register(nm.CustomMessagingManager);
        if (!SceneNames.IsGameActive) return;

        if (nm.IsServer)
        {
            if (Time.unscaledTime >= nextSend)
            {
                nextSend = Time.unscaledTime + SendInterval;
                if (nm.ConnectedClientsIds.Count > 1) SendState(nm, null);
            }
        }
        else if (!helloSent && GameClock.Instance != null)
        {
            helloSent = true;
            using (var w = new FastBufferWriter(8, Allocator.Temp))
            {
                w.WriteValueSafe((byte)1);
                nm.CustomMessagingManager.SendNamedMessage(HelloMessage, NetworkManager.ServerClientId, w);
            }
        }
        NetTimeSkip.Tick(nm);
    }

    static void Register(CustomMessagingManager cmm)
    {
        registered = cmm;
        cmm.RegisterNamedMessageHandler(StateMessage, OnState);
        cmm.RegisterNamedMessageHandler(HelloMessage, OnHello);
        NetTimeSkip.Register(cmm);
    }

    // ---------- Host ----------

    /// <summary>Sends the clock and the weather to <paramref name="target"/> (null: every client).</summary>
    internal static void SendState(NetworkManager nm, ulong? target)
    {
        GameClock clock = GameClock.Instance;
        if (clock == null) return;
        float speed = clock.IsSkipping || (clock.isPaused && !GamePause.WorldPauseBlocked) ? 0f : clock.MinutesPerRealSecond;
        WeatherSaveData weather = WeatherSystem.Instance != null ? WeatherSystem.Capture() : null;

        using (var w = new FastBufferWriter(160, Allocator.Temp))
        {
            w.WriteValueSafe(clock.TotalMinutes);
            w.WriteValueSafe(speed);
            w.WriteValueSafe(clock.IsSkipping);
            bool hasWeather = weather != null;
            w.WriteValueSafe(hasWeather);
            if (hasWeather)
            {
                ulong seed;
                ulong.TryParse(weather.seed, out seed);
                w.WriteValueSafe(seed);
                w.WriteValueSafe(weather.groundWetness);
                w.WriteValueSafe(weather.rain24h);
                w.WriteValueSafe(weather.rainTotal);
                w.WriteValueSafe(weather.forced);
                w.WriteValueSafe(weather.forcedRegime);
                w.WriteValueSafe(weather.forceStart);
                w.WriteValueSafe(weather.forceEnd);
                w.WriteValueSafe(weather.mistForcedUntil);
            }
            CustomMessagingManager cmm = nm.CustomMessagingManager;
            if (target.HasValue)
            {
                if (target.Value != NetworkManager.ServerClientId) cmm.SendNamedMessage(StateMessage, target.Value, w);
                return;
            }
            foreach (ulong id in nm.ConnectedClientsIds)
                if (id != NetworkManager.ServerClientId) cmm.SendNamedMessage(StateMessage, id, w);
        }
    }

    /// <summary>A client arrived in the game scene: it gets the current hour and weather at once.</summary>
    static void OnHello(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = Manager;
        if (nm == null || !nm.IsServer) return;
        SendState(nm, sender);
        NetTimeSkip.OnClientArrived(nm, sender);
        if (Verbose) Debug.Log($"{LogTag} Heure et météo envoyées à {NetSession.NameOf(sender)}.");
    }

    // ---------- Client ----------

    static void OnState(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = Manager;
        if (nm == null || nm.IsServer) return;
        reader.ReadValueSafe(out float minutes);
        reader.ReadValueSafe(out float speed);
        reader.ReadValueSafe(out bool skipping);
        reader.ReadValueSafe(out bool hasWeather);
        WeatherSaveData weather = null;
        if (hasWeather)
        {
            weather = new WeatherSaveData();
            reader.ReadValueSafe(out ulong seed);
            weather.seed = seed.ToString();
            reader.ReadValueSafe(out weather.groundWetness);
            reader.ReadValueSafe(out weather.rain24h);
            reader.ReadValueSafe(out weather.rainTotal);
            reader.ReadValueSafe(out weather.forced);
            reader.ReadValueSafe(out weather.forcedRegime);
            reader.ReadValueSafe(out weather.forceStart);
            reader.ReadValueSafe(out weather.forceEnd);
            reader.ReadValueSafe(out weather.mistForcedUntil);
        }
        if (!SceneNames.IsGameActive) return;
        // The host's lapse is played by NetTimeSkip (lapse / done messages): the clock waits for the jump.
        if (!skipping && GameClock.Instance != null) GameClock.Instance.ApplyRemoteState(minutes, speed);
        if (weather != null) WeatherSystem.ApplyNetState(weather);
    }
}

/// <summary>Per-frame driver of <see cref="NetWorldTime"/> and <see cref="NetTimeSkip"/> (persistent, hidden).</summary>
public class NetWorldTimeDriver : MonoBehaviour
{
    void Update() => NetWorldTime.Tick();
}
