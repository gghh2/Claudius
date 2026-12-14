using System.Collections.Generic;
using UnityEditor;
using Claudius.EditorTools.Vegetation;
using UnityEngine;

namespace Claudius.EditorTools.Paths
{
    /// <summary>
    /// Smooths and levels the terrain under the dressed trails (forest / meadow sections) before the stones are
    /// laid: the walkable band is brought to a profile smoothed along the trail and levelled across it, then
    /// blended into the slope over a shoulder. Every change is capped (groundMaxChange), so it removes the bumps,
    /// cross-slopes and sharp ledges left under the trails without cutting trenches or raising embankments.
    /// Village and ford sections are left alone (village ground is shaped by Populate World, river beds by the
    /// water tools), with a ramp along the trail where the shaping starts or stops.
    /// Computed from world positions only, so tile borders match. Re-running converges (no accumulation beyond
    /// the cap). No Undo: terrain-wide Undo records are too heavy for the editor.
    /// </summary>
    public static class PathGroundShaper
    {
        const float CoreMargin = 0.3f;   // fully levelled up to half-width + this
        const float BucketSize = 8f;
        const float DryMargin = 0.45f;  // trail ground kept this far above the water (fords start at +0.25)

        /// <summary>Terrain trees moved with the ground by the last Apply (0 = none needed).</summary>
        public static int TreesReseated { get; private set; }

        struct Node
        {
            public Vector2 xz;
            public float ground, target, weight;
            public float half, maxChange;   // per tier: half-width, cap of the move
        }

