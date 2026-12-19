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
        // No sweeping / raking clip among the 254 UAL clips. Bandage_Loop (measured offline on UAL2.glb, hands FK):
        // standing, both fists together at the waist, the fist's pinky side down; a tool held there points to the
        // ground on the right and swings back and forth ~0.75 m at its head, a short stroke every 0.67 s.
        // Farm_Harvest (before) stooped to the ground with the tool head pointing behind the body.
        lib.sweep = Clip("Bandage_Loop", ref missing);
        lib.rake = Clip("Bandage_Loop", ref missing);
        lib.hay = Clip("Mining_Loop", ref missing);
        lib.scythe = Clip("TreeChopping_Loop", ref missing);
        lib.spearThrust = Clip("Sword_Attack", ref missing);   // the player's spear thrust too (PlayerWeapon.Thrust)
        lib.climbUp = Clip("Climb_Up_Loop", ref missing);      // the lookout's ladder (NPCRoutine.Lookout.cs)
        lib.climbDown = Clip("Climb_Down_Loop", ref missing);
        lib.climbIdle = Clip("Climb_Idle_Loop", ref missing);
        lib.lookout = Clip("Idle_LookAround_Loop", ref missing);
        EditorUtility.SetDirty(lib);
        AssetDatabase.SaveAssets();
        Debug.Log($"[NPC] {AssetPath} : 9 corvées + coup de lance + échelle et guet, {missing} clip(s) manquant(s).");
    }

    static AnimationClip Clip(string name, ref int missing)
    {
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{UALFolder}/{name}.anim");
        if (clip == null) { missing++; Debug.LogWarning($"[NPC] Clip UAL absent : {name} (UAL Clip Importer)."); }
        return clip;
    }
}
