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
    const float ChoreSpotTolerance = 0.6f;   // anchor this close to the chore spot: still on the chore
    const float ChoreWalkBack = 1.5f;        // farther than this from the spot: walks back for a bout
    static readonly Vector2 ChoreBoutSeconds = new Vector2(50f, 120f);
    static readonly Vector2 ChorePauseSeconds = new Vector2(12f, 35f);

    int choreDay = -1;
    ChoreKind choreKind;
    bool chorePicked;
    Vector3 choreSpot;
    Vector3 choreFacing;
    long choreClaim = -1;
    bool choreBout;
    float boutStartMinute;   // GameClock.TotalMinutes at the bout start (production, HamletStores)
    float nextBoutTime;
    NPCChorePose chorePose;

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
        if (questBound || choreKind == ChoreKind.None) return false;

        float h = GameClock.Instance.HourOfDay;
        if (choreKind == ChoreKind.Fish) { if (!ChoreYield.IsFishingHour(h)) return false; }   // fish bite mornings and evenings
        else if (h < workStart || h >= ChoreEndHour) return false;   // a morning gatherer goes to its workplace at noon
        if (marketPlanned && !marketDone && h >= marketHour && marketZone != null) return false;

        if (CurrentErrand == Errand.Chore)
        {
            // Gave up on the way (GiveUpErrand anchors it where it got stuck): no chore today.
            if (!chorePicked || WorldRouteGraph.FlatDistance(anchor, choreSpot) > ChoreSpotTolerance)
            {
                DropChore();
                return false;
            }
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

        if (!chorePicked && !PickChoreSpot())
        {
            DropChore();
            return false;
        }
        walk = StartTravel(Errand.Chore, choreSpot, NPCWorkplaces.NearestSettlement(choreSpot), travelSpeed, State.Travel);
        if (!walk) DropChore();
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

        if (npc != null && NPCWorkplaces.TryGetChoreKind(npc.npcRole, out ChoreKind trade)) choreKind = trade;
        else if (MustForageForFood()) choreKind = ChoreKind.Gather; // NPCRoutine.Trade.cs: the larder runs out
        else if (!hasWorkType && Random.value < ChoreYield.UntypedChoreChance) choreKind = PickUntypedChore();
        else choreKind = ChoreKind.None;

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
            for (int i = 0; i < weight; i++) options.Add(kind);
        }
        foreach (var kv in ChoreYield.UntypedMix)
        {
            if (kv.Key == ChoreKind.Gather) for (int i = 0; i < kv.Value; i++) options.Add(kv.Key);   // bushes: always some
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
                found = ChoreSites.TryTree(false, home, WoodcutMin, WoodcutMax, 1.4f, out choreSpot, out choreFacing);
                break;
            case ChoreKind.Gather:
                found = ChoreSites.TryTree(true, home, GatherMin, GatherMax, 1.0f, out choreSpot, out choreFacing);
                break;
            case ChoreKind.Fish:
                found = TryFishingSpot(out choreSpot, out choreFacing);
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
    }

    void ReleaseChoreClaim()
    {
        ChoreSites.Release(choreClaim, this);
        choreClaim = -1;
        FishingPost.Release(this);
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
        if (shore != null) { spot = shore.DrinkPoint; facing = shore.Focus; }
        else if (!FishWaters.TryShore(home, NPCWorkplaces.MaxCommute, out spot, out facing)) return false;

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

    // ───────────────────────── Work ─────────────────────────

    void ArriveAtChore()
    {
        SetAnchor(chorePicked ? choreSpot : transform.position, travelZone, Errand.Chore);
        BeginChoreBout();
    }

    void BeginChoreBout()
    {
        if (choreBout) EndChoreBout();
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
        else ChoreYield.Credit(HamletStores.Get(HamletZoneId), choreKind, minutes / 60f, ChoreYield.SourceOf(choreKind), HerbFocus);
        PublishChoreWorked(minutes / 60f); // NPCRoutine.Happenings.cs
    }

    /// <summary>Work pose while a bout runs: faces the work, plays the chore clip; stops on anything else.</summary>
    void LateUpdate()
    {
        bool working = choreBout && Current == State.Linger && CurrentErrand == Errand.Chore
                       && movement != null && !movement.IsInDialogue && !movement.IsFleeing && !movement.HasDestination;
        if (!working && choreBout) EndChoreBout();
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

        if (chorePose == null)
        {
            if (!working || animator == null) return;
            chorePose = animator.GetComponent<NPCChorePose>();
            if (chorePose == null) chorePose = animator.gameObject.AddComponent<NPCChorePose>();
        }
        chorePose.Set(working ? NPCChoreLibrary.ClipFor(choreKind) : null, choreKind);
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
            case ChoreKind.Woodcut: return -38f;   // TreeChopping_Loop: hips +38-39° from the root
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
            case ChoreKind.Woodcut: return onTheWay ? "vous partiez couper du bois en lisière de forêt" : "vous coupez du bois en lisière de forêt";
            case ChoreKind.Fish: return onTheWay ? "vous partiez pêcher" : "vous pêchez au bord de l'eau, la canne à la main";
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
    }

    struct PropShape { public ChoreKind kind; public Bounds part; public bool hasPart; public Bounds stack; public bool hasStack; }

    static readonly Dictionary<string, ChoreKind> PropKinds = new Dictionary<string, ChoreKind>
    {
        { "Hamlet_VegBed", ChoreKind.Field }, { "Hamlet_HideRack", ChoreKind.Hides }, { "Prop_Firewood", ChoreKind.Woodpile },
    };
    static readonly string[] NotWood = { "bush", "fern", "grass", "flower", "plant", "mushroom", "shrub", "reed" };

    // Clearances (m) beyond the part's half thickness: kneeling and bending lean forward.
    const float BedReach = 0.55f, HidesReach = 0.95f, BlockReach = 0.85f;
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
                props.Add(MakeSite(shape, inst, props.Count));
            }
        }
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] Sites de corvée : {props.Count} (potagers, séchoirs, tas de bois)");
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

    static bool IsFree(long key, NPCRoutine who)
    {
        return !claims.TryGetValue(key, out NPCRoutine owner) || owner == null || owner == who || !owner.isActiveAndEnabled;
    }

    public static bool HasFreeProp(ChoreKind kind, Vector3 home, float radius, NPCRoutine who)
    {
        LoadProps();
        foreach (Site s in props)
            if (s.kind == kind && IsFree(s.index, who) && WorldRouteGraph.FlatDistance(s.position, home) <= radius) return true;
        return false;
    }

    /// <summary>A free prop of <paramref name="kind"/> near home, claimed; the stand spot beside it and the point to face.</summary>
    public static bool TryClaimProp(ChoreKind kind, Vector3 home, float radius, NPCRoutine who,
                                    out long key, out Vector3 spot, out Vector3 facing)
    {
        LoadProps();
        key = -1; spot = facing = Vector3.zero;
        var candidates = new List<Site>();
        foreach (Site s in props)
            if (s.kind == kind && IsFree(s.index, who) && WorldRouteGraph.FlatDistance(s.position, home) <= radius) candidates.Add(s);
        while (candidates.Count > 0)
        {
            int pick = Random.Range(0, candidates.Count);
            Site s = candidates[pick];
            candidates.RemoveAt(pick);
            if (!StandBeside(s, out spot)) continue;
            key = s.index;
            claims[key] = who;
            facing = s.work;
            return true;
        }
        return false;
    }

    public static void Release(long key, NPCRoutine who)
    {
        if (key >= 0 && claims.TryGetValue(key, out NPCRoutine owner) && owner == who) claims.Remove(key);
    }

    /// <summary>A free, dry point at the site's stand-off: on its axis first (both sides for beds and hides), then around.</summary>
    static bool StandBeside(Site s, out Vector3 spot)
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
            Vector3 p = s.work + d * s.standOff;
            p.y = GroundHeight(p, s.position.y);
            if (IsStandable(p)) { spot = p; return true; }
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
        int tries = bush ? 12 : EdgeTries;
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
                spot = p;
                facing = tree;
                return true;
            }
        }
        return false;
    }

    // ───────── Ground ─────────

    static float GroundHeight(Vector3 p, float fallback)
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
    static bool IsStandable(Vector3 p)
    {
        if (!NPCMovement.IsDryPoint(p)) return false;
        return !Physics.CheckCapsule(p + Vector3.up * 0.5f, p + Vector3.up * 1.6f, 0.3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
    }
}
