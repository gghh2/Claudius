using UnityEngine;

/// <summary>
/// Two-pass 8-neighbour chamfer distance transform on a regular grid (close to
/// Euclidean). Shared by the protected-area map and the water proximity map.
/// </summary>
public static class ChamferDistance
{
    /// <param name="distance">Row-major grid [z * width + x]: 0 on source cells,
    /// float.MaxValue elsewhere. Overwritten with the distance (m) to the nearest source.</param>
    public static void Transform(float[] distance, int width, int height, float cellSize)
    {
        float straight = cellSize, diagonal = cellSize * 1.41421f;
        for (int z = 0; z < height; z++)
            for (int x = 0; x < width; x++)
            {
                int i = z * width + x;
                float d = distance[i];
                if (x > 0) d = Mathf.Min(d, distance[i - 1] + straight);
                if (z > 0)
                {
                    d = Mathf.Min(d, distance[i - width] + straight);
                    if (x > 0) d = Mathf.Min(d, distance[i - width - 1] + diagonal);
                    if (x < width - 1) d = Mathf.Min(d, distance[i - width + 1] + diagonal);
                }
                distance[i] = d;
            }
        for (int z = height - 1; z >= 0; z--)
            for (int x = width - 1; x >= 0; x--)
            {
                int i = z * width + x;
                float d = distance[i];
                if (x < width - 1) d = Mathf.Min(d, distance[i + 1] + straight);
                if (z < height - 1)
                {
                    d = Mathf.Min(d, distance[i + width] + straight);
                    if (x < width - 1) d = Mathf.Min(d, distance[i + width + 1] + diagonal);
                    if (x > 0) d = Mathf.Min(d, distance[i + width - 1] + diagonal);
                }
                distance[i] = d;
            }
    }

    /// <summary>Bilinear lookup in a row-major grid whose cell (0, 0) is at min.</summary>
    public static float Sample(float[] grid, int width, int height, Vector2 min, float cellSize, float x, float z)
    {
        float gx = Mathf.Clamp((x - min.x) / cellSize, 0f, width - 1.001f);
        float gz = Mathf.Clamp((z - min.y) / cellSize, 0f, height - 1.001f);
        int ix = (int)gx, iz = (int)gz;
        float fx = gx - ix, fz = gz - iz;
        float a = Mathf.Lerp(grid[iz * width + ix], grid[iz * width + ix + 1], fx);
        float b = Mathf.Lerp(grid[(iz + 1) * width + ix], grid[(iz + 1) * width + ix + 1], fx);
        return Mathf.Lerp(a, b, fz);
    }
}
