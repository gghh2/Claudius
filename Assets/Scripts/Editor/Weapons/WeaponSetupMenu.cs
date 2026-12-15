using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// Hunting setup (SPEC_survie P3), reproducible:
/// - <b>Build FX Library</b>: Resources/Weapons/WeaponFxLibrary.asset, filled with the Unity
///   Particle Pack prefabs (muzzle flash, flesh / sand / wood / stone impacts) and the sounds
///   found in Assets/Sounds/Weapons and Assets/Sounds/Survival (by name). Run again after
///   dropping new sounds (SOUND_REQUESTS S1, S4-S7, S11, S16).
/// - <b>Player - Weapon Animator Layers</b>: two layers on the player controller for
///   <see cref="PlayerWeaponAnimator"/>: WeaponArms (upper body) and BodyAction (full body),
///   one state per UAL clip (named after it) plus an Empty default state. Rerun-safe.
/// </summary>
public static class WeaponSetupMenu
{
    const string LibraryFolder = "Assets/Resources/Weapons";
    const string LibraryPath = LibraryFolder + "/WeaponFxLibrary.asset";
    const string FxFolder = "Assets/UnityTechnologies/ParticlePack/EffectExamples/Weapon Effects/Prefabs/";
    const string PlayerControllerPath = "Assets/AssetsStore/FreeAnimatedSpaceMan/animations_mecanim/space_man_controller.controller";
    const string UALFolder = "Assets/Animations/UAL";
    const string UpperBodyMaskPath = UALFolder + "/Masks/UpperBody.mask";

    static readonly string[] ArmsClips =
    {
        "Sword_Idle", "Sword_Regular_A", "Sword_Attack", "OverhandThrow",
        "Bow_Notch", "Bow_Aim_Neutral", "Bow_Shoot",
        "Pistol_Aim_Neutral", "Pistol_Shoot", "Pistol_Reload",
    };

    static readonly string[] BodyClips = { "Fixing_Kneeling", "PickUp_Kneeling", "Fish_Cast", "Fish_Cast_Idle_Loop", "Fish_Reel" };

    [MenuItem("Tools/Claudius/Weapons/Build FX Library")]
    public static void BuildFxLibrary()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Resources")) AssetDatabase.CreateFolder("Assets", "Resources");
        if (!AssetDatabase.IsValidFolder(LibraryFolder)) AssetDatabase.CreateFolder("Assets/Resources", "Weapons");
        var lib = AssetDatabase.LoadAssetAtPath<WeaponFxLibrary>(LibraryPath);
        if (lib == null)
        {
            lib = ScriptableObject.CreateInstance<WeaponFxLibrary>();
            AssetDatabase.CreateAsset(lib, LibraryPath);
        }

        lib.muzzleFlash = Prefab("MuzzleFlash");
        lib.fleshImpact = Prefab("FleshImpacts");
        lib.dirtImpact = Prefab("SandImpacts");
        lib.woodImpact = Prefab("WoodImpacts");
        lib.stoneImpact = Prefab("StoneImpacts");

        AudioClip[] clips = AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets/Sounds" })
            .Select(AssetDatabase.GUIDToAssetPath)
            .Where(p => p.Contains("/Weapons/") || p.Contains("/Survival/"))
            .Select(AssetDatabase.LoadAssetAtPath<AudioClip>)
            .Where(c => c != null)
            .ToArray();
        lib.gunshots = clips.Where(c => Has(c, "gunshot", "rifle_shot", "coup_de_fusil", "tir_fusil")).ToArray();
        lib.rifleReload = First(clips, "reload", "recharg");
        lib.bowRelease = First(clips, "bow", "arc_");
        lib.spearThrow = First(clips, "spear", "lance", "throw");
        lib.fleshHit = First(clips, "impact", "thud", "flesh");
        lib.butcher = First(clips, "butcher", "knife", "depec", "dépe", "slic");
        lib.sizzle = First(clips, "sizzl", "grill");

