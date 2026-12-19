using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Builds Resources/World/LumberProps.asset (re-runnable): the woodcutting sounds found in <see cref="SoundFolder"/>
/// by name (S57-S62 of reference/SOUND_REQUESTS.md: Lumber_Chop*, Lumber_Crack*, Lumber_Fall*, Lumber_Impact*,
/// Lumber_BilletDrop*, Lumber_BilletPick*). Only empty slots are filled: a clip or a model set by hand stays.
/// No sound yet: the asset is made anyway and the woodcutting is silent. The billets and stumps are built in
/// code unless a model is set by hand (the RainFall « Log » is not in the repository: not used by default).
/// </summary>
public static class LumberPropsMenu
{
    const string AssetFolder = "Assets/Resources/World";
    const string AssetPath = AssetFolder + "/LumberProps.asset";
    const string SoundFolder = "Assets/Sounds/Lumber";

    [MenuItem("Tools/Claudius/World/Prefabs et réexports/Abattage - remplir LumberProps (sons)", priority = 305)]
    public static void Build()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Resources")) AssetDatabase.CreateFolder("Assets", "Resources");
        if (!AssetDatabase.IsValidFolder(AssetFolder)) AssetDatabase.CreateFolder("Assets/Resources", "World");
        var props = AssetDatabase.LoadAssetAtPath<LumberProps>(AssetPath);
        if (props == null)
        {
            props = ScriptableObject.CreateInstance<LumberProps>();
            AssetDatabase.CreateAsset(props, AssetPath);
        }
        List<AudioClip> clips = Clips();
        if (props.chop == null || props.chop.Length == 0) props.chop = Matching(clips, "Lumber_Chop").ToArray();
        if (props.crack == null) props.crack = First(clips, "Lumber_Crack");
        if (props.fall == null) props.fall = First(clips, "Lumber_Fall");
        if (props.impact == null) props.impact = First(clips, "Lumber_Impact");
        if (props.billetDrop == null) props.billetDrop = First(clips, "Lumber_BilletDrop");
        if (props.billetPick == null) props.billetPick = First(clips, "Lumber_BilletPick");
        EditorUtility.SetDirty(props);
        AssetDatabase.SaveAssetIfDirty(props);
        int set = props.chop.Length + (props.crack ? 1 : 0) + (props.fall ? 1 : 0) + (props.impact ? 1 : 0)
                  + (props.billetDrop ? 1 : 0) + (props.billetPick ? 1 : 0);
        Debug.Log($"[LUMBER] {AssetPath} : {set} son(s) ({props.chop.Length} coups de hache) ; " +
                  $"bille {(props.billetPrefab != null ? props.billetPrefab.name : "construite en code")}.");
    }

    static List<AudioClip> Clips()
    {
        var list = new List<AudioClip>();
        if (!AssetDatabase.IsValidFolder(SoundFolder)) return list;
        foreach (string guid in AssetDatabase.FindAssets("t:AudioClip", new[] { SoundFolder }))
        {
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(AssetDatabase.GUIDToAssetPath(guid));
            if (clip != null) list.Add(clip);
        }
        list.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
        return list;
    }

    static List<AudioClip> Matching(List<AudioClip> clips, string prefix)
    {
        var list = new List<AudioClip>();
        foreach (AudioClip c in clips) if (c.name.StartsWith(prefix, System.StringComparison.OrdinalIgnoreCase)) list.Add(c);
        return list;
    }

    static AudioClip First(List<AudioClip> clips, string prefix)
    {
        List<AudioClip> m = Matching(clips, prefix);
        return m.Count > 0 ? m[0] : null;
    }
}
