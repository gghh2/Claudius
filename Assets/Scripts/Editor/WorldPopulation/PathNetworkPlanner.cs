using System.Collections.Generic;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// Plans the path network: nodes (villages, island quest zones, shuttle...),
    /// least-cost cost matrix on the terrain, minimum spanning tree plus a few
    /// loops where the tree forces a big detour, then routes in order of length
    /// (later routes reuse earlier ones, so paths merge into trunks) and smooths
    /// them. Read-only: never changes the scene.
    /// </summary>
    public static class PathNetworkPlanner
    {
        const float NodeClearance = 14f;          // obstacles ignored this close to a node
        const float MaxObstacleFootprint = 150f;  // bigger colliders are planes / water

        public static List<PathPlan> Build(WorldPopulationSettings s, IWorldHeightField field, float waterLevel,
                                           List<VillagePlan> villages, List<string> warnings)
        {
            var paths = new List<PathPlan>();
            List<PathNode> nodes = CollectNodes(s, field, villages);
            if (nodes.Count < 2) { warnings.Add("Paths: fewer than 2 points to link."); return paths; }

            var grid = new PathCostGrid(field, waterLevel, s, Obstacles());
            var cells = new int[nodes.Count];
            for (int i = 0; i < nodes.Count; i++)
            {
                cells[i] = grid.CellIndex(nodes[i].Position);
                grid.Unblock(nodes[i].Position, NodeClearance);
            }

            float[,] cost = CostMatrix(grid, cells);
            List<Vector2Int> edges = SpanningTree(cost, warnings, nodes);
            int treeEdges = edges.Count;
            AddLoops(cost, edges, s.pathExtraLoops, s.pathLoopMinRatio);

            for (int e = 0; e < edges.Count; e++)
            {
                Vector2Int edge = edges[e];
                float routeCost;
                List<int> route = grid.AStar(cells[edge.x], cells[edge.y], out routeCost);
                if (route == null) { warnings.Add($"Paths: no route {nodes[edge.x].Name} -> {nodes[edge.y].Name}."); continue; }
                grid.MarkRoad(route);
                paths.Add(ToPath(route, grid, nodes[edge.x], nodes[edge.y], e >= treeEdges, s, field));
            }
            return paths;
        }

        /// <summary>Villages, then the island's quest zones and the extra named objects; close points merged.</summary>
        static List<PathNode> CollectNodes(WorldPopulationSettings s, IWorldHeightField field, List<VillagePlan> villages)
        {
            var raw = new List<PathNode>();
            foreach (VillagePlan v in villages) raw.Add(new PathNode { Name = v.Name, Position = v.Center });
            if (s.pathLinkIslandZones)
                foreach (QuestZone z in Object.FindObjectsByType<QuestZone>(FindObjectsSortMode.None))
                {
                    if (z.GetComponentInParent<WorldPopulationRoot>() != null) continue; // village zones: already nodes
                    if (z.IsWild) continue;                                              // natural landmarks: no paths
                    raw.Add(new PathNode { Name = z.zoneName, Position = z.transform.position });
                }
            foreach (string name in s.pathExtraPointNames)
            {
                GameObject go = string.IsNullOrEmpty(name) ? null : GameObject.Find(name);
                if (go != null) raw.Add(new PathNode { Name = name, Position = go.transform.position });
            }

            var nodes = new List<PathNode>();
            foreach (PathNode n in raw)
            {
                if (!field.Contains(n.Position.x, n.Position.z)) continue;
                PathNode near = nodes.Find(m => VillageSiteFinder.FlatDistance(m.Position, n.Position) < s.pathClusterRadius);
                if (near != null) near.Name += " + " + n.Name;
                else nodes.Add(n);
            }
            nodes.Sort((a, b) => a.Position.x != b.Position.x ? a.Position.x.CompareTo(b.Position.x) : a.Position.z.CompareTo(b.Position.z));
            return nodes;
        }

        /// <summary>Static, solid colliders of the scene (buildings, props): routes go around them.</summary>
        static IEnumerable<Bounds> Obstacles()
        {
            foreach (Collider c in Object.FindObjectsByType<Collider>(FindObjectsSortMode.None))
            {
                if (!c.enabled || c.isTrigger || c is TerrainCollider || c is CharacterController) continue;
                if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic) continue;
                if (c.GetComponentInParent<CreatureBrain>() != null || c.GetComponentInParent<NPC>() != null) continue;
                Bounds b = c.bounds;
                if (b.size.x > MaxObstacleFootprint || b.size.z > MaxObstacleFootprint) continue;
                yield return b;
            }
        }

        static float[,] CostMatrix(PathCostGrid grid, int[] cells)
        {
            int n = cells.Length;
            var cost = new float[n, n];
            for (int i = 0; i < n; i++)
            {
                if (cells[i] < 0) { for (int j = 0; j < n; j++) cost[i, j] = float.PositiveInfinity; continue; }
                float[] all = grid.Dijkstra(cells[i]);
                for (int j = 0; j < n; j++) cost[i, j] = cells[j] < 0 ? float.PositiveInfinity : all[cells[j]];
            }
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                    cost[i, j] = cost[j, i] = Mathf.Min(cost[i, j], cost[j, i]);
            return cost;
        }

        /// <summary>Kruskal on the route costs.</summary>
        static List<Vector2Int> SpanningTree(float[,] cost, List<string> warnings, List<PathNode> nodes)
        {
            int n = cost.GetLength(0);
            var candidates = new List<Vector2Int>();
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                    if (!float.IsPositiveInfinity(cost[i, j])) candidates.Add(new Vector2Int(i, j));
            candidates.Sort((a, b) => cost[a.x, a.y].CompareTo(cost[b.x, b.y]));

            var root = new int[n];
            for (int i = 0; i < n; i++) root[i] = i;
            var tree = new List<Vector2Int>();
            foreach (Vector2Int e in candidates)
            {
                int ra = Find(root, e.x), rb = Find(root, e.y);
                if (ra == rb) continue;
                root[ra] = rb;
                tree.Add(e);
            }
            if (tree.Count < n - 1)
                warnings.Add($"Paths: network split ({n - 1 - tree.Count} point(s) unreachable, e.g. on an island).");
            return tree;
        }

        static int Find(int[] root, int i)
        {
            while (root[i] != i) { root[i] = root[root[i]]; i = root[i]; }
            return i;
        }

        /// <summary>Adds the links that save the most compared with going through the network.</summary>
        static void AddLoops(float[,] cost, List<Vector2Int> edges, int count, float minRatio)
        {
            int n = cost.GetLength(0);
            for (int k = 0; k < count; k++)
            {
                float[,] net = NetworkDistances(cost, edges, n);
                float bestRatio = minRatio;
                Vector2Int best = new Vector2Int(-1, -1);
                for (int i = 0; i < n; i++)
                    for (int j = i + 1; j < n; j++)
                    {
                        if (float.IsPositiveInfinity(cost[i, j]) || edges.Contains(new Vector2Int(i, j))) continue;
                        float ratio = net[i, j] / Mathf.Max(1f, cost[i, j]);
                        if (ratio > bestRatio) { bestRatio = ratio; best = new Vector2Int(i, j); }
                    }
                if (best.x < 0) return;
                edges.Add(best);
            }
        }

        /// <summary>Floyd-Warshall on the chosen links (a few dozen nodes at most).</summary>
        static float[,] NetworkDistances(float[,] cost, List<Vector2Int> edges, int n)
        {
            var d = new float[n, n];
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                    d[i, j] = i == j ? 0f : float.PositiveInfinity;
            foreach (Vector2Int e in edges) d[e.x, e.y] = d[e.y, e.x] = cost[e.x, e.y];
            for (int m = 0; m < n; m++)
                for (int i = 0; i < n; i++)
                    for (int j = 0; j < n; j++)
                        if (d[i, m] + d[m, j] < d[i, j]) d[i, j] = d[i, m] + d[m, j];
            return d;
        }

        static PathPlan ToPath(List<int> route, PathCostGrid grid, PathNode from, PathNode to, bool loop,
                               WorldPopulationSettings s, IWorldHeightField field)
        {
            var raw = new List<Vector3>(route.Count + 2) { from.Position };
            float water = 0f;
            for (int i = 0; i < route.Count; i++)
            {
                raw.Add(grid.CellCenter(route[i]));
                if (grid.IsWater(route[i])) water += grid.Cell;
            }
            raw.Add(to.Position);

            var path = new PathPlan { From = from.Name, To = to.Name, IsLoop = loop, WaterLength = water };
            path.Points = PathSmoother.Smooth(raw, s.pathControlSpacing, s.pathSampleSpacing, field);
            for (int i = 1; i < path.Points.Count; i++) path.Length += VillageSiteFinder.FlatDistance(path.Points[i - 1], path.Points[i]);
            return path;
        }
    }
}
