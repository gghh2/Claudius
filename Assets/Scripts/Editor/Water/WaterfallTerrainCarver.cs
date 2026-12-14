using System.Collections.Generic;
using Claudius.EditorTools.WorldPopulation;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Water
{
    /// <summary>
    /// Terrain edits around a waterfall, only ever lowering the ground and never
    /// within a few metres of a protected area (villages, paths, props):
    /// a plunge-pool bowl at the foot, a shallow outflow channel to the lake /
    /// river, a small notch on the lip. Every edited patch is saved first in a
    /// <see cref="WaterfallHeightsBackup"/> asset so it can be restored.
    /// </summary>
    public static class WaterfallTerrainCarver
    {
        public const string BackupPath = "Assets/Terrain/Backup_BeforeWaterfalls.asset";
        const float ProtectedMargin = 4f;
        const float Epsilon = 4e-5f; // heights are stored on 16 bits (1/65535 ~ 1.5e-5)

        public static void Carve(WaterfallSite site, SceneTerrainHeightField field, float waterLevel,
                                 ProtectedAreaMap protectedMap, WaterfallHeightsBackup backup)
        {
            float poolDepth = site.Big ? 4f : 2.2f;
            float blend = site.Big ? 6f : 3.5f;
            float channelHalf = site.Big ? 4.5f : 2f;
            float notchHalf = Mathf.Max(1.5f, site.Width * 0.35f);
            float notchDepth = site.Big ? 2.2f : 1.1f;
            Vector3 lip = site.Lip;

            // world rectangle covering everything edited for this site
            var points = new List<Vector3>(site.Outflow) { site.PoolCenter, lip, lip - site.Dir * 8f };
            float pad = Mathf.Max(site.PoolRadius + blend, channelHalf + blend, notchHalf + 3f) + 2f;
            Rect rect = Bounds(points, pad);

            float lipHeight = lip.y;
            System.Func<float, float, float, float> target = (x, z, h) =>
            {
                if (protectedMap.DistanceAt(x, z) < ProtectedMargin) return h;
                float result = h;

                // plunge pool: bowl under the water, blended to the banks
                float r = Dist(x, z, site.PoolCenter);
                // never dig into the cliff behind the foot (that would cut the face and the lip away)
                float beyondFoot = (x - site.Foot.x) * site.Dir.x + (z - site.Foot.z) * site.Dir.z;
                if (r < site.PoolRadius + blend && beyondFoot > -1.5f)
                {
                    float bowl;
                    if (r < site.PoolRadius)
                    {
                        float k = r / site.PoolRadius;
                        bowl = waterLevel - poolDepth * (1f - k * k) - 0.4f;
                    }
                    else
                    {
                        float t = Smooth((r - site.PoolRadius) / blend);
                        bowl = Mathf.Lerp(waterLevel - 0.4f, h, t);
                    }
                    result = Mathf.Min(result, bowl);
                }

                // outflow channel, shallow (rapids)
                float dc = DistToPolyline(x, z, site.Outflow);
                if (dc < channelHalf + blend)
                {
                    float bed = waterLevel - 1.1f;
                    float t = Smooth(Mathf.Max(0f, dc - channelHalf) / blend);
                    result = Mathf.Min(result, Mathf.Lerp(bed, h, t));
                }

                // notch on the lip: a short channel bringing the water over the edge
                float along = (x - lip.x) * site.Dir.x + (z - lip.z) * site.Dir.z;
                float across = Mathf.Abs((x - lip.x) * site.Side.x + (z - lip.z) * site.Side.z);
                if (along > -8f && along < 1.5f && across < notchHalf + 2f && h > lipHeight - notchDepth - 6f)
                {
                    float t = Smooth(Mathf.Max(0f, across - notchHalf) / 2f);
                    float fadeBack = Smooth(Mathf.Clamp01((-along - 5f) / 3f));
                    float bed = lipHeight - notchDepth * (1f - fadeBack);
                    result = Mathf.Min(result, Mathf.Lerp(bed, h, t));
                }
                return result;
            };

            foreach (Terrain t in field.Terrains)
                ApplyPatch(t, rect, target, backup);
        }

        static void ApplyPatch(Terrain t, Rect rect, System.Func<float, float, float, float> target, WaterfallHeightsBackup backup)
        {
            TerrainData data = t.terrainData;
            int res = data.heightmapResolution;
            RectInt cells;
            if (!TerrainEditing.Patch(t, rect, res, res - 1, out cells)) return;

            Vector3 origin = t.transform.position, size = data.size;
            float[,] heights = data.GetHeights(cells.x, cells.y, cells.width, cells.height);
            var original = Flatten(heights);
            bool changed = false;
            for (int z = 0; z < cells.height; z++)
                for (int x = 0; x < cells.width; x++)
                {
                    float wx = origin.x + (float)(cells.x + x) / (res - 1) * size.x;
                    float wz = origin.z + (float)(cells.y + z) / (res - 1) * size.z;
                    float h = heights[z, x] * size.y + origin.y;
                    float nh = target(wx, wz, h);
                    if (nh >= h - 0.001f) continue;
                    heights[z, x] = Mathf.Clamp01((nh - origin.y) / size.y);
                    changed = true;
                }
            if (!changed) return;

            Undo.RegisterCompleteObjectUndo(data, "Place waterfalls");
            data.SetHeights(cells.x, cells.y, heights);
            EditorUtility.SetDirty(data);
            backup.patches.Add(new WaterfallHeightsBackup.Patch
            {
                terrainDataGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(data)),
                x = cells.x, y = cells.y, width = cells.width, height = cells.height,
                original = original,
                carved = Flatten(data.GetHeights(cells.x, cells.y, cells.width, cells.height)), // as stored (16-bit)
            });
        }

        // ------------------------------------------------------------------ backup

        public static WaterfallHeightsBackup LoadBackup() => AssetDatabase.LoadAssetAtPath<WaterfallHeightsBackup>(BackupPath);

        public static WaterfallHeightsBackup CreateBackup()
        {
            var b = ScriptableObject.CreateInstance<WaterfallHeightsBackup>();
            AssetDatabase.CreateAsset(b, BackupPath);
            return b;
        }

        /// <summary>
        /// Puts the original heights back, newest patch first. A patch whose heights
        /// were changed since (another tool re-ran) is skipped. Deletes the backup asset.
        /// Returns (restored, skipped).
        /// </summary>
        public static Vector2Int Restore()
        {
            WaterfallHeightsBackup backup = LoadBackup();
            if (backup == null) return Vector2Int.zero;
            int restored = 0, skipped = 0;
            for (int i = backup.patches.Count - 1; i >= 0; i--)
            {
                WaterfallHeightsBackup.Patch p = backup.patches[i];
                var data = AssetDatabase.LoadAssetAtPath<TerrainData>(AssetDatabase.GUIDToAssetPath(p.terrainDataGuid));
                if (data == null) { skipped++; continue; }
                float[,] current = data.GetHeights(p.x, p.y, p.width, p.height);
                if (!Same(current, p.carved)) { skipped++; continue; }
                Undo.RegisterCompleteObjectUndo(data, "Restore heights before waterfalls");
                data.SetHeights(p.x, p.y, Unflatten(p.original, p.width, p.height));
                EditorUtility.SetDirty(data);
                restored++;
            }
            AssetDatabase.DeleteAsset(BackupPath);
            AssetDatabase.SaveAssets();
            return new Vector2Int(restored, skipped);
        }

        // ------------------------------------------------------------------ helpers

        static float Smooth(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        static float Dist(float x, float z, Vector3 p)
        {
            float dx = x - p.x, dz = z - p.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        static float DistToPolyline(float x, float z, List<Vector3> pts)
        {
            if (pts == null || pts.Count == 0) return float.MaxValue;
            if (pts.Count == 1) return Dist(x, z, pts[0]);
            float best = float.MaxValue;
            var p = new Vector2(x, z);
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                var a = new Vector2(pts[i].x, pts[i].z);
                var b = new Vector2(pts[i + 1].x, pts[i + 1].z);
                Vector2 ab = b - a;
                float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-6f));
                best = Mathf.Min(best, Vector2.Distance(p, a + ab * t));
            }
            return best;
        }

        static Rect Bounds(List<Vector3> points, float pad)
        {
            float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
            foreach (Vector3 p in points)
            {
                x0 = Mathf.Min(x0, p.x); z0 = Mathf.Min(z0, p.z);
                x1 = Mathf.Max(x1, p.x); z1 = Mathf.Max(z1, p.z);
            }
            return Rect.MinMaxRect(x0 - pad, z0 - pad, x1 + pad, z1 + pad);
        }

        static float[] Flatten(float[,] h)
        {
            int rows = h.GetLength(0), cols = h.GetLength(1);
            var a = new float[rows * cols];
            for (int z = 0; z < rows; z++)
                for (int x = 0; x < cols; x++)
                    a[z * cols + x] = h[z, x];
            return a;
        }

        static float[,] Unflatten(float[] a, int width, int height)
        {
            var h = new float[height, width];
            for (int z = 0; z < height; z++)
                for (int x = 0; x < width; x++)
                    h[z, x] = a[z * width + x];
            return h;
        }

        static bool Same(float[,] current, float[] carved)
        {
            int rows = current.GetLength(0), cols = current.GetLength(1);
            if (carved == null || carved.Length != rows * cols) return false;
            for (int z = 0; z < rows; z++)
                for (int x = 0; x < cols; x++)
                    if (Mathf.Abs(current[z, x] - carved[z * cols + x]) > Epsilon) return false;
            return true;
        }
    }
}
