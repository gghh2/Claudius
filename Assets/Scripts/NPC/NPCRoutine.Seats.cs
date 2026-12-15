using UnityEngine;

/// <summary>
/// Sitting down by day (BUG-20261215-144635): a « visit » of the local life may be a free seat nearby (a chair,
/// a stool, a bench, a log, a stump: the generic <see cref="FireSeat"/>s of <see cref="SeatIndex"/>) instead of a
/// point of interest. The NPC claims the seat, walks to its free side, sits (Sitting clips, hips on the seat), stays
/// a while (<see cref="State.Linger"/>), then gets up on the side it came from and the seat is free again.
/// Anything else it starts (an errand, a meal, the night, a flight, a time skip) frees the seat: every change of
/// state goes through <see cref="LeaveDaySeat"/>, and <see cref="CheckDaySeat"/> catches the ones that do not call
/// <see cref="Enter"/>. A talk with the player leaves it seated (<see cref="SeatedForTalk"/>).
/// </summary>
public partial class NPCRoutine
{
    /// <summary>A seat is looked for this far around the NPC's place (m).</summary>
    const float DaySeatRadius = 30f;
    /// <summary>Share of the visits that go to a seat when one is free.</summary>
    const float DaySeatChance = 0.5f;
    /// <summary>Arrived farther than this from the seat's side: it could not be reached, no teleport onto it.</summary>
    const float DaySeatArriveDistance = 1.2f;
    static readonly Vector2 DaySeatSeconds = new Vector2(30f, 80f);

    /// <summary>Seats tried in one visit before giving up (the nearest may be behind a wall with no way in).</summary>
    const int DaySeatTries = 4;
    const float SeatSightHeight = 0.9f;   // as the feelers of the walk: what stops the one stops the other
    const float SeatSightRadius = 0.25f;
    const int SeatBendRays = 24;
    const float SeatBendStep = 2f;
    const float SeatBendReach = 14f;
    const float SeatWayOutPassed = 1.5f;
    /// <summary>The way out is kept this long after the walk in, and after getting up (s).</summary>
    const float DaySeatExitSeconds = 180f;
    static readonly RaycastHit[] seatSightHits = new RaycastHit[24];

    FireSeat daySeat;
    bool daySeated;
    bool daySeatEntering;
    Vector3 daySeatRoot;
    /// <summary>
    /// The seat was walked to through this point (a doorway, else where the walk started): the way out goes
    /// through it too, sat or not (a talk or an errand may stop the NPC inside). Forgotten once passed again, or
    /// after a while.
    /// </summary>
    bool daySeatHasVia;
    Vector3 daySeatVia;
    float daySeatExitUntil;
    Vector3 daySeatExitChecked;

    /// <summary>Starts walking to a free seat nearby. False: none it can walk to (the usual visit goes on).</summary>
    bool TryVisitSeat()
    {
        if (Random.value > DaySeatChance || animator == null) return false;
        // A seat that cannot be walked to stays claimed during the search, so the next try is another one.
        FireSeat[] tried = new FireSeat[DaySeatTries];
        FireSeat found = null;
        Vector3 side = Vector3.zero, via = Vector3.zero;
        bool bend = false;
        for (int i = 0; i < DaySeatTries && found == null; i++)
        {
            FireSeat seat = FireSeat.ClaimGenericNear(anchor, DaySeatRadius, transform.position, gameObject);
            if (seat == null) break;
            tried[i] = seat;
            side = seat.ApproachPoint(BodyScale());
            if (!NPCMovement.IsDryPoint(side)) continue;
            if (ClearWalk(transform.position, side)) { bend = false; found = seat; }
            else if (TryBend(transform.position, side, out via)) { bend = true; found = seat; }
        }
        foreach (FireSeat s in tried)
            if (s != null && s != found) s.Release(gameObject);
        if (found == null) return false;

        daySeat = found;
        daySeated = false;
        // The way out: the doorway, else where the walk starts (the seat is in sight from there). A way out still
        // held is kept when the new walk starts inside.
        if (bend || !daySeatHasVia) daySeatVia = bend ? via : transform.position;
        daySeatHasVia = true;
        daySeatExitUntil = Time.time + DaySeatExitSeconds;
        if (bend) movement.GoAlong(new[] { via, side }, Pace(walkSpeed));
        else movement.GoTo(side, Pace(walkSpeed));
        return true;
    }

    /// <summary>
    /// Nothing in the way between two points on the ground: a thick ray at the height of the walk's feelers
    /// (walls, tables). The terrain, slopes, triggers and bodies (NPCs, player) do not count.
    /// </summary>
    bool ClearWalk(Vector3 a, Vector3 b)
    {
        Vector3 from = a + Vector3.up * SeatSightHeight;
        Vector3 d = b + Vector3.up * SeatSightHeight - from;
        float length = d.magnitude;
        if (length < 0.05f) return true;
        int n = Physics.SphereCastNonAlloc(from, SeatSightRadius, d / length, seatSightHits, length, movement.obstacleMask,
                                           QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Collider c = seatSightHits[i].collider;
            if (c == null || c is TerrainCollider || c is CharacterController) continue;
            if (seatSightHits[i].distance <= 0f || seatSightHits[i].normal.y >= 0.6f) continue; // already touching, a slope
            if (c.transform.IsChildOf(transform) || c.GetComponentInParent<NPCRoutine>() != null) continue;
            return false;
        }
        return true;
    }

