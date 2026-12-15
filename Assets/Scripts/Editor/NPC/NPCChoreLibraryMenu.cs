using UnityEditor;
using UnityEngine;

/// <summary>Builds Resources/NPC/NPCChoreLibrary.asset from the imported UAL work clips (re-runnable).</summary>
public static class NPCChoreLibraryMenu
{
    const string UALFolder = "Assets/Animations/UAL";
    const string AssetFolder = "Assets/Resources/NPC";
    const string AssetPath = AssetFolder + "/NPCChoreLibrary.asset";

    [MenuItem("Tools/Claudius/Characters/NPC - Chore Clips")]
    public static void Build()
    {
        if (!AssetDatabase.IsValidFolder(AssetFolder)) AssetDatabase.CreateFolder("Assets/Resources", "NPC");
        var lib = AssetDatabase.LoadAssetAtPath<NPCChoreLibrary>(AssetPath);
        if (lib == null)
        {
            lib = ScriptableObject.CreateInstance<NPCChoreLibrary>();
            AssetDatabase.CreateAsset(lib, AssetPath);
        }
        int missing = 0;
        lib.field = Clip("Farm_Harvest", ref missing);
        lib.hides = Clip("Fixing_Kneeling", ref missing);
        lib.chopWood = Clip("TreeChopping_Loop", ref missing);
        lib.gather = Clip("Farm_PickingTree", ref missing);
        lib.fish = Clip("Fish_Cast_Idle_Loop", ref missing);
        EditorUtility.SetDirty(lib);
        AssetDatabase.SaveAssets();
        Debug.Log($"[NPC] {AssetPath} : 5 corvées, {missing} clip(s) manquant(s).");
    }

    static AnimationClip Clip(string name, ref int missing)
    {
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{UALFolder}/{name}.anim");
        if (clip == null) { missing++; Debug.LogWarning($"[NPC] Clip UAL absent : {name} (UAL Clip Importer)."); }
        return clip;
    }
}
