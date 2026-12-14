using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The day logs of every NPC, keyed by NPC name (names are unique: the save matches NPCs by name).
/// Session data, saved with each NPC (<see cref="NPCLifeSave"/>).
/// </summary>
public static class NPCDayLogs
{
    static readonly Dictionary<string, NPCDayLog> logs = new Dictionary<string, NPCDayLog>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    public static void Clear() => logs.Clear();

    /// <summary>Monotonic game time (GameClock.TotalMinutes; real time before a clock exists).</summary>
    public static float Now => GameClock.Instance != null ? GameClock.Instance.TotalMinutes : Time.time / 60f;

    /// <summary>Log of <paramref name="npcName"/>, created if missing (null for an empty name).</summary>
    public static NPCDayLog For(string npcName)
    {
        if (string.IsNullOrEmpty(npcName)) return null;
        if (!logs.TryGetValue(npcName, out NPCDayLog log)) logs[npcName] = log = new NPCDayLog();
        return log;
    }

    /// <summary>Log of <paramref name="npcName"/> if it has one.</summary>
    public static NPCDayLog Get(string npcName)
    {
        return !string.IsNullOrEmpty(npcName) && logs.TryGetValue(npcName, out NPCDayLog log) ? log : null;
    }

    /// <summary>Replaces the log of <paramref name="npcName"/> (load).</summary>
    public static void Set(string npcName, NPCDayLog log)
    {
        if (string.IsNullOrEmpty(npcName)) return;
        if (log == null) logs.Remove(npcName);
        else logs[npcName] = log;
    }
}
