#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Imports the clips Claudius needs from Quaternius' Universal Animation Library (CC0):
/// copies UAL1.fbx / UAL2.fbx (no root motion) into a gitignored staging folder, imports
/// them as Humanoid, extracts only the listed clips as .anim files, then the staging
/// folder can be removed (≈140 MB never versioned).
/// </summary>
public static class UALClipImporter
{
    const string DefaultSourceFolder = @"H:\DyingStars\DyingStar-game\assets\Universal Animation Library\Unity";
    const string SourceFolderPref = "Claudius.UAL.SourceFolder";
    const string StagingFolder = "Assets/_UALImport";
    const string OutputFolder = "Assets/Animations/UAL";
    const string SwimFolder = "Assets/Models/Player/Swim"; // read by SwimAnimatorSetup ("tread" = treading water)
    const string TakePrefix = "Armature|";
    const float SwimCrawlHeightOffset = -1.2f;
    const float RootYawOffset = 180f;

    struct Wanted
    {
        public string file, take, output; public bool loop; public float heightOffset;
        public Wanted(string file, string take, bool loop, string output = null, float heightOffset = 0f)
        { this.file = file; this.take = take; this.loop = loop; this.output = output; this.heightOffset = heightOffset; }
    }

    // UAL1 / UAL2 take names (without "Armature|"), loop flag, optional output path.
    static readonly Wanted[] Clips =
    {
        // Locomotion (player / NPC upgrades)
        new Wanted("UAL1", "Idle_Loop", true),
        new Wanted("UAL1", "Idle_Talking_Loop", true),
        new Wanted("UAL1", "Idle_LookAround_Loop", true),
        new Wanted("UAL1", "Idle_Tired_Loop", true),
        new Wanted("UAL1", "Walk_Loop", true),
        new Wanted("UAL1", "Jog_Fwd_Loop", true),
        new Wanted("UAL1", "Sprint_Loop", true),
        new Wanted("UAL1", "Jog_Bwd_Loop", true),
        new Wanted("UAL1", "Jog_Left_Loop", true),
        new Wanted("UAL1", "Jog_Right_Loop", true),
        new Wanted("UAL2", "Walk_Bwd_Loop", true),
        new Wanted("UAL2", "Walk_L_Loop", true),
        new Wanted("UAL2", "Walk_R_Loop", true),
        new Wanted("UAL1", "Sprint_Enter", false),
        new Wanted("UAL1", "Sprint_Exit", false),
        new Wanted("UAL1", "Jump_Start", false),
        new Wanted("UAL1", "Jump_Loop", true),
        new Wanted("UAL1", "Jump_Land", false),
        // Crouch (replaces the generated Crouch_Idle / Crouch_Walk)
        new Wanted("UAL1", "Crouch_Idle_Loop", true),
        new Wanted("UAL1", "Crouch_Fwd_Loop", true),
        new Wanted("UAL1", "Crouch_Bwd_Loop", true),
        new Wanted("UAL1", "Crouch_Left_Loop", true),
        new Wanted("UAL1", "Crouch_Right_Loop", true),
        new Wanted("UAL1", "Crouch_Enter", false),
        new Wanted("UAL1", "Crouch_Exit", false),
        // Swim (fills the empty Swim folder used by SwimAnimatorSetup). The body is placed from
        // the feet, which lie flat in the crawl: raised so the back is at the surface while the
        // swimmer's root floats PlayerSwimming.floatDepth (1.25 m) under it (sign: up is negative).
        new Wanted("UAL1", "Swim_Fwd_Loop", true, SwimFolder + "/Swim_Fwd_Loop.anim", SwimCrawlHeightOffset),
        new Wanted("UAL1", "Swim_Idle_Loop", true, SwimFolder + "/Swim_Tread_Loop.anim"),
        // Ladders (PlayerLadderClimb, full-body action layer)
        new Wanted("UAL1", "Climb_Up_Loop", true),
        new Wanted("UAL1", "Climb_Down_Loop", true),
        new Wanted("UAL1", "Climb_Idle_Loop", true),
        // Eat / drink / rest
        new Wanted("UAL2", "Consume", false),
        new Wanted("UAL1", "Drink", false),
        new Wanted("UAL1", "GroundSit_Enter", false),
        new Wanted("UAL1", "GroundSit_Idle_Loop", true),
        new Wanted("UAL1", "GroundSit_Exit", false),
        new Wanted("UAL1", "Sitting_Enter", false),
        new Wanted("UAL1", "Sitting_Idle_Loop", true),
        new Wanted("UAL1", "Sitting_Talking_Loop", true),
        new Wanted("UAL1", "Sitting_Idle02_Loop", true),
        new Wanted("UAL1", "Sitting_Nodding_Loop", true),
        new Wanted("UAL1", "Sitting_Exit", false),
        new Wanted("UAL2", "IdleToLay", false),
        new Wanted("UAL2", "LayToIdle", false),
        // Gather / carry / work
        new Wanted("UAL1", "PickUp_Kneeling", false),
        new Wanted("UAL1", "PickUp_Table", false),
        new Wanted("UAL1", "Interact", false),
        new Wanted("UAL2", "Walk_Carry_Loop", true),
        new Wanted("UAL2", "Farm_Harvest", true),
        new Wanted("UAL2", "Farm_PickingTree", true),
        new Wanted("UAL2", "TreeChopping_Loop", true),
        new Wanted("UAL2", "Mining_Loop", true),
        new Wanted("UAL1", "Fixing_Kneeling", true),
        new Wanted("UAL2", "Fish_Cast", false),
        new Wanted("UAL2", "Fish_Cast_Idle_Loop", true),
        new Wanted("UAL2", "Fish_Reel", false),
        new Wanted("UAL2", "Bandage_Loop", true),
        // Light carriers (night)
        new Wanted("UAL1", "Idle_Torch_Loop", true),
        new Wanted("UAL2", "Idle_Lantern_Loop", true),
        // Hunting: bow, spear (throw / thrust), melee
        new Wanted("UAL2", "Bow_Notch", false),
        new Wanted("UAL2", "Bow_Aim_Neutral", true),
        new Wanted("UAL2", "Bow_Aim_Up", true),
        new Wanted("UAL2", "Bow_Aim_Down", true),
        new Wanted("UAL2", "Bow_Shoot", false),
        new Wanted("UAL2", "OverhandThrow", false),
        new Wanted("UAL2", "Sword_Regular_A", false),
        new Wanted("UAL1", "Sword_Attack", false),
        new Wanted("UAL1", "Sword_Idle", true),
        // Taking a weapon or a tool off the back and putting it back (user decision 2026-12-16, PlayerWeaponAnimator.PlayDraw)
        new Wanted("UAL1", "Sword_Enter", false),
        new Wanted("UAL1", "Sword_Exit", false),
        new Wanted("UAL1", "Punch_Jab", false),
        new Wanted("UAL1", "Kick", false),
        // Rifle stand-ins (survival spec)
        new Wanted("UAL1", "Pistol_Aim_Neutral", true),
        new Wanted("UAL1", "Pistol_Shoot", false),
        new Wanted("UAL1", "Pistol_Reload", false),
        // Hurt / death
        new Wanted("UAL1", "Hit_Chest", false),
        new Wanted("UAL1", "Hit_Head", false),
        new Wanted("UAL1", "Hit_Stomach", false),
        new Wanted("UAL1", "Hit_Shoulder_L", false),
        new Wanted("UAL1", "Hit_Shoulder_R", false),
        new Wanted("UAL2", "Hit_Knockback", false),
        new Wanted("UAL2", "KipUp", false),
        new Wanted("UAL1", "Death01", false),
        new Wanted("UAL1", "Death02", false),
        new Wanted("UAL1", "Roll", false),
        // Social
        new Wanted("UAL2", "Yes", false),
        new Wanted("UAL2", "Idle_No_Loop", true),
        new Wanted("UAL2", "Idle_FoldArms_Loop", true),
        new Wanted("UAL2", "Surprise", false),
        new Wanted("UAL1", "Celebration", false),
    };

