using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The NPC hosts the traveller (dialogue actions, BUG-20261215-144405): « suivez-moi » walks it to a free
/// fire seat (or a hamlet fire) within <see cref="HostSeatRadius"/> once the dialogue is closed, waiting
/// for the traveller when he lags; it sits there and hands over the promised gift when he comes close.
/// « Asseyez-vous » alone sits it down where it stands. The hosting ends when the traveller walks off,
/// after a while, at nightfall, in a time skip or if it has to flee; the routine then goes on.
/// Driven from <see cref="Update"/> through <see cref="UpdateHosting"/> (before every other decision).
/// Led there by « suivez-moi » (F7 BUG-20261218-115303): when the traveller who followed joins it, the dialogue reopens
/// by itself (once per walk, <see cref="TryReopenTalk"/>) on a resume welcome (<see cref="NPCTalkResume"/>); if he does
/// not come, the note waits for his next talk.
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
    const float HostReopenSeconds = 120f;       // the dialogue reopens by itself only this long after it sat (real time)
    const float HostReopenDwell = 0.6f;         // ...once the traveller has stayed this long within HostGiveDistance
    const float HostReopenDangerMeters = 20f;   // ...and no predator hunts him nor prowls this close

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
    bool hostFromWalk;          // led there by « suivez-moi »: the talk picks up once seated (F7 BUG-20261218-115303)
    bool hostTalkInvited;       // the traveller was told « je vous écoute » (or handed the gift, or talks already)
    Transform hostGuest;        // who was invited (the one who talked): followed, waited for, talked to again
    bool hostGuestGiven;        // a guest was named: when it is gone (a network client left), the hosting ends
    bool hostReopenPending;     // led here to talk: the dialogue may still reopen by itself (once per walk)
    float hostSeatedAt;         // real time it sat
    float hostCloseSince = -1f; // real time the guest came within HostGiveDistance
    bool hostResumeAsked;       // NPCTalkResume asked at the arrival, not used by a talk yet

    /// <summary>The traveller it hosts: the one who was invited, else the local player (old callers).</summary>
    Transform HostGuest => hostGuest != null ? hostGuest : player;

    /// <summary>Said once the traveller joins it at the seat it led him to.</summary>
    const string HostTalkLine = "Voilà, on sera mieux ici. Asseyez-vous, je vous explique.";

    /// <summary>True while it is walking the traveller to a seat or sitting with him.</summary>
    public bool IsHosting => hostPhase != HostPhase.None;

    /// <summary>Seated with the traveller where it led him: « suivez-moi » again must not start a new walk.</summary>
    public bool IsSeatedWithGuest => hostPhase == HostPhase.Seated;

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
    /// <paramref name="guest"/>: the traveller who talked (followed, waited for, talked to again); null = the local player.
    /// False (nothing started) when there is no seat nor fire within reach or it cannot leave now, or when it already
    /// sits with him.
    /// </summary>
    public bool StartHostWalk(string giftId, Transform guest = null)
    {
        if (!CanHostNow || IsSeatedWithGuest) return false;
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
        hostGuest = guest;
        hostGuestGiven = guest != null;
        hostGiftId = giftId;
        hostFromWalk = true;
        hostTalkInvited = false;
        hostReopenPending = false;
        hostPhase = HostPhase.WaitDialogue;
        hostDeadline = Time.realtimeSinceStartup + HostPendingSeconds;
        hostRetries = 0;
        hostWaiting = false;
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {NpcName} invite le voyageur à le suivre ({(hostSeat != null ? hostSeat.name : "feu du hameau")}, cadeau : {giftId ?? "aucun"}).");
        return true;
    }

    /// <summary>
    /// « Asseyez-vous » : sits down at once, on a seat within a few metres or on the ground, facing the traveller.
    /// <paramref name="guest"/>: the traveller who talked (a network client's avatar on the host); null = the local player.
    /// </summary>
    public bool StartHostSitHere(Transform guest = null)
    {
        if (IsSeatedWithGuest) return true;   // already sitting with him: nothing to do (no stand-up and sit again)
        if (!CanHostNow) return false;
        EndHosting();
        StopOwnActivity();
        hostGuest = guest;
        hostGuestGiven = guest != null;
        hostFromWalk = false;
        hostTalkInvited = true;   // sat down in the middle of the talk: nothing to announce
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
        if (hostGuestGiven && hostGuest == null) { EndHosting(); return false; }   // its guest left the session (lot mp_requetes_3)
        if (movement.IsFleeing || IsNight() || (GameClock.Instance != null && GameClock.Instance.IsSkipping)
            || (Time.realtimeSinceStartup > hostDeadline && !movement.IsInDialogue))   // never stands up mid-talk
        {
            EndHosting();
            return false;
        }
        Transform guest = HostGuest;
        float playerDistance = guest != null ? WorldRouteGraph.FlatDistance(transform.position, guest.position) : 0f;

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
                    if (guest != null) FaceTowards(guest.position);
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
                if (movement.IsInDialogue) { hostTalkInvited = true; hostReopenPending = false; hostResumeAsked = false; return true; }   // stays seated through the talk (SeatedForTalk)
                if (playerDistance <= HostGiveDistance)
                {
                    if (hostCloseSince < 0f) hostCloseSince = Time.realtimeSinceStartup;
                    if (hostGiftId != null) { GiveHostGift(); hostTalkInvited = true; }
                    // Led here to talk (F7 BUG-20261218-115303): the dialogue reopens by itself on the resume welcome;
                    // when it cannot right now (a panel open, a beast about...), the bubble says it, the reopen waits.
                    if (TryReopenTalk(guest, out bool reopenWaits)) hostTalkInvited = true;
                    else if (!hostTalkInvited && !reopenWaits)
                    {
                        hostTalkInvited = true;
                        SpeechBubbles.Show(transform, HostTalkLine, 4f);
                    }
                }
                else hostCloseSince = -1f;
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
            Transform guest = HostGuest;
            Vector3 look = hostHasFire ? hostFireFocus : guest != null ? guest.position : here + transform.forward;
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
        SetAttention(HostGuest, false);
        hostReopenPending = hostFromWalk;
        hostSeatedAt = Time.realtimeSinceStartup;
        hostCloseSince = -1f;
        if (hostFromWalk) NoteHostArrival();
        hostPhase = HostPhase.Seated;
        hostDeadline = Time.realtimeSinceStartup + HostSeatedSeconds;
        hostFarSince = -1f;
    }

    /// <summary>
    /// Seated where « suivez-moi » led (F7 BUG-20261218-115303): its next talk with the traveller (a new conversation,
    /// the dialogue was closed for the walk) resumes the one it had, instead of greeting or saying it all again.
    /// </summary>
    void NoteHostArrival()
    {
        hostFromWalk = false;
        if (AIDialogueManager.Instance == null || string.IsNullOrEmpty(NpcName)) return;
        AIDialogueManager.Instance.InjectContextForNPC(NpcName,
            "Vous êtes maintenant assis avec le voyageur, là où vous l'aviez invité à vous suivre pour parler. Reprenez la " +
            "conversation là où vous l'aviez laissée : dites-lui tout de suite ce que vous vouliez lui dire (ou demander), " +
            "sans le saluer de nouveau, sans le faire attendre et sans lui proposer d'aller ailleurs.");
        NPCTalkResume.Request(NpcName);
        hostResumeAsked = true;
    }

    /// <summary>
    /// Led here by « suivez-moi » and the traveller who followed has joined it: reopens the dialogue with him, once per
    /// walk, through the same path as his E (<see cref="NPC.TryOpenDialogueWith"/>). Only within
    /// <see cref="HostReopenSeconds"/> of sitting, after <see cref="HostReopenDwell"/> close by, with no panel open, and
    /// neither in danger (a predator on him or near, the alarm) nor in the water nor dying. True when it opened;
    /// <paramref name="waits"/>: not yet, only because he has just come close (no bubble meanwhile).
    /// </summary>
    bool TryReopenTalk(Transform guest, out bool waits)
    {
        waits = false;
        if (!hostReopenPending || guest == null) return false;
        float now = Time.realtimeSinceStartup;
        if (now - hostSeatedAt > HostReopenSeconds) { hostReopenPending = false; return false; }   // too late: the note waits
        if (hostCloseSince < 0f || now - hostCloseSince < HostReopenDwell) { waits = true; return false; }
        if (IsAlarmed || movement.IsFleeing) return false;
        // A network client's avatar (host): his own machine reopens the dialogue, the talk resumes here (lot mp_requetes_3).
        if (NetNpcHosting.IsRemoteGuest(guest, out ulong client))
        {
            if (DangerNear(guest)) return false;
            hostReopenPending = false;
            return NetNpcHosting.AskReopen(client, NpcName);
        }
        if (PlayerRespawn.IsProtectedFor(guest) || PlayerDeathFlow.IsRunning) return false;
        PlayerSwimming swimming = guest.GetComponent<PlayerSwimming>();
        if (swimming != null && swimming.IsInWater) return false;
        if (DangerNear(guest)) return false;
        UnifiedUIManager ui = UnifiedUIManager.Current;
        if (ui != null && ui.IsShowingPanel) return false;
        if (DialogueUI.Instance == null || DialogueUI.Instance.IsDialogueOpen()) return false;
        NPC self = npc != null ? npc : GetComponent<NPC>();
        hostReopenPending = false;   // one try per walk, even a failed one (no AI configured: no error panel every frame)
        if (self == null || !self.TryOpenDialogueWith(guest)) return false;
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {NpcName} : le voyageur l'a rejoint, la conversation reprend.");
        return true;
    }

    /// <summary>A live predator pursuing <paramref name="guest"/>, or hunting / prowling within <see cref="HostReopenDangerMeters"/>.</summary>
    static bool DangerNear(Transform guest)
    {
        HuntTarget target = guest.GetComponent<HuntTarget>();
        IReadOnlyList<CreatureBrain> brains = CreatureBrain.Active;
        float maxSq = HostReopenDangerMeters * HostReopenDangerMeters;
        for (int i = 0; i < brains.Count; i++)
        {
            CreatureBrain b = brains[i];
            if (b == null || !b.isActiveAndEnabled) continue;
            CreatureLife life = b.Life;
            if (life != null && life.IsDead) continue;
            if (target != null && b.IsPursuing(target)) return true;
            if (!b.IsThreat) continue;
            Vector3 d = b.transform.position - guest.position;
            d.y = 0f;
            if (d.sqrMagnitude <= maxSq) return true;
        }
        return false;
    }

    void GiveHostGift()
    {
        string giftId = hostGiftId;
        hostGiftId = null;
        NPC self = npc != null ? npc : GetComponent<NPC>();
        PlayerIdentity guest = PlayerIdentity.Of(HostGuest);   // the traveller it hosts gets the gift (ADR 0003)
        NPCGifts.Outcome outcome = NPCGifts.TryGive(guest, self, giftId, out string note, out string toast);
        // Injected (pending note), not AddSystemNote: the resumed talk is a new conversation, it must know (suivez_moi_reprise).
        if (AIDialogueManager.Instance != null && !string.IsNullOrEmpty(note) && self != null)
            AIDialogueManager.Instance.InjectContextForNPC(self.npcName, note);
        if (!string.IsNullOrEmpty(toast)) RequestFeedback.Success(guest, toast);
        SpeechBubbles.Show(transform, outcome == NPCGifts.Outcome.Given ? "Tenez, c'est pour vous." : "Ah… je n'en ai plus, finalement.", 4f);
    }

    /// <summary>Stops hosting: frees the seat, stands up, back to its routine.</summary>
    public void EndHosting()
    {
        if (hostPhase == HostPhase.None && hostSeat == null) return;
        bool wasSeated = hostPhase == HostPhase.Seated;
        hostPhase = HostPhase.None;
        hostFromWalk = false;
        // Hosting over without the talk: no « vous êtes assis ensemble » welcome any more (the pending note stays).
        if (hostResumeAsked) NPCTalkResume.Cancel(NpcName);
        hostResumeAsked = false;
        hostReopenPending = false;
        hostGuest = null;
        hostGuestGiven = false;
        hostCloseSince = -1f;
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
