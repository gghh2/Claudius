using UnityEditor;
using UnityEngine;

/// <summary>
/// Tools/Claudius/Weather/Profil audio : creates or updates Assets/Resources/Weather/WeatherAudioProfile.asset
/// from the sounds in Assets/Sounds/Weather (names in WeatherAudioProfile). Idempotent; mix values kept.
/// Rerun after dropping a new weather sound (rain_light_loop, rain_heavy_loop, rain_roof_loop, thunder_near_*...).
/// Also sets the loops to stream from disk and the thunder to decompress on load.
/// </summary>
public static class WeatherAudioMenu
{
    [MenuItem("Tools/Claudius/Weather/Profil audio (créer ou mettre à jour)")]
    public static void BuildProfile()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Resources/Weather"))
            AssetDatabase.CreateFolder("Assets/Resources", "Weather");
        var profile = AssetDatabase.LoadAssetAtPath<WeatherAudioProfile>(WeatherAudioProfile.AssetPath);
        bool created = profile == null;
        if (created)
        {
            profile = ScriptableObject.CreateInstance<WeatherAudioProfile>();
            AssetDatabase.CreateAsset(profile, WeatherAudioProfile.AssetPath);
        }
        profile.FillFromProject();
        EditorUtility.SetDirty(profile);
        AssetDatabase.SaveAssets();

        ConfigureImport(profile.rainLight, true); ConfigureImport(profile.rainHeavy, true); ConfigureImport(profile.rainOnRoof, true);
        ConfigureImport(profile.windStrong, true); ConfigureImport(profile.stormGusts, true);
        foreach (AudioClip c in profile.thunderFar) ConfigureImport(c, false);
        foreach (AudioClip c in profile.thunderNear) ConfigureImport(c, false);

        Debug.Log($"[WEATHER] Profil audio {(created ? "créé" : "mis à jour")} : pluie légère {Name(profile.rainLight)}, forte {Name(profile.rainHeavy)}, " +
                  $"sur le toit {Name(profile.rainOnRoof)}, vent modéré {Name(profile.windModerate)}, fort {Name(profile.windStrong)}, " +
                  $"rafales d'orage {Name(profile.stormGusts)}, tonnerre lointain {profile.thunderFar.Length}, proche {profile.thunderNear.Length}.");
        Selection.activeObject = profile;
    }

    static string Name(Object o) => o != null ? o.name : "—";

    static void ConfigureImport(AudioClip clip, bool loop)
    {
        if (clip == null) return;
        string path = AssetDatabase.GetAssetPath(clip);
        if (!path.StartsWith(WeatherAudioProfile.SoundFolder)) return; // never touch sounds outside Sounds/Weather
        var importer = AssetImporter.GetAtPath(path) as AudioImporter;
        if (importer == null) return;
        AudioImporterSampleSettings s = importer.defaultSampleSettings;
        AudioClipLoadType want = loop ? AudioClipLoadType.Streaming : AudioClipLoadType.DecompressOnLoad;
        if (s.loadType == want) return;
        s.loadType = want;
        importer.defaultSampleSettings = s;
        importer.SaveAndReimport();
    }
}
