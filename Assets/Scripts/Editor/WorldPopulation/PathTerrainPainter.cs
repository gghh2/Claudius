using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// Puts the planned paths on the terrain tiles: levels the cross-slope under
    /// them (towards the smoothed centerline height), paints the path layer with
    /// soft irregular borders, removes trees and grass along them. Each sample is
    /// computed from world positions only, so tile borders match. Undo recorded.
    /// Fords (centerline under water) are painted but not reshaped; hand-placed
    /// content (protected areas) is never lifted or buried.
    /// </summary>
    public static class PathTerrainPainter
    {
        const float NoiseScale = 0.18f;
        const float ProtectedFade = 8f;     // metres over which reshaping fades in, away from protected content
        const float BucketSize = 8f;
        const float ShoulderRun = 2.5f;     // horizontal metres of shoulder per metre of cut / fill (~22 deg banks)

        public static string Apply(IEnumerable<Terrain> terrains, List<PathPlan> paths, WorldPopulationSettings s,
                                   float waterLevel, ProtectedAreaMap protectedAreas, bool recordUndo = true,
                                   float keepTreesTallerThan = float.PositiveInfinity)
        {
            var points = new List<Vector3>();
            foreach (PathPlan p in paths) points.AddRange(p.Points);
            if (points.Count == 0) return "no path";

            float half = s.pathWidthMeters * 0.5f;
            float reach = half + Mathf.Max(s.pathFlattenBlend, s.pathEdgeSoftness + s.pathEdgeNoise) + s.pathClearMargin + 1f;
            int tiles = 0, trees = 0;
            foreach (Terrain t in terrains)
            {
                Rect tile = SceneTerrainHeightField.TileRect(t);
                var near = new List<Vector3>();
                foreach (Vector3 p in points)
                    if (p.x > tile.xMin - reach && p.x < tile.xMax + reach && p.z > tile.yMin - reach && p.z < tile.yMax + reach) near.Add(p);
                if (near.Count == 0) continue;

                TerrainData data = t.terrainData;
                // Extend Network passes false: terrain-wide Undo snapshots of every tile are too heavy for the editor.
                if (recordUndo) TerrainEditing.RecordUndo(data);
                if (s.pathFlattenStrength > 0f) Level(t, near, s, half, waterLevel, protectedAreas);
                Paint(t, near, s, half);
                trees += ClearVegetation(t, near, half + s.pathClearMargin, keepTreesTallerThan);
                EditorUtility.SetDirty(data);
                tiles++;
            }
            return $"{paths.Count} path(s) on {tiles} tile(s), {trees} terrain trees removed";
        }

        /// <summary>
        /// For every sample of a map within radius of the points: distance to the
        /// nearest point and that point's index. Returns the touched index rectangle.
        /// </summary>
        static bool Nearest(Terrain t, List<Vector3> pts, float radius, int resolution, int cellsPerSide, bool cellCenters,
                            out RectInt box, out float[] distance, out int[] nearest)
        {
            Rect tile = SceneTerrainHeightField.TileRect(t);
            float sx = tile.width / cellsPerSide, sz = tile.height / cellsPerSide, offset = cellCenters ? 0.5f : 0f;
            distance = new float[resolution * resolution];
            nearest = new int[resolution * resolution];
            for (int i = 0; i < distance.Length; i++) distance[i] = float.PositiveInfinity;
            int minX = resolution, minZ = resolution, maxX = -1, maxZ = -1;

            for (int k = 0; k < pts.Count; k++)
            {
                Vector3 p = pts[k];
                int x0 = Mathf.Max(0, Mathf.FloorToInt((p.x - radius - tile.xMin) / sx - offset));
                int x1 = Mathf.Min(resolution - 1, Mathf.CeilToInt((p.x + radius - tile.xMin) / sx - offset));
                int z0 = Mathf.Max(0, Mathf.FloorToInt((p.z - radius - tile.yMin) / sz - offset));
                int z1 = Mathf.Min(resolution - 1, Mathf.CeilToInt((p.z + radius - tile.yMin) / sz - offset));
                for (int z = z0; z <= z1; z++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = tile.xMin + (x + offset) * sx - p.x, dz = tile.yMin + (z + offset) * sz - p.z;
                        float d = Mathf.Sqrt(dx * dx + dz * dz);
                        int i = z * resolution + x;
                        if (d >= radius || d >= distance[i]) continue;
                        distance[i] = d;
                        nearest[i] = k;
                        if (x < minX) minX = x; if (x > maxX) maxX = x;
                        if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
                    }
            }
            box = maxX < 0 ? default(RectInt) : new RectInt(minX, minZ, maxX - minX + 1, maxZ - minZ + 1);
            return maxX >= 0;
        }

        static void Level(Terrain t, List<Vector3> pts, WorldPopulationSettings s, float half, float waterLevel, ProtectedAreaMap protectedAreas)
        {
            TerrainData data = t.terrainData;
            int res = data.heightmapResolution;
            // Shoulders widen with the cut / fill depth: no trench walls, no narrow embankment.
            float radius = half + 0.5f + Mathf.Max(s.pathFlattenBlend, s.pathMaxHeightChange * ShoulderRun);
            RectInt box; float[] dist; int[] nearest;
            if (!Nearest(t, pts, radius, res, res - 1, false, out box, out dist, out nearest)) return;

            Vector3 origin = t.transform.position, size = data.size;
            float[,] heights = data.GetHeights(box.x, box.y, box.width, box.height);
            for (int z = 0; z < box.height; z++)
                for (int x = 0; x < box.width; x++)
                {
                    int i = (box.y + z) * res + box.x + x;
                    float d = dist[i];
                    if (float.IsPositiveInfinity(d)) continue;
                    if (pts[nearest[i]].y < waterLevel + 0.3f) continue;   // ford: leave the river bed alone

                    float wx = origin.x + (box.x + x) / (float)(res - 1) * size.x;
                    float wz = origin.z + (box.y + z) / (float)(res - 1) * size.z;
                    float target = SegmentHeight(pts, nearest[i], wx, wz, s.pathSampleSpacing * 2.5f);
                    float h = origin.y + heights[z, x] * size.y;
                    float delta = Mathf.Clamp(target - h, -s.pathMaxHeightChange, s.pathMaxHeightChange);
                    float shoulderEnd = half + 0.5f + Mathf.Max(s.pathFlattenBlend, Mathf.Abs(delta) * ShoulderRun);
                    float w = d <= half + 0.5f ? 1f : SmoothFade(d, half + 0.5f, shoulderEnd);
                    w *= s.pathFlattenStrength * Mathf.Clamp01((protectedAreas.DistanceAt(wx, wz) - 2f) / ProtectedFade);
                    if (w <= 0f) continue;

                    heights[z, x] = Mathf.Clamp01((h + delta * w - origin.y) / size.y);
                }
            data.SetHeights(box.x, box.y, heights);
        }

        /// <summary>
        /// Height of the path under (x, z), interpolated on the segment before or after the nearest point:
        /// the nearest point alone gives a stair of ledges across the path on slopes. Neighbours farther than
        /// maxGap belong to another path (the list concatenates them) and are ignored.
        /// </summary>
        static float SegmentHeight(List<Vector3> pts, int k, float x, float z, float maxGap)
        {
            Vector3 p = pts[k];
            float best = float.MaxValue, height = p.y;
            for (int side = -1; side <= 1; side += 2)
            {
                int j = k + side;
                if (j < 0 || j >= pts.Count) continue;
                Vector3 q = pts[j];
                float ex = q.x - p.x, ez = q.z - p.z, len2 = ex * ex + ez * ez;
                if (len2 < 1e-6f || len2 > maxGap * maxGap) continue;
                float u = Mathf.Clamp01(((x - p.x) * ex + (z - p.z) * ez) / len2);
                float fx = p.x + ex * u - x, fz = p.z + ez * u - z, d2 = fx * fx + fz * fz;
                if (d2 < best) { best = d2; height = Mathf.Lerp(p.y, q.y, u); }
            }
            return height;
        }

        static void Paint(Terrain t, List<Vector3> pts, WorldPopulationSettings s, float half)
        {
            TerrainData data = t.terrainData;
            int layer = s.pathLayerOverride != null
                ? TerrainEditing.EnsureLayer(data, s.pathLayerOverride)
                : TerrainEditing.LayerIndex(data, s.pathTerrainLayer);
            if (layer < 0) return;

            int res = data.alphamapResolution;
            float outer = half + s.pathEdgeSoftness + s.pathEdgeNoise;
            RectInt box; float[] dist; int[] nearest;
            if (!Nearest(t, pts, outer, res, res - 1, false, out box, out dist, out nearest)) return;

            Vector3 origin = t.transform.position, size = data.size;
            float[,,] maps = data.GetAlphamaps(box.x, box.y, box.width, box.height);
            int layers = maps.GetLength(2);
            for (int z = 0; z < box.height; z++)
                for (int x = 0; x < box.width; x++)
                {
                    float d = dist[(box.y + z) * res + box.x + x];
                    if (float.IsPositiveInfinity(d)) continue;
                    float wx = origin.x + (box.x + x) / (float)(res - 1) * size.x;
                    float wz = origin.z + (box.y + z) / (float)(res - 1) * size.z;
                    float noise = (Mathf.PerlinNoise(wx * NoiseScale, wz * NoiseScale) * 2f - 1f) * s.pathEdgeNoise;
                    float w = SmoothFade(d + noise, half - s.pathEdgeSoftness, half + s.pathEdgeSoftness) * s.pathOpacity;
                    if (w <= 0f) continue;
                    for (int l = 0; l < layers; l++) maps[z, x, l] *= 1f - w;
                    maps[z, x, layer] += w;
                }
            data.SetAlphamaps(box.x, box.y, maps);
        }

        /// <param name="keepTallerThan">Trees taller than this (m) are kept (game trails wind around the big trunks).</param>
        static int ClearVegetation(Terrain t, List<Vector3> pts, float radius, float keepTallerThan)
        {
            TerrainData data = t.terrainData;
            Vector3 origin = t.transform.position, size = data.size;
            var protoHeight = new float[data.treePrototypes.Length];
            if (!float.IsPositiveInfinity(keepTallerThan))
                for (int i = 0; i < protoHeight.Length; i++)
                    protoHeight[i] = Claudius.EditorTools.Paths.PathSectionSampler.PrefabHeight(data.treePrototypes[i].prefab);

            // Trees: spatial buckets of the path points.
            var buckets = new Dictionary<long, List<Vector3>>();
            foreach (Vector3 p in pts)
            {
                long key = Key(Mathf.FloorToInt(p.x / BucketSize), Mathf.FloorToInt(p.z / BucketSize));
                List<Vector3> list;
                if (!buckets.TryGetValue(key, out list)) buckets[key] = list = new List<Vector3>();
                list.Add(p);
            }
            TreeInstance[] trees = data.treeInstances;
            var kept = new List<TreeInstance>(trees.Length);
            int span = Mathf.CeilToInt(radius / BucketSize);
            foreach (TreeInstance tree in trees)
            {
                float wx = origin.x + tree.position.x * size.x, wz = origin.z + tree.position.z * size.z;
                int pi = tree.prototypeIndex;
                bool tall = pi >= 0 && pi < protoHeight.Length && protoHeight[pi] * tree.heightScale > keepTallerThan;
                if (!tall && NearAny(buckets, wx, wz, radius, span)) continue;
                kept.Add(tree);
            }
            int removed = trees.Length - kept.Count;
            if (removed > 0) data.SetTreeInstances(kept.ToArray(), true);

            // Detail grass.
            int res = data.detailResolution;
            RectInt box; float[] dist; int[] nearest;
            if (res > 0 && Nearest(t, pts, radius, res, res, true, out box, out dist, out nearest))
                for (int layer = 0; layer < data.detailPrototypes.Length; layer++)
                {
                    int[,] map = data.GetDetailLayer(box.x, box.y, box.width, box.height, layer);
                    bool changed = false;
                    for (int z = 0; z < box.height; z++)
                        for (int x = 0; x < box.width; x++)
                        {
                            if (map[z, x] == 0 || float.IsPositiveInfinity(dist[(box.y + z) * res + box.x + x])) continue;
                            map[z, x] = 0;
                            changed = true;
                        }
                    if (changed) data.SetDetailLayer(box.x, box.y, layer, map);
                }
            return removed;
        }

        static bool NearAny(Dictionary<long, List<Vector3>> buckets, float x, float z, float radius, int span)
        {
            int bx = Mathf.FloorToInt(x / BucketSize), bz = Mathf.FloorToInt(z / BucketSize);
            float r2 = radius * radius;
            for (int dz = -span; dz <= span; dz++)
                for (int dx = -span; dx <= span; dx++)
                {
                    List<Vector3> list;
                    if (!buckets.TryGetValue(Key(bx + dx, bz + dz), out list)) continue;
                    foreach (Vector3 p in list)
                    {
                        float ex = p.x - x, ez = p.z - z;
                        if (ex * ex + ez * ez < r2) return true;
                    }
                }
            return false;
        }

        static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;

        /// <summary>1 at from, smooth fall to 0 at to.</summary>
        static float SmoothFade(float d, float from, float to)
        {
            float s = 1f - Mathf.Clamp01((d - from) / Mathf.Max(0.001f, to - from));
            return s * s * (3f - 2f * s);
        }
    }
}
