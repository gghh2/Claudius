using UnityEngine;

/// <summary>
/// The weather's layer over the existing rendering and sound (SPEC_meteo §3.1): factors that the
/// owners (AtmosphereRenderFeature, AmbienceDirector, AmbienceSoundscape) multiply into their own
/// values. Neutral by default (1, or « no override »), so without weather nothing changes. Written by
/// <see cref="WeatherVisuals"/> once a frame. The sky owners (night sky work, BACKLOG) keep their
/// values; the weather only scales them.
/// </summary>
public static class WeatherLayer
{
    /// <summary>Cloud cover 0..1 wanted by the weather, or -1: the feature keeps its own coverage.</summary>
    public static float CloudCover = -1f;
    /// <summary>Multiplies the cloud density (darker, thicker storm clouds).</summary>
    public static float CloudDensityScale = 1f;
    /// <summary>Mist amount 0..1 (dew point reached, calm air) for MorningMist, or -1: the dawn window decides.</summary>
    public static float Mist = -1f;
    /// <summary>Multiplies the ambience soundscape (birds and insects hush in the rain).</summary>
    public static float AmbienceDuck = 1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    public static void Reset()
    {
        CloudCover = -1f;
        CloudDensityScale = 1f;
        Mist = -1f;
        AmbienceDuck = 1f;
    }

    /// <summary>Coverage for the volumetric clouds: the feature's own value without weather, else from the cover.</summary>
    public static float Coverage(float own) => CloudCover < 0f ? own : Mathf.Lerp(0.18f, 0.92f, CloudCover);

    public static bool MistActive => Mist >= 0f;
}
