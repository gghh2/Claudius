using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The NPC hosts the traveller (dialogue actions, BUG-20261215-144405): « suivez-moi » walks it to a free
/// fire seat (or a hamlet fire) within <see cref="HostSeatRadius"/> once the dialogue is closed, waiting
/// for the traveller when he lags; it sits there and hands over the promised gift when he comes close.
/// « Asseyez-vous » alone sits it down where it stands. The hosting ends when the traveller walks off,
/// after a while, at nightfall, in a time skip or if it has to flee; the routine then goes on.
/// Driven from <see cref="Update"/> through <see cref="UpdateHosting"/> (before every other decision).
/// Seats: every <see cref="FireSeat"/> (vigil markers and the generic chairs, benches, logs of <see cref="SeatIndex"/>),
/// reserved with <see cref="FireSeat.Claim"/> like the day seats (NPCRoutine.Seats.cs) and the player's: never two
/// sitters on one seat. Hosting ends any day-seat visit first.
/// </summary>
public partial class NPCRoutine
{
    enum HostPhase { None, WaitDialogue, Walking, Seated }

    /// <summary>A seat or a hamlet fire farther than this is not « tout près » (m).</summary>
    public const float HostSeatRadius = 35f;
    const float HostNearSeatRadius = 3f;       // « asseyez-vous » : a seat this close is used, else the ground
    const float HostWaitDistance = 9f;          // the traveller lags this far: waits for him
    const float HostResumeDistance = 5f;        // ...and goes on when he is this close again
    const float HostLostDistance = 40f;         // he went elsewhere: gives up
    const float HostGiveDistance = 3.5f;        // hands the gift over this close
    const float HostLeaveDistance = 12f;        // seated: he walked off this far...
    const float HostLeaveSeconds = 8f;          // ...for this long: stands up
    const float HostSeatArrival = 1.2f;         // close enough to the seat point to sit (the stump stops the walk short)
    const float HostPendingSeconds = 120f;      // real time to close the dialogue before the invite lapses
    const float HostWalkSeconds = 90f;          // real time for the walk
    const float HostSeatedSeconds = 150f;       // real time seated with the traveller
    const float HostGroundRing = 2.2f;          // sits this far from a hamlet fire when no seat is free

    HostPhase hostPhase;
    FireSeat hostSeat;
    Vector3 hostSpot;           // walk target (seat approach point or a dry spot by the fire)
    Vector3 hostFireFocus;      // faced when sitting on the ground by a fire
    bool hostHasFire;
    string hostGiftId;
    float hostDeadline;         // real time
    float hostFarSince = -1f;
    bool hostWaiting;
    int hostRetries;
    bool hostHasVia;            // the seat is behind a wall: the walk passes through this doorway first
    Vector3 hostVia;

    /// <summary>True while it is walking the traveller to a seat or sitting with him.</summary>
    public bool IsHosting => hostPhase != HostPhase.None;

    /// <summary>Can it take the traveller somewhere now (day, free, not on the road nor at the vigil)?</summary>
    public bool CanHostNow =>
        started && !IsNight() && !inVigil && Current != State.Sheltered && Current != State.Away
        && movement != null && !movement.RoutineSuspended && !movement.IsFleeing;

    /// <summary>
    /// Where « suivez-moi » would lead (for the chat prompt): « au feu de « La Grange » » and its
    /// distance, without claiming anything. False when there is no seat nor fire within reach.
    /// </summary>
    public bool TryDescribeHostSpot(out string label, out float distance)
    {
        label = null;
        distance = 0f;
        if (!CanHostNow) return false;
        FireSeat seat = NearestFreeSeat(transform.position, HostSeatRadius);
        NPCHamlet hamlet = NPCHamlet.Nearest(seat != null ? seat.transform.position : transform.position);
        bool hamletNear = hamlet != null && WorldRouteGraph.FlatDistance(hamlet.GatheringPoint, transform.position) <= HostSeatRadius;
        if (seat != null)
        {
            distance = WorldRouteGraph.FlatDistance(seat.transform.position, transform.position);
            bool byThatFire = hamlet != null && WorldRouteGraph.FlatDistance(hamlet.GatheringPoint, seat.transform.position) <= 12f;
            label = byThatFire ? FireLabel(hamlet) : "à un siège tout près";
            return true;
        }
        if (!hamletNear) return false;
        distance = WorldRouteGraph.FlatDistance(hamlet.GatheringPoint, transform.position);
        label = FireLabel(hamlet);
        return true;
    }

