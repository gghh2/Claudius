using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// No NPC spends the night stranded (BUG-20261214-195912: three villagers standing on the shore of
/// the reed pond at 03:30, « le chemin était bloqué »). When the way home fails at night:
///   1. one more try by another route (from a dry point further aside, along the paths);
///   2. still blocked and the player cannot see it (further than <see cref="StrandSeenDistance"/>
///      and off screen, or very far): it is put home directly, as if it had walked;
///   3. otherwise it sits down where it is and waits; as soon as the player no longer sees it,
///      step 2 happens.
/// Every case is counted (<see cref="NightStrandStats"/>, console « bloques »): data for the NavMesh work.
/// </summary>
public partial class NPCRoutine
{
    const float StrandSeenDistance = 40f;
    const float StrandFarDistance = 150f;
    const float StrandAsideRadius = 15f;
    const float StrandCheckInterval = 4f;

    bool strandRetryUsed;
    bool strandedWaiting;
    Vector3 strandTarget;
    QuestZone strandZone;
    float nextStrandCheck;

    /// <summary>
    /// The trip home failed (<see cref="StartTravel"/> found no way, or <see cref="RetryTravel"/> gave up).
    /// True when handled (on the way again, or home already); false: give up as usual (sits and waits).
    /// </summary>
    bool RescueStrandedHome(Errand errand, Vector3 target, QuestZone zone, float pace, State state)
    {
        if (errand != Errand.Home || !IsNight()) return false;
        NightStrandStats.Note(this, NightStrandStats.Outcome.Failed);

        if (!strandRetryUsed)
        {
            strandRetryUsed = true;
            List<Vector3> route = AlternativeRouteHome(target);
            if (route != null)
            {
                NightStrandStats.Note(this, NightStrandStats.Outcome.Rerouted);
                LeaveChat();
                SetAttention(null, false);
                travelErrand = Errand.Home;
                travelTarget = target;
                travelZone = zone;
                travelPace = pace;
                travelFailures = 0;
                Current = state;
                movement.GoAlong(route, pace);
                return true;
            }
        }

        if (!SeenByPlayer())
        {
            SendHome(target, zone, state);
            return true;
        }

        NightStrandStats.Note(this, NightStrandStats.Outcome.Waiting);
        strandedWaiting = true;
        strandTarget = target;
        strandZone = zone;
        nextStrandCheck = Time.time + StrandCheckInterval;
        return false;
    }

    /// <summary>From a dry point further aside, along the paths; else the straight way if dry.</summary>
    List<Vector3> AlternativeRouteHome(Vector3 target)
    {
        Vector3 aside = NPCTravel.DryPointNear(transform.position, StrandAsideRadius);
        List<Vector3> route = NPCTravel.Plan(aside, target, true);
        if (route != null)
        {
            route.Insert(0, aside);
            return route;
        }
        return NPCTravel.Plan(transform.position, target);
    }

    /// <summary>Puts the NPC at <paramref name="target"/> and lets it arrive there (shelter, vigil seat or rest spot).</summary>
    void SendHome(Vector3 target, QuestZone zone, State state)
    {
        NightStrandStats.Note(this, NightStrandStats.Outcome.SentHome);
        strandedWaiting = false;
        SetPose(BodyPose.Stand);
        movement.ClearDestination();
        TeleportTo(target);
        travelErrand = Errand.Home;
        travelTarget = target;
        travelZone = zone;
        travelFailures = 0;
        Current = state == State.GoHome || state == State.Travel ? state : State.GoHome;
        Arrive();
    }

    /// <summary>Gave up on the way home at night (step 3): sits down where it stands.</summary>
    void SitStranded()
    {
        if (!strandedWaiting || Current != State.Rest) return;
        SetPose(BodyPose.SitGround);
    }

    /// <summary>In the night rest: a stranded NPC the player no longer sees is put home.</summary>
    bool UpdateStranded()
    {
        if (!strandedWaiting) return false;
        if (Time.time < nextStrandCheck) return true;
        nextStrandCheck = Time.time + StrandCheckInterval;
        if (SeenByPlayer()) return true;
        SendHome(strandTarget, strandZone, State.GoHome);
        return true;
    }

    void ClearStrand()
    {
        strandRetryUsed = false;
        strandedWaiting = false;
    }

    /// <summary>Close to the player, or on screen not too far away (night: very far counts as unseen).</summary>
    bool SeenByPlayer()
    {
        if (player == null) return false;
        float d = WorldRouteGraph.FlatDistance(player.position, transform.position);
        if (d <= StrandSeenDistance) return true;
        if (d > StrandFarDistance) return false;
        Camera cam = Camera.main;
        if (cam == null) return false;
        Vector3 v = cam.WorldToViewportPoint(transform.position + Vector3.up);
        return v.z > 0f && v.x > -0.1f && v.x < 1.1f && v.y > -0.1f && v.y < 1.1f;
    }
}

/// <summary>Counts of the night trips home that failed, and what became of them (console « bloques »).</summary>
public static class NightStrandStats
{
    public enum Outcome { Failed, Rerouted, SentHome, Waiting }

    const int MaxRecent = 20;
    static readonly int[] counts = new int[4];
    static readonly List<string> recent = new List<string>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        System.Array.Clear(counts, 0, counts.Length);
        recent.Clear();
    }

    public static void Note(NPCRoutine npc, Outcome outcome)
    {
        counts[(int)outcome]++;
        Vector3 p = npc.transform.position;
        string line = $"{GameClockLabel()} {npc.name} : {Label(outcome)} en ({p.x:F0}, {p.z:F0})";
        recent.Add(line);
        if (recent.Count > MaxRecent) recent.RemoveAt(0);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log("[NPC] Nuit bloquee - " + line);
    }

    public static string Report()
    {
        var sb = new StringBuilder();
        sb.Append($"Retours de nuit bloqués : {counts[(int)Outcome.Failed]} (autre chemin : {counts[(int)Outcome.Rerouted]}, ");
        sb.Append($"remis chez soi hors de vue : {counts[(int)Outcome.SentHome]}, assis à attendre : {counts[(int)Outcome.Waiting]})");
        foreach (string line in recent) sb.Append('\n').Append("  ").Append(line);
        return sb.ToString();
    }

    static string Label(Outcome o)
    {
        switch (o)
        {
            case Outcome.Failed: return "chemin bloqué";
            case Outcome.Rerouted: return "repart par un autre chemin";
            case Outcome.SentHome: return "remis chez soi";
            default: return "s'assoit et attend";
        }
    }

    static string GameClockLabel()
    {
        if (GameClock.Instance == null) return "--h--";
        float h = GameClock.Instance.HourOfDay;
        return $"{(int)h:00}h{(int)((h - (int)h) * 60f):00}";
    }
}
