using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Character visuals setup (reproducible):
/// - NPC humanoid Animator controller + Resources/NPCAppearanceConfig;
/// - NPC_Template and hand-placed NPCs: placeholder cube replaced by a
///   pivot-at-feet capsule body + <see cref="NPCAppearance"/>;
/// - upright idle / derived walk / crouch clips (placeholders for real clips);
/// - player body (GanzSe, or the Ranger outfit), controller fitted to the body.
/// Scene edits are left unsaved (the user saves).
/// </summary>
public static partial class CharacterSetupMenu
{
    const string ControllerFolder = "Assets/Animations/Characters";
    const string NpcControllerPath = ControllerFolder + "/NPC_Humanoid.controller";
    const string ConfigPath = "Assets/Resources/" + NPCAppearanceConfig.ResourcePath + ".asset";
    const string NpcTemplatePath = "Assets/Resources/NPC_Template.prefab";
    const string ModularPrefabPath = "Assets/URP GanzSe Free Modular Character Pack/Prefabs/Modular Character/GanzSe Free Modular Character Update 1_1.prefab";
    const string RangerPrefabPath = "Assets/JC_StylizedModularCharacters/Prefabs/SM_Ranger_Male.prefab";

    // Space man pack clips: sources of the generated placeholder clips (upright idle, derived walk).
    const string IdleClipPath = "Assets/AssetsStore/FreeAnimatedSpaceMan/animations_mecanim/Idle.FBX";
    const string MoveClipPath = "Assets/AssetsStore/FreeAnimatedSpaceMan/animations_mecanim/Run.FBX";

    const float NpcBodyHeight = 1.8f;
    const float NpcWalkSpeed = 1.3f;
    const float NpcLabelFontSize = 1.8f;
    const float NpcBodyRadius = 0.3f;

    // ───────────────────────── NPC ─────────────────────────