    static string FireLabel(NPCHamlet hamlet)
    {
        string name = HamletLabel.Of(HamletStores.KeyOf(hamlet));
        return string.IsNullOrEmpty(name) ? "au feu du hameau" : $"au feu de « {name} »";
    }

    const float HostPairSeatDistance = 2.5f;    // a free seat this close to the host's lets the traveller sit too
    const float HostNoPairPenalty = 6f;         // metres of detour worth a seat with a free neighbour

    /// <summary>
    /// Free seat (vigil or generic) nearest to <paramref name="from"/> within <paramref name="radius"/>: a raised
    /// seat rather than the bare ground, and one with a free neighbour for the traveller when it costs a short detour.
    /// </summary>
    static FireSeat NearestFreeSeat(Vector3 from, float radius)
    {
        FireSeat.EnsureMarkers();
        FireSeat best = null;
        float bestScore = float.MaxValue;
        IReadOnlyList<FireSeat> all = FireSeat.All;
        for (int i = 0; i < all.Count; i++)
        {
            FireSeat s = all[i];
            if (s == null || !s.IsFree) continue;
            float d = WorldRouteGraph.FlatDistance(s.transform.position, from);
            if (d > radius) continue;
            float score = d + (s.SeatKind == FireSeat.Kind.Ground ? 5f : 0f);
            if (!HasFreeNeighbour(s, all)) score += HostNoPairPenalty;
            if (score < bestScore) { bestScore = score; best = s; }
        }
        return best;
    }

    static bool HasFreeNeighbour(FireSeat seat, IReadOnlyList<FireSeat> all)
    {
        for (int i = 0; i < all.Count; i++)
        {
            FireSeat o = all[i];
            if (o == null || o == seat || !o.IsFree) continue;
            if ((o.Surface - seat.Surface).sqrMagnitude <= HostPairSeatDistance * HostPairSeatDistance) return true;
        }
        return false;
    }

    /// <summary>Floor under a seat's sitter: the seat's own floor (plank floor, deck) when it knows it, else the terrain.</summary>
    float SeatFloorY(FireSeat seat, Vector3 at)
    {
        return seat.TryFloorY(out float y) ? y : GroundYUnder(at);
    }

    /// <summary>
    /// « Suivez-moi » : after the dialogue is closed, walks to a seat near by and sits; hands
    /// <paramref name="giftId"/> (an <see cref="NPCGifts"/> offer, or null) over once the traveller is close.
    /// False (nothing started) when there is no seat nor fire within reach or it cannot leave now.
    /// </summary>
    public bool StartHostWalk(string giftId)
    {
        if (!CanHostNow) return false;
        EndHosting();
        FireSeat seat = NearestFreeSeat(transform.position, HostSeatRadius);
        hostHasVia = false;
        if (seat != null && seat.Claim(gameObject) && CanWalkTo(seat.ApproachPoint(BodyScale()), out hostHasVia, out hostVia))
        {
            hostSeat = seat;
            hostSpot = seat.ApproachPoint(BodyScale());
            hostHasFire = false;
        }
        else
        {
            if (seat != null && seat.Occupant == gameObject) seat.Release(gameObject);   // claimed but out of reach
            hostHasVia = false;
            NPCHamlet hamlet = NPCHamlet.Nearest(transform.position);
            if (hamlet == null || WorldRouteGraph.FlatDistance(hamlet.GatheringPoint, transform.position) > HostSeatRadius) return false;
            hostFireFocus = hamlet.GatheringPoint;
            hostHasFire = true;
            Vector3 away = transform.position - hostFireFocus;
            away.y = 0f;
            away = away.sqrMagnitude > 0.01f ? away.normalized : Vector3.forward;
            hostSpot = NPCTravel.DryPointNear(hostFireFocus + away * HostGroundRing, 0.5f);
        }
        StopOwnActivity();
        hostGiftId = giftId;
        hostPhase = HostPhase.WaitDialogue;
        hostDeadline = Time.realtimeSinceStartup + HostPendingSeconds;
        hostRetries = 0;
        hostWaiting = false;
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {NpcName} invite le voyageur à le suivre ({(hostSeat != null ? hostSeat.name : "feu du hameau")}, cadeau : {giftId ?? "aucun"}).");
        return true;
    }

