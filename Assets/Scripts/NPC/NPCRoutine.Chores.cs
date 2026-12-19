using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Chores (Errand.Chore): visible hands-on work near home during the working hours.
///   - who: a chore trade (<see cref="NPCWorkplaces.TryGetChoreKind"/> : cultivatrice, tanneur,
///     bûcheron, cueilleur...) every day; an NPC without a recognised trade most days (it would
///     otherwise only linger at home); NPCs with a workplace keep going to it;
///   - where: the hamlet dressing data (<see cref="PathPropSet"/> drawn by the HamletProps renderer):
///     vegetable beds (Field), hide racks (Hides), firewood piles (Woodpile); the terrain trees for
///     the forest edge (Woodcut) and the bushes (Gather). One NPC per bed / rack / pile;
///     the fishers (Fish, SPEC_peche §5.1): a fishing post (the pontoon) near home, else the hamlet's
///     shore, else the nearest bank within <see cref="NPCWorkplaces.MaxCommute"/>; they fish mornings
///     and evenings only (<see cref="ChoreYield.IsFishingHour"/>), the catch follows the stock (<see cref="FishStocks"/>);
///   - the tool chores (corvees2): broom at the house threshold (else the hamlet's gathering place),
///     rake at the vegetable beds (the beds' claims are shared with Field), pitchfork at the hay bales
///     (scene part "Bales") and around the beasts' pens (DomesticPen, found by name), scythe in the tall
///     grass a few metres out of the forest edge. The tool is taken where it lies and put back after (outils_pnj,
///     NPCRoutine.Tools.cs, <see cref="WorldTools"/>); the artisans (smith, wheelwright) work at the forge's stations
///     (<see cref="WorkStations"/>), hammer in hand;
///   - how: bouts of work (a looping UAL clip through <see cref="NPCChorePose"/>, facing the work)
///     with pauses in between, where the usual local life goes on (idle, strolls, chats);
///   - what: the game time worked in each bout produces for the home hamlet's stores
///     (<see cref="ChoreYield"/>, <see cref="HamletStores"/>);
///   - the market planned for the day and the happenings still come first; the evening and a
///     quest given to the player end it.
/// Not saved: after a load or a time skip the NPC walks back to its chore.
/// Core hooks in NPCRoutine.cs: Errand.Chore, Decide (DecideChore), Arrive (ArriveAtChore),
/// DescribeActivity (DescribeChore).
/// </summary>
public partial class NPCRoutine
{
    const float ChorePropRadius = 70f;       // beds, racks, piles this close to home (m)
    const float WoodcutMin = 25f, WoodcutMax = 140f;   // ring around home where forest-edge trees are looked for (m)
    const float GatherMin = 20f, GatherMax = 130f;
    const float ScytheMin = 15f, ScytheMax = 110f, ScytheReach = 3.5f;   // meadow strip out of the forest edge (m)
    const float SweepFromDoor = 1.6f, SweepFromGathering = 3.5f;
    const float ShoreBankSearch = 45f;       // the bank looked for around the hamlet's shore landmark (m)
    const float ChoreSpotTolerance = 0.6f;   // anchor this close to the chore spot: still on the chore
    const float ChoreWalkBack = 1.5f;        // farther than this from the spot: walks back for a bout
    const float ChoreSpotUnreached = 2f;     // arrived farther than this from a prop's spot: it cannot be reached (BUG-20261217-215514)
    static readonly Vector2 ChoreBoutSeconds = new Vector2(50f, 120f);
    static readonly Vector2 ChorePauseSeconds = new Vector2(12f, 35f);

    int choreDay = -1;
    int choreRepickDay = -1;   // day a blocked chore spot was replaced (once a day)
    ChoreKind choreKind;
    bool chorePicked;
    Vector3 choreSpot;
    Vector3 choreFacing;
    long choreClaim = -1;
    bool choreBout;
    float boutStartMinute;   // GameClock.TotalMinutes at the bout start (production, HamletStores)
    float nextBoutTime;
    NPCChorePose chorePose;
    bool sweepAtHouse;   // Sweep: the threshold of its house (else the hamlet's gathering place)

    // ───────────────────────── Decision ─────────────────────────

    /// <summary>
    /// Runs the chore of the day while its hours last. True if it handled the decision
    /// (<paramref name="walk"/> = a walk started); false lets the agenda decide.
    /// </summary>
    bool DecideChore(bool questBound, out bool walk)
    {
        walk = false;
        if (GameClock.Instance == null) return false;
        PlanChoreDay();
        if (ToolStepDecide(questBound, out walk)) return true;   // NPCRoutine.Tools.cs (outils_pnj): taking / putting back the tool
        if (questBound || choreKind == ChoreKind.None) return false;

        float h = GameClock.Instance.HourOfDay;
        if (choreKind == ChoreKind.Fish) { if (!ChoreYield.IsFishingHour(h)) return false; }   // fish bite mornings and evenings
        else if (h < workStart || h >= ChoreEndHour) return false;   // a morning gatherer goes to its workplace at noon
        if (marketPlanned && !marketDone && h >= marketHour && marketZone != null) return false;

        if (CurrentErrand == Errand.Chore)
        {
            if (LumberRetarget(out walk)) return true;   // NPCRoutine.Lumber.cs: next step of the felling (trunk, billet, woodpile)
            // Gave up on the way (GiveUpErrand anchors it where it got stuck): another spot once, else no chore today.
            bool repick = false;
            if (!chorePicked || WorldRouteGraph.FlatDistance(anchor, choreSpot) > ChoreSpotTolerance)
            {
                if (!chorePicked || !TryRepickAfterBlock())
                {
                    DropChore();
                    return false;
                }
                repick = true;
            }
            if (!repick)
            {
                if (choreBout && Current == State.Linger) return true;   // working
                if (Time.time < nextBoutTime) return true;                 // pause: local life goes on
                if (WorldRouteGraph.FlatDistance(transform.position, choreSpot) > ChoreWalkBack)
                {
                    walk = StartTravel(Errand.Chore, choreSpot, anchorZone, walkSpeed, State.Travel);
                    if (!walk) DropChore();
                    return true;
                }
                BeginChoreBout();
                return true;
            }
        }

        if (!chorePicked && !PickChoreSpot())
        {
            DropChore();
            return false;
        }
        switch (PrepareChoreTool(out walk))   // NPCRoutine.Tools.cs (outils_pnj): the tool laid in the world, fetched first
        {
            case ToolGate.Walked: return true;
            case ToolGate.Wait:
            case ToolGate.Dropped: return false;
        }
        walk = StartTravel(Errand.Chore, choreSpot, NPCWorkplaces.NearestSettlement(choreSpot), travelSpeed, State.Travel);
        if (!walk) DropChore();
        return true;
    }

