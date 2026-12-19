using UnityEngine;

/// <summary>
/// The villager's own night watch (<see cref="HamletNightWatch"/> picks who and which shift):
///   - first watch: the evening vigil goes on for it after the others' bedtime, until midnight (<see cref="VigilGoesOn"/>);
///   - second watch: it goes to bed after the vigil as usual; at midnight it gets up (indoors: out at its door; lying by
///     the fire or in the tent: it stands up) and goes back to the fire as for a vigil;
///   - at its post, once the others are in bed: a guard stands (its spear in hand, NPCRoutine.Arms.cs), a hunter stays
///     seated; with a watchtower near the fire (<see cref="HamletNightWatch.TowerReachMeters"/>) it climbs it and watches
///     from the deck (NPCRoutine.Lookout.cs, the night lookout), farther;
///   - the morning after the second watch: back home and in until <see cref="HamletNightWatch.MorningRestUntilHour"/>
///     (homeless: lying by the fire), so that it does not wear out (NPCNeeds: energy back asleep);
///   - a time skip landing in its shift puts it at the fire (the vigil spot), in its morning rest: indoors.
/// Hooks: NPCRoutine.Update (<see cref="UpdateNightWatch"/>, <see cref="UpdateShelteredWatch"/>), Night.cs
/// (VigilGoesOn, CanRiseForDefence, WakeUp), TimeSkip.cs, Lookout.cs (night lookout), Needs.cs (sleep of the rest).
/// Not saved: the shifts are drawn again from the night.
/// </summary>
public partial class NPCRoutine
{
    const float WatchCheckSeconds = 1f;
    const float WatchRetrySeconds = 30f;     // a failed walk to the post or the tower is not retried sooner
    const float TowerRetrySeconds = 90f;

    int watchShiftCached;
    float watchShiftCheckTime = float.NegativeInfinity;
    float watchRetryTime, towerRetryTime;
    bool nightLookout;                       // the lookout climb is the night watch's (NPCRoutine.Lookout.cs)
    bool morningRest, morningRestWalking;
    int morningRestNight = int.MinValue;     // night whose morning rest was taken (not twice)

    /// <summary>The shift this villager keeps now (1 first, 2 second, 0 none), by the clock; re-read once a second.</summary>
    int WatchShiftNow()
    {
        if (!errandsEnabled || GameClock.Instance == null) return 0;
        if (Time.time - watchShiftCheckTime < WatchCheckSeconds) return watchShiftCached;
        watchShiftCheckTime = Time.time;
        return watchShiftCached = HamletNightWatch.ShiftAt(this, GameClock.Instance.TotalMinutes);
    }

    /// <summary>Its shift now, at night, free to keep it (not quest-bound, not hurt).</summary>
    bool WatchDutyNow()
    {
        if (WatchShiftNow() == 0 || !IsNight() || IsQuestBound()) return false;
        return Needs == null || !Needs.IsWounded;
    }

    /// <summary>The vigil goes on past bedtime for the watcher, at its own hamlet's fire.</summary>
    bool WatchVigilHolds() => nightHamlet != null && nightHamlet == HomeHamlet && WatchDutyNow();

    /// <summary>Awake at its post for the night watch: at the fire (the vigil) or up the hamlet's watchtower.</summary>
    public bool OnNightWatch =>
        started && !sheltered && WatchShiftNow() != 0 && nightFlag
        && (inVigil || (nightLookout && lookoutPhase != LookoutPhase.None));

    /// <summary>Watching from a watchtower's deck (sees farther).</summary>
    public bool WatchesFromTower => (nightLookout || dayLookout) && lookoutPhase == LookoutPhase.Posted;   // day: NPCRoutine.DayWatch.cs

    /// <summary>The others are in bed: the watch proper (first watch past its usual bedtime, or the second watch).</summary>
    bool WatchProper()
    {
        int shift = WatchShiftNow();
        if (shift == 2) return true;
        if (shift != 1 || GameClock.Instance == null) return false;
        float h = GameClock.Instance.HourOfDay;
        return bedHour >= 0f && (h >= bedHour || h < 12f);
    }

