using System.Collections.Generic;
using UnityEngine;

/// <summary>Regional weather at one game minute (sea level, open ground): what <see cref="WeatherModel.Sample"/> returns.</summary>
public struct WeatherState
{
    public double minutes;
    public WeatherRegime regime;       // dominant regime (the new one once the blend passes half)
    public WeatherRegime previous;     // regime before the current block
    public float blend;                // 0 = still the previous regime, 1 = fully the current one
    public float season;               // 0 dry .. 1 rainy
    public float cloud;                // cover 0..1
    public float precip;               // mm/h now
    public float precip30;             // mean of the last 30 game minutes (mm/h): what cools the air, puts fires out
    public float wind;                 // mean wind at 10 m (m/s)
    public float gust;                 // instantaneous wind with gusts (m/s)
    public float gustEnvelope;         // 0..1, same signal for grass, sound, particles
    public float windFromDeg;          // where the wind comes from (0 = north +Z, 90 = east +X)
    public float pressure;             // hPa
    public float pressureTrend;        // hPa over the last 3 game hours
    public float temp;                 // °C, sea level, open ground
    public float dew;                  // °C
    public float storm;                // 0..1 (lightning, NPCs indoors, flyers grounded)
    public bool forced;                // console override

    public float RelativeHumidity => WeatherPhysics.RelativeHumidity(temp, dew);

    /// <summary>Unit vector the wind blows TOWARD, in world XZ (x = east, z = north).</summary>
    public Vector3 WindToward
    {
        get
        {
            float a = (windFromDeg + 180f) * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
        }
    }
}

/// <summary>
/// Pure, deterministic weather model (SPEC_meteo §2): <c>Sample(minutes)</c> depends only on the
/// seed, the game minute and an optional console override. No integration over frames: a time
/// skip or a sleep jumps straight to the right weather, and the visual time-lapse plays it fast.
///
///  - Regimes: a Markov chain over blocks of 1-8 game hours (<see cref="WeatherClimate"/>), drawn by
///    <see cref="WeatherHash"/> from (seed, block index). Blocks are computed forward once and cached.
///  - Continuous fields (cloud, wind, pressure, dew point) blend from the previous regime's targets
///    over 1 h 15, plus slow hashed noises; gusts are a sum of sines with hashed phases (stateless,
///    DyingStar's approach); showers are hashed rain cells; a storm peaks early then rains out.
///  - Temperature: seasonal mean + diurnal shape x range (cut by clouds), cooled toward the wet bulb
///    by the rain of the last 30 minutes.
/// </summary>
public class WeatherModel
{
    struct Block
    {
        public double start;
        public double duration;
        public WeatherRegime regime;
        public float stormFromDeg; // storm outflow direction
    }

    public ulong Seed { get; }
    readonly List<Block> blocks = new List<Block>();
    readonly float[] weights = new float[5];

    // Console override (SPEC_meteo §5.2): a regime imposed from forceStart to forceEnd, blended in 20 min, out in 1 h.
    public bool HasForce => forceEnd > forceStart;
    public WeatherRegime ForcedRegime { get; private set; }
    public double ForceStart => forceStart;
    public double ForceEnd => forceEnd;
    double forceStart, forceEnd;
    const double ForceFadeIn = 20.0, ForceFadeOut = 60.0;

    public WeatherModel(ulong seed) { Seed = seed; }

    public void Force(WeatherRegime regime, double from, double until)
    {
        ForcedRegime = regime;
        forceStart = from;
        forceEnd = until;
    }

    public void ClearForce(double now)
    {
        if (!HasForce) return;
        // Let the fade-out run from now (no snap back).
        forceEnd = System.Math.Min(forceEnd, now);
    }

    // ───────────────────────── Regime blocks ─────────────────────────