        public static string Apply(PathSectionSampler sampler, PathDressingSettings s, float half)
        {
            if (!s.shapeGround) return "ground shaping off";
            var bases = new Dictionary<TerrainData, GroundBase>();
            foreach (Terrain t in Terrain.activeTerrains) bases[t.terrainData] = GroundBase.LoadOrCreate(t);
            List<Node> nodes = BuildNodes(sampler, s, half, bases);
            if (nodes.Count == 0) return "no trail section to shape";

            float maxHalf = 0f;
            foreach (Node n in nodes) maxHalf = Mathf.Max(maxHalf, n.half);
            float reach = maxHalf + s.groundShoulder;
            int tiles = 0, texels = 0;
            float maxDelta = 0f;
            TreesReseated = 0;
            var buckets = new Dictionary<long, List<Vector2>>();
            foreach (Node n in nodes)
            {
                long key = Key(Mathf.FloorToInt(n.xz.x / BucketSize), Mathf.FloorToInt(n.xz.y / BucketSize));
                List<Vector2> list;
                if (!buckets.TryGetValue(key, out list)) buckets[key] = list = new List<Vector2>();
                list.Add(n.xz);
            }
            foreach (Terrain t in Terrain.activeTerrains)
            {
                TerrainData data = t.terrainData;
                Vector3 origin = t.transform.position, size = data.size;
                int res = data.heightmapResolution;
                float cx = size.x / (res - 1), cz = size.z / (res - 1);

                // Nearest trail node of every heightmap sample within reach.
                var nearest = new Dictionary<int, KeyValuePair<float, int>>();
                int minX = res, minZ = res, maxX = -1, maxZ = -1;
                for (int k = 0; k < nodes.Count; k++)
                {
                    Vector2 p = nodes[k].xz;
                    if (p.x < origin.x - reach || p.x > origin.x + size.x + reach
                        || p.y < origin.z - reach || p.y > origin.z + size.z + reach) continue;
                    int x0 = Mathf.Max(0, Mathf.FloorToInt((p.x - reach - origin.x) / cx));
                    int x1 = Mathf.Min(res - 1, Mathf.CeilToInt((p.x + reach - origin.x) / cx));
                    int z0 = Mathf.Max(0, Mathf.FloorToInt((p.y - reach - origin.z) / cz));
                    int z1 = Mathf.Min(res - 1, Mathf.CeilToInt((p.y + reach - origin.z) / cz));
                    for (int z = z0; z <= z1; z++)
                        for (int x = x0; x <= x1; x++)
                        {
                            float dx = origin.x + x * cx - p.x, dz = origin.z + z * cz - p.y;
                            float d = Mathf.Sqrt(dx * dx + dz * dz);
                            if (d >= reach) continue;
                            int i = z * res + x;
                            KeyValuePair<float, int> old;
                            if (nearest.TryGetValue(i, out old) && old.Key <= d) continue;
                            nearest[i] = new KeyValuePair<float, int>(d, k);
                            if (x < minX) minX = x; if (x > maxX) maxX = x;
                            if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
                        }
                }
                GroundBase gbase = bases[data];
                // Texels shaped by an earlier run but out of reach now (trail removed / moved): back to the base.
                foreach (int i in gbase.ShapedTexels())
                    if (!nearest.ContainsKey(i))
                    {
                        int x = i % res, z = i / res;
                        nearest[i] = new KeyValuePair<float, int>(float.MaxValue, -1);
                        if (x < minX) minX = x; if (x > maxX) maxX = x;
                        if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
                    }
                if (nearest.Count == 0) continue;

                int w0 = maxX - minX + 1, h0 = maxZ - minZ + 1;
                float[,] heights = data.GetHeights(minX, minZ, w0, h0);
                int changed = 0;
                var changedXZ = new List<Vector2>();
                foreach (var kv in nearest)
                {
                    int x = kv.Key % res - minX, z = kv.Key / res - minZ;
                    float current = origin.y + heights[z, x] * size.y;
                    // Always computed from the unshaped base: re-running gives the same result (idempotent).
                    float h = origin.y + gbase.Normalized(kv.Key) * size.y;
                    float delta = 0f;
                    if (kv.Value.Value >= 0)
                    {
                    Node n = nodes[kv.Value.Value];
                    float w = n.weight <= 0f ? 0f : Fade(kv.Value.Key, n.half + CoreMargin, n.half + s.groundShoulder) * n.weight;
                    if (w > 0f)
                    {
                    float core = n.half + CoreMargin;
                    if (kv.Value.Key <= core) delta = Displacement(n, h, 0f, s) * n.weight;
                    else
                    {
                        // Shoulder: only a bank steeper than groundBankSlope (from the trail edge) is eased.
                        float allowance = (kv.Value.Key - core) * Mathf.Tan(s.groundBankSlope * Mathf.Deg2Rad);
                        delta = Displacement(n, h, allowance, s) * w;
                    }
                    }
                    }
                    if (Mathf.Abs(delta) < 0.002f) delta = 0f;
                    gbase.SetApplied(kv.Key, delta);
                    float target = h + delta;
                    // Already there at the terrain's 16-bit precision (size.y / 32766, ~1.8 cm here): nothing written.
                    float targetNorm = Mathf.Clamp01((target - origin.y) / size.y);
                    if (Mathf.Abs(targetNorm - heights[z, x]) * 32766f < 1.01f) continue;
                    heights[z, x] = targetNorm;
                    maxDelta = Mathf.Max(maxDelta, Mathf.Abs(target - current));
                    changedXZ.Add(new Vector2(origin.x + (kv.Key % res) * cx, origin.z + (kv.Key / res) * cz));
                    changed++;
                }
                gbase.Save();
                if (changed == 0) continue;
                // Terrain trees whose ground really moved this run: ring heights before the change.
                var changedBuckets = new Dictionary<long, List<Vector2>>();
                foreach (Vector2 c in changedXZ)
                {
                    long key = Key(Mathf.FloorToInt(c.x / BucketSize), Mathf.FloorToInt(c.y / BucketSize));
                    List<Vector2> list;
                    if (!changedBuckets.TryGetValue(key, out list)) changedBuckets[key] = list = new List<Vector2>();
                    list.Add(c);
                }
                TreeInstance[] trees = data.treeInstances;
                TreePrototype[] protos = data.treePrototypes;
                var moved = new List<int>();
                var before = new List<float[]>();
                for (int i = 0; i < trees.Length; i++)
                {
                    float wx = origin.x + trees[i].position.x * size.x, wz = origin.z + trees[i].position.z * size.z;
                    if (!Near(changedBuckets, wx, wz, BaseRadiusOf(protos, trees[i]) + 2.5f)) continue;
                    moved.Add(i);
                    before.Add(Ring(t, wx, wz, BaseRadiusOf(protos, trees[i])));
                }
                data.SetHeights(minX, minZ, heights);
                // Each tree follows the ground: lowered by the largest drop under its base (never left floating),
                // raised by the smallest rise (never buried deeper than it was).
                int reseated = 0;
                for (int m = 0; m < moved.Count; m++)
                {
                    int i = moved[m];
                    float wx = origin.x + trees[i].position.x * size.x, wz = origin.z + trees[i].position.z * size.z;
                    float[] after = Ring(t, wx, wz, BaseRadiusOf(protos, trees[i]));
                    float shift = float.MaxValue;
                    for (int k = 0; k < after.Length; k++) shift = Mathf.Min(shift, after[k] - before[m][k]);
                    if (Mathf.Abs(shift) < 0.01f) continue;
                    TreeInstance ti = trees[i];
                    ti.position.y += shift / size.y;
                    trees[i] = ti;
                    reseated++;
                }
                if (reseated > 0) data.SetTreeInstances(trees, false);
                TreesReseated += reseated;
                EditorUtility.SetDirty(data);
                texels += changed;
                tiles++;
            }
            return string.Format("trail ground shaped on {0} tile(s), {1} height samples changed this run (max {2:0.00} m; shaping is computed from the stored unshaped ground, a re-run changes nothing), {3} terrain trees moved with the ground",
                                 tiles, texels, maxDelta, TreesReseated);
        }