    /// <summary>Bushes, a forest edge, tall grass, a bank: a spot in the open, not a claimed prop.</summary>
    static bool IsOpenCountryChore(ChoreKind kind) =>
        kind == ChoreKind.Gather || kind == ChoreKind.Woodcut || kind == ChoreKind.Scythe || kind == ChoreKind.Fish;

    /// <summary>
    /// Blocked on the way to an open-country spot (bushes, forest edge, tall grass, a bank): the spot is given up and
    /// another one is picked, once a day (BUG-20261218-140632: the trade did nothing for the rest of the day). The
    /// hamlet props (beds, racks, piles) and the forge keep the old rule: unreachable today, no chore.
    /// </summary>
    bool TryRepickAfterBlock()
    {
        int day = GameClock.Instance.Day;
        if (choreRepickDay == day) return false;
        switch (choreKind)
        {
            case ChoreKind.Gather: case ChoreKind.Woodcut: case ChoreKind.Scythe: case ChoreKind.Fish: break;
            default: return false;
        }
        choreRepickDay = day;
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {name} : chemin bloqué vers sa corvée {choreKind}, cherche un autre endroit");
        ReleaseChoreClaim();
        LumberAbandon();
        chorePicked = false;
        return true;
    }

    /// <summary>
    /// The role changed at runtime (<see cref="HamletFishers"/>): the workplace and the chore follow the
    /// new trade from the next decision (Start reads the role itself).
    /// </summary>
    public void RefreshTrade()
    {
        if (!started) return;
        hasWorkType = npc != null && NPCWorkplaces.TryGetWorkType(npc.npcRole, out workType);
        choreDay = -1;
    }