    [MenuItem("Tools/Claudius/Characters/NPC - Build Animator And Config")]
    public static void BuildNpcAnimatorAndConfig()
    {
        AnimatorController controller = BuildNpcController();
        NPCAppearanceConfig config = AssetDatabase.LoadAssetAtPath<NPCAppearanceConfig>(ConfigPath);
        if (config == null)
        {
            config = ScriptableObject.CreateInstance<NPCAppearanceConfig>();
            AssetDatabase.CreateAsset(config, ConfigPath);
        }
        // The rebuilt prefab with the woman's shape and the long hair (lot perso_femme), else the pack's own.
        config.modularCharacterPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(FemaleBodyMenu.ClaudiusPrefabPath)
                                        ?? AssetDatabase.LoadAssetAtPath<GameObject>(ModularPrefabPath);
        config.animatorController = controller;
        EditorUtility.SetDirty(config);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Characters] {NpcControllerPath} + {ConfigPath} ready (prefab: {(config.modularCharacterPrefab != null)}).");
    }

    // Quaternius UAL clips (UALClipImporter): locomotion, talk, carry poses.
    const string UALFolder = "Assets/Animations/UAL";
    const string UALIdlePath = UALFolder + "/Idle_Loop.anim";
    const string UALTalkPath = UALFolder + "/Idle_Talking_Loop.anim";
    const string UALWalkPath = UALFolder + "/Walk_Loop.anim";
    const string UALJogPath = UALFolder + "/Jog_Fwd_Loop.anim";
    const string UALSprintPath = UALFolder + "/Sprint_Loop.anim";
    const string UALTorchPath = UALFolder + "/Idle_Torch_Loop.anim";
    const string UALLanternPath = UALFolder + "/Idle_Lantern_Loop.anim";
    const string MaskFolder = UALFolder + "/Masks";
    const string LeftArmMaskPath = MaskFolder + "/LeftArm.mask";
    const string RightArmMaskPath = MaskFolder + "/RightArm.mask";
    const float MoveEnterSpeed = 0.25f; // idle -> locomotion above this ground speed (m/s)
    const float MoveExitSpeed = 0.2f;

    /// <summary>
    /// NPC controller on the UAL clips: Idle, Move (1D blend tree walk / jog on LocoSpeed, thresholds
    /// at the clips' own ground speeds so the feet stay planted from a stroll to a hurry), Talk,
    /// and the LanternArm layer (right arm, weight driven by <see cref="NPCAnimator"/>).
    /// </summary>
    static AnimatorController BuildNpcController()
    {
        AnimationClip idle = LoadClip(UALIdlePath);
        AnimationClip talk = LoadClip(UALTalkPath) ?? idle;
        AnimationClip walk = LoadClip(UALWalkPath);
        AnimationClip jog = LoadClip(UALJogPath);
        AnimationClip lantern = LoadClip(UALLanternPath);
        if (idle == null || walk == null || jog == null)
        {
            Debug.LogError("[Characters] UAL idle / walk / jog clips not found (Tools/Claudius/Characters/UAL - Import Clips), NPC controller not built.");
            return null;
        }

        EnsureControllerFolder();

        // Rebuilt in place (keeps the GUID, so the config reference survives).
        AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(NpcControllerPath);
        if (controller == null) controller = AnimatorController.CreateAnimatorControllerAtPath(NpcControllerPath);

        foreach (AnimatorControllerParameter p in controller.parameters.ToArray()) controller.RemoveParameter(p);
        controller.AddParameter("Speed", AnimatorControllerParameterType.Float);
        controller.AddParameter(UALLocomotion.LocoSpeedParam, AnimatorControllerParameterType.Float);
        controller.AddParameter(new AnimatorControllerParameter { name = UALLocomotion.MoveRateParam, type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
        controller.AddParameter("IsTalking", AnimatorControllerParameterType.Bool);
        controller.AddParameter(UALLocomotion.PoseParam, AnimatorControllerParameterType.Int);

        while (controller.layers.Length > 1) controller.RemoveLayer(controller.layers.Length - 1);
        AnimatorControllerLayer[] layers = controller.layers;
        layers[0].iKPass = true; // head look-at (NPCAnimator.OnAnimatorIK)
        controller.layers = layers;

        AnimatorStateMachine sm = controller.layers[0].stateMachine;
        ClearStateMachine(sm, controller);

        AnimatorState idleState = sm.AddState("Idle", new Vector3(300, 0, 0));
        idleState.motion = idle;
        AnimatorState moveState = sm.AddState("Move", new Vector3(300, 120, 0));
        moveState.motion = LocomotionTree(controller, "NPC Locomotion", walk, jog, null);
        moveState.speedParameter = UALLocomotion.MoveRateParam;
        moveState.speedParameterActive = true;
        AnimatorState talkState = sm.AddState("Talk", new Vector3(600, 60, 0));
        talkState.motion = talk;
        sm.defaultState = idleState;

        AddTransition(idleState, moveState, 0.2f, "Speed", AnimatorConditionMode.Greater, MoveEnterSpeed);
        AddTransition(moveState, idleState, 0.25f, "Speed", AnimatorConditionMode.Less, MoveExitSpeed);
        AddTransition(idleState, talkState, 0.3f, "IsTalking", AnimatorConditionMode.If, 0f);
        AddTransition(moveState, talkState, 0.3f, "IsTalking", AnimatorConditionMode.If, 0f);
        AddTransition(talkState, idleState, 0.3f, "IsTalking", AnimatorConditionMode.IfNot, 0f);

        AddNpcPoseStates(sm, idleState, new[] { idleState, moveState, talkState });

        if (lantern != null) AddCarryLayer(controller, UALLocomotion.LanternLayer, lantern, ArmMask(RightArmMaskPath, left: false));

        EditorUtility.SetDirty(controller);
        AssetDatabase.SaveAssets();
        return controller;
    }

    /// <summary>
    /// Player controller on the UAL clips, edited in place (crouch / swim states and their
    /// transitions are kept): Idle -> Idle_Loop, Run -> walk / jog blend tree (the player's
    /// 7 m/s plays the jog a bit faster), new Sprint state on IsSprinting, TorchArm layer
    /// (left arm). TorchHoldIK stays as the fallback when the layer is missing.
    /// </summary>
    [MenuItem("Tools/Claudius/Characters/Player - UAL Locomotion")]
    public static void BuildPlayerUALLocomotion()
    {
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(PlayerControllerPath);
        AnimationClip idle = LoadClip(UALIdlePath);
        AnimationClip walk = LoadClip(UALWalkPath);
        AnimationClip jog = LoadClip(UALJogPath);
        AnimationClip sprint = LoadClip(UALSprintPath);
        AnimationClip torch = LoadClip(UALTorchPath);
        if (controller == null || idle == null || walk == null || jog == null || sprint == null)
        {
            Debug.LogError("[Characters] Player controller or UAL locomotion clips missing.");
            return;
        }

        EnsureParameter(controller, UALLocomotion.LocoSpeedParam, AnimatorControllerParameterType.Float, 0f);
        EnsureParameter(controller, UALLocomotion.MoveRateParam, AnimatorControllerParameterType.Float, 1f);
        EnsureParameter(controller, UALLocomotion.SprintRateParam, AnimatorControllerParameterType.Float, 1f);
        EnsureParameter(controller, "IsSprinting", AnimatorControllerParameterType.Bool, 0f);

        AnimatorStateMachine sm = controller.layers[0].stateMachine;
        AnimatorState idleState = sm.states.Select(s => s.state).FirstOrDefault(s => s.name == "Idle");
        AnimatorState runState = sm.states.Select(s => s.state).FirstOrDefault(s => s.name == "Run");
        if (idleState == null || runState == null) { Debug.LogError("[Characters] Idle / Run states not found in the player controller."); return; }

        idleState.motion = idle;
        Motion oldTree = runState.motion as BlendTree;
        runState.motion = LocomotionTree(controller, "Player Locomotion", walk, jog, oldTree as BlendTree);
        runState.speedParameter = UALLocomotion.MoveRateParam;
        runState.speedParameterActive = true;

        foreach (ChildAnimatorState s in sm.states.ToArray())
            if (s.state.name == "Sprint") sm.RemoveState(s.state);
        AnimatorState sprintState = sm.AddState("Sprint", new Vector3(300, 360, 0));
        sprintState.motion = sprint;
        sprintState.speedParameter = UALLocomotion.SprintRateParam;
        sprintState.speedParameterActive = true;
        AddTransition(runState, sprintState, 0.2f, "IsSprinting", AnimatorConditionMode.If, 0f);
        AddTransition(sprintState, runState, 0.25f, "IsSprinting", AnimatorConditionMode.IfNot, 0f);
        AddTransition(sprintState, idleState, 0.25f, "Speed", AnimatorConditionMode.Less, 0.1f);
        // The crouch / swim transitions of Run also apply to Sprint.
        foreach (AnimatorStateTransition t in runState.transitions)
        {
            if (t.destinationState == null || t.destinationState == sprintState || t.destinationState == idleState) continue;
            AnimatorStateTransition copy = sprintState.AddTransition(t.destinationState);
            copy.hasExitTime = t.hasExitTime;
            copy.duration = t.duration;
            foreach (AnimatorCondition c in t.conditions) copy.AddCondition(c.mode, c.threshold, c.parameter);
        }

        if (torch != null) AddCarryLayer(controller, UALLocomotion.TorchLayer, torch, ArmMask(LeftArmMaskPath, left: true));

        EditorUtility.SetDirty(controller);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Characters] {controller.name}: UAL idle / walk-jog tree / sprint + {UALLocomotion.TorchLayer} layer.");
    }

    /// <summary>1D blend tree on LocoSpeed: walk then jog, thresholds at their own ground speeds.</summary>
    static BlendTree LocomotionTree(AnimatorController controller, string name, AnimationClip walk, AnimationClip jog, BlendTree previous)
    {
        if (previous != null && AssetDatabase.IsSubAsset(previous)) AssetDatabase.RemoveObjectFromAsset(previous);
        var tree = new BlendTree
        {
            name = name,
            blendType = BlendTreeType.Simple1D,
            blendParameter = UALLocomotion.LocoSpeedParam,
            useAutomaticThresholds = false,
            hideFlags = HideFlags.HideInHierarchy
        };
        AssetDatabase.AddObjectToAsset(tree, controller);
        tree.AddChild(walk, UALLocomotion.WalkSpeed);
        tree.AddChild(jog, UALLocomotion.JogSpeed);
        return tree;
    }

    /// <summary>Override layer (one looping carry pose) restricted to an arm; weight 0, driven at runtime.</summary>
    static void AddCarryLayer(AnimatorController controller, string layerName, AnimationClip pose, AvatarMask mask)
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
        AnimatorState state = layer.stateMachine.AddState(pose.name, new Vector3(300, 0, 0));
        state.motion = pose;
        layer.stateMachine.defaultState = state;
        controller.layers = layers;
    }

    /// <summary>Humanoid mask with one arm (and its fingers) only, created once.</summary>
    static AvatarMask ArmMask(string path, bool left)
    {
        AvatarMask mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(path);
        if (mask != null) return mask;
        if (!AssetDatabase.IsValidFolder(MaskFolder)) AssetDatabase.CreateFolder(UALFolder, "Masks");
        mask = new AvatarMask();
        for (AvatarMaskBodyPart part = 0; part < AvatarMaskBodyPart.LastBodyPart; part++)
            mask.SetHumanoidBodyPartActive(part, false);
        mask.SetHumanoidBodyPartActive(left ? AvatarMaskBodyPart.LeftArm : AvatarMaskBodyPart.RightArm, true);
        mask.SetHumanoidBodyPartActive(left ? AvatarMaskBodyPart.LeftFingers : AvatarMaskBodyPart.RightFingers, true);
        AssetDatabase.CreateAsset(mask, path);
        return mask;
    }

    /// <summary>Removes every state, sub-asset blend tree and Any State transition of a state machine.</summary>
    static void ClearStateMachine(AnimatorStateMachine sm, AnimatorController controller)
    {
        foreach (ChildAnimatorState s in sm.states.ToArray())
        {
            if (s.state.motion is BlendTree tree && AssetDatabase.IsSubAsset(tree)) AssetDatabase.RemoveObjectFromAsset(tree);
            sm.RemoveState(s.state);
        }
        foreach (AnimatorStateTransition t in sm.anyStateTransitions.ToArray()) sm.RemoveAnyStateTransition(t);
    }

    static void EnsureControllerFolder()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Animations")) AssetDatabase.CreateFolder("Assets", "Animations");
        if (!AssetDatabase.IsValidFolder(ControllerFolder)) AssetDatabase.CreateFolder("Assets/Animations", "Characters");
    }

    static void AddTransition(AnimatorState from, AnimatorState to, float duration, string parameter, AnimatorConditionMode mode, float threshold)
    {
        AnimatorStateTransition t = from.AddTransition(to);
        t.hasExitTime = false;
        t.duration = duration;
        t.AddCondition(mode, threshold, parameter);
    }

    static AnimationClip LoadClip(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        return AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__preview"));
    }

    [MenuItem("Tools/Claudius/Characters/NPC - Upgrade NPC_Template")]
    public static void UpgradeNpcTemplate()
    {
        GameObject root = PrefabUtility.LoadPrefabContents(NpcTemplatePath);
        try
        {
            ReplaceCubeBody(root, moveToFeet: false);
            NPCMovement movement = root.GetComponent<NPCMovement>();
            if (movement != null) movement.moveSpeed = NpcWalkSpeed;
            NPCNameDisplay label = root.GetComponent<NPCNameDisplay>();
            if (label != null) label.fontSize = NpcLabelFontSize;
            PrefabUtility.SaveAsPrefabAsset(root, NpcTemplatePath);
            Debug.Log($"[Characters] NPC_Template : capsule body + NPCAppearance, walk speed {NpcWalkSpeed} m/s.");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    [MenuItem("Tools/Claudius/Characters/NPC - Upgrade NPCs In Open Scene")]
    public static void UpgradeSceneNpcs()
    {
        if (EditorApplication.isPlaying) { Debug.LogWarning("[Characters] Exit Play mode first."); return; }
        int count = 0;
        foreach (NPC npc in Object.FindObjectsByType<NPC>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (EditorUtility.IsPersistent(npc)) continue;
            if (ReplaceCubeBody(npc.gameObject, moveToFeet: true)) count++;
        }
        if (count > 0) EditorSceneManager.MarkAllScenesDirty();
        Debug.Log($"[Characters] {count} scene NPC(s) upgraded (scene not saved).");
    }

    /// <summary>Cube renderer + box → capsule (pivot at feet) + NPCAppearance. False if nothing to do.</summary>
    static bool ReplaceCubeBody(GameObject go, bool moveToFeet)
    {
        bool changed = false;
        BoxCollider box = go.GetComponents<BoxCollider>().FirstOrDefault(b => !b.isTrigger);
        float feetOffset = 0f;
        if (box != null)
        {
            feetOffset = Mathf.Max(0f, box.size.y * 0.5f - box.center.y) * go.transform.lossyScale.y;
            Undo.DestroyObjectImmediate(box);
            changed = true;
        }
        MeshRenderer cube = go.GetComponent<MeshRenderer>();
        if (cube != null) { Undo.DestroyObjectImmediate(cube); changed = true; }
        MeshFilter filter = go.GetComponent<MeshFilter>();
        if (filter != null) { Undo.DestroyObjectImmediate(filter); changed = true; }

        if (!go.GetComponents<CapsuleCollider>().Any(c => !c.isTrigger))
        {
            CapsuleCollider capsule = Undo.AddComponent<CapsuleCollider>(go);
            capsule.direction = 1;
            capsule.radius = NpcBodyRadius;
            capsule.height = NpcBodyHeight;
            capsule.center = new Vector3(0f, NpcBodyHeight * 0.5f, 0f);
            changed = true;
        }
        if (feetOffset > 0f)
        {
            // Pivot now at the feet: triggers keep their world position / footprint.
            float localShift = feetOffset / Mathf.Max(0.0001f, go.transform.lossyScale.y);
            foreach (SphereCollider trigger in go.GetComponents<SphereCollider>().Where(s => s.isTrigger))
            {
                Undo.RecordObject(trigger, "Keep NPC trigger in place");
                trigger.center += Vector3.up * localShift;
            }
            if (moveToFeet)
            {
                Undo.RecordObject(go.transform, "Move NPC pivot to feet");
                go.transform.position -= Vector3.up * feetOffset;
            }
        }
        if (go.GetComponent<NPCAppearance>() == null)
        {
            Undo.AddComponent<NPCAppearance>(go);
            changed = true;
        }
        return changed;
    }

    // ───────────────────────── Upright idle ─────────────────────────

    const string UprightIdlePath = ControllerFolder + "/Idle_Upright.anim";

    // Arms along the body instead of the space man's rifle grip (muscle units, -1..1).
    const float ArmDownUp = -0.62f;
    const float ArmFrontBack = 0.05f;
    const float ForearmStretch = 0.85f;
    const float HandDownUp = 0f;

    /// <summary>
    /// Idle derived from the space man Idle: legs straight (GanzSe bind-pose
    /// muscles), arms relaxed along the body, torso / head breathing kept.
    /// Feet grounded via heightFromFeet.
    /// </summary>
    [MenuItem("Tools/Claudius/Characters/Build Upright Idle Clip")]
    public static AnimationClip BuildUprightIdle()
    {
        AnimationClip source = LoadClip(IdleClipPath);
        if (source == null) { Debug.LogError("[Characters] Idle clip missing."); return null; }

        HumanPose pose = GanzSeBindPose();

        var clip = new AnimationClip { frameRate = source.frameRate };
        float length = source.length;
        foreach (EditorCurveBinding binding in AnimationUtility.GetCurveBindings(source))
        {
            AnimationCurve curve = AnimationUtility.GetEditorCurve(source, binding);
            float? constant = OverrideMuscle(binding.propertyName, pose);
            // Body (hips) position / rotation frozen: with straight legs held in
            // muscle space, any breathing sway of the body slides the feet on the ground.
            // Breathing stays in the spine / chest / neck muscles.
            if (IsBodyCurve(binding.propertyName)) constant = curve.Evaluate(0f);
            if (constant.HasValue) curve = AnimationCurve.Constant(0f, length, constant.Value);
            AnimationUtility.SetEditorCurve(clip, binding, curve);
        }

        AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(source);
        settings.loopTime = true;
        settings.heightFromFeet = true;      // straight legs: keep the soles on the ground
        settings.keepOriginalPositionY = false;
        AnimationUtility.SetAnimationClipSettings(clip, settings);

        return SaveClip(clip, UprightIdlePath);
    }

    /// <summary>Humanoid body (root) motion and foot IK goal curves.</summary>
    static bool IsBodyCurve(string property) =>
        property.StartsWith("RootT.") || property.StartsWith("RootQ.") ||
        property.StartsWith("LeftFootT.") || property.StartsWith("LeftFootQ.") ||
        property.StartsWith("RightFootT.") || property.StartsWith("RightFootQ.");

    /// <summary>Value forcing a muscle curve, null to keep the source animation.</summary>
    static float? OverrideMuscle(string property, HumanPose bindPose)
    {
        // Leg muscles ("Left Upper Leg Front-Back", "Right Foot Up-Down"...): bind pose.
        for (int i = 0; i < HumanTrait.MuscleCount; i++)
        {
            string muscle = HumanTrait.MuscleName[i];
            if (property != muscle) continue;
            if (muscle.Contains("Leg") || muscle.Contains("Foot") || muscle.Contains("Toes")) return bindPose.muscles[i];
            if (muscle.EndsWith("Arm Down-Up")) return ArmDownUp;
            if (muscle.EndsWith("Arm Front-Back")) return ArmFrontBack;
            if (muscle.EndsWith("Arm Twist In-Out")) return 0f;
            if (muscle.EndsWith("Forearm Stretch")) return ForearmStretch;
            if (muscle.EndsWith("Forearm Twist In-Out")) return 0f;
            if (muscle.EndsWith("Hand Down-Up")) return HandDownUp;
            if (muscle.EndsWith("Shoulder Down-Up") || muscle.EndsWith("Shoulder Front-Back")) return 0f;
            return null;
        }
        return null;
    }

    // ───────────────────────── Derived walk ─────────────────────────

    const string DerivedWalkPath = ControllerFolder + "/Walk_Derived.anim";
    const float WalkLegAmplitude = 0.5f;     // share of the run's leg swing kept
    const float WalkTorsoAmplitude = 0.4f;   // share of the run's torso / head motion kept
    const float WalkLegStraighten = 0.6f;    // pull of the legs' mean pose toward standing
    const float WalkArmSwing = 0.45f;        // arm swing from the opposite leg's swing
    const float WalkPlaybackRate = 0.85f;    // slower cadence than the run

    /// <summary>
    /// Walk cycle derived from the space man Run (no humanoid walk clip in the
    /// project): leg and torso amplitude reduced around a straighter mean pose,
    /// arms relaxed and swinging against the legs, slower cadence.
    /// Placeholder until a real walk clip (e.g. Mixamo) is dropped in the Walk state.
    /// </summary>
    [MenuItem("Tools/Claudius/Characters/Build Derived Walk Clip")]
    public static AnimationClip BuildDerivedWalk()
    {
        AnimationClip run = LoadClip(MoveClipPath);
        if (run == null) { Debug.LogError("[Characters] Run clip missing."); return null; }
        HumanPose bindPose = GanzSeBindPose();

        var clip = new AnimationClip { frameRate = run.frameRate };
        float length = run.length / WalkPlaybackRate;
        EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(run);

        AnimationCurve leftLeg = null, rightLeg = null;
        foreach (EditorCurveBinding b in bindings)
        {
            if (b.propertyName == "Left Upper Leg Front-Back") leftLeg = AnimationUtility.GetEditorCurve(run, b);
            if (b.propertyName == "Right Upper Leg Front-Back") rightLeg = AnimationUtility.GetEditorCurve(run, b);
        }

        foreach (EditorCurveBinding b in bindings)
        {
            AnimationCurve source = AnimationUtility.GetEditorCurve(run, b);
            string p = b.propertyName;
            int muscle = System.Array.IndexOf(HumanTrait.MuscleName, p);
            System.Func<float, float> value;

            if (p.EndsWith("Arm Front-Back") && muscle >= 0)
            {
                // Left arm swings with the right leg and vice versa.
                AnimationCurve leg = p.StartsWith("Left") ? rightLeg : leftLeg;
                float legMean = leg != null ? Mean(leg, run.length) : 0f;
                value = t => ArmFrontBack + (leg != null ? (leg.Evaluate(t) - legMean) * WalkArmSwing : 0f);
            }
            else if (muscle >= 0 && IsArmMuscle(p))
            {
                float? constant = OverrideMuscle(p, bindPose);
                if (!constant.HasValue) { AnimationUtility.SetEditorCurve(clip, b, Retime(source, WalkPlaybackRate)); continue; }
                float c = constant.Value;
                value = t => c;
            }
            else if (muscle >= 0 && IsLegMuscle(p))
            {
                float mean = Mean(source, run.length);
                float neutral = Mathf.Lerp(mean, bindPose.muscles[muscle], WalkLegStraighten);
                value = t => neutral + (source.Evaluate(t) - mean) * WalkLegAmplitude;
            }
            else if (muscle >= 0 && (p.Contains("Spine") || p.Contains("Chest") || p.Contains("Neck") || p.Contains("Head")))
            {
                float mean = Mean(source, run.length);
                value = t => mean * WalkTorsoAmplitude + (source.Evaluate(t) - mean) * WalkTorsoAmplitude;
            }
            else
            {
                AnimationUtility.SetEditorCurve(clip, b, Retime(source, WalkPlaybackRate));
                continue;
            }
            AnimationUtility.SetEditorCurve(clip, b, Resample(value, run.length, WalkPlaybackRate, run.frameRate));
        }

        AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(run);
        settings.loopTime = true;
        settings.heightFromFeet = true;
        settings.keepOriginalPositionY = false;
        settings.stopTime = length;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        return SaveClip(clip, DerivedWalkPath);
    }

    static bool IsLegMuscle(string p) => p.Contains("Leg") || p.Contains("Foot") || p.Contains("Toes");
    static bool IsArmMuscle(string p) => p.Contains("Arm") || p.Contains("Forearm") || p.Contains("Hand Down-Up")
                                         || p.Contains("Hand In-Out") || p.Contains("Shoulder");

    static float Mean(AnimationCurve curve, float length)
    {
        const int Samples = 48;
        float sum = 0f;
        for (int i = 0; i < Samples; i++) sum += curve.Evaluate(length * i / Samples);
        return sum / Samples;
    }

    /// <summary>Samples <paramref name="value"/> (source time) into a curve stretched by 1/rate.</summary>
    static AnimationCurve Resample(System.Func<float, float> value, float sourceLength, float rate, float frameRate)
    {
        int frames = Mathf.Max(2, Mathf.CeilToInt(sourceLength * frameRate));
        var keys = new Keyframe[frames + 1];
        for (int i = 0; i <= frames; i++)
        {
            float t = sourceLength * i / frames;
            keys[i] = new Keyframe(t / rate, value(t));
        }
        var curve = new AnimationCurve(keys);
        for (int i = 0; i < keys.Length; i++) curve.SmoothTangents(i, 0f);
        return curve;
    }

    static AnimationCurve Retime(AnimationCurve source, float rate)
    {
        Keyframe[] keys = source.keys;
        for (int i = 0; i < keys.Length; i++)
        {
            keys[i].time /= rate;
            keys[i].inTangent *= rate;
            keys[i].outTangent *= rate;
        }
        return new AnimationCurve(keys);
    }

    static HumanPose GanzSeBindPose()
    {
        GameObject modular = AssetDatabase.LoadAssetAtPath<GameObject>(ModularPrefabPath);
        GameObject probe = Object.Instantiate(modular);
        probe.hideFlags = HideFlags.HideAndDontSave;
        var pose = new HumanPose();
        try { new HumanPoseHandler(probe.GetComponent<Animator>().avatar, probe.transform).GetHumanPose(ref pose); }
        finally { Object.DestroyImmediate(probe); }
        return pose;
    }

    static AnimationClip SaveClip(AnimationClip clip, string path)
    {
        EnsureControllerFolder();
        AnimationClip existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        if (existing != null)
        {
            clip.name = System.IO.Path.GetFileNameWithoutExtension(path); // CopySerialized copies the name too
            EditorUtility.CopySerialized(clip, existing);
            clip = existing;
        }
        else AssetDatabase.CreateAsset(clip, path);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Characters] {path} built.");
        return clip;
    }

    // ───────────────────────── Crouch (stealth) ─────────────────────────

    const string CrouchIdlePath = ControllerFolder + "/Crouch_Idle.anim";
    const string CrouchWalkPath = ControllerFolder + "/Crouch_Walk.anim";
    // Quaternius UAL clips (UALClipImporter), preferred over the generated ones above.
    const string UALCrouchIdlePath = "Assets/Animations/UAL/Crouch_Idle_Loop.anim";
    const string UALCrouchWalkPath = "Assets/Animations/UAL/Crouch_Fwd_Loop.anim";
    const string PlayerControllerPath = "Assets/AssetsStore/FreeAnimatedSpaceMan/animations_mecanim/space_man_controller.controller";

    // Crouch posture targets, measured on the GanzSe body (muscle signs vary per avatar:
    // the muscle values are solved to reach these angles / ratios).
    const float CrouchBodyPitch = 15f;          // hips leaning forward (degrees)
    const float CrouchThighAngle = 70f;         // thigh forward of vertical (degrees)
    const float CrouchLegLengthRatio = 0.6f;    // hip-to-ankle distance / straight leg
    const float CrouchTorsoLean = 30f;          // hips-to-head line forward of vertical (degrees)
    const float CrouchLegSpread = 0.1f;         // Upper Leg In-Out offset
    const float CrouchArmDownUp = -0.45f;       // absolute muscle values (arms tucked in)
    const float CrouchHandForward = 0.2f;       // hands this far in front of the hips (metres)
    const float CrouchForearmStretch = 0.35f;
    const float CrouchHeadPitch = -5f;          // head looking slightly down (degrees)
    const float CrouchWalkLegAmplitude = 0.45f; // share of the run's leg swing (short stride)
    const float CrouchWalkTorsoAmplitude = 0.3f;
    const float CrouchWalkArmSwing = 0.25f;
    const float CrouchWalkPlaybackRate = 0.75f; // slower cadence than the run

    /// <summary>
    /// Crouch_Idle (from the space man Idle: breathing kept in the torso) and
    /// Crouch_Walk (from the Run: short stride, slow cadence), both in humanoid
    /// muscle curves around a crouch pose computed on the GanzSe body (knees bent,
    /// hips low and forward, back bent, arms tucked in, feet flat, eyes forward).
    /// </summary>
    [MenuItem("Tools/Claudius/Characters/Build Crouch Clips")]
    public static string BuildCrouchClips()
    {
        AnimationClip idleSource = LoadClip(IdleClipPath);
        AnimationClip runSource = LoadClip(MoveClipPath);
        if (idleSource == null || runSource == null) { Debug.LogError("[Characters] Idle / Run clips missing."); return "missing clips"; }

        HumanPose bind, crouch;
        string report;
        using (var probe = new PoseProbe())
        {
            bind = Clone(probe.Bind);
            crouch = BuildCrouchPose(probe, out report);
        }
        BuildCrouchClip(idleSource, crouch, bind, CrouchIdlePath, walk: false);
        BuildCrouchClip(runSource, crouch, bind, CrouchWalkPath, walk: true);
        Debug.Log($"[Characters] Crouch clips built. {report}");
        return report;
    }

    /// <summary>Crouch_Idle / Crouch_Walk states + bool Crouch on the player's controller.</summary>
    [MenuItem("Tools/Claudius/Characters/Player - Crouch States")]
    public static void BuildPlayerCrouchStates()
    {
        AnimationClip idle = AssetDatabase.LoadAssetAtPath<AnimationClip>(UALCrouchIdlePath)
                             ?? AssetDatabase.LoadAssetAtPath<AnimationClip>(CrouchIdlePath);
        AnimationClip walk = AssetDatabase.LoadAssetAtPath<AnimationClip>(UALCrouchWalkPath)
                             ?? AssetDatabase.LoadAssetAtPath<AnimationClip>(CrouchWalkPath);
        if (idle == null || walk == null)
        {
            BuildCrouchClips();
            idle = AssetDatabase.LoadAssetAtPath<AnimationClip>(CrouchIdlePath);
            walk = AssetDatabase.LoadAssetAtPath<AnimationClip>(CrouchWalkPath);
        }
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(PlayerControllerPath);
        if (controller == null || idle == null || walk == null) { Debug.LogError("[Characters] Player controller or crouch clips missing."); return; }

        EnsureParameter(controller, "Crouch", AnimatorControllerParameterType.Bool, 0f);
        EnsureParameter(controller, "CrouchAnimSpeed", AnimatorControllerParameterType.Float, 1f);

        AnimatorStateMachine sm = controller.layers[0].stateMachine;
        foreach (ChildAnimatorState s in sm.states.ToArray())
            if (s.state.name == "CrouchIdle" || s.state.name == "CrouchWalk") sm.RemoveState(s.state);
        AnimatorState standIdle = sm.states.Select(s => s.state).FirstOrDefault(s => s.name == "Idle");
        AnimatorState standMove = sm.states.Select(s => s.state).FirstOrDefault(s => s.name == "Run");
        if (standIdle == null || standMove == null) { Debug.LogError("[Characters] Idle / Run states not found in the player controller."); return; }

        AnimatorState crouchIdle = sm.AddState("CrouchIdle", new Vector3(600, -120, 0));
        crouchIdle.motion = idle;
        AnimatorState crouchWalk = sm.AddState("CrouchWalk", new Vector3(600, 0, 0));
        crouchWalk.motion = walk;
        crouchWalk.speedParameter = "CrouchAnimSpeed";
        crouchWalk.speedParameterActive = true;

        AddTransition(standIdle, crouchIdle, 0.25f, "Crouch", AnimatorConditionMode.If, 0f);
        AddTransition(standMove, crouchWalk, 0.25f, "Crouch", AnimatorConditionMode.If, 0f);
        AddTransition(crouchIdle, standIdle, 0.25f, "Crouch", AnimatorConditionMode.IfNot, 0f);
        AddTransition(crouchWalk, standMove, 0.25f, "Crouch", AnimatorConditionMode.IfNot, 0f);
        AddTransition(crouchIdle, crouchWalk, 0.15f, "Speed", AnimatorConditionMode.Greater, 0.1f);
        AddTransition(crouchWalk, crouchIdle, 0.15f, "Speed", AnimatorConditionMode.Less, 0.1f);

        AnimatorControllerLayer[] layers = controller.layers;
        layers[0].iKPass = true; // FootPlantIK / TorchHoldIK
        controller.layers = layers;

        EditorUtility.SetDirty(controller);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Characters] {controller.name}: CrouchIdle / CrouchWalk states + Crouch / CrouchAnimSpeed parameters.");
    }

    static void EnsureParameter(AnimatorController controller, string name, AnimatorControllerParameterType type, float defaultFloat)
    {
        foreach (AnimatorControllerParameter p in controller.parameters)
            if (p.name == name)
            {
                if (p.type == type) return;
                controller.RemoveParameter(p);
                break;
            }
        controller.AddParameter(new AnimatorControllerParameter { name = name, type = type, defaultFloat = defaultFloat });
    }

    /// <summary>GanzSe body used to evaluate muscle poses (HumanPoseHandler), at the origin.</summary>
    sealed class PoseProbe : System.IDisposable
    {
        readonly GameObject go;
        readonly HumanPoseHandler handler;
        readonly Animator animator;
        public readonly HumanPose Bind;

        public PoseProbe()
        {
            go = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(ModularPrefabPath));
            go.hideFlags = HideFlags.HideAndDontSave;
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            animator = go.GetComponent<Animator>();
            handler = new HumanPoseHandler(animator.avatar, go.transform);
            Bind = new HumanPose();
            handler.GetHumanPose(ref Bind);
            Bind = Clone(Bind);
        }

        public void Apply(HumanPose pose) => handler.SetHumanPose(ref pose);
        public Transform Bone(HumanBodyBones bone) => animator.GetBoneTransform(bone);

        public void Dispose()
        {
            handler.Dispose();
            Object.DestroyImmediate(go);
        }
    }

    static HumanPose Clone(HumanPose pose)
    {
        HumanPose copy = pose;
        copy.muscles = (float[])pose.muscles.Clone();
        return copy;
    }

    static int Muscle(string name) => System.Array.IndexOf(HumanTrait.MuscleName, name);

    static void SetMuscle(HumanPose pose, string name, float value)
    {
        int i = Muscle(name);
        if (i >= 0) pose.muscles[i] = Mathf.Clamp(value, -1f, 1f);
    }

    static void SetBoth(HumanPose pose, string suffix, float value)
    {
        SetMuscle(pose, "Left " + suffix, value);
        SetMuscle(pose, "Right " + suffix, value);
    }

    static void AddBoth(HumanPose pose, HumanPose bind, string suffix, float delta)
    {
        SetMuscle(pose, "Left " + suffix, bind.muscles[Muscle("Left " + suffix)] + delta);
        SetMuscle(pose, "Right " + suffix, bind.muscles[Muscle("Right " + suffix)] + delta);
    }

    /// <summary>Pitch (degrees, + = up) of the direction that points forward on this bone in the bind pose.</summary>
    static System.Func<float> PitchOf(PoseProbe probe, HumanBodyBones bone)
    {
        probe.Apply(probe.Bind);
        Transform t = probe.Bone(bone);
        Vector3 localForward = Quaternion.Inverse(t.rotation) * Vector3.forward;
        return () => Mathf.Asin(Mathf.Clamp((t.rotation * localForward).y, -1f, 1f)) * Mathf.Rad2Deg;
    }

    /// <summary>Root of a monotonic function on [lo, hi] (bisection); the best end if no sign change.</summary>
    static float Solve(System.Func<float, float> f, float lo, float hi)
    {
        float flo = f(lo), fhi = f(hi);
        if (Mathf.Sign(flo) == Mathf.Sign(fhi)) return Mathf.Abs(flo) < Mathf.Abs(fhi) ? lo : hi;
        for (int i = 0; i < 24; i++)
        {
            float mid = (lo + hi) * 0.5f;
            float fm = f(mid);
            if (Mathf.Sign(fm) == Mathf.Sign(flo)) { lo = mid; flo = fm; }
            else hi = mid;
        }
        return (lo + hi) * 0.5f;
    }

    static float SoleY(PoseProbe probe) => Mathf.Min(probe.Bone(HumanBodyBones.LeftFoot).position.y, probe.Bone(HumanBodyBones.RightFoot).position.y);

    static HumanPose BuildCrouchPose(PoseProbe probe, out string report)
    {
        HumanPose bind = probe.Bind;
        System.Func<float> footPitch = PitchOf(probe, HumanBodyBones.LeftFoot);
        System.Func<float> headPitch = PitchOf(probe, HumanBodyBones.Head);
        probe.Apply(bind);
        Transform head = probe.Bone(HumanBodyBones.Head), hips = probe.Bone(HumanBodyBones.Hips);
        Transform upperLeg = probe.Bone(HumanBodyBones.LeftUpperLeg), lowerLeg = probe.Bone(HumanBodyBones.LeftLowerLeg);
        Transform foot = probe.Bone(HumanBodyBones.LeftFoot), hand = probe.Bone(HumanBodyBones.LeftHand);
        float standHead = head.position.y - SoleY(probe);
        float bindLegLength = Vector3.Distance(upperLeg.position, foot.position);

        HumanPose pose = Clone(bind);
        pose.bodyRotation = Quaternion.AngleAxis(CrouchBodyPitch, Vector3.right) * bind.bodyRotation;
        AddBoth(pose, bind, "Upper Leg In-Out", CrouchLegSpread);

        // Arms tucked in, hands in front of the body (relative to the hips).
        SetBoth(pose, "Arm Down-Up", CrouchArmDownUp);
        SetBoth(pose, "Forearm Stretch", CrouchForearmStretch);
        SetBoth(pose, "Arm Twist In-Out", 0f);
        SetBoth(pose, "Forearm Twist In-Out", 0f);
        SetBoth(pose, "Shoulder Down-Up", 0f);
        SetBoth(pose, "Shoulder Front-Back", 0f);

        // Muscle values solved on the posed body (positions relative to the hips: the
        // body position of a humanoid pose is its centre of mass, it moves with the pose).
        HumanPose p = pose;
        float spine = Solve(v =>
        {
            SetMuscle(p, "Spine Front-Back", v);
            SetMuscle(p, "Chest Front-Back", v * 0.6f);
            probe.Apply(p);
            Vector3 d = head.position - hips.position;
            return Mathf.Atan2(d.z, d.y) * Mathf.Rad2Deg - CrouchTorsoLean;
        }, -1f, 1f);
        SetMuscle(pose, "Spine Front-Back", spine);
        SetMuscle(pose, "Chest Front-Back", spine * 0.6f);
        // Then the legs (bending the back turns the hips: the body frame is the centre of mass).

        float thigh = Solve(v =>
        {
            SetBoth(p, "Upper Leg Front-Back", v);
            probe.Apply(p);
            Vector3 d = lowerLeg.position - upperLeg.position;
            return Mathf.Atan2(d.z, -d.y) * Mathf.Rad2Deg - CrouchThighAngle;
        }, -1f, 1f);
        SetBoth(pose, "Upper Leg Front-Back", thigh);
        float knee = Solve(v =>
        {
            SetBoth(p, "Lower Leg Stretch", v);
            probe.Apply(p);
            return Vector3.Distance(upperLeg.position, foot.position) / bindLegLength - CrouchLegLengthRatio;
        }, -1f, 1f);
        SetBoth(pose, "Lower Leg Stretch", knee);
        // Feet flat on the ground, eyes forward.
        float footValue = Solve(v => { SetBoth(p, "Foot Up-Down", v); probe.Apply(p); return footPitch(); }, -1f, 1f);
        SetBoth(pose, "Foot Up-Down", footValue);
        float headValue = Solve(v =>
        {
            SetMuscle(p, "Head Nod Down-Up", v);
            SetMuscle(p, "Neck Nod Down-Up", v * 0.5f);
            probe.Apply(p);
            return headPitch() - CrouchHeadPitch;
        }, -1f, 1f);
        SetMuscle(pose, "Head Nod Down-Up", headValue);
        SetMuscle(pose, "Neck Nod Down-Up", headValue * 0.5f);
        // Last, the arms: once the back is bent, hands brought in front of the hips.
        float armFront = Solve(v =>
        {
            SetBoth(p, "Arm Front-Back", v);
            probe.Apply(p);
            return hand.position.z - hips.position.z - CrouchHandForward;
        }, -1f, 1f);
        SetBoth(pose, "Arm Front-Back", armFront);

        probe.Apply(pose);
        Vector3 thighDir = lowerLeg.position - upperLeg.position, torso = head.position - hips.position;
        float crouchHead = head.position.y - SoleY(probe);
        report = $"Crouch head height {crouchHead:F2} m / standing {standHead:F2} m (ratio {crouchHead / Mathf.Max(0.01f, standHead):F2}); " +
                 $"thigh {Mathf.Atan2(thighDir.z, -thighDir.y) * Mathf.Rad2Deg:F0} deg (muscle {thigh:F2}), " +
                 $"leg {Vector3.Distance(upperLeg.position, foot.position) / bindLegLength:F2} (muscle {knee:F2}), " +
                 $"torso {Mathf.Atan2(torso.z, torso.y) * Mathf.Rad2Deg:F0} deg (muscle {spine:F2}), hand {hand.position.z - hips.position.z:F2} m ahead of hips (muscle {armFront:F2}), " +
                 $"foot pitch {footPitch():F1} deg (muscle {footValue:F2}), head pitch {headPitch():F1} deg (muscle {headValue:F2}).";
        return pose;
    }

    static bool IsTorsoMuscle(string p) => p.Contains("Spine") || p.Contains("Chest") || p.Contains("Neck") || p.Contains("Head");

    static AnimationClip BuildCrouchClip(AnimationClip source, HumanPose crouch, HumanPose bind, string path, bool walk)
    {
        float rate = walk ? CrouchWalkPlaybackRate : 1f;
        float length = source.length;
        var clip = new AnimationClip { frameRate = source.frameRate };
        EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(source);
        var covered = new System.Collections.Generic.HashSet<int>();

        AnimationCurve leftLeg = null, rightLeg = null;
        var rootQ = new AnimationCurve[4];
        foreach (EditorCurveBinding b in bindings)
        {
            if (b.propertyName == "Left Upper Leg Front-Back") leftLeg = AnimationUtility.GetEditorCurve(source, b);
            if (b.propertyName == "Right Upper Leg Front-Back") rightLeg = AnimationUtility.GetEditorCurve(source, b);
            int q = System.Array.IndexOf(new[] { "RootQ.x", "RootQ.y", "RootQ.z", "RootQ.w" }, b.propertyName);
            if (q >= 0) rootQ[q] = AnimationUtility.GetEditorCurve(source, b);
        }
        // Body leaning forward: the source's initial body rotation, pitched.
        Quaternion q0 = rootQ.All(c => c != null)
            ? new Quaternion(rootQ[0].Evaluate(0f), rootQ[1].Evaluate(0f), rootQ[2].Evaluate(0f), rootQ[3].Evaluate(0f))
            : Quaternion.identity;
        Quaternion pitched = Quaternion.AngleAxis(CrouchBodyPitch, Vector3.right) * q0;

        foreach (EditorCurveBinding b in bindings)
        {
            AnimationCurve src = AnimationUtility.GetEditorCurve(source, b);
            string p = b.propertyName;
            int m = Muscle(p);
            System.Func<float, float> value;

            if (p.StartsWith("RootQ."))
            {
                float c = pitched[System.Array.IndexOf(new[] { "RootQ.x", "RootQ.y", "RootQ.z", "RootQ.w" }, p)];
                value = t => c;
            }
            else if (IsBodyCurve(p) && !(walk && p.StartsWith("RootT.")))
            {
                float c = src.Evaluate(0f);
                value = t => c;
            }
            else if (m < 0)
            {
                AnimationUtility.SetEditorCurve(clip, b, Retime(src, rate));
                continue;
            }
            else
            {
                covered.Add(m);
                float target = crouch.muscles[m];
                float mean = Mean(src, length);
                if (IsLegMuscle(p))
                    value = walk ? (t => target + (src.Evaluate(t) - mean) * CrouchWalkLegAmplitude) : (System.Func<float, float>)(t => target);
                else if (walk && p.EndsWith("Arm Front-Back"))
                {
                    AnimationCurve leg = p.StartsWith("Left") ? rightLeg : leftLeg;
                    float legMean = leg != null ? Mean(leg, length) : 0f;
                    value = t => target + (leg != null ? (leg.Evaluate(t) - legMean) * CrouchWalkArmSwing : 0f);
                }
                else if (IsArmMuscle(p))
                    value = t => target;
                else if (IsTorsoMuscle(p))
                {
                    float amp = walk ? CrouchWalkTorsoAmplitude : 1f; // idle: breathing kept
                    value = t => target + (src.Evaluate(t) - mean) * amp;
                }
                else
                {
                    AnimationUtility.SetEditorCurve(clip, b, Retime(src, rate));
                    continue;
                }
            }
            AnimationUtility.SetEditorCurve(clip, b, Resample(value, length, rate, source.frameRate));
        }

        // Muscles the source does not animate but the crouch pose changes.
        for (int i = 0; i < HumanTrait.MuscleCount; i++)
        {
            if (covered.Contains(i) || Mathf.Abs(crouch.muscles[i] - bind.muscles[i]) < 1e-3f) continue;
            EditorCurveBinding extra = EditorCurveBinding.FloatCurve("", typeof(Animator), HumanTrait.MuscleName[i]);
            AnimationUtility.SetEditorCurve(clip, extra, AnimationCurve.Constant(0f, length / rate, crouch.muscles[i]));
        }

        AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(source);
        settings.loopTime = true;
        // Body height as authored (RootT.y, calibrated below): "based upon feet" would
        // follow the source's foot goals, which do not match the bent legs.
        settings.heightFromFeet = false;
        settings.keepOriginalPositionY = true;
        settings.stopTime = length / rate;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        GroundFeet(clip);
        return SaveClip(clip, path);
    }

    /// <summary>
    /// Sets the body height (RootT.y) frame by frame so that the lowest foot stands
    /// where it does in the upright idle: with bent legs and a shortened stride, the
    /// source's body height leaves the feet in the air or under the ground.
    /// Sampled on a GanzSe probe at the origin; the gain (foot height per RootT.y
    /// unit) is measured first, then a few correction passes.
    /// </summary>
    static void GroundFeet(AnimationClip clip)
    {
        AnimationClip reference = AssetDatabase.LoadAssetAtPath<AnimationClip>(UprightIdlePath);
        EditorCurveBinding rootY = EditorCurveBinding.FloatCurve("", typeof(Animator), "RootT.y");
        AnimationCurve source = AnimationUtility.GetEditorCurve(clip, rootY);
        if (reference == null || source == null) return;

        GameObject probe = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(ModularPrefabPath));
        probe.hideFlags = HideFlags.HideAndDontSave;
        try
        {
            Animator animator = probe.GetComponent<Animator>();
            Transform left = animator.GetBoneTransform(HumanBodyBones.LeftFoot), right = animator.GetBoneTransform(HumanBodyBones.RightFoot);
            System.Func<AnimationClip, float, float> feetY = (c, time) =>
            {
                probe.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                c.SampleAnimation(probe, time);
                return Mathf.Min(left.position.y, right.position.y);
            };
            float target = feetY(reference, 0f);

            // One key per frame: sampled exactly at its time, each key sets its own frame.
            float length = clip.length;
            int frames = Mathf.Max(1, Mathf.RoundToInt(length * clip.frameRate));
            var keys = new Keyframe[frames + 1];
            for (int i = 0; i <= frames; i++)
            {
                float time = length * i / frames;
                keys[i] = new Keyframe(time, source.Evaluate(time));
            }
            System.Action apply = () =>
            {
                var curve = new AnimationCurve(keys);
                for (int i = 0; i < keys.Length; i++)
                {
                    AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.Linear);
                    AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.Linear);
                }
                AnimationUtility.SetEditorCurve(clip, rootY, curve);
            };

            apply();
            float before = feetY(clip, 0f);
            const float Probe = 0.05f;
            for (int i = 0; i < keys.Length; i++) keys[i].value += Probe;
            apply();
            float gain = (feetY(clip, 0f) - before) / Probe;
            if (Mathf.Abs(gain) < 0.05f) { Debug.LogWarning($"[Characters] {clip.name}: RootT.y has no effect on the feet, not grounded."); return; }

            for (int pass = 0; pass < 4; pass++)
            {
                float worst = 0f;
                for (int i = 0; i < keys.Length; i++)
                {
                    float error = feetY(clip, keys[i].time) - target;
                    worst = Mathf.Max(worst, Mathf.Abs(error));
                    keys[i].value -= error / gain;
                }
                apply();
                if (worst < 0.003f) break;
            }
        }
        finally { Object.DestroyImmediate(probe); }
    }

    // ───────────────────────── Player ─────────────────────────

    const string PlayerSeed = "Player";

    /// <summary>
    /// Player body = GanzSe modular character with a fixed outfit (seed
    /// <see cref="PlayerSeed"/>, no helmet). Default while the Ranger outfit
    /// lacks its base body (head, hands): the JC pack only ships clothes.
    /// </summary>
    [MenuItem("Tools/Claudius/Characters/Player - Modular Body (GanzSe)")]
    public static void DressPlayerModular()
    {
        NPCAppearanceConfig config = AssetDatabase.LoadAssetAtPath<NPCAppearanceConfig>(ConfigPath);
        if (config == null || config.modularCharacterPrefab == null)
        {
            Debug.LogError("[Characters] Run 'NPC - Build Animator And Config' first.");
            return;
        }
        DressPlayer(config.modularCharacterPrefab, "Player modular body", body =>
        {
            var rng = new System.Random(ModularCharacterAssembler.StableHash(PlayerSeed));
            ModularCharacterAssembler.Assemble(body.transform, rng, config, "", helmetChanceOverride: 0f, immediate: true);
            body.transform.localScale = Vector3.one * config.bodyScale;
        }, keepPrefabLink: false);
    }

    /// <summary>Ranger outfit (clothes only: needs the JC base body, absent from the project).</summary>
    [MenuItem("Tools/Claudius/Characters/Player - Dress As Ranger")]
    public static void DressPlayerAsRanger()
    {
        GameObject rangerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(RangerPrefabPath);
        if (rangerPrefab == null) { Debug.LogError("[Characters] Ranger prefab not found."); return; }
        DressPlayer(rangerPrefab, "Dress player as Ranger", body =>
        {
            // Skinned parts ship with MeshColliders: they would collide with the CharacterController.
            foreach (MeshCollider mc in body.GetComponentsInChildren<MeshCollider>(true))
                Undo.DestroyObjectImmediate(mc);
        }, keepPrefabLink: true);
    }

    /// <summary>
    /// Replaces the player's visual model by <paramref name="prefab"/> under a
    /// "Model" child, keeping the existing Animator controller (Speed / Jump /
    /// Swim parameters) and PlayerControllerCC.animator.
    /// </summary>
    static void DressPlayer(GameObject prefab, string undoName, System.Action<GameObject> customize, bool keepPrefabLink)
    {
        if (EditorApplication.isPlaying) { Debug.LogWarning("[Characters] Exit Play mode first."); return; }
        PlayerControllerCC player = Object.FindFirstObjectByType<PlayerControllerCC>();
        if (player == null) { Debug.LogError("[Characters] Player not found."); return; }

        Animator oldAnimator = player.animator != null ? player.animator : player.GetComponentInChildren<Animator>();
        RuntimeAnimatorController controller = oldAnimator != null ? oldAnimator.runtimeAnimatorController : null;

        Transform existing = player.transform.Find("Model");
        if (existing != null)
        {
            if (oldAnimator != null && oldAnimator.transform.IsChildOf(existing)) oldAnimator = null; // re-dress
            Undo.DestroyObjectImmediate(existing.gameObject);
        }
        if (oldAnimator != null) Undo.DestroyObjectImmediate(oldAnimator.gameObject); // space man

        // "Model" stays at the origin (PlayerControllerCC.FixModelPosition resets it);
        // the body inside carries the height offset.
        var model = new GameObject("Model");
        Undo.RegisterCreatedObjectUndo(model, undoName);
        model.transform.SetParent(player.transform, false);
        model.layer = player.gameObject.layer;

        GameObject body = keepPrefabLink
            ? (GameObject)PrefabUtility.InstantiatePrefab(prefab, model.transform)
            : Object.Instantiate(prefab, model.transform);
        body.name = prefab.name;
        body.transform.localPosition = Vector3.zero;
        body.transform.localRotation = Quaternion.identity;
        customize(body);

        Animator animator = body.GetComponent<Animator>();
        animator.runtimeAnimatorController = controller;
        animator.applyRootMotion = false;
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        if (body.GetComponent<FootPlantIK>() == null) Undo.AddComponent<FootPlantIK>(body); // no foot sliding while idle

        // Soles on the ground the CharacterController stands on (its bottom minus skin width).
        CharacterController cc = player.GetComponent<CharacterController>();
        if (cc != null) FitControllerToBody(cc, body.transform, player.transform);
        float ground = cc != null ? cc.center.y - cc.height * 0.5f - cc.skinWidth : 0f;
        body.transform.localPosition = new Vector3(0f, ground - SoleHeight(body.transform, player.transform), 0f);

        var so = new SerializedObject(player);
        so.FindProperty("animator").objectReferenceValue = animator;
        so.ApplyModifiedProperties();

        EditorSceneManager.MarkSceneDirty(player.gameObject.scene);
        Debug.Log($"[Characters] Player body = {prefab.name} (sole offset {body.transform.localPosition.y:F3}, controller {(controller != null ? controller.name : "none")}). Scene not saved.");
    }

    /// <summary>
    /// CharacterController height = body height (sole to head top), bottom kept
    /// where it is (the player stays on the same ground).
    /// </summary>
    static void FitControllerToBody(CharacterController cc, Transform body, Transform pivot)
    {
        float bodyHeight = TopHeight(body, pivot) - SoleHeight(body, pivot);
        if (bodyHeight < 0.5f) return;
        Undo.RecordObject(cc, "Fit player controller");
        float bottom = cc.center.y - cc.height * 0.5f;
        cc.height = bodyHeight;
        cc.center = new Vector3(cc.center.x, bottom + bodyHeight * 0.5f, cc.center.z);
    }

    /// <summary>Upright idle (UAL Idle_Loop when imported) on the player's controller (its Idle state) + IK pass for the torch hand.</summary>
    [MenuItem("Tools/Claudius/Characters/Player - Upright Idle And IK")]
    public static void UpdatePlayerController()
    {
        PlayerControllerCC player = Object.FindFirstObjectByType<PlayerControllerCC>();
        Animator animator = player != null ? (player.animator != null ? player.animator : player.GetComponentInChildren<Animator>()) : null;
        var controller = animator != null ? animator.runtimeAnimatorController as AnimatorController : null;
        if (controller == null) { Debug.LogError("[Characters] Player animator controller not found."); return; }
        AnimationClip upright = LoadClip(UALIdlePath)
                                ?? AssetDatabase.LoadAssetAtPath<AnimationClip>(UprightIdlePath) ?? BuildUprightIdle();
        AnimationClip sourceIdle = LoadClip(IdleClipPath);

        AnimatorControllerLayer[] layers = controller.layers;
        layers[0].iKPass = true;
        controller.layers = layers;

        int replaced = 0;
        foreach (ChildAnimatorState child in controller.layers[0].stateMachine.states)
        {
            bool isIdle = child.state.name == "Idle" || (sourceIdle != null && child.state.motion == sourceIdle);
            if (!isIdle) continue;
            child.state.motion = upright;
            replaced++;
        }
        EditorUtility.SetDirty(controller);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Characters] {controller.name}: {replaced} idle state(s) -> {upright.name}, IK pass on.");
    }

    static float TopHeight(Transform model, Transform pivot) => SkinnedExtent(model, pivot, top: true);
    static float SoleHeight(Transform model, Transform pivot) => SkinnedExtent(model, pivot, top: false);

    /// <summary>
    /// Lowest skinned vertex under <paramref name="model"/> in its current pose,
    /// relative to <paramref name="pivot"/> (renderer bounds are too loose).
    /// </summary>
    static float SkinnedExtent(Transform model, Transform pivot, bool top)
    {
        float min = float.PositiveInfinity, max = float.NegativeInfinity;
        var baked = new Mesh();
        foreach (SkinnedMeshRenderer smr in model.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            smr.BakeMesh(baked, true);
            Matrix4x4 toWorld = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
            foreach (Vector3 v in baked.vertices)
            {
                float y = toWorld.MultiplyPoint3x4(v).y;
                min = Mathf.Min(min, y);
                max = Mathf.Max(max, y);
            }
        }
        Object.DestroyImmediate(baked);
        if (float.IsPositiveInfinity(min)) return 0f;
        return (top ? max : min) - pivot.position.y;
    }
}