    /// <summary>
    /// Every frame (NPCRoutine.Update, after the alarm): the morning rest, getting up at midnight for the second watch,
    /// the watch proper at the fire (a guard stands), the climb up the hamlet's tower. True when it handled the frame.
    /// </summary>
    bool UpdateNightWatch()
    {
        if (!errandsEnabled || !started) return false;
        if (UpdateHiding()) return true;   // by day: running home from a beast the day watch called out (NPCRoutine.Hide.cs)
        if (UpdateMorningRest()) return true;
        if (!IsNight()) return false;

        if (Current == State.Rest && !inVigil && WatchDutyNow() && Time.time >= watchRetryTime)
        {
            // Asleep by the fire or in the tent: up for its watch.
            watchRetryTime = Time.time + WatchRetrySeconds;
            LogWatch("se lève pour son quart");
            StartNight();
            return true;
        }

        if (Current != State.Rest || !inVigil || !WatchProper() || !VigilGoesOn()) return false;
        if (Time.time >= towerRetryTime && TryStartNightLookout()) return true;
        if (!IsGuardForWatch()) return false;   // a hunter keeps watch seated (the vigil goes on)
        if (Posed)
        {
            // A guard stands up by the fire, its spear in hand (NPCRoutine.Arms.cs).
            ReleaseSeat();
            SetPose(BodyPose.Stand);
            SetAttention(null, false);
            LogWatch("debout au feu, de garde");
        }
        LookAround();
        return true;
    }

