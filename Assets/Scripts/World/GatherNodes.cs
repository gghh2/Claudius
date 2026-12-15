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
///     nodes, picked up = that very instance hidden until it grows back (1 branch, 2-3 for a pile).
/// No node data (tool not run yet): nothing happens, nothing breaks.
/// </summary>
public class GatherNodes : MonoBehaviour
{
    const float CellSize = 16f;
    const float VisualRadius = 45f;
    const float VisualRefresh = 0.5f;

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
        if (Object.FindFirstObjectByType<PlayerControllerCC>() == null) return;   // Game scene only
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
            Debug.Log($"[Gather] {set.nodes.Count} points de collecte et {sticks.Count} bâtons au sol chargés, {regrowAt.Count} vidés.");
        SyncSticks();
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
    }

    // ───────────────────────── Lookup ─────────────────────────

    /// <summary>Nodes of the set, then the loose sticks.</summary>
    public int Count => set != null ? set.nodes.Count + sticks.Count : 0;

    bool IsStick(int index) => index >= set.nodes.Count;

    /// <summary>The node at <paramref name="index"/>; a loose stick reads as a branch node at the stick.</summary>
    public GatherNodeSet.Node NodeAt(int index)
    {
        if (!IsStick(index)) return set.nodes[index];
        Stick s = sticks[index - set.nodes.Count];
        return new GatherNodeSet.Node { id = s.id, kind = GatherKind.Branch, position = s.position, yaw = 0f };
    }

    Vector3 PositionOf(int index) => IsStick(index) ? sticks[index - set.nodes.Count].position : set.nodes[index].position;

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

    /// <summary>Node (or loose stick) <paramref name="index"/> can be gathered now: grown back and, for the herbs, at night.</summary>
    public bool CanGather(int index)
    {
        if (set == null || index < 0 || index >= Count) return false;
        GatherNodeSet.Node n = NodeAt(index);
        return IsAvailable(n.id) && MaterialCatalog.InSeason(MaterialCatalog.Gather(n.kind));
    }

    /// <summary>The prompt and aim target, moved onto node <paramref name="index"/> (one node offered at a time).</summary>
    public GatherNodeTarget TargetFor(int index)
    {
        GatherNodeSet.Node n = NodeAt(index);
        target.Index = index;
        target.transform.position = n.position;
        return target;
    }

    // ───────────────────────── Gathering ─────────────────────────

    /// <summary>
    /// Gathers node <paramref name="index"/>: a random yield into the inventory, a toast, and the node
    /// is empty until it grows back. Returns the quantity given (0: nothing, already empty).
    /// </summary>
    public int Gather(int index)
    {
        if (set == null || index < 0 || index >= Count) return 0;
        GatherNodeSet.Node n = NodeAt(index);
        GatherDefinition def = MaterialCatalog.Gather(n.kind);
        PlayerInventory inv = PlayerInventory.Instance;
        if (def == null || inv == null || !IsAvailable(n.id) || !MaterialCatalog.InSeason(def)) return 0;

        int qty;
        if (IsStick(index))
        {
            // The very stick on the ground goes: one branch, two or three for a pile.
            int s = index - set.nodes.Count;
            qty = sticks[s].pile ? Random.Range(2, 4) : 1;
            if (hiddenSticks.Add(s) && sticks[s].renderer != null) sticks[s].renderer.SetInstanceHidden(sticks[s].instance, true);
        }
        else qty = Random.Range(def.minYield, def.maxYield + 1);
        inv.AddItem(def.itemId, qty, "");
        regrowAt[n.id] = Now + def.regrowHours * 60f;
        Hide(index);
        if (NotificationManager.Instance != null)
            NotificationManager.Instance.ShowSuccess($"+{qty} {ConsumableCatalog.DisplayName(def.itemId).ToLowerInvariant()}");
        return qty;
    }

    // ───────────────────────── Visuals ─────────────────────────

    void Update()
    {
        if (set == null || Time.time < nextVisualRefresh) return;
        nextVisualRefresh = Time.time + VisualRefresh;
        SyncSticks();
        if (player == null)
        {
            PlayerControllerCC p = Object.FindFirstObjectByType<PlayerControllerCC>();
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
                    if (IsStick(i)) continue;   // the stick itself is the visual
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
        if (Instance != null) { Instance.nextVisualRefresh = 0f; Instance.SyncSticks(); }   // also an older save: every stick back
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

/// <summary>Prompt and aim anchor of the gather node offered to the player (one, moved by <see cref="GatherNodes"/>).</summary>
public class GatherNodeTarget : MonoBehaviour
{
    public int Index { get; set; } = -1;
}

/// <summary>Emptied gather nodes in the save, by stable id (<see cref="GatherNodeSet.StableId"/>).</summary>
[System.Serializable]
public class GatherNodesSaveData
{
    public List<uint> ids = new List<uint>();
    public List<float> regrowAtMinute = new List<float>();
}
