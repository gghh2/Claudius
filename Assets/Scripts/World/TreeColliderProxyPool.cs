using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Buttress-root collision near the players. A terrain tree prototype can only
/// carry one primitive collider on its root (here, a thin trunk capsule), so the
/// star of buttress boxes described by a <see cref="TreeCollisionShape"/> is
/// placed by a small pool of proxies on the matching trees within
/// <see cref="radius"/> of a player: every player on a network host (the creatures it runs meet them around
/// the clients too), this machine's own player elsewhere (<see cref="PlayerAnchors"/>, ADR 0003 step 0.6).
/// Far NPCs and fauna only meet the trunk.
/// Proxies are on the terrain's layer and carry <see cref="TreeColliderProxy"/>
/// so ObstacleFeelers treats them as terrain trees.
/// </summary>
[DisallowMultipleComponent]
public class TreeColliderProxyPool : MonoBehaviour
{
    [SerializeField] TreeCollisionShape[] shapes;
    [Tooltip("Trees closer than this to the player get their buttress colliders (m).")]
    [SerializeField] float radius = 40f;
    [Tooltip("The set of trees is refreshed when the player has moved this far (m).")]
    [SerializeField] float refreshDistance = 3f;
    [SerializeField] float refreshInterval = 0.25f;

    const float CellSize = 32f;

    struct Tree
    {
        public Vector3 position;
        public float yawDeg, widthScale, heightScale;
        public TreeCollisionShape shape;
    }

    readonly List<Tree> trees = new List<Tree>();
    readonly Dictionary<Vector2Int, List<int>> grid = new Dictionary<Vector2Int, List<int>>();
    readonly Dictionary<int, TreeColliderProxy> active = new Dictionary<int, TreeColliderProxy>();
    readonly Stack<TreeColliderProxy> free = new Stack<TreeColliderProxy>();
    readonly HashSet<int> wanted = new HashSet<int>();
    readonly List<int> released = new List<int>();

    readonly List<Vector3> anchors = new List<Vector3>();
    readonly List<Vector3> lastAnchors = new List<Vector3>();
    float nextRefresh;
    int proxyLayer;

    public int ActiveCount => active.Count;

    void Start()
    {
        IndexTrees();
    }

    void IndexTrees()
    {
        trees.Clear();
        grid.Clear();
        if (shapes == null || shapes.Length == 0) return;

        foreach (Terrain terrain in Terrain.activeTerrains)
        {
            TerrainData data = terrain.terrainData;
            if (data == null) continue;
            proxyLayer = terrain.gameObject.layer;

            TreePrototype[] protos = data.treePrototypes;
            var shapeOf = new TreeCollisionShape[protos.Length];
            bool any = false;
            for (int p = 0; p < protos.Length; p++)
                foreach (TreeCollisionShape s in shapes)
                    if (s != null && s.prefab != null && protos[p].prefab == s.prefab) { shapeOf[p] = s; any = true; }
            if (!any) continue;

            Vector3 origin = terrain.transform.position;
            Vector3 size = data.size;
            foreach (TreeInstance inst in data.treeInstances)
            {
                int p = inst.prototypeIndex;
                if (p < 0 || p >= shapeOf.Length || shapeOf[p] == null) continue;
                var tree = new Tree
                {
                    position = origin + Vector3.Scale(inst.position, size),
                    yawDeg = inst.rotation * Mathf.Rad2Deg,
                    widthScale = inst.widthScale,
                    heightScale = inst.heightScale,
                    shape = shapeOf[p],
                };
                Vector2Int cell = CellOf(tree.position);
                if (!grid.TryGetValue(cell, out List<int> list)) grid[cell] = list = new List<int>();
                list.Add(trees.Count);
                trees.Add(tree);
            }
        }
    }

    static Vector2Int CellOf(Vector3 p) =>
        new Vector2Int(Mathf.FloorToInt(p.x / CellSize), Mathf.FloorToInt(p.z / CellSize));

    void Update()
    {
        if (Time.time < nextRefresh) return;
        nextRefresh = Time.time + refreshInterval;
        if (trees.Count == 0)
        {
            // Terrains may become active after Start (scene loading): retry until indexed.
            IndexTrees();
            if (trees.Count == 0) { nextRefresh = Time.time + 2f; return; }
        }

        PlayerAnchors.Fill(anchors);
        if (anchors.Count == 0 && Camera.main != null) anchors.Add(Camera.main.transform.position);
        if (anchors.Count == 0) return;
        if (!AnchorsMoved()) return;
        lastAnchors.Clear();
        lastAnchors.AddRange(anchors);
        Refresh();
    }

    /// <summary>A player came or went, or one has moved <see cref="refreshDistance"/> since the last refresh.</summary>
    bool AnchorsMoved()
    {
        if (anchors.Count != lastAnchors.Count) return true;
        float r2 = refreshDistance * refreshDistance;
        for (int i = 0; i < anchors.Count; i++)
            if ((anchors[i] - lastAnchors[i]).sqrMagnitude >= r2) return true;
        return false;
    }

    void Refresh()
    {
        wanted.Clear();
        foreach (Vector3 center in anchors) AddWanted(center);

        released.Clear();
        foreach (KeyValuePair<int, TreeColliderProxy> kv in active)
            if (!wanted.Contains(kv.Key)) released.Add(kv.Key);
        foreach (int i in released)
        {
            TreeColliderProxy proxy = active[i];
            active.Remove(i);
            proxy.gameObject.SetActive(false);
            free.Push(proxy);
        }

        foreach (int i in wanted)
        {
            if (active.ContainsKey(i)) continue;
            TreeColliderProxy proxy = free.Count > 0 ? free.Pop() : CreateProxy();
            proxy.Place(trees[i].shape, trees[i].position, trees[i].yawDeg, trees[i].widthScale, trees[i].heightScale);
            proxy.gameObject.SetActive(true);
            active[i] = proxy;
        }
    }

    /// <summary>The trees within <see cref="radius"/> of <paramref name="center"/> are wanted.</summary>
    void AddWanted(Vector3 center)
    {
        float reach = radius + refreshDistance;
        Vector2Int lo = CellOf(center - new Vector3(reach, 0f, reach));
        Vector2Int hi = CellOf(center + new Vector3(reach, 0f, reach));
        float r2 = radius * radius;
        for (int cx = lo.x; cx <= hi.x; cx++)
        for (int cz = lo.y; cz <= hi.y; cz++)
        {
            if (!grid.TryGetValue(new Vector2Int(cx, cz), out List<int> list)) continue;
            foreach (int i in list)
            {
                Vector3 d = trees[i].position - center;
                if (d.x * d.x + d.z * d.z <= r2) wanted.Add(i);
            }
        }
    }

    TreeColliderProxy CreateProxy()
    {
        var go = new GameObject("TreeColliderProxy") { layer = proxyLayer };
        go.transform.SetParent(transform, false);
        return go.AddComponent<TreeColliderProxy>();
    }
}
