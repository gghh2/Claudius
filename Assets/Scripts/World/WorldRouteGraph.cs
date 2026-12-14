using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Read-only graph view of the <see cref="WorldPathNetwork"/>: nodes are the
/// path ends (merged when close), edges are the paths, and village QuestZones
/// (zoneName "village_*") are attached to their nearest node. Lets an NPC get
/// the polyline from one village to another through the network (Dijkstra on
/// path lengths). Built lazily from the scene; rebuilt if the network changes.
/// </summary>
public class WorldRouteGraph
{
    public const string VillagePrefix = "village_";

    const float NodeMergeRadius = 30f;     // path ends closer than this = same crossroads
    const float VillageAttachRadius = 90f; // village centre -> network node
    const float SecondaryCost = 1.25f;     // route cost per metre on a secondary path (main = 1)
    const float GameTrailCost = 3f;        // per metre on a game trail: only when it saves a long way round

    struct Edge
    {
        public int Path;
        public int To;
        public bool Reversed; // walk the path from its last point to its first
        public float Length;
    }

    readonly WorldPathNetwork network;
    readonly List<Vector3> nodes = new List<Vector3>();
    readonly List<List<Edge>> adjacency = new List<List<Edge>>();
    readonly Dictionary<string, int> villageNode = new Dictionary<string, int>();
    readonly Dictionary<string, QuestZone> villageZones = new Dictionary<string, QuestZone>();
    readonly List<int> pathStartNode = new List<int>(); // node of each path's first point (-1: unused path)
    readonly List<int> pathEndNode = new List<int>();

    static WorldRouteGraph cached;

