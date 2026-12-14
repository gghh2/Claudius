using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The herb sink of the hamlets (Lot 4c): a healer (guérisseur) gathers herbs in the morning
/// (<see cref="ChoreYield.MorningChoreEndHour"/>) and turns them into remedies at its workplace in the
/// afternoon, <see cref="HerbsPerHour"/> taken from its home hamlet's stores (source « remèdes »).
///   - live: <see cref="Tick"/> from <see cref="HamletStoresKeeper"/>, while the healer is on its work
///     errand in the afternoon;
///   - time skip: <see cref="CatchUp"/> with the same rate over the afternoon part of its work window;
///   - day log: « a préparé des remèdes (…) », or « a manqué d'herbes pour ses remèdes » when the store is empty
///     (no consumption then).
/// Seam for a later feature (BACKLOG « le guérisseur soigne le joueur contre des herbes »):
/// <see cref="TryTakeHerbsForCare"/> takes herbs from the healer's hamlet for one act of care.
/// </summary>
public static class HealerRemedies
{
    public const float HerbsPerHour = 0.4f;
    public const string Source = "remèdes";
    const string LogKey = "remedies";
    const string ShortLogKey = "remedies:short";

    /// <summary>Herbs owed per healer (fractions), taken by whole units.</summary>
    static readonly Dictionary<string, float> debt = new Dictionary<string, float>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { debt.Clear(); }

    /// <summary>A healer: prepares remedies in the afternoon.</summary>
    public static bool IsHealer(NPCRoutine r)
    {
        NPC npc = r != null ? r.GetComponent<NPC>() : null;
        return npc != null && NPCWorkplaces.IsHealer(npc.npcRole);
    }

    /// <summary>Live: every healer at work in the afternoon uses <paramref name="dtHours"/> × <see cref="HerbsPerHour"/>.</summary>
    public static void Tick(float dtHours)
    {
        if (dtHours <= 0f || GameClock.Instance == null) return;
        float h = GameClock.Instance.HourOfDay;
        if (h < ChoreYield.MorningChoreEndHour) return;
        foreach (NPCRoutine r in NPCRoutine.Active)
        {
            if (r == null || r.CurrentErrand != NPCRoutine.Errand.Work || h >= r.WorkEndHour || !IsHealer(r)) continue;
            Use(r, HamletStores.Get(r.HamletZoneId), dtHours);
        }
    }

    /// <summary>Time skip: <paramref name="afternoonHours"/> of remedies at the same rate.</summary>
    public static void CatchUp(NPCRoutine r, HamletStores store, float afternoonHours)
    {
        if (afternoonHours > 0f && IsHealer(r)) Use(r, store, afternoonHours);
    }

    static void Use(NPCRoutine r, HamletStores store, float hours)
    {
        if (store == null) return;
        string who = NameOf(r);
        debt.TryGetValue(who, out float owed);
        owed += HerbsPerHour * hours;
        int units = Mathf.FloorToInt(owed);
        if (units > 0)
        {
            if (store.TryTake(HamletResource.Herbs, units, Source))
            {
                owed -= units;
                LogRemedies(who, units / HerbsPerHour, units);
            }
            else
            {
                owed = 0f;   // nothing to work with: no debt carried
                Log(who, ShortLogKey, "a manqué d'herbes pour ses remèdes");
            }
        }
        debt[who] = owed;
    }

    /// <summary>
    /// Seam (not used yet): the healer spends <paramref name="herbs"/> of its hamlet's herbs on one act
    /// of care, e.g. treating the wounded player for a fee. False (nothing taken) if the store lacks them.
    /// </summary>
    public static bool TryTakeHerbsForCare(NPCRoutine healer, int herbs, string source)
    {
        HamletStores store = healer != null ? HamletStores.Get(healer.HamletZoneId) : null;
        return store != null && store.TryTake(HamletResource.Herbs, herbs, source);
    }

    // ───────────────────────── Day log ─────────────────────────

    static void LogRemedies(string who, float hours, int herbs)
    {
        NPCDayLog log = NPCDayLogs.For(who);
        if (log == null) return;
        NPCDayLogEntry e = log.Find(LogKey);
        bool today = e != null && NPCDayLog.DayOf(NPCDayLogs.Now) == log.day;
        float totalHours = (today ? e.hours : 0f) + hours;
        int totalHerbs = Mathf.FloorToInt(totalHours * HerbsPerHour + 0.01f);
        float rounded = Mathf.Max(0.5f, Mathf.Round(totalHours * 2f) / 2f);
        e = log.Add(NPCDayLogs.Now, LogKey,
            $"a préparé des remèdes (environ {rounded:0.#} h, {totalHerbs} {(totalHerbs > 1 ? "bottes" : "botte")} d'herbes)", false);
        e.hours = totalHours;
    }

    static void Log(string who, string key, string text)
    {
        NPCDayLog log = NPCDayLogs.For(who);
        if (log != null) log.Add(NPCDayLogs.Now, key, text, false);
    }

    static string NameOf(NPCRoutine r)
    {
        NPC npc = r.GetComponent<NPC>();
        return npc != null && !string.IsNullOrEmpty(npc.npcName) ? npc.npcName : r.name;
    }
}
