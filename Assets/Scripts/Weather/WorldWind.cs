using UnityEngine;

/// <summary>
/// The wind as the presenters see it (foliage, water, cloth): published each frame by
/// <see cref="WeatherVisuals"/> from the shared weather (a WORLD state, ADR 0003), smoothed so that
/// nothing on screen snaps when the model steps. Without weather (other scenes, edit mode) a light
/// trade-wind breeze, so that the world never looks frozen.
/// Read only: the weather owns the wind, nothing else writes it.
/// </summary>
public static class WorldWind
{
    const float DefaultSpeed = 2.5f;
    static readonly Vector3 DefaultToward = new Vector3(-0.96f, 0f, -0.28f); // easterly trade wind

    /// <summary>Mean wind at 10 m (m/s), smoothed.</summary>
    public static float Speed { get; private set; } = DefaultSpeed;
    /// <summary>Wind with the gusts (m/s), smoothed less: what a sheet of cloth feels.</summary>
    public static float Gust { get; private set; } = DefaultSpeed * 1.3f;
    /// <summary>Gust envelope 0..1 (same signal as the sound and the grass).</summary>
    public static float GustEnvelope { get; private set; }
    /// <summary>Unit vector the wind blows TOWARD, world XZ.</summary>
    public static Vector3 Toward { get; private set; } = DefaultToward;
    /// <summary>True once the weather has published this session.</summary>
    public static bool FromWeather { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Speed = DefaultSpeed;
        Gust = DefaultSpeed * 1.3f;
        GustEnvelope = 0f;
        Toward = DefaultToward;
        FromWeather = false;
    }

    /// <summary>Called by WeatherVisuals once per frame with the regional weather.</summary>
    public static void Publish(float wind, float gust, float gustEnvelope, Vector3 toward, float dt)
    {
        if (!FromWeather)
        {
            Speed = wind; Gust = gust; GustEnvelope = gustEnvelope; Toward = Flat(toward, Toward);
            FromWeather = true;
            return;
        }
        // Mean wind: a few seconds; gusts: under a second (the cloth snaps, the canopy follows).
        Speed = Mathf.Lerp(Speed, wind, 1f - Mathf.Exp(-dt / 3f));
        Gust = Mathf.Lerp(Gust, gust, 1f - Mathf.Exp(-dt / 0.6f));
        GustEnvelope = Mathf.Lerp(GustEnvelope, gustEnvelope, 1f - Mathf.Exp(-dt / 0.6f));
        Vector3 to = Flat(toward, Toward);
        Toward = Vector3.Slerp(Toward, to, 1f - Mathf.Exp(-dt / 5f)).normalized;
    }

    static Vector3 Flat(Vector3 v, Vector3 fallback)
    {
        v.y = 0f;
        return v.sqrMagnitude > 1e-6f ? v.normalized : fallback;
    }
}
