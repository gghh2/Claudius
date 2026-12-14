using System.Collections.Generic;
using Claudius.EditorTools.Vegetation;
using UnityEngine;

namespace Claudius.EditorTools.Paths
{
    public enum PathSection { Meadow, Forest, Village, Ford }

    /// <summary>One point of a path, every <see cref="PathSectionSampler.Step"/> metres along a smoothed centreline.</summary>
    public struct PathSample
    {
        public Vector3 position;   // on the terrain
        public Vector3 direction;  // horizontal, normalised, along the path
        public float distance;     // m from the start of the path
        public float slope;        // degrees, along the path (smoothed over a few metres)
        public float forest;       // 0..1 tree cover around (smoothed)
        public float earth;        // 0..1 weight of the dark-earth ground (smoothed section type)
        public PathSection section;
        public PathTier tier;      // of the network path (Main / Secondary / GameTrail)
        public float half;         // half-width (m) of the trail at this sample
        public bool organic;       // path made by Extend Network

        public Vector3 Right => new Vector3(direction.z, 0f, -direction.x);
    }

    /// <summary>
    /// Reads the WorldPathNetwork, resamples each path (Catmull-Rom, 0.5 m), drops it on the terrain and
    /// classifies it in sections: Village (near a settlement QuestZone: paving), Ford (under water: nothing),
    /// Forest (tree cover or steep slope: stones, litter, fern border) and Meadow (soft dirt track).
    /// Read-only.
    /// </summary>
    public class PathSectionSampler
    {
        public const float Step = 0.5f;
        const float TreeCell = 8f;

        public readonly List<List<PathSample>> Paths = new List<List<PathSample>>();
        public readonly float WaterLevel;
        public float TotalLength { get; private set; }

        readonly PathDressingSettings settings;
        readonly Dictionary<long, List<Vector2>> trees = new Dictionary<long, List<Vector2>>();
        readonly Dictionary<long, List<Vector3>> tallTrees = new Dictionary<long, List<Vector3>>();   // x, z, foot radius
        float maxTallFoot;
        readonly List<Vector3> settlements = new List<Vector3>();

        /// <param name="mainHalf">Half-width of the main trails (Populate World's path width / 2).</param>
        public PathSectionSampler(WorldPathNetwork network, PathDressingSettings settings, float waterLevel, float mainHalf = 1.75f)
        {
            this.settings = settings;
            WaterLevel = waterLevel;
            CaptureTrees();
            CaptureSettlements();
            foreach (WorldPathNetwork.Path path in network.paths)
            {
                if (path.points == null || path.points.Count < 2) continue;
                List<PathSample> samples = Resample(path.points);
                if (samples.Count < 2) continue;
                Classify(samples);
                float half = settings.HalfWidth(path.tier, mainHalf);
                for (int i = 0; i < samples.Count; i++)
                {
                    PathSample x = samples[i];
                    x.tier = path.tier;
                    x.half = half;
                    x.organic = path.organic;
                    samples[i] = x;
                }
                Paths.Add(samples);
                TotalLength += samples[samples.Count - 1].distance;
            }
        }

        /// <summary>Widest half-width of the sampled trails (search radii).</summary>
        public float MaxHalf
        {
            get
            {
                float m = 0f;
                foreach (var path in Paths) if (path.Count > 0) m = Mathf.Max(m, path[0].half);
                return m;
            }
        }

        public float TierLength(PathTier tier)
        {
            float length = 0f;
            foreach (var path in Paths)
                if (path.Count > 0 && path[0].tier == tier) length += path[path.Count - 1].distance;
            return length;
        }

        public float SectionLength(PathSection section)
        {
            float length = 0f;
            foreach (var path in Paths)
                foreach (PathSample s in path)
                    if (s.section == section) length += Step;
            return length;
        }

        // ------------------------------------------------------------------ resampling

        List<PathSample> Resample(List<Vector3> pts)
        {
            var positions = new List<Vector3>();
            for (int i = 0; i < pts.Count - 1; i++)
            {
                Vector3 p0 = pts[Mathf.Max(0, i - 1)], p1 = pts[i], p2 = pts[i + 1], p3 = pts[Mathf.Min(pts.Count - 1, i + 2)];
                float len = Vector2.Distance(new Vector2(p1.x, p1.z), new Vector2(p2.x, p2.z));
                int n = Mathf.Max(1, Mathf.CeilToInt(len / Step));
                for (int k = 0; k < n; k++)
                    positions.Add(CatmullRom(p0, p1, p2, p3, k / (float)n));
            }
            positions.Add(pts[pts.Count - 1]);

            var samples = new List<PathSample>(positions.Count);
            float dist = 0f;
            for (int i = 0; i < positions.Count; i++)
            {
                Vector3 p = positions[i];
                if (i > 0) dist += Vector2.Distance(new Vector2(p.x, p.z), new Vector2(positions[i - 1].x, positions[i - 1].z));
                Vector3 a = positions[Mathf.Max(0, i - 2)], b = positions[Mathf.Min(positions.Count - 1, i + 2)];
                Vector3 dir = new Vector3(b.x - a.x, 0f, b.z - a.z);
                dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.forward;
                float h = TerrainQuery.Height(p.x, p.z);
                if (float.IsNaN(h)) h = p.y;
                samples.Add(new PathSample { position = new Vector3(p.x, h, p.z), direction = dir, distance = dist });
            }
            return samples;
        }

