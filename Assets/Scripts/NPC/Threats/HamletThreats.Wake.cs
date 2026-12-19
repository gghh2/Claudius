using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A raid wakes the sleeping player (F7 « un raid doit réveiller les PNJ et le joueur »). At the start of a time
/// skip (<see cref="ITimeSkipWaker"/>), the nights it covers are drawn ahead with the usual rules (same chances,
/// respite carried from one night to the next): the first night whose try falls on a hamlet within
/// <see cref="WakeRadius"/> of a sleeper stops the skip <see cref="WakeLeadMinutes"/> before its raid minute. That
/// night is then played live when the clock gets there (even from 80 to 150 m, where an awake player's raid would
/// be simulated), and the nights before it are resolved as drawn, so the skip never tells another story than the
/// one that stopped it. The draws live only until the skip's catch-up (and the woken night until it is played).
/// </summary>
public static partial class HamletThreats
{
    /// <summary>A raid on a hamlet this close to a sleeper (m) wakes him; it is then played live.</summary>
    public const float WakeRadius = 150f;
    /// <summary>The sleeper wakes this many game minutes before the raid minute: the beasts reach the edge as he stands up.</summary>
    public const float WakeLeadMinutes = 1f;
    /// <summary>Nights drawn ahead at most (a skip is 25 h at most: two nights).</summary>
    const int MaxNightsAhead = 3;

    struct DrawnNight
    {
        public string zoneId;
        public NightOutcome outcome;
    }

    static readonly Dictionary<int, DrawnNight> drawnNights = new Dictionary<int, DrawnNight>();
    static bool hasWakeNight;
    static int wakeNight;
    static DrawnNight wakeDraw;
    /// <summary>Console « menace cible »: the next night's try falls on this hamlet (null: the usual draw).</summary>
    static string forcedZone;

    sealed class RaidWaker : ITimeSkipWaker
    {
        public bool FindWake(float fromMinutes, float toMinutes, IReadOnlyList<Vector3> sleepers, TimeSkipKind kind,
                             out float wakeMinute, out string reason) =>
            HamletThreats.FindWake(fromMinutes, toMinutes, sleepers, out wakeMinute, out reason);
    }

    static readonly RaidWaker waker = new RaidWaker();

    // After TimeSkipWakers cleared its list (SubsystemRegistration).
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void RegisterWaker() { TimeSkipWakers.Register(waker); }

    /// <summary>Forgets every night drawn ahead (new skip).</summary>
    static void ClearDrawnNights()
    {
        drawnNights.Clear();
        hasWakeNight = false;
    }

    /// <summary>New world or load: no night drawn ahead, no forced target.</summary>
    static void ResetWakeDraws()
    {
        ClearDrawnNights();
        forcedZone = null;
    }

    /// <summary>
    /// Console « menace cible &lt;hameau&gt; »: the next nightly try (live, or drawn at the start of a skip) falls on
    /// <paramref name="hamlet"/>, the guard as usual. To test the wake of the villagers and of the sleeping player.
    /// </summary>
    public static string ForceNextNight(NPCHamlet hamlet)
    {
        string key = HamletStores.KeyOf(hamlet);
        if (HamletStores.Get(key) == null) return "Ce hameau n'a pas de réserves";
        forcedZone = key;
        ClearDrawnNights();
        return $"La nuit prochaine, à {HourText()}, les prédateurs essaieront {HamletLabel.Of(key)}";
    }

    /// <summary>Tonight's draw: the forced target of the console if any (consumed), else the usual rules.</summary>
    static NightOutcome DrawNight(List<ThreatSite> sites, int night)
    {
        if (forcedZone != null)
        {
            string key = forcedZone;
            forcedZone = null;
            for (int i = 0; i < sites.Count; i++)
                if (sites[i].zoneId == key) return HamletThreatRules.ResolveTry(sites[i], i, rng);
        }
        return HamletThreatRules.ResolveNight(sites, night, rng);
    }

