using UnityEngine;

/// <summary>
/// The woodcutter's real day (SPEC_bucheronnage §1-4): the « Woodcut » chore becomes a felling cycle when the
/// hamlet needs wood (<see cref="LumberWorld.TryStartJob"/>: firewood under its level, daily quota):
///   1. chop: bouts of axe work beside a reserved tree (the usual chore bouts and pauses, the chopping clip, a
///      blow sound per swing); the work done is the game time chopped (<see cref="LumberWorld.AddChop"/>);
///   2. fall: when the cut is through, the woodcutter warns anyone standing in the fall line and waits, then
///      fells (<see cref="LumberWorld.TryFell"/>) and watches it come down;
///   3. buck: bouts beside the lying trunk until it is cut into billets (<see cref="LumberWorld.AddBuck"/>);
///   4. carry: one billet at a time on the shoulder (<see cref="ShoulderCarry"/>), slower, to the hamlet's woodpile
///      (else its fire), where it goes into the stores (<see cref="LumberWorld.DeliverBillet"/> → HamletStores.Add);
///      then back for the next billet, then maybe another tree.
/// The chore yield of a lumber bout is not paid by ChoreYield: the wood arrives with the billets. Stores full or
/// no suitable tree: the old forest-edge chore as before. The job lives in the world (<see cref="LumberWorld"/>,
/// saved): after a load, a new day or an interruption, the woodcutter picks it up where it was. Interrupted while
/// carrying (evening, a quest, fear), the billet is put down where it is (or delivered when the woodpile is close).
/// Hooks in NPCRoutine.Chores.cs: PickChoreSpot, DecideChore, ArriveAtChore, EndChoreBout, LateUpdate, DropChore,
/// DescribeChore (one line each).
/// Time skip: <see cref="LumberSkip"/> (called by LumberWorld, before the routines are placed) fells abstractly during
/// the skipped working hours; a job finished meanwhile is noticed by <see cref="LumberTick"/>, which moves on.
/// </summary>
public partial class NPCRoutine
{
    const float LumberCarryPace = 0.8f;        // walk speed factor with a billet on the shoulder
    const float LumberPauseSeconds = 1.2f;     // picking up / putting down a billet
    const float LumberWatchFallSeconds = 6f;   // watches the tree come down before walking to it
    const float WoodpileSearch = 90f;          // a woodpile this close to home is where the billets go (m)
    const float AbandonDeliverDistance = 25f;  // interrupted this close to the woodpile: delivered anyway
    const float ChopBlowSeconds = 0.97f;       // TreeChopping_Loop length: one blow per loop

    bool lumberActive;
    bool lumberRetarget;
    LumberJob lumberJob;
    uint carriedBillet;
    ShoulderCarry shoulder;
    float lumberLastMinute = -1f;
    float nextChopBlow;
    float nextFellTry;
    int fellWarnings;

    // ───────────────────────── Hooks ─────────────────────────

    /// <summary>PickChoreSpot (Woodcut): the felling job of the day, if the hamlet needs wood. False: old chore.</summary>
    bool PickLumberSpot(out Vector3 spot, out Vector3 facing)
    {
        spot = facing = Vector3.zero;
        lumberActive = false;
        lumberRetarget = false;
        LumberWorld w = LumberWorld.Instance;
        if (w == null || choreKind != ChoreKind.Woodcut) return false;
        if (!w.TryStartJob(NpcName, HamletZoneId, home, HamletStores.Get(HamletZoneId), out lumberJob)) return false;
        lumberActive = true;
        fellWarnings = 0;
        spot = lumberJob.stand;
        facing = lumberJob.facing;
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[LUMBER] {NpcName} : {lumberJob.task} ({WorldRouteGraph.FlatDistance(home, spot):F0} m de chez lui)");
        return true;
    }

    /// <summary>DecideChore: the next step wants another place (the trunk, a billet, the woodpile): walks there.</summary>
    bool LumberRetarget(out bool walk)
    {
        walk = false;
        if (!lumberActive || !lumberRetarget) return false;
        lumberRetarget = false;
        if (!NextLumberSpot(out Vector3 spot, out Vector3 facing))
        {
            DropChore();   // all delivered and no new tree today: free for the rest of the day
            return false;
        }
        choreSpot = spot;
        choreFacing = facing;
        chorePicked = true;
        float pace = carriedBillet != 0 ? walkSpeed * LumberCarryPace : walkSpeed;
        walk = StartTravel(Errand.Chore, choreSpot, NPCWorkplaces.NearestSettlement(choreSpot), pace, State.Travel);
        if (!walk) DropChore();
        return true;
    }