        static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float t2 = t * t, t3 = t2 * t;
            return 0.5f * (2f * p1 + (p2 - p0) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (3f * p1 - p0 - 3f * p2 + p3) * t3);
        }

        // ------------------------------------------------------------------ classification

        void Classify(List<PathSample> s)
        {
            int n = s.Count;
            var slope = new float[n];
            var cover = new float[n];
            for (int i = 0; i < n; i++)
            {
                Vector3 p = s[i].position, d = s[i].direction;
                float h0 = TerrainQuery.Height(p.x - d.x, p.z - d.z), h1 = TerrainQuery.Height(p.x + d.x, p.z + d.z);
                slope[i] = float.IsNaN(h0) || float.IsNaN(h1) ? 0f : Mathf.Atan(Mathf.Abs(h1 - h0) * 0.5f) * Mathf.Rad2Deg;
                cover[i] = Mathf.Clamp01(CountTrees(p.x, p.z, settings.forestRadius) / settings.forestFullCount);
            }
            float[] slopeSm = Smooth(slope, 1.5f);
            float[] coverSm = Smooth(cover, settings.sectionSmoothing);

            var section = new PathSection[n];
            for (int i = 0; i < n; i++)
            {
                Vector3 p = s[i].position;
                if (NearSettlement(p)) section[i] = PathSection.Village;
                else if (p.y < WaterLevel + 0.25f) section[i] = PathSection.Ford;
                else if (coverSm[i] >= settings.forestThreshold || slopeSm[i] >= settings.stepMinSlope) section[i] = PathSection.Forest;
                else section[i] = PathSection.Meadow;
            }
            MergeShortRuns(section, Mathf.Max(1, Mathf.RoundToInt(settings.minSectionLength / Step)));

            var earth = new float[n];
            for (int i = 0; i < n; i++) earth[i] = section[i] == PathSection.Forest ? 1f : 0f;
            earth = Smooth(earth, 3f);

            for (int i = 0; i < n; i++)
            {
                PathSample x = s[i];
                x.slope = slopeSm[i];
                x.forest = coverSm[i];
                x.section = section[i];
                x.earth = earth[i];
                s[i] = x;
            }
        }

        /// <summary>
        /// Forest / meadow runs shorter than minRun samples take the class of the previous soft (forest / meadow) run,
        /// or of the next one when the previous is a ford / village (e.g. a steep 2 m bank out of a river must not get
        /// isolated steps when the trail goes on as a meadow path).
        /// </summary>
        static void MergeShortRuns(PathSection[] section, int minRun)
        {
            int start = 0;
            for (int i = 1; i <= section.Length; i++)
            {
                if (i < section.Length && section[i] == section[start]) continue;
                bool soft = section[start] == PathSection.Forest || section[start] == PathSection.Meadow;
                if (soft && i - start < minRun)
                {
                    PathSection before = start > 0 ? section[start - 1] : PathSection.Ford;
                    PathSection after = i < section.Length ? section[i] : PathSection.Ford;
                    PathSection replace = IsSoft(before) ? before : after;
                    if (IsSoft(replace))
                        for (int k = start; k < i; k++) section[k] = replace;
                }
                start = i;
            }
        }

        static bool IsSoft(PathSection s) { return s == PathSection.Forest || s == PathSection.Meadow; }

        static float[] Smooth(float[] v, float metres)
        {
            int r = Mathf.RoundToInt(metres / Step);
            if (r <= 0) return (float[])v.Clone();
            var prefix = new float[v.Length + 1];
            for (int i = 0; i < v.Length; i++) prefix[i + 1] = prefix[i] + v[i];
            var o = new float[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                int a = Mathf.Max(0, i - r), b = Mathf.Min(v.Length, i + r + 1);
                o[i] = (prefix[b] - prefix[a]) / (b - a);
            }
            return o;
        }

        bool NearSettlement(Vector3 p)
        {
            float r2 = settings.villageRadius * settings.villageRadius;
            foreach (Vector3 c in settlements)
            {
                float dx = c.x - p.x, dz = c.z - p.z;
                if (dx * dx + dz * dz < r2) return true;
            }
            return false;
        }

        void CaptureSettlements()
        {
            foreach (QuestZone zone in Object.FindObjectsByType<QuestZone>(FindObjectsSortMode.None))
                if (zone.zoneType != QuestZoneType.Ruins && !zone.IsWild) settlements.Add(zone.transform.position);
        }

        // ------------------------------------------------------------------ tree cover

