using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Two NPCs who start a chat swap news (Lot 3b of the NPC plan, no LLM): each tells the other
/// 1 or 2 facts it does not know yet (freshest, closest to the source first), one hop further.
/// News so travels from hamlet to hamlet with the villagers.
///
/// Seam for a later spoken exchange (an LLM line or two near the player): <see cref="Exchanged"/>
/// gives both NPCs and what each told the other; a listener may voice it. Nothing here calls an AI.
/// </summary>
public static class NPCFactExchange
{
    public const int MaxToldPerChat = 2;

    /// <summary>(a, b, what a told b, what b told a). Raised after each exchange, even an empty one.</summary>
    public static event Action<NPCRoutine, NPCRoutine, IReadOnlyList<NPCFact>, IReadOnlyList<NPCFact>> Exchanged;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Exchanged = null; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Subscribe()
    {
        NPCRoutine.Happened -= OnHappened;
        NPCRoutine.Happened += OnHappened;
    }

    static void OnHappened(NPCRoutine routine, RoutineHappening h)
    {
        if (h.kind == RoutineHappeningKind.ChatStarted) Exchange(routine, h.other);
    }

    /// <summary>Swaps news between <paramref name="a"/> and <paramref name="b"/> (both ways at once).</summary>
    public static void Exchange(NPCRoutine a, NPCRoutine b)
    {
        if (a == null || b == null || a == b) return;
        string an = a.NpcName, bn = b.NpcName;
        // Pick both sides before learning, so a fact does not bounce straight back.
        List<NPCFact> aTells = PickNews(an, bn, UnityEngine.Random.Range(1, MaxToldPerChat + 1));
        List<NPCFact> bTells = PickNews(bn, an, UnityEngine.Random.Range(1, MaxToldPerChat + 1));
        var told = new List<NPCFact>();
        foreach (NPCFact f in aTells) { NPCFact copy = f.ToldBy(an); if (NPCFactBook.Learn(bn, copy)) told.Add(copy); }
        var heard = new List<NPCFact>();
        foreach (NPCFact f in bTells) { NPCFact copy = f.ToldBy(bn); if (NPCFactBook.Learn(an, copy)) heard.Add(copy); }

        if ((told.Count > 0 || heard.Count > 0) && GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[Facts] {an} -> {bn} : {told.Count} nouvelle(s), {bn} -> {an} : {heard.Count}");
        Exchanged?.Invoke(a, b, told, heard);
    }

    /// <summary>Up to <paramref name="max"/> facts <paramref name="teller"/> can pass on that <paramref name="listener"/> would learn.</summary>
    static List<NPCFact> PickNews(string teller, string listener, int max)
    {
        var candidates = new List<NPCFact>();
        List<NPCFact> known = NPCFactBook.Of(listener);
        foreach (NPCFact f in NPCFactBook.Of(teller))
        {
            if (f.hops >= NPCFactBook.MaxHops) continue; // would arrive past the limit
            NPCFact theirs = known.Find(k => k.SameNewsAs(f));
            if (theirs != null && theirs.gameMinute >= f.gameMinute - 1f && theirs.hops <= f.hops + 1) continue;
            candidates.Add(f);
        }
        candidates.Sort((x, y) => x.hops != y.hops ? x.hops.CompareTo(y.hops) : y.gameMinute.CompareTo(x.gameMinute));
        if (candidates.Count > max) candidates.RemoveRange(max, candidates.Count - max);
        return candidates;
    }
}
