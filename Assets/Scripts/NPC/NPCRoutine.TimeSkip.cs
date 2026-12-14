using UnityEngine;

/// <summary>
/// Time skip catch-up of <see cref="NPCRoutine"/> (SPEC_survie §1.1, order 200): the NPC
/// does not walk the skipped hours, it is placed where its routine puts it at the
/// arrival hour, then its day goes on from there:
///   - night: its night spot (<see cref="PickNightSpot"/>: its home's door and inside,
///     or the hamlet fire, or its home point), the hamlet lit as on a normal dusk;
///   - day: today's agenda (redrawn if the day changed), at its workplace, at the market
///     or at home; a planned friend visit is dropped.
/// A merchant on the road is left to <see cref="TravellingMerchant"/> (order 190).
/// During the lapse itself the routine takes no decision (see Update).
/// </summary>
public partial class NPCRoutine : ITimeSkipListener
{
    public int SkipOrder { get { return 200; } }

    public void OnTimeSkipped(TimeSkip skip)
    {
        if (!started || movement == null || GameClock.Instance == null) return;
        if (movement.RoutineSuspended) return;   // merchant on the road: TravellingMerchant places it

        LeaveChat();
        ReleaseWatch();
        SetAttention(null, false);
        if (movement.IsFleeing) movement.StopFleeing();
        movement.ClearDestination();
        travelFailures = 0;

        if (!errandsEnabled)
        {
            // A halted merchant keeps wandering around its village.
            Enter(State.Idle);
            return;
        }

        // Fresh night state from the refreshed daylight (no hysteresis carried over the jump).
        nightFlag = WorldDaylight.Night >= NightOnLevel;
        if (nightFlag) SnapToNight();
        else SnapToDay();
        nextDecisionTime = Time.time + Random.Range(0.5f, DecisionInterval * 2f);

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log("[NPC] " + name + " apres le saut de temps : " + Current + " / " + CurrentErrand + " (" + ZoneLabel(anchorZone) + ")");
    }

    void SnapToNight()
    {
        if (Current == State.Sheltered) return; // already in for the night
        Vector3 target = PickNightSpot();
        TeleportTo(target);
        travelErrand = Errand.Home;
        ArriveForNight(); // anchor, hamlet lit, indoors or resting outside
    }

    void SnapToDay()
    {
        if (Current == State.Sheltered || Current == State.Away) RestoreFromShelter();
        if (nightHamlet != null && nightHamlet.Lit == true) nightHamlet.SetLit(null);
        hasNightFocus = false;

        RefreshAgenda();
        if (CurrentErrand == Errand.VisitFriend) visitDone = true;
        Errand want = Wanted(IsQuestBound());
        if (want == Errand.VisitFriend) { visitDone = true; want = Errand.Home; }

        Vector3 spot;
        QuestZone zone;
        switch (want)
        {
            case Errand.Work:
                zone = workZone;
                spot = NPCWorkplaces.SpotIn(workZone);
                break;
            case Errand.Market:
                zone = marketZone;
                spot = NPCWorkplaces.SpotIn(marketZone);
                marketDone = true;
                errandEndTime = Time.time + Random.Range(marketStay.x, marketStay.y);
                break;
            default:
                want = Errand.Home;
                zone = homeZone;
                spot = home;
                break;
        }

        TeleportTo(spot);
        SetAnchor(transform.position, zone, want);
        Enter(State.Linger);
    }

    /// <summary>
    /// Feet on the ground (<see cref="GroundSnap"/>: ray cast, terrain fallback) at <paramref name="target"/>
    /// (home door, work or market spot) or in the nearest free, dry spot within 3 m; no velocity.
    /// </summary>
    void TeleportTo(Vector3 target)
    {
        Collider body = NPCHuntTarget.FindSolidCollider(transform);
        float feetOffset = FeetOffset(body);
        float radius, bodyHeight;
        GroundSnap.BodySize(body, out radius, out bodyHeight);

        Vector3 feet;
        if (!GroundSnap.FindSpot(target, radius, bodyHeight, transform, GroundSnap.DefaultSearchRadius, NPCMovement.IsDryPoint, out feet)
            && GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.LogWarning("[NPC] " + name + " : aucune place libre a 3 m de " + target + ", pose au sol sur la cible.");
        Vector3 p = feet + Vector3.up * (feetOffset + 0.05f);

        Rigidbody rb = GetComponent<Rigidbody>();
        if (rb != null)
        {
            if (!rb.isKinematic) rb.linearVelocity = Vector3.zero;
            rb.position = p;
        }
        transform.position = p;
    }

    /// <summary>Pivot height above the feet (bottom of the solid collider).</summary>
    float FeetOffset(Collider body)
    {
        if (body == null || !body.enabled) return 0f;
        return Mathf.Max(0f, transform.position.y - body.bounds.min.y);
    }
}
