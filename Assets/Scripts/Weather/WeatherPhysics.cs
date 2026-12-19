using UnityEngine;

/// <summary>Weather regimes (SPEC_meteo §2.3). Mist is not a regime: it comes from the dew point (§2.4).</summary>
public enum WeatherRegime { Clear, Cloudy, Showers, Rain, Storm }

/// <summary>
/// Real formulas of the weather model (SPEC_meteo §2): saturation vapour pressure (Magnus),
/// relative humidity, wet-bulb temperature (Stull 2011), apparent temperature (Steadman 1994,
/// Australian Bureau of Meteorology version), vapour pressure deficit. Pure, °C, hPa, m/s.
/// </summary>
public static class WeatherPhysics
{
    /// <summary>Temperature lapse rate of the standard atmosphere (°C per metre).</summary>
    public const float LapseRate = 0.0065f;
    /// <summary>Dew point lapse rate (°C per metre), about 1.8 °C/km.</summary>
    public const float DewLapseRate = 0.0018f;

    /// <summary>Saturation vapour pressure over water (hPa), Magnus-Tetens.</summary>
    public static float SaturationVapourPressure(float tempC) =>
        6.1094f * Mathf.Exp(17.625f * tempC / (tempC + 243.04f));

    /// <summary>Relative humidity (0..100 %) from temperature and dew point.</summary>
    public static float RelativeHumidity(float tempC, float dewC) =>
        Mathf.Clamp(100f * SaturationVapourPressure(Mathf.Min(dewC, tempC)) / SaturationVapourPressure(tempC), 1f, 100f);

    /// <summary>Vapour pressure (hPa) from the dew point.</summary>
    public static float VapourPressure(float dewC) => SaturationVapourPressure(dewC);

    /// <summary>Vapour pressure deficit (kPa): how thirsty the air is (drying of skin, clothes, ground).</summary>
    public static float VapourPressureDeficit(float tempC, float dewC) =>
        Mathf.Max(0f, SaturationVapourPressure(tempC) - SaturationVapourPressure(Mathf.Min(dewC, tempC))) * 0.1f;

    /// <summary>Wet-bulb temperature (°C), Stull 2011 (valid 5-99 % RH, -20..50 °C): what rain cools the air toward.</summary>
    public static float WetBulb(float tempC, float rh)
    {
        rh = Mathf.Clamp(rh, 5f, 99f);
        return tempC * Mathf.Atan(0.151977f * Mathf.Sqrt(rh + 8.313659f))
             + Mathf.Atan(tempC + rh) - Mathf.Atan(rh - 1.676331f)
             + 0.00391838f * Mathf.Pow(rh, 1.5f) * Mathf.Atan(0.023101f * rh)
             - 4.686035f;
    }

    /// <summary>
    /// Apparent temperature (°C), Steadman 1994 as used by the Australian BoM:
    /// AT = Ta + 0.348 e - 0.70 ws + 0.70 Q / (ws + 10) - 4.25, e vapour pressure (hPa),
    /// ws wind at 10 m (m/s), q net radiation absorbed by the body (W/m², 0 in shade).
    /// </summary>
    public static float ApparentTemperature(float tempC, float dewC, float windMs, float netRadiation)
    {
        float e = VapourPressure(Mathf.Min(dewC, tempC));
        windMs = Mathf.Max(0f, windMs);
        return tempC + 0.348f * e - 0.70f * windMs + 0.70f * netRadiation / (windMs + 10f) - 4.25f;
    }

    /// <summary>
    /// Diurnal temperature shape in [-1, 1]: -1 at sunrise (minimum), +1 at 14:30 (maximum), sine
    /// warming by day, exponential (Newtonian) cooling through the night.
    /// </summary>
    public static float DiurnalShape(float hour, float sunrise = 6f, float peak = 14.5f)
    {
        float h = Mathf.Repeat(hour, 24f);
        if (h >= sunrise && h < peak) return -Mathf.Cos(Mathf.PI * (h - sunrise) / (peak - sunrise));
        float since = h >= peak ? h - peak : h + 24f - peak;      // hours since the peak
        float night = 24f - (peak - sunrise);                      // 15.5 h of cooling
        const float tau = 5f;
        float k = (1f - Mathf.Exp(-since / tau)) / (1f - Mathf.Exp(-night / tau));
        return 1f - 2f * Mathf.Clamp01(k);
    }

    /// <summary>Sun height factor (0 at night, 1 at noon), from the hour alone (6 h - 18 h day).</summary>
    public static float SunFactor(float hour)
    {
        float h = Mathf.Repeat(hour, 24f);
        return h <= 6f || h >= 18f ? 0f : Mathf.Sin(Mathf.PI * (h - 6f) / 12f);
    }

    /// <summary>Semi-diurnal atmospheric tide (hPa): highs near 10 h / 22 h, lows near 4 h / 16 h (tropics, ±1.2 hPa).</summary>
    public static float PressureTide(float hour) => 1.2f * Mathf.Cos(2f * Mathf.PI * (hour - 10f) / 12f);
}
