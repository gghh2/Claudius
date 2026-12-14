using UnityEngine;

/// <summary>
/// How dark it is right now, for night-only lights (lamps, campfires).
/// Reads <see cref="DayNightCycle.DaylightAmount"/>; without a cycle in the
/// scene, falls back on the <see cref="GameClock"/> hour; without a clock, day.
/// </summary>
public static class WorldDaylight
{
    const float LookupInterval = 2f;
    static DayNightCycle cycle;
    static float nextLookup;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { cycle = null; nextLookup = 0f; }

    /// <summary>0 in full daylight, 1 in the middle of the night, smooth at dusk and dawn.</summary>
    public static float Night
    {
        get
        {
            if (cycle == null && Time.unscaledTime >= nextLookup)
            {
                cycle = Object.FindFirstObjectByType<DayNightCycle>();
                nextLookup = Time.unscaledTime + LookupInterval;
            }
            if (cycle != null && cycle.isActiveAndEnabled) return 1f - cycle.DaylightAmount;
            if (GameClock.Instance == null) return 0f;

            float h = GameClock.Instance.HourOfDay;
            float dusk = Mathf.InverseLerp(17.5f, 19.5f, h);   // 0 -> 1 in the evening
            float dawn = Mathf.InverseLerp(7f, 5f, h);          // 1 -> 0 in the morning
            return Mathf.Max(dusk, dawn);
        }
    }

    /// <summary>Re-applies the day / night cycle now (after a time skip, before anything reads <see cref="Night"/>).</summary>
    public static void Refresh()
    {
        if (cycle == null) cycle = Object.FindFirstObjectByType<DayNightCycle>();
        if (cycle != null && cycle.isActiveAndEnabled) cycle.ApplyNow();
    }

    /// <summary>Lights-on amount (0..1) once the night passes the threshold, smoothed.</summary>
    public static float LightsOn(float threshold = 0.3f, float fullAt = 0.7f)
    {
        float t = Mathf.InverseLerp(threshold, fullAt, Night);
        return t * t * (3f - 2f * t);
    }
}
