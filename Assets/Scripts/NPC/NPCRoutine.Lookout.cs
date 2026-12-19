using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The lookout of a guard post (BACKLOG 1315, user decisions 2026-12-16): at the start of its shift the
/// « guetteur » walks to the foot of the post's tall ladder (<see cref="Ladder"/>) and climbs it for real: a step
/// to the rails, the rungs (UAL Climb_Up_Loop), a step onto the deck, a few steps in from the opening. Up there it
/// stays still (no stroll near the rail) and scans the land (UAL Idle_LookAround_Loop, slow turns on the spot).
/// At the end of the shift (or at nightfall, or when the agenda sends it elsewhere) the same in reverse
/// (Climb_Down_Loop). A talk on the ladder holds it there (Climb_Idle_Loop) until the talk ends.
///
/// No multi-level navigation: the climb is a scripted path of legs (<see cref="LookoutLeg"/>) along the ladder's own
/// points (<see cref="Ladder.ClimbPoint"/>, <see cref="Ladder.ExitWorld"/>), body kinematic, the path following of
/// <see cref="NPCMovement"/> never asked to reach the deck. Walking legs let <see cref="NPCAnimator"/> play the walk from
/// the measured speed; rung legs play a clip over the controller (<see cref="NPCClipOverlay"/>, clips from
/// <see cref="NPCChoreLibrary"/>) with NPCAnimator paused (it would turn the body to a talker). Without the clips the
/// body climbs in its standing pose. A save made while it is up or climbing stores the foot of the ladder
/// (<see cref="SavePosition"/>).
///
/// BUG-20261217-221230 « toujours pas de garde en haut de la tour »: the post's spot (QuestZone « poste_de_garde »,
/// radius 3 m) lies on the pontoon deck, so the lookout stood on the deck when it started; the walk to the foot of the
/// ladder was a straight GoTo, stopped by the deck's rails (no way by the ramp), the walk gave up at once and the
/// lookout waited 90 s to try again, all day long. The walk to the foot now plans a real way (<see cref="NPCTravel.Plan"/>:
/// the pontoon's ramp, the dry ground) and tries again from a step aside when blocked; the role is read again when it
/// changes (a load writes it after Start); a stroll or a visit also lets it head for the ladder.
/// </summary>
public partial class NPCRoutine
{
    enum LookoutPhase { None, ToFoot, ClimbUp, Posted, ClimbDown }

    /// <summary>One straight move of the feet: a walk (NPCAnimator) or a clip leg (rungs, facing the ladder).</summary>
    struct LookoutLeg
    {
        public Vector3 from, to;      // feet
        public float duration;        // s
        public AnimationClip clip;    // null: walking leg
        public bool faceTravel;       // else faces `facing`
        public Quaternion facing;
    }

    static readonly string[] LookoutRoleWords = { "guetteu", "sentinelle", "vigie" };
    /// <summary>Only the tall ladders (watchtower), not the stilt huts' few rungs.</summary>
    const float LookoutMinLadderLength = 3.5f;
    /// <summary>A ladder this far from the workplace centre (beyond its spawn radius) is not this post's.</summary>
    const float LookoutLadderReach = 30f;
    const float LookoutClimbSpeed = 0.45f;       // m/s along the rails: the pace of UAL Climb_Up_Loop at speed 1
    const float LookoutClipClimbSpeed = 0.47f;   // m/s the climb clips show at speed 1 (hands FK, offline)
    const float LookoutStepSpeed = 0.8f;         // m/s on the short walking legs (to the rails, onto the deck)
    const float LookoutTurnSeconds = 0.7f;       // turning round on the deck before backing onto the ladder
    const float LookoutTurnRate = 8f;            // slerp rate of the body's heading on walking legs
    const float LookoutFootReach = 1.6f;
    const float LookoutFootOut = 0.9f;           // feet in front of the rails at the foot (m)
    const float LookoutPostInward = 1.1f;        // from the exit point towards the deck centre (m), away from the opening
    const float LookoutStrayDistance = 2.5f;     // moved this far by something else (time skip, load): lookout over
    const float LookoutCheckInterval = 2f;
    const float LookoutCooldown = 90f;           // after coming down, no new climb this soon
    const int LookoutMaxRetries = 3;