    /// <summary>ArriveAtChore: at a billet (lifted onto the shoulder) or at the woodpile (delivered). True: handled.</summary>
    bool LumberArrive()
    {
        if (!lumberActive || choreKind != ChoreKind.Woodcut) return false;
        LumberWorld w = LumberWorld.Instance;
        if (w == null) return false;
        if (carriedBillet != 0)
        {
            ReleaseShoulder();
            w.DeliverBillet(carriedBillet, HamletStores.Get(HamletZoneId));
            carriedBillet = 0;
            LumberPause(LumberPauseSeconds);
            return true;
        }
        if (lumberJob.task != LumberTask.Fetch) return false;   // chop, buck: the usual bouts
        GameObject view = w.TakeBillet(lumberJob.id, NpcName);
        if (view != null)
        {
            ShoulderOf()?.Carry(view, view.GetComponent<CapsuleCollider>() != null ? view.GetComponent<CapsuleCollider>().radius : 0.12f,
                                view.GetComponent<CapsuleCollider>() != null ? view.GetComponent<CapsuleCollider>().height : LumberConfig.BilletLength);
            carriedBillet = lumberJob.id;
        }
        LumberPause(LumberPauseSeconds);
        return true;
    }

    /// <summary>EndChoreBout: true when the bout was lumber work (no ChoreYield: the wood comes with the billets).</summary>
    bool LumberOwnsBout() => lumberActive && choreKind == ChoreKind.Woodcut && (lumberJob.task == LumberTask.Chop || lumberJob.task == LumberTask.Buck);

    /// <summary>LateUpdate: the work of a running bout, the blows, a carry interrupted.</summary>
    void LumberTick(bool working)
    {
        if (carriedBillet != 0)
        {
            bool onIt = lumberActive && (CurrentErrand == Errand.Chore || Current == State.Travel && travelErrand == Errand.Chore);
            if (!onIt) AbandonCarry();
        }
        LumberWorld w = LumberWorld.Instance;
        GameClock clock = GameClock.Instance;
        if (!working || !lumberActive || choreKind != ChoreKind.Woodcut || w == null || clock == null || clock.IsSkipping
            || (lumberJob.task != LumberTask.Chop && lumberJob.task != LumberTask.Buck))
        {
            lumberLastMinute = -1f;
            return;
        }
        // The job is gone (finished during a time skip, rotted, given up): on to the next step.
        float progress = lumberJob.task == LumberTask.Buck ? w.BuckProgress(lumberJob.id) : w.ChopProgress(lumberJob.id);
        if (progress < 0f)
        {
            lumberLastMinute = -1f;
            LumberPause(0.5f);
            return;
        }
        float now = clock.TotalMinutes;
        if (lumberLastMinute < 0f) { lumberLastMinute = now; return; }
        float minutes = Mathf.Max(0f, now - lumberLastMinute);
        lumberLastMinute = now;
        if (Time.time >= nextChopBlow)
        {
            nextChopBlow = Time.time + ChopBlowSeconds;
            LumberAudio.Play(LumberAudio.Kind.Chop, choreFacing);
        }

        if (lumberJob.task == LumberTask.Buck)
        {
            if (w.AddBuck(lumberJob.id, NpcName, minutes)) LumberPause(2f);
            return;
        }
        bool ready = w.AddChop(lumberJob.id, NpcName, minutes);
        if (!ready || Time.time < nextFellTry) return;
        switch (w.TryFell(lumberJob.id, transform, fellWarnings >= LumberConfig.WarnTries))
        {
            case FellResult.Felled:
                fellWarnings = 0;
                SpeechBubbles.Show(transform, "Ça tombe !", 2.5f);
                LumberPause(LumberWatchFallSeconds);
                break;
            case FellResult.Occupied:
                fellWarnings++;
                nextFellTry = Time.time + LumberConfig.WarnSeconds;
                SpeechBubbles.Show(transform, LumberConfig.WarnLine, LumberConfig.WarnSeconds - 0.5f);
                break;
            case FellResult.Failed:
                w.ReleaseOwner(NpcName);   // no safe way to fell it any more: another tree
                LumberPause(1f);
                break;
        }
    }

