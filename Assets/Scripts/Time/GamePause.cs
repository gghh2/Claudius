using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// The only writer of <c>Time.timeScale</c> (ADR 0003, ETUDE_MULTIJOUEUR §3.2 / §5 step 0.2).
///
/// A system that wants the world frozen (a blocking panel, the shop, the dev console...) calls
/// <see cref="Request"/> with itself as owner and <see cref="Release"/> when done: the world is frozen
/// while at least one owner holds a request. Requesting twice with the same owner counts once.
/// Owners that are destroyed Unity objects are dropped automatically, so a panel destroyed while
/// open never leaves the game frozen.
///
/// <see cref="SetTimeScaleOverride"/> imposes a scale over the requests (the time-skip lapse keeps the
/// world at 1 behind its blocking overlay). <see cref="ResetAll"/> clears everything (scene changes,
/// loading a save): it replaces the old « Time.timeScale = 1 » resets.
///
/// Multiplayer hook: when a network session holds more than one player, the network code sets
/// <see cref="WorldPauseBlocked"/> = true. Requests are still counted (the local player is « busy »,
/// <see cref="IsRequested"/>), but the world keeps running for everyone.
/// </summary>
public static class GamePause
{
    struct Entry
    {
        public object Owner;
        public string Reason;
    }

    static readonly List<Entry> requests = new List<Entry>();
    static readonly List<Entry> overrides = new List<Entry>();
    static readonly Dictionary<object, float> overrideScales = new Dictionary<object, float>();
    static bool worldPauseBlocked;
    static bool hooked;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        requests.Clear();
        overrides.Clear();
        overrideScales.Clear();
        worldPauseBlocked = false;
        if (!hooked)
        {
            SceneManager.sceneLoaded += (s, m) => { if (Prune()) Apply(); };
            hooked = true;
        }
    }

    // ===== Queries =====

    /// <summary>True when the world is frozen right now (time scale 0). What « the game is paused » meant
    /// when code read <c>Time.timeScale == 0</c>.</summary>
    public static bool IsPaused => Time.timeScale <= 0f;

    /// <summary>At least one owner asks for a pause (the local player is in a blocking menu), whether or not
    /// the world may actually freeze (<see cref="AllowWorldPause"/>).</summary>
    public static bool IsRequested
    {
        get { Prune(); return requests.Count > 0; }
    }

    /// <summary>Number of owners currently asking for a pause.</summary>
    public static int RequestCount
    {
        get { Prune(); return requests.Count; }
    }

    /// <summary>Set by the network code: a session with more than one player must never freeze the world.
    /// False in solo (and with no network session at all).</summary>
    public static bool WorldPauseBlocked
    {
        get => worldPauseBlocked;
        set
        {
            if (worldPauseBlocked == value) return;
            worldPauseBlocked = value;
            Apply();
        }
    }

    /// <summary>Requests may freeze the world: true in solo, false in a multi-player session.</summary>
    public static bool AllowWorldPause => !worldPauseBlocked;

    /// <summary>True when <paramref name="owner"/> currently holds a pause request.</summary>
    public static bool IsHeldBy(object owner) => IndexOf(requests, owner) >= 0;

    /// <summary>Readable list of the current requests (bug reports, dev console).</summary>
    public static string Describe()
    {
        Prune();
        if (requests.Count == 0 && overrides.Count == 0) return "aucune";
        var sb = new System.Text.StringBuilder();
        foreach (Entry e in requests) sb.Append(sb.Length > 0 ? ", " : "").Append(e.Reason);
        foreach (Entry e in overrides)
            sb.Append(sb.Length > 0 ? ", " : "").Append(e.Reason).Append(" x").Append(overrideScales[e.Owner].ToString("0.##"));
        if (worldPauseBlocked) sb.Append(" (pause du monde bloquée : multi)");
        return sb.ToString();
    }

    // ===== Pause requests =====

    /// <summary>Asks for the world to be frozen until <see cref="Release"/> with the same owner.</summary>
    public static void Request(object owner, string reason)
    {
        if (owner == null) return;
        int i = IndexOf(requests, owner);
        var entry = new Entry { Owner = owner, Reason = string.IsNullOrEmpty(reason) ? owner.ToString() : reason };
        if (i >= 0) requests[i] = entry;
        else requests.Add(entry);
        Apply();
    }

    /// <summary>Gives back the pause <paramref name="owner"/> asked for. No effect if it holds none.</summary>
    public static void Release(object owner)
    {
        if (owner == null) return;
        int i = IndexOf(requests, owner);
        if (i >= 0) requests.RemoveAt(i);
        Apply();
    }

    // ===== Time scale overrides (slow motion, time-skip lapse) =====

    /// <summary>Imposes <paramref name="scale"/> over the pause requests until
    /// <see cref="ClearTimeScaleOverride"/>. The most recent override wins.</summary>
    public static void SetTimeScaleOverride(object owner, float scale, string reason = null)
    {
        if (owner == null) return;
        int i = IndexOf(overrides, owner);
        if (i >= 0) overrides.RemoveAt(i);
        overrides.Add(new Entry { Owner = owner, Reason = string.IsNullOrEmpty(reason) ? owner.ToString() : reason });
        overrideScales[owner] = Mathf.Max(0f, scale);
        Apply();
    }

    public static void ClearTimeScaleOverride(object owner)
    {
        if (owner == null) return;
        int i = IndexOf(overrides, owner);
        if (i >= 0) overrides.RemoveAt(i);
        overrideScales.Remove(owner);
        Apply();
    }

    /// <summary>Clears every request and override: the world runs at 1 (scene change, save loaded,
    /// back to the menu). Replaces the old « Time.timeScale = 1 » resets.</summary>
    public static void ResetAll(string reason = null)
    {
        if ((requests.Count > 0 || overrides.Count > 0) && GlobalDebugManager.IsDebugEnabled(DebugSystem.UI))
            Debug.Log($"[GamePause] Reset ({reason ?? "?"}) — dropped: {Describe()}");
        requests.Clear();
        overrides.Clear();
        overrideScales.Clear();
        Apply();
    }

    // ===== Internals =====

    static void Apply()
    {
        Prune();
        float scale;
        if (overrides.Count > 0) scale = overrideScales[overrides[overrides.Count - 1].Owner];
        else scale = requests.Count > 0 && AllowWorldPause ? 0f : 1f;
        Time.timeScale = scale; // the only write of Time.timeScale in the game code
    }

    static int IndexOf(List<Entry> list, object owner)
    {
        for (int i = 0; i < list.Count; i++)
            if (ReferenceEquals(list[i].Owner, owner)) return i;
        return -1;
    }

    /// <summary>Drops owners that are destroyed Unity objects. True if any was dropped.</summary>
    static bool Prune()
    {
        bool dropped = false;
        for (int i = requests.Count - 1; i >= 0; i--)
            if (IsDestroyed(requests[i].Owner)) { requests.RemoveAt(i); dropped = true; }
        for (int i = overrides.Count - 1; i >= 0; i--)
            if (IsDestroyed(overrides[i].Owner))
            {
                overrideScales.Remove(overrides[i].Owner);
                overrides.RemoveAt(i);
                dropped = true;
            }
        return dropped;
    }

    static bool IsDestroyed(object owner) => owner is Object uo && uo == null;
}