    /// <summary>Ladder → the lookout using it (one per tower).</summary>
    static readonly Dictionary<Ladder, NPCRoutine> LookoutClaims = new Dictionary<Ladder, NPCRoutine>();

    LookoutPhase lookoutPhase;
    Ladder lookoutLadder;
    float lookoutNextCheck;
    float lookoutCooldownUntil;
    int lookoutRetries;
    bool lookoutFroze, lookoutWasKinematic;
    RigidbodyInterpolation lookoutInterpolation;
    int lookoutRoleChecked = -1;                 // -1 unknown, 0 no, 1 yes
    string lookoutRoleOf;                        // the npcRole it was read from (a load or the AI may change it)
    float lookoutWhyLogTime = float.NegativeInfinity;

    readonly List<LookoutLeg> lookoutLegs = new List<LookoutLeg>();
    int lookoutLegIndex;
    float lookoutLegTime;
    float lookoutFeetOffset;
    Vector3 lookoutExpected;                     // root position set last frame (moved by something else: stray)
    NPCClipOverlay lookoutOverlay;
    NPCAnimator lookoutPausedAnimator;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetLookoutStatics() { LookoutClaims.Clear(); }

    /// <summary>Where a save should put this NPC: the foot of the ladder while it is up there or climbing.</summary>
    public static Vector3 SavePosition(GameObject npcObject)
    {
        NPCRoutine r = npcObject != null ? npcObject.GetComponent<NPCRoutine>() : null;
        if (r != null && r.lookoutLadder != null && r.lookoutPhase != LookoutPhase.None && r.lookoutPhase != LookoutPhase.ToFoot)
            return r.LookoutFoot();
        return npcObject != null ? npcObject.transform.position : Vector3.zero;
    }

    /// <summary>Called by Update before the rest of the day life. True = the lookout owns this frame.</summary>
    bool UpdateLookout()
    {
        switch (lookoutPhase)
        {
            case LookoutPhase.None:
                TryStartLookout();
                if (lookoutPhase == LookoutPhase.None) TryStartDayWatch();   // a hamlet's day watch (NPCRoutine.DayWatch.cs)
                return lookoutPhase != LookoutPhase.None;
            case LookoutPhase.ToFoot: UpdateLookoutWalk(); return lookoutPhase != LookoutPhase.None;
            case LookoutPhase.ClimbUp:
            case LookoutPhase.ClimbDown: UpdateLookoutClimb(); return true;
            case LookoutPhase.Posted: UpdateLookoutPost(); return lookoutPhase != LookoutPhase.None;
        }
        return false;
    }

    bool IsLookoutRole()
    {
        string current = npc != null ? npc.npcRole : null;
        if (lookoutRoleChecked < 0 || !ReferenceEquals(current, lookoutRoleOf))
        {
            lookoutRoleOf = current;
            string role = !string.IsNullOrEmpty(current) ? QuestTokenDetector.NormalizeForMatch(current) : "";
            lookoutRoleChecked = 0;
            foreach (string w in LookoutRoleWords)
                if (role.Contains(w)) { lookoutRoleChecked = 1; break; }
        }
        return lookoutRoleChecked == 1;
    }

