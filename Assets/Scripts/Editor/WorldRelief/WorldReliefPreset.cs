using UnityEngine;

/// <summary>
/// One layer of relief: a noise field whose strength grows with the distance
/// from the protected (built / playable) areas.
/// </summary>
public struct ReliefLayer
{
    public bool Ridged;          // ridged multifractal (mountain crests) or fBm (rolling hills)
    public float Amplitude;      // max height added (m)
    public float Wavelength;     // size of the main shapes (m)
    public int Octaves;
    public float FlatMargin;     // flat ground kept around protected areas (m)
    public float Ramp;           // distance over which the layer reaches full strength (m)
}

/// <summary>Named relief styles. Values are tuned for a 3 km x 3 km world (3x3 tiles of 1 km).</summary>
public struct WorldReliefPreset
{
    public string Name;
    public ReliefLayer Hills;
    public ReliefLayer Peaks;
    public float WarpStrength;   // domain warp, in fractions of the wavelength (breaks grid-like shapes)
    public float TalusDegrees;   // slope above which material slides down (thermal erosion)
    public int ErosionPasses;
    public WaterFeatures Water;

    public static readonly WorldReliefPreset Hilly = new WorldReliefPreset
    {
        Name = "Hilly",
        Hills = new ReliefLayer { Amplitude = 45f, Wavelength = 480f, Octaves = 5, FlatMargin = 30f, Ramp = 250f },
        Peaks = new ReliefLayer { Ridged = true, Amplitude = 90f, Wavelength = 950f, Octaves = 5, FlatMargin = 350f, Ramp = 600f },
        WarpStrength = 0.35f,
        TalusDegrees = 32f,
        ErosionPasses = 30,
        Water = new WaterFeatures
        {
            RiverWavelength = 900f, RiverHalfWidth = 7f, RiverBankWidth = 18f, RiverDepth = 1.5f, RiverValleyWidth = 120f,
            LakeWavelength = 650f, LakeCoverage = 0.35f, LakeDepth = 3f, LakeShoreWidth = 0.05f,
        },
    };

    public static readonly WorldReliefPreset Mountainous = new WorldReliefPreset
    {
        Name = "Mountainous",
        Hills = new ReliefLayer { Amplitude = 40f, Wavelength = 420f, Octaves = 5, FlatMargin = 30f, Ramp = 220f },
        Peaks = new ReliefLayer { Ridged = true, Amplitude = 300f, Wavelength = 1150f, Octaves = 6, FlatMargin = 260f, Ramp = 700f },
        WarpStrength = 0.3f,
        TalusDegrees = 38f,
        ErosionPasses = 40,
        Water = new WaterFeatures
        {
            RiverWavelength = 1100f, RiverHalfWidth = 9f, RiverBankWidth = 25f, RiverDepth = 1.5f, RiverValleyWidth = 220f,
            LakeWavelength = 700f, LakeCoverage = 0.25f, LakeDepth = 4f, LakeShoreWidth = 0.05f,
        },
    };
}

/// <summary>World-space noise for the relief layers (deterministic: same point = same height).</summary>
public static class ReliefNoise
{
    const float SeedA = 173.31f, SeedB = 57.77f;

    public static float Sample(ReliefLayer layer, float warpStrength, float x, float z)
    {
        float inv = 1f / layer.Wavelength;
        float px = x * inv, pz = z * inv;

        // Domain warp: bends the shapes so valleys and crests meander.
        float wx = Fbm(px * 0.7f + SeedB, pz * 0.7f + SeedA, 3) - 0.5f;
        float wz = Fbm(px * 0.7f + SeedA, pz * 0.7f + SeedB, 3) - 0.5f;
        px += wx * 2f * warpStrength;
        pz += wz * 2f * warpStrength;

        return layer.Ridged ? Ridged(px, pz, layer.Octaves) : Mathf.Pow(Fbm(px, pz, layer.Octaves), 1.4f);
    }

    /// <summary>Fractal Brownian motion, normalized to about [0, 1].</summary>
    static float Fbm(float x, float z, int octaves)
    {
        float sum = 0f, amp = 1f, norm = 0f, freq = 1f;
        for (int i = 0; i < octaves; i++)
        {
            sum += amp * Mathf.PerlinNoise(x * freq + SeedA * i, z * freq + SeedB * i);
            norm += amp;
            amp *= 0.5f;
            freq *= 2.03f;
        }
        return sum / norm;
    }

    /// <summary>Ridged multifractal: sharp crests, smooth valleys, detail mostly on the heights.</summary>
    static float Ridged(float x, float z, int octaves)
    {
        float sum = 0f, amp = 1f, norm = 0f, freq = 1f, weight = 1f;
        for (int i = 0; i < octaves; i++)
        {
            float n = 1f - Mathf.Abs(Mathf.PerlinNoise(x * freq + SeedB * i, z * freq + SeedA * i) * 2f - 1f);
            n *= n;
            n *= weight;
            weight = Mathf.Clamp01(n * 2f);
            sum += n * amp;
            norm += amp;
            amp *= 0.5f;
            freq *= 2.1f;
        }
        return Mathf.Clamp01(sum / norm * 1.6f);
    }
}
