using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Night life of <see cref="NPCRoutine"/>, with <see cref="WorldDaylight.Night"/> (DayNightCycle)
/// as the source of truth:
///   - at nightfall the NPC walks home: the door of its <see cref="NPCHome"/> (a free bed
///     claimed once, searched at run time near its home point), and goes in (hidden until
///     morning); without a free home, to the gathering point of the nearest
///     <see cref="NPCHamlet"/>, where it rests around the fire; else to its home point;
///   - the first NPC reaching its hamlet at dusk lights it (<see cref="NPCHamlet.SetLit"/>),
///     the first one up in the morning hands it back to daylight;
///   - walking in the dark, it carries a lantern (<see cref="NPCLanterns"/>, pooled lights);
///   - evening vigil: before its bedtime (a random hour between <see cref="BedHourMin"/> and
///     <see cref="BedHourMax"/>), an NPC of a hamlet first joins the fire: it sits on a free
///     <see cref="FireSeat"/> (stump: Sitting clips) or on the ground in the ring, and chats
///     with its neighbours (turns of talking / listening). At bedtime it gets up and goes in;
///     without a home it lies down by the fire. Morning: everybody stands up (WakeUp).
/// </summary>
public partial class NPCRoutine
{
    enum NightSpot { Outside, Home, Gathering }

    const float NightOnLevel = 0.55f;   // WorldDaylight.Night above this: night (go home)
    const float NightOffLevel = 0.3f;   // below this: morning (hysteresis)
    const float LanternLevel = 0.4f;    // lantern carried above this darkness
    const float HomeSearchRadius = 300f;
    const float HamletSearchRadius = 200f;
    const float GatheringRingMin = 2.2f;
    const float GatheringRingMax = 3.5f;
    const float BedHourMin = 21.5f;
    const float BedHourMax = 23.25f;
    const float SeatSearchRadius = 9f;
    const float VigilChatRadius = 6f;
    const float SeatArrivalRadius = 1.2f; // flat distance to the seat point that counts as arrived
    const float SeatArrivalHeight = 2f;
    const float FellThroughDepth = 3f;   // root this far under the terrain: fell through on the way
    const float FireBlockedSitRadius = 7f; // blocked this close to the fire: sits on the ground there
    static readonly Vector2 VigilTurnSeconds = new Vector2(4f, 11f);

    bool nightFlag;
    NightSpot nightSpot;
    NPCHome myHome;
    NPCHamlet nightHamlet;
    bool hasNightFocus;
    Vector3 nightFocus;

    // Evening vigil at the hamlet fire.
    bool inVigil;
    FireSeat vigilSeat;
    float bedHour = -1f;     // tonight's bedtime (game hour), -1 = not drawn yet
    float vigilTurnEnd;
    Vector3 restSpot;        // homeless: where it lies down after the vigil

    bool sheltered;
    bool rbWasKinematic;
    readonly List<Renderer> hiddenRenderers = new List<Renderer>();
    readonly List<Collider> hiddenColliders = new List<Collider>();
    readonly List<Behaviour> pausedBehaviours = new List<Behaviour>();
    Transform lanternHand;

    /// <summary>All running routines (lantern pool, map...).</summary>
    public static IReadOnlyList<NPCRoutine> Active => All;

    /// <summary>Walking in the dark: asks for a lantern (granted by <see cref="NPCLanterns"/> within its budget).</summary>
    public bool WantsLantern =>
        !sheltered && movement != null && movement.isActiveAndEnabled && IsWalkingSomewhere
        && !movement.IsInDialogue && WorldDaylight.Night >= LanternLevel;

    /// <summary>
    /// On the move: a destination of its own, or a travelling merchant on the road (it drives its
    /// body itself, NPCMovement has no destination then: no lantern was ever granted on the road).
    /// </summary>
    bool IsWalkingSomewhere
    {
        get
        {
            if (movement.HasDestination) return true;
            if (!movement.RoutineSuspended || movement.IsFleeing) return false;
            if (merchant == null) merchant = GetComponent<TravellingMerchant>();
            return merchant != null && merchant.IsOnRoad;
        }
    }

    TravellingMerchant merchant;

