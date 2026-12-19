using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Run time of the gather nodes (Lot C1, SPEC_survie §2.1 « P3b »): the data placed by the editor
/// tool (<see cref="GatherNodeSet"/>, <c>Resources/World/GatherNodes</c>) read once per Game scene.
///   - lookup: <see cref="FindNearest"/> (nearest node that can be gathered, in reach), used by
///     <see cref="HuntInteraction"/> (hold E « Ramasser », kneeling, <see cref="MaterialCatalog.GatherSeconds"/>);
///   - gathering: a random yield (<see cref="GatherDefinition"/>) into the inventory, then the node is
///     empty until <see cref="GatherDefinition.regrowHours"/> of game time have passed
///     (<see cref="GameClock.TotalMinutes"/>, monotonic: a time skip makes it grow back);
///   - the optional visuals of the set are shown near the player while a node can be gathered (pooled);
///   - the emptied nodes are saved by stable id (<see cref="GatherNodesSaveData"/>);
///   - night-only kinds (the glowing herbs, BUG-20261215-093800) are hidden, not offered and not
///     gathered by day (<see cref="MaterialCatalog.InSeason"/>); their regrowth still runs on game time;
///   - the loose sticks of the path dressing (RealStick_*, RealStickPile in the <see cref="PathPropRenderer"/>
///     sets, not the vignette pieces) are branch nodes too (BUG-20261215-094427): indices after the set's
///     nodes, picked up = that very instance hidden until it grows back (1 branch, 2-3 for a pile);
///   - « world nodes » (lot « ressources »), indices after the sticks, never hidden, each with a shape (bounds)
///     that the view aims at and the reach is measured to:
///       · lianas (<see cref="GatherKind.Vines"/>): the terrain trees whose model carries them, JungleTreeFern
///         (lianas wound round the trunk, ivy strips) and JungleGiant (vines hanging from the limbs). The trunk,
///         0.2 to 2.6 m up, is the shape; id = the tree's position (terrain instance), like the sticks;
///       · stones (<see cref="GatherKind.Stone"/>): the pebbles left as terrain trees (RealStone_*, SM_Rocks_*),
///         the scene rocks of the river beds and screes (VegetationRocks, Waterfalls: JungleRiverStones,
///         JungleStrataRock, scree Rock*; cliff walls, boulders and outcrops excluded) and the stones of the
///         path dressing, vignettes included (RealStone_*, P_Rock_*). The shape: their mesh bounds.
///         A small stone (<see cref="SmallStoneExtent"/>) is taken away: hidden until it grows back
///         (BUG-20261215-221113); a big rock stays, « Détacher des pierres » (<see cref="GatherKind.Boulder"/>),
///         not offered again until it grows back. Hiding never touches an asset:
///           · path stone: <see cref="PathPropRenderer.SetInstanceHidden"/>, like the sticks;
///           · scene stone: its renderers disabled;
///           · terrain pebble: on a run-time copy of the tile's TerrainData (<see cref="EditableData"/>), made the
///             first time a pebble of that tile must be hidden and given to the Terrain (not to its collider), the
///             pebble's scale set to 0 there. The asset itself is never written: in the editor a change of
///             treeInstances in Play would stay in it.
/// No node data (tool not run yet): nothing happens, nothing breaks.
/// </summary>
public class GatherNodes : MonoBehaviour
{
    const float CellSize = 16f;
    const float VisualRadius = 45f;
    const float VisualRefresh = 0.5f;
    /// <summary>Half-size (flat) beyond which a world shape is not a stone nor a trunk: skipped.</summary>
    const float MaxWorldExtent = 6f;

    public static GatherNodes Instance { get; private set; }

    /// <summary>Emptied nodes: id → game minute (TotalMinutes) when they give again. Survives the scene (save, load).</summary>
    static readonly Dictionary<uint, float> regrowAt = new Dictionary<uint, float>();

    GatherNodeSet set;

    /// <summary>A loose stick of the path dressing that can be picked up (index = set.nodes.Count + stick).</summary>
    struct Stick
    {
        public PathPropRenderer renderer;
        public int instance;
        public Vector3 position;
        public uint id;
        public bool pile;
    }
    readonly List<Stick> sticks = new List<Stick>();

    /// <summary>A node read from the world (a tree with lianas, a stone): index = set.nodes.Count + sticks.Count + node.</summary>
    struct WorldNode
    {
        public Bounds shape;
        public uint id;
        public GatherKind kind;
        /// <summary>What hides it once gathered: none (trees, big rocks), a terrain pebble, a path stone, a scene stone.</summary>
        public HideBy hide;
        /// <summary>Terrain: index in <see cref="terrains"/>; path: in <see cref="pathRenderers"/>; scene: in <see cref="sceneRenderers"/>.</summary>
        public int owner;
        /// <summary>Terrain: tree instance index; path: prop instance index.</summary>
        public int instance;
        /// <summary>A scree block (strata, broken rock), not a river stone: the pickaxe may turn up a flint.</summary>
        public bool scree;
    }

    enum HideBy : byte { None, Terrain, Path, Scene }

    /// <summary>Half-size (flat and up) under which a stone is small: taken away, not chipped (BUG-20261215-221113).</summary>
    const float SmallStoneExtent = 0.6f;

    readonly List<Terrain> terrains = new List<Terrain>();
    /// <summary>Per terrain: the asset it had (never written) and its run-time copy once one pebble had to be hidden.</summary>
    readonly List<TerrainData> terrainAssets = new List<TerrainData>();
    readonly List<TerrainData> terrainCopies = new List<TerrainData>();
    readonly List<PathPropRenderer> pathRenderers = new List<PathPropRenderer>();
    readonly List<Renderer[]> sceneRenderers = new List<Renderer[]>();
    /// <summary>Hideable world nodes by id (save → hidden state), and those hidden now (world node index).</summary>
    readonly Dictionary<uint, int> hideableById = new Dictionary<uint, int>();
    readonly HashSet<int> hiddenWorld = new HashSet<int>();
    readonly List<int> worldScratch = new List<int>();
    readonly List<WorldNode> worldNodes = new List<WorldNode>();
    readonly HashSet<uint> worldIds = new HashSet<uint>();
    readonly Dictionary<GameObject, Bounds> prefabBounds = new Dictionary<GameObject, Bounds>();
    /// <summary>Widest half-size (flat) of a world node: the lookup ring grows by it (a node belongs to the cell of its centre).</summary>
    float worldExtent;
    readonly Dictionary<uint, int> stickById = new Dictionary<uint, int>();
    readonly HashSet<int> hiddenSticks = new HashSet<int>();
    readonly List<int> stickScratch = new List<int>();
    readonly Dictionary<long, List<int>> cells = new Dictionary<long, List<int>>();
    readonly Dictionary<int, GameObject> shown = new Dictionary<int, GameObject>();
    readonly Dictionary<int, Stack<GameObject>> pools = new Dictionary<int, Stack<GameObject>>();
    readonly List<int> scratch = new List<int>();
    readonly HashSet<int> wanted = new HashSet<int>();
    Transform visualRoot;
    GatherNodeTarget target;
    Transform player;
    float nextVisualRefresh;

