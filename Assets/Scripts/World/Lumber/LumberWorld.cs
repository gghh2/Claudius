using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>What a woodcutter has to do next (<see cref="LumberWorld.TryGetJob"/>).</summary>
public enum LumberTask { None, Chop, Buck, Fetch }

/// <summary>A woodcutter's next step: the task, the tree or billet id, where to stand and what to face.</summary>
public struct LumberJob
{
    public LumberTask task;
    public uint id;
    public Vector3 stand;
    public Vector3 facing;
}

/// <summary>What the player can work on (<see cref="LumberWorld.TryFindPlayerTarget"/>).</summary>
public enum LumberTargetKind { None, Tree, Trunk, Billet }

/// <summary>A tree, a lying trunk or a billet within the player's reach, where to show the prompt and why it may be refused.</summary>
public struct LumberTarget
{
    public LumberTargetKind kind;
    public uint id;
    public Vector3 point;
    public Bounds shape;
    /// <summary>Not allowed here, and why (null: allowed).</summary>
    public string refusal;
    /// <summary>Share of the felling or bucking done (0..1).</summary>
    public float progress;
    public int billets;
    public float kg;
}

/// <summary>Outcome of a fell attempt (<see cref="LumberWorld.TryFell"/>).</summary>
public enum FellResult { Felled, NotReady, Occupied, Failed }

/// <summary>
/// The woodcutting of the terrain trees (SPEC_bucheronnage), world side: one source of truth for the trees
/// reserved, felled, lying, the stumps, the young trees growing back and the billets on the ground. Saved with
/// the world (<see cref="LumberSaveData"/>), never with a character. Every change goes through one request method
/// (<see cref="TryStartJob"/>, <see cref="AddChop"/>, <see cref="TryFell"/>, <see cref="AddBuck"/>,
/// <see cref="TakeBillet"/>, <see cref="DropBillet"/>, <see cref="DeliverBillet"/>) that checks then applies, so a
/// host can run them for a client later (ADR 0003).
///   - the trees: the terrain's tree instances whose prototype is fellable (<see cref="LumberConfig.FellablePrefixes"/>),
///     adults only, no giant, away from houses, hamlets and paths, with a clear fall line;
///   - felling: the instance is hidden on the tile's run-time copy (<see cref="TerrainRuntimeData"/>, never the
///     asset), the same prototype as a GameObject tips over (<see cref="FallingTree"/>), a stump stays;
///   - bucking: the lying trunk becomes N billets (<see cref="LumberConfig.BilletLength"/>);
///   - regrowth (as in Kingdoms): the stump goes after <see cref="LumberConfig.StumpDays"/>, a young tree grows on
///     the same instance by stages of scale, then the adult can be felled again. All from
///     <see cref="GameClock.TotalMinutes"/> (monotonic): a time skip or a load lands on the right stage.
/// The billets weigh and are carried on the shoulder (<see cref="ShoulderCarry"/>), delivered to the hamlet's
/// stores by <see cref="HamletStores.Add"/>.
/// Time skip (<see cref="ITimeSkipListener"/>, order 145, before the stores keeper and the NPC routines): the NPC
/// woodcutters fell abstractly during the skipped working hours (<see cref="SkipWork"/>, called by
/// NPCRoutine.LumberSkip) with the same rules and quotas; on the way back the stumps are there and the regrowth
/// has moved on.
/// </summary>
public partial class LumberWorld : MonoBehaviour, ITimeSkipListener
{
    const float CellSize = 32f;
    /// <summary>Time skip: one billet carried to the woodpile and the walk back (game minutes).</summary>
    const float SkipCarryMinutes = 8f;

    public static LumberWorld Instance { get; private set; }

    // ───────────────────────── Data ─────────────────────────

    /// <summary>A fellable terrain tree (read once from the tiles).</summary>
    struct Tree
    {
        public int tile;
        public int instance;
        public Vector3 foot;
        public float yawDeg;
        public float widthScale, heightScale;
        public Proto proto;
        public uint id;
        public float Height => proto.height * heightScale;
        public float Radius => Mathf.Max(0.08f, proto.radius * widthScale);
    }

    /// <summary>A fellable prototype: its prefab, its size at scale 1, its bark (for stumps and billets).</summary>
    class Proto
    {
        public GameObject prefab;
        public string name;
        public float height;
        public float radius;
        public Material bark;
    }

    /// <summary>A tree touched by woodcutting: reserved, then down (lying, bucked), then a stump, then growing back.</summary>
    class Felled
    {
        public uint id;
        public int tree;            // index in trees
        public string owner;        // the woodcutter (NPC name), empty when nobody
        public string hamlet;       // hamlet zone id of the owner (quota, delivery)
        public float reservedUntil;
        public float chopWork, chopNeeded;
        public bool down;
        public float felledAt;      // game minute
        public Vector3 fallDir;     // horizontal, unit
        public float fallPitch;     // final lean from the vertical (degrees)
        public bool bucked;
        public float buckWork;
        public int billets;
        // run time
        public FallingTree trunk;
        public GameObject stump;
        public float shownScale = -1f;   // scale factor shown on the terrain (-1: never set)
    }

    /// <summary>A billet: on the ground, or carried (<see cref="carrier"/> not empty).</summary>
    class Billet
    {
        public uint id;
        public uint tree;
        public string owner;
        public string hamlet;
        public string carrier;
        public Vector3 position;
        public Quaternion rotation;
        public float radius, length;
        public GameObject view;
    }

    readonly List<Terrain> terrains = new List<Terrain>();
    readonly List<Tree> trees = new List<Tree>();
    readonly Dictionary<uint, int> treeById = new Dictionary<uint, int>();
    readonly Dictionary<long, List<int>> grid = new Dictionary<long, List<int>>();
    readonly Dictionary<GameObject, Proto> protos = new Dictionary<GameObject, Proto>();
    readonly Dictionary<uint, Felled> felled = new Dictionary<uint, Felled>();
    readonly Dictionary<uint, Billet> billets = new Dictionary<uint, Billet>();
    readonly List<uint> scratch = new List<uint>();
    readonly List<Vector3> houses = new List<Vector3>();
    readonly List<Vector3> hamletPoints = new List<Vector3>();
    readonly List<Vector3> pathA = new List<Vector3>(), pathB = new List<Vector3>();
    readonly Dictionary<long, List<int>> pathGrid = new Dictionary<long, List<int>>();
    uint nextBilletId = 1;
    float nextRefresh;
    Transform root;
    /// <summary>Time skip in progress: wood of the trees felled and bucked abstractly, by hamlet (the need check counts it).</summary>
    readonly Dictionary<string, float> skipWood = new Dictionary<string, float>();   // firewood stored from the billets of the skip, per hamlet (log)
    int skipFelled;

    /// <summary>Save waiting for the world (a load applied before the scene was ready).</summary>
    static LumberSaveData pending;

