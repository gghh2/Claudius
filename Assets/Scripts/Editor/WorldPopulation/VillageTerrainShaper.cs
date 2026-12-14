using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// Terrain work under a village, on every tile the village touches:
    /// flattening with a smooth ramp, removal of trees / grass in the footprint,
    /// and painting of the square and paths. Each change depends only on the world
    /// position, so the shared border samples of two tiles stay identical.
    /// All changes are recorded for Undo.
    /// </summary>
    public static class VillageTerrainShaper
    {
        const float VegetationMargin = 4f;   // trees / grass removed a bit beyond the footprint

        /// <param name="recordUndo">false for tools that must not snapshot whole tiles (NPCHomePlacer).</param>
        public static void Flatten(IEnumerable<Terrain> terrains, Vector3 center, float radius, float blend, float targetHeight,
            bool recordUndo = true)
        {
            float outer = radius + blend;
            foreach (Terrain t in terrains)
            {
                TerrainData data = t.terrainData;
                RectInt cells;
                if (!Patch(t, center, outer, data.heightmapResolution, data.heightmapResolution - 1, out cells)) continue;

                if (recordUndo) TerrainEditing.RecordUndo(data);
                Vector3 origin = t.transform.position, size = data.size;
                int last = data.heightmapResolution - 1;
                float[,] heights = data.GetHeights(cells.x, cells.y, cells.width, cells.height);
                float target = Mathf.Clamp01((targetHeight - origin.y) / size.y);
                for (int z = 0; z < cells.height; z++)
                    for (int x = 0; x < cells.width; x++)
                    {
                        float wx = origin.x + (cells.x + x) / (float)last * size.x;
                        float wz = origin.z + (cells.y + z) / (float)last * size.z;
                        float w = Weight(Distance(center, wx, wz), radius, blend);
                        if (w > 0f) heights[z, x] = Mathf.Lerp(heights[z, x], target, w);
                    }
                data.SetHeights(cells.x, cells.y, heights);
                EditorUtility.SetDirty(data);
            }
        }

        /// <summary>Removes terrain trees and detail grass inside the radius.</summary>
        public static int ClearVegetation(IEnumerable<Terrain> terrains, Vector3 center, float radius)
        {
            float r = radius + VegetationMargin;
            int removedTrees = 0;
            foreach (Terrain t in terrains)
            {
                TerrainData data = t.terrainData;
                Vector3 origin = t.transform.position, size = data.size;
                if (!Overlaps(t, center, r)) continue;
                TerrainEditing.RecordUndo(data);

                TreeInstance[] trees = data.treeInstances;
                var kept = new List<TreeInstance>(trees.Length);
                foreach (TreeInstance tree in trees)
                {
                    float wx = origin.x + tree.position.x * size.x, wz = origin.z + tree.position.z * size.z;
                    if (Distance(center, wx, wz) < r) removedTrees++;
                    else kept.Add(tree);
                }
                if (kept.Count != trees.Length) data.SetTreeInstances(kept.ToArray(), true);

                int res = data.detailResolution;
                RectInt cells;
                if (res > 0 && Patch(t, center, r, res, res, out cells))
                    for (int layer = 0; layer < data.detailPrototypes.Length; layer++)
                    {
                        int[,] map = data.GetDetailLayer(cells.x, cells.y, cells.width, cells.height, layer);
                        bool changed = false;
                        for (int z = 0; z < cells.height; z++)
                            for (int x = 0; x < cells.width; x++)
                            {
                                if (map[z, x] == 0) continue;
                                float wx = origin.x + (cells.x + x + 0.5f) / res * size.x;
                                float wz = origin.z + (cells.y + z + 0.5f) / res * size.z;
                                if (Distance(center, wx, wz) >= r) continue;
                                map[z, x] = 0;
                                changed = true;
                            }
                        if (changed) data.SetDetailLayer(cells.x, cells.y, layer, map);
                    }
                EditorUtility.SetDirty(data);
            }
            return removedTrees;
        }

        /// <summary>
        /// Paints layerName on the square (disc) and on paths (segments from the
        /// square edge to each building). Tiles without that layer are left alone.
        /// </summary>
        public static void PaintGround(IEnumerable<Terrain> terrains, Vector3 center, float plazaRadius,
                                       IList<Vector3> pathEnds, float pathWidth, float reach, string layerName)
        {
            if (string.IsNullOrEmpty(layerName)) return;
            foreach (Terrain t in terrains)
            {
                TerrainData data = t.terrainData;
                int layer = TerrainEditing.LayerIndex(data, layerName);
                RectInt cells;
                if (layer < 0 || !Patch(t, center, reach, data.alphamapResolution, data.alphamapResolution - 1, out cells)) continue;

                TerrainEditing.RecordUndo(data);
                Vector3 origin = t.transform.position, size = data.size;
                int last = data.alphamapResolution - 1;
                float[,,] maps = data.GetAlphamaps(cells.x, cells.y, cells.width, cells.height);
                int layers = maps.GetLength(2);
                for (int z = 0; z < cells.height; z++)
                    for (int x = 0; x < cells.width; x++)
                    {
                        var p = new Vector2(origin.x + (cells.x + x) / (float)last * size.x, origin.z + (cells.y + z) / (float)last * size.z);
                        float w = GroundWeight(p, center, plazaRadius, pathEnds, pathWidth);
                        if (w <= 0f) continue;
                        for (int l = 0; l < layers; l++) maps[z, x, l] *= 1f - w;
                        maps[z, x, layer] += w;
                    }
                data.SetAlphamaps(cells.x, cells.y, maps);
                EditorUtility.SetDirty(data);
            }
        }

        static float GroundWeight(Vector2 p, Vector3 center, float plazaRadius, IList<Vector3> pathEnds, float pathWidth)
        {
            var c = new Vector2(center.x, center.z);
            float plaza = 1f - Mathf.Clamp01((Vector2.Distance(p, c) - plazaRadius) / 3f);
            float path = 0f;
            foreach (Vector3 end in pathEnds)
            {
                float d = DistanceToSegment(p, c, new Vector2(end.x, end.z));
                path = Mathf.Max(path, 1f - Mathf.Clamp01((d - pathWidth * 0.5f) / 1.5f));
            }
            return Mathf.Clamp01(Mathf.Max(plaza, path * 0.85f));
        }

        static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(0.0001f, ab.sqrMagnitude));
            return Vector2.Distance(p, a + ab * t);
        }

        /// <summary>1 inside the radius, smooth fall to 0 across the blend width.</summary>
        static float Weight(float distance, float radius, float blend)
        {
            if (distance <= radius) return 1f;
            float s = 1f - Mathf.Clamp01((distance - radius) / blend);
            return s * s * (3f - 2f * s);
        }

        static float Distance(Vector3 center, float x, float z)
        {
            float dx = x - center.x, dz = z - center.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        static bool Overlaps(Terrain t, Vector3 center, float r) => TerrainEditing.Overlaps(t, TerrainEditing.Square(center, r));

        static bool Patch(Terrain t, Vector3 center, float r, int resolution, int cellsPerSide, out RectInt cells) =>
            TerrainEditing.Patch(t, TerrainEditing.Square(center, r), resolution, cellsPerSide, out cells);
    }
}
