using UnityEngine;

/// <summary>
/// Climate of the colony (SPEC_meteo §2): humid tropical lowland with a dry season and a rainy
/// season, like the Amazon or Borneo. Every number here is a real-world order of magnitude; the
/// regime table was calibrated offline (scratchpad meteo_calib/calib.py, 20 years): about 2 mm of
/// rain a day in the dry season and 14 mm a day in the rainy season.
/// </summary>
public static class WeatherClimate
{
    // ───── Calendar ─────
    /// <summary>Game days in a year (two seasons). 60 days = about 24 h of play at 1 game minute per second.</summary>
    public const float YearDays = 60f;
    /// <summary>Year phase on day 1 (0.35: end of the dry season, the rains come within a week).</summary>
    public const float StartPhase = 0.35f;
    /// <summary>Day 1 (the guided start) only draws fair weather (Clear / Cloudy).</summary>
    public const float FairStartMinutes = 1440f;

    // ───── Temperature (°C, sea level, open ground) ─────
    public const float MeanTempDry = 26.5f, MeanTempWet = 26.0f;
    /// <summary>Half of the clear-sky daily range: dry 6 (20.5 - 32.5 °C), rainy 4 (22 - 30 °C).</summary>
    public const float HalfRangeDry = 6.0f, HalfRangeWet = 4.0f;
    /// <summary>Cloud cover cuts the daily range by up to 55 % (warmer nights, cooler days).</summary>
    public const float CloudRangeCut = 0.55f;
    /// <summary>Dew point base: dry 19.5 °C, rainy 23 °C.</summary>
    public const float DewDry = 19.5f, DewWet = 23.0f;

    // ───── Pressure (hPa) ─────
    public const float BasePressure = 1010f;

    /// <summary>Regime targets, blended over <see cref="TransitionHours"/> at each change.</summary>
    public struct RegimeTargets
    {
        public float cloud;       // 0..1
        public float wind;        // mean wind at 10 m, m/s
        public float pressure;    // hPa offset from BasePressure
        public float dewBoost;    // °C added to the dew point
        public float gustFactor;  // gust = wind x (1 + gustFactor x envelope)
    }

    public static readonly RegimeTargets[] Targets =
    {
        new RegimeTargets { cloud = 0.10f, wind = 2.0f, pressure = 2.5f,  dewBoost = 0f,   gustFactor = 0.45f }, // Clear
        new RegimeTargets { cloud = 0.60f, wind = 3.0f, pressure = 0.5f,  dewBoost = 0.2f, gustFactor = 0.5f },  // Cloudy
        new RegimeTargets { cloud = 0.72f, wind = 3.5f, pressure = -1.0f, dewBoost = 0.6f, gustFactor = 0.6f },  // Showers
        new RegimeTargets { cloud = 0.95f, wind = 4.5f, pressure = -3.5f, dewBoost = 1.0f, gustFactor = 0.55f }, // Rain
        new RegimeTargets { cloud = 0.95f, wind = 5.0f, pressure = -4.5f, dewBoost = 1.0f, gustFactor = 0.9f },  // Storm
    };

    /// <summary>Hours over which a regime change is blended (graduated transitions).</summary>
    public const float TransitionHours = 1.25f;

    /// <summary>Duration range of each regime (game hours).</summary>
    public static readonly Vector2[] Durations =
    {
        new Vector2(3f, 8f), new Vector2(2f, 6f), new Vector2(1.5f, 4f), new Vector2(3f, 8f), new Vector2(1f, 3f),
    };

    /// <summary>Base Markov weights [from, to] (Clear, Cloudy, Showers, Rain, Storm), before season and hour.</summary>
    static readonly float[,] BaseWeights =
    {
        { 0.55f, 0.35f, 0.07f, 0.02f, 0.01f },
        { 0.30f, 0.35f, 0.20f, 0.10f, 0.05f },
        { 0.15f, 0.35f, 0.25f, 0.15f, 0.10f },
        { 0.05f, 0.35f, 0.20f, 0.35f, 0.05f },
        { 0.05f, 0.30f, 0.25f, 0.35f, 0.05f },
    };

    /// <summary>
    /// Transition weights from <paramref name="from"/> for a block starting at <paramref name="hour"/> in a
    /// season of wetness <paramref name="wet"/> (0 dry, 1 rainy). Afternoon (11-17 h): convection, showers and
    /// storms more likely (much more in the rainy season). Night (20-6 h): storms die, skies clear.
    /// </summary>
    public static void Weights(WeatherRegime from, float hour, float wet, float[] w)
    {
        int f = (int)from;
        for (int i = 0; i < 5; i++) w[i] = BaseWeights[f, i];
        w[0] *= 1.6f - 0.9f * wet;
        w[2] *= 0.4f + 1.2f * wet;
        w[3] *= 0.25f + 0.75f * wet;
        w[4] *= 0.2f + 1.3f * wet;
        if (hour >= 11f && hour < 17f) { w[2] *= 1.8f; w[4] *= 1f + 2f * wet; w[0] *= 0.8f; }
        else if (hour >= 20f || hour < 6f) { w[4] *= 0.3f; w[2] *= 0.6f; w[0] *= 1.3f; }
    }

    /// <summary>Half of the daily temperature range now (°C): season, then cut by the cloud cover.</summary>
    public static float HalfRange(float season, float cloud) =>
        Mathf.Lerp(HalfRangeDry, HalfRangeWet, season) * (1f - CloudRangeCut * Mathf.Clamp01(cloud));

    /// <summary>Season wetness 0 (heart of the dry season) .. 1 (heart of the rains), plateaus and ~10-day transitions.</summary>
    public static float SeasonWetness(double minutes)
    {
        double phase = Frac(minutes / 1440.0 / YearDays + StartPhase);
        float raw = 0.5f - 0.5f * Mathf.Cos(2f * Mathf.PI * ((float)phase - 0.25f));
        float t = Mathf.Clamp01((raw - 0.2f) / 0.6f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>True while the rains are coming (wetness rising).</summary>
    public static bool RainsComing(double minutes) => SeasonWetness(minutes + 1440.0) > SeasonWetness(minutes);

    public static string SeasonLabel(double minutes)
    {
        float s = SeasonWetness(minutes);
        if (s < 0.25f) return "saison sèche";
        if (s > 0.75f) return "saison des pluies";
        return RainsComing(minutes) ? "fin de la saison sèche, les pluies arrivent" : "fin de la saison des pluies";
    }

    public static string RegimeLabel(WeatherRegime r)
    {
        switch (r)
        {
            case WeatherRegime.Clear: return "beau temps";
            case WeatherRegime.Cloudy: return "ciel nuageux";
            case WeatherRegime.Showers: return "averses";
            case WeatherRegime.Rain: return "pluie";
            default: return "orage";
        }
    }

    static double Frac(double x) => x - System.Math.Floor(x);
}
