using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// Body poses and whole-body states on the UAL clips:
/// - NPC controller: seated (stump / ground), lying, driven by the Pose int (<see cref="BodyPose"/>,
///   set by <see cref="NPCAnimator"/>); seated + IsTalking plays Sitting_Talking_Loop;
/// - player controller: jump / fall / land in the base layer, HitReact and BodyState layers for
///   <see cref="PlayerBodyStates"/> (hits, death, sleep, sit), added after the weapon layers;
/// - player crouch walk with the head raised (Crouch_Fwd_Loop looks at the ground).
/// </summary>
public static partial class CharacterSetupMenu
{
    const string UpperBodyMaskPath = MaskFolder + "/UpperBody.mask";
    const string CrouchHeadUpPath = ControllerFolder + "/Crouch_Fwd_HeadUp.anim";
    // Muscle offsets added to Crouch_Fwd_Loop (normalized muscle units, +1 = fully up).
    const float CrouchHeadUpOffset = 0.9f;  // head pitch back to the standing idle (measured)
    const float CrouchNeckUpOffset = 0.6f;
    const float LieDownSpeed = 2f;          // IdleToLay playback in the BodyState layer
    const float GroundSitEnterSpeed = 1.8f;

    static AnimationClip UAL(string clipName) => LoadClip($"{UALFolder}/{clipName}.anim");

    // ───────────────────────── NPC ─────────────────────────

    /// <summary>Pose states of the NPC base layer; entered from <paramref name="from"/> on the Pose value.</summary>
    static void AddNpcPoseStates(AnimatorStateMachine sm, AnimatorState idle, AnimatorState[] from)
    {
        AnimationClip sitEnter = UAL("Sitting_Enter"), sitLoop = UAL("Sitting_Idle_Loop"),
                      sitTalk = UAL("Sitting_Talking_Loop"), sitExit = UAL("Sitting_Exit"),
                      groundEnter = UAL("GroundSit_Enter"), groundLoop = UAL("GroundSit_Idle_Loop"), groundExit = UAL("GroundSit_Exit"),
                      lieDown = UAL("IdleToLay"), getUp = UAL("LayToIdle");
        string pose = UALLocomotion.PoseParam;

        if (sitLoop != null)
        {
            AnimatorState enter = State(sm, "SitSeatEnter", sitEnter ?? sitLoop, 900, -120);
            AnimatorState loop = State(sm, "SitSeat", sitLoop, 1150, -120);
            AnimatorState talk = State(sm, "SitSeatTalk", sitTalk ?? sitLoop, 1150, -40);
            AnimatorState exit = State(sm, "SitSeatExit", sitExit ?? idle.motion, 1400, -120);
            foreach (AnimatorState s in from) AddTransition(s, enter, 0.3f, pose, AnimatorConditionMode.Equals, (int)BodyPose.SitSeat);
            AddExitTransition(enter, loop, 0.95f, 0.2f);
            AddTransition(loop, talk, 0.4f, "IsTalking", AnimatorConditionMode.If, 0f);
            AddTransition(talk, loop, 0.4f, "IsTalking", AnimatorConditionMode.IfNot, 0f);
            AddTransition(loop, exit, 0.25f, pose, AnimatorConditionMode.NotEqual, (int)BodyPose.SitSeat);
            AddTransition(talk, exit, 0.25f, pose, AnimatorConditionMode.NotEqual, (int)BodyPose.SitSeat);
            AddTransition(enter, exit, 0.25f, pose, AnimatorConditionMode.NotEqual, (int)BodyPose.SitSeat);
            AddExitTransition(exit, idle, 0.9f, 0.25f);
        }
        else Debug.LogWarning("[Characters] Sitting_Idle_Loop missing: no SitSeat pose.");

        AnimatorState groundLoopState = null;
        if (groundLoop != null)
        {
            AnimatorState enter = State(sm, "SitGroundEnter", groundEnter ?? groundLoop, 900, 200);
            groundLoopState = State(sm, "SitGround", groundLoop, 1150, 200);
            AnimatorState exit = State(sm, "SitGroundExit", groundExit ?? idle.motion, 1400, 200);
            foreach (AnimatorState s in from) AddTransition(s, enter, 0.3f, pose, AnimatorConditionMode.Equals, (int)BodyPose.SitGround);
            AddExitTransition(enter, groundLoopState, 0.95f, 0.2f);
            AddTransition(groundLoopState, exit, 0.25f, pose, AnimatorConditionMode.Equals, (int)BodyPose.Stand);
            AddTransition(enter, exit, 0.25f, pose, AnimatorConditionMode.Equals, (int)BodyPose.Stand);
            AddExitTransition(exit, idle, 0.9f, 0.25f);
        }
        else Debug.LogWarning("[Characters] GroundSit_Idle_Loop missing: no SitGround pose.");

        if (lieDown != null)
        {
            AnimatorState lie = State(sm, "Lie", lieDown, 900, 320);   // not looping: holds the lying frame
            AnimatorState up = State(sm, "LieGetUp", getUp ?? idle.motion, 1150, 320);
            foreach (AnimatorState s in from) AddTransition(s, lie, 0.4f, pose, AnimatorConditionMode.Equals, (int)BodyPose.Lie);
            if (groundLoopState != null) AddTransition(groundLoopState, lie, 0.6f, pose, AnimatorConditionMode.Equals, (int)BodyPose.Lie);
            AddTransition(lie, up, 0.3f, pose, AnimatorConditionMode.NotEqual, (int)BodyPose.Lie);
            AddExitTransition(up, idle, 0.9f, 0.25f);
        }
        else Debug.LogWarning("[Characters] IdleToLay missing: no Lie pose.");
    }