    /// <summary>On duty at its workplace, standing about: heads for the ladder.</summary>
    void TryStartLookout()
    {
        if (Time.time < lookoutNextCheck) return;
        lookoutNextCheck = Time.time + LookoutCheckInterval;
        if (!errandsEnabled || !started || !IsLookoutRole()) return;
        if (Time.time < lookoutCooldownUntil) { LookoutWhy($"repos après une descente ({lookoutCooldownUntil - Time.time:F0} s)"); return; }
        if (!OnDuty()) { LookoutWhy("hors service : " + OffDutyReason()); return; }
        // Standing about, strolling or visiting at its post (not on a day seat, not busy with a need or a chore bout).
        bool free = Current == State.Idle || Current == State.Linger || Current == State.Stroll
                    || (Current == State.Visit && daySeat == null);
        if (!free || daySeated || Time.time < needsBusyUntil)
        {
            LookoutWhy($"occupé ({Current}, course {CurrentErrand}" + (daySeated ? ", assis" : "")
                       + (Time.time < needsBusyUntil ? ", besoin en cours" : "") + $"), {WhereFromPost()}");
            return;
        }
        if (CurrentErrand != Errand.Work || workZone == null || anchorZone != workZone || Posed)
        {
            LookoutWhy($"pas à son poste (course {CurrentErrand}, lieu de travail du jour {ZoneLabel(workZone) ?? "aucun"}, "
                       + $"ancré à {ZoneLabel(anchorZone) ?? "aucun"}" + (Posed ? ", assis/couché" : "") + $"), {WhereFromPost()}");
            return;
        }
        if (movement.RoutineSuspended || movement.IsInDialogue || movement.IsFleeing) { LookoutWhy("en dialogue, suspendu ou en fuite"); return; }

        Ladder ladder = FindLookoutLadder();
        if (ladder == null) { LookoutWhy("aucune échelle de tour libre à moins de " + (workZone.spawnRadius + LookoutLadderReach).ToString("F0") + " m du poste"); return; }
        BeginLookoutWalk(ladder);
    }

    /// <summary>Claims <paramref name="ladder"/> and walks to its foot by a planned way (ramp of a pontoon, dry ground).</summary>
    void BeginLookoutWalk(Ladder ladder)
    {
        LookoutClaims[ladder] = this;
        lookoutLadder = ladder;
        lookoutRetries = 0;
        lookoutPhase = LookoutPhase.ToFoot;
        LeaveChat();
        SetAttention(null, false);
        WalkToLookoutFoot(transform.position, null);
        LogLookout("va au pied de l'échelle");
    }

    /// <summary>
    /// The way to the foot of the ladder from <paramref name="from"/> (planned: from a pontoon deck it goes by the ramp,
    /// the straight line was stopped by the rails), <paramref name="aside"/> first when retrying. No plan: straight.
    /// </summary>
    void WalkToLookoutFoot(Vector3 from, Vector3? aside)
    {
        Vector3 foot = LookoutFoot();
        List<Vector3> route = NPCTravel.Plan(from, foot, aside.HasValue);
        if (route == null) route = new List<Vector3> { foot };
        if (aside.HasValue) route.Insert(0, aside.Value);
        movement.GoAlong(route, Pace(walkSpeed));
    }

    /// <summary>Debug: why <see cref="OnDuty"/> is false (night, out of its hours, wounded, quest-bound, agenda).</summary>
    string OffDutyReason()
    {
        if (GameClock.Instance == null) return "pas d'horloge";
        if (IsNight()) return "nuit";
        bool questBound = IsQuestBound();
        if (questBound) return "retenu par une quête du joueur";
        if (Needs != null && Needs.IsWounded) return "blessé";
        float h = GameClock.Instance.HourOfDay;
        if (h < workStart || h >= workEnd) return $"hors de ses heures ({workStart:F1} h - {workEnd:F1} h)";
        return "l'agenda demande " + Wanted(questBound);
    }

    /// <summary>Debug: its distance to the post (the zone of the guard post, else its work zone).</summary>
    string WhereFromPost()
    {
        QuestZone post = workZone != null && workZone.zoneType == QuestZoneType.SecurityArea ? workZone : null;
        if (post == null)
            foreach (QuestZone z in NPCWorkplaces.ZonesOfType(QuestZoneType.SecurityArea, transform.position, NPCWorkplaces.MaxCommute))
            { post = z; break; }
        return post != null ? $"à {WorldRouteGraph.FlatDistance(transform.position, post.transform.position):F0} m du poste" : "aucun poste à portée";
    }