    void EnsureBlocks(double minutes)
    {
        if (blocks.Count == 0)
        {
            blocks.Add(new Block { start = 0.0, duration = 6.0 * 60.0, regime = WeatherRegime.Clear, stormFromDeg = 90f });
        }
        int guard = 0;
        while (blocks[blocks.Count - 1].start + blocks[blocks.Count - 1].duration <= minutes + 1.0 && guard++ < 100000)
        {
            Block last = blocks[blocks.Count - 1];
            int k = blocks.Count;
            double start = last.start + last.duration;
            float hour = (float)((start / 60.0) % 24.0);
            WeatherClimate.Weights(last.regime, hour, WeatherClimate.SeasonWetness(start), weights);
            if (start < WeatherClimate.FairStartMinutes) { weights[2] = weights[3] = weights[4] = 0f; }
            float sum = 0f;
            for (int i = 0; i < 5; i++) sum += weights[i];
            float r = WeatherHash.Unit01(Seed, k, 1, 0) * sum;
            int next = 0;
            float acc = 0f;
            for (int i = 0; i < 5; i++) { acc += weights[i]; if (r < acc) { next = i; break; } }
            Vector2 d = WeatherClimate.Durations[next];
            double dur = (d.x + (d.y - d.x) * WeatherHash.Unit01(Seed, k, 2, 0)) * 60.0;
            blocks.Add(new Block
            {
                start = start,
                duration = dur,
                regime = (WeatherRegime)next,
                stormFromDeg = WeatherHash.Unit01(Seed, k, 3, 0) * 360f,
            });
        }
    }

