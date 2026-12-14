using UnityEngine;

/// <summary>
/// Computes the heights (m) of the whole 3x3-tile world on one shared grid, so
/// tile borders match exactly. Center tile = its original heights + relief;
/// neighbours = relief only. Relief is zero near protected areas and grows away
/// from them; a thermal-erosion pass then softens unrealistic slopes.
/// </summary>
public class WorldReliefGenerator
{
    public const int TilesPerSide = 3;

    readonly WorldReliefPreset preset;
    readonly Vector3 centerOrigin;
    readonly Vector2 tileSize;
    readonly float[,] centerHeights;   // original center heights (m), [z, x]
    readonly ProtectedAreaMap protectedAreas;

    public WorldReliefGenerator(WorldReliefPreset preset, Vector3 centerOrigin, Vector2 tileSize,
                                float[,] centerHeightsMeters, ProtectedAreaMap protectedAreas, float waterLevel)
    {
        preset.Water.WaterLevel = waterLevel;
        this.preset = preset;
        this.centerOrigin = centerOrigin;
        this.tileSize = tileSize;
        this.centerHeights = centerHeightsMeters;
        this.protectedAreas = protectedAreas;
    }

    /// <summary>World rectangle covered by the 3x3 tiles (x, z).</summary>
    public static Rect WorldArea(Vector3 centerOrigin, Vector2 tileSize) =>
        new Rect(centerOrigin.x - tileSize.x, centerOrigin.z - tileSize.y, tileSize.x * TilesPerSide, tileSize.y * TilesPerSide);

    /// <summary>
    /// Heights (m) on a grid of (cellsPerTile * 3 + 1)^2 points covering the world, [z, x].
    /// cellsPerTile = heightmapResolution - 1 for the real terrain, less for previews.
    /// </summary>
    public float[,] Build(int cellsPerTile)
    {
        int n = cellsPerTile * TilesPerSide + 1;
        Rect area = WorldArea(centerOrigin, tileSize);
        float cellX = tileSize.x / cellsPerTile, cellZ = tileSize.y / cellsPerTile;

        var relief = new float[n, n];
        var keep = new float[n, n]; // 0 = protected ground, 1 = free to change
        for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                float wx = area.xMin + x * cellX, wz = area.yMin + z * cellZ;
                float dist = protectedAreas.DistanceAt(wx, wz);
                float valley = 1f - 0.9f * WaterCarver.ValleyFlattening(preset.Water, wx, wz);
                relief[z, x] = (LayerHeight(preset.Hills, wx, wz, dist) + LayerHeight(preset.Peaks, wx, wz, dist)) * valley;
                keep[z, x] = Mathf.Clamp01(dist / Mathf.Max(1f, preset.Hills.FlatMargin));
            }

        ThermalErosion(relief, keep, Mathf.Tan(preset.TalusDegrees * Mathf.Deg2Rad) * cellX, preset.ErosionPasses);

        var heights = new float[n, n];
        for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                float wx = area.xMin + x * cellX, wz = area.yMin + z * cellZ;
                float h = OriginalHeight(wx, wz) + Mathf.Max(0f, relief[z, x] * keep[z, x]);
                heights[z, x] = Mathf.Max(0f, WaterCarver.Carve(preset.Water, wx, wz, h, keep[z, x]));
            }
        return heights;
    }

    float LayerHeight(ReliefLayer layer, float x, float z, float distance)
    {
        float s = Mathf.Clamp01((distance - layer.FlatMargin) / layer.Ramp);
        if (s <= 0f) return 0f;
        float strength = s * s * (3f - 2f * s);
        return layer.Amplitude * strength * ReliefNoise.Sample(layer, preset.WarpStrength, x, z);
    }

    /// <summary>Original center-tile height (m), 0 outside the center tile.</summary>
    float OriginalHeight(float x, float z)
    {
        int res = centerHeights.GetLength(0);
        float u = (x - centerOrigin.x) / tileSize.x, v = (z - centerOrigin.z) / tileSize.y;
        if (u < 0f || u > 1f || v < 0f || v > 1f) return 0f;
        float gx = u * (res - 1), gz = v * (res - 1);
        int ix = Mathf.Min((int)gx, res - 2), iz = Mathf.Min((int)gz, res - 2);
        float fx = gx - ix, fz = gz - iz;
        float a = Mathf.Lerp(centerHeights[iz, ix], centerHeights[iz, ix + 1], fx);
        float b = Mathf.Lerp(centerHeights[iz + 1, ix], centerHeights[iz + 1, ix + 1], fx);
        return Mathf.Lerp(a, b, fz);
    }

    /// <summary>
    /// Moves material from cells steeper than the talus slope to their lowest
    /// neighbour: rounds off spikes and builds natural scree slopes.
    /// Protected cells (keep = 0) neither give nor receive material.
    /// </summary>
    static void ThermalErosion(float[,] h, float[,] keep, float talusPerCell, int passes)
    {
        int n = h.GetLength(0);
        for (int pass = 0; pass < passes; pass++)
            for (int z = 1; z < n - 1; z++)
                for (int x = 1; x < n - 1; x++)
                {
                    if (keep[z, x] <= 0f) continue;
                    float here = h[z, x];
                    int lx = x, lz = z;
                    float maxDrop = 0f;
                    for (int dz = -1; dz <= 1; dz++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if ((dx | dz) == 0 || keep[z + dz, x + dx] <= 0f) continue;
                            float drop = here - h[z + dz, x + dx];
                            if (drop > maxDrop) { maxDrop = drop; lx = x + dx; lz = z + dz; }
                        }
                    if (maxDrop <= talusPerCell) continue;
                    float moved = (maxDrop - talusPerCell) * 0.5f;
                    h[z, x] -= moved;
                    h[lz, lx] += moved;
                }
    }
}
