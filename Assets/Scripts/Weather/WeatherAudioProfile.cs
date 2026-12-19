using UnityEngine;

/// <summary>
/// Weather sounds (SPEC_meteo §3.2). Asset at Resources/Weather/WeatherAudioProfile, filled by
/// Tools/Claudius/Weather/Profil audio from Assets/Sounds/Weather (files named as below, any extension).
/// Missing clips are skipped silently. In the editor, without the asset, the same files are read
/// straight from the project (so a new sound is heard before the menu is run).
/// </summary>
[CreateAssetMenu(fileName = "WeatherAudioProfile", menuName = "Claudius/Weather/Audio Profile")]
public class WeatherAudioProfile : ScriptableObject
{
    public const string ResourcePath = "Weather/WeatherAudioProfile";
    public const string AssetPath = "Assets/Resources/Weather/WeatherAudioProfile.asset";
    public const string SoundFolder = "Assets/Sounds/Weather";

    [Header("Loops")]
    public AudioClip rainLight;       // rain_light_loop
    public AudioClip rainHeavy;       // rain_heavy_loop
    public AudioClip rainOnRoof;      // rain_roof_loop
    public AudioClip windModerate;    // wind_moderate_loop (default: Sounds/FX/wind-blowing-sfx-12809)
    public AudioClip windStrong;      // wind_strong_001 (DyingStar, Freesound Nox_Sound CC0)
    public AudioClip stormGusts;      // storm_wind_loop_01 (DyingStar dust-wall-inside-loop-1)

    [Header("Thunder")]
    public AudioClip[] thunderFar = new AudioClip[0];   // thunder_far_* (DyingStar dust-lightning-far-*)
    public AudioClip[] thunderNear = new AudioClip[0];  // thunder_near_* (to generate, SOUND_REQUESTS)

    [Header("Mix")]
    [Range(0f, 1f)] public float masterVolume = 0.8f;
    [Range(0f, 1f)] public float rainVolume = 0.8f;
    [Range(0f, 1f)] public float windVolume = 0.6f;
    [Range(0f, 1f)] public float thunderVolume = 0.9f;
    [Tooltip("Low-pass cutoff under a roof (Hz): the rain and wind are heard through the walls.")]
    public float roofCutoff = 1100f;

    /// <summary>File names (without extension) looked up in <see cref="SoundFolder"/>.</summary>
    public static readonly string[] LoopNames = { "rain_light_loop", "rain_heavy_loop", "rain_roof_loop", "wind_moderate_loop", "wind_strong_001", "storm_wind_loop_01" };
    public const string ModerateWindFallback = "Assets/Sounds/FX/wind-blowing-sfx-12809.mp3";

    static WeatherAudioProfile cached;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { cached = null; }

    public static WeatherAudioProfile Load()
    {
        if (cached != null) return cached;
        cached = Resources.Load<WeatherAudioProfile>(ResourcePath);
#if UNITY_EDITOR
        if (cached == null)
        {
            cached = CreateInstance<WeatherAudioProfile>();
            cached.name = "WeatherAudioProfile (editor, from Assets/Sounds/Weather)";
            cached.FillFromProject();
        }
#endif
        return cached;
    }

#if UNITY_EDITOR
    /// <summary>Assigns the clips found in the project (editor only; used by the menu too).</summary>
    public void FillFromProject()
    {
        rainLight = Find("rain_light_loop");
        rainHeavy = Find("rain_heavy_loop");
        rainOnRoof = Find("rain_roof_loop");
        windModerate = Find("wind_moderate_loop");
        if (windModerate == null) windModerate = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(ModerateWindFallback);
        windStrong = Find("wind_strong_001");
        stormGusts = Find("storm_wind_loop_01");
        thunderFar = FindAll("thunder_far_");
        thunderNear = FindAll("thunder_near_");
    }

    static AudioClip Find(string name)
    {
        if (!UnityEditor.AssetDatabase.IsValidFolder(SoundFolder)) return null;
        foreach (string guid in UnityEditor.AssetDatabase.FindAssets(name + " t:AudioClip", new[] { SoundFolder }))
        {
            string path = UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
            if (System.IO.Path.GetFileNameWithoutExtension(path) == name)
                return UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(path);
        }
        return null;
    }

    static AudioClip[] FindAll(string prefix)
    {
        var list = new System.Collections.Generic.List<AudioClip>();
        if (!UnityEditor.AssetDatabase.IsValidFolder(SoundFolder)) return list.ToArray();
        foreach (string guid in UnityEditor.AssetDatabase.FindAssets("t:AudioClip", new[] { SoundFolder }))
        {
            string path = UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
            if (System.IO.Path.GetFileNameWithoutExtension(path).StartsWith(prefix))
            {
                AudioClip c = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(path);
                if (c != null) list.Add(c);
            }
        }
        list.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
        return list.ToArray();
    }
#endif
}