    [MenuItem("Tools/Claudius/Characters/UAL - Import Clips")]
    public static void ImportClips()
    {
        string source = EditorPrefs.GetString(SourceFolderPref, DefaultSourceFolder);
        if (!Directory.Exists(source))
        {
            source = EditorUtility.OpenFolderPanel("UAL 'Unity' folder (UAL1.fbx, UAL2.fbx)", "", "");
            if (string.IsNullOrEmpty(source)) return;
            EditorPrefs.SetString(SourceFolderPref, source);
        }

        int written = 0;
        foreach (string file in Clips.Select(c => c.file).Distinct())
        {
            string fbx = StageFbx(source, file);
            if (fbx == null) continue;
            ConfigureImporter(fbx, Clips.Where(c => c.file == file).ToArray());
            written += Extract(fbx, Clips.Where(c => c.file == file));
        }
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log($"[Characters] UAL: {written}/{Clips.Length} clips written to {OutputFolder}. " +
                  "Remove the staging FBX with 'UAL - Remove Staging FBX' once checked.");
    }

    [MenuItem("Tools/Claudius/Characters/UAL - Remove Staging FBX")]
    public static void RemoveStaging()
    {
        if (AssetDatabase.IsValidFolder(StagingFolder)) AssetDatabase.DeleteAsset(StagingFolder);
        Debug.Log($"[Characters] UAL: {StagingFolder} removed.");
    }

