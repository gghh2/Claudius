using System.Collections.Generic;
using System.Text;
using Claudius.EditorTools.Vegetation;
using Claudius.EditorTools.WorldPopulation;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Paths
{
    /// <summary>
    /// Tools/Claudius/Paths/Extend Network: grows the Populate World network into an organic one, without
    /// rebuilding it:
    ///   1. main trail ends left under water (zones moved since Populate World) are trimmed back to the shore;
    ///   2. main links: every QuestZone (wild ones included) far from the trails gets a trail to the nearest one;
    ///   3. secondary paths (sentes): clearings (few trees, gentle slope) spread over the map, each linked to the
    ///      nearest trail (later ones may join earlier ones: branching), plus a few loops between clearings;
    ///   4. game trails: shore drinking places linked to the nearest trail.
    /// Routing = the Populate World cost grid (grade, water, obstacles, reuse of the trails) with a Perlin
    /// meander and deep water blocked (shallow fords only). New paths start exactly on a network point, and the
    /// host path is split there so WorldRouteGraph sees the crossroads. They are flagged organic (replaced at
    /// each run) and painted / levelled per tier (no terrain Undo: too heavy). Run Dress Paths afterwards.
    /// </summary>
    public static class PathNetworkExtender
    {
        public const string JunctionName = "Junction";
        const float NodeMergeRadius = 30f;     // WorldRouteGraph merges path ends closer than this
        const float ZoneClearance = 14f;       // obstacles ignored this close to a linked zone (its buildings)
        const float ZoneExclusion = 60f;       // no clearing / drinking place this close to a QuestZone
        const float MaxObstacleFootprint = 150f;
        const float DryMargin = 0.3f;          // a trail point is dry above water + this

        static float costBound = 12f;   // route cost limit = max length x this (higher: long mountain switchbacks)

        struct Route
        {
            public string from, to;
            public PathTier tier;
            public List<Vector3> smooth;   // junction -> destination, PathSmoother samples (painting)
            public List<Vector3> points;   // the network points (every other sample, grounded; [0] = the junction)
            public float length;
        }

        public static string RemoveOrganic()
        {
            WorldPathNetwork network = Object.FindFirstObjectByType<WorldPathNetwork>();
            if (network == null) return "no WorldPathNetwork";
            Undo.RecordObject(network, "Remove Extended Trails");
            int removed = network.paths.RemoveAll(p => p.organic);
            EditorUtility.SetDirty(network);
            return removed + " extended trail(s) removed from the network (the painted / levelled terrain and the split main trails are kept).";
        }

        public static string Extend(PathDressingSettings s)
        {
            WorldPathNetwork network = Object.FindFirstObjectByType<WorldPathNetwork>();
            if (network == null) return "no WorldPathNetwork: run Populate World first\n";
            var watch = System.Diagnostics.Stopwatch.StartNew();
            WorldPopulationSettings ws = WorldPopulationDefaults.LoadOrCreate();
            SceneTerrainHeightField field = SceneTerrainHeightField.FromOpenScene();
            float water = WorldReliefMenu.FindWaterLevel();
            var report = new StringBuilder();
            var rnd = new System.Random(s.seed + 17);

            Undo.RecordObject(network, "Extend Network");
            int removed = network.paths.RemoveAll(p => p.organic);
            if (removed > 0) report.AppendLine("  previous extended trails removed: " + removed);
            if (s.trimDrownedEnds) report.AppendLine("  drowned ends: " + TrimDrownedEnds(network, water));

            // Before the new paths join the network: the existing trails keep their bed, the new ones get levelled.
            var protectedAreas = new ProtectedAreaMap(field.Area);

            var grid = new PathCostGrid(field, water, ws, Obstacles());
            grid.SetCostNoise(s.organicNoise, s.organicNoiseScale, s.seed);
            int deep = grid.BlockDeepWater(water, s.maxFordDepth);
            var roadPoints = new Dictionary<int, Vector3>();   // road cell -> a network point in it (junction snap)
            foreach (WorldPathNetwork.Path path in network.paths)
                if (path.from != PathBranchBuilder.JunctionName) MarkRoad(grid, path.points, roadPoints, water, s.maxFordDepth);
            report.AppendFormat("  grid {0}x{1} cells of {2:0} m, {3} deep-water cells blocked\n", grid.Width, grid.Height, grid.Cell, deep);

            var zones = new List<QuestZone>(Object.FindObjectsByType<QuestZone>(FindObjectsSortMode.None));
            var routes = new List<Route>();

            // ---- 1. main links to the QuestZones far from every trail (nearest first: later ones may join them).
            grid.RoadReuse = ws.pathRoadReuse;
            var linkable = new List<KeyValuePair<float, QuestZone>>();
            foreach (QuestZone z in zones)
            {
                Vector3 p = z.transform.position;
                if (!field.Contains(p.x, p.z) || field.Height(p.x, p.z) < water + DryMargin) continue;
                float d = DistanceToNetwork(network, p);
                if (d > s.zoneLinkMinDistance) linkable.Add(new KeyValuePair<float, QuestZone>(d, z));
            }
            // Hamlets of NPC homes: their gathering point (campfire) gets a trail too.
            var places = new List<KeyValuePair<float, KeyValuePair<string, Vector3>>>();
            foreach (var kv in linkable)
                places.Add(new KeyValuePair<float, KeyValuePair<string, Vector3>>(kv.Key,
                    new KeyValuePair<string, Vector3>(kv.Value.zoneName, kv.Value.transform.position)));
            foreach (NPCHamlet h in Object.FindObjectsByType<NPCHamlet>(FindObjectsSortMode.None))
            {
                Vector3 p = h.GatheringPoint;
                if (!field.Contains(p.x, p.z) || field.Height(p.x, p.z) < water + DryMargin) continue;
                float d = DistanceToNetwork(network, p);
                if (d > s.zoneLinkMinDistance * 0.5f)
                    places.Add(new KeyValuePair<float, KeyValuePair<string, Vector3>>(d, new KeyValuePair<string, Vector3>(h.name, p)));
            }
            places.Sort((a, b) => a.Key.CompareTo(b.Key));
            int zoneLinks = 0;
            foreach (var kv in places)
            {
                Vector3 p = kv.Value.Value;
                string placeName = kv.Value.Key;
                grid.Unblock(p, ZoneClearance);
                Route r;
                string why = TryRoute(grid, field, roadPoints, p, placeName, PathTier.Main, ws.pathControlSpacing,
                                      ws.pathSampleSpacing, s.zoneLinkMaxLength, water, s.maxFordDepth, out r);
                if (why != null) { report.AppendFormat("  {0}: {1}\n", placeName, why); continue; }
                routes.Add(r);
                zoneLinks++;
            }

            // ---- 2. secondary paths to clearings, then loops between clearings.
            grid.RoadReuse = ws.pathRoadReuse;
            float[] roadDist = RoadDistance(grid);
            List<int> clearings = FindClearings(grid, s, water, zones, roadDist, rnd);
            var clearingLinks = new List<KeyValuePair<Vector3, Route>>();   // clearing centre, its link
            foreach (int c in clearings)
            {
                if (s.secondaryMaxCount > 0 && clearingLinks.Count >= s.secondaryMaxCount) break;
                Vector3 p = Grounded(grid.CellCenter(c), field);
                Route r;
                string why = TryRoute(grid, field, roadPoints, p, string.Format("Clearing ({0:0}, {1:0})", p.x, p.z), PathTier.Secondary,
                                      s.secondaryControlSpacing, ws.pathSampleSpacing, s.secondaryMaxLength, water, s.maxFordDepth, out r);
                if (why != null) continue;
                routes.Add(r);
                clearingLinks.Add(new KeyValuePair<Vector3, Route>(p, r));
            }
            int loops = BuildLoops(grid, field, roadPoints, clearingLinks, s, ws, water, routes);

            // ---- 3. game trails: drinking places on the shore -> nearest trail (they cut through more).
            grid.RoadReuse = s.gameTrailRoadReuse;
            var bigTrees = new TallTrees(s.gameTrailKeepTreeHeight);
            grid.SetCellCost(bigTrees.CellCost(grid));
            roadDist = RoadDistance(grid);
            List<int> shores = FindDrinkingPlaces(grid, s, water, zones, roadDist, rnd);
            int gameTrails = 0;
            foreach (int c in shores)
            {
                if (s.gameTrailMaxCount > 0 && gameTrails >= s.gameTrailMaxCount) break;
                Vector3 p = Grounded(grid.CellCenter(c), field);
                Route r;
                string why = TryRoute(grid, field, roadPoints, p, string.Format("Water ({0:0}, {1:0})", p.x, p.z), PathTier.GameTrail,
                                      s.gameTrailControlSpacing, ws.pathSampleSpacing, s.gameTrailMaxLength, water, s.maxFordDepth, out r,
                                      bigTrees, s.gameTrailWidth * 0.5f);
                if (why != null) continue;
                routes.Add(r);
                gameTrails++;
            }

            grid.SetCellCost(null);
            report.AppendFormat("  game trails kept clear of {0} trees taller than {1:0} m\n", bigTrees.Count, s.gameTrailKeepTreeHeight);

            // ---- 4. into the network (host paths split at the junctions), then onto the terrain.
            var junctions = new List<Vector3>();
            foreach (Route r in routes)
            {
                var path = new WorldPathNetwork.Path { from = r.from, to = r.to, tier = r.tier, organic = true, points = r.points };
                network.paths.Add(path);
                // Loops run between two clearings (path ends): only the junction routes start on a host path.
                if (r.from == JunctionName) junctions.Add(r.points[0]);
            }
            int splits = 0;
            foreach (Vector3 j in junctions) if (SplitHostAt(network, j)) splits++;

            report.AppendFormat("  new trails: {0} zone link(s) {1:0} m, {2} secondary path(s) + {3} loop(s) {4:0} m, {5} game trail(s) {6:0} m; {7} host path(s) split at a junction\n",
                                zoneLinks, Length(routes, PathTier.Main), clearingLinks.Count, loops, Length(routes, PathTier.Secondary),
                                gameTrails, Length(routes, PathTier.GameTrail), splits);
            report.AppendLine("  terrain: " + Paint(field, routes, ws, s, water, protectedAreas));
            report.AppendLine("  " + CutTrunksOnTrails(network));
            EditorUtility.SetDirty(network);
            report.AppendFormat("  done in {0:0.0} s\n", watch.Elapsed.TotalSeconds);
            return report.ToString();
        }

        /// <summary>
        /// Tools/Claudius/Paths/Extend Periphery: additive (keeps every trail): links the zones still far from the
        /// network with long trails (switchbacks on the mountains, around the lakes), then a few long trails along
        /// valleys / lake shores to the areas farthest from any trail.
        /// </summary>
        public static string ExtendPeriphery(PathDressingSettings s)
        {
            WorldPathNetwork network = Object.FindFirstObjectByType<WorldPathNetwork>();
            if (network == null) return "no WorldPathNetwork\n";
            var watch = System.Diagnostics.Stopwatch.StartNew();
            WorldPopulationSettings ws = WorldPopulationDefaults.LoadOrCreate();
            SceneTerrainHeightField field = SceneTerrainHeightField.FromOpenScene();
            float water = WorldReliefMenu.FindWaterLevel();
            var report = new StringBuilder();
            Undo.RecordObject(network, "Extend Periphery");
            var protectedAreas = new ProtectedAreaMap(field.Area);

            var grid = new PathCostGrid(field, water, ws, Obstacles());
            grid.SetCostNoise(s.organicNoise, s.organicNoiseScale, s.seed + 1);
            grid.BlockDeepWater(water, s.maxFordDepth);
            var roadPoints = new Dictionary<int, Vector3>();
            foreach (WorldPathNetwork.Path path in network.paths)
                if (path.from != PathBranchBuilder.JunctionName) MarkRoad(grid, path.points, roadPoints, water, s.maxFordDepth);

            // Shores attract the long trails (cells next to water), the open water stays expensive.
            var shore = new float[grid.CellCount];
            for (int i = 0; i < shore.Length; i++)
            {
                shore[i] = 1f;
                if (grid.IsWater(i) || grid.IsBlocked(i)) continue;
                int x = i % grid.Width, z = i / grid.Width;
                for (int dz = -2; dz <= 2 && shore[i] == 1f; dz++)
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        int nx = x + dx, nz = z + dz;
                        if (nx < 0 || nz < 0 || nx >= grid.Width || nz >= grid.Height) continue;
                        if (grid.IsWater(nz * grid.Width + nx)) { shore[i] = s.shoreAttraction; break; }
                    }
            }
            grid.SetCellCost(shore);
            grid.RoadReuse = ws.pathRoadReuse;
            costBound = 30f;
            var routes = new List<Route>();
            try
            {
                // 1. zones still away from the network, nearest first.
                var zones = new List<QuestZone>(Object.FindObjectsByType<QuestZone>(FindObjectsSortMode.None));
                var far = new List<KeyValuePair<float, QuestZone>>();
                foreach (QuestZone z in zones)
                {
                    Vector3 p = z.transform.position;
                    if (!field.Contains(p.x, p.z)) continue;
                    float d = DistanceToNetwork(network, p);
                    if (d > s.zoneLinkMinDistance) far.Add(new KeyValuePair<float, QuestZone>(d, z));
                }
                far.Sort((a, b) => a.Key.CompareTo(b.Key));
                foreach (var kv in far)
                {
                    Vector3 p = kv.Value.transform.position;
                    // Zones on the water (waterfall pools, lakes, fords): the trail ends at the nearest dry bank.
                    if (field.Height(p.x, p.z) < water + DryMargin)
                    {
                        Vector3 bank;
                        if (!NearestDry(grid, p, 120f, water, out bank)) { report.AppendFormat("  zone {0}: no dry bank\n", kv.Value.zoneName); continue; }
                        p = Grounded(bank, field);
                        if (DistanceToNetwork(network, p) <= s.zoneLinkMinDistance) continue;
                    }
                    grid.Unblock(p, ZoneClearance);
                    Route r;
                    string why = TryRoute(grid, field, roadPoints, p, kv.Value.zoneName, PathTier.Main, ws.pathControlSpacing,
                                          ws.pathSampleSpacing, s.peripheryLinkMaxLength, water, s.maxFordDepth, out r);
                    report.AppendFormat("  zone {0}: {1}\n", kv.Value.zoneName, why ?? string.Format("linked, {0:0} m", r.length));
                    if (why == null) routes.Add(r);
                }

                // 2. long trails to the areas farthest from any trail (valley floors: gentle, low).
                float[] roadDist = RoadDistance(grid);
                float maxGrade = Mathf.Tan(10f * Mathf.Deg2Rad);
                var candidates = new List<KeyValuePair<float, int>>();
                for (int z = 1; z < grid.Height - 1; z++)
                    for (int x = 1; x < grid.Width - 1; x++)
                    {
                        int i = z * grid.Width + x;
                        if (grid.IsBlocked(i) || grid.IsWater(i) || grid.HeightOf(i) < water + 1f) continue;
                        if (roadDist[i] < s.longTrailMinFromTrail || roadDist[i] > s.longTrailMaxLength * 0.8f) continue;
                        if (Grade(grid, x, z) > maxGrade || NearZone(grid.CellCenter(i), zones, ZoneExclusion)) continue;
                        // Farthest first, low ground preferred (valleys rather than ridges).
                        candidates.Add(new KeyValuePair<float, int>(-roadDist[i] + grid.HeightOf(i) * 2f, i));
                    }
                candidates.Sort((a, b) => a.Key.CompareTo(b.Key));
                int added = 0;
                foreach (int c in Spread(grid, candidates, float.MaxValue, s.longTrailSpacing))
                {
                    if (added >= s.longTrailCount) break;
                    Vector3 p = Grounded(grid.CellCenter(c), field);
                    Route r;
                    string why = TryRoute(grid, field, roadPoints, p, string.Format("Valley ({0:0}, {1:0})", p.x, p.z), PathTier.Secondary,
                                          s.secondaryControlSpacing, ws.pathSampleSpacing, s.longTrailMaxLength, water, s.maxFordDepth, out r);
                    if (why != null) continue;
                    routes.Add(r);
                    added++;
                }
            }
            finally { costBound = 12f; grid.SetCellCost(null); }

            var junctions = new List<Vector3>();
            foreach (Route r in routes)
            {
                network.paths.Add(new WorldPathNetwork.Path { from = r.from, to = r.to, tier = r.tier, organic = true, points = r.points });
                if (r.from == JunctionName) junctions.Add(r.points[0]);
            }
            int splits = 0;
            foreach (Vector3 j in junctions) if (SplitHostAt(network, j)) splits++;
            report.AppendFormat("  new: {0} zone link(s) {1:0} m, {2} long trail(s) {3:0} m; {4} host path(s) split\n",
                                routes.FindAll(r => r.tier == PathTier.Main).Count, Length(routes, PathTier.Main),
                                routes.FindAll(r => r.tier == PathTier.Secondary).Count, Length(routes, PathTier.Secondary), splits);
            report.AppendLine("  terrain: " + Paint(field, routes, ws, s, water, protectedAreas));
            report.AppendLine("  " + CutTrunksOnTrails(network));
            EditorUtility.SetDirty(network);
            report.AppendFormat("  done in {0:0.0} s\n", watch.Elapsed.TotalSeconds);
            return report.ToString();
        }

        /// <summary>
        /// Terrain trees taller than 3 m whose foot (buttresses: TreeScatterer.BaseRadius x width) reaches into an
        /// extended trail: cut (the painter only clears by trunk centre). On game trails only up to 6 m trees
        /// (they wind around the giants).
        /// </summary>
        static string CutTrunksOnTrails(WorldPathNetwork network)
        {
            const float Bucket = 8f;
            var buckets = new Dictionary<long, List<Vector4>>();
            PathDressingSettings s = PathDressingSettings.LoadOrCreate();
            float mainHalf = WorldPopulationDefaults.LoadOrCreate().pathWidthMeters * 0.5f;
            foreach (WorldPathNetwork.Path p in network.paths)
            {
                if (!p.organic) continue;
                float half = s.HalfWidth(p.tier, mainHalf);
                for (int i = 1; i < p.points.Count; i++)
                    for (int k = 0; k < 4; k++)
                    {
                        Vector3 q = Vector3.Lerp(p.points[i - 1], p.points[i], k / 4f);
                        long key = PathSectionSampler.Key(Mathf.FloorToInt(q.x / Bucket), Mathf.FloorToInt(q.z / Bucket));
                        List<Vector4> l;
                        if (!buckets.TryGetValue(key, out l)) buckets[key] = l = new List<Vector4>();
                        l.Add(new Vector4(q.x, q.z, half, (int)p.tier));
                    }
            }
            int cut = 0;
            foreach (Terrain t in Terrain.activeTerrains)
            {
                TerrainData d = t.terrainData;
                Vector3 o = t.transform.position, size = d.size;
                TreePrototype[] protos = d.treePrototypes;
                var foot = new float[protos.Length];
                var height = new float[protos.Length];
                for (int i = 0; i < protos.Length; i++)
                {
                    foot[i] = protos[i].prefab != null ? TreeScatterer.BaseRadius(protos[i].prefab) : 0f;
                    height[i] = PathSectionSampler.PrefabHeight(protos[i].prefab);
                }
                TreeInstance[] trees = d.treeInstances;
                var kept = new List<TreeInstance>(trees.Length);
                foreach (TreeInstance tree in trees)
                {
                    int pi = tree.prototypeIndex;
                    float r = foot[pi] * tree.widthScale, h = height[pi] * tree.heightScale;
                    if (r < 0.5f || h <= 3f) { kept.Add(tree); continue; }
                    float x = o.x + tree.position.x * size.x, z = o.z + tree.position.z * size.z;
                    int bx = Mathf.FloorToInt(x / Bucket), bz = Mathf.FloorToInt(z / Bucket), hit = -1;
                    for (int dz = -2; dz <= 2 && hit < 0; dz++)
                        for (int dx = -2; dx <= 2 && hit < 0; dx++)
                        {
                            List<Vector4> l;
                            if (!buckets.TryGetValue(PathSectionSampler.Key(bx + dx, bz + dz), out l)) continue;
                            foreach (Vector4 q in l)
                            {
                                float ex = q.x - x, ez = q.y - z, need = r + q.z * 0.8f;
                                if (ex * ex + ez * ez < need * need) { hit = (int)q.w; break; }
                            }
                        }
                    if (hit >= 0 && (hit != (int)PathTier.GameTrail || h <= s.gameTrailKeepTreeHeight)) { cut++; continue; }
                    kept.Add(tree);
                }
                if (kept.Count != trees.Length) { d.SetTreeInstances(kept.ToArray(), true); EditorUtility.SetDirty(d); }
            }
            return cut + " trees whose foot reached into an extended trail cut";
        }

        // ------------------------------------------------------------------ routing

        /// <summary>
        /// Cheapest route from position to the nearest trail, smoothed, junction -> position. Null on success,
        /// else why it was rejected. On success the route's cells become road (later routes may join it).
        /// </summary>
        static string TryRoute(PathCostGrid grid, IWorldHeightField field, Dictionary<int, Vector3> roadPoints, Vector3 position,
                               string name, PathTier tier, float controlSpacing, float sampleSpacing, float maxLength,
                               float water, float maxFordDepth, out Route route, TallTrees avoid = null, float half = 0f)
        {
            route = default(Route);
            int start = grid.CellIndex(position);
            if (start < 0) return "off the terrain";
            if (grid.IsRoad(start)) return "already on a trail";
            float cost;
            // Cost bound: a long detour through steep or wet ground is never a trail.
            List<int> cells = grid.RouteToRoad(start, maxLength * costBound, out cost);
            if (cells == null || cells.Count < 2) return "no route";
            Vector3 junction;
            if (!roadPoints.TryGetValue(cells[cells.Count - 1], out junction)) return "no junction point";

            var raw = new List<Vector3>(cells.Count + 1);
            raw.Add(junction);
            for (int i = cells.Count - 2; i >= 1; i--) raw.Add(grid.CellCenter(cells[i]));
            raw.Add(position);
            List<Vector3> smooth = PathSmoother.Smooth(raw, controlSpacing, sampleSpacing, field);
            if (smooth.Count < 3) return "too short";
            smooth[0] = junction;
            if (avoid != null) avoid.BendAround(smooth, half + 0.4f, field);
            float length = 0f;
            for (int i = 1; i < smooth.Count; i++) length += Flat(smooth[i - 1], smooth[i]);
            if (length > maxLength) return string.Format("route {0:0} m > {1:0} m", length, maxLength);

            route = new Route { from = JunctionName, to = name, tier = tier, smooth = smooth, length = length,
                                points = NetworkPoints(smooth, field) };
            route.points[0] = junction;   // exactly the host path's point (split there)
            MarkRoad(grid, route.points, roadPoints, water, maxFordDepth);
            return null;
        }

        /// <summary>
        /// Loops between neighbouring clearings whose way round through the network is much longer than a direct
        /// link (by the link lengths + the gap between their junctions): the network stops being a tree.
        /// </summary>
        static int BuildLoops(PathCostGrid grid, IWorldHeightField field, Dictionary<int, Vector3> roadPoints,
                              List<KeyValuePair<Vector3, Route>> clearings, PathDressingSettings s, WorldPopulationSettings ws,
                              float water, List<Route> routes)
        {
            var candidates = new List<KeyValuePair<float, Vector2Int>>();
            for (int i = 0; i < clearings.Count; i++)
                for (int j = i + 1; j < clearings.Count; j++)
                {
                    float direct = Flat(clearings[i].Key, clearings[j].Key);
                    if (direct > s.secondaryLoopMaxLength * 0.8f) continue;
                    Route a = clearings[i].Value, b = clearings[j].Value;
                    // A clearing's link already starting at the other clearing is that loop.
                    if (Flat(a.smooth[0], clearings[j].Key) < NodeMergeRadius || Flat(b.smooth[0], clearings[i].Key) < NodeMergeRadius) continue;
                    float round = a.length + b.length + Flat(a.smooth[0], b.smooth[0]);
                    float ratio = round / Mathf.Max(1f, direct);
                    if (ratio >= s.secondaryLoopRatio) candidates.Add(new KeyValuePair<float, Vector2Int>(ratio, new Vector2Int(i, j)));
                }
            candidates.Sort((x, y) => y.Key.CompareTo(x.Key));

            // Loops do not seek the trails (they would run along the clearings' own links).
            float reuse = grid.RoadReuse;
            grid.RoadReuse = 1f;
            var used = new int[clearings.Count];
            int loops = 0;
            foreach (var c in candidates)
            {
                if (loops >= s.secondaryMaxLoops) break;
                int i = c.Value.x, j = c.Value.y;
                if (used[i] >= 1 || used[j] >= 1) continue;
                Vector3 a = clearings[i].Key, b = clearings[j].Key;
                int ca = grid.CellIndex(a), cb = grid.CellIndex(b);
                if (ca < 0 || cb < 0) continue;
                float cost;
                List<int> cells = grid.AStar(ca, cb, out cost);
                if (cells == null || cells.Count < 3) continue;
                var raw = new List<Vector3> { a };
                for (int k = 1; k < cells.Count - 1; k++) raw.Add(grid.CellCenter(cells[k]));
                raw.Add(b);
                List<Vector3> smooth = PathSmoother.Smooth(raw, s.secondaryControlSpacing, ws.pathSampleSpacing, field);
                float length = 0f;
                for (int k = 1; k < smooth.Count; k++) length += Flat(smooth[k - 1], smooth[k]);
                if (length > s.secondaryLoopMaxLength || length > Flat(a, b) * 1.8f) continue;
                var loop = new Route { from = string.Format("Clearing ({0:0}, {1:0})", a.x, a.z), to = string.Format("Clearing ({0:0}, {1:0})", b.x, b.z),
                                       tier = PathTier.Secondary, smooth = smooth, length = length, points = NetworkPoints(smooth, field) };
                // Ends exactly on the clearings' link ends: WorldRouteGraph joins them.
                loop.points[0] = a;
                loop.points[loop.points.Count - 1] = b;
                routes.Add(loop);
                MarkRoad(grid, loop.points, roadPoints, water, s.maxFordDepth);
                used[i]++; used[j]++;
                loops++;
            }
            grid.RoadReuse = reuse;
            return loops;
        }

        static void MarkRoad(PathCostGrid grid, List<Vector3> points, Dictionary<int, Vector3> roadPoints, float water, float maxFordDepth)
        {
            var cells = new List<int>();
            foreach (Vector3 p in points)
            {
                int c = grid.CellIndex(p);
                if (c < 0) continue;
                // A deep-water stretch of an old trail is not a crossing for the new ones.
                if (grid.IsWater(c) && water - grid.HeightOf(c) > maxFordDepth) continue;
                cells.Add(c);
                // Junction snap: the network point closest to the cell centre.
                Vector3 centre = grid.CellCenter(c), old;
                if (!roadPoints.TryGetValue(c, out old) || Flat(p, centre) < Flat(old, centre)) roadPoints[c] = p;
                // Trails cross villages / props: their own cells stay passable.
                if (grid.IsBlocked(c)) grid.Unblock(centre, grid.Cell * 0.25f);
            }
            grid.MarkRoad(cells);
        }

        // ------------------------------------------------------------------ destinations

        /// <summary>
        /// Clearing cells: dry, gentle, few terrain trees around, away from the zones and between
        /// clearingMinFromTrail and the secondary max length from the trails; spread (clearingSpacing), the
        /// sparsest first, then sorted nearest-to-the-network first.
        /// </summary>
        static List<int> FindClearings(PathCostGrid grid, PathDressingSettings s, float water, List<QuestZone> zones,
                                       float[] roadDist, System.Random rnd)
        {
            int[] trees = TreeCounts(grid);
            float maxGrade = Mathf.Tan(s.clearingMaxSlope * Mathf.Deg2Rad);
            var candidates = new List<KeyValuePair<float, int>>();
            var counts = new List<int>();
            for (int z = 1; z < grid.Height - 1; z++)
                for (int x = 1; x < grid.Width - 1; x++)
                {
                    int i = z * grid.Width + x;
                    if (grid.IsBlocked(i) || grid.IsWater(i) || grid.HeightOf(i) < water + 1f) continue;
                    if (roadDist[i] < s.clearingMinFromTrail || roadDist[i] > s.secondaryMaxLength * 0.7f) continue;
                    if (Grade(grid, x, z) > maxGrade || NearZone(grid.CellCenter(i), zones, ZoneExclusion)) continue;
                    int n = 0;
                    for (int dz = -1; dz <= 1; dz++) for (int dx = -1; dx <= 1; dx++) n += trees[i + dz * grid.Width + dx];
                    counts.Add(n);
                    candidates.Add(new KeyValuePair<float, int>(n + (float)rnd.NextDouble(), i));
                }
            if (candidates.Count == 0) return new List<int>();
            // In a dense jungle a "clearing" is the sparsest 15 % of the walkable ground, at least.
            counts.Sort();
            int threshold = Mathf.Max(s.clearingMaxTrees, counts[Mathf.Min(counts.Count - 1, counts.Count * 15 / 100)]);
            candidates.Sort((a, b) => a.Key.CompareTo(b.Key));
            List<int> picked = Spread(grid, candidates, threshold + 1f, s.clearingSpacing);
            picked.Sort((a, b) => roadDist[a].CompareTo(roadDist[b]));
            return picked;
        }

        /// <summary>Dry, gentle cells next to water (drinking places), spread (gameTrailSpacing), random order.</summary>
        static List<int> FindDrinkingPlaces(PathCostGrid grid, PathDressingSettings s, float water, List<QuestZone> zones,
                                            float[] roadDist, System.Random rnd)
        {
            float maxGrade = Mathf.Tan(15f * Mathf.Deg2Rad);
            var candidates = new List<KeyValuePair<float, int>>();
            for (int z = 1; z < grid.Height - 1; z++)
                for (int x = 1; x < grid.Width - 1; x++)
                {
                    int i = z * grid.Width + x;
                    float h = grid.HeightOf(i);
                    if (grid.IsBlocked(i) || grid.IsWater(i) || h < water + DryMargin || h > water + 2.5f) continue;
                    if (roadDist[i] < 25f || roadDist[i] > s.gameTrailMaxLength * 0.7f) continue;
                    bool shore = false;
                    for (int dz = -1; dz <= 1 && !shore; dz++)
                        for (int dx = -1; dx <= 1; dx++)
                            if (grid.IsWater(i + dz * grid.Width + dx)) { shore = true; break; }
                    if (!shore || Grade(grid, x, z) > maxGrade || NearZone(grid.CellCenter(i), zones, ZoneExclusion)) continue;
                    candidates.Add(new KeyValuePair<float, int>((float)rnd.NextDouble(), i));
                }
            candidates.Sort((a, b) => a.Key.CompareTo(b.Key));
            return Spread(grid, candidates, float.MaxValue, s.gameTrailSpacing);
        }

        /// <summary>Greedy Poisson-disc pick in the candidates' order (key below maxKey), at least spacing apart.</summary>
        static List<int> Spread(PathCostGrid grid, List<KeyValuePair<float, int>> candidates, float maxKey, float spacing)
        {
            var picked = new List<int>();
            var pos = new List<Vector3>();
            float s2 = spacing * spacing;
            foreach (var c in candidates)
            {
                if (c.Key > maxKey) break;
                Vector3 p = grid.CellCenter(c.Value);
                bool free = true;
                foreach (Vector3 q in pos)
                {
                    float dx = p.x - q.x, dz = p.z - q.z;
                    if (dx * dx + dz * dz < s2) { free = false; break; }
                }
                if (!free) continue;
                picked.Add(c.Value);
                pos.Add(p);
            }
            return picked;
        }

        static bool NearestDry(PathCostGrid grid, Vector3 p, float radius, float water, out Vector3 bank)
        {
            bank = p;
            float best = radius * radius;
            int span = Mathf.CeilToInt(radius / grid.Cell), c0 = grid.CellIndex(p);
            if (c0 < 0) return false;
            int cx = c0 % grid.Width, cz = c0 / grid.Width;
            bool found = false;
            for (int dz = -span; dz <= span; dz++)
                for (int dx = -span; dx <= span; dx++)
                {
                    int x = cx + dx, z = cz + dz;
                    if (x < 1 || z < 1 || x >= grid.Width - 1 || z >= grid.Height - 1) continue;
                    int i = z * grid.Width + x;
                    if (grid.IsBlocked(i) || grid.IsWater(i) || grid.HeightOf(i) < water + 0.6f) continue;
                    if (Grade(grid, x, z) > 0.5f) continue;
                    Vector3 c = grid.CellCenter(i);
                    float d = (c.x - p.x) * (c.x - p.x) + (c.z - p.z) * (c.z - p.z);
                    if (d < best) { best = d; bank = c; found = true; }
                }
            return found;
        }

        static float Grade(PathCostGrid grid, int x, int z)
        {
            int i = z * grid.Width + x;
            float h = grid.HeightOf(i), g = 0f;
            g = Mathf.Max(g, Mathf.Abs(grid.HeightOf(i + 1) - h));
            g = Mathf.Max(g, Mathf.Abs(grid.HeightOf(i - 1) - h));
            g = Mathf.Max(g, Mathf.Abs(grid.HeightOf(i + grid.Width) - h));
            g = Mathf.Max(g, Mathf.Abs(grid.HeightOf(i - grid.Width) - h));
            return g / grid.Cell;
        }

        static int[] TreeCounts(PathCostGrid grid)
        {
            var counts = new int[grid.CellCount];
            foreach (Terrain t in Terrain.activeTerrains)
            {
                TerrainData d = t.terrainData;
                Vector3 o = t.transform.position, size = d.size;
                foreach (TreeInstance tree in d.treeInstances)
                {
                    int c = grid.CellIndex(new Vector3(o.x + tree.position.x * size.x, 0f, o.z + tree.position.z * size.z));
                    if (c >= 0) counts[c]++;
                }
            }
            return counts;
        }

        /// <summary>Metres from every cell to the nearest road cell (8-neighbour chamfer).</summary>
        static float[] RoadDistance(PathCostGrid grid)
        {
            int w = grid.Width, h = grid.Height;
            var d = new float[w * h];
            for (int i = 0; i < d.Length; i++) d[i] = grid.IsRoad(i) ? 0f : float.MaxValue;
            float a = grid.Cell, b = grid.Cell * 1.41421356f;
            for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++)
                {
                    int i = z * w + x;
                    if (x > 0) d[i] = Mathf.Min(d[i], d[i - 1] + a);
                    if (z > 0) d[i] = Mathf.Min(d[i], d[i - w] + a);
                    if (x > 0 && z > 0) d[i] = Mathf.Min(d[i], d[i - w - 1] + b);
                    if (x < w - 1 && z > 0) d[i] = Mathf.Min(d[i], d[i - w + 1] + b);
                }
            for (int z = h - 1; z >= 0; z--)
                for (int x = w - 1; x >= 0; x--)
                {
                    int i = z * w + x;
                    if (x < w - 1) d[i] = Mathf.Min(d[i], d[i + 1] + a);
                    if (z < h - 1) d[i] = Mathf.Min(d[i], d[i + w] + a);
                    if (x < w - 1 && z < h - 1) d[i] = Mathf.Min(d[i], d[i + w + 1] + b);
                    if (x > 0 && z < h - 1) d[i] = Mathf.Min(d[i], d[i + w - 1] + b);
                }
            return d;
        }

        static bool NearZone(Vector3 p, List<QuestZone> zones, float radius)
        {
            foreach (QuestZone z in zones)
                if (z != null && Flat(z.transform.position, p) < radius) return true;
            return false;
        }

        // ------------------------------------------------------------------ network edits

        /// <summary>
        /// Main trails whose ends lie under water (their zone was moved since Populate World, e.g. the market
        /// trails ending in the lake) are cut back to their last dry point; a trail entirely under water is removed.
        /// Fords in the middle of a trail are kept.
        /// </summary>
        static string TrimDrownedEnds(WorldPathNetwork network, float water)
        {
            int trimmed = 0, dropped = 0;
            float metres = 0f;
            for (int p = network.paths.Count - 1; p >= 0; p--)
            {
                WorldPathNetwork.Path path = network.paths[p];
                if (path.organic || path.points == null || path.points.Count < 2) continue;
                List<Vector3> pts = path.points;
                int a = 0, b = pts.Count - 1;
                while (a < pts.Count && pts[a].y < water + DryMargin) a++;
                while (b >= 0 && pts[b].y < water + DryMargin) b--;
                if (a == 0 && b == pts.Count - 1) continue;
                for (int i = 1; i < pts.Count; i++)
                    if (i <= a || i > b) metres += Flat(pts[i - 1], pts[i]);
                if (b - a < 2) { network.paths.RemoveAt(p); dropped++; continue; }
                if (a > 0) path.from = "Shore (was " + path.from + ")";
                if (b < pts.Count - 1) path.to = "Shore (was " + path.to + ")";
                path.points = pts.GetRange(a, b - a + 1);
                trimmed++;
            }
            return string.Format("{0} trail(s) cut back to the shore, {1} removed (entirely under water), {2:0} m dropped", trimmed, dropped, metres);
        }

        /// <summary>
        /// Splits the path having junction as an interior point in two (same tier / flag), so the crossroads is a
        /// path end for WorldRouteGraph. Not done when an end of that path is already within NodeMergeRadius (the
        /// graph merges them), nor on Add Trail Branches paths (re-generated by name).
        /// </summary>
        static bool SplitHostAt(WorldPathNetwork network, Vector3 junction)
        {
            for (int p = 0; p < network.paths.Count; p++)
            {
                WorldPathNetwork.Path host = network.paths[p];
                if (host.from == PathBranchBuilder.JunctionName) continue;
                List<Vector3> pts = host.points;
                for (int k = 1; k < pts.Count - 1; k++)
                {
                    if ((pts[k] - junction).sqrMagnitude > 1e-4f) continue;
                    if (Flat(pts[0], junction) < NodeMergeRadius || Flat(pts[pts.Count - 1], junction) < NodeMergeRadius) return false;
                    var tail = new WorldPathNetwork.Path { from = JunctionName, to = host.to, tier = host.tier, organic = host.organic };
                    tail.points = pts.GetRange(k, pts.Count - k);
                    host.points = pts.GetRange(0, k + 1);
                    host.to = JunctionName;
                    network.paths.Insert(p + 1, tail);
                    return true;
                }
            }
            return false;
        }

        // ------------------------------------------------------------------ terrain

        /// <summary>Paints / levels / clears each tier with its own width, opacity and levelling (no terrain Undo).</summary>
        static string Paint(SceneTerrainHeightField field, List<Route> routes, WorldPopulationSettings ws, PathDressingSettings s,
                            float water, ProtectedAreaMap protectedAreas)
        {
            var report = new StringBuilder();
            foreach (PathTier tier in new[] { PathTier.Main, PathTier.Secondary, PathTier.GameTrail })
            {
                var plans = new List<PathPlan>();
                foreach (Route r in routes)
                    if (r.tier == tier) plans.Add(new PathPlan { From = r.from, To = r.to, Points = r.smooth, Length = r.length });
                if (plans.Count == 0) continue;
                WorldPopulationSettings t = Object.Instantiate(ws);
                try
                {
                    if (tier == PathTier.Secondary)
                    {
                        t.pathWidthMeters = s.secondaryWidth;
                        t.pathOpacity = s.secondaryPaintOpacity;
                        t.pathFlattenStrength = s.secondaryFlatten;
                        t.pathMaxHeightChange = ws.pathMaxHeightChange * 0.6f;
                        t.pathClearMargin = Mathf.Min(ws.pathClearMargin, 1f);
                    }
                    else if (tier == PathTier.GameTrail)
                    {
                        t.pathWidthMeters = s.gameTrailWidth;
                        t.pathOpacity = s.gameTrailPaintOpacity;
                        t.pathFlattenStrength = 0f;
                        t.pathClearMargin = Mathf.Min(ws.pathClearMargin, 0.5f);
                    }
                    float keep = tier == PathTier.GameTrail ? s.gameTrailKeepTreeHeight : float.PositiveInfinity;
                    report.Append(tier).Append(": ")
                          .Append(PathTerrainPainter.Apply(field.Terrains, plans, t, water, protectedAreas, false, keep)).Append("; ");
                }
                finally { Object.DestroyImmediate(t); }
            }
            return report.ToString();
        }

        // ------------------------------------------------------------------ big trunks (game trails)

        /// <summary>Terrain trees taller than a height (x, z, foot radius), bucketed.</summary>
        class TallTrees
        {
            const float Bucket = 8f;
            readonly Dictionary<long, List<Vector3>> buckets = new Dictionary<long, List<Vector3>>();
            float maxFoot;
            public int Count { get; private set; }

            public TallTrees(float minHeight)
            {
                foreach (Terrain t in Terrain.activeTerrains)
                {
                    TerrainData d = t.terrainData;
                    Vector3 o = t.transform.position, size = d.size;
                    TreePrototype[] protos = d.treePrototypes;
                    var height = new float[protos.Length];
                    var foot = new float[protos.Length];
                    for (int i = 0; i < protos.Length; i++)
                    {
                        height[i] = PathSectionSampler.PrefabHeight(protos[i].prefab);
                        foot[i] = protos[i].prefab != null ? TreeScatterer.BaseRadius(protos[i].prefab) : 0f;
                    }
                    foreach (TreeInstance tree in d.treeInstances)
                    {
                        int pi = tree.prototypeIndex;
                        if (pi < 0 || pi >= height.Length || height[pi] * tree.heightScale <= minHeight) continue;
                        float x = o.x + tree.position.x * size.x, z = o.z + tree.position.z * size.z;
                        float r = Mathf.Max(0.3f, foot[pi] * tree.widthScale);
                        maxFoot = Mathf.Max(maxFoot, r);
                        long key = PathSectionSampler.Key(Mathf.FloorToInt(x / Bucket), Mathf.FloorToInt(z / Bucket));
                        List<Vector3> list;
                        if (!buckets.TryGetValue(key, out list)) buckets[key] = list = new List<Vector3>();
                        list.Add(new Vector3(x, z, r));
                        Count++;
                    }
                }
            }

            /// <summary>Cost multiplier per grid cell: 1 + 0.5 per big trunk in the cell (capped at 4).</summary>
            public float[] CellCost(PathCostGrid grid)
            {
                var cost = new float[grid.CellCount];
                for (int i = 0; i < cost.Length; i++) cost[i] = 1f;
                foreach (var list in buckets.Values)
                    foreach (Vector3 t in list)
                    {
                        int c = grid.CellIndex(new Vector3(t.x, 0f, t.y));
                        if (c >= 0) cost[c] = Mathf.Min(4f, cost[c] + 0.5f);
                    }
                return cost;
            }

            /// <summary>Pushes the trail points (not the junction) out of every big trunk's foot + clearance.</summary>
            public void BendAround(List<Vector3> pts, float clearance, IWorldHeightField field)
            {
                for (int pass = 0; pass < 3; pass++)
                    for (int i = 1; i < pts.Count; i++)
                    {
                        Vector3 p = pts[i];
                        int span = Mathf.CeilToInt((maxFoot + clearance) / Bucket);
                        int bx = Mathf.FloorToInt(p.x / Bucket), bz = Mathf.FloorToInt(p.z / Bucket);
                        bool moved = false;
                        for (int dz = -span; dz <= span; dz++)
                            for (int dx = -span; dx <= span; dx++)
                            {
                                List<Vector3> list;
                                if (!buckets.TryGetValue(PathSectionSampler.Key(bx + dx, bz + dz), out list)) continue;
                                foreach (Vector3 t in list)
                                {
                                    float ex = p.x - t.x, ez = p.z - t.y, need = t.z + clearance;
                                    float d2 = ex * ex + ez * ez;
                                    if (d2 >= need * need) continue;
                                    float d = Mathf.Sqrt(d2);
                                    if (d < 1e-3f) { ex = 1f; ez = 0f; d = 1f; }
                                    p.x = t.x + ex / d * need;
                                    p.z = t.y + ez / d * need;
                                    moved = true;
                                }
                            }
                        if (moved) pts[i] = new Vector3(p.x, field.Height(p.x, p.z), p.z);
                    }
            }
        }

        // ------------------------------------------------------------------ helpers

        static IEnumerable<Bounds> Obstacles()
        {
            foreach (Collider c in Object.FindObjectsByType<Collider>(FindObjectsSortMode.None))
            {
                if (!c.enabled || c.isTrigger || c is TerrainCollider || c is CharacterController) continue;
                if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic) continue;
                if (c.GetComponentInParent<CreatureBrain>() != null || c.GetComponentInParent<NPC>() != null) continue;
                if (c.transform.root.name == PathDressingPlacer.RootName) continue;   // the trails' own edge rocks
                Bounds b = c.bounds;
                if (b.size.x > MaxObstacleFootprint || b.size.z > MaxObstacleFootprint) continue;
                yield return b;
            }
        }

        static float DistanceToNetwork(WorldPathNetwork network, Vector3 p)
        {
            float best = float.MaxValue;
            foreach (WorldPathNetwork.Path path in network.paths)
                foreach (Vector3 q in path.points) best = Mathf.Min(best, Flat(p, q));
            return best;
        }

        static float Length(List<Route> routes, PathTier tier)
        {
            float l = 0f;
            foreach (Route r in routes) if (r.tier == tier) l += r.length;
            return l;
        }

        static float Flat(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>Every other smoothed sample (4 m), grounded, the last one included.</summary>
        static List<Vector3> NetworkPoints(List<Vector3> smooth, IWorldHeightField field)
        {
            var pts = new List<Vector3>(smooth.Count / 2 + 2);
            for (int i = 0; i < smooth.Count; i += 2) pts.Add(Grounded(smooth[i], field));
            if ((smooth.Count - 1) % 2 != 0) pts.Add(Grounded(smooth[smooth.Count - 1], field));
            return pts;
        }

        static Vector3 Grounded(Vector3 p, IWorldHeightField field) => new Vector3(p.x, field.Height(p.x, p.z), p.z);
    }
}