        EditorUtility.SetDirty(lib);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Weapons] {LibraryPath}: particles {Count(lib.muzzleFlash, lib.fleshImpact, lib.dirtImpact, lib.woodImpact, lib.stoneImpact)}/5, " +
                  $"gunshots {lib.gunshots.Length} (0 = procedural bang), reload {Ok(lib.rifleReload)}, bow {Ok(lib.bowRelease)}, " +
                  $"spear {Ok(lib.spearThrow)}, impact {Ok(lib.fleshHit)}, butcher {Ok(lib.butcher)}, sizzle {Ok(lib.sizzle)}.");
    }

    static GameObject Prefab(string name)
    {
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(FxFolder + name + ".prefab");
        if (go == null) Debug.LogWarning($"[Weapons] Particle Pack prefab missing: {FxFolder}{name}.prefab");
        return go;
    }

    static bool Has(AudioClip c, params string[] keys)
    {
        string n = c.name.ToLowerInvariant();
        return keys.Any(k => n.Contains(k));
    }

    static AudioClip First(AudioClip[] clips, params string[] keys) => clips.FirstOrDefault(c => Has(c, keys));

    static int Count(params Object[] objects) => objects.Count(o => o != null);

    static string Ok(Object o) => o != null ? o.name : "-";

    [MenuItem("Tools/Claudius/Weapons/Player - Weapon Animator Layers")]
    public static void BuildPlayerWeaponLayers()
    {
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(PlayerControllerPath);
        if (controller == null) { Debug.LogError("[Weapons] Player controller not found: " + PlayerControllerPath); return; }

        int missing = 0;
        AddActionLayer(controller, PlayerWeaponAnimator.ArmsLayer, ArmsClips, UpperBodyMask(), ref missing);
        AddActionLayer(controller, PlayerWeaponAnimator.BodyLayer, BodyClips, null, ref missing);

        EditorUtility.SetDirty(controller);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Weapons] {controller.name}: layers {PlayerWeaponAnimator.ArmsLayer} ({ArmsClips.Length} clips) and " +
                  $"{PlayerWeaponAnimator.BodyLayer} ({BodyClips.Length} clips), {missing} clip(s) missing " +
                  "(Tools/Claudius/Characters/UAL - Import Clips).");
    }

    /// <summary>Override layer, weight 0 (driven at runtime), an Empty default state and one state per clip.</summary>
    static void AddActionLayer(AnimatorController controller, string layerName, string[] clipNames, AvatarMask mask, ref int missing)
    {
        AnimatorControllerLayer[] layers = controller.layers;
        for (int i = layers.Length - 1; i > 0; i--)
            if (layers[i].name == layerName) controller.RemoveLayer(i);

        controller.AddLayer(layerName);
        layers = controller.layers;
        AnimatorControllerLayer layer = layers[layers.Length - 1];
        layer.avatarMask = mask;
        layer.blendingMode = AnimatorLayerBlendingMode.Override;
        layer.defaultWeight = 0f;

        AnimatorStateMachine sm = layer.stateMachine;
        AnimatorState empty = sm.AddState(PlayerWeaponAnimator.EmptyState, new Vector3(300, 0, 0));
        sm.defaultState = empty;
        for (int i = 0; i < clipNames.Length; i++)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{UALFolder}/{clipNames[i]}.anim");
            if (clip == null) { missing++; Debug.LogWarning($"[Weapons] UAL clip missing: {clipNames[i]}"); continue; }
            AnimatorState s = sm.AddState(clipNames[i], new Vector3(300, 60 + 50 * i, 0));
            s.motion = clip;
        }
        controller.layers = layers;
    }

    /// <summary>Humanoid mask: spine, head, both arms and hands (legs keep walking), created once.</summary>
    static AvatarMask UpperBodyMask()
    {
        var mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(UpperBodyMaskPath);
        if (mask != null) return mask;
        mask = new AvatarMask();
        for (AvatarMaskBodyPart part = 0; part < AvatarMaskBodyPart.LastBodyPart; part++)
            mask.SetHumanoidBodyPartActive(part, false);
        foreach (AvatarMaskBodyPart part in new[] { AvatarMaskBodyPart.Body, AvatarMaskBodyPart.Head,
                     AvatarMaskBodyPart.LeftArm, AvatarMaskBodyPart.RightArm, AvatarMaskBodyPart.LeftFingers, AvatarMaskBodyPart.RightFingers })
            mask.SetHumanoidBodyPartActive(part, true);
        AssetDatabase.CreateAsset(mask, UpperBodyMaskPath);
        return mask;
    }
}