    /// <summary>
    /// GiveUpErrand (Chore): blocked on the way to the reserved tree itself (not to the axe, not with a billet): that tree
    /// is given up for good and the day's lumber stops; tomorrow another one, reachable (BUG-20261218-140632).
    /// </summary>
    void LumberUnreachable()
    {
        if (!lumberActive || carriedBillet != 0 || lumberJob.task != LumberTask.Chop) return;
        if (WorldRouteGraph.FlatDistance(travelTarget, lumberJob.stand) > 3f) return;
        LumberWorld w = LumberWorld.Instance;
        if (w != null) w.MarkUnreachable(lumberJob.id, NpcName);
        LumberAbandon();
    }

    /// <summary>DropChore: the day's lumber stops; a billet on the shoulder is put down. The job itself stays in the world.</summary>
    void LumberAbandon()
    {
        if (carriedBillet != 0) AbandonCarry();
        lumberActive = false;
        lumberRetarget = false;
        lumberLastMinute = -1f;
    }

    /// <summary>DescribeChore (Woodcut): what the woodcutter is doing, for the dialogue; null when not on a lumber job.</summary>
    string LumberDescribe(bool onTheWay)
    {
        if (!lumberActive) return null;
        if (carriedBillet != 0) return "vous portez une bille de bois sur l'épaule jusqu'au tas de bois du hameau";
        switch (lumberJob.task)
        {
            case LumberTask.Chop: return onTheWay ? "vous partiez abattre un arbre pour le bois du hameau" : "vous abattez un arbre à la hache pour le bois du hameau";
            case LumberTask.Buck: return onTheWay ? "vous alliez débiter l'arbre que vous avez abattu" : "vous débitez à la hache l'arbre que vous avez abattu";
            case LumberTask.Fetch: return "vous rapportez au hameau, une à une, les billes de l'arbre que vous avez abattu";
            default: return null;
        }
    }

    /// <summary>
    /// Time skip (LumberWorld.OnTimeSkipped, one game day at most): the woodcutting hours of [from, to) — the hours the
    /// stores keeper used to pay (the day's chore, else the trade's; the working window; no work while wounded; the bout
    /// duty) — become abstract felling (<see cref="LumberWorld.SkipWork"/>: same rules, quotas and regrowth).
    /// bois_saut (user decision of 2026-12-16): the hamlet's wood comes from the billets of the trees felled in the skip
    /// (stored by SkipWork); HamletStoresKeeper no longer pays these hours. The minutes no felling used (stores at their
    /// level, quota, no suitable tree) are paid as the real day pays them: the old forest-edge chore (ChoreYield Woodcut,
    /// as EndChoreBout when the bout is not lumber work). A routine that cannot work them (not started, on the road)
    /// keeps the old forfait.
    /// </summary>
    public void LumberSkip(float from, float to)
    {
        LumberWorld w = LumberWorld.Instance;
        if (w == null) return;
        int day = 1 + Mathf.FloorToInt(from / 1440f);
        ChoreKind kind = ChoreDay == day ? TodaysChore : TradeChore;
        if (kind != ChoreKind.Woodcut) return;
        float start = WorkStartHour, end = WorkEndHour;
        if (end <= start) { start = 7.75f; end = 17.25f; }   // hours not drawn yet: the usual window
        if (MorningChoreOnly) end = Mathf.Min(end, ChoreYield.MorningChoreEndHour);
        float hours = HamletStoresKeeper.HoursInWindow(from, to, start, end) - NPCInjuries.InjuredHoursIn(NpcName, from, to, start, end);
        if (hours <= 0f) return;
        HamletStores store = HamletStores.Get(HamletZoneId);
        float worked = hours * ChoreYield.BoutDuty;
        if (!started || movement == null || movement.RoutineSuspended)
        {
            ChoreYield.Credit(store, ChoreKind.Woodcut, worked, ChoreYield.SourceOf(ChoreKind.Woodcut));   // as the keeper paid before
            return;
        }
        w.SkipWork(NpcName, HamletZoneId, home, store, worked * 60f, from, to, out float unused);
        if (unused > 0.5f) ChoreYield.Credit(store, ChoreKind.Woodcut, unused / 60f, ChoreYield.SourceOf(ChoreKind.Woodcut));
    }

    // ───────────────────────── Steps ─────────────────────────

