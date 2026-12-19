using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The night watch of the hamlets (user decision of 2026-12-17, « un garde veille »): in each hamlet a fit guard or hunter
/// keeps watch at night, in two shifts with a relief at midnight:
///   - the first watch, from the evening vigil to midnight (it stays up at the fire when the others go to bed);
///   - the second watch, from midnight to the morning (it went to bed after the vigil, gets up at midnight), then sleeps
///     its morning rest until <see cref="MorningRestUntilHour"/> (<see cref="NPCRoutine"/> NightWatch.cs).
/// Who: the residents of the hamlet who fight a beast (<see cref="HamletDefence.IsFighterRole"/>: a guard by trade, a hunter
/// by trade or of the hamlet's roster), settlers, not hurt; the guards first (only them when there are two or more), then
/// the hunters by trade, then the roster's, in a stable order (by name). The shifts turn from night to night along that
/// list. A single one keeps the second watch (the raids come at <see cref="HamletThreatConfig.RaidHour"/>). Nobody fit:
/// no watch in that hamlet.
/// The watcher sees farther than a villager (<see cref="FireSightMeters"/>, <see cref="TowerSightMeters"/> up a
/// watchtower): it raises the alarm earlier (<see cref="HamletAlarm"/>, the live raid's shout), and a hamlet with a watch
/// counts it in its guard against the nightly raids (<see cref="HamletThreatConfig.VigilGuard"/>).
/// Nothing is saved: the list and the shifts are drawn again from the residents and the night.
/// </summary>
public static class HamletNightWatch
{
    /// <summary>The second watcher sleeps in the morning until this hour.</summary>
    public const float MorningRestUntilHour = 10.5f;
    /// <summary>Sight of a watcher at the fire, and up a watchtower (m).</summary>
    public const float FireSightMeters = 60f, TowerSightMeters = 95f;
    /// <summary>A beast this close to the hamlet centre and in sight of the watcher is called out (m).</summary>
    public const float ApproachMeters = 55f;
    /// <summary>A watchtower whose ladder foot lies this close to the hamlet fire is the hamlet's (m).</summary>
    public const float TowerReachMeters = 40f;
    /// <summary>Time-skip sleep model (NPCNeeds): first watch awake from 22 h to midnight, second from midnight to 6 h.</summary>
    const float SkipSleepFromHour = 22f, SkipSleepToHour = 6f;
    const float CacheSeconds = 5f;
    const float ScanSeconds = 1f;
    const float BeastCalloutCooldown = 60f;

    struct Roster { public int night; public float time; public NPCRoutine first, second; public int count; }

