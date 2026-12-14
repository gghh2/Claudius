using System.IO;
using UnityEngine;

/// <summary>
/// Top-down map of a generated relief (PNG): altitude tints + hill shading,
/// water below the water level, the current (center) tile outlined.
/// </summary>
public static class WorldReliefPreview
{
    static readonly Color DeepWater = new Color(0.10f, 0.25f, 0.45f);
    static readonly Color ShallowWater = new Color(0.25f, 0.50f, 0.70f);
    static readonly Color Lowland = new Color(0.55f, 0.60f, 0.35f);
    static readonly Color Upland = new Color(0.62f, 0.55f, 0.38f);
    static readonly Color Rock = new Color(0.50f, 0.47f, 0.45f);
    static readonly Color Snow = new Color(0.93f, 0.94f, 0.96f);

    public static void Write(float[,] heights, float worldSize, float waterLevel, string path)
    {
        int n = heights.GetLength(0);
        float cell = worldSize / (n - 1);
        var texture = new Texture2D(n, n, TextureFormat.RGB24, false);
        Vector3 light = new Vector3(-1f, 1.2f, 1f).normalized; // sun from the north-west

        for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                float h = heights[z, x];
                Color c;
                if (h < waterLevel)
                {
                    c = Color.Lerp(ShallowWater, DeepWater, Mathf.Clamp01((waterLevel - h) / 4f));
                }
                else
                {
                    c = AltitudeTint(h);
                    float dx = (heights[z, Mathf.Min(x + 1, n - 1)] - heights[z, Mathf.Max(x - 1, 0)]) / (2f * cell);
                    float dz = (heights[Mathf.Min(z + 1, n - 1), x] - heights[Mathf.Max(z - 1, 0), x]) / (2f * cell);
                    Vector3 normal = new Vector3(-dx, 1f, -dz).normalized;
                    float shade = Mathf.Clamp01(Vector3.Dot(normal, light));
                    c *= 0.35f + 0.85f * shade;
                }
                if (IsCenterTileBorder(x, z, n)) c = Color.Lerp(c, Color.red, 0.8f);
                texture.SetPixel(x, z, c);
            }

        texture.Apply();
        File.WriteAllBytes(path, texture.EncodeToPNG());
        Object.DestroyImmediate(texture);
    }

    static Color AltitudeTint(float h)
    {
        if (h < 40f) return Color.Lerp(Lowland, Upland, h / 40f);
        if (h < 180f) return Color.Lerp(Upland, Rock, (h - 40f) / 140f);
        return Color.Lerp(Rock, Snow, Mathf.Clamp01((h - 250f) / 60f));
    }

    static bool IsCenterTileBorder(int x, int z, int n)
    {
        int third = (n - 1) / 3;
        bool onX = x == third || x == third * 2;
        bool onZ = z == third || z == third * 2;
        bool inX = x >= third && x <= third * 2;
        bool inZ = z >= third && z <= third * 2;
        return (onX && inZ) || (onZ && inX);
    }
}
