/// <summary>
/// Deterministic hashing for the weather (SPEC_meteo §2.6): every discrete draw (which regime
/// follows, how long it lasts, the slow noises) comes from an INTEGER hash of (seed, a, b, c),
/// never from UnityEngine.Random. Same seed + same game minute = same weather, on every machine
/// (host and clients later, ADR 0003) and across saves and time skips.
///
/// SplitMix64, ported from DyingStar's weather-core (hash.rs, 2026-10-06), with its golden vectors
/// (checked by <see cref="SelfTest"/>, console « meteo test »).
/// </summary>
public static class WeatherHash
{
    /// <summary>Mixes a seed with three integer coordinates into a 64-bit hash.</summary>
    public static ulong Mix(ulong seed, long a, long b, long c)
    {
        ulong h = seed;
        unchecked
        {
            h = SplitMix(h ^ ((ulong)a * 0x9E3779B97F4A7C15UL));
            h = SplitMix(h ^ ((ulong)b * 0xC2B2AE3D27D4EB4FUL));
            h = SplitMix(h ^ ((ulong)c * 0x165667B19E3779F9UL));
        }
        return h;
    }

    /// <summary>One SplitMix64 step.</summary>
    public static ulong SplitMix(ulong x)
    {
        unchecked
        {
            ulong z = x + 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }

    /// <summary>A hash as a double in [0, 1) (top 53 bits: exact on every platform).</summary>
    public static double Unit(ulong h) => (h >> 11) / (double)(1UL << 53);

    /// <summary>Uniform value in [0, 1) for (seed, a, b, c).</summary>
    public static float Unit01(ulong seed, long a, long b, long c) => (float)Unit(Mix(seed, a, b, c));

    /// <summary>
    /// Smooth 1D value noise in [0, 1]: hashed values on integer knots of <paramref name="x"/>,
    /// smoothstep between them. <paramref name="channel"/> separates independent noises.
    /// </summary>
    public static float Noise(ulong seed, long channel, double x)
    {
        double f = System.Math.Floor(x);
        long i = (long)f;
        float t = (float)(x - f);
        t = t * t * (3f - 2f * t);
        float a = Unit01(seed, i, channel, 0x5EED);
        float b = Unit01(seed, i + 1, channel, 0x5EED);
        return a + (b - a) * t;
    }

    /// <summary>Golden vectors of DyingStar's hash.rs (an independent Python implementation agrees).</summary>
    public static bool SelfTest()
    {
        return SplitMix(0) == 0xE220A8397B1DCDAFUL
            && Mix(1, 2, 3, 4) == 0x35581A259136820FUL
            && Mix(42, -7, 1000000, 0) == 0x5F74FF71468FCA65UL
            && Mix(20261006, 0, 0, 0) == 0xB9EB485BB4FF65E4UL
            && System.Math.Abs(Unit(Mix(1, 2, 3, 4)) - 0.208376) < 1e-6;
    }
}
