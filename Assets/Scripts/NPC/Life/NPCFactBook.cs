using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The news each NPC knows (<see cref="NPCFact"/>), keyed by NPC name: at most
/// <see cref="MaxFactsPerNpc"/>, one per news (the freshest telling wins). News dies after
/// <see cref="MaxHops"/> tellings or <see cref="MaxAgeMinutes"/> of game time.
/// Session data, saved with each NPC (<see cref="NPCLifeSave"/>).
/// </summary>
public static class NPCFactBook
{
    public const int MaxFactsPerNpc = 8;
    /// <summary>Told more than this many times: no longer passed on, then forgotten.</summary>
    public const int MaxHops = 2;
    /// <summary>About 2 days of game time.</summary>
    public const float MaxAgeMinutes = 2f * 1440f;

    static readonly Dictionary<string, List<NPCFact>> facts = new Dictionary<string, List<NPCFact>>();

    /// <summary>(npcName, fact) after an NPC learned a news it did not know (not on load: <see cref="Set"/>).</summary>
    public static event System.Action<string, NPCFact> Learned;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { facts.Clear(); Learned = null; }

    public static void Clear() => facts.Clear();

    static float Now => NPCDayLogs.Now;

    /// <summary>The facts of <paramref name="npcName"/> (live list, pruned; empty if none).</summary>
    public static List<NPCFact> Of(string npcName)
    {
        if (string.IsNullOrEmpty(npcName)) return new List<NPCFact>();
        if (!facts.TryGetValue(npcName, out List<NPCFact> list)) facts[npcName] = list = new List<NPCFact>();
        Prune(list, Now);
        return list;
    }

    /// <summary>
    /// <paramref name="npcName"/> learns <paramref name="fact"/>: kept if new, or if fresher / closer
    /// to the source than what it knew. Returns true if its knowledge changed.
    /// </summary>
    public static bool Learn(string npcName, NPCFact fact)
    {
        if (fact == null || fact.hops > MaxHops || Now - fact.gameMinute > MaxAgeMinutes) return false;
        List<NPCFact> list = Of(npcName);
        int i = list.FindIndex(f => f.SameNewsAs(fact));
        if (i >= 0)
        {
            NPCFact known = list[i];
            bool better = fact.gameMinute > known.gameMinute + 1f || (fact.gameMinute >= known.gameMinute - 1f && fact.hops < known.hops);
            if (!better) return false;
            list.RemoveAt(i);
        }
        else if (list.Count >= MaxFactsPerNpc)
        {
            list.RemoveAt(OldestIndex(list));
        }
        list.Add(fact);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[Facts] {npcName} sait : {fact.text} ({fact.kind}, {fact.hops} saut(s), de {fact.origin})");
        Learned?.Invoke(npcName, fact);
        return true;
    }

    /// <summary><paramref name="npcName"/> forgets a news (residents of a hamlet once a shortage is over).</summary>
    public static void Forget(string npcName, NPCFactKind kind, string zoneId, string subject)
    {
        if (string.IsNullOrEmpty(npcName) || !facts.TryGetValue(npcName, out List<NPCFact> list)) return;
        list.RemoveAll(f => f.kind == kind && f.zoneId == zoneId && f.subject == subject);
    }

    /// <summary>The <paramref name="max"/> freshest facts of <paramref name="npcName"/>, optionally skipping some.</summary>
    public static List<NPCFact> Freshest(string npcName, int max, System.Predicate<NPCFact> skip = null)
    {
        var list = new List<NPCFact>(Of(npcName));
        if (skip != null) list.RemoveAll(skip);
        list.Sort((a, b) => b.gameMinute.CompareTo(a.gameMinute));
        if (list.Count > max) list.RemoveRange(max, list.Count - max);
        return list;
    }

    /// <summary>Replaces the facts of <paramref name="npcName"/> (load).</summary>
    public static void Set(string npcName, List<NPCFact> list)
    {
        if (string.IsNullOrEmpty(npcName)) return;
        facts[npcName] = list != null ? new List<NPCFact>(list) : new List<NPCFact>();
    }

    static void Prune(List<NPCFact> list, float now)
    {
        list.RemoveAll(f => f == null || f.hops > MaxHops || now - f.gameMinute > MaxAgeMinutes);
    }

    static int OldestIndex(List<NPCFact> list)
    {
        int oldest = 0;
        for (int i = 1; i < list.Count; i++)
            if (list[i].gameMinute < list[oldest].gameMinute) oldest = i;
        return oldest;
    }
}