    /// <summary>
    /// Draws the nights of the skip ahead; the first raid on a hamlet near a sleeper stops it (see the class).
    /// </summary>
    static bool FindWake(float from, float to, IReadOnlyList<Vector3> sleepers, out float wakeMinute, out string reason)
    {
        ClearDrawnNights();
        wakeMinute = to;
        reason = null;
        if (!Enabled || HamletThreatsRunner.Instance == null || sleepers == null || sleepers.Count == 0) return false;
        int first = (lastNight == NoNight ? NightIndex(from) : lastNight) + 1;
        int last = Mathf.Min(NightIndex(to), first + MaxNightsAhead - 1);
        if (last < first) return false;

        var respite = new Dictionary<string, int>(respiteUntil);
        for (int night = first; night <= last; night++)
        {
            List<ThreatSite> sites = BuildSites(night, false, out List<NPCHamlet> hamlets);
            if (sites.Count == 0) return false;
            for (int i = 0; i < sites.Count; i++)
            {
                ThreatSite s = sites[i];
                s.respiteUntilNight = respite.TryGetValue(s.zoneId, out int until) ? until : int.MinValue;
                sites[i] = s;
            }
            NightOutcome o = DrawNight(sites, night);
            var drawn = new DrawnNight { zoneId = o.attempted ? sites[o.site].zoneId : null, outcome = o };
            if (o.attempted && NearestSleeper(sleepers, Center(hamlets[o.site])) <= WakeRadius)
            {
                hasWakeNight = true;
                wakeNight = night;
                wakeDraw = drawn;
                wakeMinute = Mathf.Max(from, RaidMinute(night) - WakeLeadMinutes);
                reason = $"des bêtes rôdent autour de {HamletLabel.Of(drawn.zoneId)} !";
                Log($"saut de temps : la nuit J{night + 1} tombe sur {HamletLabel.Of(drawn.zoneId)}, près du dormeur : réveil à {RaidMinute(night) - WakeLeadMinutes:F0}");
                return true;
            }
            drawnNights[night] = drawn;
            if (o.attempted) respite[drawn.zoneId] = HamletThreatRules.RespiteUntil(o, night);
        }
        return false;
    }

    static float NearestSleeper(IReadOnlyList<Vector3> sleepers, Vector3 c)
    {
        float best = float.MaxValue;
        for (int i = 0; i < sleepers.Count; i++) best = Mathf.Min(best, Flat(sleepers[i] - c));
        return best;
    }

    /// <summary>
    /// The outcome drawn ahead for <paramref name="night"/>, if any, fitted to the stores as they are now (never
    /// below the floor). <paramref name="forceLive"/>: the night that woke the player, he is still within
    /// <see cref="WakeRadius"/>: played live. False: draw it now as usual.
    /// </summary>
    static bool TakeDrawnNight(int night, bool live, List<ThreatSite> sites, out NightOutcome o, out bool forceLive)
    {
        o = default;
        forceLive = false;
        DrawnNight d;
        if (hasWakeNight && night >= wakeNight)
        {
            hasWakeNight = false;   // used now, or stale
            if (night != wakeNight) return false;
            d = wakeDraw;
            if (live && d.zoneId != null)
            {
                Vector3? p = PlayerPosition();
                NPCHamlet h = HamletHunts.HamletOf(d.zoneId);
                forceLive = p.HasValue && h != null && Flat(p.Value - Center(h)) <= WakeRadius;
            }
        }
        else if (drawnNights.TryGetValue(night, out d)) drawnNights.Remove(night);
        else if (forcedZone != null)
        {
            o = DrawNight(sites, night);
            return true;
        }
        else return false;

        o = d.outcome;
        if (!o.attempted) return true;
        int index = -1;
        for (int i = 0; i < sites.Count; i++) if (sites[i].zoneId == d.zoneId) { index = i; break; }
        if (index < 0) { o = default; forceLive = false; return false; }
        ThreatSite s = sites[index];
        o.site = index;
        if (o.success)
        {
            o.food = HamletThreatRules.Theft(o.food, s.food, s.foodFloor, HamletThreatConfig.MaxFoodShare);
            o.hides = HamletThreatRules.Theft(o.hides, s.hides, s.hidesFloor, HamletThreatConfig.MaxHidesShare);
        }
        return true;
    }
}