    /// <summary>
    /// Indoors (NPCRoutine.Update, before the morning): kept in for its morning rest, or out at its door at midnight for
    /// the second watch. True when it handled the frame.
    /// </summary>
    bool UpdateShelteredWatch()
    {
        if (!errandsEnabled || !started) return false;
        if (!IsNight()) return MorningRestHolds() || UpdateHideShelter();   // NPCRoutine.Hide.cs: in until the alarm passes
        hiding = false;   // hid till nightfall: an ordinary night indoors now
        if (!WatchDutyNow() || Time.time < watchRetryTime) return false;
        watchRetryTime = Time.time + WatchRetrySeconds;
        RestoreFromShelter();
        if (myHome != null)
        {
            Vector3 facing = myHome.DoorFacing * Vector3.forward;
            facing.y = 0f;
            if (facing.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(facing);
        }
        LogWatch("sort pour son quart de minuit");
        Enter(State.Idle);
        StartNight();   // the watch keeps the vigil on (VigilGoesOn): to a seat by the fire
        return true;
    }

    // ───────────────────────── The watchtower ─────────────────────────

    /// <summary>The hamlet's watchtower: a tall ladder whose foot is near the fire, free. Up it for the night watch.</summary>
    bool TryStartNightLookout()
    {
        towerRetryTime = Time.time + TowerRetrySeconds;
        NPCHamlet hamlet = HomeHamlet;
        if (hamlet == null || lookoutPhase != LookoutPhase.None) return false;
        Vector3 centre = HamletThreats.Center(hamlet);
        Ladder best = null;
        float bestDistance = HamletNightWatch.TowerReachMeters;
        foreach (Ladder l in Ladder.All)
        {
            if (l == null || !l.isActiveAndEnabled || l.Length < LookoutMinLadderLength) continue;
            if (LookoutClaims.TryGetValue(l, out NPCRoutine owner) && owner != null && owner != this
                && owner.isActiveAndEnabled && owner.lookoutLadder == l) continue;
            float d = WorldRouteGraph.FlatDistance(l.BottomWorld, centre);
            if (d < bestDistance) { bestDistance = d; best = l; }
        }
        if (best == null) return false;
        AbandonVigil();        // up from the fire: the seat goes back
        Enter(State.Idle);     // awake, standing (not « resting »: neither asleep for the alarm nor for the needs)
        nightLookout = true;
        BeginLookoutWalk(best);
        LogWatch("monte à la tour de guet pour la nuit");
        return true;
    }

    /// <summary>The night lookout is over (NPCRoutine.Lookout.cs EndLookout): the morning comes, or the shift ended.</summary>
    void AfterNightLookout()
    {
        if (!nightLookout) return;
        nightLookout = false;
        towerRetryTime = Time.time + TowerRetrySeconds;
        if (!IsNight()) WakeUp();   // the night ends up there: the usual morning (and the rest of the second watcher)
    }

    // ───────────────────────── Morning rest ─────────────────────────

    /// <summary>WakeUp: the second watcher of the night that ends goes back in for its morning rest.</summary>
    void BeginMorningRest()
    {
        if (!errandsEnabled || GameClock.Instance == null || IsQuestBound()) return;
        float now = GameClock.Instance.TotalMinutes;
        int night = HamletNightWatch.NightOf(now);
        if (night == morningRestNight || !HamletNightWatch.OwesMorningRest(this, now)) return;
        morningRestNight = night;
        morningRest = true;
        morningRestWalking = false;
        LogWatch("rentre dormir après son quart");
        if (myHome != null && StartTravel(Errand.Home, myHome.Door, homeZone, walkSpeed, State.Travel)) { morningRestWalking = true; return; }
        LieForMorningRest();
    }

    /// <summary>The rest goes on (by day, before <see cref="HamletNightWatch.MorningRestUntilHour"/>).</summary>
    bool MorningRestHolds()
    {
        if (!morningRest) return false;
        if (GameClock.Instance != null && GameClock.Instance.HourOfDay < HamletNightWatch.MorningRestUntilHour
            && GameClock.Instance.HourOfDay >= 3f) return true;
        morningRest = morningRestWalking = false;
        LogWatch("fin du repos du matin");
        return false;   // the sheltered branch then leaves the house (LeaveShelter: WakeUp, the day)
    }

    /// <summary>By day: the walk home for the rest, then in; lying by the fire without a house. True while resting.</summary>
    bool UpdateMorningRest()
    {
        if (!morningRest) return false;
        if (!MorningRestHolds())
        {
            if (Current == State.Rest) { SetPose(BodyPose.Stand); Enter(State.Idle); }
            return false;
        }
        if (morningRestWalking)
        {
            if (Current != State.Travel) { morningRestWalking = false; LieForMorningRest(); return true; }   // cut (talk, flight)
            if (movement.HasDestination) return true;
            morningRestWalking = false;
            if (myHome != null && WorldRouteGraph.FlatDistance(transform.position, myHome.Door) <= 3f) { EnterShelter(); return true; }
            LieForMorningRest();
            return true;
        }
        if (Current != State.Rest) LieForMorningRest();
        return true;
    }

    void LieForMorningRest()
    {
        movement.ClearDestination();
        Enter(State.Rest);
        SetPose(BodyPose.Lie);
    }

    /// <summary>Lying outside for its morning rest (NeedsModel: asleep by the fire).</summary>
    bool RestingOutsideInMorning => morningRest && !morningRestWalking && Current == State.Rest;

    /// <summary>Time skip landing by day in its morning rest: indoors (or lying by the fire). True when placed.</summary>
    bool SnapToMorningRest()
    {
        if (GameClock.Instance == null) return false;
        float now = GameClock.Instance.TotalMinutes;
        if (!HamletNightWatch.OwesMorningRest(this, now) || GameClock.Instance.HourOfDay < 3f || IsQuestBound()) return false;
        morningRestNight = HamletNightWatch.NightOf(now);
        morningRest = true;
        morningRestWalking = false;
        if (Current == State.Sheltered) return true;
        if (Current == State.Away) RestoreFromShelter();
        if (myHome != null)
        {
            TeleportTo(myHome.Door);
            EnterShelter();
            return true;
        }
        LieForMorningRest();
        return true;
    }

    /// <summary>Time skip landing at night in its shift while indoors: out, to the fire (SnapToNight).</summary>
    bool WatchPullsOutOfShelter() => Current == State.Sheltered && WatchDutyNow();

    /// <summary>Time skip: a climb or a post up a tower ends where it is (the skip places the body afresh).</summary>
    void EndLookoutForSkip()
    {
        if (lookoutPhase == LookoutPhase.None) { nightLookout = false; return; }
        nightLookout = false;   // no WakeUp from AfterNightLookout: the skip places it
        StopLookoutBody();
        FreezeForPost(false);
        EndLookout(placeAtFoot: false);
    }

    // ───────────────────────── Helpers ─────────────────────────

    bool IsGuardForWatch()
    {
        NPC n = npc != null ? npc : GetComponent<NPC>();
        return n != null && NPCWorkplaces.TryGetWorkType(n.npcRole, out QuestZoneType type) && type == QuestZoneType.SecurityArea;
    }

    /// <summary>Debug overlay label while on watch or resting after it, else null.</summary>
    string NightWatchLabel()
    {
        if (morningRest) return "Repos après la veille";
        if (OnDayWatch) return DayWatchLabel();   // NPCRoutine.DayWatch.cs
        if (!OnNightWatch) return null;
        string shift = WatchShiftNow() == 2 ? "2e quart" : "1er quart";
        return WatchesFromTower ? $"Guet de nuit sur la tour ({shift})" : $"Veille de nuit au feu ({shift})";
    }

    void LogWatch(string what)
    {
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {name} (veilleur) : {what}");
    }
}
