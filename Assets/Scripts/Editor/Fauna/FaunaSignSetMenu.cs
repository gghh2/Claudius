using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Tools/Claudius/Exploration/Créer le jeu de traces de faune: creates (or refreshes)
/// Assets/Resources/Exploration/FaunaSignSet.asset with the bone props and the stick pile of the nests.
/// Idempotent: run it again after adding bone props. Touches no scene.
/// </summary>
public static class FaunaSignSetMenu
{
    const string AssetPath = "Assets/Resources/" + FaunaSignSet.ResourcePath + ".asset";
    const string BonesFolder = "Assets/Prefabs/Props/Nature/Skeleton";
    const string SticksPath = "Assets/Prefabs/Props/Nature/RealStickPile.prefab";
    // The full skeleton and the tail chain are too much for scattered remains of a meal.
    static readonly string[] BoneNames = { "Bone_Scatter", "Bone_Ribcage", "Bone_LegBones", "Bone_Skull", "Bone_SkullSunk" };

    [MenuItem("Tools/Claudius/Exploration/Créer le jeu de traces de faune")]
    public static void Create()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(AssetPath));
        AssetDatabase.Refresh();
        FaunaSignSet set = AssetDatabase.LoadAssetAtPath<FaunaSignSet>(AssetPath);
        bool created = set == null;
        if (created)
        {
            set = ScriptableObject.CreateInstance<FaunaSignSet>();
            AssetDatabase.CreateAsset(set, AssetPath);
        }

        var bones = new List<GameObject>();
        foreach (string n in BoneNames)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{BonesFolder}/{n}.prefab");
            if (prefab != null) bones.Add(prefab);
            else Debug.LogWarning($"[Fauna] Os introuvable : {BonesFolder}/{n}.prefab");
        }
        set.bones = bones.ToArray();
        set.nestSticks = AssetDatabase.LoadAssetAtPath<GameObject>(SticksPath);
        if (set.nestSticks == null) Debug.LogWarning($"[Fauna] Tas de branches introuvable : {SticksPath}");

        EditorUtility.SetDirty(set);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Fauna] Jeu de traces {(created ? "créé" : "mis à jour")} : {AssetPath} ({set.bones.Length} os, nid {(set.nestSticks != null ? "ok" : "absent")})");
        Selection.activeObject = set;
    }
}
