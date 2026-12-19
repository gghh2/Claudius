using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Claudius.EditorTools.Paths
{
    /// <summary>
    /// Places the path dressing under the PathDressing root, chunked per terrain tile and per
    /// <see cref="PathDressingSettings.chunkSize"/> cell:
    ///   Forest / slope: stone steps (slope above stepMinSlope, stepping down the slope) or irregular
    ///   flagstones with gaps, leaf-litter patches, and a fern / broad-leaf border just outside the path.
    ///   Village: regular paving patches.  Meadow: worn-track decals only.  Ford: nothing.
    /// Overlapping paths (shared trunks) are dressed once: an occupancy grid rejects duplicates.
    /// </summary>
    public class PathDressingPlacer
    {
        public const string RootName = "PathDressing";

        public int PavingSmaller, PavingRefused;
        public int Steps, Flagstones, Paving, Litter, Plants, EdgeStones, SolidEdgeStones, Sticks, Decals, TreeFerns;
        public float DuplicateMetres;

        readonly PathDressingSettings s;
        readonly PathSectionSampler sampler;
        readonly float mainHalf;
        readonly System.Random rnd;
        readonly Transform root;
        readonly Dictionary<string, Transform> chunks = new Dictionary<string, Transform>();
        readonly Occupancy stones = new Occupancy(2f), plants = new Occupancy(2f), decals = new Occupancy(4f);
        readonly CentrelineIndex centreline;
        readonly Dictionary<GameObject, Bounds> boundsCache = new Dictionary<GameObject, Bounds>();
        readonly float plantWeightSum, edgeStoneWeightSum, stickWeightSum;
        readonly PathPropDataBuilder data;   // null: every prop is a scene object
        bool toData;                         // current path's props go to the data set

        public PathDressingPlacer(PathSectionSampler sampler, PathDressingSettings settings, float pathHalfWidth, Transform root,
                                  PathPropDataBuilder data = null)
        {
            this.data = data;
            s = settings;
            this.sampler = sampler;
            mainHalf = pathHalfWidth;
            this.root = root;
            rnd = new System.Random(settings.seed);
            centreline = new CentrelineIndex(sampler);
            plantWeightSum = WeightSum(s.edgePlants);
            edgeStoneWeightSum = WeightSum(s.edgeStones);
            stickWeightSum = WeightSum(s.sticks);
        }

        public void PlaceAll()
        {
            List<List<PathSample>> segments = DistinctSegments();
            // Stones first (they own the path), then the border plants which must keep clear of them.
            foreach (List<PathSample> path in segments) { Route(path); PlaceStones(path); }
            foreach (List<PathSample> path in segments) { Route(path); PlaceLitter(path); }
            // Edge rocks before the plants (the plants grow around them), sticks last (they lie under anything).
            foreach (List<PathSample> path in segments) { Route(path); PlaceEdgeStones(path, 1f); PlaceEdgeStones(path, -1f); }
            // Tree ferns before the small edge plants, which only keep clear of their trunk and grow under the fronds.
            foreach (List<PathSample> path in segments) { Route(path); PlaceTreeFerns(path); }
            foreach (List<PathSample> path in segments) { Route(path); PlaceEdges(path, 1f); PlaceEdges(path, -1f); }
            foreach (List<PathSample> path in segments) { Route(path); PlaceSticks(path, 1f); PlaceSticks(path, -1f); }
            foreach (List<PathSample> path in segments) PlaceTracks(path);
        }

        /// <summary>Data set or scene objects for the props of this path (decals always stay scene objects).</summary>
        void Route(List<PathSample> path)
        {
            toData = data != null && path.Count > 0 && (s.dataForAllTrails || path[0].organic);
        }

        public int DataProps => data != null ? data.Count : 0;

        /// <summary>True if a placed step / flagstone / edge stone disc lies within r (m) of the point (roadside vignettes keep clear).</summary>
        public bool StoneNear(Vector3 p, float r) => !stones.Free(p, r, 1f);

        /// <summary>
        /// The network has identical or parallel lanes (several paths between the same places, a few metres apart):
        /// a path stretch running within duplicateLaneDistance of an earlier path is dropped, so each trail is dressed
        /// once. Returns the remaining stretches (the ground earth is still painted under every lane).
        /// </summary>
        List<List<PathSample>> DistinctSegments()
        {
            var result = new List<List<PathSample>>();
            var seen = new CentrelineIndex();
            float limit = s.duplicateLaneDistance;
            int window = Mathf.Max(1, Mathf.RoundToInt(4f / PathSectionSampler.Step));
            foreach (List<PathSample> path in sampler.Paths)
            {
                int n = path.Count;
                var prefix = new int[n + 1];
                for (int k = 0; k < n; k++)
                {
                    Vector3 q = path[k].position;
                    bool near = limit > 0f && seen.Distance(q.x, q.z, limit + 0.1f) <= limit;
                    prefix[k + 1] = prefix[k] + (near ? 1 : 0);
                }
                List<PathSample> current = null;
                for (int k = 0; k < n; k++)
                {
                    // Majority over +-4 m, so a lane wavering around the limit is not dressed in patches.
                    int a = Mathf.Max(0, k - window), b = Mathf.Min(n, k + window + 1);
                    bool duplicate = (prefix[b] - prefix[a]) * 2 > b - a;
                    if (duplicate)
                    {
                        if (current != null) { result.Add(current); current = null; }
                        DuplicateMetres += PathSectionSampler.Step;
                    }
                    else
                    {
                        if (current == null) current = new List<PathSample>();
                        current.Add(path[k]);
                    }
                }
                if (current != null) result.Add(current);
                seen.Add(path);
            }
            return result;
        }

        public string Describe()
        {
            return string.Format("{0} steps, {1} flagstones, {2} paving patches ({12} smaller, {13} refused: ground too steep or bumpy), {3} leaf-litter patches, {4} edge plants, {11} tree ferns, {5} edge stones ({10} solid), {6} sticks, {7} track decals, {8} chunks ({9:F0} m of duplicated lanes left undressed)",
                                 Steps, Flagstones, Paving, Litter, Plants, EdgeStones, Sticks, Decals, chunks.Count, DuplicateMetres, SolidEdgeStones, TreeFerns,
                                 PavingSmaller, PavingRefused);
        }

        // ------------------------------------------------------------------ stones

        void PlaceStones(List<PathSample> path)
        {
            float next = 0f;
            foreach (PathSample p in path)
            {
                if (p.distance < next) continue;
                if (p.tier == PathTier.GameTrail) { next = p.distance + PathSectionSampler.Step; continue; }   // trampled earth only
                // Cliff-steep ground (long trails, switchbacks): no step / flagstone sticking out of the slope.
                if (Vector3.Angle(TerrainQuery.Normal(p.position.x, p.position.z), Vector3.up) > s.stoneMaxGroundSlope)
                { next = p.distance + PathSectionSampler.Step; continue; }
                bool secondary = p.tier == PathTier.Secondary;
                switch (p.section)
                {
                    case PathSection.Forest:
                        bool steep = p.slope >= s.stepMinSlope && s.stepPrefabs.Count > 0;
                        // Secondary paths: steps where the slope needs them, only scattered flagstones elsewhere.
                        if (steep) PlaceStep(p);
                        else if (!secondary || rnd.NextDouble() < s.secondaryStoneDensity) PlaceFlagstones(p);
                        float spacing = steep
                            ? Mathf.Clamp(s.stepRise / Mathf.Tan(p.slope * Mathf.Deg2Rad), s.stepMinSpacing, s.stoneSpacing.y)
                            : Range(s.stoneSpacing) * (secondary ? 1.6f : 1f);
                        next = p.distance + spacing * Range(0.92f, 1.08f);
                        break;
                    case PathSection.Village when secondary:
                        next = p.distance + PathSectionSampler.Step;
                        break;
                    case PathSection.Village:
                        if (s.pavingPrefab != null) PlacePaving(p);
                        next = p.distance + s.pavingSpacing;
                        break;
                    default:
                        next = p.distance + PathSectionSampler.Step;
                        break;
                }
            }
        }

        void PlaceStep(PathSample p)
        {
            Vector3 d = p.direction;
            Vector3 c = p.position + p.Right * Range(-0.25f, 0.25f);
            float ahead = TerrainQuery.Height(c.x + d.x, c.z + d.z), behind = TerrainQuery.Height(c.x - d.x, c.z - d.z);
            Vector3 downhill = ahead < behind ? d : -d;
            float depthScale = Range(1.0f, 1.2f);
            float widthScale = Range(1.3f, 1.6f);
            if (!stones.Free(c, 0.75f, 0.8f)) return;
            if (!PlaceStepStone(c, downhill, widthScale, depthScale)) return;
            Steps++;

            // Wide trails: a second, narrower step stone beside the first now and then.
            if (p.tier == PathTier.Main && rnd.NextDouble() < s.sideStoneChance)
            {
                float side = rnd.NextDouble() < 0.5 ? -1f : 1f;
                Vector3 q = c + p.Right * side * Range(1.15f, 1.35f) + downhill * Range(-0.08f, 0.08f);
                if (stones.Free(q, 0.5f, 0.8f) && PlaceStepStone(q, downhill, Range(0.8f, 1.0f), depthScale)) Steps++;
            }
        }

        bool PlaceStepStone(Vector3 c, Vector3 downhill, float widthScale, float depthScale)
        {
            float halfDepth = 0.32f * depthScale;
            float hc = TerrainQuery.Height(c.x, c.z);
            float hUp = TerrainQuery.Height(c.x - downhill.x * halfDepth, c.z - downhill.z * halfDepth);
            float hDown = TerrainQuery.Height(c.x + downhill.x * halfDepth, c.z + downhill.z * halfDepth);
            if (float.IsNaN(hc) || float.IsNaN(hUp) || hc < sampler.WaterLevel + 0.2f) return false;
            if (float.IsNaN(hDown)) hDown = hc;
            // Tread tilted down the slope by part of the ground slope, its high edge bedded just under the ground.
            float slope = Mathf.Atan2(Mathf.Max(0f, hUp - hDown), 2f * halfDepth) * Mathf.Rad2Deg;
            float tilt = slope * s.stepSlopeFollow;
            float y = Mathf.Max(hUp - halfDepth * Mathf.Tan(tilt * Mathf.Deg2Rad), hc) + s.stoneProud - s.stepSink;
            // Riser (Blender -Y, Unity +Z after the FBX axis conversion) faces downhill; +X pitch lowers the +Z edge.
            Quaternion rot = Quaternion.LookRotation(downhill, Vector3.up)
                             * Quaternion.Euler(tilt + Range(-1.5f, 1.5f), Range(-7f, 7f), Range(-1.5f, 1.5f));
            GameObject prefab = s.stepPrefabs[rnd.Next(s.stepPrefabs.Count)];
            Spawn(prefab, new Vector3(c.x, y, c.z), rot, new Vector3(widthScale, 1f, depthScale), "Stones", s.stepColliders);
            stones.Add(c, 0.55f * widthScale);
            return true;
        }

        void PlaceFlagstones(PathSample p)
        {
            if (s.flagstonePrefabs.Count == 0) return;
            // A row of 1-3 irregular flagstones across the trail, with gaps between them.
            double roll = rnd.NextDouble();
            int count = roll < s.pairedFlagstoneChance * 0.45 ? 3 : roll < s.pairedFlagstoneChance ? 2 : 1;
            if (p.tier != PathTier.Main) count = Mathf.Min(count, 2);
            float span = count == 3 ? 0.78f : 0.5f;
            for (int k = 0; k < count; k++)
            {
                float lateral = count == 1 ? Range(-0.35f, 0.35f) : -span + 2f * span * k / (count - 1) + Range(-0.12f, 0.12f);
                Vector3 q = p.position + p.Right * lateral + p.direction * Range(-0.2f, 0.2f);
                PlaceFlagstone(q, count == 3 ? Range(1.0f, 1.35f) : count == 2 ? Range(1.15f, 1.55f) : Range(1.4f, 1.8f));
            }
        }

        void PlaceFlagstone(Vector3 c, float scale)
        {
            float r = 0.36f * scale;
            if (!stones.Free(c, r, 0.85f)) return;
            float h = TerrainQuery.Height(c.x, c.z);
            if (float.IsNaN(h) || h < sampler.WaterLevel + 0.2f) return;
            Vector3 n = TerrainQuery.Normal(c.x, c.z);
            Quaternion rot = Quaternion.FromToRotation(Vector3.up, n) * Quaternion.Euler(0f, Range(0f, 360f), 0f);
            GameObject prefab = s.flagstonePrefabs[rnd.Next(s.flagstonePrefabs.Count)];
            Spawn(prefab, new Vector3(c.x, h + s.stoneProud * 0.6f, c.z), rot, Vector3.one * scale, "Stones", false);
            stones.Add(c, r);
            Flagstones++;
        }

        void PlacePaving(PathSample p)
        {
            if (!stones.Free(p.position, 0.9f, 1f)) return;
            Vector3 d = p.direction;
            d.y = 0f;
            Quaternion yaw = (d.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(d.normalized, Vector3.up) : Quaternion.identity)
                             * Quaternion.Euler(0f, Range(-3f, 3f), 0f);
            // Follows the ground over its whole footprint (prefab bounds): mean-plane tilt, top just clear of the
            // highest ground; smaller or no slab on steep / bumpy ground (the old "lowest ground - sink" buried the uphill side).
            PavingGroundFit.Status fit = PavingGroundFit.Fit(PavingGroundFit.PrefabBounds(s.pavingPrefab), Vector3.one, p.position, yaw,
                                                             PavingGroundFit.Params.From(s), out PavingGroundFit.Result r);
            if (fit == PavingGroundFit.Status.NoGround) return;
            if (fit == PavingGroundFit.Status.TooRough) { PavingRefused++; return; }
            if (fit == PavingGroundFit.Status.Smaller) PavingSmaller++;
            Spawn(s.pavingPrefab, r.position, r.rotation, r.scale, "Stones", false);
            stones.Add(p.position, 0.9f * Mathf.Max(r.scale.x, r.scale.z));
            Paving++;
        }

        // ------------------------------------------------------------------ leaf litter

        void PlaceLitter(List<PathSample> path)
        {
            if (s.leafLitterPrefab == null) return;
            float next = Range(0f, s.litterSpacing.y);
            foreach (PathSample p in path)
            {
                if (p.distance < next) continue;
                next = p.distance + Range(s.litterSpacing);
                if (p.section != PathSection.Forest || p.tier == PathTier.GameTrail) continue;
                Vector3 c = p.position + p.Right * Range(-(p.half + 0.4f), p.half + 0.4f) + p.direction * Range(-0.5f, 0.5f);
                float h = TerrainQuery.Height(c.x, c.z);
                if (float.IsNaN(h)) continue;
                Vector3 n = TerrainQuery.Normal(c.x, c.z);
                Quaternion rot = Quaternion.FromToRotation(Vector3.up, n) * Quaternion.Euler(0f, Range(0f, 360f), 0f);
                Spawn(s.leafLitterPrefab, new Vector3(c.x, h + 0.015f, c.z), rot, Vector3.one * Range(s.litterScale), "Litter", false);
                Litter++;
            }
        }

        // ------------------------------------------------------------------ border plants

        /// <summary>
        /// Tall tree ferns set back 1.5-3 m from the trail edge, one every 8-15 m, alternating sides (forest only):
        /// the crown overhangs the trail above head height. Trunks stay off every walkable band and away from tall
        /// terrain trees. The prefab is used as is (trunk capsule only, no collider on the crown).
        /// A failed slot retries at the next sample on the same side; the spacing restarts once a fern is placed.
        /// </summary>
        void PlaceTreeFerns(List<PathSample> path)
        {
            if (s.treeFern == null) return;
            float side = rnd.NextDouble() < 0.5 ? -1f : 1f;
            float next = Range(0f, s.treeFernSpacing.y);
            foreach (PathSample p in path)
            {
                if (p.distance < next || p.section != PathSection.Forest || p.tier == PathTier.GameTrail) continue;
                Vector3 c = p.position + p.Right * side * (p.half + Range(s.treeFernBand)) + p.direction * Range(-1f, 1f);
                // Off every trail (shared trunks, crossings): the trunk never stands in a walkable band.
                if (centreline.Distance(c.x, c.z, mainHalf + s.treeFernBand.x + 1f) < p.half + s.treeFernBand.x) continue;
                float r = s.treeFernTrunkClear;
                if (!plants.Free(c, r, 1f) || !stones.Free(c, r, 1f)) continue;
                if (sampler.TallTreeNear(c.x, c.z, s.treeFernTreeClear)) continue;
                float h = TerrainQuery.Height(c.x, c.z);
                if (float.IsNaN(h) || h < sampler.WaterLevel + 0.3f) continue;
                if (Vector3.Angle(TerrainQuery.Normal(c.x, c.z), Vector3.up) > 35f) continue;
                Spawn(s.treeFern, new Vector3(c.x, h - 0.03f, c.z), Quaternion.Euler(0f, Range(0f, 360f), 0f),
                      Vector3.one * Range(s.treeFernScale), "Edges");
                plants.Add(c, r);
                TreeFerns++;
                side = -side;
                next = p.distance + Range(s.treeFernSpacing);
            }
        }

        void PlaceEdges(List<PathSample> path, float side)
        {
            if (plantWeightSum <= 0f) return;
            float next = Range(0f, s.edgeSpacing.y);
            foreach (PathSample p in path)
            {
                if (p.distance < next) continue;
                float density = TierDensity(p.tier, s.secondaryEdgeDensity, 0f);
                next = p.distance + Range(s.edgeSpacing) / Mathf.Max(0.05f, density);
                if (p.section != PathSection.Forest || density <= 0f) continue;

                PathDressingSettings.WeightedPrefab entry = Pick(s.edgePlants, plantWeightSum);
                float scale = Range(entry.scale);
                float radius = PlantRadius(entry.prefab) * scale;
                float lateral = p.half + Range(s.edgeBand);
                Vector3 c = p.position + p.Right * side * lateral + p.direction * Range(-0.4f, 0.4f);
                // Keep the canopy off the stones: push outwards until clear of every path's core.
                float need = s.plantClearCore + radius * s.plantOverhang;
                float dist = centreline.Distance(c.x, c.z, need + 2f);
                if (dist < need)
                {
                    c += p.Right * side * (need - dist + 0.05f);
                    if (centreline.Distance(c.x, c.z, need + 2f) < need) continue;
                }
                if (!plants.Free(c, radius * 0.55f, 1f)) continue;
                float h = TerrainQuery.Height(c.x, c.z);
                if (float.IsNaN(h) || h < sampler.WaterLevel + 0.3f) continue;
                Vector3 n = TerrainQuery.Normal(c.x, c.z);
                if (Vector3.Angle(n, Vector3.up) > 42f) continue;
                Quaternion rot = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(Vector3.up, n), 0.35f)
                                 * Quaternion.Euler(0f, Range(0f, 360f), 0f);
                Spawn(entry.prefab, new Vector3(c.x, h - 0.03f, c.z), rot, Vector3.one * scale, "Edges", false);
                plants.Add(c, radius * 0.55f);
                Plants++;
            }
        }

        // ------------------------------------------------------------------ edge stones / sticks

        void PlaceEdgeStones(List<PathSample> path, float side)
        {
            if (edgeStoneWeightSum <= 0f) return;
            float next = Range(0f, s.edgeStoneSpacing.y);
            foreach (PathSample p in path)
            {
                if (p.distance < next) continue;
                float density = TierDensity(p.tier, s.secondaryEdgeDensity, 0f);
                next = p.distance + Range(s.edgeStoneSpacing) / Mathf.Max(0.05f, density);
                if (density <= 0f) continue;
                bool forest = p.section == PathSection.Forest;
                if (!forest && !(p.section == PathSection.Meadow && rnd.NextDouble() < s.meadowEdgeStoneChance)) continue;

                PathDressingSettings.WeightedPrefab entry = Pick(s.edgeStones, edgeStoneWeightSum);
                float scale = Range(entry.scale);
                Bounds b = BoundsOf(entry.prefab);
                float radius = Mathf.Max(b.extents.x, b.extents.z) * scale;
                float height = b.size.y * scale;
                Vector3 c = p.position + p.Right * side * (p.half + Range(s.edgeStoneBand) + radius * 0.6f)
                            + p.direction * Range(-0.6f, 0.6f);
                // Off every trail (shared trunks, crossings) and clear of the other rocks.
                if (centreline.Distance(c.x, c.z, p.half + radius + 1f) < p.half * 0.85f + radius * 0.5f) continue;
                if (!plants.Free(c, radius * 0.8f, 1f) || !stones.Free(c, radius * 0.8f, 1f)) continue;
                float h = MinHeight(c, radius * 0.7f);
                if (float.IsNaN(h) || h < sampler.WaterLevel + 0.1f) continue;
                Vector3 n = TerrainQuery.Normal(c.x, c.z);
                Quaternion rot = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(Vector3.up, n), 0.6f)
                                 * Quaternion.Euler(Range(-s.edgeStoneTilt, s.edgeStoneTilt), Range(0f, 360f),
                                                    Range(-s.edgeStoneTilt, s.edgeStoneTilt));
                // Pivot = base centre: set on the lowest ground under the footprint, then sunk.
                float sink = height * Range(s.edgeStoneSink);
                bool solid = height - sink >= s.edgeStoneColliderMinHeight;
                Spawn(entry.prefab, new Vector3(c.x, h - sink, c.z), rot, Vector3.one * scale, "EdgeStones", solid);
                if (solid) SolidEdgeStones++;
                plants.Add(c, radius * 0.8f);
                EdgeStones++;
            }
        }

        void PlaceSticks(List<PathSample> path, float side)
        {
            if (stickWeightSum <= 0f) return;
            float next = Range(0f, s.stickSpacing.y);
            foreach (PathSample p in path)
            {
                if (p.distance < next) continue;
                float density = TierDensity(p.tier, 1f, s.gameTrailStickDensity);
                next = p.distance + Range(s.stickSpacing) / Mathf.Max(0.05f, density);
                if (p.section != PathSection.Forest || density <= 0f) continue;

                PathDressingSettings.WeightedPrefab entry = Pick(s.sticks, stickWeightSum);
                float scale = Range(entry.scale);
                Bounds b = BoundsOf(entry.prefab);
                float radius = Mathf.Max(b.extents.x, b.extents.z) * scale;
                Vector3 c = p.position + p.Right * side * (p.half + Range(s.stickBand)) + p.direction * Range(-0.8f, 0.8f);
                if (!stones.Free(c, radius * 0.5f, 1f)) continue;     // never lying on a step / flagstone
                float h = TerrainQuery.Height(c.x, c.z);
                if (float.IsNaN(h) || h < sampler.WaterLevel + 0.1f) continue;
                Vector3 n = TerrainQuery.Normal(c.x, c.z);
                Quaternion rot = Quaternion.FromToRotation(Vector3.up, n) * Quaternion.Euler(0f, Range(0f, 360f), 0f);
                Spawn(entry.prefab, new Vector3(c.x, h - Range(s.stickSink), c.z), rot, Vector3.one * scale, "Sticks", false);
                Sticks++;
            }
        }

        float MinHeight(Vector3 c, float r)
        {
            float h = TerrainQuery.Height(c.x, c.z);
            for (int k = 0; k < 4; k++)
            {
                float a = k * Mathf.PI * 0.5f;
                float hk = TerrainQuery.Height(c.x + Mathf.Cos(a) * r, c.z + Mathf.Sin(a) * r);
                if (!float.IsNaN(hk) && hk < h) h = hk;
            }
            return h;
        }

        // ------------------------------------------------------------------ prefab picking

        static float WeightSum(List<PathDressingSettings.WeightedPrefab> list)
        {
            float sum = 0f;
            if (list != null) foreach (var p in list) if (p.prefab != null) sum += p.weight;
            return sum;
        }

        PathDressingSettings.WeightedPrefab Pick(List<PathDressingSettings.WeightedPrefab> list, float weightSum)
        {
            float r = (float)rnd.NextDouble() * weightSum;
            foreach (var p in list)
            {
                if (p.prefab == null) continue;
                r -= p.weight;
                if (r <= 0f) return p;
            }
            foreach (var p in list) if (p.prefab != null) return p;
            return null;
        }

        float PlantRadius(GameObject prefab)
        {
            Bounds b = BoundsOf(prefab);
            return b.size == Vector3.zero ? 0.5f : Mathf.Max(b.extents.x, b.extents.z);
        }

        /// <summary>Renderer bounds of the prefab asset (at its own origin), cached.</summary>
        Bounds BoundsOf(GameObject prefab)
        {
            Bounds b;
            if (boundsCache.TryGetValue(prefab, out b)) return b;
            // Mesh bounds through the hierarchy (prefab assets have no reliable Renderer.bounds).
            bool any = false;
            b = new Bounds();
            Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix;
            foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>())
            {
                if (mf.sharedMesh == null) continue;
                Bounds mb = mf.sharedMesh.bounds;
                Matrix4x4 m = toRoot * mf.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 q = m.MultiplyPoint3x4(corner);
                    if (!any) { b = new Bounds(q, Vector3.zero); any = true; } else b.Encapsulate(q);
                }
            }
            boundsCache[prefab] = b;
            return b;
        }

        // ------------------------------------------------------------------ meadow tracks

        void PlaceTracks(List<PathSample> path)
        {
            if (s.meadowTrackDecal == null) return;
            float length = s.trackDecalSize.y;
            float next = 0f;
            foreach (PathSample p in path)
            {
                if (p.distance < next) continue;
                next = p.distance + length * 0.95f;
                if (p.section != PathSection.Meadow || p.tier == PathTier.GameTrail) continue;
                if (!decals.Free(p.position, length * 0.4f, 1f)) continue;
                var go = new GameObject("Track");
                go.transform.SetParent(Chunk(p.position, "Tracks"), false);
                go.transform.SetPositionAndRotation(p.position, Quaternion.LookRotation(Vector3.down, p.direction));
                var proj = go.AddComponent<DecalProjector>();
                proj.material = s.meadowTrackDecal;
                proj.size = new Vector3(s.trackDecalSize.x * (p.tier == PathTier.Main ? 1f : s.secondaryWidth / (mainHalf * 2f)), length, 3f);
                proj.pivot = Vector3.zero;
                proj.uvScale = Vector2.one;
                proj.uvBias = new Vector2(0f, (p.distance / length) % 1f);
                proj.drawDistance = s.trackDecalDrawDistance;
                proj.fadeScale = 0.85f;
                proj.fadeFactor = Mathf.Lerp(0.55f, 0.85f, (float)rnd.NextDouble());
                decals.Add(p.position, length * 0.4f);
                Decals++;
            }
        }

        // ------------------------------------------------------------------ helpers

        /// <param name="solid">False: visual only (colliders disabled / not spawned at runtime).</param>
        GameObject Spawn(GameObject prefab, Vector3 position, Quaternion rotation, Vector3 scale, string group, bool solid = true)
        {
            if (toData)
            {
                data.Add(prefab, position, rotation, scale, solid);
                return null;
            }
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, Chunk(position, group));
            go.transform.SetPositionAndRotation(position, rotation);
            go.transform.localScale = scale;
            if (!solid) DisableColliders(go);
            return go;
        }

        /// <summary>Visual-only instance (collider kept on the prefab, disabled as an instance override).</summary>
        static void DisableColliders(GameObject go)
        {
            foreach (Collider col in go.GetComponentsInChildren<Collider>(true)) col.enabled = false;
        }

        Transform Chunk(Vector3 position, string group)
        {
            Terrain t = TerrainQuery.At(position.x, position.z);
            string tile = t != null ? t.name : "OffTerrain";
            int cx = Mathf.FloorToInt(position.x / s.chunkSize), cz = Mathf.FloorToInt(position.z / s.chunkSize);
            string key = tile + "/" + cx + "_" + cz + "/" + group;
            Transform chunk;
            if (chunks.TryGetValue(key, out chunk)) return chunk;
            Transform tileT = Child(root, tile);
            Transform cell = Child(tileT, "Chunk_" + cx + "_" + cz);
            chunk = Child(cell, group);
            chunks[key] = chunk;
            return chunk;
        }

        static Transform Child(Transform parent, string name)
        {
            Transform c = parent.Find(name);
            if (c != null) return c;
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        /// <summary>Density factor of a dressing kind on a tier (main trails: 1).</summary>
        static float TierDensity(PathTier tier, float secondary, float gameTrail)
        {
            return tier == PathTier.Secondary ? secondary : tier == PathTier.GameTrail ? gameTrail : 1f;
        }

        float Range(float a, float b) => a + (float)rnd.NextDouble() * (b - a);
        float Range(Vector2 r) => Range(r.x, r.y);

        /// <summary>Discs already taken (stones, plants...), bucketed.</summary>
        class Occupancy
        {
            readonly float cell;
            readonly Dictionary<long, List<Vector3>> buckets = new Dictionary<long, List<Vector3>>();   // x, z, radius

            public Occupancy(float cell) { this.cell = cell; }

            public bool Free(Vector3 p, float r, float factor)
            {
                int bx = Mathf.FloorToInt(p.x / cell), bz = Mathf.FloorToInt(p.z / cell);
                for (int dz = -2; dz <= 2; dz++)
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        List<Vector3> list;
                        if (!buckets.TryGetValue(PathSectionSampler.Key(bx + dx, bz + dz), out list)) continue;
                        foreach (Vector3 o in list)
                        {
                            float ex = o.x - p.x, ez = o.y - p.z, min = (o.z + r) * factor;
                            if (ex * ex + ez * ez < min * min) return false;
                        }
                    }
                return true;
            }

            public void Add(Vector3 p, float r)
            {
                long key = PathSectionSampler.Key(Mathf.FloorToInt(p.x / cell), Mathf.FloorToInt(p.z / cell));
                List<Vector3> list;
                if (!buckets.TryGetValue(key, out list)) buckets[key] = list = new List<Vector3>();
                list.Add(new Vector3(p.x, p.z, r));
            }
        }
    }

    /// <summary>Distance from any point to the nearest path centreline sample (all paths), bucketed.</summary>
    public class CentrelineIndex
    {
        const float Cell = 2f;
        readonly Dictionary<long, List<Vector2>> buckets = new Dictionary<long, List<Vector2>>();

        public CentrelineIndex() { }

        public CentrelineIndex(PathSectionSampler sampler)
        {
            foreach (var path in sampler.Paths) Add(path);
        }

        public void Add(List<PathSample> path)
        {
            foreach (PathSample p in path)
            {
                long key = PathSectionSampler.Key(Mathf.FloorToInt(p.position.x / Cell), Mathf.FloorToInt(p.position.z / Cell));
                List<Vector2> list;
                if (!buckets.TryGetValue(key, out list)) buckets[key] = list = new List<Vector2>();
                list.Add(new Vector2(p.position.x, p.position.z));
            }
        }

        /// <summary>Distance (m), capped at maxDistance.</summary>
        public float Distance(float x, float z, float maxDistance)
        {
            int span = Mathf.CeilToInt(maxDistance / Cell);
            int bx = Mathf.FloorToInt(x / Cell), bz = Mathf.FloorToInt(z / Cell);
            float best = maxDistance * maxDistance;
            for (int dz = -span; dz <= span; dz++)
                for (int dx = -span; dx <= span; dx++)
                {
                    List<Vector2> list;
                    if (!buckets.TryGetValue(PathSectionSampler.Key(bx + dx, bz + dz), out list)) continue;
                    foreach (Vector2 p in list)
                    {
                        float ex = p.x - x, ez = p.y - z, d = ex * ex + ez * ez;
                        if (d < best) best = d;
                    }
                }
            return Mathf.Sqrt(best);
        }
    }
}
