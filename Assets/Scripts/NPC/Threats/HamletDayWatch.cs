using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The day watch of the hamlets (user decision of 2026-12-17, « guet de jour aux tours des hameaux »): in a hamlet with a
/// watchtower (a tall ladder near its fire, <see cref="HamletNightWatch.TowerReachMeters"/>), a guard of the hamlet, or
/// failing that a fit hunter, climbs it in turn to keep watch: one or two sessions a day, each 1 to 2 game hours, spread
/// over the working day (<see cref="NPCRoutine"/> DayWatch.cs, with the climb of the lookout, NPCRoutine.Lookout.cs).
///   - the sessions of a day are drawn from the hamlet and the day (same plan on every query, nothing saved);
///   - who: the guards of the hamlet, failing that (none able) its hunters, each list in a stable order (by name), the
///     start index turning from session to session (« à tour de rôle »); a member who cannot go now (hunting, away, hurt, quest-bound, in its morning rest after the night watch, too far
///     from the tower) is skipped for the next one; once up the tower, the session is its own until it ends;
///   - from the deck it sees as far as the night watcher up a tower (<see cref="HamletNightWatch.TowerSightMeters"/>) and
///     calls out a beast coming near (<see cref="HamletNightWatch.Tick"/>);
///   - no tower, or a hamlet whose own lookout (guetteur, sentinelle, vigie: the guard post) keeps the tower: no day watch.
/// </summary>
public static class HamletDayWatch
{
    /// <summary>Length of a session (game minutes).</summary>
    public const float SessionMinMinutes = 60f, SessionMaxMinutes = 120f;
    /// <summary>Windows of the sessions (hours of day): one session anywhere in the day, two: a morning and an afternoon.</summary>
    const float SingleFrom = 9f, SingleTo = 15f;
    const float MorningFrom = 8.5f, MorningTo = 11.5f, AfternoonFrom = 13f, AfternoonTo = 15.5f;
    /// <summary>Chance of a second session in a day.</summary>
    const float TwoSessionsChance = 0.5f;
    /// <summary>A guard or hunter farther than this from the tower does not take the session (m).</summary>
    public const float MaxWalkMeters = 300f;
    /// <summary>Only the tall ladders (a watchtower), as NPCRoutine.Lookout.cs (LookoutMinLadderLength).</summary>
    const float MinLadderLength = 3.5f;
    const float CacheSeconds = 5f;

    struct Session { public float start, end; }   // hours of day

    class Plan
    {
        public int day;
        public float time;
        public Ladder tower;
        public readonly List<NPCRoutine> guards = new List<NPCRoutine>(), hunters = new List<NPCRoutine>();
        public bool Empty => guards.Count == 0 && hunters.Count == 0;
        public int sessionCount;
        public Session first, second;
    }

    struct Holder { public int session; public NPCRoutine who; }

