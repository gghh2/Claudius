using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Water
{
    /// <summary>
    /// Removes terrain trees and detail grass in a thin band around each waterfall sheet, so
    /// no fern or bush shows through the falling water. Works from the sheet mesh vertices:
    /// anything within <see cref="Radius"/> horizontally and <see cref="HeightTolerance"/>
    /// vertically of a vertex goes. Re-run after any vegetation regeneration (it rewrites
    /// all terrain trees and details). No Undo: a snapshot of every TerrainData is too heavy.
    /// </summary>
    public static class WaterfallVegetationClearer
    {
        public const float Radius = 2.5f;
        public const float HeightTolerance = 4f;
        const float Cell = 2f; // spatial hash cell (m), must be >= Radius / 2

        public static string Clear()
        {
            GameObject root = GameObject.Find(WaterfallBuilder.RootName);
            if (root == null) return "[Water] No '" + WaterfallBuilder.RootName + "' object in the scene.";

            var hash = new Dictionary<long, List<Vector3>>();
            var falls = new List<List<Vector3>>();
            foreach (Transform group in root.transform)
            {
                Transform sheet = group.Find("Fall/" + WaterfallAssets.SheetChild);
                if (sheet == null) continue;
                var points = new List<Vector3>();
                foreach (MeshFilter filter in sheet.GetComponentsInChildren<MeshFilter>())
                {
                    if (filter.sharedMesh == null) continue;
                    foreach (Vector3 v in filter.sharedMesh.vertices) points.Add(filter.transform.TransformPoint(v));
                }
                falls.Add(points);
                foreach (Vector3 p in points)
                {
                    long key = Key(Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.z / Cell));
                    if (!hash.TryGetValue(key, out List<Vector3> list)) hash[key] = list = new List<Vector3>();
                    list.Add(p);
                }
            }

            int trees = 0, details = 0;
            foreach (Terrain terrain in Terrain.activeTerrains)
            {
                TerrainData data = terrain.terrainData;
                Vector3 origin = terrain.transform.position, size = data.size;
                bool dirty = false;

                TreeInstance[] all = data.treeInstances;
                var keep = new List<TreeInstance>(all.Length);
                foreach (TreeInstance tree in all)
                {
                    if (Near(hash, Vector3.Scale(tree.position, size) + origin)) trees++;
                    else keep.Add(tree);
                }
                if (keep.Count != all.Length) { data.SetTreeInstances(keep.ToArray(), true); dirty = true; }

                int layers = data.detailPrototypes.Length;
                if (layers > 0)
                    foreach (List<Vector3> points in falls)
                    {
                        int changed = ClearDetails(terrain, points, hash, layers);
                        details += changed;
                        dirty |= changed > 0;
                    }
                if (dirty) EditorUtility.SetDirty(data);
            }
            return "[Water] Vegetation cleared behind " + falls.Count + " fall(s): " + trees + " tree(s), "
                 + details + " detail value(s). Save the scene.";
        }

        static int ClearDetails(Terrain terrain, List<Vector3> points, Dictionary<long, List<Vector3>> hash, int layers)
        {
            TerrainData data = terrain.terrainData;
            Vector3 origin = terrain.transform.position, size = data.size;
            int res = data.detailResolution;

            float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
            bool any = false;
            foreach (Vector3 p in points)
            {
                if (p.x < origin.x - Radius || p.x > origin.x + size.x + Radius ||
                    p.z < origin.z - Radius || p.z > origin.z + size.z + Radius) continue;
                any = true;
                minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x);
                minZ = Mathf.Min(minZ, p.z); maxZ = Mathf.Max(maxZ, p.z);
            }
            if (!any) return 0;

            int x0 = Mathf.Clamp(Mathf.FloorToInt((minX - Radius - origin.x) / size.x * res), 0, res - 1);
            int x1 = Mathf.Clamp(Mathf.CeilToInt((maxX + Radius - origin.x) / size.x * res), 0, res - 1);
            int z0 = Mathf.Clamp(Mathf.FloorToInt((minZ - Radius - origin.z) / size.z * res), 0, res - 1);
            int z1 = Mathf.Clamp(Mathf.CeilToInt((maxZ + Radius - origin.z) / size.z * res), 0, res - 1);
            int w = x1 - x0 + 1, h = z1 - z0 + 1;

            var mask = new bool[h, w];
            bool anyCell = false;
            for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++)
                {
                    float wx = origin.x + (x0 + x + 0.5f) / res * size.x;
                    float wz = origin.z + (z0 + z + 0.5f) / res * size.z;
                    float wy = terrain.SampleHeight(new Vector3(wx, 0f, wz)) + origin.y;
                    if (Near(hash, new Vector3(wx, wy, wz))) { mask[z, x] = true; anyCell = true; }
                }
            if (!anyCell) return 0;

            int changed = 0;
            for (int layer = 0; layer < layers; layer++)
            {
                int[,] map = data.GetDetailLayer(x0, z0, w, h, layer);
                bool layerChanged = false;
                for (int z = 0; z < h; z++)
                    for (int x = 0; x < w; x++)
                        if (mask[z, x] && map[z, x] != 0) { map[z, x] = 0; layerChanged = true; changed++; }
                if (layerChanged) data.SetDetailLayer(x0, z0, layer, map);
            }
            return changed;
        }

        static bool Near(Dictionary<long, List<Vector3>> hash, Vector3 w)
        {
            int cx = Mathf.FloorToInt(w.x / Cell), cz = Mathf.FloorToInt(w.z / Cell);
            for (int dx = -2; dx <= 2; dx++)
                for (int dz = -2; dz <= 2; dz++)
                {
                    if (!hash.TryGetValue(Key(cx + dx, cz + dz), out List<Vector3> list)) continue;
                    foreach (Vector3 p in list)
                    {
                        float ex = p.x - w.x, ez = p.z - w.z;
                        if (ex * ex + ez * ez < Radius * Radius && Mathf.Abs(p.y - w.y) < HeightTolerance) return true;
                    }
                }
            return false;
        }

        static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;
    }
}