    // ───────────────────────── Bootstrap ─────────────────────────

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Instance = null; pending = null; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        TryInstall();
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name == SceneNames.MainMenu) pending = null;   // the next game starts with every tree standing
        TryInstall();
    }

    static void TryInstall()
    {
        if (Instance != null) return;
        if (SceneManager.GetActiveScene().name != SceneNames.Game) return;
        if (Terrain.activeTerrains.Length == 0) return;
        var go = new GameObject("LumberWorld");
        go.AddComponent<LumberWorld>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        root = transform;
        IndexTrees();
        IndexKeepOuts();
        IndexWoodpiles();
        if (Log) Debug.Log($"[LUMBER] {trees.Count} arbres abattables indexés sur {terrains.Count} tuiles, {protos.Count} prototypes.");
        if (pending != null) { LumberSaveData p = pending; pending = null; ApplyNow(p); }
    }

    void OnEnable() { TimeSkipBus.Register(this); }
    void OnDisable() { TimeSkipBus.Unregister(this); }

    void OnDestroy()
    {
        if (Instance != this) return;
        Instance = null;
        // The saplings shown on the copies go with them (TerrainRuntimeData gives the assets back when the last user leaves).
        TerrainRuntimeData.Release(this);
    }

    static bool Log => GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC);
    static float Now => GameClock.Instance != null ? GameClock.Instance.TotalMinutes : 0f;

    // ───────────────────────── Index ─────────────────────────

    void IndexTrees()
    {
        terrains.Clear(); trees.Clear(); treeById.Clear(); grid.Clear();
        foreach (Terrain terrain in Terrain.activeTerrains)
        {
            TerrainData data = TerrainRuntimeData.Asset(terrain);
            if (data == null) continue;
            TreePrototype[] tp = data.treePrototypes;
            var map = new Proto[tp.Length];
            bool any = false;
            for (int p = 0; p < tp.Length; p++)
            {
                GameObject prefab = tp[p].prefab;
                if (prefab == null || !IsFellable(prefab.name)) continue;
                map[p] = ProtoOf(prefab);
                any |= map[p] != null;
            }
            if (!any) continue;
            int tile = terrains.Count;
            terrains.Add(terrain);
            Vector3 origin = terrain.GetPosition(), size = data.size;
            TreeInstance[] all = data.treeInstances;
            for (int i = 0; i < all.Length; i++)
            {
                TreeInstance inst = all[i];
                int p = inst.prototypeIndex;
                if (p < 0 || p >= map.Length || map[p] == null) continue;
                Vector3 foot = origin + Vector3.Scale(inst.position, size);
                var t = new Tree
                {
                    tile = tile, instance = i, foot = foot, yawDeg = inst.rotation * Mathf.Rad2Deg,
                    widthScale = inst.widthScale, heightScale = inst.heightScale, proto = map[p],
                };
                t.id = GatherNodeSet.StableId((GatherKind)210, foot);
                for (int salt = 0; treeById.ContainsKey(t.id) && salt < 4; salt++) t.id = unchecked((t.id * 16777619u) ^ (uint)trees.Count) | 1u;
                if (treeById.ContainsKey(t.id)) continue;
                treeById[t.id] = trees.Count;
                long c = Cell(foot);
                if (!grid.TryGetValue(c, out List<int> list)) grid[c] = list = new List<int>();
                list.Add(trees.Count);
                trees.Add(t);
            }
        }
    }

    static bool IsFellable(string prefabName)
    {
        foreach (string p in LumberConfig.FellablePrefixes)
            if (prefabName.StartsWith(p, System.StringComparison.Ordinal)) return true;
        return false;
    }

    Proto ProtoOf(GameObject prefab)
    {
        if (protos.TryGetValue(prefab, out Proto proto)) return proto;
        proto = new Proto { prefab = prefab, name = prefab.name };
        // Height: the meshes' bounds (first LOD = the largest); trunk radius: the root capsule, else a share of the height.
        Bounds b = default;
        bool found = false;
        Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix;
        foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            Bounds m = mf.sharedMesh.bounds;
            Matrix4x4 tr = toRoot * mf.transform.localToWorldMatrix;
            for (int k = 0; k < 8; k++)
            {
                Vector3 corner = m.center + Vector3.Scale(m.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
                Vector3 pt = tr.MultiplyPoint3x4(corner);
                if (!found) { b = new Bounds(pt, Vector3.zero); found = true; } else b.Encapsulate(pt);
            }
        }
        proto.height = found ? Mathf.Max(2f, b.max.y) : 10f;
        CapsuleCollider cap = prefab.GetComponent<CapsuleCollider>();
        proto.radius = cap != null ? cap.radius * Mathf.Abs(prefab.transform.localScale.x) : 0.025f * proto.height;
        proto.radius = Mathf.Clamp(proto.radius, 0.08f, 0.8f);
        proto.bark = LumberVisuals.BarkOf(prefab);
        protos[prefab] = proto;
        return proto;
    }

    /// <summary>Houses, hamlet centres and path segments, read once: the keep-outs of the woodcutters.</summary>
    void IndexKeepOuts()
    {
        houses.Clear(); hamletPoints.Clear(); pathA.Clear(); pathB.Clear(); pathGrid.Clear();
        foreach (NPCHome h in NPCHome.All) if (h != null) houses.Add(h.transform.position);
        foreach (NPCHamlet h in NPCHamlet.All) if (h != null) hamletPoints.Add(h.GatheringPoint);
        WorldPathNetwork net = Object.FindFirstObjectByType<WorldPathNetwork>();
        if (net == null || net.paths == null) return;
        foreach (WorldPathNetwork.Path p in net.paths)
        {
            if (p == null || p.points == null) continue;
            for (int i = 0; i + 1 < p.points.Count; i++)
            {
                Vector3 a = p.points[i], b = p.points[i + 1];
                int s = pathA.Count;
                pathA.Add(a); pathB.Add(b);
                // the segment in every cell its bounding box touches (segments are short: a few cells)
                int x0 = Mathf.FloorToInt(Mathf.Min(a.x, b.x) / CellSize), x1 = Mathf.FloorToInt(Mathf.Max(a.x, b.x) / CellSize);
                int z0 = Mathf.FloorToInt(Mathf.Min(a.z, b.z) / CellSize), z1 = Mathf.FloorToInt(Mathf.Max(a.z, b.z) / CellSize);
                if ((x1 - x0) * (z1 - z0) > 64) continue;   // a broken segment: skipped
                for (int x = x0; x <= x1; x++)
                    for (int z = z0; z <= z1; z++)
                    {
                        long c = Key(x, z);
                        if (!pathGrid.TryGetValue(c, out List<int> l)) pathGrid[c] = l = new List<int>();
                        l.Add(s);
                    }
            }
        }
    }

    static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;
    static long Cell(Vector3 p) => Key(Mathf.FloorToInt(p.x / CellSize), Mathf.FloorToInt(p.z / CellSize));

    float PathDistance(Vector3 p)
    {
        float best = float.MaxValue;
        int cx = Mathf.FloorToInt(p.x / CellSize), cz = Mathf.FloorToInt(p.z / CellSize);
        for (int dx = -1; dx <= 1; dx++)
            for (int dz = -1; dz <= 1; dz++)
            {
                if (!pathGrid.TryGetValue(Key(cx + dx, cz + dz), out List<int> list)) continue;
                foreach (int s in list)
                {
                    Vector2 a = new Vector2(pathA[s].x, pathA[s].z), b = new Vector2(pathB[s].x, pathB[s].z), q = new Vector2(p.x, p.z);
                    Vector2 ab = b - a;
                    float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector2.Dot(q - a, ab) / ab.sqrMagnitude) : 0f;
                    best = Mathf.Min(best, Vector2.Distance(q, a + ab * t));
                }
            }
        return best;
    }

    static float MinFlat(List<Vector3> points, Vector3 p)
    {
        float best = float.MaxValue;
        foreach (Vector3 q in points) best = Mathf.Min(best, WorldRouteGraph.FlatDistance(p, q));
        return best;
    }

    // ───────────────────────── Tree choice ─────────────────────────

    /// <summary>The tree is standing (not felled, not growing back) and free (or reserved by <paramref name="owner"/>).</summary>
    bool IsStandingFree(Tree t, string owner)
    {
        if (!felled.TryGetValue(t.id, out Felled f)) return true;
        return !f.down && (string.IsNullOrEmpty(f.owner) || f.owner == owner);
    }

    /// <summary>Adult, not a giant, on dry ground, away from houses, hamlets and paths (the keep-outs).</summary>
    bool IsSuitable(Tree t)
    {
        if (t.heightScale < LumberConfig.MinHeightScale || t.heightScale > LumberConfig.MaxHeightScale) return false;
        if (t.Height > LumberConfig.MaxTreeHeight) return false;
        if (!NPCMovement.IsDryPoint(t.foot)) return false;
        if (MinFlat(houses, t.foot) < LumberConfig.HouseClearance) return false;
        if (MinFlat(hamletPoints, t.foot) < LumberConfig.HamletClearance) return false;
        if (PathDistance(t.foot) < LumberConfig.PathClearance) return false;
        return true;
    }

    /// <summary>
    /// The safest fall direction: twelve bearings, the fall line clear of solid things (houses, props, rocks), the tip
    /// off the paths and away from houses; preferred toward the open side (fewer fellable trees around) and away from
    /// <paramref name="feller"/>. False when no bearing is clear.
    /// </summary>
    bool TryFallDirection(Tree t, Vector3 feller, out Vector3 dir, Transform ignore = null)
    {
        dir = Vector3.zero;
        Vector3 open = Vector3.zero;
        foreach (int j in Near(t.foot, 10f))
        {
            Vector3 d = trees[j].foot - t.foot;
            d.y = 0f;
            if (d.sqrMagnitude > 0.25f) open -= d.normalized;
        }
        Vector3 away = t.foot - feller;
        away.y = 0f;
        float length = t.Height;
        float best = float.MinValue;
        float start = Random.value * 30f;
        for (int a = 0; a < 12; a++)
        {
            Vector3 d = Quaternion.Euler(0f, start + a * 30f, 0f) * Vector3.forward;
            Vector3 tip = t.foot + d * length * 0.95f;
            if (PathDistance(tip) < LumberConfig.TipPathClearance) continue;
            if (PathDistance(t.foot + d * length * 0.5f) < LumberConfig.TipPathClearance) continue;
            if (MinFlat(houses, tip) < LumberConfig.HouseClearance * 0.5f) continue;
            if (!NPCMovement.IsDryPoint(tip)) continue;
            if (LineBlocked(t, d, length, false, ignore)) continue;
            float score = Vector3.Dot(d, open.sqrMagnitude > 0.01f ? open.normalized : Vector3.zero) * 2f
                          + (away.sqrMagnitude > 0.01f ? Vector3.Dot(d, away.normalized) * 0.5f : 0f) + Random.value * 0.3f;
            if (score > best) { best = score; dir = d; }
        }
        return best > float.MinValue;
    }

    static readonly Collider[] overlap = new Collider[64];

    /// <summary>
    /// Something solid in the fall line (<paramref name="peopleOnly"/> false), or someone (player, NPC, animal) under
    /// it (<paramref name="peopleOnly"/> true). The terrain (trees included), triggers and the buttress proxies are ignored.
    /// </summary>
    bool LineBlocked(Tree t, Vector3 dir, float length, bool peopleOnly, Transform ignore = null)
    {
        Vector3 a = t.foot + Vector3.up * 1.2f + dir * (t.Radius + 0.6f);
        Vector3 b = t.foot + Vector3.up * 1.2f + dir * length;
        float radius = peopleOnly ? Mathf.Max(1.2f, t.Radius + 1f) : 0.6f;
        int n = Physics.OverlapCapsuleNonAlloc(a, b, radius, overlap, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Collider c = overlap[i];
            if (c == null || c is TerrainCollider) continue;
            if (ignore != null && c.transform.IsChildOf(ignore)) continue;   // the feller himself
            if (c.GetComponentInParent<TreeColliderProxy>() != null) continue;
            if (c.GetComponentInParent<FallingTree>() != null) continue;
            bool person = c is CharacterController || c.GetComponentInParent<NPC>() != null || c.GetComponentInParent<PlayerVitals>() != null
                          || c.GetComponentInParent<CreatureLife>() != null;
            if (peopleOnly ? person : !person && !c.attachedRigidbody) return true;
        }
        return false;
    }

    IEnumerable<int> Near(Vector3 p, float radius)
    {
        int r = Mathf.CeilToInt(radius / CellSize);
        int cx = Mathf.FloorToInt(p.x / CellSize), cz = Mathf.FloorToInt(p.z / CellSize);
        float r2 = radius * radius;
        for (int dx = -r; dx <= r; dx++)
            for (int dz = -r; dz <= r; dz++)
            {
                if (!grid.TryGetValue(Key(cx + dx, cz + dz), out List<int> list)) continue;
                foreach (int i in list)
                {
                    Vector3 d = trees[i].foot - p;
                    if (d.x * d.x + d.z * d.z <= r2) yield return i;
                }
            }
    }

    // ───────────────────────── Requests ─────────────────────────

    /// <summary>
    /// The woodcutter's current job, if any: a reserved tree to chop, its lying trunk to buck, its billets to bring
    /// home (the nearest to <paramref name="from"/>). False: no job (<see cref="TryStartJob"/> may start one).
    /// </summary>
    public bool TryGetJob(string owner, Vector3 from, out LumberJob job)
    {
        job = default;
        if (string.IsNullOrEmpty(owner)) return false;
        foreach (Felled f in felled.Values)
        {
            if (f.owner != owner) continue;
            Tree t = trees[f.tree];
            if (!f.down)
            {
                job.task = LumberTask.Chop;
                job.id = f.id;
                job.facing = t.foot + Vector3.up * 1f;
                job.stand = StandBeside(t.foot, Side(f.fallDir), t.Radius + 0.95f);
                return true;
            }
            if (!f.bucked)
            {
                // beside the middle of the bole, on the free side
                float bole = Bole(t);
                Vector3 mid = t.foot + f.fallDir * Mathf.Sin(f.fallPitch * Mathf.Deg2Rad) * bole * 0.5f;
                mid.y = WorldRouteGraph.GroundHeight(mid, t.foot.y);
                job.task = LumberTask.Buck;
                job.id = f.id;
                job.facing = mid + Vector3.up * 0.3f;
                job.stand = StandBeside(mid, Side(f.fallDir), BilletRadius(t, 0.5f) + 1.0f);
                return true;
            }
        }
        Billet bestBillet = null;
        float bestSq = float.MaxValue;
        foreach (Billet b in billets.Values)
        {
            if (b.owner != owner || !string.IsNullOrEmpty(b.carrier)) continue;
            float d = (b.position - from).sqrMagnitude;
            if (d < bestSq) { bestSq = d; bestBillet = b; }
        }
        if (bestBillet == null) return false;
        job.task = LumberTask.Fetch;
        job.id = bestBillet.id;
        job.facing = bestBillet.position;
        Vector3 axis = bestBillet.rotation * Vector3.forward;
        job.stand = StandBeside(bestBillet.position, Vector3.Cross(Vector3.up, axis).normalized, bestBillet.radius + 0.55f);
        return true;
    }

    /// <summary>
    /// Starts a job: reserves a suitable tree in the ring around <paramref name="home"/> for <paramref name="owner"/>,
    /// if the hamlet needs wood (<see cref="LumberConfig.FellBelowLevel"/>, the billets lying counted) and its daily
    /// quota is not reached. False: no felling today (the caller keeps its old chore).
    /// </summary>
    public bool TryStartJob(string owner, string hamlet, Vector3 home, HamletStores store, out LumberJob job)
    {
        job = default;
        if (string.IsNullOrEmpty(owner)) return false;
        hamlet = hamlet ?? "";
        DropUnreachableReservation(owner, home);   // reserved before the forest-edge rule (old saves): checked once
        ReconsiderFarReservation(owner, hamlet, home);   // reserved before the nearest-first rule: a nearer tree wins
        if (TryGetJob(owner, home, out job)) return true;
        if (store != null)
        {
            float level = (store.Amount(HamletResource.Firewood) + PendingFirewood(hamlet)) / Mathf.Max(1f, store.Capacity(HamletResource.Firewood));
            if (level >= LumberConfig.FellBelowLevel) return false;
        }
        if (FelledToday(hamlet) >= LumberConfig.MaxTreesPerHamletPerDay) return false;
        return ReserveTree(owner, hamlet, home) != null && TryGetJob(owner, home, out job);
    }

    const int ReserveTries = 80;          // candidates checked, nearest first (the checks plan a walk each)
    const float NearestJitter = 0.2f;     // +-20 % on the distance: not always the very same tree

    /// <summary>A suitable tree in the ring around (the nearest that passes) <paramref name="home"/> reserved for <paramref name="owner"/>, or null (none).</summary>
    Felled ReserveTree(string owner, string hamlet, Vector3 home)
    {
        var candidates = new List<int>();
        foreach (int i in Near(home, LumberConfig.SearchMax))
        {
            if (WorldRouteGraph.FlatDistance(trees[i].foot, home) < LumberConfig.SearchMin) continue;
            if (!IsStandingFree(trees[i], owner) || felled.ContainsKey(trees[i].id)) continue;
            if (unreachable.Contains(trees[i].id)) continue;   // a woodcutter could not get there
            candidates.Add(i);
        }
        // Nearest first, a little shuffled (BUG-20261218-152637: a uniform pick in the 25-150 m ring almost always
        // fell far away, most trees of a ring being in its outer part; the woodcutter walked past trees to reach it).
        var order = new Dictionary<int, float>(candidates.Count);
        foreach (int i in candidates)
            order[i] = WorldRouteGraph.FlatDistance(trees[i].foot, home) * Random.Range(1f - NearestJitter, 1f + NearestJitter);
        candidates.Sort((a, b) => order[a].CompareTo(order[b]));
        for (int k = 0; k < candidates.Count && k < ReserveTries; k++)
        {
            int i = candidates[k];
            Tree t = trees[i];
            if (!IsSuitable(t)) continue;
            if (!TryFallDirection(t, home, out Vector3 dir)) continue;
            if (!Approachable(t, dir, home)) continue;   // deep in the forest: no way in (BUG-20261218-140632)
            var f = new Felled
            {
                id = t.id, tree = i, owner = owner, hamlet = hamlet ?? "",
                reservedUntil = Now + LumberConfig.ReservationMinutes,
                chopNeeded = Mathf.Clamp(t.Radius * 20f * LumberConfig.ChopMinutesPerDm, LumberConfig.MinChopMinutes, LumberConfig.MaxChopMinutes),
                fallDir = dir,
            };
            felled[t.id] = f;
            if (Log) Debug.Log($"[LUMBER] {owner} réserve un {t.proto.name} de {t.Height:F0} m (Ø {t.Radius * 200f:F0} cm) à {WorldRouteGraph.FlatDistance(t.foot, home):F0} m de chez lui, {f.chopNeeded:F0} min de hache.");
            return f;
        }
        return null;
    }

    /// <summary>
    /// A tree reserved by <paramref name="owner"/>, standing and not chopped yet, that fails <see cref="Approachable"/>
    /// (reserved before the rule, BUG-20261218-143145): given up at once, another one is picked.
    /// </summary>
    void DropUnreachableReservation(string owner, Vector3 home)
    {
        foreach (Felled f in felled.Values)
        {
            if (f.owner != owner || f.down || f.chopWork > 0f) continue;
            if (Approachable(trees[f.tree], f.fallDir, home)) return;
            MarkUnreachable(f.id, owner);
            return;
        }
    }

    /// <summary>
    /// A tree reserved by <paramref name="owner"/> far away, standing and not chopped yet (reserved by the old uniform
    /// pick, BUG-20261218-152637): released if a suitable tree <see cref="NearerByAtLeast"/> nearer can be reserved
    /// instead. Once per woodcutter and session (each try plans walks).
    /// </summary>
    void ReconsiderFarReservation(string owner, string hamlet, Vector3 home)
    {
        if (!reconsidered.Add(owner)) return;
        Felled old = null;
        foreach (Felled f in felled.Values)
            if (f.owner == owner && !f.down && f.chopWork <= 0f) { old = f; break; }
        if (old == null) return;
        float oldDist = WorldRouteGraph.FlatDistance(trees[old.tree].foot, home);
        felled.Remove(old.id);
        Felled nearer = ReserveTree(owner, hamlet, home);
        if (nearer != null && nearer.id != old.id
            && WorldRouteGraph.FlatDistance(trees[nearer.tree].foot, home) <= oldDist - NearerByAtLeast)
        {
            if (Log) Debug.Log($"[LUMBER] {owner} laisse son arbre à {oldDist:F0} m pour un plus proche.");
            return;
        }
        if (nearer != null) felled.Remove(nearer.id);
        felled[old.id] = old;
    }

    const float NearerByAtLeast = 15f;   // m: not worth changing trees for less
    readonly HashSet<string> reconsidered = new HashSet<string>();

    /// <summary>Trees a woodcutter could not reach (way blocked): never picked again this session.</summary>
    readonly HashSet<uint> unreachable = new HashSet<uint>();

    /// <summary>
    /// The woodcutter gave up on the way to its reserved tree (blocked): the reservation goes and the tree is not
    /// picked again (BUG-20261218-140632). Only a tree still standing and not yet chopped by <paramref name="owner"/>.
    /// </summary>
    public void MarkUnreachable(uint id, string owner)
    {
        if (!felled.TryGetValue(id, out Felled f) || f.down || f.owner != owner) return;
        felled.Remove(id);
        unreachable.Add(id);
        if (Log) Debug.Log($"[LUMBER] {owner} n'arrive pas jusqu'à l'arbre réservé : abandonné, un autre la prochaine fois.");
    }

    /// <summary>
    /// A tree at the forest edge that a woodcutter can walk to: its foot near a path (<see cref="LumberConfig.MaxFromPath"/>)
    /// and the last leg of the walk from <paramref name="home"/> (the path to the stand beside it) free of a wall of
    /// trunks or rocks. Deep jungle trees are left alone (a woodcutter there got stuck against the giants).
    /// </summary>
    bool Approachable(Tree t, Vector3 fallDir, Vector3 home)
    {
        if (PathDistance(t.foot) > LumberConfig.MaxFromPath) return false;
        Vector3 stand = StandBeside(t.foot, Side(fallDir), t.Radius + 0.95f);
        return NPCTravel.CanReach(home, stand);
    }

    /// <summary>Axe work on a reserved tree (game minutes). True when it is ready to fall (<see cref="TryFell"/>).</summary>
    public bool AddChop(uint id, string owner, float minutes)
    {
        if (!felled.TryGetValue(id, out Felled f) || f.down || f.owner != owner) return false;
        f.chopWork += Mathf.Max(0f, minutes);
        f.reservedUntil = Now + LumberConfig.ReservationMinutes;
        if (owner == LumberConfig.PlayerOwner) NetForwardChop(f, false);   // a network client: the host's copy too
        return f.chopWork >= f.chopNeeded;
    }

    /// <summary>Share of the bucking done (0..1), or -1 if the tree is not a lying trunk.</summary>
    public float BuckProgress(uint id)
    {
        if (!felled.TryGetValue(id, out Felled f) || !f.down || f.bucked) return -1f;
        return Mathf.Clamp01(f.buckWork / Mathf.Max(1f, BuckMinutes(trees[f.tree]) * f.billets));
    }

    /// <summary>Share of the felling done (0..1), or -1 if the tree is not being cut.</summary>
    public float ChopProgress(uint id) => felled.TryGetValue(id, out Felled f) && !f.down ? Mathf.Clamp01(f.chopWork / Mathf.Max(1f, f.chopNeeded)) : -1f;

    /// <summary>
    /// The tree falls if the work is done and nobody stands in the fall line (<paramref name="force"/>: falls anyway,
    /// after the feller's warnings). The fall direction is checked again (something may have come since).
    /// </summary>
    public FellResult TryFell(uint id, Transform feller, bool force)
    {
        if (!felled.TryGetValue(id, out Felled f) || f.down) return FellResult.Failed;
        if (f.chopWork < f.chopNeeded && !force) return FellResult.NotReady;
        Tree t = trees[f.tree];
        Vector3 from = feller != null ? feller.position : t.foot - f.fallDir;
        if (LineBlocked(t, f.fallDir, t.Height, false, feller) && !TryFallDirection(t, from, out f.fallDir, feller)) return FellResult.Failed;
        if (!force && LineBlocked(t, f.fallDir, t.Height, true, feller)) return FellResult.Occupied;
        Fell(f, true, feller);
        if (f.owner == LumberConfig.PlayerOwner) NetForwardFell(f);   // a network client: it falls on the host too
        return FellResult.Felled;
    }

    void Fell(Felled f, bool animate, Transform feller = null, bool spawnTrunk = true)
    {
        Tree t = trees[f.tree];
        f.down = true;
        f.felledAt = Now;
        f.fallPitch = RestPitch(t, f.fallDir);
        f.billets = Mathf.Clamp(Mathf.FloorToInt(Bole(t) / LumberConfig.BilletLength), LumberConfig.MinBillets, LumberConfig.MaxBillets);
        SetInstanceScale(f, 0f);
        ShowStump(f, true);
        if (!spawnTrunk) return;   // time skip: bucked at once (SkipWork)
        f.trunk = FallingTree.Spawn(root, t.proto.prefab, t.foot, t.yawDeg, t.widthScale, t.heightScale, t.Radius, t.Height,
                                    f.fallDir, f.fallPitch, animate, feller);
        if (Log) Debug.Log($"[LUMBER] {t.proto.name} abattu par {Who(f)} ({f.billets} billes à débiter), chute vers {Bearing(f.fallDir)}.");
    }

    /// <summary>Saw/axe work on a lying trunk (game minutes). True when it is all cut: the billets lie on the ground.</summary>
    public bool AddBuck(uint id, string owner, float minutes)
    {
        if (!felled.TryGetValue(id, out Felled f) || !f.down || f.bucked) return false;
        if (f.trunk != null && f.trunk.Falling) return false;
        if (!string.IsNullOrEmpty(owner) && !string.IsNullOrEmpty(f.owner) && f.owner != owner) return false;
        Tree t = trees[f.tree];
        f.buckWork += Mathf.Max(0f, minutes);
        float per = Mathf.Max(LumberConfig.MinBuckMinutes, t.Radius * 20f * LumberConfig.BuckMinutesPerDm);
        if (f.buckWork < per * f.billets) return false;
        Buck(f);
        if (owner == LumberConfig.PlayerOwner) NetForwardBuck(id);   // a network client: the host's billets replace ours
        return true;
    }

    void Buck(Felled f)
    {
        Tree t = trees[f.tree];
        f.bucked = true;
        Vector3 axis = Quaternion.AngleAxis(f.fallPitch, Vector3.Cross(Vector3.up, f.fallDir)) * Vector3.up;
        Vector3 pivot = t.foot + Vector3.up * LumberConfig.StumpHeight;
        for (int i = 0; i < f.billets; i++)
        {
            float s = 0.3f + (i + 0.5f) * (LumberConfig.BilletLength + 0.08f);
            Vector3 p = pivot + axis * s;
            float r = BilletRadius(t, s / Mathf.Max(1f, t.Height));
            p.y = WorldRouteGraph.GroundHeight(p, p.y) + r;
            Quaternion rot = Quaternion.LookRotation(Quaternion.Euler(0f, Random.Range(-8f, 8f), 0f) * f.fallDir, Vector3.up);
            AddBillet(new Billet
            {
                id = NewBilletId(), tree = f.id, owner = f.owner, hamlet = f.hamlet, position = p, rotation = rot,
                radius = r, length = LumberConfig.BilletLength,
            });
        }
        if (f.trunk != null) Destroy(f.trunk.gameObject);
        f.trunk = null;
        if (Log) Debug.Log($"[LUMBER] Tronc débité en {f.billets} billes par {Who(f)}.");
        f.owner = "";   // the billets keep their owner; the tree is the world's again (regrowth)
    }

    /// <summary>
    /// Takes billet <paramref name="id"/> off the ground for <paramref name="carrier"/>; returns its view (to put on
    /// the shoulder), null if it is gone or already carried. Its weight: <see cref="BilletKg"/>.
    /// </summary>
    public GameObject TakeBillet(uint id, string carrier)
    {
        if (!billets.TryGetValue(id, out Billet b) || !string.IsNullOrEmpty(b.carrier) || string.IsNullOrEmpty(carrier)) return null;
        if (NetLocalOnly(id)) return null;   // a network client's own bucking: the host's billet replaces it in a moment
        b.carrier = carrier;
        if (b.view == null) b.view = LumberVisuals.BuildBillet(root, BarkOfTree(b.tree), b.radius, b.length);
        SetBilletPhysical(b.view, false);
        LumberAudio.Play(LumberAudio.Kind.BilletPick, b.position);
        if (carrier == LumberConfig.PlayerOwner) NetForwardTake(id);   // a network client: on the host's shoulder list too
        return b.view;
    }

    /// <summary>The billet is put down at <paramref name="position"/> (interrupted on the way): on the ground again.</summary>
    public void DropBillet(uint id, Vector3 position, Vector3 forward)
    {
        if (!billets.TryGetValue(id, out Billet b)) return;
        if (b.carrier == LumberConfig.PlayerOwner) NetForwardDrop(id, position, forward);   // a network client
        b.carrier = "";
        forward.y = 0f;
        b.rotation = Quaternion.LookRotation(Quaternion.Euler(0f, 90f, 0f) * (forward.sqrMagnitude > 0.01f ? forward.normalized : Vector3.forward), Vector3.up);
        b.position = new Vector3(position.x, WorldRouteGraph.GroundHeight(position, position.y) + b.radius, position.z);
        PlaceBilletView(b);
        LumberAudio.Play(LumberAudio.Kind.BilletDrop, b.position);
    }

    /// <summary>
    /// The billet reaches the hamlet: <see cref="LumberConfig.FirewoodPerBillet"/> into <paramref name="store"/>
    /// (<see cref="HamletStores.Add"/>), the billet goes (on the woodpile). Returns the whole units stored.
    /// </summary>
    public int DeliverBillet(uint id, HamletStores store)
    {
        if (!billets.TryGetValue(id, out Billet b)) return 0;
        billets.Remove(id);
        if (b.view != null) Destroy(b.view);
        LumberAudio.Play(LumberAudio.Kind.BilletDrop, b.position);
        int stored = store != null ? store.Add(HamletResource.Firewood, LumberConfig.FirewoodPerBillet, LumberConfig.DeliverySource) : 0;
        if (Log) Debug.Log($"[LUMBER] Bille livrée à {(store != null ? store.DisplayName : "personne")} : +{stored} bois.");
        return stored;
    }

    /// <summary>
    /// World request (ADR 0003, <see cref="RequestFeedback"/>): the player <paramref name="who"/> lays the billet he
    /// carries (<paramref name="id"/>) on <paramref name="store"/>'s woodpile. Refused (the billet stays on his shoulder)
    /// when it is not his or the woodpile is full (<paramref name="refusal"/>: why, null = nothing to say).
    /// World: the billet gone, firewood into the hamlet's stores, the reputation (a gift of wood). Character: nothing
    /// (the billet on the shoulder is world state: <see cref="LumberConfig.PlayerOwner"/> carries it).
    /// </summary>
    public bool TryDeliverBillet(PlayerIdentity who, uint id, HamletStores store, out int stored, out string refusal)
    {
        stored = 0;
        refusal = null;
        if (who == null || store == null || !billets.TryGetValue(id, out Billet b) || b.carrier != LumberConfig.PlayerOwner) return false;
        // A remote player's request (tomorrow): the host checks he stands at that woodpile (the local one was checked by his prompt).
        if (!who.IsLocal && (!TryNearestWoodpile(who.transform.position, LumberConfig.PlayerDepositReach, out _, out HamletStores near) || near != store))
            return false;
        float before = store.Level01(HamletResource.Firewood);
        if (before >= 0.999f)
        {
            refusal = $"Le tas de bois de {store.DisplayName} est plein";
            return false;
        }
        // Network client (lot mp_requetes_2): the stores are the host's; its answer brings the toast (stored -1: sent).
        if (WorldRequests.Routes(who)) { SendDeliver(id, store); stored = -1; return true; }
        stored = DeliverBillet(id, store);
        if (stored > 0) ReputationSources.OnGiven(store, HamletResource.Firewood, stored, before, null);
        return true;
    }

    /// <summary>Weight of a billet (kg), 0 if unknown.</summary>
    public float BilletKg(uint id) => billets.TryGetValue(id, out Billet b) ? LumberConfig.BilletKg(b.radius, b.length) : 0f;

    /// <summary>Gives up every job of <paramref name="owner"/> (the tree reserved is free; its billets stay on the ground for anyone).</summary>
    public void ReleaseOwner(string owner)
    {
        scratch.Clear();
        foreach (Felled f in felled.Values) if (f.owner == owner && !f.down) scratch.Add(f.id);
        foreach (uint id in scratch) felled.Remove(id);
    }

    // ───────────────────────── Player (SPEC_bucheronnage §6) ─────────────────────────

    /// <summary>
    /// What the player at <paramref name="from"/> can work on, within <paramref name="reach"/> of the trunk's surface or
    /// the billet: a billet on the ground first, then a lying trunk, then a standing fellable tree. A tree that may not
    /// be felled here comes with its reason (<see cref="LumberTarget.refusal"/>). The player is passed in: nothing here
    /// knows « the » player (ADR 0003).
    /// </summary>
    public bool TryFindPlayerTarget(Vector3 from, float reach, string owner, out LumberTarget target)
    {
        target = default;
        // A billet on the ground.
        float best = float.MaxValue;
        foreach (Billet b in billets.Values)
        {
            if (!string.IsNullOrEmpty(b.carrier)) continue;
            float d = Vector3.Distance(Flat(b.position), Flat(from));
            if (d > reach + b.length * 0.5f || d >= best) continue;
            best = d;
            target = new LumberTarget
            {
                kind = LumberTargetKind.Billet, id = b.id, point = b.position,
                shape = new Bounds(b.position, new Vector3(b.length, b.radius * 2f + 0.2f, b.length)),
                kg = LumberConfig.BilletKg(b.radius, b.length),
            };
        }
        if (target.kind != LumberTargetKind.None) return true;

        // A lying trunk (its bole, where the billets are cut).
        foreach (Felled f in felled.Values)
        {
            if (!f.down || f.bucked || f.trunk == null || f.trunk.Falling) continue;
            Tree t = trees[f.tree];
            Vector3 axis = Quaternion.AngleAxis(f.fallPitch, Vector3.Cross(Vector3.up, f.fallDir)) * Vector3.up;
            Vector3 a = t.foot + Vector3.up * LumberConfig.StumpHeight, b = a + axis * Bole(t);
            Vector3 p = ClosestOnSegment(a, b, from);
            float d = Vector3.Distance(Flat(p), Flat(from)) - t.Radius;
            if (d > reach || d >= best) continue;
            best = d;
            target = new LumberTarget
            {
                kind = LumberTargetKind.Trunk, id = f.id, point = p, billets = f.billets,
                shape = new Bounds(p, Vector3.one * (t.Radius * 2f + 0.6f)),
                progress = Mathf.Clamp01(f.buckWork / Mathf.Max(1f, BuckMinutes(t) * f.billets)),
                refusal = !string.IsNullOrEmpty(f.owner) && f.owner != owner ? "C'est l'arbre d'un bûcheron du hameau : à lui de le débiter" : null,
            };
        }
        if (target.kind != LumberTargetKind.None) return true;

        // A standing fellable tree.
        foreach (int i in Near(from, reach + 3f))
        {
            Tree t = trees[i];
            float d = Vector3.Distance(Flat(t.foot), Flat(from)) - t.Radius;
            if (d > reach || d >= best) continue;
            string refusal = null;
            if (felled.TryGetValue(t.id, out Felled f))
            {
                if (f.down) continue;   // a stump, a young tree
                if (!string.IsNullOrEmpty(f.owner) && f.owner != owner) refusal = "Un bûcheron du hameau a déjà entamé cet arbre";
            }
            if (refusal == null) refusal = Refusal(t);
            best = d;
            target = new LumberTarget
            {
                kind = LumberTargetKind.Tree, id = t.id, point = t.foot + Vector3.up * 1.2f, refusal = refusal,
                shape = new Bounds(t.foot + Vector3.up * 1.5f, new Vector3(2f * t.Radius + 0.3f, 2.8f, 2f * t.Radius + 0.3f)),
                progress = f != null && !f.down ? Mathf.Clamp01(f.chopWork / Mathf.Max(1f, f.chopNeeded)) : 0f,
            };
        }
        return target.kind != LumberTargetKind.None;
    }

    /// <summary>Why the player may not fell <paramref name="t"/> (null: allowed). Same rules as the woodcutters.</summary>
    string Refusal(Tree t)
    {
        if (t.heightScale < LumberConfig.MinHeightScale) return "Cet arbre est trop jeune";
        if (t.heightScale > LumberConfig.MaxHeightScale || t.Height > LumberConfig.MaxTreeHeight) return "Trop gros pour une hache";
        if (MinFlat(houses, t.foot) < LumberConfig.HouseClearance || MinFlat(hamletPoints, t.foot) < LumberConfig.HamletClearance)
            return "Pas ici : cet arbre est trop près des maisons";
        if (PathDistance(t.foot) < LumberConfig.PathClearance) return "Pas ici : il tomberait sur le sentier";
        if (!NPCMovement.IsDryPoint(t.foot)) return "Les pieds dans l'eau, impossible";
        return null;
    }

    /// <summary>
    /// The player starts (or resumes) cutting tree <paramref name="id"/>: reserved for <paramref name="owner"/>, the fall
    /// direction chosen away from <paramref name="feller"/>. False with the reason when it may not be felled.
    /// </summary>
    public bool TryReserveTree(uint id, string owner, Transform feller, out string refusal)
    {
        refusal = null;
        if (!treeById.TryGetValue(id, out int i)) { refusal = "Cet arbre ne s'abat pas"; return false; }
        Tree t = trees[i];
        if (felled.TryGetValue(id, out Felled f))
        {
            if (f.down) { refusal = "Il est déjà à terre"; return false; }
            if (f.owner == owner) { f.reservedUntil = Now + LumberConfig.ReservationMinutes; return true; }
            if (!string.IsNullOrEmpty(f.owner)) { refusal = "Un bûcheron du hameau a déjà entamé cet arbre"; return false; }
        }
        refusal = Refusal(t);
        if (refusal != null) return false;
        if (!TryFallDirection(t, feller != null ? feller.position : t.foot, out Vector3 dir, feller))
        {
            refusal = "Pas de place pour le faire tomber sans dégâts";
            return false;
        }
        felled[id] = new Felled
        {
            id = id, tree = i, owner = owner, hamlet = "", reservedUntil = Now + LumberConfig.ReservationMinutes, fallDir = dir,
            chopNeeded = Mathf.Clamp(t.Radius * 20f * LumberConfig.ChopMinutesPerDm, LumberConfig.MinChopMinutes, LumberConfig.MaxChopMinutes),
        };
        if (Log) Debug.Log($"[LUMBER] {owner} entame un {t.proto.name} de {t.Height:F0} m, chute prévue vers {Bearing(dir)}.");
        if (owner == LumberConfig.PlayerOwner) NetForwardReserve(felled[id]);   // a network client: reserved on the host too
        return true;
    }

    /// <summary>Radius and length of billet <paramref name="id"/> (for the shoulder); false if unknown.</summary>
    public bool BilletSize(uint id, out float radius, out float length)
    {
        radius = length = 0f;
        if (!billets.TryGetValue(id, out Billet b)) return false;
        radius = b.radius;
        length = b.length;
        return true;
    }

    // ───────── Woodpiles (the hamlets' Prop_Firewood) ─────────

    readonly List<Vector3> woodpiles = new List<Vector3>();

    void IndexWoodpiles()
    {
        woodpiles.Clear();
        foreach (PathPropRenderer r in Object.FindObjectsByType<PathPropRenderer>(FindObjectsSortMode.None))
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
                if (inst.prefab == prefab) woodpiles.Add(inst.position);
            }
        }
    }

    /// <summary>The hamlet woodpile nearest <paramref name="from"/> within <paramref name="radius"/> (m), and its hamlet's stores.</summary>
    public bool TryNearestWoodpile(Vector3 from, float radius, out Vector3 pile, out HamletStores store)
    {
        pile = Vector3.zero;
        store = null;
        float bestSq = radius * radius;
        bool found = false;
        foreach (Vector3 w in woodpiles)
        {
            Vector3 d = w - from;
            d.y = 0f;
            if (d.sqrMagnitude < bestSq) { bestSq = d.sqrMagnitude; pile = w; found = true; }
        }
        if (!found) return false;
        NPCHamlet hamlet = NPCHamlet.Nearest(pile);
        if (hamlet != null && WorldRouteGraph.FlatDistance(hamlet.GatheringPoint, pile) <= LumberConfig.WoodpileHamletRadius)
            store = HamletStores.ForHamlet(hamlet);
        return store != null;
    }

    static Vector3 Flat(Vector3 p) => new Vector3(p.x, 0f, p.z);

    static Vector3 ClosestOnSegment(Vector3 a, Vector3 b, Vector3 p)
    {
        Vector3 ab = b - a;
        float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
        return a + ab * t;
    }

    static float BuckMinutes(Tree t) => Mathf.Max(LumberConfig.MinBuckMinutes, t.Radius * 20f * LumberConfig.BuckMinutesPerDm);

    // ───────────────────────── Quotas ─────────────────────────

    /// <summary>Firewood still lying in billets for <paramref name="hamlet"/> (units).</summary>
    public float PendingFirewood(string hamlet)
    {
        int n = 0;
        foreach (Billet b in billets.Values) if (b.hamlet == hamlet) n++;
        return n * LumberConfig.FirewoodPerBillet;
    }

    int FelledToday(string hamlet) => FelledOn(hamlet, GameClock.Instance != null ? GameClock.Instance.Day : 0);

    /// <summary>Trees of <paramref name="hamlet"/> felled on game day <paramref name="today"/> (1-based), the tree being cut included.</summary>
    int FelledOn(string hamlet, int today)
    {
        int n = 0;
        foreach (Felled f in felled.Values)
        {
            if (f.hamlet != hamlet) continue;
            if (!f.down) { n++; continue; }   // the tree being cut counts
            if (1 + Mathf.FloorToInt(f.felledAt / LumberConfig.MinutesPerDay) == today) n++;
        }
        return n;
    }

    // ───────────────────────── Time skip ─────────────────────────

    public int SkipOrder => 145;   // before the stores keeper (150: chore yield, fire) and the NPC routines (200)

    /// <summary>The skipped span, day by day: each NPC woodcutter's working hours become abstract felling (NPCRoutine.LumberSkip).</summary>
    public void OnTimeSkipped(TimeSkip skip)
    {
        skipWood.Clear();
        skipFelled = 0;
        float from = skip.FromMinutes;
        while (from < skip.ToMinutes && !NetSession.IsClientOnly)   // a network client: the host's woodcutters (lot mp_requetes_2)
        {
            float dayEnd = (Mathf.Floor(from / LumberConfig.MinutesPerDay) + 1f) * LumberConfig.MinutesPerDay;
            float to = Mathf.Min(skip.ToMinutes, dayEnd);
            var routines = NPCRoutine.Active;
            for (int i = 0; i < routines.Count; i++)
                if (routines[i] != null) routines[i].LumberSkip(from, to);
            from = to;
        }
        float stored = 0f;
        foreach (float w in skipWood.Values) stored += w;
        skipWood.Clear();
        Refresh();   // stumps, young trees: the stages of the arrival minute
        if (Log) Debug.Log($"[LUMBER] Saut de {skip.Hours:F1} h : {skipFelled} arbre(s) abattu(s) par les bûcherons, {stored:F0} bois rangé(s) dans les réserves. {Report()}");
    }

    /// <summary>
    /// Time skip request: <paramref name="minutes"/> of woodcutting work of <paramref name="owner"/> during [from, to)
    /// (one game day at most), done abstractly with the real day's rules. Its job first (as <see cref="TryGetJob"/>): the
    /// reserved tree chopped and felled, the lying trunk bucked, its billets left on the ground carried to the stores
    /// (<see cref="DeliverBillet"/>); then new trees (<see cref="ReserveTree"/>: same ring, adults, keep-outs, a clear fall
    /// line) while the hamlet needs wood (<see cref="LumberConfig.FellBelowLevel"/>, the wood felled in the skip counted)
    /// and its daily quota allows (<see cref="LumberConfig.MaxTreesPerHamletPerDay"/>). A tree felled in the skip keeps
    /// its stump from its felling minute and grows back from there; the trunk is bucked and carried in the same block.
    /// bois_saut (user decision of 2026-12-16: the wood of a skip comes from the billets delivered): the billets of the
    /// trees bucked in the skip go into <paramref name="store"/> like the real day's (<see cref="DeliverBillet"/>:
    /// <see cref="LumberConfig.FirewoodPerBillet"/> each, <see cref="LumberConfig.DeliverySource"/>). The stores keeper no
    /// longer pays the Woodcut chore of the skipped hours (HamletStoresKeeper.ProduceDuring): no double count.
    /// Work left over (a tree not through, a trunk not all cut) stays for the real day.
    /// <paramref name="unusedMinutes"/>: the work minutes left when no tree was felled any more (stores at their level,
    /// daily quota, no suitable tree): the real day spends them at the old forest-edge chore (NPCRoutine.Lumber.cs
    /// header), the caller pays them the same way (<see cref="NPCRoutine.LumberSkip"/>). Returns the trees felled.
    /// </summary>
    public int SkipWork(string owner, string hamlet, Vector3 home, HamletStores store, float minutes, float from, float to)
        => SkipWork(owner, hamlet, home, store, minutes, from, to, out _);

    /// <summary><see cref="SkipWork(string, string, Vector3, HamletStores, float, float, float)"/>, with the minutes no felling used.</summary>
    public int SkipWork(string owner, string hamlet, Vector3 home, HamletStores store, float minutes, float from, float to, out float unusedMinutes)
    {
        unusedMinutes = 0f;
        if (string.IsNullOrEmpty(owner) || minutes <= 0f || to <= from) return 0;
        hamlet = hamlet ?? "";
        int day = 1 + Mathf.FloorToInt(from / LumberConfig.MinutesPerDay);
        float budget = minutes;
        int felledHere = 0;
        for (int guard = 0; guard < 32 && budget > 0.5f; guard++)
        {
            Felled f = null;
            foreach (Felled g in felled.Values)
                if (g.owner == owner && (!g.down || !g.bucked)) { f = g; break; }
            if (f == null)
            {
                Billet lying = null;
                foreach (Billet b in billets.Values)
                    if (b.owner == owner && string.IsNullOrEmpty(b.carrier)) { lying = b; break; }
                if (lying != null)
                {
                    budget -= SkipCarryMinutes;
                    DeliverBillet(lying.id, store);
                    continue;
                }
                if (!SkipNeedsWood(store, hamlet) || FelledOn(hamlet, day) >= LumberConfig.MaxTreesPerHamletPerDay) { unusedMinutes = budget; break; }
                f = ReserveTree(owner, hamlet, home);
                if (f == null) { unusedMinutes = budget; break; }   // no suitable tree: the forest-edge chore (caller)
            }
            Tree t = trees[f.tree];
            float buckNeed = Mathf.Max(0f, BuckMinutes(t) * Mathf.Max(1, f.billets) - f.buckWork);
            if (!f.down)
            {
                float need = Mathf.Max(0f, f.chopNeeded - f.chopWork);
                if (budget < need)
                {
                    f.chopWork += budget;
                    f.reservedUntil = Now + LumberConfig.ReservationMinutes;
                    break;
                }
                budget -= need;
                f.chopWork = f.chopNeeded;
                // the same safety as TryFell: no clear fall line any more -> another tree
                if (LineBlocked(t, f.fallDir, t.Height, false) && !TryFallDirection(t, t.foot - f.fallDir, out f.fallDir))
                {
                    felled.Remove(f.id);
                    continue;
                }
                int billetsIfFelled = Mathf.Clamp(Mathf.FloorToInt(Bole(t) / LumberConfig.BilletLength), LumberConfig.MinBillets, LumberConfig.MaxBillets);
                buckNeed = BuckMinutes(t) * billetsIfFelled;
                Fell(f, false, null, budget < buckNeed);   // a trunk only if it stays lying after the skip
                f.felledAt = Mathf.Lerp(from, to, Mathf.Clamp01(1f - budget / minutes));
                felledHere++;
            }
            if (budget < buckNeed)
            {
                f.buckWork += budget;
                if (f.trunk == null)
                    f.trunk = FallingTree.Spawn(root, t.proto.prefab, t.foot, t.yawDeg, t.widthScale, t.heightScale, t.Radius, t.Height,
                                                f.fallDir, f.fallPitch, false);
                break;
            }
            budget -= buckNeed + f.billets * SkipCarryMinutes;   // bucked, then the billets carried home one by one
            f.buckWork = BuckMinutes(t) * f.billets;
            f.bucked = true;
            if (f.trunk != null) Destroy(f.trunk.gameObject);
            f.trunk = null;
            f.owner = "";
            // The billets reach the woodpile: the hamlet's wood, as on a real day (bois_saut).
            int stored = store != null ? store.Add(HamletResource.Firewood, f.billets * LumberConfig.FirewoodPerBillet, LumberConfig.DeliverySource) : 0;
            skipWood.TryGetValue(hamlet, out float w);
            skipWood[hamlet] = w + stored;
        }
        skipFelled += felledHere;
        if (Log && felledHere > 0) Debug.Log($"[LUMBER] Saut : {owner} a abattu {felledHere} arbre(s) pour {hamlet}.");
        return felledHere;
    }

    /// <summary><see cref="TryStartJob"/>'s need check during a skip: the wood felled earlier in the skip is in the stores already (bois_saut).</summary>
    bool SkipNeedsWood(HamletStores store, string hamlet)
    {
        if (store == null) return true;
        float level = (store.Amount(HamletResource.Firewood) + PendingFirewood(hamlet)) / Mathf.Max(1f, store.Capacity(HamletResource.Firewood));
        return level < LumberConfig.FellBelowLevel;
    }

    // ───────────────────────── Shapes ─────────────────────────

    static float Bole(Tree t) => t.Height * LumberConfig.BoleShare(t.proto.name);

    /// <summary>Billet radius at height share <paramref name="along"/> of the trunk (tapering), capped for carrying.</summary>
    static float BilletRadius(Tree t, float along) =>
        Mathf.Clamp(t.Radius * Mathf.Lerp(1f, 0.6f, Mathf.Clamp01(along)), LumberConfig.MinBilletRadius, LumberConfig.MaxBilletRadius);

    /// <summary>Lean from the vertical (degrees) at which the trunk rests on the ground along <paramref name="dir"/>.</summary>
    float RestPitch(Tree t, Vector3 dir)
    {
        Vector3 pivot = t.foot + Vector3.up * LumberConfig.StumpHeight;
        float maxRise = -90f;
        float length = t.Height;
        for (int k = 1; k <= 8; k++)
        {
            float x = length * k / 8f;
            Vector3 p = pivot + dir * x;
            float h = WorldRouteGraph.GroundHeight(p, pivot.y) - pivot.y + t.Radius;
            maxRise = Mathf.Max(maxRise, Mathf.Atan2(h, x) * Mathf.Rad2Deg);
        }
        return Mathf.Clamp(90f - maxRise, 55f, 105f);
    }

    static Vector3 Side(Vector3 fallDir) => Vector3.Cross(Vector3.up, fallDir).normalized;

    /// <summary>A dry, free point at <paramref name="off"/> from <paramref name="at"/> on either side, else in front.</summary>
    static Vector3 StandBeside(Vector3 at, Vector3 side, float off)
    {
        Vector3[] dirs = { side, -side, Quaternion.Euler(0f, 45f, 0f) * side, Quaternion.Euler(0f, -135f, 0f) * side };
        foreach (Vector3 d in dirs)
        {
            Vector3 p = at + d * off;
            p.y = WorldRouteGraph.GroundHeight(p, at.y);
            if (!NPCMovement.IsDryPoint(p)) continue;
            if (Physics.CheckCapsule(p + Vector3.up * 0.5f, p + Vector3.up * 1.6f, 0.3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                continue;
            return p;
        }
        Vector3 q = at + side * off;
        q.y = WorldRouteGraph.GroundHeight(q, at.y);
        return q;
    }

    static string Bearing(Vector3 d)
    {
        string[] names = { "le nord", "le nord-est", "l'est", "le sud-est", "le sud", "le sud-ouest", "l'ouest", "le nord-ouest" };
        float a = Mathf.Repeat(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg + 22.5f, 360f);
        return names[Mathf.Clamp((int)(a / 45f), 0, 7)];
    }

    static string Who(Felled f) => string.IsNullOrEmpty(f.owner) ? "la console" : f.owner;

    // ───────────────────────── Terrain and views ─────────────────────────

    /// <summary>Shows the terrain instance at <paramref name="factor"/> of its own scale (0: hidden) on the tile's copy.</summary>
    void SetInstanceScale(Felled f, float factor)
    {
        if (Mathf.Approximately(f.shownScale, factor)) return;
        Tree t = trees[f.tree];
        Terrain terrain = terrains[t.tile];
        TerrainData copy = Mathf.Approximately(factor, 1f) ? TerrainRuntimeData.CopyOf(terrain)
                                                           : TerrainRuntimeData.Acquire(this, terrain, LumberConfig.SwapTerrainCollider);
        f.shownScale = factor;
        if (copy == null) return;   // never copied: the asset shows the adult already
        TreeInstance inst = TerrainRuntimeData.Asset(terrain).GetTreeInstance(t.instance);   // the asset's own scale
        inst.widthScale *= factor;
        inst.heightScale *= factor;
        copy.SetTreeInstance(t.instance, inst);
    }

    void ShowStump(Felled f, bool show)
    {
        if (show && f.stump == null)
        {
            Tree t = trees[f.tree];
            f.stump = LumberVisuals.BuildStump(root, t.proto.bark, t.foot, t.yawDeg, t.Radius, LumberConfig.StumpHeight);
        }
        else if (!show && f.stump != null) { Destroy(f.stump); f.stump = null; }
    }

    Material BarkOfTree(uint treeId) => treeById.TryGetValue(treeId, out int i) ? trees[i].proto.bark : null;

    void AddBillet(Billet b)
    {
        billets[b.id] = b;
        if (string.IsNullOrEmpty(b.carrier)) PlaceBilletView(b);
    }

    void PlaceBilletView(Billet b)
    {
        if (b.view == null) b.view = LumberVisuals.BuildBillet(root, BarkOfTree(b.tree), b.radius, b.length);
        b.view.transform.SetParent(root, true);
        b.view.transform.SetPositionAndRotation(b.position, b.rotation);
        b.view.transform.localScale = Vector3.one;
        SetBilletPhysical(b.view, true);
    }

    static void SetBilletPhysical(GameObject view, bool on)
    {
        foreach (Collider c in view.GetComponentsInChildren<Collider>(true)) c.enabled = on;
        NavCarve.Set(view, on);   // on the ground: the NPCs walk around it; carried: no carving (ADR 0006)
    }

    // ───────────────────────── Time ─────────────────────────

    void Update()
    {
        if (Time.time < nextRefresh) return;
        nextRefresh = Time.time + LumberConfig.RefreshSeconds;
        Refresh();
    }

    /// <summary>Stages from the game time: reservations expire, stumps go, young trees grow, adults come back.</summary>
    void Refresh()
    {
        float now = Now;
        scratch.Clear();
        foreach (Felled f in felled.Values)
        {
            if (!f.down)
            {
                if (now > f.reservedUntil) scratch.Add(f.id);
                continue;
            }
            float days = (now - f.felledAt) / LumberConfig.MinutesPerDay;
            if (!f.bucked && days > LumberConfig.AbandonedTrunkDays)
            {
                if (f.trunk != null) Destroy(f.trunk.gameObject);
                f.trunk = null;
                f.bucked = true;   // rotted away
                f.owner = "";
            }
            if (days < LumberConfig.StumpDays)
            {
                SetInstanceScale(f, 0f);
                ShowStump(f, true);
                continue;
            }
            ShowStump(f, false);
            int stage = Mathf.FloorToInt((days - LumberConfig.StumpDays) / LumberConfig.StageDays);
            if (stage < LumberConfig.SaplingStages.Length)
            {
                SetInstanceScale(f, LumberConfig.SaplingStages[stage]);
                continue;
            }
            if (!f.bucked) continue;   // the trunk still lies across the young tree: wait
            SetInstanceScale(f, 1f);
            scratch.Add(f.id);
            if (Log) Debug.Log($"[LUMBER] {trees[f.tree].proto.name} a repoussé : adulte, de nouveau abattable.");
        }
        foreach (uint id in scratch)
        {
            Felled f = felled[id];
            ShowStump(f, false);
            if (f.trunk != null) Destroy(f.trunk.gameObject);
            felled.Remove(id);
        }
    }

    // ───────────────────────── Save ─────────────────────────

    public static LumberSaveData Capture()
    {
        if (Instance == null) return pending;
        var data = new LumberSaveData();
        foreach (Felled f in Instance.felled.Values)
            data.trees.Add(new LumberSaveData.TreeState
            {
                id = f.id, owner = f.owner ?? "", hamlet = f.hamlet ?? "", reservedUntil = f.reservedUntil,
                chopWork = f.chopWork, chopNeeded = f.chopNeeded, down = f.down, felledAt = f.felledAt,
                fallDir = f.fallDir, fallPitch = f.fallPitch, bucked = f.bucked, buckWork = f.buckWork, billets = f.billets,
            });
        foreach (Billet b in Instance.billets.Values)
        {
            Vector3 p = b.position;
            Quaternion r = b.rotation;
            if (!string.IsNullOrEmpty(b.carrier) && b.view != null)
            {
                // carried: saved at the carrier's feet (a load puts it on the ground there)
                p = b.view.transform.position;
                p.y = WorldRouteGraph.GroundHeight(p, p.y) + b.radius;
                Vector3 fwd = Vector3.ProjectOnPlane(b.view.transform.forward, Vector3.up);
                r = Quaternion.LookRotation(fwd.sqrMagnitude > 1e-4f ? fwd.normalized : Vector3.forward, Vector3.up);
            }
            data.billets.Add(new LumberSaveData.BilletState
            {
                tree = b.tree, owner = b.owner ?? "", hamlet = b.hamlet ?? "", position = p, rotation = r, radius = b.radius, length = b.length,
            });
        }
        return data;
    }

    /// <summary>Replaces the woodcutting state (load). Null (older save): every tree standing, no billet.</summary>
    public static void Apply(LumberSaveData data)
    {
        if (Instance == null) { pending = data; return; }
        Instance.ApplyNow(data);
    }

    void ApplyNow(LumberSaveData data)
    {
        // Back to every tree standing.
        foreach (Felled f in felled.Values)
        {
            if (f.shownScale >= 0f) SetInstanceScale(f, 1f);
            ShowStump(f, false);
            if (f.trunk != null) Destroy(f.trunk.gameObject);
        }
        felled.Clear();
        foreach (Billet b in billets.Values) if (b.view != null) Destroy(b.view);
        billets.Clear();
        nextBilletId = 1;
        if (data == null) return;

        if (data.trees != null)
            foreach (LumberSaveData.TreeState s in data.trees)
            {
                if (!treeById.TryGetValue(s.id, out int i)) continue;   // the terrain changed since: forgotten
                var f = new Felled
                {
                    id = s.id, tree = i, owner = s.owner ?? "", hamlet = s.hamlet ?? "", reservedUntil = s.reservedUntil,
                    chopWork = s.chopWork, chopNeeded = s.chopNeeded, down = s.down, felledAt = s.felledAt,
                    fallDir = s.fallDir.sqrMagnitude > 0.01f ? s.fallDir.normalized : Vector3.forward, fallPitch = s.fallPitch,
                    bucked = s.bucked, buckWork = s.buckWork, billets = s.billets,
                };
                felled[f.id] = f;
                if (f.down && !f.bucked)
                {
                    Tree t = trees[i];
                    f.trunk = FallingTree.Spawn(root, t.proto.prefab, t.foot, t.yawDeg, t.widthScale, t.heightScale, t.Radius, t.Height,
                                                f.fallDir, f.fallPitch, false);
                }
            }
        if (data.billets != null)
            foreach (LumberSaveData.BilletState s in data.billets)
                AddBillet(new Billet
                {
                    id = nextBilletId++, tree = s.tree, owner = s.owner ?? "", hamlet = s.hamlet ?? "", carrier = "",
                    position = s.position, rotation = s.rotation, radius = s.radius, length = s.length,
                });
        Refresh();
        if (Log) Debug.Log($"[LUMBER] Sauvegarde appliquée : {felled.Count} arbres suivis, {billets.Count} billes au sol.");
    }

    // ───────────────────────── Console ─────────────────────────

    /// <summary>Fells the nearest suitable tree within <paramref name="radius"/> of <paramref name="from"/>, away from it (console « abattre »).</summary>
    public string ConsoleFell(Vector3 from, float radius, bool anyTree)
    {
        int best = -1;
        float bestSq = float.MaxValue;
        foreach (int i in Near(from, radius))
        {
            Tree t = trees[i];
            if (felled.ContainsKey(t.id)) continue;
            if (!anyTree && !IsSuitable(t)) continue;
            float d = (t.foot - from).sqrMagnitude;
            if (d < bestSq) { bestSq = d; best = i; }
        }
        if (best < 0) return $"Aucun arbre abattable à moins de {radius:F0} m" + (anyTree ? "" : " (« abattre tout » ignore les zones interdites)");
        Tree tree = trees[best];
        if (!TryFallDirection(tree, from, out Vector3 dir))
        {
            dir = tree.foot - from;
            dir.y = 0f;
            dir = dir.sqrMagnitude > 0.01f ? dir.normalized : Vector3.forward;
        }
        var f = new Felled { id = tree.id, tree = best, owner = "", hamlet = "", fallDir = dir, chopNeeded = 1f, chopWork = 1f };
        felled[f.id] = f;
        Fell(f, true);
        return $"{tree.proto.name} ({tree.Height:F0} m, Ø {tree.Radius * 200f:F0} cm) abattu à {Mathf.Sqrt(bestSq):F0} m, vers {Bearing(dir)} ; {f.billets} billes à débiter.";
    }

    /// <summary>Bucks the nearest lying trunk within <paramref name="radius"/> at once (console « debiter »).</summary>
    public string ConsoleBuck(Vector3 from, float radius)
    {
        Felled best = null;
        float bestSq = radius * radius;
        foreach (Felled f in felled.Values)
        {
            if (!f.down || f.bucked) continue;
            float d = (trees[f.tree].foot - from).sqrMagnitude;
            if (d < bestSq) { bestSq = d; best = f; }
        }
        if (best == null) return $"Aucun tronc couché à moins de {radius:F0} m";
        if (best.trunk != null && best.trunk.Falling) return "L'arbre tombe encore.";
        Buck(best);
        return $"Tronc débité : {best.billets} billes au sol.";
    }

    /// <summary>Moves every felled tree <paramref name="days"/> game days into the past (console « repousse »).</summary>
    public string ConsoleRegrow(float days)
    {
        int n = 0;
        foreach (Felled f in felled.Values)
            if (f.down) { f.felledAt -= days * LumberConfig.MinutesPerDay; n++; }
        Refresh();
        return $"{n} arbre(s) vieillis de {days:F1} j. " + Report();
    }

    public string Report()
    {
        int reserved = 0, lying = 0, stumps = 0, young = 0;
        float now = Now;
        foreach (Felled f in felled.Values)
        {
            if (!f.down) { reserved++; continue; }
            if (!f.bucked) lying++;
            float days = (now - f.felledAt) / LumberConfig.MinutesPerDay;
            if (days < LumberConfig.StumpDays) stumps++; else young++;
        }
        int carried = 0;
        foreach (Billet b in billets.Values) if (!string.IsNullOrEmpty(b.carrier)) carried++;
        return $"Bûcheronnage : {trees.Count} arbres abattables ; {reserved} en coupe, {lying} troncs couchés, {stumps} souches, " +
               $"{young} jeunes arbres ; {billets.Count - carried} billes au sol, {carried} portées.";
    }
}

/// <summary>Woodcutting state of the world (SPEC_bucheronnage §7), saved world side.</summary>
[System.Serializable]
public class LumberSaveData
{
    [System.Serializable]
    public class TreeState
    {
        public uint id;
        public string owner;
        public string hamlet;
        public float reservedUntil;
        public float chopWork, chopNeeded;
        public bool down;
        public float felledAt;
        public Vector3 fallDir;
        public float fallPitch;
        public bool bucked;
        public float buckWork;
        public int billets;
    }

    [System.Serializable]
    public class BilletState
    {
        public uint tree;
        public string owner;
        public string hamlet;
        public Vector3 position;
        public Quaternion rotation;
        public float radius, length;
    }

    public List<TreeState> trees = new List<TreeState>();
    public List<BilletState> billets = new List<BilletState>();
}