    static readonly Dictionary<NPCHamlet, Plan> plans = new Dictionary<NPCHamlet, Plan>();
    static readonly Dictionary<NPCHamlet, Holder> holders = new Dictionary<NPCHamlet, Holder>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        plans.Clear();
        holders.Clear();
    }

    static float Now => GameClock.Instance != null ? GameClock.Instance.TotalMinutes : 0f;

    static int DayOf(float minute) => Mathf.FloorToInt(minute / 1440f);

    static float HourOf(float minute) => ((minute % 1440f) + 1440f) % 1440f / 60f;

    // ───────────────────────── Queries ─────────────────────────

    /// <summary>The hamlet's watchtower (a tall ladder near its fire), or null. Claims not checked.</summary>
    public static Ladder TowerOf(NPCHamlet hamlet)
    {
        Plan p = Get(hamlet, Now);
        return p != null ? p.tower : null;
    }

    /// <summary>
    /// Who keeps the day watch of <paramref name="hamlet"/> now, or null (no tower, no session now, nobody able).
    /// The first able guard in turn (failing that a hunter) holds the session; it keeps it while it is on the tower.
    /// </summary>
    public static NPCRoutine HolderNow(NPCHamlet hamlet)
    {
        if (hamlet == null || GameClock.Instance == null) return null;
        float now = Now;
        Plan p = Get(hamlet, now);
        if (p == null || p.tower == null || p.Empty || p.sessionCount == 0) return null;
        float hour = HourOf(now);
        int index = -1;
        if (hour >= p.first.start && hour < p.first.end) index = 0;
        else if (p.sessionCount > 1 && hour >= p.second.start && hour < p.second.end) index = 1;
        if (index < 0) return null;
        int session = p.day * 2 + index;

        if (holders.TryGetValue(hamlet, out Holder h) && h.session == session && h.who != null)
        {
            if (h.who.OnDayWatch) return h.who;                 // up there or on its way: its session
            if (Able(h.who, p.tower)) return h.who;
        }
        NPCRoutine r = FirstAble(p.guards, session, p.tower);   // a guard of the hamlet,
        if (r == null) r = FirstAble(p.hunters, session, p.tower);   // failing that a fit hunter
        if (r != null)
        {
            holders[hamlet] = new Holder { session = session, who = r };
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC) && (h.session != session || h.who != r))
                Debug.Log($"[NPC] guet de jour à {HamletLabel.Of(HamletStores.KeyOf(hamlet))} : {r.NpcName} " +
                          $"({(index == 0 ? p.first.start : p.second.start):F1} h - {(index == 0 ? p.first.end : p.second.end):F1} h)");
            return r;
        }
        holders.Remove(hamlet);
        return null;
    }

    /// <summary>In turn: from the session's index in <paramref name="list"/>, the first one able to go.</summary>
    static NPCRoutine FirstAble(List<NPCRoutine> list, int session, Ladder tower)
    {
        int n = list.Count;
        if (n == 0) return null;
        int start = Mathf.Abs(session) % n;
        for (int k = 0; k < n; k++)
        {
            NPCRoutine r = list[(start + k) % n];
            if (Able(r, tower)) return r;
        }
        return null;
    }

    /// <summary>The day watcher of the hamlet posted on its tower now (sees far), or null.</summary>
    public static NPCRoutine ActiveWatcher(NPCHamlet hamlet)
    {
        if (hamlet == null || !holders.TryGetValue(hamlet, out Holder h) || h.who == null) return null;
        return h.who.OnDayWatch && h.who.WatchesFromTower ? h.who : null;
    }

    // ───────────────────────── The plan of the day ─────────────────────────

    static Plan Get(NPCHamlet hamlet, float minute)
    {
        if (hamlet == null) return null;
        int day = DayOf(minute);
        if (plans.TryGetValue(hamlet, out Plan p) && p.day == day && Time.unscaledTime - p.time < CacheSeconds) return p;
        p = Build(hamlet, day);
        plans[hamlet] = p;
        return p;
    }

    static Plan Build(NPCHamlet hamlet, int day)
    {
        var p = new Plan { day = day, time = Time.unscaledTime };
        string key = HamletStores.KeyOf(hamlet);
        if (key == null) return p;
        p.tower = FindTower(hamlet);
        if (p.tower == null) return p;

        List<NPCRoutine> guards = p.guards, hunters = p.hunters;
        foreach (NPCRoutine r in HamletLabel.Residents(key))
        {
            if (r == null || !r.RunsErrands) continue;
            if (r.IsPostLookout) { p.tower = null; return p; }   // the guard post: its own lookout keeps the tower
            if (!HamletDefence.IsFighterRole(r)) continue;
            if (HamletDefence.IsGuard(r)) guards.Add(r);
            else hunters.Add(r);
        }
        guards.Sort((a, b) => Hash(a.NpcName).CompareTo(Hash(b.NpcName)));
        hunters.Sort((a, b) => Hash(a.NpcName).CompareTo(Hash(b.NpcName)));

        // Same draw for the same hamlet and day.
        var rng = new System.Random(unchecked((int)(Hash(key) ^ (uint)(day * 7919 + 17))));
        float Range(float a, float b) => a + (float)rng.NextDouble() * (b - a);
        float Length() => Range(SessionMinMinutes, SessionMaxMinutes) / 60f;
        if (rng.NextDouble() < TwoSessionsChance)
        {
            p.sessionCount = 2;
            p.first.start = Range(MorningFrom, MorningTo);
            p.first.end = p.first.start + Length();
            p.second.start = Mathf.Max(Range(AfternoonFrom, AfternoonTo), p.first.end + 0.5f);
            p.second.end = p.second.start + Length();
        }
        else
        {
            p.sessionCount = 1;
            p.first.start = Range(SingleFrom, SingleTo);
            p.first.end = p.first.start + Length();
        }
        return p;
    }

    /// <summary>The tall ladder whose foot lies nearest the hamlet fire, within <see cref="HamletNightWatch.TowerReachMeters"/>.</summary>
    static Ladder FindTower(NPCHamlet hamlet)
    {
        Vector3 centre = HamletThreats.Center(hamlet);
        Ladder best = null;
        float bestDistance = HamletNightWatch.TowerReachMeters;
        foreach (Ladder l in Ladder.All)
        {
            if (l == null || !l.isActiveAndEnabled || l.Length < MinLadderLength) continue;
            float d = WorldRouteGraph.FlatDistance(l.BottomWorld, centre);
            if (d < bestDistance) { bestDistance = d; best = l; }
        }
        return best;
    }

    /// <summary>Fit and free to take the session now, and not too far from the tower.</summary>
    static bool Able(NPCRoutine r, Ladder tower)
    {
        if (!HamletNightWatch.Fit(r) || !r.FreeForDayWatch) return false;
        return tower != null && WorldRouteGraph.FlatDistance(r.transform.position, tower.BottomWorld) <= MaxWalkMeters;
    }

    static uint Hash(string s)
    {
        uint h = 2166136261;
        if (s != null) foreach (char c in s) h = (h ^ c) * 16777619;
        return h;
    }
}