    /// <summary>New day: draws today's chore (the spot is picked when setting off).</summary>
    void PlanChoreDay()
    {
        int day = GameClock.Instance.Day;
        if (day == choreDay) return;
        choreDay = day;
        ReleaseChoreClaim();
        chorePicked = false;

        if (npc != null && NPCWorkplaces.TryGetChoreKind(npc.npcRole, out ChoreKind trade))
            choreKind = trade == ChoreKind.Field && Random.value < ChoreYield.FieldRakeDayChance ? ChoreKind.Rake : trade;
        else if (MustForageForFood()) choreKind = ChoreKind.Gather; // NPCRoutine.Trade.cs: the larder runs out
        else if (npc != null && WorkStations.TryGetCraftKind(npc.npcRole, out ChoreKind craft)) choreKind = craft;   // outils_pnj: smith, wheelwright at the forge
        else if (!hasWorkType && Random.value < ChoreYield.UntypedChoreChance) choreKind = PickUntypedChore();
        else choreKind = ChoreKind.None;
        // The guard post's lookout: its trade is the tower, no chore bout or foraging pulls it away (BUG-20261218-104902).
        if (IsLookoutRole()) choreKind = ChoreKind.None;

        if (choreKind != ChoreKind.None && GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {name} jour {day} : corvée {choreKind}");
    }

    /// <summary>A chore with a free site near home, weighted (beds 3, rack 2, pile 2, bushes 1).</summary>
    ChoreKind PickUntypedChore()
    {
        var options = new List<ChoreKind>();
        void Add(ChoreKind kind, int weight)
        {
            if (!ChoreSites.HasFreeProp(kind, home, ChorePropRadius, this)) return;
            if (!ChoreToolLaid(kind)) return;   // outils_pnj: its tool lies near home
            for (int i = 0; i < weight; i++) options.Add(kind);
        }
        foreach (var kv in ChoreYield.UntypedMix)
        {
            if (kv.Key == ChoreKind.Gather || kv.Key == ChoreKind.Scythe || kv.Key == ChoreKind.Sweep)
            {
                if (!ChoreToolLaid(kv.Key)) continue;   // outils_pnj: no broom, no scythe laid near home
                for (int i = 0; i < kv.Value; i++) options.Add(kv.Key);   // bushes, tall grass, a threshold: always some
            }
            else Add(kv.Key, kv.Value);
        }
        // A bank close to home: some days at the fishing (SPEC_peche §5.1).
        if (FishWaters.TryShore(home, ChoreYield.UntypedFishShoreDistance, out _, out _))
            for (int i = 0; i < ChoreYield.UntypedFishWeight; i++) options.Add(ChoreKind.Fish);
        return options[Random.Range(0, options.Count)];
    }

    bool PickChoreSpot()
    {
        bool found;
        switch (choreKind)
        {
            case ChoreKind.Woodcut:
                found = PickLumberSpot(out choreSpot, out choreFacing)   // NPCRoutine.Lumber.cs: fells a real tree when the hamlet needs wood
                        || ChoreSites.TryTree(false, home, WoodcutMin, WoodcutMax, 1.4f, out choreSpot, out choreFacing);
                break;
            case ChoreKind.Gather:
                found = ChoreSites.TryTree(true, home, GatherMin, GatherMax, 1.0f, out choreSpot, out choreFacing);
                break;
            case ChoreKind.Fish:
                found = TryFishingSpot(out choreSpot, out choreFacing);
                break;
            case ChoreKind.Sweep:
                found = TrySweepSpot(out choreSpot, out choreFacing);
                break;
            case ChoreKind.Smith:
            case ChoreKind.Wheelwright:   // outils_pnj: the anvil, the cart wheel of the forge (WorkStations)
                found = WorkStations.TryClaim(choreKind, home, NPCWorkplaces.MaxCommute, this, out choreSpot, out choreFacing, out ChoreKind station);
                if (found) choreKind = station;   // the other station of the forge: its own work (clip, words)
                break;
            case ChoreKind.Scythe:
                found = ChoreSites.TryTree(false, home, ScytheMin, ScytheMax, ScytheReach, out choreSpot, out Vector3 tree);
                if (found)
                {
                    // Mows along the edge: faces down the strip, the wood on one side.
                    Vector3 open = choreSpot - tree;
                    open.y = 0f;
                    Vector3 along = Vector3.Cross(Vector3.up, open.sqrMagnitude > 0.01f ? open.normalized : Vector3.forward);
                    choreFacing = choreSpot + along * (Random.value < 0.5f ? 1.5f : -1.5f);
                }
                break;
            default:
                found = ChoreSites.TryClaimProp(choreKind, home, ChorePropRadius, this, out choreClaim, out choreSpot, out choreFacing);
                break;
        }
        chorePicked = found;
        return found;
    }

    void DropChore()
    {
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC) && choreKind != ChoreKind.None)
            Debug.Log($"[NPC] {name} renonce à sa corvée {choreKind} aujourd'hui");
        choreKind = ChoreKind.None;
        chorePicked = false;
        choreBout = false;
        ReleaseChoreClaim();
        LumberAbandon();   // NPCRoutine.Lumber.cs
    }

    void ReleaseChoreClaim()
    {
        ChoreSites.Release(choreClaim, this);
        choreClaim = -1;
        FishingPost.Release(this);
        WorkStations.Release(this);   // outils_pnj
    }

    /// <summary>
    /// Where a fisher stands: a free fishing post (the pontoon) near home, else the hamlet's shore water
    /// source, else the nearest bank (<see cref="FishWaters.TryShore"/>). A small sideways offset of its
    /// own (stable by name) keeps two fishers of a hamlet apart on the same bank.
    /// </summary>
    bool TryFishingSpot(out Vector3 spot, out Vector3 facing)
    {
        FishingPost post = FishingPost.Claim(home, NPCWorkplaces.MaxCommute, this);
        if (post != null) { spot = post.StandPoint; facing = post.Facing; return true; }

        spot = facing = Vector3.zero;
        WaterSource shore = null;
        float bestSq = NPCWorkplaces.MaxCommute * NPCWorkplaces.MaxCommute;
        foreach (WaterSource s in WaterSource.All)
        {
            if (s == null || s.SourceKind != WaterSource.Kind.Shore) continue;
            Vector3 d = s.DrinkPoint - home;
            d.y = 0f;
            if (d.sqrMagnitude < bestSq) { bestSq = d.sqrMagnitude; shore = s; }
        }
        // The hamlet's shore source is a landmark on dry ground, sometimes 25 m from the water (BUG-20261218-141245:
        // fishing in the dirt): the real bank nearest to it, facing the water; else the nearest bank to home.
        if (!(shore != null && FishWaters.TryShore(shore.DrinkPoint, ShoreBankSearch, out spot, out facing) && NPCTravel.CanReach(home, spot))
            && !FishWaters.TryShore(home, NPCWorkplaces.MaxCommute, out spot, out facing)) return false;
        spot = ToWaterEdge(spot, facing);

        Vector3 toWater = facing - spot;
        toWater.y = 0f;
        if (toWater.sqrMagnitude > 0.01f)
        {
            Vector3 side = Vector3.Cross(Vector3.up, toWater.normalized);
            int h = 0;
            foreach (char c in NpcName) h = h * 31 + c;
            Vector3 shifted = spot + side * (((h & 0xff) / 255f) * 6f - 3f);
            if (NPCMovement.IsDryPoint(shifted)) { facing += shifted - spot; spot = shifted; }
        }
        return true;
    }

    /// <summary>
    /// The fisher steps forward toward <paramref name="water"/> until about a metre from the edge (the bank found
    /// by FishWaters can be a few metres back): it casts into the water, not onto the mud. Unchanged when the
    /// water is not found ahead within 15 m.
    /// </summary>
    static Vector3 ToWaterEdge(Vector3 spot, Vector3 water)
    {
        EcosystemWorld world = FishWaters.World;
        Vector3 d = water - spot;
        d.y = 0f;
        if (world == null || d.sqrMagnitude < 0.01f) return spot;
        d.Normalize();
        for (float s = 0.5f; s <= 15f; s += 0.5f)
        {
            if (!world.TryGround(spot.x + d.x * s, spot.z + d.z * s, out Vector3 g, out _) || !world.IsUnderWater(g)) continue;
            float keep = s - 1.2f;
            if (keep <= 0.3f) return spot;
            Vector3 p = spot + d * keep;
            p.y = ChoreSites.GroundHeight(p, spot.y);
            return NPCMovement.IsDryPoint(p) ? p : spot;
        }
        return spot;
    }

    /// <summary>
    /// Sweep: in front of its house door (the side away from the house), else around the hamlet's
    /// gathering place; faces the swept ground. A small turn of its own (stable by name) keeps
    /// housemates apart.
    /// </summary>
    bool TrySweepSpot(out Vector3 spot, out Vector3 facing)
    {
        spot = facing = Vector3.zero;
        sweepAtHouse = myHome != null;
        Vector3 origin, centre, outward;
        if (sweepAtHouse)
        {
            origin = myHome.Door;
            centre = myHome.transform.position;
            outward = origin - centre;
            outward.y = 0f;
            if (outward.sqrMagnitude < 0.04f) outward = myHome.DoorFacing * Vector3.forward;
        }
        else
        {
            NPCHamlet hamlet = HomeHamlet;
            if (hamlet == null) return false;
            origin = centre = hamlet.GatheringPoint;
            outward = Quaternion.Euler(0f, Random.value * 360f, 0f) * Vector3.forward;
        }
        outward.y = 0f;
        if (outward.sqrMagnitude < 1e-4f) outward = Vector3.forward;
        outward.Normalize();
        float dist = sweepAtHouse ? SweepFromDoor : SweepFromGathering;
        int h = 0;
        foreach (char c in NpcName) h = h * 31 + c;
        float own = ((h & 0xff) / 255f) * 40f - 20f;
        foreach (float a in new[] { 0f, 35f, -35f, 70f, -70f, 120f, -120f, 180f })
        {
            Vector3 dir = Quaternion.Euler(0f, own + a, 0f) * outward;
            Vector3 p = origin + dir * dist;
            p.y = ChoreSites.GroundHeight(p, origin.y);
            if (!ChoreSites.IsStandable(p)) continue;
            spot = p;
            facing = origin + dir * (dist - 1f);
            return true;
        }
        return false;
    }

    // ───────────────────────── Work ─────────────────────────

    void ArriveAtChore()
    {
        if (ToolArrive()) return;   // NPCRoutine.Tools.cs (outils_pnj): at the tool's place, to take or put it down
        if (chorePicked && choreClaim >= 0 && WorldRouteGraph.FlatDistance(transform.position, choreSpot) > ChoreSpotUnreached)
        {
            // The walk ended short of a bed / rack / pile's spot (behind a wall, BUG-20261217-215514): no work at
            // the wall from here, the chore is given up for today (the tool goes back, NPCRoutine.Tools.cs).
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
                Debug.Log($"[NPC] {name} n'atteint pas sa place de corvée {choreKind} ({WorldRouteGraph.FlatDistance(transform.position, choreSpot):F1} m)");
            SetAnchor(transform.position, travelZone, Errand.Chore);
            DropChore();
            return;
        }
        if (chorePicked && choreClaim < 0 && IsOpenCountryChore(choreKind)
            && WorldRouteGraph.FlatDistance(transform.position, choreSpot) > ChoreSpotUnreached)
        {
            // Same for a bush, a forest edge, tall grass, a bank (BUG-20261218-145253: picked from thin air where the
            // walk stopped). Anchored where it stands: the next decision sees anchor != spot and picks another spot
            // once (TryRepickAfterBlock), else drops the chore for today.
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
                Debug.Log($"[NPC] {name} n'atteint pas sa place de corvée {choreKind} ({WorldRouteGraph.FlatDistance(transform.position, choreSpot):F1} m), autre endroit");
            SetAnchor(transform.position, travelZone, Errand.Chore);
            return;
        }
        SetAnchor(chorePicked ? choreSpot : transform.position, travelZone, Errand.Chore);
        if (LumberArrive()) return;   // NPCRoutine.Lumber.cs: a billet lifted or delivered
        BeginChoreBout();
    }

    void BeginChoreBout()
    {
        if (choreBout) EndChoreBout();
        if (DrawStowedTool()) return;   // NPCRoutine.Tools.cs (outil_dos): the tool put away on it back in hand first
        Enter(State.Linger);
        stateEndTime = Time.time + Random.Range(ChoreBoutSeconds.x, ChoreBoutSeconds.y);
        nextBoutTime = stateEndTime + Random.Range(ChorePauseSeconds.x, ChorePauseSeconds.y);
        choreBout = true;
        boutStartMinute = GameClock.Instance != null ? GameClock.Instance.TotalMinutes : 0f;
    }

    /// <summary>
    /// A bout ends: the game time worked (skipped minutes excluded, the time-skip catch-up pays
    /// those) goes to the home hamlet's stores.
    /// </summary>
    void EndChoreBout()
    {
        choreBout = false;
        if (GameClock.Instance == null) return;
        float minutes = GameClock.Instance.TotalMinutes - boutStartMinute - HamletStoresKeeper.SkippedMinutesSince(boutStartMinute);
        minutes = Mathf.Clamp(minutes, 0f, ChoreYield.MaxBoutMinutes);
        if (choreKind == ChoreKind.Fish)   // the fish of the water in front of it, tallied for the day log
            FishStocks.CreditFisher(HamletStores.Get(HamletZoneId), NpcName, choreFacing, minutes / 60f, ChoreYield.SourceOf(choreKind));
        else if (!LumberOwnsBout())   // NPCRoutine.Lumber.cs: the felled wood is paid with the billets delivered
            ChoreYield.Credit(HamletStores.Get(HamletZoneId), choreKind, minutes / 60f, ChoreYield.SourceOf(choreKind), HerbFocus);
        PublishChoreWorked(minutes / 60f); // NPCRoutine.Happenings.cs
    }

    /// <summary>Work pose while a bout runs: faces the work, plays the chore clip; stops on anything else.</summary>
    void LateUpdate()
    {
        // Never a chore tool while hunting (the spear, on the back, is the hunt's: BACKLOG 1056).
        bool working = choreBout && Current == State.Linger && CurrentErrand == Errand.Chore && hunt == null
                       && movement != null && !movement.IsInDialogue && !movement.IsFleeing && !movement.HasDestination;
        if (!working && choreBout) EndChoreBout();
        LumberTick(working);   // NPCRoutine.Lumber.cs
        bool toolGesture = UpdateWorldTool();   // NPCRoutine.Tools.cs (outils_pnj): the tool in hand, taken / put back
        if (working)
        {
            // Faces the work: the Linger look-around turns to it too, and draws no new angle.
            // The chopping clip turns the hips aside: the root turns back so the swing lands on the work.
            Vector3 to = choreFacing - transform.position;
            to.y = 0f;
            if (to.sqrMagnitude > 0.01f)
            {
                lookRotation = Quaternion.LookRotation(to) * Quaternion.Euler(0f, ChoreYaw(choreKind), 0f);
                transform.rotation = Quaternion.Slerp(transform.rotation, lookRotation, 1f - Mathf.Exp(-4f * Time.deltaTime));
            }
            nextLookTime = Time.time + 1f;
        }

        UpdateChoreBackGear();
        UpdateArms();   // NPCRoutine.Arms.cs: the guards' spear in hand or on the back, the hunters' bow or spear

        AnimationClip gesture = working ? null : LightingGestureClip(); // lighting the hamlet, no tool (NPCRoutine.Lighting.cs)
        if (chorePose == null)
        {
            if (!(working || toolGesture || gesture != null) || animator == null) return;
            chorePose = animator.GetComponent<NPCChorePose>();
            if (chorePose == null) chorePose = animator.gameObject.AddComponent<NPCChorePose>();
        }
        if (toolGesture) chorePose.Set(toolGestureClip, ChoreKind.None, true);   // bending for the tool, once from the start
        else if (!working && gesture != null) chorePose.Set(gesture, ChoreKind.None);   // lighting gesture (soir_lumieres)
        else chorePose.Set(working ? ChoreClip(choreKind) : null, choreKind);
    }

    /// <summary>
    /// The fisher's rod and the gatherer's basket on the back on the way to the chore and between its
    /// bouts; in hand during a bout (NPCChorePose). Left as is while the body is hidden (indoors, away).
    /// </summary>
    void UpdateChoreBackGear()
    {
        if (sheltered) return;
        bool onChore = chorePicked && (CurrentErrand == Errand.Chore || Current == State.Travel && travelErrand == Errand.Chore);
        ChoreKind inHand = chorePose != null ? chorePose.ShownKind : ChoreKind.None;
        bool rod = onChore && choreKind == ChoreKind.Fish && inHand != ChoreKind.Fish;
        bool basket = onChore && choreKind == ChoreKind.Gather && inHand != ChoreKind.Gather;
        NPCBackGear gear = BackGearRack(rod || basket);
        if (gear == null) return;
        gear.Set(BackItem.Rod, rod);
        gear.Set(BackItem.Basket, basket);
    }

    /// <summary>Root yaw (degrees) that brings the clip's hips square to the work (measured in Play on the UAL clips).</summary>
    static float ChoreYaw(ChoreKind kind)
    {
        switch (kind)
        {
            case ChoreKind.Woodpile:
            // TreeChopping_Loop: hips +38-39° from the root. -38 squared the hips but the woodcutter stayed three-quarters
            // toward the camera at the block (BACKLOG « corvées, finition »): -30 leaves him a little more side-on.
            case ChoreKind.Woodcut:
            case ChoreKind.Smith:     // outils_pnj: the hammer blows are the chopping clip too
            case ChoreKind.Scythe: return -30f;   // the scythe swings with the chopping clip (TreeChopping_Loop)
            default: return 0f;                    // Fixing_Kneeling: +4°; Farm_*: to measure
        }
    }

    // ───────────────────────── AI context ─────────────────────────

    string DescribeChore(bool onTheWay)
    {
        switch (choreKind)
        {
            case ChoreKind.Field: return onTheWay ? "vous alliez travailler au potager" : "vous travaillez au potager du hameau";
            case ChoreKind.Hides: return onTheWay ? "vous alliez travailler les peaux au séchoir" : "vous grattez et faites sécher des peaux";
            case ChoreKind.Woodpile: return onTheWay ? "vous alliez fendre du bois pour le feu" : "vous fendez du bois pour le feu";
            case ChoreKind.Woodcut: return LumberDescribe(onTheWay) ?? (onTheWay ? "vous partiez couper du bois en lisière de forêt" : "vous coupez du bois en lisière de forêt");
            case ChoreKind.Fish: return onTheWay ? "vous partiez pêcher" : "vous pêchez au bord de l'eau, la canne à la main";
            case ChoreKind.Sweep:
                if (sweepAtHouse) return onTheWay ? "vous alliez balayer devant chez vous" : "vous balayez le seuil de votre maison";
                return onTheWay ? "vous alliez balayer la place du hameau" : "vous balayez la place du hameau";
            case ChoreKind.Rake: return onTheWay ? "vous alliez ratisser le potager" : "vous ratissez et désherbez les planches du potager";
            case ChoreKind.Hay:
                if (ChoreSites.IsPen(choreClaim)) return onTheWay ? "vous alliez curer l'enclos des bêtes" : "vous curez l'enclos des bêtes à la fourche";
                return onTheWay ? "vous alliez remuer le foin" : "vous remuez et chargez le foin à la fourche";
            case ChoreKind.Scythe: return onTheWay ? "vous partiez faucher en lisière de forêt" : "vous fauchez les hautes herbes en lisière, pour le foin des bêtes";
            case ChoreKind.Smith: return onTheWay ? "vous alliez à la forge" : "vous battez le fer à l'enclume de la forge, le marteau à la main";
            case ChoreKind.Wheelwright: return onTheWay ? "vous alliez à la forge réparer une roue" : "vous réparez une roue de charrette derrière la forge";
            case ChoreKind.Gather:
                if (HerbFocus) return onTheWay ? "vous partiez cueillir des herbes" : "vous cueillez des herbes";
                return onTheWay ? "vous partiez cueillir des baies et des plantes" : "vous cueillez des baies et des plantes";
            default: return onTheWay ? "vous alliez à vos travaux" : "vous vaquez à vos travaux";
        }
    }
}