    static readonly Dictionary<string, Roster> rosters = new Dictionary<string, Roster>();
    static readonly Dictionary<CreatureBrain, float> calledOut = new Dictionary<CreatureBrain, float>();
    static readonly List<CreatureBrain> stale = new List<CreatureBrain>();
    static float nextScan;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        rosters.Clear();
        calledOut.Clear();
        nextScan = 0f;
    }

    static float Now => GameClock.Instance != null ? GameClock.Instance.TotalMinutes : 0f;

    /// <summary>Index of the night that <paramref name="minute"/> belongs to: from noon to the next noon.</summary>
    public static int NightOf(float minute) => Mathf.FloorToInt((minute - 720f) / 1440f);

    static float HourOf(float minute) => ((minute % 1440f) + 1440f) % 1440f / 60f;

    // ───────────────────────── Who ─────────────────────────

    /// <summary>The hamlet has someone fit to keep watch tonight (raid guard, HamletThreats).</summary>
    public static bool HasWatch(string zoneId) => Get(zoneId, Now).count > 0;

    /// <summary>
    /// The shift of <paramref name="r"/> in the night of <paramref name="minute"/>: 1 the first watch, 2 the second, 0 none.
    /// Not checked against the hour (see <see cref="ShiftAt"/>).
    /// </summary>
    public static int ShiftOf(NPCRoutine r, float minute)
    {
        if (r == null || !r.IsReady) return 0;
        Roster ro = Get(r.HamletZoneId, minute);
        if (ro.first == r) return 1;
        if (ro.second == r) return 2;
        return 0;
    }

    /// <summary>The shift <paramref name="r"/> keeps at <paramref name="minute"/>, by the hour: the first in the evening
    /// (noon to midnight, the routine itself waits for the dark), the second after midnight (until noon, idem).</summary>
    public static int ShiftAt(NPCRoutine r, float minute)
    {
        int shift = ShiftOf(r, minute);
        float hour = HourOf(minute);
        if (shift == 1 && hour >= 12f) return 1;
        if (shift == 2 && hour < 12f) return 2;
        return 0;
    }

    /// <summary>Kept the second watch of the night that ended this morning (<paramref name="minute"/> by day).</summary>
    public static bool OwesMorningRest(NPCRoutine r, float minute)
    {
        float hour = HourOf(minute);
        return hour < MorningRestUntilHour && ShiftOf(r, minute) == 2;
    }

    /// <summary>
    /// Time skip (NPCNeeds, hour by hour): asleep or not at <paramref name="minute"/> for a watcher; others keep
    /// <paramref name="asleep"/> (the skip's 22 h - 6 h model).
    /// </summary>
    public static bool SkipAsleep(NPCRoutine r, float minute, bool asleep)
    {
        if (r == null || !r.RunsErrands) return asleep;
        int shift = ShiftOf(r, minute);
        if (shift == 0) return asleep;
        float hour = HourOf(minute);
        if (shift == 1 && hour >= SkipSleepFromHour) return false;                   // up at the fire until midnight
        if (shift == 2 && hour < SkipSleepToHour) return false;                      // up from midnight to the morning
        if (shift == 2 && hour >= SkipSleepToHour && hour < MorningRestUntilHour) return true;   // its morning rest
        return asleep;
    }

    static Roster Get(string zoneId, float minute)
    {
        if (string.IsNullOrEmpty(zoneId)) return default;
        int night = NightOf(minute);
        if (rosters.TryGetValue(zoneId, out Roster ro) && ro.night == night && Time.unscaledTime - ro.time < CacheSeconds)
            return ro;
        ro = Build(zoneId, night);
        rosters[zoneId] = ro;
        return ro;
    }

    static Roster Build(string zoneId, int night)
    {
        var ro = new Roster { night = night, time = Time.unscaledTime };
        var guards = new List<NPCRoutine>();
        var hunters = new List<NPCRoutine>();
        foreach (NPCRoutine r in HamletLabel.Residents(zoneId))
        {
            if (!Fit(r)) continue;
            if (HamletDefence.IsGuard(r)) guards.Add(r);
            else hunters.Add(r);
        }
        Sort(guards, false);
        Sort(hunters, true);
        var pool = guards;
        if (guards.Count < 2) pool.AddRange(hunters);
        ro.count = pool.Count;
        if (pool.Count == 0) return ro;
        int n = Mathf.Abs(night);
        if (pool.Count == 1) { ro.second = pool[0]; return ro; }
        ro.first = pool[(2 * n) % pool.Count];
        ro.second = pool[(2 * n + 1) % pool.Count];
        return ro;
    }

    /// <summary>A settler who fights beasts (guard or hunter), not hurt.</summary>
    public static bool Fit(NPCRoutine r)
    {
        if (r == null || !r.isActiveAndEnabled || !r.RunsErrands) return false;
        if (!HamletDefence.IsFighterRole(r)) return false;
        if (NPCInjuries.IsInjured(r.NpcName)) return false;
        NPCNeeds needs = r.GetComponent<NPCNeeds>();
        return needs == null || !needs.IsWounded;
    }

    /// <summary>Stable order by name; hunters by trade before the roster's.</summary>
    static void Sort(List<NPCRoutine> list, bool tradeFirst)
    {
        list.Sort((a, b) =>
        {
            if (tradeFirst)
            {
                int ta = IsTradeHunter(a) ? 0 : 1, tb = IsTradeHunter(b) ? 0 : 1;
                if (ta != tb) return ta.CompareTo(tb);
            }
            return Hash(a.NpcName).CompareTo(Hash(b.NpcName));
        });
    }

    static bool IsTradeHunter(NPCRoutine r)
    {
        NPC npc = r.GetComponent<NPC>();
        return npc != null && NPCWorkplaces.IsHunterRole(npc.npcRole);
    }

    static uint Hash(string s)
    {
        uint h = 2166136261;
        if (s != null) foreach (char c in s) h = (h ^ c) * 16777619;
        return h;
    }

    // ───────────────────────── What the watcher sees ─────────────────────────

    /// <summary>The watcher of the hamlet awake at its post now (at the fire or up the tower), or null.</summary>
    public static NPCRoutine ActiveWatcher(string zoneId)
    {
        if (string.IsNullOrEmpty(zoneId)) return null;
        Roster ro = Get(zoneId, Now);
        if (ro.first != null && ro.first.OnNightWatch) return ro.first;
        if (ro.second != null && ro.second.OnNightWatch) return ro.second;
        return null;
    }

    /// <summary>How far <paramref name="watcher"/> sees from its post (farther up a tower).</summary>
    public static float SightOf(NPCRoutine watcher) => watcher != null && watcher.WatchesFromTower ? TowerSightMeters : FireSightMeters;

    /// <summary>The awake watcher of the hamlet sees <paramref name="at"/> (in its sight).</summary>
    public static bool TrySpot(string zoneId, Vector3 at, out NPCRoutine watcher)
    {
        watcher = ActiveWatcher(zoneId);
        if (watcher == null) return false;
        if (Flat(watcher.transform.position - at) <= SightOf(watcher)) return true;
        watcher = null;
        return false;
    }

    /// <summary>
    /// Once a second (<see cref="HamletAlarm.Tick"/>): an awake watcher who sees a predator come near its hamlet calls it out
    /// and raises the alarm before the beast gets in (the sleepers wake, the fighters come out, as for a beast in the hamlet).
    /// By day, the guard keeping the day watch up the tower (<see cref="HamletDayWatch"/>) does the same: its shout sends the
    /// hunters and guards near the beast and the others home (<see cref="HamletAlarm.RaiseByDay"/>), and wakes who sleeps.
    /// </summary>
    public static void Tick()
    {
        if (Time.time < nextScan) return;
        nextScan = Time.time + ScanSeconds;
        PruneCallouts();
        IReadOnlyList<CreatureBrain> beasts = CreatureBrain.Active;
        if (beasts == null || beasts.Count == 0) return;
        foreach (NPCHamlet h in NPCHamlet.All)
        {
            if (h == null) continue;
            string key = HamletStores.KeyOf(h);
            NPCRoutine watcher = ActiveWatcher(key);
            if (watcher == null) watcher = HamletDayWatch.ActiveWatcher(h);   // by day: the guard up the tower (HamletDayWatch)
            if (watcher == null) continue;
            Vector3 centre = HamletThreats.Center(h);
            float sight = SightOf(watcher);
            for (int i = 0; i < beasts.Count; i++)
            {
                CreatureBrain b = beasts[i];
                if (!IsThreat(b) || calledOut.ContainsKey(b)) continue;
                Vector3 p = b.transform.position;
                if (Flat(p - centre) > ApproachMeters || Flat(p - watcher.transform.position) > sight) continue;
                calledOut[b] = Time.time;
                CallOut(watcher, h, b);
            }
        }
    }

    static void CallOut(NPCRoutine watcher, NPCHamlet hamlet, CreatureBrain beast)
    {
        CreatureSpeciesId species = beast.Life.Species;
        string noun = HamletDefence.Noun(species);
        bool fightable = HamletDefence.Fightable(species);
        SpeechBubbles.Show(watcher.transform, $"Alerte ! {Capital(noun)} approche !" + (fightable ? "" : " Cachez-vous !"), 4f);
        bool byDay = !watcher.OnNightWatch;
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[Threat] {watcher.NpcName} ({(byDay ? "guet de jour" : "veilleur")}{(watcher.WatchesFromTower ? ", tour" : "")}) voit {noun} approcher de {HamletLabel.Of(HamletStores.KeyOf(hamlet))}");
        if (byDay) HamletAlarm.RaiseByDay(hamlet, watcher, beast);   // by day: the shout, the fighters come, the others hide
        HamletAlarm.Raise(hamlet, beast.transform.position, beast);   // at night, the sleepers wake: the watcher shouted
    }

    static bool IsThreat(CreatureBrain b)
    {
        if (b == null || !b.isActiveAndEnabled) return false;
        CreatureLife life = b.Life;
        return life != null && life.IsBound && !life.IsDead && life.Profile.IsPredator && !life.Profile.invulnerable;
    }

    static void PruneCallouts()
    {
        if (calledOut.Count == 0) return;
        stale.Clear();
        foreach (KeyValuePair<CreatureBrain, float> kv in calledOut)
            if (kv.Key == null || Time.time - kv.Value > BeastCalloutCooldown) stale.Add(kv.Key);
        foreach (CreatureBrain b in stale) calledOut.Remove(b);
    }

    static string Capital(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

    static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }
}
