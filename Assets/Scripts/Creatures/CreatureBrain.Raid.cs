using UnityEngine;

/// <summary>
/// Live raid on a hamlet's stores (SPEC_menace_hameaux §2.5, lot M3), driven by <see cref="LiveRaid"/>:
///   - Approach: the predator trots from the edge of the hamlet to its point (the stores, or the edge
///     of the firelight when the guard keeps it out);
///   - Search: it rummages in the stores (head down, or jaw snaps for the dinosaurs) while the raid
///     takes the food little by little, or it prowls at the edge, then it leaves;
///   - Scared: a shot, a torch: it runs away from the threat, then goes home.
/// No hunt while raiding (it came for the stores, not for a fight); after the raid, it does not hunt
/// for a while either, so a scared raptor does not turn on the player on its way home.
/// A blow is different: the struck predator leaves the raid and fights back, its pack with it, unless
/// it is badly hurt (then it runs like the others).
/// </summary>
public partial class CreatureBrain
{
    enum RaidPhase { Approach, Search, Scared }

    /// <summary>Seconds without hunting once the raid is over (on its way home).</summary>
    const float RaidHuntPause = 60f;
    /// <summary>Approach pace, between the Walk and the Run clip speeds (a wary trot).</summary>
    const float RaidApproachPace = 0.45f;
    const float RaidApproachTimeout = 120f;

    LiveRaid raid;
    RaidPhase raidPhase;
    Vector3 raidPoint;
    bool raidRummages;
    float raidSearchSeconds;
    float raidTimer;

    /// <summary>Taking part in a live raid (approaching, rummaging, prowling or running away).</summary>
    public bool IsRaiding => state == State.Raid;
    /// <summary>At the stores, taking food (the raid counts the rummagers to pace the theft).</summary>
    public bool IsRummaging => state == State.Raid && raidPhase == RaidPhase.Search && raidRummages;
    /// <summary>Running away from the hamlet (shot, torch, blow).</summary>
    public bool IsRaidScared => state == State.Raid && raidPhase == RaidPhase.Scared;

    /// <summary>
    /// Joins <paramref name="order"/>: goes to <paramref name="point"/>, then rummages there
    /// (<paramref name="rummage"/>) or only prowls, for <paramref name="searchSeconds"/>.
    /// </summary>
    public void BeginRaid(LiveRaid order, Vector3 point, bool rummage, float searchSeconds)
    {
        if (!isActiveAndEnabled || order == null || (life != null && life.IsDead)) return;
        StopMeal();
        prey = null;
        perception.Forget();
        raid = order;
        raidPoint = point;
        raidRummages = rummage;
        raidSearchSeconds = searchSeconds;
        raidPhase = RaidPhase.Approach;
        raidTimer = RaidApproachTimeout;
        SetState(State.Raid, rummage ? "raid sur les réserves" : "rôde autour du hameau");
    }

    /// <summary>Runs away from <paramref name="from"/> (the raid scares the whole pack).</summary>
    public void ScareRaid(Vector3 from)
    {
        if (state != State.Raid || raidPhase == RaidPhase.Scared) return;
        StopRaidSearch();
        fleeFrom = from;
        raidPhase = RaidPhase.Scared;
        raidTimer = fleeDuration * 2f;
        PickFleeDestination();
    }

    /// <summary>The raid is over (time skip, timeout): leave quietly.</summary>
    public void EndRaid()
    {
        if (state == State.Raid) FinishRaid();
        else raid = null;
    }

    /// <summary>
    /// Hit while raiding: the raid learns who did it (it is over: the pack is scared). A predator
    /// fit to fight turns on the attacker and calls its pack (<see cref="Retaliate"/> takes them
    /// out of the raid); a badly hurt one runs with the others.
    /// </summary>
    void OnRaidAttacked(HuntTarget attacker, Vector3 origin)
    {
        if (raid != null) raid.NoteHit(this, attacker, origin);
        bool fight = Retaliates && attacker != null && attacker.IsHuntable && !life.IsBadlyHurt;
        if (!fight) { ScareRaid(origin); return; }
        Retaliate(attacker, origin);
        life.RallyPack(attacker, origin);
    }

    /// <summary>Quits the raid at once to fight (no hunting pause, unlike <see cref="FinishRaid"/>).</summary>
    void LeaveRaid()
    {
        LiveRaid order = raid;
        raid = null;
        if (state != State.Raid) return;
        StopRaidSearch();
        if (order != null) order.NoteLeft(this);
    }

    void UpdateRaid()
    {
        if (raid == null || raid.Ended) { FinishRaid(); return; }
        raidTimer -= Time.deltaTime;
        switch (raidPhase)
        {
            case RaidPhase.Approach:
            {
                float pace = Mathf.Lerp(locomotion.WalkSpeed, locomotion.RunSpeed, RaidApproachPace);
                bool arrived = locomotion.MoveTo(raidPoint, pace, Mathf.Max(EatDistance, 1.2f * BodyScale));
                // Stuck or too long: it searches where it stands (the hamlet is close anyway).
                if (arrived || locomotion.IsStuck || raidTimer <= 0f) StartRaidSearch();
                break;
            }
            case RaidPhase.Search:
                locomotion.Stop();
                locomotion.Face(raidPoint);
                if (raidRummages && !life.HasEatAnimation && Time.time >= nextTearTime)
                {
                    locomotion.PlayAttack();
                    nextTearTime = Time.time + Random.Range(tearInterval.x, tearInterval.y);
                }
                if (raidTimer <= 0f) FinishRaid();
                break;
            case RaidPhase.Scared:
            {
                float speed = fleeSpeed > 0f ? fleeSpeed : locomotion.RunSpeed;
                bool arrived = locomotion.MoveTo(destination, speed, 0.8f * BodyScale);
                if (arrived || locomotion.IsStuck || Time.time >= nextFleeRepath)
                {
                    if (locomotion.IsStuck) locomotion.ResetStuck();
                    PickFleeDestination();
                }
                if (raidTimer <= 0f) FinishRaid();
                break;
            }
        }
    }

    void StartRaidSearch()
    {
        raidPhase = RaidPhase.Search;
        raidTimer = raidSearchSeconds;
        locomotion.ResetStuck();
        if (raidRummages)
        {
            if (life != null && life.HasEatAnimation) life.SetEating(true);
            nextTearTime = Time.time + 0.5f;
        }
        voice.Sniff();
        if (raid != null) raid.NoteArrived(this);
    }

    void StopRaidSearch()
    {
        if (raidRummages && raidPhase == RaidPhase.Search && life != null && life.HasEatAnimation) life.SetEating(false);
    }

    void FinishRaid()
    {
        StopRaidSearch();
        LiveRaid order = raid;
        raid = null;
        nextHuntAllowedTime = Time.time + RaidHuntPause;
        if (order != null) order.NoteLeft(this);
        EnterReturnHome("fin du raid");
    }
}