/// <summary>
/// Where chores happen: the hamlet dressing instances (data, no GameObject) and the terrain trees,
/// read once and cached. Bed / rack / pile instances are claimed by one NPC at a time.
/// Work point of a prop = centre of its named part in the prefab (the bed, the hides, the chopping
/// block), read from the part's mesh bounds (the parts are authored at the prefab origin, their
/// shape baked in the mesh). The worker stands off the thin side of the part, or behind the block
/// away from the stack, at an arm's (or an axe's) length.
/// Forest edge: a tree with neighbours on one side and none on the other (a clearing, a path,
/// a field); the woodcutter stands on the open side.
/// </summary>
static class ChoreSites
{
    struct Site
    {
        public ChoreKind kind; public int index;
        public Vector3 position; public Quaternion rotation;
        public Vector3 work;          // point worked on (faced)
        public Vector3 standAxis;     // horizontal, from the work point to the worker (zero: around)
        public float standOff;        // work point -> worker's feet (m)
        public float faceReach;       // > 0: faces this far toward the work point, not the point itself (pens)
        public bool pen;              // a beasts' pen (Hay)
        public bool walled;           // work point inside a building or under a low floor: never worked (BUG-20261217-215514)
    }

    struct PropShape { public ChoreKind kind; public Bounds part; public bool hasPart; public Bounds stack; public bool hasStack; }