    int BlockIndex(double minutes)
    {
        EnsureBlocks(minutes);
        int lo = 0, hi = blocks.Count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) >> 1;
            if (blocks[mid].start <= minutes) lo = mid; else hi = mid - 1;
        }
        return lo;
    }

    /// <summary>The natural (unforced) regime blocks around <paramref name="minutes"/>, for the forecast line.</summary>
    public WeatherRegime NaturalRegimeAt(double minutes) => blocks[BlockIndex(System.Math.Max(0.0, minutes))].regime;

    /// <summary>Start of the next natural regime change after <paramref name="minutes"/>.</summary>
    public double NextChangeAfter(double minutes)
    {
        int i = BlockIndex(System.Math.Max(0.0, minutes));
        return blocks[i].start + blocks[i].duration;
    }

    // ───────────────────────── Sampling ─────────────────────────

    /// <summary>Weights of each regime at <paramref name="minutes"/> (natural blend, then the console override on top).</summary>
    void RegimeMix(double minutes, float[] mix, out WeatherRegime dominant, out WeatherRegime previous, out float blend, out double blockStart, out double blockDur, out float stormFromDeg, out bool forced)
    {
        for (int i = 0; i < 5; i++) mix[i] = 0f;
        double m = System.Math.Max(0.0, minutes);
        int k = BlockIndex(m);
        Block b = blocks[k];
        Block p = k > 0 ? blocks[k - 1] : b;
        blend = Mathf.Clamp01((float)((m - b.start) / (WeatherClimate.TransitionHours * 60.0)));
        blend = blend * blend * (3f - 2f * blend);
        mix[(int)p.regime] += 1f - blend;
        mix[(int)b.regime] += blend;
        previous = p.regime;
        dominant = blend >= 0.5f ? b.regime : p.regime;
        // Timing of the storm cell: the block that IS the storm (current, or the one fading out), so a
        // storm that ended keeps decaying on its own envelope instead of restarting on the next block's.
        Block storm = b.regime == WeatherRegime.Storm ? b : p.regime == WeatherRegime.Storm ? p : b;
        blockStart = storm.start;
        blockDur = storm.duration;
        stormFromDeg = storm.stormFromDeg;
        forced = false;

        if (HasForce || forceEnd > 0.0)
        {
            float f = 0f;
            if (m >= forceStart && m < forceEnd) f = Mathf.Clamp01((float)((m - forceStart) / ForceFadeIn));
            else if (m >= forceEnd && m < forceEnd + ForceFadeOut && forceEnd > forceStart)
                f = Mathf.Clamp01((float)((m - forceStart) / ForceFadeIn)) * (1f - (float)((m - forceEnd) / ForceFadeOut));
            if (f > 0f)
            {
                for (int i = 0; i < 5; i++) mix[i] *= 1f - f;
                mix[(int)ForcedRegime] += f;
                forced = true;
                if (f >= 0.5f) dominant = ForcedRegime;
                // A forced storm peaks soon after the order (testing), not at the natural block's phase.
                if (ForcedRegime == WeatherRegime.Storm) { blockStart = forceStart; blockDur = System.Math.Max(90.0, forceEnd - forceStart); }
            }
        }
    }

    readonly float[] mixBuffer = new float[5];

    /// <summary>Precipitation (mm/h) at <paramref name="minutes"/>, regime mix applied.</summary>
    public float Precipitation(double minutes)
    {
        RegimeMix(minutes, mixBuffer, out _, out _, out _, out double bs, out double bd, out _, out _);
        return PrecipFromMix(minutes, mixBuffer, bs, bd);
    }

    float PrecipFromMix(double minutes, float[] mix, double blockStart, double blockDur)
    {
        float p = 0f;
        // Showers: hashed rain cells of ~25 min (dry spells between).
        if (mix[2] > 0f)
        {
            float n = WeatherHash.Noise(Seed, 21, minutes / 25.0);
            float cell = Mathf.Clamp01((n - 0.55f) / 0.45f);
            p += mix[2] * 9f * cell * Mathf.Sqrt(cell);
        }
        // Rain: steady 1-3 mm/h.
        if (mix[3] > 0f)
            p += mix[3] * 1.5f * (0.55f + 0.9f * WeatherHash.Noise(Seed, 22, minutes / 40.0));
        // Storm: convective peak early in the block (~15 mm/h, gusts of 25+), then a stratiform tail.
        if (mix[4] > 0f)
        {
            float u = Mathf.Clamp01((float)((minutes - blockStart) / System.Math.Max(30.0, blockDur)));
            float peak = Mathf.Exp(-Mathf.Pow((u - 0.25f) / 0.15f, 2f));
            float tail = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.1f, 0.35f, u)) * (1f - Mathf.InverseLerp(0.8f, 1f, u));
            float jitter = 0.7f + 0.6f * WeatherHash.Noise(Seed, 23, minutes / 6.0);
            p += mix[4] * (15f * peak + 2f * tail) * jitter;
        }
        return p;
    }

    /// <summary>The whole regional weather at <paramref name="minutes"/>.</summary>
    public WeatherState Sample(double minutes)
    {
        var s = new WeatherState { minutes = minutes };
        float[] mix = sampleMix;
        RegimeMix(minutes, mix, out s.regime, out s.previous, out s.blend, out double bs, out double bd, out float stormFrom, out s.forced);
        float hour = (float)((System.Math.Max(0.0, minutes) / 60.0) % 24.0);
        s.season = WeatherClimate.SeasonWetness(minutes);

        // Targets of the regime mix.
        float cloud = 0f, wind = 0f, pres = 0f, dewBoost = 0f, gustF = 0f;
        for (int i = 0; i < 5; i++)
        {
            WeatherClimate.RegimeTargets t = WeatherClimate.Targets[i];
            cloud += mix[i] * t.cloud;
            wind += mix[i] * t.wind;
            pres += mix[i] * t.pressure;
            dewBoost += mix[i] * t.dewBoost;
            gustF += mix[i] * t.gustFactor;
        }
        s.storm = mix[4];
        if (s.storm > 0f)
        {
            // The storm cell itself is shorter than its block: strongest around the rain peak.
            float u = Mathf.Clamp01((float)((minutes - bs) / System.Math.Max(30.0, bd)));
            s.storm *= Mathf.Clamp01(1.25f * Mathf.Exp(-Mathf.Pow((u - 0.3f) / 0.3f, 2f)));
        }

        // Fair-weather cumulus in the afternoon; slow noise on the cover.
        float sun = WeatherPhysics.SunFactor(hour);
        float cumulus = (mix[0] + mix[1]) * 0.18f * Mathf.Clamp01(Mathf.Sin(Mathf.PI * Mathf.Clamp01((hour - 10f) / 8f)));
        cloud += cumulus + (WeatherHash.Noise(Seed, 31, minutes / 90.0) - 0.5f) * 0.16f;
        s.cloud = Mathf.Clamp01(cloud);

        // Precipitation, now and over the last 30 minutes.
        s.precip = PrecipFromMix(minutes, mix, bs, bd);
        float p30 = s.precip;
        for (int i = 1; i <= 3; i++) p30 += Precipitation(minutes - 10.0 * i);
        s.precip30 = p30 * 0.25f;

        // Wind: day mixing (afternoon +40 %), calm nights (x0.6), slow noise; gusts = stateless sines.
        float diurnal = sun > 0f ? 1f + 0.4f * sun : 0.6f;
        wind *= diurnal * (0.8f + 0.4f * WeatherHash.Noise(Seed, 41, minutes / 120.0));
        wind += s.storm * 6f; // gust front
        s.wind = Mathf.Max(0.2f, wind);
        s.gustEnvelope = GustEnvelope(minutes);
        s.gust = s.wind * (1f + gustF * s.gustEnvelope);
        // Prevailing easterly (trade wind) wandering ±35°, the storm's outflow taking over in a storm.
        float prevailing = 90f + (WeatherHash.Noise(Seed, 42, minutes / 300.0) - 0.5f) * 70f;
        s.windFromDeg = Mathf.Repeat(Mathf.LerpAngle(prevailing, stormFrom, s.storm), 360f);

        // Pressure: regime offset + tide + slow noise; trend over 3 h.
        s.pressure = PressureAt(minutes, pres, hour);
        s.pressureTrend = s.pressure - PressureAt(minutes - 180.0);

        // Temperature: seasonal mean + diurnal range cut by clouds + slow noise; rain cools toward the wet bulb.
        float mean = Mathf.Lerp(WeatherClimate.MeanTempDry, WeatherClimate.MeanTempWet, s.season);
        float half = WeatherClimate.HalfRange(s.season, s.cloud);
        float temp = mean + half * WeatherPhysics.DiurnalShape(hour) + (WeatherHash.Noise(Seed, 51, minutes / 720.0) - 0.5f) * 1.6f;
        float dew = Mathf.Lerp(WeatherClimate.DewDry, WeatherClimate.DewWet, s.season) + dewBoost
                    + (WeatherHash.Noise(Seed, 52, minutes / 480.0) - 0.5f) * 2f;
        dew = Mathf.Min(dew, temp);
        float rainCool = Mathf.Clamp01(s.precip30 / 8f) * 0.85f;
        if (rainCool > 0f)
        {
            float wet = WeatherPhysics.WetBulb(temp, WeatherPhysics.RelativeHumidity(temp, dew));
            temp -= rainCool * Mathf.Max(0f, temp - wet);
            dew = Mathf.Min(dew + rainCool * 1.5f, temp);   // rain moistens the air toward saturation
        }
        s.temp = temp;
        s.dew = dew;
        return s;
    }

    readonly float[] sampleMix = new float[5];
    readonly float[] pressureMix = new float[5];

    float PressureAt(double minutes)
    {
        float[] mix = pressureMix;
        RegimeMix(minutes, mix, out _, out _, out _, out _, out _, out _, out _);
        float pres = 0f;
        for (int i = 0; i < 5; i++) pres += mix[i] * WeatherClimate.Targets[i].pressure;
        return PressureAt(minutes, pres, (float)((System.Math.Max(0.0, minutes) / 60.0) % 24.0));
    }

    float PressureAt(double minutes, float regimeOffset, float hour) =>
        WeatherClimate.BasePressure + regimeOffset + WeatherPhysics.PressureTide(hour)
        + (WeatherHash.Noise(Seed, 61, minutes / 600.0) - 0.5f) * 3f;

    /// <summary>
    /// Gust envelope 0..1: a sum of three sines with hashed phases and periods of 5 to 17 game minutes
    /// (= real seconds at 1 min/s). Stateless (DyingStar's weather): every machine computes the same gust.
    /// </summary>
    float GustEnvelope(double minutes)
    {
        double a = 0.0;
        a += System.Math.Sin(minutes * 2.0 * System.Math.PI / 5.3 + WeatherHash.Unit(WeatherHash.Mix(Seed, 71, 0, 0)) * 6.283);
        a += 0.7 * System.Math.Sin(minutes * 2.0 * System.Math.PI / 9.1 + WeatherHash.Unit(WeatherHash.Mix(Seed, 72, 0, 0)) * 6.283);
        a += 0.5 * System.Math.Sin(minutes * 2.0 * System.Math.PI / 16.7 + WeatherHash.Unit(WeatherHash.Mix(Seed, 73, 0, 0)) * 6.283);
        float e = Mathf.Clamp01((float)(a / 2.2) * 0.5f + 0.5f);
        return e * e; // gusts are short peaks over a lull
    }
}