    /// <summary>Why the lookout does not go up (debug NPC, once a minute at most).</summary>
    void LookoutWhy(string why)
    {
        if (!GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC) || Time.time - lookoutWhyLogTime < 60f) return;
        lookoutWhyLogTime = Time.time;
        Debug.Log($"[NPC] {name} (guetteur) ne monte pas : {why}");
    }

    /// <summary>By day: at work on its shift. The night watch's climb (<see cref="nightLookout"/>, NPCRoutine.NightWatch.cs):
    /// its watch goes on. The day watch of a hamlet (<see cref="dayLookout"/>, NPCRoutine.DayWatch.cs): its session goes on.</summary>
    bool OnDuty() => nightLookout ? WatchDutyNow()
        : dayLookout ? DayWatchDutyNow()
        : GameClock.Instance != null && !IsNight() && Wanted(IsQuestBound()) == Errand.Work;

    Ladder FindLookoutLadder()
    {
        Vector3 centre = workZone.transform.position;
        float reach = workZone.spawnRadius + LookoutLadderReach;
        Ladder best = null;
        float bestSq = reach * reach;
        foreach (Ladder l in Ladder.All)
        {
            if (l == null || !l.isActiveAndEnabled || l.Length < LookoutMinLadderLength) continue;
            if (LookoutClaims.TryGetValue(l, out NPCRoutine owner) && owner != null && owner != this
                && owner.isActiveAndEnabled && owner.lookoutLadder == l) continue;
            Vector3 d = l.BottomWorld - centre;
            d.y = 0f;
            if (d.sqrMagnitude < bestSq) { bestSq = d.sqrMagnitude; best = l; }
        }
        return best;
    }

    void UpdateLookoutWalk()
    {
        if (lookoutLadder == null || movement.IsFleeing || (nightLookout ? !IsNight() : IsNight())) { EndLookout(placeAtFoot: false); return; }
        if (movement.IsInDialogue || movement.RoutineSuspended) return; // waits, then goes on
        if (movement.HasDestination) return;
        Vector3 foot = LookoutFoot();
        if (WorldRouteGraph.FlatDistance(transform.position, foot) <= LookoutFootReach)
        {
            if (!OnDuty()) { EndLookout(placeAtFoot: false); return; }
            BeginLookoutClimb(up: true);
            LogLookout("monte");
            return;
        }
        // Stopped short (blocked, or the last point not reached): a step aside and a new way, a few times.
        if (++lookoutRetries > LookoutMaxRetries)
        {
            LogLookout($"n'atteint pas le pied de l'échelle (bloqué à {WorldRouteGraph.FlatDistance(transform.position, foot):F1} m)");
            EndLookout(placeAtFoot: false);
            return;
        }
        Vector3 aside = NPCTravel.DryPointNear(transform.position, 1.5f + 1.5f * lookoutRetries);
        WalkToLookoutFoot(aside, aside);
    }

    // ───────────────────────── The climb ─────────────────────────

    /// <summary>Body kinematic, the legs of the way up (from where it stands) or down (from the post).</summary>
    void BeginLookoutClimb(bool up)
    {
        if (movement.HasDestination) movement.ClearDestination();
        if (!lookoutFroze) lookoutFeetOffset = FeetOffset(NPCHuntTarget.FindSolidCollider(transform));
        FreezeForPost(true);
        Ladder l = lookoutLadder;
        Vector3 feet = transform.position - Vector3.up * lookoutFeetOffset;
        Vector3 rungsFoot = l.ClimbPoint(0f), rungsTop = l.ClimbPoint(l.ExitT), exit = l.ExitWorld;
        Quaternion onLadder = l.FacingRotation;
        float rungs = Vector3.Distance(rungsFoot, rungsTop);
        lookoutLegs.Clear();
        if (up)
        {
            AnimationClip clip = NPCChoreLibrary.ClimbUp;
            AddLookoutLeg(feet, rungsFoot, LookoutStepSpeed, null, onLadder, faceTravel: true);
            AddLookoutLeg(rungsFoot, rungsFoot, LookoutStepSpeed, null, onLadder, faceTravel: false, minSeconds: LookoutTurnSeconds * 0.5f); // squares up to the rungs
            AddLookoutLeg(rungsFoot, rungsTop, LookoutClimbSpeed, clip, onLadder, faceTravel: false, minSeconds: rungs / LookoutClimbSpeed);
            AddLookoutLeg(rungsTop, exit, LookoutStepSpeed, null, onLadder, faceTravel: true);
            AddLookoutLeg(exit, LookoutPost(out _), LookoutStepSpeed, null, onLadder, faceTravel: true);
            lookoutPhase = LookoutPhase.ClimbUp;
        }
        else
        {
            AnimationClip clip = NPCChoreLibrary.ClimbDown;
            AddLookoutLeg(feet, exit, LookoutStepSpeed, null, onLadder, faceTravel: true);
            AddLookoutLeg(exit, exit, LookoutStepSpeed, null, onLadder, faceTravel: false, minSeconds: LookoutTurnSeconds); // turns round
            AddLookoutLeg(exit, rungsTop, LookoutStepSpeed, clip, onLadder, faceTravel: false);                              // backs onto the ladder
            AddLookoutLeg(rungsTop, rungsFoot, LookoutClimbSpeed, clip, onLadder, faceTravel: false, minSeconds: rungs / LookoutClimbSpeed);
            AddLookoutLeg(rungsFoot, LookoutFoot(), LookoutStepSpeed, null, onLadder, faceTravel: true);
            lookoutPhase = LookoutPhase.ClimbDown;
        }
        lookoutLegIndex = 0;
        lookoutLegTime = 0f;
        lookoutExpected = transform.position;
        StartLookoutLeg();
    }

    void AddLookoutLeg(Vector3 from, Vector3 to, float speed, AnimationClip clip, Quaternion facing, bool faceTravel, float minSeconds = 0.05f)
    {
        lookoutLegs.Add(new LookoutLeg
        {
            from = from,
            to = to,
            duration = Mathf.Max(minSeconds, Vector3.Distance(from, to) / Mathf.Max(0.05f, speed)),
            clip = clip,
            faceTravel = faceTravel,
            facing = facing,
        });
    }

    /// <summary>A rung leg plays its clip with NPCAnimator paused; a walking leg hands the body back to NPCAnimator.</summary>
    void StartLookoutLeg()
    {
        LookoutLeg leg = lookoutLegs[lookoutLegIndex];
        bool rungs = Mathf.Abs(leg.to.y - leg.from.y) > 0.3f || leg.clip != null;
        SetLookoutClip(leg.clip, ClimbClipSpeed(leg));
        PauseLookoutAnimator(rungs);
    }

    float ClimbClipSpeed(LookoutLeg leg)
    {
        float vertical = Mathf.Abs(leg.to.y - leg.from.y);
        if (vertical < 0.3f) return 1f; // backing onto the ladder: the clip at its own pace
        return Mathf.Clamp(vertical / leg.duration / LookoutClipClimbSpeed, 0.5f, 2f);
    }

    void UpdateLookoutClimb()
    {
        // Moved by something else (time skip, load, a script): the climb is over, the body lives where it was put.
        if (lookoutLadder == null || Vector3.Distance(transform.position, lookoutExpected) > LookoutStrayDistance)
        {
            StopLookoutBody();
            EndLookout(placeAtFoot: false);
            return;
        }
        if (movement.HasDestination) movement.ClearDestination();
        LookoutLeg leg = lookoutLegs[lookoutLegIndex];

        // A talk (the traveller at the foot, or up on the deck): holds where it is, on the rungs holding on.
        if (movement.IsInDialogue)
        {
            AnimationClip hold = NPCChoreLibrary.ClimbIdle;
            if (leg.clip != null) SetLookoutClip(hold != null ? hold : leg.clip, 1f);
            return;
        }
        if (leg.clip != null && lookoutOverlay != null && lookoutOverlay.Clip != leg.clip) SetLookoutClip(leg.clip, ClimbClipSpeed(leg));

        lookoutLegTime += Time.deltaTime;
        float k = Mathf.Clamp01(lookoutLegTime / leg.duration);
        Vector3 feet = Vector3.Lerp(leg.from, leg.to, k);
        Quaternion heading = leg.facing;
        if (leg.faceTravel)
        {
            Vector3 travel = leg.to - leg.from;
            travel.y = 0f;
            if (travel.sqrMagnitude > 1e-4f) heading = Quaternion.LookRotation(travel.normalized);
        }
        Quaternion rotation = leg.clip != null ? heading
            : Quaternion.Slerp(transform.rotation, heading, 1f - Mathf.Exp(-LookoutTurnRate * Time.deltaTime));
        MoveLookoutFeet(feet, rotation);
        if (k < 1f) return;

        lookoutLegTime = 0f;
        if (++lookoutLegIndex < lookoutLegs.Count) { StartLookoutLeg(); return; }

        // Arrived.
        StopLookoutBody();
        if (lookoutPhase == LookoutPhase.ClimbUp)
        {
            PlaceFeetAt(leg.to, transform.rotation);
            lookoutExpected = transform.position;
            lookoutPhase = LookoutPhase.Posted;
            lookoutNextCheck = Time.time + LookoutCheckInterval;
            LookoutPost(out Quaternion facing);
            lookRotation = facing;
            nextLookTime = Time.time + Random.Range(4f, 9f);
            LogLookout("posté en haut");
        }
        else
        {
            LogLookout("redescendu");
            EndLookout(placeAtFoot: true);
        }
    }

    /// <summary>Root at <paramref name="feet"/> (kinematic body, no interpolation while climbing), body and model in step.</summary>
    void MoveLookoutFeet(Vector3 feet, Quaternion rotation)
    {
        Vector3 root = feet + Vector3.up * lookoutFeetOffset;
        Rigidbody rb = GetComponent<Rigidbody>();
        if (rb != null)
        {
            rb.position = root;
            rb.rotation = rotation;
        }
        transform.SetPositionAndRotation(root, rotation);
        lookoutExpected = root;
    }

    void SetLookoutClip(AnimationClip clip, float speed)
    {
        if (clip == null)
        {
            if (lookoutOverlay != null) lookoutOverlay.Stop();
            return;
        }
        if (lookoutOverlay == null) lookoutOverlay = NPCClipOverlay.On(animator != null ? animator.GetComponent<Animator>() : GetComponentInChildren<Animator>());
        if (lookoutOverlay != null) lookoutOverlay.Play(clip, speed);
    }

    /// <summary>NPCAnimator off on the rungs: it would turn the body to a talker and play the walk from the climb's drift.</summary>
    void PauseLookoutAnimator(bool pause)
    {
        if (pause && lookoutPausedAnimator == null && animator != null && animator.enabled)
        {
            animator.enabled = false;
            lookoutPausedAnimator = animator;
        }
        else if (!pause && lookoutPausedAnimator != null)
        {
            lookoutPausedAnimator.enabled = true;
            lookoutPausedAnimator.Teleported(); // no fake speed from the moves made while it was off
            lookoutPausedAnimator = null;
        }
    }

    /// <summary>Clip off, NPCAnimator back (end of a climb, or the climb abandoned).</summary>
    void StopLookoutBody()
    {
        SetLookoutClip(null, 1f);
        PauseLookoutAnimator(false);
    }

    // ───────────────────────── On the deck ─────────────────────────

    void UpdateLookoutPost()
    {
        if (lookoutLadder == null || WorldRouteGraph.FlatDistance(transform.position, LookoutPostPoint()) > LookoutStrayDistance)
        {
            StopLookoutBody();
            FreezeForPost(false);
            EndLookout(placeAtFoot: false);
            return;
        }
        if (movement.HasDestination) movement.ClearDestination();
        if (movement.IsInDialogue)
        {
            SetLookoutClip(null, 1f);                // the traveller came up to talk: faces them (NPCAnimator), talk state
            return;
        }
        SetLookoutClip(NPCChoreLibrary.Lookout, 1f); // a hand over the eyes, scanning around
        LookAround();                                // slow turns on the spot, looking out
        if (Time.time < lookoutNextCheck) return;
        lookoutNextCheck = Time.time + LookoutCheckInterval;
        if (OnDuty()) return;

        // End of the shift (or night, wounded, quest-bound): down the ladder.
        BeginLookoutClimb(up: false);
        LogLookout("descend");
    }

    /// <summary>Back to the ordinary day: at the foot of the ladder if asked, claim released, a new decision soon.</summary>
    void EndLookout(bool placeAtFoot)
    {
        if (placeAtFoot && lookoutLadder != null)
            PlaceFeetAt(LookoutFoot(), Quaternion.LookRotation(LookoutFlat(lookoutLadder.OutwardWorld, Vector3.forward)));
        FreezeForPost(false);
        StopLookoutBody();
        if (lookoutLadder != null && LookoutClaims.TryGetValue(lookoutLadder, out NPCRoutine owner) && owner == this)
            LookoutClaims.Remove(lookoutLadder);
        lookoutLadder = null;
        lookoutPhase = LookoutPhase.None;
        lookoutLegs.Clear();
        lookoutCooldownUntil = Time.time + LookoutCooldown;
        if (movement.HasDestination) movement.ClearDestination();
        Enter(State.Idle);
        nextDecisionTime = Time.time + 0.5f;
        AfterNightLookout();   // the night watch's climb: the morning or the end of the shift (NPCRoutine.NightWatch.cs)
        AfterDayLookout();     // the day watch's climb: the end of the session (NPCRoutine.DayWatch.cs)
    }

    /// <summary>Kinematic, without interpolation (the climb sets the root each frame), from the foot of the ladder back to it.</summary>
    void FreezeForPost(bool freeze)
    {
        Rigidbody rb = GetComponent<Rigidbody>();
        if (rb == null) return;
        if (freeze && !lookoutFroze)
        {
            lookoutWasKinematic = rb.isKinematic;
            lookoutInterpolation = rb.interpolation;
            if (!rb.isKinematic) rb.linearVelocity = Vector3.zero;
            rb.isKinematic = true;
            rb.interpolation = RigidbodyInterpolation.None;
            lookoutFroze = true;
        }
        else if (!freeze && lookoutFroze)
        {
            rb.isKinematic = lookoutWasKinematic;
            rb.interpolation = lookoutInterpolation;
            lookoutFroze = false;
        }
    }

    /// <summary>Feet on the ground in front of the rails.</summary>
    Vector3 LookoutFoot()
    {
        Vector3 p = lookoutLadder.BottomWorld + LookoutFlat(lookoutLadder.OutwardWorld, Vector3.forward) * (Ladder.StandOff + LookoutFootOut);
        p.y = GroundYUnder(p);
        return p;
    }

    Vector3 LookoutPostPoint() => LookoutPost(out _) + Vector3.up * lookoutFeetOffset;

    /// <summary>Feet on the deck, a step in from the top of the ladder (away from the rail opening), facing out.</summary>
    Vector3 LookoutPost(out Quaternion facing)
    {
        Vector3 exit = lookoutLadder.ExitWorld;
        Transform tower = lookoutLadder.transform.parent != null ? lookoutLadder.transform.parent : lookoutLadder.transform;
        Vector3 inward = tower.position - exit;
        inward.y = 0f;
        Vector3 post = exit + Vector3.ClampMagnitude(inward, LookoutPostInward);
        Vector3 outward = LookoutFlat(-inward, lookoutLadder.OutwardWorld);
        facing = Quaternion.LookRotation(Quaternion.Euler(0f, Random.Range(-60f, 60f), 0f) * LookoutFlat(outward, Vector3.forward));
        return post;
    }

    static Vector3 LookoutFlat(Vector3 v, Vector3 fallback)
    {
        v.y = 0f;
        if (v.sqrMagnitude < 1e-4f) { v = fallback; v.y = 0f; }
        return v.sqrMagnitude < 1e-4f ? Vector3.forward : v.normalized;
    }

    void LogLookout(string what)
    {
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {name} (guetteur) : {what}" + (lookoutLadder != null ? $" ({lookoutLadder.transform.root.name})" : ""));
    }
}
