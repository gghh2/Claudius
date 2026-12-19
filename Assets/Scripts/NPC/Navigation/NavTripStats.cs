using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>How a walk of <see cref="NPCMovement"/> ended.</summary>
public enum NavTripOutcome { Arrived, Blocked, Interrupted, Discarded }

/// <summary>
/// Before / after measures of the NavMesh pilot (console « navmesh stats »): every walk of an NPC
/// (<see cref="NPCMovement.GoTo"/> / <see cref="NPCMovement.GoAlong"/>) counted by planning system
/// (NavMesh, mixed, old way), with its outcome and duration. « Zone pilote » rows count the walks whose two
/// ends lie in a pilot volume, whether the pilot is on or not: the same walks, old way (pilot off) against
/// NavMesh (pilot on). A walk cut by a dialogue, a flight or a new order is « interrompu » (not in the success
/// rate); one caught by a time-lapse is not counted at all.
/// </summary>
public static class NavTripStats
{
    public const float LongTrip = 20f;   // straight distance from which a walk counts as long

    class Row
    {
        public int started, arrived, blocked, interrupted;
        public float arrivedSeconds, arrivedMeters;

        public void Add(NavTripOutcome outcome, float seconds, float meters)
        {
            started++;
            switch (outcome)
            {
                case NavTripOutcome.Arrived: arrived++; arrivedSeconds += seconds; arrivedMeters += meters; break;
                case NavTripOutcome.Blocked: blocked++; break;
                default: interrupted++; break;
            }
        }
    }

    static readonly Dictionary<string, Row> rows = new Dictionary<string, Row>();
    static int replans, refused, pathQueries;
    static double pathMilliseconds;
    static float since;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { rows.Clear(); replans = refused = pathQueries = 0; pathMilliseconds = 0; since = 0f; }

    public static void Reset()
    {
        ResetStatics();
        since = Time.time;
    }

    /// <summary>Records one finished walk (a discarded one is dropped).</summary>
    public static void Record(NavTripSystem system, bool inPilotVolume, NavTripOutcome outcome, float seconds, float meters)
    {
        if (outcome == NavTripOutcome.Discarded) return;
        bool isLong = meters >= LongTrip;
        string sys = Label(system);
        Get(sys + "|tous").Add(outcome, seconds, meters);
        if (isLong) Get(sys + "|longs").Add(outcome, seconds, meters);
        if (inPilotVolume)
        {
            Get("zone|" + sys).Add(outcome, seconds, meters);
            if (isLong) Get("zonelong|" + sys).Add(outcome, seconds, meters);
        }
    }

    public static void CountReplan() => replans++;
    public static void CountRefused() => refused++;
    public static void CountPathQuery(double milliseconds) { pathQueries++; pathMilliseconds += milliseconds; }

    static Row Get(string key)
    {
        if (!rows.TryGetValue(key, out Row r)) rows[key] = r = new Row();
        return r;
    }

    static string Label(NavTripSystem s) => s == NavTripSystem.NavMesh ? "NavMesh" : s == NavTripSystem.Mixed ? "Mixte" : "Ancien";

    public static string Report()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Trajets PNJ depuis {(Time.time - since) / 60f:F1} min de jeu (longs : ≥ {LongTrip:F0} m à vol d'oiseau).");
        sb.AppendLine("Système : départs | arrivés | bloqués | interrompus | réussite (arrivés / arrivés+bloqués) | durée moy. arrivés | vitesse utile");
        foreach (string sys in new[] { "NavMesh", "Mixte", "Ancien" })
        {
            Line(sb, sys, "tous", sys + "|tous");
            Line(sb, sys, "longs", sys + "|longs");
        }
        sb.AppendLine("Zone pilote (deux bouts dans le volume cuit, pilote actif ou non) :");
        foreach (string sys in new[] { "NavMesh", "Mixte", "Ancien" })
        {
            Line(sb, "  " + sys, "tous", "zone|" + sys);
            Line(sb, "  " + sys, "longs", "zonelong|" + sys);
        }
        double avg = pathQueries > 0 ? pathMilliseconds / pathQueries : 0;
        sb.Append($"Chemins NavMesh : {pathQueries} calculs ({pathMilliseconds:F1} ms, {avg:F2} ms en moyenne), " +
                  $"{refused} refusés (chemin incomplet : repli ancien), {replans} recalculs après blocage.");
        return sb.ToString();
    }

    static void Line(StringBuilder sb, string system, string kind, string key)
    {
        if (!rows.TryGetValue(key, out Row r) || r.started == 0) return;
        int decided = r.arrived + r.blocked;
        string rate = decided > 0 ? $"{100f * r.arrived / decided:F0} %" : "-";
        string time = r.arrived > 0 ? $"{r.arrivedSeconds / r.arrived:F1} s" : "-";
        string speed = r.arrivedSeconds > 0f ? $"{r.arrivedMeters / r.arrivedSeconds:F2} m/s" : "-";
        sb.AppendLine($"{system} ({kind}) : {r.started} | {r.arrived} | {r.blocked} | {r.interrupted} | {rate} | {time} | {speed}");
    }
}