    /// <summary>A short stop (lift, put down, watch the fall), then the next step's place.</summary>
    void LumberPause(float seconds)
    {
        if (choreBout) EndChoreBout();
        Enter(State.Linger);
        stateEndTime = Time.time + seconds;
        nextBoutTime = stateEndTime;
        lumberRetarget = true;
    }

    /// <summary>The next place: the woodpile with a billet, else the job's (trunk, billet, a new tree).</summary>
    bool NextLumberSpot(out Vector3 spot, out Vector3 facing)
    {
        if (carriedBillet != 0) return DepositSpot(out spot, out facing);
        spot = facing = Vector3.zero;
        LumberWorld w = LumberWorld.Instance;
        if (w == null) return false;
        if (!w.TryStartJob(NpcName, HamletZoneId, home, HamletStores.Get(HamletZoneId), out lumberJob)) return false;
        spot = lumberJob.stand;
        facing = lumberJob.facing;
        return true;
    }

    /// <summary>The hamlet's woodpile nearest home (front side, toward the hamlet), else beside the hamlet fire, else home.</summary>
    bool DepositSpot(out Vector3 spot, out Vector3 facing)
    {
        Vector3 toward = HomeHamlet != null ? HomeHamlet.GatheringPoint : home;
        if (NearestWoodpile(home, WoodpileSearch, out Vector3 pile))
        {
            Vector3 d = toward - pile;
            d.y = 0f;
            d = d.sqrMagnitude > 0.01f ? d.normalized : Vector3.forward;
            spot = pile + d * 1.4f;
            spot.y = WorldRouteGraph.GroundHeight(spot, pile.y);
            facing = pile;
            return true;
        }
        Vector3 c = toward + Vector3.right * 3f;
        c.y = WorldRouteGraph.GroundHeight(c, toward.y);
        spot = c;
        facing = toward;
        return true;
    }

    static PathPropRenderer[] dressing;   // the dressing renderers, found once (they stay with the scene)

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetLumberStatics() { dressing = null; }

    /// <summary>The woodpiles (Prop_Firewood) of the hamlet dressing, the nearest to <paramref name="from"/>.</summary>
    static bool NearestWoodpile(Vector3 from, float radius, out Vector3 pile)
    {
        pile = Vector3.zero;
        float best = radius * radius;
        bool found = false;
        if (dressing == null || (dressing.Length > 0 && dressing[0] == null)) dressing = Object.FindObjectsByType<PathPropRenderer>(FindObjectsSortMode.None);
        foreach (PathPropRenderer r in dressing)
        {
            PathPropSet set = r != null ? r.set : null;
            if (set == null) continue;
            int prefab = -1;
            for (int p = 0; p < set.prefabs.Count; p++)
                if (set.prefabs[p] != null && set.prefabs[p].name == "Prop_Firewood") { prefab = p; break; }
            if (prefab < 0) continue;
            for (int i = 0; i < set.InstanceCount; i++)
            {
                PathPropSet.Instance inst = set.Get(i);
                if (inst.prefab != prefab) continue;
                Vector3 d = inst.position - from;
                d.y = 0f;
                if (d.sqrMagnitude < best) { best = d.sqrMagnitude; pile = inst.position; found = true; }
            }
        }
        return found;
    }

    /// <summary>Interrupted with a billet: delivered when the woodpile is close, else put down at the feet.</summary>
    void AbandonCarry()
    {
        LumberWorld w = LumberWorld.Instance;
        uint id = carriedBillet;
        carriedBillet = 0;
        ReleaseShoulder();
        if (w == null || id == 0) return;
        if (DepositSpot(out Vector3 spot, out _) && WorldRouteGraph.FlatDistance(transform.position, spot) <= AbandonDeliverDistance)
            w.DeliverBillet(id, HamletStores.Get(HamletZoneId));
        else
            w.DropBillet(id, transform.position + transform.right * 0.7f, transform.forward);
    }

    ShoulderCarry ShoulderOf()
    {
        if (shoulder != null) return shoulder;
        if (animator == null) return null;
        shoulder = animator.GetComponent<ShoulderCarry>();
        if (shoulder == null) shoulder = animator.gameObject.AddComponent<ShoulderCarry>();
        return shoulder;
    }

    void ReleaseShoulder()
    {
        if (shoulder != null) shoulder.Release();
    }
}