        /// <summary>
        /// Move (m) bringing ground h to the node's target: dead zone of groundTolerance (re-running Dress Paths
        /// only moves real bumps / ledges, it does not keep eroding the trail), capped to groundMaxChange.
        /// </summary>
        static float Displacement(Node n, float h, float allowance, PathDressingSettings s)
        {
            float off = n.target - h;
            off = Mathf.Sign(off) * Mathf.Max(0f, Mathf.Abs(off) - s.groundTolerance - allowance);
            return Mathf.Clamp(off, -n.maxChange, n.maxChange);
        }

        static float BaseRadiusOf(TreePrototype[] protos, TreeInstance tree)
        {
            int pi = tree.prototypeIndex;
            if (pi < 0 || pi >= protos.Length || protos[pi].prefab == null) return 0f;
            return TreeScatterer.BaseRadius(protos[pi].prefab) * tree.widthScale;
        }

        /// <summary>Ground heights at the centre and 8 points of the base ring (centre only for thin trunks).</summary>
        static float[] Ring(Terrain t, float x, float z, float r)
        {
            int count = r > 0.25f ? 9 : 1;
            var h = new float[count];
            for (int k = 0; k < count; k++)
            {
                float a = (k - 1) * Mathf.PI * 0.25f;
                float px = k == 0 ? x : x + Mathf.Cos(a) * r, pz = k == 0 ? z : z + Mathf.Sin(a) * r;
                h[k] = t.SampleHeight(new Vector3(px, 0f, pz));
            }
            return h;
        }

        static bool Near(Dictionary<long, List<Vector2>> buckets, float x, float z, float radius)
        {
            int span = Mathf.CeilToInt(radius / BucketSize);
            int bx = Mathf.FloorToInt(x / BucketSize), bz = Mathf.FloorToInt(z / BucketSize);
            float r2 = radius * radius;
            for (int dz = -span; dz <= span; dz++)
                for (int dx = -span; dx <= span; dx++)
                {
                    List<Vector2> list;
                    if (!buckets.TryGetValue(Key(bx + dx, bz + dz), out list)) continue;
                    foreach (Vector2 p in list)
                    {
                        float ex = p.x - x, ez = p.y - z;
                        if (ex * ex + ez * ez < r2) return true;
                    }
                }
            return false;
        }

        static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;

