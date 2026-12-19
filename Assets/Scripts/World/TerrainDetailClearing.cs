using UnityEngine;

/// <summary>
/// Takes the terrain details (grass, ferns) off a rectangle of the ground at run time, for a thing standing there
/// that the editor painters did not know (the passers' tent, BUG-20261217-224553: grass grew through its berths).
/// Only the run-time copy of the tile is changed (<see cref="TerrainRuntimeData"/>): the TerrainData asset is never
/// written. The copy is made only when there is something to clear.
/// </summary>
public static class TerrainDetailClearing
{
    /// <summary>
    /// Clears every detail layer on <paramref name="local"/> (x, z in <paramref name="frame"/>'s space, its height
    /// ignored): every detail cell that overlaps it (a cell's plants are scattered over the whole cell), so up to half a
    /// cell more around it. <paramref name="user"/> becomes a user of the copy (<see cref="TerrainRuntimeData.Release"/> it when
    /// destroyed, only if the result is above 0). Returns the number of cells cleared (all layers).
    /// </summary>
    public static int ClearRect(object user, Transform frame, Rect local)
    {
        if (frame == null || local.width <= 0f || local.height <= 0f) return 0;
        float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
        for (int c = 0; c < 4; c++)
        {
            Vector3 w = frame.TransformPoint(new Vector3((c & 1) == 0 ? local.xMin : local.xMax, 0f, (c & 2) == 0 ? local.yMin : local.yMax));
            minX = Mathf.Min(minX, w.x); maxX = Mathf.Max(maxX, w.x);
            minZ = Mathf.Min(minZ, w.z); maxZ = Mathf.Max(maxZ, w.z);
        }
        Matrix4x4 toLocal = frame.worldToLocalMatrix;
        float frameY = frame.position.y;
        int total = 0;
        foreach (Terrain terrain in Terrain.activeTerrains)
        {
            if (terrain == null) continue;
            TerrainData data = terrain.terrainData;
            if (data == null) continue;
            int layers = data.detailPrototypes.Length;
            int res = data.detailResolution;
            if (layers == 0 || res <= 0) continue;
            Vector3 o = terrain.transform.position, size = data.size;
            if (maxX < o.x || minX > o.x + size.x || maxZ < o.z || minZ > o.z + size.z) continue;

            int x0 = Mathf.Clamp(Mathf.FloorToInt((minX - o.x) / size.x * res) - 1, 0, res - 1);
            int x1 = Mathf.Clamp(Mathf.CeilToInt((maxX - o.x) / size.x * res) + 1, 0, res - 1);
            int z0 = Mathf.Clamp(Mathf.FloorToInt((minZ - o.z) / size.z * res) - 1, 0, res - 1);
            int z1 = Mathf.Clamp(Mathf.CeilToInt((maxZ - o.z) / size.z * res) + 1, 0, res - 1);
            int w = x1 - x0 + 1, h = z1 - z0 + 1;
            if (w <= 0 || h <= 0) continue;
            float grow = 0.5f * Mathf.Max(size.x, size.z) / res;
            float lx0 = local.xMin - grow, lx1 = local.xMax + grow, lz0 = local.yMin - grow, lz1 = local.yMax + grow;

            // Which cells (their centre) lie on the rectangle.
            var inside = new bool[h, w];
            bool anyCell = false;
            for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++)
                {
                    float wx = o.x + (x0 + x + 0.5f) / res * size.x;
                    float wz = o.z + (z0 + z + 0.5f) / res * size.z;
                    Vector3 l = toLocal.MultiplyPoint3x4(new Vector3(wx, frameY, wz));
                    if (l.x < lx0 || l.x > lx1 || l.z < lz0 || l.z > lz1) continue;
                    inside[z, x] = true;
                    anyCell = true;
                }
            if (!anyCell) continue;

            // Anything growing there? Read on the current data (the asset is only read): no copy for nothing.
            bool grows = false;
            for (int layer = 0; layer < layers && !grows; layer++)
            {
                int[,] map = data.GetDetailLayer(x0, z0, w, h, layer);
                for (int z = 0; z < h && !grows; z++)
                    for (int x = 0; x < w; x++)
                        if (inside[z, x] && map[z, x] > 0) { grows = true; break; }
            }
            if (!grows) continue;

            TerrainData copy = TerrainRuntimeData.Acquire(user, terrain, false);
            if (copy == null) continue;   // the tile's data was swapped by something else: leave it
            for (int layer = 0; layer < layers; layer++)
            {
                int[,] map = copy.GetDetailLayer(x0, z0, w, h, layer);
                bool changed = false;
                for (int z = 0; z < h; z++)
                    for (int x = 0; x < w; x++)
                        if (inside[z, x] && map[z, x] > 0) { map[z, x] = 0; changed = true; total++; }
                if (changed) copy.SetDetailLayer(x0, z0, layer, map);
            }
        }
        return total;
    }
}