    /// <summary>Hand bone the lantern hangs from (null: held at a fixed offset). Right hand: the
    /// UAL Idle_Lantern_Loop pose (NPC LanternArm layer) raises the right arm.</summary>
    public Transform LanternHand
    {
        get
        {
            if (lanternHand == null && animator != null)
            {
                Animator body = animator.GetComponent<Animator>();
                if (body != null && body.isHuman) lanternHand = body.GetBoneTransform(HumanBodyBones.RightHand);
            }
            return lanternHand;
        }
    }

    /// <summary>Night with hysteresis on the darkness (no flicker at dusk).</summary>
    bool IsNight()
    {
        float night = WorldDaylight.Night;
        if (nightFlag) { if (night <= NightOffLevel) nightFlag = false; }
        else if (night >= NightOnLevel) nightFlag = true;
        return nightFlag;
    }

    /// <summary>Picks where to spend the night and walks there.</summary>
    void StartNight()
    {
        Vector3 target = PickNightSpot();
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {name} : nuit -> {nightSpot}" + (myHome != null ? $" ({myHome.name})" : ""));
        if (StartTravel(Errand.Home, target, homeZone, hurrySpeed, State.GoHome)) return;
        AbandonVigil();
        if (Current != State.Rest) Enter(State.Rest);
    }

    /// <summary>
    /// On the way to the vigil (GoHome). Returns true when it handled the frame:
    /// morning came (wakes up), bedtime came (straight home), or close enough to the seat
    /// (the stump's collider stops the walk short of the seat point: sits from there).
    /// </summary>
    bool UpdateVigilApproach()
    {
        if (!IsNight()) { WakeUp(); return true; }
        if (!VigilGoesOn()) { EndVigil(); return true; }
        if (transform.position.y < GroundYUnder(transform.position) - FellThroughDepth)
        {
            // Squeezed under the terrain on the way (seen once near the tripod): back on its spot, seated.
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
                Debug.LogWarning($"[NPC] {name} : sous le terrain (y = {transform.position.y:F1}), replace a la veillee.");
            movement.ClearDestination();
            TeleportTo(travelTarget);
            travelFailures = 0;
            ArriveForNight();
            return true;
        }
        bool blocked = !movement.HasDestination && movement.LastDestinationBlocked;
        if (blocked && WorldRouteGraph.FlatDistance(transform.position, nightFocus) <= FireBlockedSitRadius
            && Mathf.Abs(transform.position.y - nightFocus.y) <= SeatArrivalHeight)
        {
            // Blocked in the ring (stumps, neighbours): sits on the ground right there, no detour.
            ReleaseSeat();
            travelFailures = 0;
            ArriveForNight();
            return true;
        }
        if (vigilSeat == null) return false;
        Vector3 seat = vigilSeat.RootPoint(BodyScale());
        if (WorldRouteGraph.FlatDistance(transform.position, seat) > SeatArrivalRadius) return false;
        movement.ClearDestination();
        travelFailures = 0;
        ArriveForNight();
        return true;
    }

    /// <summary>Gave up reaching the fire: frees the seat, rests where it stands.</summary>
    void AbandonVigil()
    {
        if (!inVigil && vigilSeat == null) return;
        inVigil = false;
        ReleaseSeat();
        SetAttention(null, false);
        SetPose(BodyPose.Stand);
    }

    /// <summary>
    /// Where to spend the night: its home's door (a free bed claimed once), else the
    /// gathering point of the nearest hamlet (facing the fire), else its home point.
    /// Sets nightSpot / nightHamlet / nightFocus. Shared by dusk and the time skip.
    /// </summary>
    Vector3 PickNightSpot()
    {
        LeaveChat();
        ReleaseWatch();
        Vector3 target = home;
        nightSpot = NightSpot.Outside;
        nightHamlet = null;
        hasNightFocus = false;

        if (errandsEnabled && !IsQuestBound())
        {
            if (myHome == null)
            {
                NPCHome free = NPCHome.FindFree(home, homeZone != null ? homeZone.zoneName : null, HomeSearchRadius);
                if (free != null && free.Claim(gameObject)) myHome = free;
            }
            if (myHome != null)
            {
                nightSpot = NightSpot.Home;
                nightHamlet = myHome.Hamlet;
                target = myHome.Door;
            }
            else
            {
                NPCHamlet hamlet = NPCHamlet.Nearest(home);
                if (hamlet != null && WorldRouteGraph.FlatDistance(hamlet.GatheringPoint, home) <= HamletSearchRadius)
                {
                    nightSpot = NightSpot.Gathering;
                    nightHamlet = hamlet;
                    Vector2 ring = Random.insideUnitCircle.normalized * Random.Range(GatheringRingMin, GatheringRingMax);
                    target = NPCTravel.DryPointNear(hamlet.GatheringPoint + new Vector3(ring.x, 0f, ring.y), 0.5f);
                    nightFocus = hamlet.Campfire != null ? hamlet.Campfire.transform.position : hamlet.GatheringPoint;
                    hasNightFocus = true;
                }
            }
            restSpot = target;
            if (nightHamlet != null && VigilGoesOn()) target = PickVigilSpot();
        }
        return target;
    }