        /// <summary>
        /// Trail nodes with their target height: ground smoothed along the trail (groundSmoothWindow on each
        /// side), capped to groundMaxChange from the ground; weight ramps to 0 over a few metres towards the
        /// village / ford sections and the water.
        /// </summary>
        static List<Node> BuildNodes(PathSectionSampler sampler, PathDressingSettings s, float mainHalf,
                                     Dictionary<TerrainData, GroundBase> bases)
        {
            var nodes = new List<Node>();
            int window = Mathf.Max(1, Mathf.RoundToInt(s.groundSmoothWindow / PathSectionSampler.Step));
            int ramp = Mathf.Max(1, Mathf.RoundToInt(s.groundRampLength / PathSectionSampler.Step));
            foreach (List<PathSample> path in sampler.Paths)
            {
                int n = path.Count;
                // Game trails keep the raw ground (trampled, not built); secondary paths are shaped more gently.
                PathTier tier = n > 0 ? path[0].tier : PathTier.Main;
                if (tier == PathTier.GameTrail) continue;
                float half = tier == PathTier.Main ? mainHalf : path[0].half;
                float maxChange = s.groundMaxChange * (tier == PathTier.Secondary ? s.secondaryShapeFactor : 1f);
                var ground = new float[n];
                var eligible = new float[n];
                for (int i = 0; i < n; i++)
                {
                    PathSample p = path[i];
                    // Unshaped ground (base heightmap): the targets do not drift from one run to the next.
                    Terrain tile = TerrainQuery.At(p.position.x, p.position.z);
                    GroundBase gb;
                    float slope;
                    if (tile != null && bases.TryGetValue(tile.terrainData, out gb))
                    {
                        ground[i] = gb.WorldHeight(p.position.x, p.position.z);
                        slope = gb.SlopeDegrees(p.position.x, p.position.z);
                    }
                    else
                    {
                        ground[i] = p.position.y;
                        slope = Vector3.Angle(TerrainQuery.Normal(p.position.x, p.position.z), Vector3.up);
                    }
                    // Everything from the base ground (not the sampler's sections / normals, read on the shaped
                    // terrain): the same nodes and weights at every run. Ford = base ground near the water.
                    bool ok = !float.IsNaN(ground[i]) && p.section != PathSection.Village
                              && ground[i] > sampler.WaterLevel + 0.3f    // dry (real river beds are left alone)
                              // Cliff edges (waterfall viewpoints...): no shelf can be cut there within the cap.
                              && slope <= s.groundMaxSlope;
                    eligible[i] = ok ? 1f : 0f;
                }
                for (int i = 0; i < n; i++)
                {
                    if (float.IsNaN(ground[i])) continue;
                    float sum = 0f, wsum = 0f, elig = 1f;
                    for (int k = Mathf.Max(0, i - window); k <= Mathf.Min(n - 1, i + window); k++)
                    {
                        if (float.IsNaN(ground[k])) continue;
                        // Triangular kernel: smooth profile, no flat spots.
                        float kw = 1f - Mathf.Abs(k - i) / (window + 1f);
                        sum += ground[k] * kw; wsum += kw;
                    }
                    // Weight = distance (along the trail) to the nearest non-shaped sample, as a ramp.
                    for (int k = Mathf.Max(0, i - ramp); k <= Mathf.Min(n - 1, i + ramp); k++)
                        if (eligible[k] <= 0f) elig = Mathf.Min(elig, Mathf.Abs(k - i) / (float)ramp);
                    float target = wsum > 0f ? sum / wsum : ground[i];
                    target = Mathf.Clamp(target, ground[i] - maxChange, ground[i] + maxChange);
                    // Never cut a trail down towards the water (it would turn into a ford): near a river the
                    // profile is kept at least DryMargin above the water, raised back if it was lowered.
                    target = Mathf.Max(target, sampler.WaterLevel + DryMargin);
                    nodes.Add(new Node
                    {
                        xz = new Vector2(path[i].position.x, path[i].position.z),
                        ground = ground[i],
                        target = target,
                        weight = elig * elig * (3f - 2f * elig),
                        half = half,
                        maxChange = maxChange
                    });
                }
            }
            return nodes;
        }

        /// <summary>1 up to from, smooth fall to 0 at to.</summary>
        static float Fade(float d, float from, float to)
        {
            float t = 1f - Mathf.Clamp01((d - from) / Mathf.Max(0.001f, to - from));
            return t * t * (3f - 2f * t);
        }
    }

    /// <summary>
    /// Unshaped ground of a terrain tile for the trail shaping (Library/ClaudiusDev/PathGroundBase/, per TerrainData
    /// GUID): base heights (16 bit, like the terrain) + the move last applied per texel (mm). Lets the shaping be
    /// recomputed from the same base at every run. A texel edited by another tool since (current != base + applied)
    /// adopts its current height as the new base. Losing the file only costs one re-snapshot.
    /// </summary>
    public class GroundBase
    {
        const string Folder = "Library/ClaudiusDev/PathGroundBase";
        readonly string file;
        readonly int res;
        readonly ushort[] baseH;
        readonly short[] appliedMm;
        readonly Vector3 origin, size;