    static string StageFbx(string sourceFolder, string file)
    {
        string from = Path.Combine(sourceFolder, file + ".fbx");
        if (!File.Exists(from)) { Debug.LogError($"[Characters] UAL: {from} not found."); return null; }
        EnsureFolder(StagingFolder);
        string to = $"{StagingFolder}/{file}.fbx";
        if (!File.Exists(to))
        {
            File.Copy(from, to);
            AssetDatabase.ImportAsset(to, ImportAssetOptions.ForceSynchronousImport);
        }
        return to;
    }

    static void ConfigureImporter(string fbx, Wanted[] wanted)
    {
        var importer = (ModelImporter)AssetImporter.GetAtPath(fbx);
        importer.animationType = ModelImporterAnimationType.Human;
        importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
        importer.importAnimation = true;
        importer.materialImportMode = ModelImporterMaterialImportMode.None;

        ModelImporterClipAnimation[] defaults = importer.defaultClipAnimations;
        var clips = new List<ModelImporterClipAnimation>();
        foreach (Wanted w in wanted)
        {
            ModelImporterClipAnimation src = defaults.FirstOrDefault(d => d.takeName == TakePrefix + w.take || d.takeName == w.take);
            if (src == null) { Debug.LogWarning($"[Characters] UAL: take '{w.take}' not found in {fbx}."); continue; }
            src.name = w.take;
            src.loopTime = w.loop;
            src.loopPose = false;
            // No root motion in these files: everything baked into the pose, feet-based height.
            src.lockRootRotation = true;
            src.lockRootHeightY = true;
            src.lockRootPositionXZ = true;
            src.keepOriginalOrientation = true;
            // UAL roots face away from Unity's +Z: without this turn, every clip played with the
            // body facing backwards (BUG-20261213-225329 swim, BUG-20261213-225652 crouch walk).
            src.rotationOffset = RootYawOffset;
            src.keepOriginalPositionY = false;
            src.heightFromFeet = true;
            src.keepOriginalPositionXZ = true;
            src.heightOffset = w.heightOffset;
            clips.Add(src);
        }
        importer.clipAnimations = clips.ToArray();
        importer.SaveAndReimport();

        Avatar avatar = AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<Avatar>().FirstOrDefault();
        if (avatar == null || !avatar.isValid || !avatar.isHuman)
            Debug.LogError($"[Characters] UAL: {fbx} has no valid humanoid avatar: check Rig > Configure.");
    }

    static int Extract(string fbx, IEnumerable<Wanted> wanted)
    {
        AnimationClip[] clips = AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<AnimationClip>()
            .Where(c => !c.name.StartsWith("__preview__")).ToArray();
        int written = 0;
        foreach (Wanted w in wanted)
        {
            AnimationClip src = clips.FirstOrDefault(c => c.name == w.take);
            if (src == null) continue;
            string path = w.output ?? $"{OutputFolder}/{w.take}.anim";
            EnsureFolder(Path.GetDirectoryName(path).Replace('\\', '/'));

            AnimationClip copy = Object.Instantiate(src);
            copy.name = Path.GetFileNameWithoutExtension(path);
            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(src);
            settings.loopTime = w.loop;
            AnimationUtility.SetAnimationClipSettings(copy, settings);

            AnimationClip existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (existing != null) { EditorUtility.CopySerialized(copy, existing); EditorUtility.SetDirty(existing); Object.DestroyImmediate(copy); }
            else AssetDatabase.CreateAsset(copy, path); // new GUID only the first time
            written++;
        }
        return written;
    }

    static void EnsureFolder(string folder)
    {
        if (AssetDatabase.IsValidFolder(folder)) return;
        string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
    }
}
#endif