    /// <summary>Graph of the scene's network, or null if there is none (or it is empty).</summary>
    public static WorldRouteGraph Current
    {
        get
        {
            if (cached != null && cached.network != null) return cached;
            WorldPathNetwork net = Object.FindFirstObjectByType<WorldPathNetwork>();
            cached = net != null && net.paths != null && net.paths.Count > 0 ? new WorldRouteGraph(net) : null;
            return cached;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { cached = null; }

    /// <summary>zoneNames of the villages linked to the network.</summary>
    public IEnumerable<string> Villages => villageNode.Keys;

    public QuestZone GetVillageZone(string zoneName)
    {
        QuestZone zone;
        return zoneName != null && villageZones.TryGetValue(zoneName, out zone) ? zone : null;
    }

    WorldRouteGraph(WorldPathNetwork network)
    {
        this.network = network;
        for (int p = 0; p < network.paths.Count; p++)
        {
            pathStartNode.Add(-1);
            pathEndNode.Add(-1);
            List<Vector3> pts = network.paths[p].points;
            if (pts == null || pts.Count < 2) continue;
            int a = NodeFor(pts[0]);
            int b = NodeFor(pts[pts.Count - 1]);
            if (a == b) continue;
            pathStartNode[p] = a;
            pathEndNode[p] = b;
            float length = 0f;
            for (int i = 1; i < pts.Count; i++) length += FlatDistance(pts[i - 1], pts[i]);
            // Walkers prefer the main trails: a secondary path counts a bit longer, a game trail much longer.
            PathTier tier = network.paths[p].tier;
            length *= tier == PathTier.GameTrail ? GameTrailCost : tier == PathTier.Secondary ? SecondaryCost : 1f;
            adjacency[a].Add(new Edge { Path = p, To = b, Reversed = false, Length = length });
            adjacency[b].Add(new Edge { Path = p, To = a, Reversed = true, Length = length });
        }

        // Settlements: "village_*" zones (Populate World) and the zones that have a hamlet of NPC homes.
        var hamletZones = new HashSet<string>();
        foreach (NPCHamlet hamlet in Object.FindObjectsByType<NPCHamlet>(FindObjectsSortMode.None))
            if (hamlet != null && !string.IsNullOrEmpty(hamlet.ZoneId)) hamletZones.Add(hamlet.ZoneId);
        foreach (QuestZone zone in Object.FindObjectsByType<QuestZone>(FindObjectsSortMode.None))
        {
            if (zone == null || string.IsNullOrEmpty(zone.zoneName)) continue;
            if (!zone.zoneName.StartsWith(VillagePrefix) && !hamletZones.Contains(zone.zoneName)) continue;
            int best = -1;
            float bestDist = VillageAttachRadius;
            for (int n = 0; n < nodes.Count; n++)
            {
                float d = FlatDistance(nodes[n], zone.transform.position);
                if (d < bestDist && adjacency[n].Count > 0) { bestDist = d; best = n; }
            }
            if (best < 0) continue;
            villageNode[zone.zoneName] = best;
            villageZones[zone.zoneName] = zone;
        }

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[Merchant] Graphe des sentiers : {nodes.Count} noeuds, {network.paths.Count} chemins, {villageNode.Count} village(s) relies.");
    }

    /// <summary>Connected components of the graph (nodes with at least one path); 1 = every crossroads reachable.</summary>
    public int ComponentCount
    {
        get
        {
            var seen = new bool[nodes.Count];
            int components = 0;
            var stack = new Stack<int>();
            for (int n = 0; n < nodes.Count; n++)
            {
                if (seen[n] || adjacency[n].Count == 0) continue;
                components++;
                seen[n] = true;
                stack.Push(n);
                while (stack.Count > 0)
                    foreach (Edge e in adjacency[stack.Pop()])
                        if (!seen[e.To]) { seen[e.To] = true; stack.Push(e.To); }
            }
            return components;
        }
    }

    /// <summary>Fresh graph of a network (not cached): editor measurements.</summary>
    public static WorldRouteGraph Build(WorldPathNetwork network) => new WorldRouteGraph(network);

    int NodeFor(Vector3 position)
    {
        for (int n = 0; n < nodes.Count; n++)
            if (FlatDistance(nodes[n], position) < NodeMergeRadius) return n;
        nodes.Add(position);
        adjacency.Add(new List<Edge>());
        return nodes.Count - 1;
    }

    /// <summary>Network distance between two villages (+infinity if unreachable).</summary>
    public float Distance(string fromVillage, string toVillage)
    {
        List<Edge> route;
        return ShortestRoute(fromVillage, toVillage, out route);
    }

    /// <summary>
    /// Polyline (world points) from one village to another along the paths,
    /// or null if they are not connected.
    /// </summary>
    public List<Vector3> BuildLeg(string fromVillage, string toVillage)
    {
        List<Edge> route;
        if (float.IsPositiveInfinity(ShortestRoute(fromVillage, toVillage, out route)) || route == null) return null;

        var points = new List<Vector3>();
        foreach (Edge e in route) AppendEdge(points, e);
        return points.Count >= 2 ? points : null;
    }

    /// <summary>
    /// Polyline (world points) between two arbitrary positions through the network:
    /// joins the path point closest to each end, then follows the paths (shortest way).
    /// Null if an end is farther than <paramref name="maxAccess"/> from the network, or
    /// if the two paths are not connected. The ends themselves are not included.
    /// </summary>
    public List<Vector3> BuildRoute(Vector3 from, Vector3 to, float maxAccess)
    {
        int pathA, indexA, pathB, indexB;
        if (!NearestPathPoint(from, maxAccess, out pathA, out indexA)) return null;
        if (!NearestPathPoint(to, maxAccess, out pathB, out indexB)) return null;

        var points = new List<Vector3>();
        if (pathA == pathB)
        {
            AppendSpan(points, pathA, indexA, indexB);
            return points;
        }

        // Leave path A by one of its ends, join path B by one of its ends: the cheapest of the 4.
        int lastA = network.paths[pathA].points.Count - 1, lastB = network.paths[pathB].points.Count - 1;
        float best = float.PositiveInfinity;
        List<Edge> bestRoute = null;
        int exitA = 0, entryB = 0;
        for (int ea = 0; ea < 2; ea++)
        {
            for (int eb = 0; eb < 2; eb++)
            {
                int endA = ea == 0 ? 0 : lastA, endB = eb == 0 ? 0 : lastB;
                List<Edge> middle;
                float cost = ShortestRoute(ea == 0 ? pathStartNode[pathA] : pathEndNode[pathA],
                                           eb == 0 ? pathStartNode[pathB] : pathEndNode[pathB], out middle);
                if (float.IsPositiveInfinity(cost)) continue;
                cost += SpanLength(pathA, indexA, endA) + SpanLength(pathB, endB, indexB);
                if (cost < best) { best = cost; bestRoute = middle; exitA = endA; entryB = endB; }
            }
        }
        if (bestRoute == null) return null;

        AppendSpan(points, pathA, indexA, exitA);
        foreach (Edge e in bestRoute) AppendEdge(points, e);
        AppendSpan(points, pathB, entryB, indexB);
        return points;
    }

    /// <summary>Closest point of a routable path to <paramref name="position"/>, within maxDistance.</summary>
    bool NearestPathPoint(Vector3 position, float maxDistance, out int path, out int index)
    {
        path = -1;
        index = -1;
        float best = maxDistance;
        for (int p = 0; p < network.paths.Count; p++)
        {
            if (pathStartNode[p] < 0) continue;
            List<Vector3> pts = network.paths[p].points;
            for (int i = 0; i < pts.Count; i++)
            {
                float d = FlatDistance(pts[i], position);
                if (d < best) { best = d; path = p; index = i; }
            }
        }
        return path >= 0;
    }

    float SpanLength(int path, int from, int to)
    {
        List<Vector3> pts = network.paths[path].points;
        int step = to >= from ? 1 : -1;
        float length = 0f;
        for (int i = from; i != to; i += step) length += FlatDistance(pts[i], pts[i + step]);
        return length;
    }

    void AppendSpan(List<Vector3> points, int path, int from, int to)
    {
        List<Vector3> pts = network.paths[path].points;
        int step = to >= from ? 1 : -1;
        for (int i = from; ; i += step)
        {
            AppendPoint(points, pts[i]);
            if (i == to) break;
        }
    }

    void AppendEdge(List<Vector3> points, Edge e)
    {
        List<Vector3> pts = network.paths[e.Path].points;
        for (int k = 0; k < pts.Count; k++) AppendPoint(points, pts[e.Reversed ? pts.Count - 1 - k : k]);
    }

    static void AppendPoint(List<Vector3> points, Vector3 p)
    {
        if (points.Count > 0 && FlatDistance(points[points.Count - 1], p) < 0.5f) return;
        points.Add(p);
    }

    float ShortestRoute(string fromVillage, string toVillage, out List<Edge> route)
    {
        route = null;
        int start, goal;
        if (fromVillage == null || toVillage == null) return float.PositiveInfinity;
        if (!villageNode.TryGetValue(fromVillage, out start) || !villageNode.TryGetValue(toVillage, out goal))
            return float.PositiveInfinity;
        return ShortestRoute(start, goal, out route);
    }

    /// <summary>Dijkstra between two nodes; +infinity (route null) if unreachable.</summary>
    float ShortestRoute(int start, int goal, out List<Edge> route)
    {
        route = null;
        if (start < 0 || goal < 0) return float.PositiveInfinity;
        if (start == goal) { route = new List<Edge>(); return 0f; }

        // Dijkstra (a few dozen nodes: a linear scan is enough).
        int n = nodes.Count;
        var dist = new float[n];
        var prevNode = new int[n];
        var prevEdge = new Edge[n];
        var done = new bool[n];
        for (int i = 0; i < n; i++) { dist[i] = float.PositiveInfinity; prevNode[i] = -1; }
        dist[start] = 0f;

        for (int iter = 0; iter < n; iter++)
        {
            int u = -1;
            for (int i = 0; i < n; i++)
                if (!done[i] && (u < 0 || dist[i] < dist[u])) u = i;
            if (u < 0 || float.IsPositiveInfinity(dist[u])) break;
            if (u == goal) break;
            done[u] = true;
            foreach (Edge e in adjacency[u])
            {
                float d = dist[u] + e.Length;
                if (d >= dist[e.To]) continue;
                dist[e.To] = d;
                prevNode[e.To] = u;
                prevEdge[e.To] = e;
            }
        }

        if (float.IsPositiveInfinity(dist[goal])) return float.PositiveInfinity;
        route = new List<Edge>();
        for (int v = goal; v != start; v = prevNode[v]) route.Add(prevEdge[v]);
        route.Reverse();
        return dist[goal];
    }

    public static float FlatDistance(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x, dz = a.z - b.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    /// <summary>Terrain height under (x, z) (active terrains, then a downward ray), or fallback.</summary>
    public static float GroundHeight(Vector3 position, float fallback)
    {
        foreach (Terrain t in Terrain.activeTerrains)
        {
            if (t == null || t.terrainData == null) continue;
            Vector3 o = t.GetPosition();
            Vector3 size = t.terrainData.size;
            if (position.x < o.x || position.z < o.z || position.x > o.x + size.x || position.z > o.z + size.z) continue;
            return t.SampleHeight(position) + o.y;
        }
        RaycastHit hit;
        if (Physics.Raycast(new Vector3(position.x, position.y + 50f, position.z), Vector3.down, out hit, 200f,
                            1 << 0, QueryTriggerInteraction.Ignore))
            return hit.point.y;
        return fallback;
    }
}