    /// <summary>The evening is still young and the hamlet fire has wood (none left: everyone goes to bed).</summary>
    bool VigilGoesOn() => BeforeBedtime() && HamletStores.FireCanBurn(nightHamlet);

    /// <summary>Tonight's bedtime drawn once per night; true while the evening is still young.</summary>
    bool BeforeBedtime()
    {
        if (GameClock.Instance == null) return false;
        if (bedHour < 0f) bedHour = Random.Range(BedHourMin, BedHourMax);
        float h = GameClock.Instance.HourOfDay;
        return h >= 12f && h < bedHour; // after midnight / before noon: past bedtime
    }

    /// <summary>A seat by the hamlet fire (claimed), else a spot in the ring; sets the vigil state.</summary>
    Vector3 PickVigilSpot()
    {
        Vector3 fire = nightHamlet.Campfire != null ? nightHamlet.Campfire.transform.position : nightHamlet.GatheringPoint;
        ReleaseSeat();
        vigilSeat = FireSeat.ClaimNear(nightHamlet.GatheringPoint, SeatSearchRadius, gameObject);
        Vector3 spot;
        if (vigilSeat != null) spot = vigilSeat.ApproachPoint(BodyScale()); // from outside the ring

        else
        {
            Vector2 ring = Random.insideUnitCircle.normalized * Random.Range(GatheringRingMin, GatheringRingMax);
            spot = NPCTravel.DryPointNear(nightHamlet.GatheringPoint + new Vector3(ring.x, 0f, ring.y), 0.5f);
        }
        inVigil = true;
        nightFocus = fire;
        hasNightFocus = true;
        return spot;
    }

    float BodyScale()
    {
        return animator != null ? Mathf.Max(0.01f, animator.transform.lossyScale.y) : 1f;
    }

    void ReleaseSeat()
    {
        if (vigilSeat != null) vigilSeat.Release(gameObject);
        vigilSeat = null;
    }

    /// <summary>Sitting at the vigil, at a meal or for a nap: a dialogue with the player does not stand it up.</summary>
    bool SeatedForTalk()
    {
        if (animator == null) return false;
        BodyPose p = animator.Pose;
        if (p != BodyPose.SitSeat && p != BodyPose.SitGround) return false;
        return Current == State.Rest || Current == State.Linger;
    }

    void SetPose(BodyPose pose, float seatHeight = 0f)
    {
        if (animator != null) animator.SetPose(pose, seatHeight);
        Rigidbody rb = GetComponent<Rigidbody>();
        if (rb == null || sheltered) return;
        // Seated or lying: the body is not pushed off the stump by its own capsule.
        bool still = pose != BodyPose.Stand;
        if (still && !poseFrozeBody) { rbWasKinematicPose = rb.isKinematic; rb.isKinematic = true; poseFrozeBody = true; }
        else if (!still && poseFrozeBody) { rb.isKinematic = rbWasKinematicPose; poseFrozeBody = false; }
    }

    bool poseFrozeBody;
    bool rbWasKinematicPose;

    /// <summary>Arrived at the fire for the vigil: on the seat (snapped), or on the ground.</summary>
    void SitForVigil()
    {
        if (vigilSeat != null && vigilSeat.IsFree == false && vigilSeat.Occupant == gameObject)
        {
            Vector3 p = vigilSeat.RootPoint(BodyScale());
            float groundY = GroundYUnder(p);
            SetPose(vigilSeat.Pose, vigilSeat.HeightAbove(groundY)); // kinematic before the snap
            PlaceFeetAt(new Vector3(p.x, groundY, p.z), vigilSeat.Facing);
        }
        else
        {
            Vector3 here = transform.position;
            float groundY = GroundYUnder(here);
            SetPose(BodyPose.SitGround);
            PlaceFeetAt(new Vector3(here.x, groundY, here.z), transform.rotation);
            FaceTowards(nightFocus);
        }
        vigilTurnEnd = Time.time + Random.Range(0.5f, 3f);
        TakeSupperAtFire(); // NPCRoutine.Needs.cs
    }