        GroundBase(Terrain t, string file)
        {
            this.file = file;
            TerrainData d = t.terrainData;
            res = d.heightmapResolution;
            origin = t.transform.position;
            size = d.size;
            baseH = new ushort[res * res];
            appliedMm = new short[res * res];
        }

        public static GroundBase LoadOrCreate(Terrain t)
        {
            TerrainData d = t.terrainData;
            string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(d));
            var g = new GroundBase(t, System.IO.Path.Combine(Folder, (string.IsNullOrEmpty(guid) ? d.name : guid) + ".bin"));
            float[,] h = d.GetHeights(0, 0, g.res, g.res);
            bool loaded = false;
            if (System.IO.File.Exists(g.file))
            {
                byte[] bytes = System.IO.File.ReadAllBytes(g.file);
                if (bytes.Length == 4 + g.res * g.res * 4 && System.BitConverter.ToInt32(bytes, 0) == g.res)
                {
                    System.Buffer.BlockCopy(bytes, 4, g.baseH, 0, g.res * g.res * 2);
                    System.Buffer.BlockCopy(bytes, 4 + g.res * g.res * 2, g.appliedMm, 0, g.res * g.res * 2);
                    loaded = true;
                }
            }
            for (int z = 0; z < g.res; z++)
                for (int x = 0; x < g.res; x++)
                {
                    int i = z * g.res + x;
                    float current = h[z, x];
                    if (loaded)
                    {
                        float expected = g.baseH[i] / 65535f + g.appliedMm[i] * 0.001f / g.size.y;
                        if (Mathf.Abs(expected - current) * g.size.y <= 0.03f) continue;
                    }
                    // New tile, or edited by another tool: its current ground is the new base.
                    g.baseH[i] = (ushort)Mathf.RoundToInt(Mathf.Clamp01(current) * 65535f);
                    g.appliedMm[i] = 0;
                }
            return g;
        }

        public float Normalized(int i) => baseH[i] / 65535f;

        public void SetApplied(int i, float metres) => appliedMm[i] = (short)Mathf.Clamp(Mathf.RoundToInt(metres * 1000f), short.MinValue, short.MaxValue);

        public IEnumerable<int> ShapedTexels()
        {
            for (int i = 0; i < appliedMm.Length; i++) if (appliedMm[i] != 0) yield return i;
        }

        /// <summary>Bilinear base height (world y) at a world position on this tile.</summary>
        public float WorldHeight(float x, float z)
        {
            float fx = Mathf.Clamp((x - origin.x) / size.x * (res - 1), 0f, res - 1.001f);
            float fz = Mathf.Clamp((z - origin.z) / size.z * (res - 1), 0f, res - 1.001f);
            int x0 = (int)fx, z0 = (int)fz;
            float tx = fx - x0, tz = fz - z0;
            float a = Mathf.Lerp(baseH[z0 * res + x0], baseH[z0 * res + x0 + 1], tx);
            float b = Mathf.Lerp(baseH[(z0 + 1) * res + x0], baseH[(z0 + 1) * res + x0 + 1], tx);
            return origin.y + Mathf.Lerp(a, b, tz) / 65535f * size.y;
        }

        /// <summary>Slope (deg) of the base ground at a world position (central differences, 1 m).</summary>
        public float SlopeDegrees(float x, float z)
        {
            float dx = WorldHeight(x + 1f, z) - WorldHeight(x - 1f, z), dz = WorldHeight(x, z + 1f) - WorldHeight(x, z - 1f);
            return Mathf.Atan(Mathf.Sqrt(dx * dx + dz * dz) * 0.5f) * Mathf.Rad2Deg;
        }

        public void Save()
        {
            System.IO.Directory.CreateDirectory(Folder);
            var bytes = new byte[4 + res * res * 4];
            System.BitConverter.GetBytes(res).CopyTo(bytes, 0);
            System.Buffer.BlockCopy(baseH, 0, bytes, 4, res * res * 2);
            System.Buffer.BlockCopy(appliedMm, 0, bytes, 4 + res * res * 2, res * res * 2);
            System.IO.File.WriteAllBytes(file, bytes);
        }
    }
}
