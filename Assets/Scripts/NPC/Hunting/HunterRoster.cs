using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Who hunts in each hamlet (Lot 5). No role is rewritten (the AI's role and the saves stay as
/// they are): a hunter is
///   - an NPC whose role names the trade (« Chasseuse », « Pisteur », <see cref="NPCWorkplaces.IsHunterRole"/>),
///     always;
///   - then, up to the hamlet's <see cref="HamletCapacity.HunterSlots"/> (at least
///     <see cref="NPCHuntConfig.BigHamletMinHunters"/> in a hamlet of <see cref="NPCHuntConfig.BigHamletResidents"/>
///     residents), its residents without a trade, then the others; never a market trader (its shop
///     would be closed), never a travelling merchant.
/// The order is stable (by name), so the same villagers hunt from day to day and nothing needs saving.
/// Rebuilt once per game day.
/// </summary>
public static class HunterRoster
{
    static readonly Dictionary<string, List<NPCRoutine>> byHamlet = new Dictionary<string, List<NPCRoutine>>();
    static readonly Dictionary<string, int> builtDay = new Dictionary<string, int>();
    static readonly List<NPCRoutine> none = new List<NPCRoutine>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        byHamlet.Clear();
        builtDay.Clear();
    }

    /// <summary>Hunters of the hamlet <paramref name="zoneId"/> today (empty if none).</summary>
    public static List<NPCRoutine> Of(string zoneId)
    {
        if (string.IsNullOrEmpty(zoneId)) return none;
        int day = GameClock.Instance != null ? GameClock.Instance.Day : 0;
        if (builtDay.TryGetValue(zoneId, out int d) && d == day && byHamlet.TryGetValue(zoneId, out List<NPCRoutine> cached))
        {
            cached.RemoveAll(r => r == null);
            return cached;
        }
        List<NPCRoutine> list = Build(zoneId);
        byHamlet[zoneId] = list;
        if (EcosystemReady && HamletLabel.Residents(zoneId).Count > 0) builtDay[zoneId] = day;   // kept once residents and fauna are up
        return list;
    }

    /// <summary>Forgets today's rosters (console, load).</summary>
    public static void Invalidate() => builtDay.Clear();

    public static bool IsHunter(NPCRoutine routine)
    {
        return routine != null && routine.IsReady && Of(routine.HamletZoneId).Contains(routine);
    }

    /// <summary>Hunter by trade or by its hamlet's roster (FaunaKnowledge: hunters know farther).</summary>
    public static bool IsHunter(GameObject npcObject)
    {
        if (npcObject == null) return false;
        NPC npc = npcObject.GetComponent<NPC>();
        if (npc != null && NPCWorkplaces.IsHunterRole(npc.npcRole)) return true;
        return IsHunter(npcObject.GetComponent<NPCRoutine>());
    }

    static bool EcosystemReady => EcosystemManager.Instance != null && EcosystemManager.Instance.Initialized;

    static List<NPCRoutine> Build(string zoneId)
    {
        var candidates = new List<NPCRoutine>();
        foreach (NPCRoutine r in HamletLabel.Residents(zoneId))
            if (Rank(r) >= 0) candidates.Add(r);
        candidates.Sort((a, b) =>
        {
            int byRank = Rank(a).CompareTo(Rank(b));
            return byRank != 0 ? byRank : StableHash(a.NpcName).CompareTo(StableHash(b.NpcName));
        });

        int byTrade = 0;
        foreach (NPCRoutine r in candidates) if (Rank(r) == 0) byTrade++;
        int slots = HamletCapacity.HunterSlots(HamletHunts.HamletOf(zoneId));
        if (HamletLabel.Residents(zoneId).Count >= NPCHuntConfig.BigHamletResidents) slots = Mathf.Max(slots, NPCHuntConfig.BigHamletMinHunters);
        int count = Mathf.Min(candidates.Count, Mathf.Max(slots, byTrade));
        return candidates.GetRange(0, count);
    }

    /// <summary>0 hunter by trade, 1 no trade, 2 another trade; -1 never (merchant, market trader).</summary>
    static int Rank(NPCRoutine r)
    {
        if (r == null || !r.RunsErrands) return -1;
        NPC npc = r.GetComponent<NPC>();
        string role = npc != null ? npc.npcRole : null;
        if (NPCWorkplaces.IsHunterRole(role)) return 0;
        if (NPCWorkplaces.TryGetWorkType(role, out QuestZoneType type) && type == QuestZoneType.Market) return -1;
        return r.DrawsUntypedChores ? 1 : 2;
    }

    static uint StableHash(string s)
    {
        uint hash = 2166136261;
        if (s != null) foreach (char c in s) hash = (hash ^ c) * 16777619;
        return hash;
    }
}