    /// <summary>« Asseyez-vous » : sits down at once, on a seat within a few metres or on the ground, facing the traveller.</summary>
    public bool StartHostSitHere()
    {
        if (!CanHostNow) return false;
        EndHosting();
        StopOwnActivity();
        FireSeat seat = NearestFreeSeat(transform.position, HostNearSeatRadius);
        if (seat != null && seat.Claim(gameObject)) hostSeat = seat;
        hostHasFire = false;
        SitForHost();
        return true;
    }

    /// <summary>Leaves whatever it was doing (chat, watch, nap) and stands up, for the hosting.</summary>
    void StopOwnActivity()
    {
        LeaveDaySeat();   // a day-seat visit (NPCRoutine.Seats.cs): the seat is freed, it stands on its free side
        LeaveChat();
        ReleaseWatch();
        napping = false;
        if (animator != null && animator.Pose != BodyPose.Stand) SetPose(BodyPose.Stand);
        movement.ClearDestination();
    }

    /// <summary>Runs the hosting; true when it handled the frame (the rest of Update is skipped).</summary>
    bool UpdateHosting()
    {
        if (hostPhase == HostPhase.None) return false;
        if (movement.IsFleeing || IsNight() || (GameClock.Instance != null && GameClock.Instance.IsSkipping)
            || (Time.realtimeSinceStartup > hostDeadline && !movement.IsInDialogue))   // never stands up mid-talk
        {
            EndHosting();
            return false;
        }
        float playerDistance = player != null ? WorldRouteGraph.FlatDistance(transform.position, player.position) : 0f;

        switch (hostPhase)
        {
            case HostPhase.WaitDialogue:
                if (movement.IsInDialogue) return true;
                hostPhase = HostPhase.Walking;
                hostDeadline = Time.realtimeSinceStartup + HostWalkSeconds;
                Current = State.Visit;
                HostWalk();
                return true;

            case HostPhase.Walking:
                if (movement.IsInDialogue) return true;   // talked to on the way: the walk resumes after
                if (playerDistance > HostLostDistance) { EndHosting(); return false; }
                if (hostSeat != null && WorldRouteGraph.FlatDistance(transform.position, hostSeat.RootPoint(BodyScale())) <= HostSeatArrival)
                {
                    SitForHost();
                    return true;
                }
                if (playerDistance > HostWaitDistance && !hostWaiting)
                {
                    hostWaiting = true;
                    movement.ClearDestination();
                }
                if (hostWaiting)
                {
                    if (player != null) FaceTowards(player.position);
                    if (playerDistance <= HostResumeDistance) { hostWaiting = false; HostWalk(); }
                    return true;
                }
                if (!movement.HasDestination)
                {
                    bool reached = WorldRouteGraph.FlatDistance(transform.position, hostSpot) <= HostSeatArrival;
                    bool nearSeat = hostSeat != null && WorldRouteGraph.FlatDistance(transform.position, hostSeat.RootPoint(BodyScale())) <= HostNearSeatRadius;
                    if (reached || nearSeat || (movement.LastDestinationBlocked && ++hostRetries > 2))
                    {
                        if (!reached && !nearSeat && hostSeat != null) { hostSeat.Release(gameObject); hostSeat = null; }   // blocked: the ground where it is
                        SitForHost();
                    }
                    else HostWalk();
                }
                return true;

            case HostPhase.Seated:
                if (movement.IsInDialogue) return true;   // stays seated through the talk (SeatedForTalk)
                if (hostGiftId != null && playerDistance <= HostGiveDistance) GiveHostGift();
                if (playerDistance > HostLeaveDistance)
                {
                    if (hostFarSince < 0f) hostFarSince = Time.realtimeSinceStartup;
                    else if (Time.realtimeSinceStartup - hostFarSince > HostLeaveSeconds) { EndHosting(); return false; }
                }
                else hostFarSince = -1f;
                return true;
        }
        return false;
    }

