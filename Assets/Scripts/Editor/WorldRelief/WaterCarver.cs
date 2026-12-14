using UnityEngine;

/// <summary>
/// Settings for the water features carved into the relief. The scene has one
/// flat water plane: anything carved below its level becomes a lake or a river.
/// </summary>
public struct WaterFeatures
{
    public float WaterLevel;        // height of the scene's water plane (m)
    public float RiverWavelength;   // size of the river meanders (m)
    public float RiverHalfWidth;    // half width of the river bed (m)
    public float RiverBankWidth;    // width of the sloped banks (m)
    public float RiverDepth;        // depth of the river bed under the water level (m)
    public float RiverValleyWidth;  // width of the valley the river flows in (m)
    public float LakeWavelength;    // size of the lake pattern (m)
    public float LakeCoverage;      // 0..1: share of the free land turned into lakes
    public float LakeDepth;         // depth of the lake bottom under the water level (m)
    public float LakeShoreWidth;    // width of the sloped shores, in noise units (0..1)
}

/// <summary>
/// Carves meandering rivers (iso-line of a low-frequency noise: continuous,
/// winding curves) and lake basins (low spots of another noise) down below the
/// water level. Never carves under protected areas.
/// </summary>
public static class WaterCarver
{
    const float RiverSeed = 421.7f, LakeSeed = 77.9f;

    /// <summary>Target height (m) at this point, given the current one.</summary>
    public static float Carve(WaterFeatures w, float x, float z, float height, float keep)
    {
        if (keep <= 0f) return height;

        float carved = height;

        float river = RiverStrength(w, x, z, w.RiverBankWidth);
        if (river > 0f)
            carved = Mathf.Lerp(carved, Mathf.Min(carved, w.WaterLevel - w.RiverDepth), river);

        float lake = LakeStrength(w, x, z);
        if (lake > 0f)
            carved = Mathf.Lerp(carved, Mathf.Min(carved, w.WaterLevel - w.LakeDepth), lake);

        return Mathf.Lerp(height, carved, keep);
    }

    /// <summary>
    /// How much the relief is flattened around rivers (1 = flat valley floor):
    /// rivers run in wide valleys instead of slicing canyons through the hills.
    /// </summary>
    public static float ValleyFlattening(WaterFeatures w, float x, float z) =>
        RiverStrength(w, x, z, w.RiverValleyWidth);

    /// <summary>1 in the river bed, 0 beyond bankWidth from it.</summary>
    static float RiverStrength(WaterFeatures w, float x, float z, float bankWidth)
    {
        if (w.RiverHalfWidth <= 0f) return 0f;
        float inv = 1f / w.RiverWavelength;
        float n = Noise(x * inv + RiverSeed, z * inv + RiverSeed);
        // Distance to the 0.5 iso-line, converted to meters with the local gradient.
        float e = w.RiverWavelength * 0.01f;
        float gx = (Noise((x + e) * inv + RiverSeed, z * inv + RiverSeed) - n) / e;
        float gz = (Noise(x * inv + RiverSeed, (z + e) * inv + RiverSeed) - n) / e;
        float gradient = Mathf.Max(Mathf.Sqrt(gx * gx + gz * gz), 1e-5f);
        float meters = Mathf.Abs(n - 0.5f) / gradient;

        // Width varies along the course; where "presence" fades the river narrows
        // to a creek and ends, so not every iso-line becomes a river.
        float presence = Mathf.Clamp01((Noise(x * inv * 0.6f + 31.3f, z * inv * 0.6f + 87.1f) - 0.38f) / 0.12f);
        if (presence <= 0f) return 0f;
        float widthNoise = Mathf.PerlinNoise(x * inv * 3f + 5.5f, z * inv * 3f + 9.9f);
        float halfWidth = w.RiverHalfWidth * Mathf.Lerp(0.6f, 1.6f, widthNoise) * presence;
        bankWidth *= Mathf.Lerp(0.4f, 1f, presence);

        if (meters <= halfWidth) return 1f;
        float t = Mathf.Clamp01((meters - halfWidth) / bankWidth);
        return 1f - t * t * (3f - 2f * t);
    }

    /// <summary>1 in the lake basin, 0 on dry land.</summary>
    static float LakeStrength(WaterFeatures w, float x, float z)
    {
        if (w.LakeCoverage <= 0f) return 0f;
        float inv = 1f / w.LakeWavelength;
        float n = Noise(x * inv + LakeSeed, z * inv + LakeSeed);
        float threshold = Mathf.Lerp(0.25f, 0.55f, w.LakeCoverage);
        float t = Mathf.Clamp01((threshold - n) / w.LakeShoreWidth);
        return t * t * (3f - 2f * t);
    }

    static float Noise(float x, float z)
    {
        return Mathf.PerlinNoise(x, z) * 0.75f + Mathf.PerlinNoise(x * 2.3f + 11.1f, z * 2.3f + 5.3f) * 0.25f;
    }
}