    // ───────────────────────── Bootstrap ─────────────────────────

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Instance = null; regrowAt.Clear(); }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        TryInstall();
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name == SceneNames.MainMenu) regrowAt.Clear();   // the next game starts with every node full
        TryInstall();
    }

    static void TryInstall()
    {
        if (Instance != null) return;
        if (PlayerRegistry.Local == null) return;   // Game scene only
        GatherNodeSet data = Resources.Load<GatherNodeSet>(GatherNodeSet.ResourcePath);
        if (data == null || data.nodes == null || data.nodes.Count == 0) return;
        var go = new GameObject("GatherNodes");
        go.AddComponent<GatherNodes>().Init(data);
    }

    void Init(GatherNodeSet data)
    {
        Instance = this;
        set = data;
        CollectSticks();
        float t0 = Time.realtimeSinceStartup;
        CollectWorldNodes();
        float worldMs = (Time.realtimeSinceStartup - t0) * 1000f;
        for (int i = 0; i < Count; i++)
        {
            long key = Key(PositionOf(i));
            if (!cells.TryGetValue(key, out List<int> list)) cells[key] = list = new List<int>();
            list.Add(i);
        }
        visualRoot = new GameObject("Visuals").transform;
        visualRoot.SetParent(transform, false);
        var t = new GameObject("GatherNodeTarget");
        t.transform.SetParent(transform, false);
        target = t.AddComponent<GatherNodeTarget>();
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Ecosystem))
            Debug.Log($"[Gather] {set.nodes.Count} points de collecte et {sticks.Count} bâtons au sol chargés, {regrowAt.Count} vidés ; "
                      + $"{CountWorld(GatherKind.Vines)} arbres à lianes, {CountWorld(GatherKind.Stone)} petites pierres et "
                      + $"{CountWorld(GatherKind.Boulder)} rochers lus dans le monde ({worldMs:0} ms).");
        SyncSticks();
        SyncWorld();   // a save loaded before the scene: its small stones taken stay gone
    }

    /// <summary>Loose sticks of every dressing set: RealStick_* and RealStickPile, vignette pieces excluded.</summary>
    void CollectSticks()
    {
        sticks.Clear();
        stickById.Clear();
        foreach (PathPropRenderer r in Object.FindObjectsByType<PathPropRenderer>(FindObjectsSortMode.None))
        {
            PathPropSet data = r != null ? r.set : null;
            if (data == null) continue;
            var kind = new sbyte[data.prefabs.Count];   // 0: not a stick, 1: single stick, 2: pile
            bool any = false;
            for (int p = 0; p < kind.Length; p++)
            {
                string n = data.prefabs[p] != null ? data.prefabs[p].name : null;
                if (n == null || !n.StartsWith("RealStick", System.StringComparison.OrdinalIgnoreCase)) continue;
                kind[p] = (sbyte)(n.IndexOf("Pile", System.StringComparison.OrdinalIgnoreCase) >= 0 ? 2 : 1);
                any = true;
            }
            if (!any) continue;
            for (int i = 0; i < data.InstanceCount; i++)
            {
                PathPropSet.Instance inst = data.Get(i);
                // A vignette's sticks belong to its story (a fence, a sign, a trap): left alone.
                if (inst.prefab >= kind.Length || kind[inst.prefab] == 0 || inst.story != PathPropSet.NoStory) continue;
                uint id = StickId(inst.position);
                for (int salt = 0; stickById.ContainsKey(id) && salt < 4; salt++)   // two sticks in one 25 cm cell
                    id = unchecked((id * 16777619u) ^ (uint)i) | 1u;
                if (stickById.ContainsKey(id)) continue;
                stickById[id] = sticks.Count;
                sticks.Add(new Stick { renderer = r, instance = i, position = inst.position, id = id, pile = kind[inst.prefab] == 2 });
            }
        }
    }

    // ───────────────────────── World nodes (lot « ressources ») ─────────────────────────

    /// <summary>
    /// Lianas of a tree model: trunk radius at 1.3 m (model units, × widthScale), the smallest heightScale kept and
    /// the height of the lowest liana (model units, × heightScale): above <see cref="HandReach"/>, out of reach.
    /// </summary>
    struct VineModel
    {
        public float radius;
        public float minHeightScale;
        public float lowestLiana;
    }

    /// <summary>
    /// Highest point (m above the foot) a standing player pulls a liana from (BUG-20261218-104841): the shape of a
    /// tree with lianas stops there, so the view must aim at the reachable part, and the prompt sits there too.
    /// </summary>
    public const float HandReach = 2.2f;
    /// <summary>Lowest point of the shape (m above the foot) and its least height (something to aim at).</summary>
    const float VineShapeBottom = 0.1f, VineShapeMinHeight = 0.6f;
    /// <summary>Prompt of the lianas: just above the aimed point of the trunk (at most HandReach + this).</summary>
    public const float VinePromptLift = 0.45f;

    /// <summary>
    /// Terrain tree prototypes whose model carries lianas (ArtSource/Vegetation/Jungle/scripts/trees.py):
    /// JungleTreeFern (« vine-wrapped »: lianas wound round the trunk from the ground, ivy strips; the young ones,
    /// below 0.6, are too small to give any) and JungleGiant (vines hanging 3-5 m from limbs 13-16 m up: their lowest
    /// end, ~8 m × heightScale, is in reach on the young giants only). JunglePalm,
    /// JungleCycad, JungleBush and the RealTree_* have none. Baked copies keep the name (« _TR » suffix).
    /// </summary>
    static bool VinesOf(string prefabName, out VineModel model)
    {
        model = default(VineModel);
        if (prefabName == null) return false;
        // Radii of the aim shape, generous (BUG-20261215-215003): the trunk with its lianas and flared foot, as seen.
        if (prefabName.StartsWith("JungleTreeFern", System.StringComparison.Ordinal)) { model = new VineModel { radius = 0.5f, minHeightScale = 0.6f, lowestLiana = 0f }; return true; }
        if (prefabName.StartsWith("JungleGiant", System.StringComparison.Ordinal)) { model = new VineModel { radius = 1.2f, minHeightScale = 0f, lowestLiana = 8f }; return true; }
        return false;
    }

    /// <summary>Small stones of the terrain (pebbles kept as terrain trees: litter stones, the stones round the rocks).</summary>
    static readonly string[] TerrainStones = { "RealStone", "SM_Rocks" };
    /// <summary>
    /// Scene rocks where loose stones lie (river beds, screes). Not the cliff walls (Rock2, Rock5A, Cliff_*), the
    /// boulders, the outcrop clusters nor the moss slabs: one block, nothing to pick up.
    /// </summary>
    static readonly string[] SceneStones = { "JungleRiverStones", "JungleStrataRock", "Rock1", "Rock3", "Rock4", "Rock5B", "Rock6", "RealStone" };
    /// <summary>Of <see cref="SceneStones"/>, the scree rocks (flint-bearing strata); the rest are river stones and pebbles.</summary>
    static readonly string[] ScreeRocks = { "JungleStrataRock", "Rock1", "Rock3", "Rock4", "Rock5B", "Rock6" };
    /// <summary>Stones of the path dressing (vignettes included: a cairn, a fire ring).</summary>
    static readonly string[] PathStones = { "RealStone", "P_Rock" };
    /// <summary>Roots of the scene rocks (RockObjectPlacer, WaterfallBuilder).</summary>
    static readonly string[] RockRoots = { "VegetationRocks", "Waterfalls" };

    static bool StartsWithAny(string name, string[] prefixes)
    {
        if (string.IsNullOrEmpty(name)) return false;
        foreach (string p in prefixes)
            if (name.StartsWith(p, System.StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>The trees with lianas and the visible stones, read once (no data written anywhere).</summary>
    void CollectWorldNodes()
    {
        worldNodes.Clear();
        worldIds.Clear();
        worldExtent = 0f;
        terrains.Clear();
        terrainAssets.Clear();
        terrainCopies.Clear();
        pathRenderers.Clear();
        sceneRenderers.Clear();
        hideableById.Clear();
        hiddenWorld.Clear();
        foreach (Terrain t in Terrain.activeTerrains) CollectTerrain(t);
        foreach (string root in RockRoots)
        {
            GameObject go = GameObject.Find("/" + root);
            if (go != null) CollectSceneRocks(go.transform);
        }
        foreach (PathPropRenderer r in Object.FindObjectsByType<PathPropRenderer>(FindObjectsSortMode.None))
            CollectPathStones(r);
    }

    void CollectTerrain(Terrain terrain)
    {
        TerrainData data = terrain != null ? terrain.terrainData : null;
        if (data == null) return;
        TreePrototype[] protos = data.treePrototypes;
        var vines = new VineModel?[protos.Length];
        var stones = new GameObject[protos.Length];
        bool any = false;
        for (int p = 0; p < protos.Length; p++)
        {
            GameObject prefab = protos[p].prefab;
            if (prefab == null) continue;
            if (VinesOf(prefab.name, out VineModel m)) { vines[p] = m; any = true; }
            else if (StartsWithAny(prefab.name, TerrainStones)) { stones[p] = prefab; any = true; }
        }
        if (!any) return;
        int owner = terrains.Count;
        terrains.Add(terrain);
        terrainAssets.Add(data);
        terrainCopies.Add(null);
        Vector3 origin = terrain.GetPosition();
        Vector3 size = data.size;
        TreeInstance[] all = data.treeInstances;
        for (int ti = 0; ti < all.Length; ti++)
        {
            TreeInstance inst = all[ti];
            int p = inst.prototypeIndex;
            if (p < 0 || p >= protos.Length) continue;
            Vector3 at = origin + Vector3.Scale(inst.position, size);
            if (vines[p].HasValue)
            {
                VineModel m = vines[p].Value;
                if (inst.heightScale < m.minHeightScale) continue;
                // Only where a liana hangs within reach of the hand (BUG-20261218-104841): not the tall giants.
                float lowest = m.lowestLiana * inst.heightScale;
                if (lowest > HandReach - 0.2f) continue;
                // The trunk where the hands reach: from the lowest liana (or the foot) up to HandReach.
                float bottom = Mathf.Min(Mathf.Max(VineShapeBottom, lowest), HandReach - VineShapeMinHeight);
                float r = Mathf.Max(0.3f, m.radius * inst.widthScale);
                AddWorld(GatherKind.Vines, at, new Bounds(at + Vector3.up * ((bottom + HandReach) * 0.5f),
                                                         new Vector3(2f * r, HandReach - bottom, 2f * r)));
            }
            else if (stones[p] != null)
            {
                Matrix4x4 trs = Matrix4x4.TRS(at, Quaternion.AngleAxis(inst.rotation * Mathf.Rad2Deg, Vector3.up),
                                              new Vector3(inst.widthScale, inst.heightScale, inst.widthScale));
                AddStone(at, TransformBounds(LocalBounds(stones[p]), trs), HideBy.Terrain, owner, ti);
            }
        }
    }

    void CollectSceneRocks(Transform t)
    {
        for (int i = 0; i < t.childCount; i++)
        {
            Transform c = t.GetChild(i);
            if (!c.gameObject.activeInHierarchy) continue;
            if (StartsWithAny(c.name, SceneStones))
            {
                if (RendererBounds(c, out Bounds b))
                {
                    if (IsSmall(b))
                    {
                        Renderer[] rs = c.GetComponentsInChildren<Renderer>();
                        if (AddStone(c.position, b, HideBy.Scene, sceneRenderers.Count, 0)) sceneRenderers.Add(rs);
                    }
                    else AddStone(c.position, b, HideBy.None, 0, 0, StartsWithAny(c.name, ScreeRocks));
                }
                continue;   // a rock's own children are its LODs
            }
            CollectSceneRocks(c);
        }
    }

    void CollectPathStones(PathPropRenderer r)
    {
        PathPropSet data = r != null ? r.set : null;
        if (data == null) return;
        var stone = new GameObject[data.prefabs.Count];
        bool any = false;
        for (int p = 0; p < stone.Length; p++)
        {
            GameObject prefab = data.prefabs[p];
            if (prefab != null && StartsWithAny(prefab.name, PathStones)) { stone[p] = prefab; any = true; }
        }
        if (!any) return;
        int owner = pathRenderers.Count;
        pathRenderers.Add(r);
        for (int i = 0; i < data.InstanceCount; i++)
        {
            PathPropSet.Instance inst = data.Get(i);
            if (inst.prefab >= stone.Length || stone[inst.prefab] == null) continue;
            AddStone(inst.position, TransformBounds(LocalBounds(stone[inst.prefab]), inst.Matrix), HideBy.Path, owner, i);
        }
    }

    static bool IsSmall(Bounds b) => b.extents.x <= SmallStoneExtent && b.extents.z <= SmallStoneExtent && b.extents.y <= SmallStoneExtent;

    /// <summary>
    /// A stone: small, it goes when gathered (<paramref name="hide"/>, unless None); big, it stays and gives a few
    /// stones (<see cref="GatherKind.Boulder"/>). False if not added (duplicate, too big).
    /// </summary>
    bool AddStone(Vector3 foot, Bounds shape, HideBy hide, int owner, int instance, bool scree = false)
    {
        bool small = IsSmall(shape);
        return AddWorld(small ? GatherKind.Stone : GatherKind.Boulder, foot, shape, small ? hide : HideBy.None, owner, instance, scree);
    }

    bool AddWorld(GatherKind kind, Vector3 foot, Bounds shape, HideBy hide = HideBy.None, int owner = 0, int instance = 0, bool scree = false)
    {
        // Never smaller than a hand can aim at; nothing wider than a big scree block (a merged group, a bad bound).
        if (shape.extents.x > MaxWorldExtent || shape.extents.z > MaxWorldExtent) return false;
        shape.size = Vector3.Max(shape.size, new Vector3(0.3f, 0.2f, 0.3f));
        uint id = GatherNodeSet.StableId(kind, foot);
        for (int salt = 0; worldIds.Contains(id) && salt < 4; salt++)   // two in one 25 cm cell
            id = unchecked((id * 16777619u) ^ (uint)worldNodes.Count) | 1u;
        if (!worldIds.Add(id)) return false;
        if (hide != HideBy.None) hideableById[id] = worldNodes.Count;
        worldNodes.Add(new WorldNode { shape = shape, id = id, kind = kind, hide = hide, owner = owner, instance = instance, scree = scree });
        worldExtent = Mathf.Max(worldExtent, Mathf.Max(shape.extents.x, shape.extents.z));
        return true;
    }

    // ───────── Hiding the small stones taken (BUG-20261215-221113) ─────────

    /// <summary>
    /// Shows or hides world node <paramref name="w"/> (a small stone). A terrain pebble is changed on the run-time
    /// copy of its tile only (<see cref="EditableData"/>): scale 0 hides it, the asset's own scale brings it back.
    /// </summary>
    void SetWorldHidden(int w, bool hidden)
    {
        WorldNode n = worldNodes[w];
        switch (n.hide)
        {
            case HideBy.Path:
                PathPropRenderer pr = pathRenderers[n.owner];
                if (pr != null) pr.SetInstanceHidden(n.instance, hidden);
                break;
            case HideBy.Scene:
                foreach (Renderer r in sceneRenderers[n.owner]) if (r != null) r.enabled = !hidden;
                break;
            case HideBy.Terrain:
                TerrainData copy = hidden ? EditableData(n.owner) : terrainCopies[n.owner];
                if (copy == null) break;   // never copied: nothing was hidden on this tile
                TreeInstance inst = terrainAssets[n.owner].GetTreeInstance(n.instance);   // the asset's own scale
                if (hidden) { inst.widthScale = 0f; inst.heightScale = 0f; }
                copy.SetTreeInstance(n.instance, inst);
                break;
        }
    }

    /// <summary>
    /// The run-time copy of terrain <paramref name="t"/>'s TerrainData, made on first use and given to the Terrain
    /// (its collider keeps the asset: the pebbles have no collider worth changing). Cost: one copy of the tile's
    /// data in memory (heights, splat maps, details, trees) and a short hitch, once per tile, only when a pebble
    /// of it is taken or a save hides one. Never the asset: changing its trees in Play in the editor would stay in it.
    /// </summary>
    TerrainData EditableData(int t)
    {
        if (terrainCopies[t] != null) return terrainCopies[t];
        // Shared with the felled trees (LumberWorld): one copy per tile (TerrainRuntimeData).
        TerrainData copy = TerrainRuntimeData.Acquire(this, terrains[t], false);
        terrainCopies[t] = copy;
        return copy;
    }

    /// <summary>Small stones hidden or shown to match the emptied state (gathered, grown back, a load).</summary>
    void SyncWorld()
    {
        worldScratch.Clear();
        foreach (int w in hiddenWorld) if (IsAvailable(worldNodes[w].id)) worldScratch.Add(w);
        foreach (int w in worldScratch)
        {
            hiddenWorld.Remove(w);
            SetWorldHidden(w, false);
        }
        worldScratch.Clear();
        float now = Now;
        foreach (var kv in regrowAt)
            if (kv.Value > now && hideableById.TryGetValue(kv.Key, out int w) && !hiddenWorld.Contains(w)) worldScratch.Add(w);
        foreach (int w in worldScratch)
        {
            hiddenWorld.Add(w);
            SetWorldHidden(w, true);
        }
    }

    int CountWorld(GatherKind kind)
    {
        int n = 0;
        foreach (WorldNode w in worldNodes) if (w.kind == kind) n++;
        return n;
    }

    /// <summary>Bounds of a prefab's meshes in its own space (cached).</summary>
    Bounds LocalBounds(GameObject prefab)
    {
        if (prefabBounds.TryGetValue(prefab, out Bounds b)) return b;
        bool any = false;
        b = new Bounds(Vector3.zero, Vector3.one * 0.3f);
        Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix;
        foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            Bounds m = TransformBounds(mf.sharedMesh.bounds, toRoot * mf.transform.localToWorldMatrix);
            if (!any) { b = m; any = true; }
            else b.Encapsulate(m);
        }
        prefabBounds[prefab] = b;
        return b;
    }

    static bool RendererBounds(Transform root, out Bounds b)
    {
        b = default(Bounds);
        bool any = false;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>())
        {
            if (r is ParticleSystemRenderer || r is LineRenderer) continue;
            if (!any) { b = r.bounds; any = true; }
            else b.Encapsulate(r.bounds);
        }
        return any;
    }

    static Bounds TransformBounds(Bounds local, Matrix4x4 m)
    {
        Vector3 c = local.center, e = local.extents;
        var b = new Bounds(m.MultiplyPoint3x4(c), Vector3.zero);
        for (int i = 0; i < 8; i++)
            b.Encapsulate(m.MultiplyPoint3x4(c + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z)));
        return b;
    }

    /// <summary>The point of <paramref name="shape"/> nearest the view's centre ray (where the ray enters it, if it does).</summary>
    static Vector3 AimPointOn(Bounds shape)
    {
        Camera cam = Camera.main;
        if (cam == null) return shape.center;
        Ray aim = InteractionAim.AimRay(cam);
        Vector3 eye = aim.origin, fwd = aim.direction;
        if (shape.IntersectRay(new Ray(eye, fwd), out float hit)) return eye + fwd * Mathf.Max(hit, 0.06f);
        float along = Mathf.Max(0f, Vector3.Dot(shape.center - eye, fwd));
        return shape.ClosestPoint(eye + fwd * along);
    }

    /// <summary>Flat distance (squared) from <paramref name="p"/> to the footprint of <paramref name="shape"/>.</summary>
    static float FlatDistanceSq(Bounds shape, Vector3 p)
    {
        float dx = Mathf.Max(0f, Mathf.Abs(p.x - shape.center.x) - shape.extents.x);
        float dz = Mathf.Max(0f, Mathf.Abs(p.z - shape.center.z) - shape.extents.z);
        return dx * dx + dz * dz;
    }

    /// <summary>Stable id of a stick: its position (like the nodes), with a kind no node has.</summary>
    static uint StickId(Vector3 position) => GatherNodeSet.StableId((GatherKind)200, position);

    /// <summary>
    /// Sticks shown or hidden to match the emptied state: hidden while emptied, back once grown back
    /// (or after a load that does not list them). Cost: the emptied entries only.
    /// </summary>
    void SyncSticks()
    {
        if (sticks.Count == 0) return;
        stickScratch.Clear();
        foreach (int s in hiddenSticks) if (IsAvailable(sticks[s].id)) stickScratch.Add(s);
        foreach (int s in stickScratch)
        {
            hiddenSticks.Remove(s);
            if (sticks[s].renderer != null) sticks[s].renderer.SetInstanceHidden(sticks[s].instance, false);
        }
        stickScratch.Clear();
        foreach (var kv in regrowAt)
            if (stickById.TryGetValue(kv.Key, out int s) && !hiddenSticks.Contains(s) && kv.Value > Now) stickScratch.Add(s);
        foreach (int s in stickScratch)
        {
            hiddenSticks.Add(s);
            if (sticks[s].renderer != null) sticks[s].renderer.SetInstanceHidden(sticks[s].instance, true);
        }
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        // The tiles get their asset back once the felled trees are done with them too (TerrainRuntimeData).
        for (int t = 0; t < terrainCopies.Count; t++) terrainCopies[t] = null;
        TerrainRuntimeData.Release(this);
    }

    // ───────────────────────── Lookup ─────────────────────────

    /// <summary>Nodes of the set, then the loose sticks, then the world nodes (trees with lianas, stones).</summary>
    public int Count => set != null ? set.nodes.Count + sticks.Count + worldNodes.Count : 0;

    int WorldBase => set.nodes.Count + sticks.Count;
    bool IsStick(int index) => index >= set.nodes.Count && index < WorldBase;
    bool IsWorld(int index) => index >= WorldBase;

    /// <summary>
    /// The node at <paramref name="index"/>; a loose stick reads as a branch node at the stick, a world node
    /// as a node at the foot of its shape.
    /// </summary>
    public GatherNodeSet.Node NodeAt(int index)
    {
        if (IsWorld(index))
        {
            WorldNode w = worldNodes[index - WorldBase];
            return new GatherNodeSet.Node { id = w.id, kind = w.kind, position = Foot(w.shape), yaw = 0f };
        }
        if (!IsStick(index)) return set.nodes[index];
        Stick s = sticks[index - set.nodes.Count];
        return new GatherNodeSet.Node { id = s.id, kind = GatherKind.Branch, position = s.position, yaw = 0f };
    }

    static Vector3 Foot(Bounds b) => new Vector3(b.center.x, b.min.y, b.center.z);

    Vector3 PositionOf(int index) => IsWorld(index) ? worldNodes[index - WorldBase].shape.center
                                   : IsStick(index) ? sticks[index - set.nodes.Count].position : set.nodes[index].position;

    public GatherDefinition DefinitionOf(int index) => MaterialCatalog.Gather(NodeAt(index).kind);

    static float Now => GameClock.Instance != null ? GameClock.Instance.TotalMinutes : 0f;

    /// <summary>The node can be gathered now (never emptied, or grown back).</summary>
    public static bool IsAvailable(uint id)
    {
        if (!regrowAt.TryGetValue(id, out float at)) return true;
        if (Now < at) return false;
        regrowAt.Remove(id);
        return true;
    }

    /// <summary>Index of the nearest node that can be gathered within <paramref name="reach"/> (flat), or -1.</summary>
    public int FindNearest(Vector3 position, float reach)
    {
        if (set == null) return -1;
        int best = -1;
        float bestSq = reach * reach;
        int cx = Mathf.FloorToInt(position.x / CellSize), cz = Mathf.FloorToInt(position.z / CellSize);
        int r = Mathf.CeilToInt(reach / CellSize);
        for (int x = cx - r; x <= cx + r; x++)
            for (int z = cz - r; z <= cz + r; z++)
            {
                if (!cells.TryGetValue(Pack(x, z), out List<int> list)) continue;
                foreach (int i in list)
                {
                    Vector3 d = PositionOf(i) - position;
                    if (Mathf.Abs(d.y) > 2.5f) continue;
                    d.y = 0f;
                    float sq = d.sqrMagnitude;
                    if (sq >= bestSq) continue;
                    GatherNodeSet.Node n = NodeAt(i);
                    if (IsAvailable(n.id) && MaterialCatalog.InSeason(MaterialCatalog.Gather(n.kind))) { bestSq = sq; best = i; }
                }
            }
        return best;
    }

    /// <summary>
    /// Among the gatherable nodes within <paramref name="reach"/> (flat) of <paramref name="position"/>, the
    /// one with the lowest <paramref name="score"/> (a negative score excludes it: not aimed); −1 for none.
    /// </summary>
    public int FindBest(Vector3 position, float reach, System.Func<Vector3, float> score)
    {
        if (set == null || score == null) return -1;
        int best = -1;
        float bestScore = float.MaxValue;
        float reachSq = reach * reach;
        int cx = Mathf.FloorToInt(position.x / CellSize), cz = Mathf.FloorToInt(position.z / CellSize);
        int r = Mathf.CeilToInt((reach + worldExtent) / CellSize);
        int worldBase = WorldBase;
        for (int x = cx - r; x <= cx + r; x++)
            for (int z = cz - r; z <= cz + r; z++)
            {
                if (!cells.TryGetValue(Pack(x, z), out List<int> list)) continue;
                foreach (int i in list)
                {
                    Vector3 at;
                    if (i >= worldBase)
                    {
                        // A tree or a rock: the reach is to its side, the aim on its shape (where the view meets it).
                        Bounds shape = worldNodes[i - worldBase].shape;
                        if (position.y < shape.min.y - 2.5f || position.y > shape.max.y + 2.5f) continue;
                        if (FlatDistanceSq(shape, position) >= reachSq) continue;
                        at = AimPointOn(shape);
                    }
                    else
                    {
                        at = PositionOf(i);
                        Vector3 d = at - position;
                        if (Mathf.Abs(d.y) > 2.5f) continue;
                        d.y = 0f;
                        if (d.sqrMagnitude >= reachSq) continue;
                    }
                    GatherNodeSet.Node n = NodeAt(i);
                    if (!IsAvailable(n.id) || !MaterialCatalog.InSeason(MaterialCatalog.Gather(n.kind))) continue;
                    float s = score(at);
                    if (s >= 0f && s < bestScore) { bestScore = s; best = i; }
                }
            }
        return best;
    }

    /// <summary>
    /// Nearest node whose kind is in <paramref name="kindMask"/> (bit 1 &lt;&lt; kind) and that is not emptied, within
    /// <paramref name="maxReach"/> (flat), the hour ignored (night herbs found by day); -1 for none. Rings of cells
    /// outward, so a far search stays cheap (the craft goal marker, <see cref="PlayerCraftGoal"/>).
    /// </summary>
    public int FindNearestOfKinds(Vector3 position, int kindMask, float maxReach, out Vector3 at)
    {
        at = Vector3.zero;
        if (set == null || kindMask == 0) return -1;
        int best = -1;
        float bestSq = maxReach * maxReach;
        int cx = Mathf.FloorToInt(position.x / CellSize), cz = Mathf.FloorToInt(position.z / CellSize);
        int rings = Mathf.CeilToInt(maxReach / CellSize) + 1;
        for (int ring = 0; ring <= rings; ring++)
        {
            float nearest = (ring - 1) * CellSize;   // flat distance to the closest cell of this ring, at least
            if (best >= 0 && nearest > 0f && nearest * nearest > bestSq) break;
            for (int x = cx - ring; x <= cx + ring; x++)
                for (int z = cz - ring; z <= cz + ring; z++)
                {
                    if (Mathf.Abs(x - cx) != ring && Mathf.Abs(z - cz) != ring) continue;   // the ring's border only
                    if (!cells.TryGetValue(Pack(x, z), out List<int> list)) continue;
                    foreach (int i in list)
                    {
                        Vector3 p = PositionOf(i);
                        float dx = p.x - position.x, dz = p.z - position.z;
                        float sq = dx * dx + dz * dz;
                        if (sq >= bestSq) continue;
                        GatherNodeSet.Node n = NodeAt(i);
                        if ((kindMask & (1 << (int)n.kind)) == 0 || !IsAvailable(n.id)) continue;
                        bestSq = sq;
                        best = i;
                        at = p;
                    }
                }
        }
        return best;
    }

    /// <summary>Node (or loose stick) <paramref name="index"/> can be gathered now: grown back and, for the herbs, at night.</summary>
    public bool CanGather(int index)
    {
        if (set == null || index < 0 || index >= Count) return false;
        GatherNodeSet.Node n = NodeAt(index);
        return IsAvailable(n.id) && MaterialCatalog.InSeason(MaterialCatalog.Gather(n.kind));
    }

    /// <summary>
    /// The prompt and aim target, moved onto node <paramref name="index"/> (one node offered at a time). A world
    /// node (a trunk, a rock): the point of its shape nearest the view, so call it again each frame to follow the view.
    /// </summary>
    public GatherNodeTarget TargetFor(int index)
    {
        target.Index = index;
        if (IsWorld(index))
        {
            WorldNode w = worldNodes[index - WorldBase];
            target.transform.position = AimPointOn(w.shape);
            target.SetShape(w.shape);
            // Lianas: the prompt at the hand, just above the aimed point (the shape stops at HandReach).
            target.PromptLift = w.kind == GatherKind.Vines ? VinePromptLift : -1f;
        }
        else
        {
            target.transform.position = NodeAt(index).position;
            target.ClearShape();
            target.PromptLift = -1f;
        }
        return target;
    }

    // ───────────────────────── Gathering ─────────────────────────

    /// <summary>
    /// Gathers node <paramref name="index"/> for <paramref name="who"/>: a random yield into that player's bag, a toast
    /// for him, and the node is empty until it grows back. Returns the quantity given (0: nothing, already empty).
    /// </summary>
    public int Gather(int index, PlayerIdentity who)
    {
        int qty = TryGather(who, index, out string toast);
        if (qty > 0) RequestFeedback.Success(who, toast);
        else RequestFeedback.Warning(who, toast);
        return qty;
    }

    /// <summary>
    /// World request (ADR 0003, <see cref="RequestFeedback"/>): <paramref name="who"/> gathers node <paramref name="index"/>.
    /// Checks the node (grown back, in season), the tool and the weight of that player's bag, then applies.
    /// World: the node (empty until it grows back, a stick or a small stone hidden). Character: the gatherer's bag.
    /// Returns the quantity given (0: refused); <paramref name="toast"/>: the success, or why not (null: nothing to say).
    /// </summary>
    public int TryGather(PlayerIdentity who, int index, out string toast)
    {
        toast = null;
        if (set == null || index < 0 || index >= Count) return 0;
        GatherNodeSet.Node n = NodeAt(index);
        GatherDefinition def = MaterialCatalog.Gather(n.kind);
        PlayerInventory inv = who != null ? who.Inventory : null;
        if (def == null || inv == null || !IsAvailable(n.id) || !MaterialCatalog.InSeason(def) || !def.HasToolFor(who)) return 0;
        // Too heavy (over 130 %, F7 230645): nothing gathered, the node stays as it is.
        if (!InventoryWeight.CanTake(inv, def.itemId, IsStick(index) ? 1 : Mathf.Max(1, def.minYield)))
        {
            toast = InventoryWeight.TooHeavyMessage;
            return 0;
        }
        // Network client (lot mp_requetes_2): the host empties the node, the yield comes with its answer.
        if (WorldRequests.Routes(who)) { SendGather(inv, index, n.id, def); return 0; }

        int qty = TakeFromNode(index, def, out bool flint);
        inv.AddItem(def.itemId, qty, "");
        if (flint) inv.AddItem(MaterialCatalog.Flint, 1, "");
        toast = GatherToast(def, qty, flint);
        return qty;
    }

    /// <summary>
    /// World half of a gathering: the yield rolled, the node empty until it grows back (a stick or a small stone hidden).
    /// <paramref name="flint"/>: the pickaxe on a scree block turned up a flint too.
    /// </summary>
    int TakeFromNode(int index, GatherDefinition def, out bool flint)
    {
        GatherNodeSet.Node n = NodeAt(index);
        int qty;
        if (IsStick(index))
        {
            // The very stick on the ground goes: one branch, two or three for a pile.
            int s = index - set.nodes.Count;
            qty = sticks[s].pile ? Random.Range(2, 4) : 1;
            if (hiddenSticks.Add(s) && sticks[s].renderer != null) sticks[s].renderer.SetInstanceHidden(sticks[s].instance, true);
        }
        else qty = Random.Range(def.minYield, def.maxYield + 1);
        // The pickaxe on a scree block: now and then a flint in the rubble.
        flint = def.screeFlintChance > 0f && IsWorld(index) && worldNodes[index - WorldBase].scree && Random.value < def.screeFlintChance;
        regrowAt[n.id] = Now + def.regrowHours * 60f;
        if (IsWorld(index))
        {
            // A small stone goes with the gatherer (BUG-20261215-221113); a big rock and a tree stay.
            int w = index - WorldBase;
            if (worldNodes[w].hide != HideBy.None && hiddenWorld.Add(w)) SetWorldHidden(w, true);
        }
        Hide(index);
        return qty;
    }

    static string GatherToast(GatherDefinition def, int qty, bool flint) =>
        $"+{qty} {ConsumableCatalog.DisplayName(def.itemId).ToLowerInvariant()}"
        + (flint ? ", +1 " + ConsumableCatalog.DisplayName(MaterialCatalog.Flint).ToLowerInvariant() : "");

    // ───────────────────────── Network (lot mp_requetes_2) ─────────────────────────
    // The emptied nodes are world: a client's gathering runs on the host, which rolls the yield; the client empties the
    // node on its own copy at once (no second gathering meanwhile), the host's state (NetWorldObjects) follows.

    const string GatherRequest = "gather.take";
    /// <summary>A client's avatar must stand this close to the node (its centre; a trunk or a rock is wide) (m).</summary>
    const float RemoteReach = 8f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void RegisterRequests() => WorldRequests.Register(GatherRequest, HostGather);

    /// <summary>Client: the node is emptied here at once; the yield comes with the host's answer, or the node is back.</summary>
    void SendGather(PlayerInventory inv, int index, uint id, GatherDefinition def)
    {
        TakeFromNode(index, def, out _);   // the local copy: hidden, not offered again (the roll is the host's)
        WorldRequests.Send(GatherRequest, new RequestArgs().I(index).I((int)id), reply =>
        {
            if (reply.Ok)
            {
                int qty = reply.Result.Int(0);
                if (inv != null && qty > 0) inv.AddItem(def.itemId, qty, "");
                if (inv != null && reply.Result.Int(1) > 0) inv.AddItem(MaterialCatalog.Flint, 1, "");
            }
            else if (Instance != null)
            {
                regrowAt.Remove(id);   // not taken on the host: the node is back until its state says otherwise
                Instance.nextVisualRefresh = 0f;
                Instance.SyncSticks();
                Instance.SyncWorld();
            }
            WorldRequests.Show(reply);
        });
    }

    /// <summary>Host: args (node index, node id). Result: quantity, flint (0/1).</summary>
    static void HostGather(RequestActor actor, RequestArgs args, RequestReply reply)
    {
        GatherNodes g = Instance;
        int index = args.Int(0, -1);
        uint id = (uint)args.Int(1);
        if (g == null || g.set == null || index < 0 || index >= g.Count || g.NodeAt(index).id != id)
        {
            reply.Refuse("Il n'y a rien à ramasser ici.", NotificationType.Info);
            return;
        }
        GatherDefinition def = g.DefinitionOf(index);
        if (def == null || !IsAvailable(id) || !MaterialCatalog.InSeason(def))
        {
            reply.Refuse("Quelqu'un est passé avant vous : il n'y a plus rien ici.", NotificationType.Info);
            return;
        }
        if (!actor.Within(g.PositionOf(index), RemoteReach)) { reply.Refuse("Vous êtes trop loin pour ramasser."); return; }
        int qty = g.TakeFromNode(index, def, out bool flint);
        reply.Result.I(qty).I(flint ? 1 : 0);
        reply.Done(GatherToast(def, qty, flint));
        NetWorldObjects.MarkDirty();
    }

    // ───────────────────────── Visuals ─────────────────────────

    void Update()
    {
        if (set == null || Time.time < nextVisualRefresh) return;
        nextVisualRefresh = Time.time + VisualRefresh;
        SyncSticks();
        SyncWorld();
        if (player == null)
        {
            PlayerControllerCC p = PlayerRegistry.Local;
            if (p == null) return;
            player = p.transform;
        }
        RefreshVisuals(player.position);
    }

    void RefreshVisuals(Vector3 center)
    {
        wanted.Clear();
        int cx = Mathf.FloorToInt(center.x / CellSize), cz = Mathf.FloorToInt(center.z / CellSize);
        int r = Mathf.CeilToInt(VisualRadius / CellSize);
        float maxSq = VisualRadius * VisualRadius;
        for (int x = cx - r; x <= cx + r; x++)
            for (int z = cz - r; z <= cz + r; z++)
            {
                if (!cells.TryGetValue(Pack(x, z), out List<int> list)) continue;
                foreach (int i in list)
                {
                    if (i >= set.nodes.Count) continue;   // a stick, a tree, a stone: the thing itself is the visual
                    GatherNodeSet.Node n = set.nodes[i];
                    if (set.VisualFor(n.kind) == null) continue;
                    if ((n.position - center).sqrMagnitude > maxSq || !IsAvailable(n.id)) continue;
                    if (!MaterialCatalog.InSeason(MaterialCatalog.Gather(n.kind))) continue;   // glowing herbs: night only
                    wanted.Add(i);
                }
            }

        scratch.Clear();
        foreach (int i in shown.Keys) if (!wanted.Contains(i)) scratch.Add(i);
        foreach (int i in scratch) Hide(i);
        foreach (int i in wanted) if (!shown.ContainsKey(i)) Show(i);
    }

    void Show(int index)
    {
        GatherNodeSet.Node n = set.nodes[index];
        int k = (int)n.kind;
        GameObject go = null;
        if (pools.TryGetValue(k, out Stack<GameObject> pool) && pool.Count > 0) go = pool.Pop();
        if (go == null)
        {
            go = Instantiate(set.VisualFor(n.kind), visualRoot);
            foreach (Collider c in go.GetComponentsInChildren<Collider>()) c.enabled = false;   // never in the way
        }
        go.transform.SetPositionAndRotation(n.position, Quaternion.Euler(0f, n.yaw, 0f));
        go.transform.localScale = Vector3.one * Mathf.Max(0.01f, set.visualScale);
        go.SetActive(true);
        shown[index] = go;
    }

    void Hide(int index)
    {
        if (!shown.TryGetValue(index, out GameObject go)) return;
        shown.Remove(index);
        if (go == null) return;
        go.SetActive(false);
        int k = (int)set.nodes[index].kind;
        if (!pools.TryGetValue(k, out Stack<GameObject> pool)) pools[k] = pool = new Stack<GameObject>();
        pool.Push(go);
    }

    // ───────────────────────── Save ─────────────────────────

    public static GatherNodesSaveData Capture()
    {
        var data = new GatherNodesSaveData();
        float now = Now;
        foreach (var kv in regrowAt)
        {
            if (kv.Value <= now) continue;   // already grown back
            data.ids.Add(kv.Key);
            data.regrowAtMinute.Add(kv.Value);
        }
        return data;
    }

    /// <summary>Replaces the emptied nodes (load). Null (save older than Lot C1): every node full.</summary>
    public static void Apply(GatherNodesSaveData data)
    {
        regrowAt.Clear();
        if (data != null && data.ids != null && data.regrowAtMinute != null)
        {
            int n = Mathf.Min(data.ids.Count, data.regrowAtMinute.Count);
            for (int i = 0; i < n; i++) regrowAt[data.ids[i]] = data.regrowAtMinute[i];
        }
        if (Instance != null) { Instance.nextVisualRefresh = 0f; Instance.SyncSticks(); Instance.SyncWorld(); }   // also an older save: every stick back
    }

    /// <summary>Nodes emptied right now (console).</summary>
    public static int EmptiedCount
    {
        get
        {
            int c = 0;
            float now = Now;
            foreach (float at in regrowAt.Values) if (at > now) c++;
            return c;
        }
    }

    static long Key(Vector3 p) => Pack(Mathf.FloorToInt(p.x / CellSize), Mathf.FloorToInt(p.z / CellSize));
    static long Pack(int x, int z) => ((long)x << 32) ^ (uint)z;
}