    /// <summary>
    /// Ground under a fire seat: the terrain, not the highest collider. The cook tripod's
    /// non-convex mesh collider (legs, pot, stumps) let a time-skip drop or a shove leave the
    /// root up to 1.5 m above the ring; seats are always on the bare ground of the hamlet.
    /// </summary>
    float GroundYUnder(Vector3 p)
    {
        float y;
        if (GroundSnap.TryTerrainHeight(p, out y)) return y;
        return animator != null ? animator.transform.position.y : transform.position.y;
    }

    /// <summary>Puts the feet at <paramref name="feet"/> (root lifted by its usual feet offset), body and model in step.</summary>
    void PlaceFeetAt(Vector3 feet, Quaternion rotation)
    {
        float feetOffset = FeetOffset(NPCHuntTarget.FindSolidCollider(transform));
        Vector3 root = feet + Vector3.up * feetOffset;
        Rigidbody rb = GetComponent<Rigidbody>();
        if (rb != null)
        {
            if (!rb.isKinematic) rb.linearVelocity = Vector3.zero;
            rb.position = root;
            rb.rotation = rotation;
        }
        transform.SetPositionAndRotation(root, rotation);
        if (animator != null) animator.Teleported();
    }

    /// <summary>Vigil life: turns of talking and listening with the nearest neighbour at the fire.</summary>
    void UpdateVigil()
    {
        if (Time.time < vigilTurnEnd) return;
        vigilTurnEnd = Time.time + Random.Range(VigilTurnSeconds.x, VigilTurnSeconds.y);
        NPCRoutine mate = NearestVigilMate();
        if (mate == null) { SetAttention(null, false); return; }
        SetAttention(mate.transform, Random.value < 0.45f);
    }

    NPCRoutine NearestVigilMate()
    {
        NPCRoutine best = null;
        float bd = VigilChatRadius * VigilChatRadius;
        foreach (NPCRoutine other in All)
        {
            if (other == this || !other.inVigil || other.Current != State.Rest || other.nightHamlet != nightHamlet) continue;
            float d = (other.transform.position - transform.position).sqrMagnitude;
            if (d < bd) { bd = d; best = other; }
        }
        return best;
    }

    /// <summary>Bedtime: up from the fire, home and in; homeless, lies down in the ring.</summary>
    void EndVigil()
    {
        inVigil = false;
        ReleaseSeat();
        SetAttention(null, false);
        SetPose(BodyPose.Stand);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {name} : fin de veillee ({bedHour:F1} h) -> {nightSpot}");
        if (nightSpot == NightSpot.Home && myHome != null)
        {
            if (StartTravel(Errand.Home, myHome.Door, homeZone, walkSpeed, State.GoHome)) return;
            EnterShelter();
            return;
        }
        if ((restSpot - transform.position).sqrMagnitude > 1f && StartTravel(Errand.Home, restSpot, homeZone, walkSpeed, State.GoHome)) return;
        LieDown();
    }

    /// <summary>Leaving the night rest for anything else (dialogue, time skip, morning): standing, seat freed.</summary>
    void ClearNightPose()
    {
        if (inVigil || vigilSeat != null || poseFrozeBody || (animator != null && animator.Pose != BodyPose.Stand))
        {
            inVigil = false;
            ReleaseSeat();
            SetPose(BodyPose.Stand);
        }
        if (!nightFlag) bedHour = -1f;
    }

    void LieDown()
    {
        if (nightSpot == NightSpot.Gathering) SetPose(BodyPose.Lie);
        else SetPose(BodyPose.Stand);
    }

    /// <summary>Reached its night spot: lights the hamlet if still dark, goes in or rests outside.</summary>
    void ArriveForNight()
    {
        SetAnchor(transform.position, homeZone, Errand.Home);
        if (nightHamlet != null && nightHamlet.Lit != true) nightHamlet.SetLit(true);
        if (inVigil)
        {
            Enter(State.Rest);
            SitForVigil();
            return;
        }
        TakeSupperForNight(); // no vigil tonight (NPCRoutine.Needs.cs); already eaten at the fire: no-op
        if (nightSpot == NightSpot.Home) EnterShelter();
        else
        {
            Enter(State.Rest);
            LieDown();
        }
    }

