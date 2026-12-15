using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Builds Resources/Survival/FishingAssets.asset (SPEC_peche, sounds S24 to S30). Re-runnable: the real
/// clips, once in Assets/Sounds/Survival (names with « cast », « bobber », « reel »...), replace the
/// provisional ones. Until then, dry existing clips stand in (Sounds/FX/step_water_*, no_surface_default),
/// marked provisional in reference/SOUND_REQUESTS.md.
/// </summary>
public static class FishingAssetsMenu
{
    const string Folder = "Assets/Resources/Survival";
    const string AssetPath = Folder + "/FishingAssets.asset";
    const string Fx = "Assets/Sounds/FX/";

    [MenuItem("Tools/Claudius/Survival/Fishing assets - Build")]
    public static void Build()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Resources")) AssetDatabase.CreateFolder("Assets", "Resources");
        if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/Resources", "Survival");
        var a = AssetDatabase.LoadAssetAtPath<FishingAssets>(AssetPath);
        if (a == null)
        {
            a = ScriptableObject.CreateInstance<FishingAssets>();
            AssetDatabase.CreateAsset(a, AssetPath);
        }

        AudioClip[] real = AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets/Sounds" })
            .Select(AssetDatabase.GUIDToAssetPath)
            .Where(p => p.Contains("/Survival/"))
            .Select(AssetDatabase.LoadAssetAtPath<AudioClip>)
            .Where(c => c != null)
            .ToArray();
        int provisional = 0;
        a.cast = Pick(real, Fx + "step_water_1.wav", ref provisional, "fishing_cast", "cast", "lancer");
        a.bite = Pick(real, Fx + "step_water_2.wav", ref provisional, "bobber", "bouchon", "touche");
        a.reel = Pick(real, Fx + "step_water_3.wav", ref provisional, "reel", "line_pull", "remont");
        a.flap = Pick(real, Fx + "step_water_4.wav", ref provisional, "flap", "fish_flop", "debat");
        a.spear = Pick(real, Fx + "step_water_1.wav", ref provisional, "fish_spear", "harpon", "foene");
        a.snap = Pick(real, Fx + "no_surface_default.wav", ref provisional, "snap", "twang", "casse");
        a.jump = Pick(real, Fx + "step_water_2.wav", ref provisional, "fish_jump", "saut");
        EditorUtility.SetDirty(a);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Fish] {AssetPath} : 7 sons, dont {provisional} provisoires (Sounds/FX).");
    }

    static AudioClip Pick(AudioClip[] real, string fallback, ref int provisional, params string[] keys)
    {
        foreach (AudioClip c in real)
        {
            string n = c.name.ToLowerInvariant();
            if (keys.Any(k => n.Contains(k))) return c;
        }
        provisional++;
        var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(fallback);
        if (clip == null) Debug.LogWarning($"[Fish] son provisoire absent : {fallback}");
        return clip;
    }
}