    // ───────────────────────── Player ─────────────────────────

    [MenuItem("Tools/Claudius/Characters/Player - Body States")]
    public static void BuildPlayerBodyStates()
    {
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(PlayerControllerPath);
        if (controller == null) { Debug.LogError("[Characters] Player controller not found: " + PlayerControllerPath); return; }

        int missing = 0;
        BuildJumpStates(controller, ref missing);

        string[] hits = { "Hit_Chest", "Hit_Stomach", "Hit_Shoulder_L", "Hit_Shoulder_R", "Hit_Head" };
        AnimatorStateMachine hitSm = AddStateLayer(controller, PlayerBodyStates.HitLayer, UpperBodyMask());
        AddClipStates(hitSm, hits, ref missing);

        string[] body = { "Death01", "Death02", "IdleToLay", "LayToIdle", "GroundSit_Enter", "GroundSit_Idle_Loop", "GroundSit_Exit",
                          "Sitting_Enter", "Sitting_Idle_Loop", "Sitting_Exit" }; // Sitting_*: fire seat (PlayerFireSeat)
        AnimatorStateMachine bodySm = AddStateLayer(controller, PlayerBodyStates.BodyLayer, null);
        AddClipStates(bodySm, body, ref missing);
        AnimatorState sitEnter = Find(bodySm, "GroundSit_Enter"), sitLoop = Find(bodySm, "GroundSit_Idle_Loop");
        if (sitEnter != null && sitLoop != null) AddExitTransition(sitEnter, sitLoop, 0.95f, 0.2f);
        AnimatorState seatEnter = Find(bodySm, "Sitting_Enter"), seatLoop = Find(bodySm, "Sitting_Idle_Loop");
        if (seatEnter != null && seatLoop != null) AddExitTransition(seatEnter, seatLoop, 0.95f, 0.2f);
        // The time-skip lapse lasts 3-5 s: lying down / sitting must be over well before it ends.
        AnimatorState lieDown = Find(bodySm, "IdleToLay");
        if (lieDown != null) lieDown.speed = LieDownSpeed;
        if (sitEnter != null) sitEnter.speed = GroundSitEnterSpeed;

        MoveLayersLast(controller);
        EditorUtility.SetDirty(controller);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Characters] {controller.name}: jump / fall / land states, layers {PlayerBodyStates.HitLayer} and " +
                  $"{PlayerBodyStates.BodyLayer} (last: over the weapon layers); {missing} clip(s) missing.");
    }

    /// <summary>
    /// Puts HitReact then BodyState at the end of the layer stack, whatever the current order
    /// (the weapon menu re-appends WeaponArms / BodyAction when it runs): death, sleep and sit
    /// must override a drawn weapon. Also run by PlayerBodyStates' order check (menu below).
    /// </summary>
    [MenuItem("Tools/Claudius/Characters/Player - Body State Layers On Top")]
    public static void MoveBodyStateLayersLast()
    {
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(PlayerControllerPath);
        if (controller == null) return;
        if (MoveLayersLast(controller))
        {
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
        }
        Debug.Log("[Characters] Layer order: " + string.Join(" > ", controller.layers.Select(l => l.name)));
    }

    /// <summary>Reorders the layers so HitReact and BodyState are last; true if the order changed.</summary>
    static bool MoveLayersLast(AnimatorController controller)
    {
        AnimatorControllerLayer[] layers = controller.layers;
        string[] last = { PlayerBodyStates.HitLayer, PlayerBodyStates.BodyLayer };
        var ordered = layers.Where(l => !last.Contains(l.name)).ToList();
        foreach (string name in last)
            ordered.AddRange(layers.Where(l => l.name == name));
        if (ordered.Select(l => l.name).SequenceEqual(layers.Select(l => l.name))) return false;
        controller.layers = ordered.ToArray();
        return true;
    }

    /// <summary>JumpStart (Jump trigger), Airborne (Falling), Land (IsGrounded) in the base layer, rebuilt in place.</summary>
    static void BuildJumpStates(AnimatorController controller, ref int missing)
    {
        AnimationClip start = UAL("Jump_Start"), loop = UAL("Jump_Loop"), land = UAL("Jump_Land");
        if (start == null || loop == null || land == null) { missing++; Debug.LogWarning("[Characters] Jump_Start / Jump_Loop / Jump_Land missing."); return; }

        EnsureParameter(controller, "Jump", AnimatorControllerParameterType.Trigger, 0f);
        EnsureParameter(controller, "IsGrounded", AnimatorControllerParameterType.Bool, 0f);
        EnsureParameter(controller, "Falling", AnimatorControllerParameterType.Bool, 0f);
        EnsureParameter(controller, "IsSwimming", AnimatorControllerParameterType.Bool, 0f);

        AnimatorStateMachine sm = controller.layers[0].stateMachine;
        string[] names = { "JumpStart", "Airborne", "Land" };
        foreach (AnimatorStateTransition t in sm.anyStateTransitions.ToArray())
            if (t.destinationState != null && names.Contains(t.destinationState.name)) sm.RemoveAnyStateTransition(t);
        foreach (ChildAnimatorState s in sm.states.ToArray())
            if (names.Contains(s.state.name)) sm.RemoveState(s.state);

        AnimatorState idle = Find(sm, "Idle"), run = Find(sm, "Run"), swimIdle = Find(sm, "SwimIdle");
        if (idle == null || run == null) { Debug.LogError("[Characters] Idle / Run states not found in the player controller."); return; }

        AnimatorState jumpStart = State(sm, "JumpStart", start, -300, 300);
        AnimatorState airborne = State(sm, "Airborne", loop, -300, 400);
        AnimatorState landState = State(sm, "Land", land, -300, 500);

        AnimatorStateTransition toJump = sm.AddAnyStateTransition(jumpStart);
        toJump.hasExitTime = false;
        toJump.duration = 0.1f;
        toJump.canTransitionToSelf = false;
        toJump.AddCondition(AnimatorConditionMode.If, 0f, "Jump");
        toJump.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsSwimming");

        AnimatorStateTransition toAir = sm.AddAnyStateTransition(airborne);
        toAir.hasExitTime = false;
        toAir.duration = 0.15f; // short drops: the loop must show before landing
        toAir.canTransitionToSelf = false;
        toAir.AddCondition(AnimatorConditionMode.If, 0f, "Falling");
        toAir.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsSwimming");

        AddExitTransition(jumpStart, airborne, 0.9f, 0.15f);
        AnimatorStateTransition hop = jumpStart.AddTransition(landState); // short hop: down before the loop
        hop.hasExitTime = true;
        hop.exitTime = 0.5f;
        hop.duration = 0.1f;
        hop.AddCondition(AnimatorConditionMode.If, 0f, "IsGrounded");
        AddTransition(airborne, landState, 0.08f, "IsGrounded", AnimatorConditionMode.If, 0f);
        if (swimIdle != null) AddTransition(airborne, swimIdle, 0.3f, "IsSwimming", AnimatorConditionMode.If, 0f);

        AnimatorStateTransition landToRun = landState.AddTransition(run);
        landToRun.hasExitTime = true;
        landToRun.exitTime = 0.3f;
        landToRun.duration = 0.15f;
        landToRun.AddCondition(AnimatorConditionMode.Greater, 0.1f, "Speed");
        AddExitTransition(landState, idle, 0.7f, 0.2f);
    }

    [MenuItem("Tools/Claudius/Characters/Player - Crouch Head Up")]
    public static void BuildCrouchHeadUp()
    {
        AnimationClip source = AssetDatabase.LoadAssetAtPath<AnimationClip>(UALCrouchWalkPath);
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(PlayerControllerPath);
        if (source == null || controller == null) { Debug.LogError("[Characters] Crouch_Fwd_Loop or player controller missing."); return; }

        EnsureControllerFolder();
        var clip = Object.Instantiate(source);
        clip.name = System.IO.Path.GetFileNameWithoutExtension(CrouchHeadUpPath);
        int edited = 0;
        foreach (EditorCurveBinding b in AnimationUtility.GetCurveBindings(clip))
        {
            float offset = b.propertyName == "Head Nod Down-Up" ? CrouchHeadUpOffset
                         : b.propertyName == "Neck Nod Down-Up" ? CrouchNeckUpOffset : 0f;
            if (offset == 0f) continue;
            AnimationCurve curve = AnimationUtility.GetEditorCurve(clip, b);
            Keyframe[] keys = curve.keys;
            for (int i = 0; i < keys.Length; i++) keys[i].value = Mathf.Clamp(keys[i].value + offset, -1f, 1f);
            curve.keys = keys;
            AnimationUtility.SetEditorCurve(clip, b, curve);
            edited++;
        }
        if (edited == 0) Debug.LogWarning("[Characters] Crouch_Fwd_Loop has no head / neck muscle curve: nothing raised.");
        clip = SaveClip(clip, CrouchHeadUpPath);

        int replaced = 0;
        foreach (AnimatorControllerLayer layer in controller.layers)
            foreach (ChildAnimatorState s in layer.stateMachine.states)
                if (s.state.motion == source) { s.state.motion = clip; replaced++; }
        EditorUtility.SetDirty(controller);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Characters] {clip.name}: head +{CrouchHeadUpOffset}, neck +{CrouchNeckUpOffset} ({edited} curves), {replaced} state(s) switched.");
    }

    // ───────────────────────── Helpers ─────────────────────────

    static AnimatorState State(AnimatorStateMachine sm, string name, Motion motion, float x, float y)
    {
        AnimatorState s = sm.AddState(name, new Vector3(x, y, 0));
        s.motion = motion;
        return s;
    }

    static AnimatorState Find(AnimatorStateMachine sm, string name) =>
        sm.states.Select(s => s.state).FirstOrDefault(s => s.name == name);

    static void AddExitTransition(AnimatorState from, AnimatorState to, float exitTime, float duration)
    {
        AnimatorStateTransition t = from.AddTransition(to);
        t.hasExitTime = true;
        t.exitTime = exitTime;
        t.duration = duration;
    }

    /// <summary>Override layer appended last (an existing one of that name is replaced), weight 0, Empty default state.</summary>
    static AnimatorStateMachine AddStateLayer(AnimatorController controller, string layerName, AvatarMask mask)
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
        AnimatorState empty = layer.stateMachine.AddState(PlayerBodyStates.EmptyState, new Vector3(300, 0, 0));
        layer.stateMachine.defaultState = empty;
        controller.layers = layers;
        return layer.stateMachine;
    }

    static void AddClipStates(AnimatorStateMachine sm, string[] clipNames, ref int missing)
    {
        for (int i = 0; i < clipNames.Length; i++)
        {
            AnimationClip clip = UAL(clipNames[i]);
            if (clip == null) { missing++; Debug.LogWarning($"[Characters] UAL clip missing: {clipNames[i]}"); continue; }
            State(sm, clipNames[i], clip, 300, 60 + 50 * i);
        }
    }

    /// <summary>Spine, head, arms and hands (legs keep their own animation); shared with the weapon layers.</summary>
    static AvatarMask UpperBodyMask()
    {
        var mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(UpperBodyMaskPath);
        if (mask != null) return mask;
        if (!AssetDatabase.IsValidFolder(MaskFolder)) AssetDatabase.CreateFolder(UALFolder, "Masks");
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