    static readonly Dictionary<string, ChoreKind> PropKinds = new Dictionary<string, ChoreKind>
    {
        { "Hamlet_VegBed", ChoreKind.Field }, { "Hamlet_HideRack", ChoreKind.Hides }, { "Prop_Firewood", ChoreKind.Woodpile },
    };
    static readonly string[] NotWood = { "bush", "fern", "grass", "flower", "plant", "mushroom", "shrub", "reed" };

    // Clearances (m) beyond the part's half thickness: kneeling and bending lean forward.
    const float BedReach = 0.55f, HidesReach = 0.95f, BlockReach = 0.85f;
    // Long tools (corvees2): the rake stands back from the bed, the pitchfork from the bales or the pen's fence.
    const float RakeExtra = 0.6f, ForkReach = 1.1f, PenOutside = 0.9f, PenFaceReach = 1.5f, PenDefaultRadius = 5.5f;
    const string HayPart = "Bales";            // Prop_HayBales' main collider (RusticPropFactory)
    const string PenTypeName = "DomesticPen";  // the beasts' pen, by name: optional (fauna lot)
    // Forest edge test.
    const float EdgeCell = 8f;           // grid cell (m)
    const float EdgeRadius = 9f;         // neighbours counted this close
    const int EdgeMinNeighbours = 4;     // part of a wood, not a lone tree
    const int EdgeTries = 60;