/// <summary>
/// Prompt and aim anchor of the gather node offered to the player (one, moved by <see cref="GatherNodes"/>).
/// On a world node (a trunk, a rock) it carries that node's shape: the first-person reticle is tested against the
/// shape, not against a physics ray that the tree's or rock's own collider would stop (BUG-20261215-215003).
/// </summary>
public class GatherNodeTarget : MonoBehaviour, IAimShape, IPromptOffset
{
    public int Index { get; set; } = -1;

    /// <summary>Height of the prompt above the target (m); negative: the prompt's usual offset.</summary>
    public float PromptLift { get; set; } = -1f;

    public bool TryGetPromptOffset(out Vector3 offset)
    {
        offset = new Vector3(0f, PromptLift, 0f);
        return PromptLift >= 0f;
    }

    Bounds shape;
    bool hasShape;

    public void SetShape(Bounds b) { shape = b; hasShape = true; }
    public void ClearShape() { hasShape = false; }

    public bool TryGetAimShape(out Bounds b)
    {
        b = shape;
        return hasShape;
    }
}

/// <summary>Emptied gather nodes in the save, by stable id (<see cref="GatherNodeSet.StableId"/>).</summary>
[System.Serializable]
public class GatherNodesSaveData
{
    public List<uint> ids = new List<uint>();
    public List<float> regrowAtMinute = new List<float>();
}
