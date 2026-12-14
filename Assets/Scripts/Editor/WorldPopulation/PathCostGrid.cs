using System.Collections.Generic;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// Coarse grid of the world for path routing: ground height, water, obstacles
    /// (buildings, props) and cells already used by a path. Least-cost routes
    /// (A*, Dijkstra) over 8 neighbours; the cost of a step grows with its grade,
    /// under water, with altitude, and drops on existing paths so routes merge.
    /// </summary>
    public class PathCostGrid
    {
        static readonly int[] DX = { 1, -1, 0, 0, 1, 1, -1, -1 };
        static readonly int[] DZ = { 0, 0, 1, -1, 1, -1, 1, -1 };
        const float Diagonal = 1.41421356f;

        public readonly int Width, Height;
        public readonly float Cell;
        public readonly Vector2 Min;

        readonly float[] height;
        readonly float[] cellFactor;     // water and altitude multiplier of entering the cell
        readonly bool[] water;
        readonly bool[] blocked;
        readonly bool[] road;
        readonly float gradeWeight, maxGrade, steepPenalty;
        float roadReuse;
        float[] noise;                   // optional per-cell cost multiplier (organic meanders)

        public PathCostGrid(IWorldHeightField field, float waterLevel, WorldPopulationSettings s, IEnumerable<Bounds> obstacles)
        {
            Rect area = field.Area;
            Cell = s.pathGridCell;
            Min = area.min;
            Width = Mathf.Max(2, Mathf.FloorToInt(area.width / Cell));
            Height = Mathf.Max(2, Mathf.FloorToInt(area.height / Cell));
            gradeWeight = s.pathGradeWeight;
            maxGrade = Mathf.Tan(s.pathMaxGradeDegrees * Mathf.Deg2Rad);
            steepPenalty = s.pathSteepPenalty;
            roadReuse = s.pathRoadReuse;

            int n = Width * Height;
            height = new float[n];
            cellFactor = new float[n];
            water = new bool[n];
            blocked = new bool[n];
            road = new bool[n];
            for (int z = 0; z < Height; z++)
                for (int x = 0; x < Width; x++)
                {
                    int i = z * Width + x;
                    Vector2 c = CellXZ(x, z);
                    if (!field.Contains(c.x, c.y)) { blocked[i] = true; continue; }
                    float h = field.Height(c.x, c.y);
                    height[i] = h;
                    water[i] = h < waterLevel;
                    float altitude = 1f + s.pathAltitudeWeight * Mathf.Max(0f, h - waterLevel) / 100f;
                    cellFactor[i] = altitude * (water[i] ? s.pathWaterPenalty : 1f);
                }
            foreach (Bounds b in obstacles) SetBlocked(b.min.x - 1f, b.min.z - 1f, b.max.x + 1f, b.max.z + 1f, true);
        }

        Vector2 CellXZ(int x, int z) => new Vector2(Min.x + (x + 0.5f) * Cell, Min.y + (z + 0.5f) * Cell);

        public int CellIndex(Vector3 p)
        {
            int x = Mathf.FloorToInt((p.x - Min.x) / Cell), z = Mathf.FloorToInt((p.z - Min.y) / Cell);
            if (x < 0 || z < 0 || x >= Width || z >= Height) return -1;
            return z * Width + x;
        }

        public Vector3 CellCenter(int i)
        {
            Vector2 c = CellXZ(i % Width, i / Width);
            return new Vector3(c.x, height[i], c.y);
        }

        public bool IsWater(int i) => water[i];
        public bool IsBlocked(int i) => blocked[i];
        public bool IsRoad(int i) => road[i];
        public float HeightOf(int i) => height[i];
        public int CellCount => Width * Height;

        /// <summary>Cost multiplier on cells already used by a path (lower = routes merge into trunks).</summary>
        public float RoadReuse { get => roadReuse; set => roadReuse = Mathf.Clamp(value, 0.05f, 1f); }

        /// <summary>
        /// Low-frequency noise on the step cost (1 +- amplitude): least-cost routes stop running in straight
        /// grid lines and wander like trodden paths. Deterministic for a seed.
        /// </summary>
        public void SetCostNoise(float amplitude, float scale, int seed)
        {
            if (amplitude <= 0f) { noise = null; return; }
            noise = new float[Width * Height];
            float ox = (seed % 997) * 13.37f, oz = (seed % 991) * 7.31f;
            for (int z = 0; z < Height; z++)
                for (int x = 0; x < Width; x++)
                {
                    Vector2 c = CellXZ(x, z);
                    float n = Mathf.PerlinNoise(c.x * scale + ox, c.y * scale + oz) * 2f - 1f;
                    noise[z * Width + x] = Mathf.Max(0.2f, 1f + n * amplitude);
                }
        }

        /// <summary>Extra per-cell cost multiplier (>= 1), e.g. big trunks a game trail winds around; null clears it.</summary>
        public void SetCellCost(float[] multiplier) { cellExtra = multiplier; }
        float[] cellExtra;

        /// <summary>Water deeper than maxDepth becomes impassable: crossings only at shallow fords.</summary>
        public int BlockDeepWater(float waterLevel, float maxDepth)
        {
            int count = 0;
            for (int i = 0; i < height.Length; i++)
                if (water[i] && !blocked[i] && waterLevel - height[i] > maxDepth) { blocked[i] = true; count++; }
            return count;
        }

        /// <summary>
        /// Cheapest route from start to the nearest cell already on a road (Dijkstra stopped at the first road
        /// cell reached), cell indices from start to that road cell; null if none within maxCost.
        /// </summary>
        public List<int> RouteToRoad(int start, float maxCost, out float totalCost)
        {
            totalCost = float.PositiveInfinity;
            if (start < 0) return null;
            var cost = new float[Width * Height];
            var parent = new int[Width * Height];
            for (int i = 0; i < cost.Length; i++) { cost[i] = float.PositiveInfinity; parent[i] = -1; }
            var open = new MinHeap();
            var closed = new bool[Width * Height];
            cost[start] = 0f;
            open.Push(start, 0f);
            int found = -1;
            while (open.Count > 0)
            {
                int current = open.Pop();
                if (closed[current]) continue;
                closed[current] = true;
                if (cost[current] > maxCost) break;
                if (road[current] && current != start) { found = current; break; }
                int cx = current % Width, cz = current / Width;
                for (int d = 0; d < 8; d++)
                {
                    int nx = cx + DX[d], nz = cz + DZ[d];
                    if (nx < 0 || nz < 0 || nx >= Width || nz >= Height) continue;
                    int next = nz * Width + nx;
                    if (closed[next] || blocked[next]) continue;
                    float c = cost[current] + StepCost(current, next, d < 4 ? Cell : Cell * Diagonal);
                    if (c >= cost[next]) continue;
                    cost[next] = c;
                    parent[next] = current;
                    open.Push(next, c);
                }
            }
            if (found < 0) return null;
            totalCost = cost[found];
            var route = new List<int>();
            for (int c = found; c != -1; c = parent[c]) route.Add(c);
            route.Reverse();
            return route;
        }

        /// <summary>Opens the cells around a network node (quest zone inside ruins, village square...).</summary>
        public void Unblock(Vector3 p, float radius) => SetBlocked(p.x - radius, p.z - radius, p.x + radius, p.z + radius, false);

        public void MarkRoad(IEnumerable<int> cells)
        {
            foreach (int i in cells) road[i] = true;
        }

        void SetBlocked(float x0, float z0, float x1, float z1, bool value)
        {
            int ix0 = Mathf.Max(0, Mathf.FloorToInt((x0 - Min.x) / Cell)), ix1 = Mathf.Min(Width - 1, Mathf.FloorToInt((x1 - Min.x) / Cell));
            int iz0 = Mathf.Max(0, Mathf.FloorToInt((z0 - Min.y) / Cell)), iz1 = Mathf.Min(Height - 1, Mathf.FloorToInt((z1 - Min.y) / Cell));
            for (int z = iz0; z <= iz1; z++)
                for (int x = ix0; x <= ix1; x++)
                {
                    int i = z * Width + x;
                    if (!value && cellFactor[i] <= 0f) continue;   // outside the world stays closed
                    blocked[i] = value;
                }
        }

        float StepCost(int from, int to, float length)
        {
            float grade = Mathf.Abs(height[to] - height[from]) / length;
            float cost = length * (1f + gradeWeight * grade * grade) * cellFactor[to];
            if (grade > maxGrade) cost *= steepPenalty;
            if (road[to]) cost *= roadReuse;
            if (noise != null) cost *= noise[to];
            if (cellExtra != null) cost *= cellExtra[to];
            return cost;
        }

        /// <summary>Cost of the cheapest route from source to every cell (+inf if unreachable).</summary>
        public float[] Dijkstra(int source)
        {
            var cost = new float[Width * Height];
            for (int i = 0; i < cost.Length; i++) cost[i] = float.PositiveInfinity;
            Search(source, -1, cost, null);
            return cost;
        }

        /// <summary>Cheapest route (cell indices, start to goal), null if none.</summary>
        public List<int> AStar(int start, int goal, out float totalCost)
        {
            var cost = new float[Width * Height];
            var parent = new int[Width * Height];
            for (int i = 0; i < cost.Length; i++) { cost[i] = float.PositiveInfinity; parent[i] = -1; }
            Search(start, goal, cost, parent);
            totalCost = cost[goal];
            if (float.IsPositiveInfinity(totalCost)) return null;

            var route = new List<int>();
            for (int c = goal; c != -1; c = parent[c]) route.Add(c);
            route.Reverse();
            return route;
        }

        /// <summary>Dijkstra (goal &lt; 0) or A* towards goal with an admissible straight-line heuristic.</summary>
        void Search(int start, int goal, float[] cost, int[] parent)
        {
            float hScale = roadReuse;   // cheapest possible cost per metre
            Vector3 goalPos = goal >= 0 ? CellCenter(goal) : Vector3.zero;
            var open = new MinHeap();
            var closed = new bool[Width * Height];
            cost[start] = 0f;
            open.Push(start, 0f);
            while (open.Count > 0)
            {
                int current = open.Pop();
                if (closed[current]) continue;
                closed[current] = true;
                if (current == goal) return;

                int cx = current % Width, cz = current / Width;
                for (int d = 0; d < 8; d++)
                {
                    int nx = cx + DX[d], nz = cz + DZ[d];
                    if (nx < 0 || nz < 0 || nx >= Width || nz >= Height) continue;
                    int next = nz * Width + nx;
                    if (closed[next] || (blocked[next] && next != goal)) continue;
                    float c = cost[current] + StepCost(current, next, d < 4 ? Cell : Cell * Diagonal);
                    if (c >= cost[next]) continue;
                    cost[next] = c;
                    if (parent != null) parent[next] = current;
                    float h = 0f;
                    if (goal >= 0)
                    {
                        Vector3 p = CellCenter(next);
                        float dx = p.x - goalPos.x, dz = p.z - goalPos.z;
                        h = Mathf.Sqrt(dx * dx + dz * dz) * hScale;
                    }
                    open.Push(next, c + h);
                }
            }
        }

        /// <summary>Binary min-heap with duplicate entries (stale ones skipped by the caller).</summary>
        class MinHeap
        {
            readonly List<int> nodes = new List<int>();
            readonly List<float> keys = new List<float>();

            public int Count => nodes.Count;

            public void Push(int node, float key)
            {
                nodes.Add(node);
                keys.Add(key);
                int i = nodes.Count - 1;
                while (i > 0)
                {
                    int p = (i - 1) / 2;
                    if (keys[p] <= keys[i]) break;
                    Swap(i, p);
                    i = p;
                }
            }

            public int Pop()
            {
                int top = nodes[0];
                int last = nodes.Count - 1;
                Swap(0, last);
                nodes.RemoveAt(last);
                keys.RemoveAt(last);
                int i = 0;
                while (true)
                {
                    int l = 2 * i + 1, r = l + 1, m = i;
                    if (l < nodes.Count && keys[l] < keys[m]) m = l;
                    if (r < nodes.Count && keys[r] < keys[m]) m = r;
                    if (m == i) break;
                    Swap(i, m);
                    i = m;
                }
                return top;
            }

            void Swap(int a, int b)
            {
                int n = nodes[a]; nodes[a] = nodes[b]; nodes[b] = n;
                float k = keys[a]; keys[a] = keys[b]; keys[b] = k;
            }
        }
    }
}