    static List<Site> props;
    static List<Vector3> trees, bushes;
    static Dictionary<long, List<int>> treeGrid;
    static readonly Dictionary<long, NPCRoutine> claims = new Dictionary<long, NPCRoutine>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { props = null; trees = null; bushes = null; treeGrid = null; claims.Clear(); }

    // ───────── Hamlet props ─────────

    static void LoadProps()
    {
        if (props != null) return;
        props = new List<Site>();
        int walled = 0;
        foreach (PathPropRenderer r in Object.FindObjectsByType<PathPropRenderer>(FindObjectsSortMode.None))
        {
            PathPropSet set = r != null ? r.set : null;
            if (set == null) continue;
            var shapes = new Dictionary<int, PropShape>();
            for (int p = 0; p < set.prefabs.Count; p++)
                if (set.prefabs[p] != null && PropKinds.TryGetValue(set.prefabs[p].name, out ChoreKind k)) shapes[p] = ShapeOf(set.prefabs[p], k);
            if (shapes.Count == 0) continue;
            for (int i = 0; i < set.InstanceCount; i++)
            {
                PathPropSet.Instance inst = set.Get(i);
                if (!shapes.TryGetValue(inst.prefab, out PropShape shape)) continue;
                Site site = MakeSite(shape, inst, props.Count);
                site.walled = IsWalled(site);
                if (site.walled) walled++;
                props.Add(site);
            }
        }
        int hay = LoadHaySites();
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] Sites de corvée : {props.Count} (potagers, séchoirs, tas de bois ; {hay} meules et enclos ; {walled} écartés, dans un mur)");
    }

    /// <summary>
    /// Hay sites (scene objects, read once): the hay bales (their "Bales" collider, worked from a long
    /// side) and the beasts' pens (<c>DomesticPen</c>, looked up by name so that this file does not depend
    /// on it), worked from outside the fence.
    /// </summary>
    static int LoadHaySites()
    {
        int count = 0;
        foreach (BoxCollider bc in Object.FindObjectsByType<BoxCollider>(FindObjectsSortMode.None))
        {
            if (bc == null || bc.name != HayPart) continue;
            Transform t = bc.transform;
            Vector3 size = Vector3.Scale(bc.size, new Vector3(Mathf.Abs(t.lossyScale.x), Mathf.Abs(t.lossyScale.y), Mathf.Abs(t.lossyScale.z)));
            bool thinX = size.x < size.z;
            Vector3 axis = thinX ? t.right : t.forward;
            axis.y = 0f;
            props.Add(new Site
            {
                kind = ChoreKind.Hay, index = props.Count, position = t.position, rotation = t.rotation,
                work = t.TransformPoint(bc.center),
                standAxis = axis.sqrMagnitude > 1e-6f ? axis.normalized : Vector3.forward,
                standOff = 0.5f * (thinX ? size.x : size.z) + ForkReach,
            });
            count++;
        }
        System.Type penType = System.Type.GetType(PenTypeName);
        if (penType == null || !typeof(Component).IsAssignableFrom(penType)) return count;
        System.Reflection.PropertyInfo radiusProp = penType.GetProperty("Radius");
        foreach (Object o in Object.FindObjectsByType(penType, FindObjectsSortMode.None))
        {
            var pen = o as Component;
            if (pen == null) continue;
            object r = radiusProp != null ? radiusProp.GetValue(pen) : null;
            float radius = r is float f && f > 0.5f ? f : PenDefaultRadius;
            Vector3 c = pen.transform.position;
            props.Add(new Site
            {
                kind = ChoreKind.Hay, index = props.Count, position = c, rotation = pen.transform.rotation, work = c,
                standAxis = Vector3.zero, standOff = radius + PenOutside, faceReach = PenFaceReach, pen = true,
            });
            count++;
        }
        return count;
    }

    /// <summary>Chore sites shared between kinds: the rake works the vegetable beds (one worker per bed).</summary>
    static ChoreKind SiteKind(ChoreKind kind) => kind == ChoreKind.Rake ? ChoreKind.Field : kind;

    /// <summary>True if the claimed site <paramref name="key"/> is a beasts' pen.</summary>
    public static bool IsPen(long key)
    {
        return props != null && key >= 0 && key < props.Count && props[(int)key].pen;
    }

    static PropShape ShapeOf(GameObject prefab, ChoreKind kind)
    {
        var shape = new PropShape { kind = kind };
        string part = kind == ChoreKind.Field ? "Bed" : kind == ChoreKind.Hides ? "Hides" : "Block";
        shape.hasPart = TryPartBounds(prefab, part, out shape.part);
        if (kind == ChoreKind.Woodpile) shape.hasStack = TryPartBounds(prefab, "Stack", out shape.stack);
        return shape;
    }

    /// <summary>Bounds, in prefab root space, of the meshes (or box colliders) of the part named <paramref name="part"/>.</summary>
    static bool TryPartBounds(GameObject prefab, string part, out Bounds bounds)
    {
        bounds = default;
        bool found = false;
        Transform root = prefab.transform;
        foreach (Transform t in prefab.GetComponentsInChildren<Transform>(true))
        {
            if (t.name != part) continue;
            foreach (MeshFilter mf in t.GetComponentsInChildren<MeshFilter>(true))
                if (mf.sharedMesh != null) Grow(ref bounds, ref found, root, mf.transform, mf.sharedMesh.bounds);
            if (!found)
                foreach (BoxCollider bc in t.GetComponentsInChildren<BoxCollider>(true))
                    Grow(ref bounds, ref found, root, bc.transform, new Bounds(bc.center, bc.size));
        }
        return found;
    }

    static void Grow(ref Bounds bounds, ref bool found, Transform root, Transform part, Bounds local)
    {
        Vector3 c = local.center, e = local.extents;
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = c + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
            Vector3 p = root.InverseTransformPoint(part.TransformPoint(corner));
            if (!found) { bounds = new Bounds(p, Vector3.zero); found = true; }
            else bounds.Encapsulate(p);
        }
    }

    static Site MakeSite(PropShape shape, PathPropSet.Instance inst, int index)
    {
        Matrix4x4 m = inst.Matrix;
        var s = new Site { kind = shape.kind, index = index, position = inst.position, rotation = inst.rotation, work = inst.position };
        if (!shape.hasPart) { s.standOff = 1.1f; return s; }   // unknown shape: around the prop

        Bounds b = shape.part;
        s.work = m.MultiplyPoint3x4(b.center);
        if (shape.kind == ChoreKind.Woodpile)
        {
            // behind the block, away from the stack
            Vector3 away = shape.hasStack ? m.MultiplyVector(b.center - shape.stack.center) : Vector3.zero;
            away.y = 0f;
            s.standAxis = away.sqrMagnitude > 1e-4f ? away.normalized : Vector3.zero;
            s.standOff = BlockReach + 0.5f * Mathf.Max(b.size.x, b.size.z) * MaxHorizontalScale(inst.scale);
            return s;
        }
        // thin horizontal side of the bed / hides
        bool thinX = b.size.x * Mathf.Abs(inst.scale.x) < b.size.z * Mathf.Abs(inst.scale.z);
        Vector3 axis = m.MultiplyVector(thinX ? Vector3.right : Vector3.forward);
        axis.y = 0f;
        s.standAxis = axis.sqrMagnitude > 1e-6f ? axis.normalized : Vector3.forward;
        float half = 0.5f * (thinX ? b.size.x * Mathf.Abs(inst.scale.x) : b.size.z * Mathf.Abs(inst.scale.z));
        s.standOff = half + (shape.kind == ChoreKind.Hides ? HidesReach : BedReach);
        return s;
    }

    static float MaxHorizontalScale(Vector3 s) => Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.z));

    /// <summary>
    /// The work point is inside a building (a chopping block laid inside a round hut by the dressing) or, for a
    /// woodpile, under a low floor (a stilt hut): the site is never claimed, nobody chops at a wall (BUG-20261217-215514).
    /// </summary>
    static bool IsWalled(Site s)
    {
        Vector3 ground = s.work;
        ground.y = GroundHeight(ground, s.position.y);
        if (BuildingEnclosure.IsWalledIn(ground)) return true;
        return s.kind == ChoreKind.Woodpile && BuildingEnclosure.IsUnderLowCover(ground);
    }

    static bool IsFree(long key, NPCRoutine who)
    {
        return !claims.TryGetValue(key, out NPCRoutine owner) || owner == null || owner == who || !owner.isActiveAndEnabled;
    }

    public static bool HasFreeProp(ChoreKind kind, Vector3 home, float radius, NPCRoutine who)
    {
        LoadProps();
        kind = SiteKind(kind);
        foreach (Site s in props)
            if (s.kind == kind && !s.walled && IsFree(s.index, who) && WorldRouteGraph.FlatDistance(s.position, home) <= radius) return true;
        return false;
    }

    /// <summary>A free prop of <paramref name="kind"/> near home, claimed; the stand spot beside it and the point to face.</summary>
    public static bool TryClaimProp(ChoreKind kind, Vector3 home, float radius, NPCRoutine who,
                                    out long key, out Vector3 spot, out Vector3 facing)
    {
        LoadProps();
        key = -1; spot = facing = Vector3.zero;
        float extra = kind == ChoreKind.Rake ? RakeExtra : 0f;
        kind = SiteKind(kind);
        var candidates = new List<Site>();
        foreach (Site s in props)
            if (s.kind == kind && !s.walled && IsFree(s.index, who) && WorldRouteGraph.FlatDistance(s.position, home) <= radius) candidates.Add(s);
        while (candidates.Count > 0)
        {
            int pick = Random.Range(0, candidates.Count);
            Site s = candidates[pick];
            candidates.RemoveAt(pick);
            if (!StandBeside(s, extra, out spot)) continue;
            key = s.index;
            claims[key] = who;
            facing = s.work;
            if (s.faceReach > 0f)
            {
                Vector3 to = s.work - spot;
                to.y = 0f;
                if (to.sqrMagnitude > 0.01f) facing = spot + to.normalized * s.faceReach;
            }
            return true;
        }
        return false;
    }

    public static void Release(long key, NPCRoutine who)
    {
        if (key >= 0 && claims.TryGetValue(key, out NPCRoutine owner) && owner == who) claims.Remove(key);
    }

    /// <summary>A free, dry point at the site's stand-off: on its axis first (both sides for beds and hides), then around.</summary>
    static bool StandBeside(Site s, float extra, out Vector3 spot)
    {
        var dirs = new List<Vector3>();
        if (s.standAxis != Vector3.zero)
        {
            if (Random.value < 0.5f || s.kind == ChoreKind.Woodpile) { dirs.Add(s.standAxis); dirs.Add(-s.standAxis); }
            else { dirs.Add(-s.standAxis); dirs.Add(s.standAxis); }
        }
        if (s.kind == ChoreKind.Woodpile || s.standAxis == Vector3.zero)
        {
            float start = Random.value * 360f;
            for (int a = 0; a < 6; a++) dirs.Add(Quaternion.Euler(0f, start + a * 60f, 0f) * Vector3.forward);
        }
        foreach (Vector3 d in dirs)
        {
            Vector3 p = s.work + d * (s.standOff + extra);
            p.y = GroundHeight(p, s.position.y);
            // Not inside a house either (a hollow hut passes the capsule test): the hay of the barn is worked indoors.
            if (IsStandable(p) && (s.kind == ChoreKind.Hay || !BuildingEnclosure.IsWalledIn(p))) { spot = p; return true; }
        }
        spot = Vector3.zero;
        return false;
    }

    // ───────── Terrain trees ─────────

    static void LoadTrees()
    {
        if (trees != null) return;
        trees = new List<Vector3>();
        bushes = new List<Vector3>();
        foreach (Terrain t in Terrain.activeTerrains)
        {
            TerrainData data = t != null ? t.terrainData : null;
            if (data == null) continue;
            TreePrototype[] protos = data.treePrototypes;
            var isBush = new bool[protos.Length];
            for (int p = 0; p < protos.Length; p++)
            {
                string n = protos[p].prefab != null ? protos[p].prefab.name.ToLowerInvariant() : "";
                foreach (string w in NotWood) if (n.Contains(w)) { isBush[p] = true; break; }
            }
            Vector3 origin = t.GetPosition(), size = data.size;
            foreach (TreeInstance inst in data.treeInstances)
            {
                Vector3 w = origin + Vector3.Scale(inst.position, size);
                bool bush = inst.prototypeIndex >= 0 && inst.prototypeIndex < isBush.Length && isBush[inst.prototypeIndex];
                (bush ? bushes : trees).Add(w);
            }
        }
    }

    static long Cell(float x, float z) => ((long)Mathf.FloorToInt(x / EdgeCell) << 32) ^ (uint)Mathf.FloorToInt(z / EdgeCell);

    static void BuildTreeGrid()
    {
        if (treeGrid != null) return;
        treeGrid = new Dictionary<long, List<int>>();
        for (int i = 0; i < trees.Count; i++)
        {
            long c = Cell(trees[i].x, trees[i].z);
            if (!treeGrid.TryGetValue(c, out List<int> list)) treeGrid[c] = list = new List<int>();
            list.Add(i);
        }
    }

    /// <summary>
    /// Forest edge: enough trees around <paramref name="tree"/>, all on one side. <paramref name="open"/> =
    /// horizontal direction of the empty side (the opposite of the neighbours' mean direction).
    /// </summary>
    static bool IsEdgeTree(Vector3 tree, out Vector3 open)
    {
        open = Vector3.zero;
        int count = 0;
        Vector3 sum = Vector3.zero;
        int cx = Mathf.FloorToInt(tree.x / EdgeCell), cz = Mathf.FloorToInt(tree.z / EdgeCell);
        for (int dx = -1; dx <= 1; dx++)
            for (int dz = -1; dz <= 1; dz++)
            {
                if (!treeGrid.TryGetValue(((long)(cx + dx) << 32) ^ (uint)(cz + dz), out List<int> list)) continue;
                foreach (int i in list)
                {
                    Vector3 d = trees[i] - tree;
                    d.y = 0f;
                    float m = d.magnitude;
                    if (m < 0.5f || m > EdgeRadius) continue;
                    sum += d / m;
                    count++;
                }
            }
        if (count < EdgeMinNeighbours) return false;
        Vector3 mean = sum / count;
        // all on one side: the mean unit direction is long (0 for a tree inside the wood)
        if (mean.magnitude < 0.45f) return false;
        open = -mean.normalized;
        return true;
    }

    /// <summary>
    /// Woodcut: a forest-edge tree in the ring around home, the spot on its open side.
    /// Gather (<paramref name="bush"/>): a bush in the ring, the spot on the home side when free.
    /// </summary>
    public static bool TryTree(bool bush, Vector3 home, float min, float max, float reach, out Vector3 spot, out Vector3 facing)
    {
        LoadTrees();
        List<Vector3> pool = bush && bushes.Count > 0 ? bushes : trees;
        spot = facing = Vector3.zero;
        var candidates = new List<Vector3>();
        foreach (Vector3 p in pool)
        {
            float d = WorldRouteGraph.FlatDistance(p, home);
            if (d >= min && d <= max) candidates.Add(p);
        }
        if (!bush) BuildTreeGrid();
        int tries = bush ? 24 : EdgeTries;
        for (int t = 0; t < tries && candidates.Count > 0; t++)
        {
            int pick = Random.Range(0, candidates.Count);
            Vector3 tree = candidates[pick];
            candidates.RemoveAt(pick);
            Vector3 dir;
            if (bush)
            {
                Vector3 toHome = home - tree;
                toHome.y = 0f;
                dir = toHome.sqrMagnitude > 0.01f ? toHome.normalized : Vector3.forward;
            }
            else if (!IsEdgeTree(tree, out dir)) continue;
            for (int a = 0; a < 3; a++)
            {
                // straight out on the open side first, then a little to either side
                Vector3 p = tree + Quaternion.Euler(0f, a == 0 ? 0f : a == 1 ? 35f : -35f, 0f) * dir * reach;
                p.y = GroundHeight(p, tree.y);
                if (!IsStandable(p)) continue;
                if (!NPCTravel.CanReach(home, p)) break;   // deep in the jungle: another bush / tree (BUG-20261218-140632)
                spot = p;
                facing = tree;
                return true;
            }
        }
        return false;
    }

    // ───────── Ground ─────────

    public static float GroundHeight(Vector3 p, float fallback)
    {
        Terrain t = TerrainAt(p);
        return t != null ? t.SampleHeight(p) + t.GetPosition().y : fallback;
    }

    static Terrain TerrainAt(Vector3 p)
    {
        foreach (Terrain t in Terrain.activeTerrains)
        {
            if (t == null || t.terrainData == null) continue;
            Vector3 o = t.GetPosition(), s = t.terrainData.size;
            if (p.x >= o.x && p.x <= o.x + s.x && p.z >= o.z && p.z <= o.z + s.z) return t;
        }
        return null;
    }

    /// <summary>Dry, and no solid collider in a body-sized capsule (house wall, rock, trunk).</summary>
    public static bool IsStandable(Vector3 p)
    {
        if (!NPCMovement.IsDryPoint(p)) return false;
        return !Physics.CheckCapsule(p + Vector3.up * 0.5f, p + Vector3.up * 1.6f, 0.3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
    }
}