        void CaptureTrees()
        {
            foreach (Terrain t in Terrain.activeTerrains)
            {
                TerrainData d = t.terrainData;
                Vector3 o = t.transform.position, size = d.size;
                TreePrototype[] protos = d.treePrototypes;
                var heights = new float[protos.Length];
                var feet = new float[protos.Length];
                for (int i = 0; i < protos.Length; i++)
                {
                    heights[i] = PrefabHeight(protos[i].prefab);
                    feet[i] = protos[i].prefab != null ? TreeScatterer.BaseRadius(protos[i].prefab) : 0f;
                }
                foreach (TreeInstance tree in d.treeInstances)
                {
                    var w = new Vector2(o.x + tree.position.x * size.x, o.z + tree.position.z * size.z);
                    long key = Key(Mathf.FloorToInt(w.x / TreeCell), Mathf.FloorToInt(w.y / TreeCell));
                    AddTo(trees, key, w);
                    int pi = tree.prototypeIndex;
                    if (pi >= 0 && pi < heights.Length && heights[pi] * tree.heightScale > settings.treeFernTallTree)
                    {
                        float foot = feet[pi] * tree.widthScale;
                        maxTallFoot = Mathf.Max(maxTallFoot, foot);
                        List<Vector3> list;
                        if (!tallTrees.TryGetValue(key, out list)) tallTrees[key] = list = new List<Vector3>();
                        list.Add(new Vector3(w.x, w.y, foot));
                    }
                }
            }
        }

        static void AddTo(Dictionary<long, List<Vector2>> index, long key, Vector2 w)
        {
            List<Vector2> list;
            if (!index.TryGetValue(key, out list)) index[key] = list = new List<Vector2>();
            list.Add(w);
        }

        /// <summary>Mesh height (m) of a prefab at scale 1, through its hierarchy (all LODs); 0 if none.</summary>
        public static float PrefabHeight(GameObject prefab)
        {
            if (prefab == null) return 0f;
            float min = float.MaxValue, max = float.MinValue;
            Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix;
            foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                Bounds mb = mf.sharedMesh.bounds;
                Matrix4x4 m = toRoot * mf.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    float y = m.MultiplyPoint3x4(corner).y;
                    if (y < min) min = y;
                    if (y > max) max = y;
                }
            }
            return max > min ? max - min : 0f;
        }

        /// <summary>
        /// True if the point is within margin (m) of the foot of a tall terrain tree (above treeFernTallTree):
        /// foot radius = TreeScatterer.BaseRadius x instance width scale (a giant's buttresses reach 3-7 m).
        /// </summary>
        public bool TallTreeNear(float x, float z, float margin)
        {
            int span = Mathf.CeilToInt((margin + maxTallFoot) / TreeCell);
            int bx = Mathf.FloorToInt(x / TreeCell), bz = Mathf.FloorToInt(z / TreeCell);
            for (int dz = -span; dz <= span; dz++)
                for (int dx = -span; dx <= span; dx++)
                {
                    List<Vector3> list;
                    if (!tallTrees.TryGetValue(Key(bx + dx, bz + dz), out list)) continue;
                    foreach (Vector3 t in list)
                    {
                        float ex = t.x - x, ez = t.y - z, min = t.z + margin;
                        if (ex * ex + ez * ez < min * min) return true;
                    }
                }
            return false;
        }

        int CountTrees(float x, float z, float radius) => CountTrees(trees, x, z, radius);

        /// <summary>Number of terrain trees (any size) whose foot is within radius (m) of the point.</summary>
        public int TreesWithin(float x, float z, float radius) => CountTrees(trees, x, z, radius);

        static int CountTrees(Dictionary<long, List<Vector2>> trees, float x, float z, float radius)
        {
            int span = Mathf.CeilToInt(radius / TreeCell);
            int bx = Mathf.FloorToInt(x / TreeCell), bz = Mathf.FloorToInt(z / TreeCell);
            float r2 = radius * radius;
            int count = 0;
            for (int dz = -span; dz <= span; dz++)
                for (int dx = -span; dx <= span; dx++)
                {
                    List<Vector2> list;
                    if (!trees.TryGetValue(Key(bx + dx, bz + dz), out list)) continue;
                    foreach (Vector2 w in list)
                    {
                        float ex = w.x - x, ez = w.y - z;
                        if (ex * ex + ez * ez < r2) count++;
                    }
                }
            return count;
        }

        public static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;
    }

    /// <summary>Height / normal of the scene terrain tiles at a world position (NaN outside every tile).</summary>
    public static class TerrainQuery
    {
        public static Terrain At(float x, float z)
        {
            foreach (Terrain t in Terrain.activeTerrains)
            {
                Vector3 p = t.transform.position, s = t.terrainData.size;
                if (x >= p.x && x <= p.x + s.x && z >= p.z && z <= p.z + s.z) return t;
            }
            return null;
        }

        public static float Height(float x, float z)
        {
            Terrain t = At(x, z);
            return t == null ? float.NaN : t.SampleHeight(new Vector3(x, 0f, z)) + t.transform.position.y;
        }

        public static Vector3 Normal(float x, float z)
        {
            Terrain t = At(x, z);
            if (t == null) return Vector3.up;
            Vector3 p = t.transform.position, s = t.terrainData.size;
            return t.terrainData.GetInterpolatedNormal((x - p.x) / s.x, (z - p.z) / s.z);
        }
    }
}