    /// <summary>Walkable from here: in sight, or through a doorway (<paramref name="via"/>, the seat lot's bend).</summary>
    bool CanWalkTo(Vector3 spot, out bool bend, out Vector3 via)
    {
        via = spot;
        bend = false;
        if (!NPCMovement.IsDryPoint(spot)) return false;
        if (ClearWalk(transform.position, spot)) return true;
        bend = TryBend(transform.position, spot, out via);
        return bend;
    }

    /// <summary>(Re)starts the walk to the host spot, through the doorway while it is not in sight.</summary>
    void HostWalk()
    {
        if (hostHasVia && !ClearWalk(transform.position, hostSpot))
        {
            movement.GoTo(hostSpot, Pace(walkSpeed));
            movement.PassThroughFirst(hostVia);
        }
        else movement.GoTo(hostSpot, Pace(walkSpeed));
    }

    /// <summary>Sits on its claimed seat (snapped), else on the ground, facing the fire or the traveller.</summary>
    void SitForHost()
    {
        movement.ClearDestination();
        if (hostSeat != null && hostSeat.Occupant == gameObject)
        {
            Vector3 p = hostSeat.RootPoint(BodyScale());
            float groundY = SeatFloorY(hostSeat, p);
            SetPose(hostSeat.Pose, hostSeat.HeightAbove(groundY)); // kinematic before the snap
            PlaceFeetAt(new Vector3(p.x, groundY, p.z), hostSeat.Facing);
        }
        else
        {
            Vector3 here = transform.position;
            Vector3 look = hostHasFire ? hostFireFocus : player != null ? player.position : here + transform.forward;
            Vector3 to = look - here;
            to.y = 0f;
            Quaternion facing = to.sqrMagnitude > 0.01f ? Quaternion.LookRotation(to) : transform.rotation;
            SetPose(BodyPose.SitGround);
            PlaceFeetAt(new Vector3(here.x, GroundYUnder(here), here.z), facing);
        }
        if (hostHasVia)
        {
            // Sat inside a building: the way out of NPCRoutine.Seats.cs takes its next walks back through the doorway.
            daySeatVia = hostVia;
            daySeatHasVia = true;
            daySeatExitUntil = Time.time + DaySeatExitSeconds;
        }
        Current = State.Linger;   // SeatedForTalk: a dialogue does not stand it up
        SetAttention(player, false);
        hostPhase = HostPhase.Seated;
        hostDeadline = Time.realtimeSinceStartup + HostSeatedSeconds;
        hostFarSince = -1f;
    }

    void GiveHostGift()
    {
        string giftId = hostGiftId;
        hostGiftId = null;
        NPC self = npc != null ? npc : GetComponent<NPC>();
        NPCGifts.Outcome outcome = NPCGifts.TryGive(self, giftId, out string note, out string toast);
        if (AIDialogueManager.Instance != null && !string.IsNullOrEmpty(note) && self != null)
            AIDialogueManager.Instance.AddSystemNote(self.npcName, note);
        if (!string.IsNullOrEmpty(toast) && NotificationManager.Instance != null) NotificationManager.Instance.ShowSuccess(toast);
        SpeechBubbles.Show(transform, outcome == NPCGifts.Outcome.Given ? "Tenez, c'est pour vous." : "Ah… je n'en ai plus, finalement.", 4f);
    }

    /// <summary>Stops hosting: frees the seat, stands up, back to its routine.</summary>
    public void EndHosting()
    {
        if (hostPhase == HostPhase.None && hostSeat == null) return;
        bool wasSeated = hostPhase == HostPhase.Seated;
        hostPhase = HostPhase.None;
        hostGiftId = null;
        hostWaiting = false;
        FireSeat seat = hostSeat;
        if (hostSeat != null) { hostSeat.Release(gameObject); hostSeat = null; }
        SetAttention(null, false);
        if (wasSeated)
        {
            SetPose(BodyPose.Stand);
            // Off a chair or a bench: back on its free side, never standing inside the prop.
            if (seat != null && seat.IsGeneric)
            {
                Vector3 side = seat.ApproachPoint(BodyScale());
                PlaceFeetAt(new Vector3(side.x, SeatFloorY(seat, side), side.z), transform.rotation);
            }
        }
        if (movement != null) movement.ClearDestination();
        if (started && movement != null) Enter(State.Idle);
    }
}