    void UpdateRest()
    {
        if (!IsNight()) { WakeUp(); return; }
        if (UpdateStranded()) return; // NPCRoutine.Stranded.cs
        if (inVigil)
        {
            if (!VigilGoesOn()) { EndVigil(); return; }
            UpdateVigil();
            if (vigilSeat == null && hasNightFocus && animator != null && animator.Pose == BodyPose.SitGround) FaceTowards(nightFocus);
            return;
        }
        if (hasNightFocus) FaceTowards(nightFocus);
        else LookAround();
    }

    /// <summary>Morning: the hamlet goes back to daylight lighting, the day starts.</summary>
    void WakeUp()
    {
        if (nightHamlet != null && nightHamlet.Lit == true) nightHamlet.SetLit(null);
        hasNightFocus = false;
        inVigil = false;
        bedHour = -1f;
        ClearStrand();
        ReleaseSeat();
        SetAttention(null, false);
        SetPose(BodyPose.Stand);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {name} : reveil");
        Enter(State.Idle);
        TakeBreakfast(); // NPCRoutine.Needs.cs
        nextDecisionTime = Time.time + Random.Range(0.5f, 6f); // not the whole village at once
    }

    // ───────────────────────── Indoors ─────────────────────────

    /// <summary>Goes in: hidden, no collisions, no physics, paused body until morning.</summary>
    void EnterShelter()
    {
        movement.ClearDestination();
        if (myHome != null)
        {
            Vector3 facing = myHome.DoorFacing * Vector3.forward;
            facing.y = 0f;
            if (facing.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(-facing); // back to the door
        }
        HideBody();
        Current = State.Sheltered;
    }

    /// <summary>Hidden, no collisions, no physics, paused body (indoors, or out hunting): undone by <see cref="RestoreFromShelter"/>.</summary>
    void HideBody()
    {
        movement.ClearDestination();
        hiddenRenderers.Clear();
        foreach (Renderer r in GetComponentsInChildren<Renderer>())
            if (r.enabled) { r.enabled = false; hiddenRenderers.Add(r); }
        hiddenColliders.Clear();
        foreach (Collider c in GetComponentsInChildren<Collider>())
            if (c.enabled) { c.enabled = false; hiddenColliders.Add(c); }
        pausedBehaviours.Clear();
        PauseAll<NPCMovement>();
        PauseAll<NPCThreatResponse>();
        PauseAll<HuntTarget>();
        PauseAll<NPCAnimator>();
        PauseAll<Animator>();
        PauseAll<NPCNameDisplay>();

        Rigidbody rb = GetComponent<Rigidbody>();
        if (rb != null)
        {
            rbWasKinematic = rb.isKinematic;
            if (!rb.isKinematic) rb.linearVelocity = Vector3.zero;
            rb.isKinematic = true;
        }
        sheltered = true;
    }

    void PauseAll<T>() where T : Behaviour
    {
        foreach (T b in GetComponentsInChildren<T>())
            if (b.enabled) { b.enabled = false; pausedBehaviours.Add(b); }
    }

    /// <summary>Comes out at the door, as it went in.</summary>
    void LeaveShelter()
    {
        RestoreFromShelter();
        if (myHome != null)
        {
            Vector3 facing = myHome.DoorFacing * Vector3.forward;
            facing.y = 0f;
            if (facing.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(facing);
        }
        WakeUp();
    }

    void RestoreFromShelter()
    {
        if (!sheltered) return;
        sheltered = false;
        foreach (Renderer r in hiddenRenderers) if (r != null) r.enabled = true;
        foreach (Collider c in hiddenColliders) if (c != null) c.enabled = true;
        foreach (Behaviour b in pausedBehaviours) if (b != null) b.enabled = true;
        hiddenRenderers.Clear();
        hiddenColliders.Clear();
        pausedBehaviours.Clear();
        Rigidbody rb = GetComponent<Rigidbody>();
        if (rb != null) rb.isKinematic = rbWasKinematic;
    }

    void ReleaseHome()
    {
        ReleaseSeat();
        if (myHome != null) myHome.Release(gameObject);
        myHome = null;
    }
}