    /// <summary>
    /// A seat behind a wall (inside a building): the point to pass through, seen from both the seat's side and the
    /// NPC (a doorway, the corner of a wall). The shortest of the ones found on rays around the seat; false: none.
    /// </summary>
    bool TryBend(Vector3 from, Vector3 to, out Vector3 via)
    {
        via = to;
        float best = float.MaxValue;
        for (int a = 0; a < SeatBendRays; a++)
        {
            Vector3 dir = Quaternion.Euler(0f, a * 360f / SeatBendRays, 0f) * Vector3.forward;
            for (float r = SeatBendStep; r <= SeatBendReach; r += SeatBendStep)
            {
                Vector3 p = to + dir * r;
                p.y = GroundYUnder(p);
                if (!ClearWalk(to, p)) break; // a wall on this ray: nothing farther along it
                if (!NPCMovement.IsDryPoint(p) || !ClearWalk(p, from)) continue;
                float length = r + WorldRouteGraph.FlatDistance(p, from);
                if (length < best) { best = length; via = p; }
            }
        }
        return best < float.MaxValue;
    }

    /// <summary>The walk to the seat ended: sits if it got there, else an ordinary idle.</summary>
    void ArriveAtDaySeat()
    {
        FireSeat seat = daySeat;
        bool reached = seat != null && seat.Occupant == gameObject && !movement.LastDestinationBlocked
                       && WorldRouteGraph.FlatDistance(transform.position, seat.ApproachPoint(BodyScale())) <= DaySeatArriveDistance;
        if (!reached)
        {
            Enter(State.Idle); // frees the seat
            return;
        }

        daySeatEntering = true;
        Enter(State.Linger);
        daySeatEntering = false;

        Vector3 p = seat.RootPoint(BodyScale());
        float floor;
        if (!seat.TryFloorY(out floor)) floor = GroundYUnder(p);
        SetPose(seat.Pose, seat.HeightAbove(floor)); // kinematic before the snap
        daySeatRoot = new Vector3(p.x, floor, p.z);
        PlaceFeetAt(daySeatRoot, seat.Facing);
        daySeated = true;
        stateEndTime = Time.time + Random.Range(DaySeatSeconds.x, DaySeatSeconds.y);
    }

    /// <summary>Frees the day seat; if seated, stands up on the side the seat is walked to (never inside the prop).</summary>
    void LeaveDaySeat(bool stayInPlace = false)
    {
        if (daySeat == null && !daySeated) return;
        FireSeat seat = daySeat;
        bool wasSeated = daySeated;
        daySeat = null;
        daySeated = false;
        if (seat != null) seat.Release(gameObject);
        if (daySeatHasVia)
        {
            daySeatExitUntil = Time.time + DaySeatExitSeconds;
            daySeatExitChecked = Vector3.positiveInfinity; // the next walk is looked at
        }
        if (!wasSeated) return;
        SetPose(BodyPose.Stand);
        if (stayInPlace || seat == null) return;
        Vector3 side = seat.ApproachPoint(BodyScale());
        float floor;
        if (!seat.TryFloorY(out floor)) floor = GroundYUnder(side);
        PlaceFeetAt(new Vector3(side.x, floor, side.z), transform.rotation);
    }

    /// <summary>
    /// Every frame: a seat kept while doing something else (a trip started without <see cref="Enter"/>, the night,
    /// a hunt) or after being moved away (time skip, shove, rescue) is given back.
    /// </summary>
    void CheckDaySeat()
    {
        if (daySeatHasVia && daySeat == null) CheckSeatExit();
        if (daySeat == null && !daySeated) return;
        if (daySeat == null || daySeat.Occupant != gameObject) { LeaveDaySeat(true); return; }
        if (daySeated)
        {
            if (Current != State.Linger) LeaveDaySeat();
            else if (WorldRouteGraph.FlatDistance(transform.position, daySeatRoot) > 0.8f) LeaveDaySeat(true);
        }
        else if (Current != State.Visit) LeaveDaySeat(true);
    }

    /// <summary>
    /// Inside after a walk through a doorway (sat, or stopped on the way): each new walk that something stops goes
    /// through the doorway first (walks are straight lines, the NPC would stay inside).
    /// </summary>
    void CheckSeatExit()
    {
        float away = WorldRouteGraph.FlatDistance(transform.position, daySeatVia);
        if (Time.time > daySeatExitUntil || away < SeatWayOutPassed)
        {
            daySeatHasVia = false;
            return;
        }
        if (!movement.HasDestination || movement.Destination == daySeatExitChecked) return;
        daySeatExitChecked = movement.Destination; // one look per walk
        Vector3 to = movement.Destination - transform.position;
        to.y = 0f;
        float length = Mathf.Min(to.magnitude, SeatBendReach);
        if (length < 0.1f) return;
        Vector3 ahead = transform.position + to.normalized * length;
        ahead.y = transform.position.y;
        if (ClearWalk(transform.position, ahead)) return; // a walk that stays inside, or the open side
        movement.PassThroughFirst(daySeatVia);
    }
}
