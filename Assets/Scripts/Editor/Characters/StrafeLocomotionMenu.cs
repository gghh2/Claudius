using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// « Player - Strafe Locomotion (2D) » (BACKLOG « vrai strafe en 3e personne »): replaces the motion of the player
/// controller's Run state (the 1D walk / jog tree on LocoSpeed) with a 2D freeform directional tree on LocoX / LocoZ,
/// driven by <see cref="PlayerStrafeLocomotion"/>: UAL walk and jog forward, left, right and backward. The clips are
/// already imported (Tools/Claudius/Characters/UAL - Import Clips). Idempotent; « Player - UAL Locomotion » puts
/// the 1D tree back. The side and backward clips share the forward thresholds (their own ground pace was not measured:
/// a small foot slide sideways is possible, see POSE).
/// </summary>
public static class StrafeLocomotionMenu
{
    const string PlayerControllerPath = "Assets/AssetsStore/FreeAnimatedSpaceMan/animations_mecanim/space_man_controller.controller";
    const string UALFolder = "Assets/Animations/UAL/";
    const string TreeName = "Player Locomotion";

    [MenuItem("Tools/Claudius/Characters/Player - Strafe Locomotion (2D)")]
    public static void Build()
    {
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(PlayerControllerPath);
        if (controller == null) { Debug.LogError("[Characters] Player controller not found: " + PlayerControllerPath); return; }

        AnimationClip walk = Clip("Walk_Loop"), jog = Clip("Jog_Fwd_Loop");
        AnimationClip walkL = Clip("Walk_L_Loop"), walkR = Clip("Walk_R_Loop"), walkB = Clip("Walk_Bwd_Loop");
        AnimationClip jogL = Clip("Jog_Left_Loop"), jogR = Clip("Jog_Right_Loop"), jogB = Clip("Jog_Bwd_Loop");
        if (walk == null || jog == null || jogL == null || jogR == null || jogB == null)
        {
            Debug.LogError("[Characters] UAL clips missing in " + UALFolder + " (run Tools/Claudius/Characters/UAL - Import Clips).");
            return;
        }
        // No walk clip for a side: its jog clip stands in (played at the walk speed's rate by MoveAnimSpeed = 1).
        walkL = walkL != null ? walkL : jogL;
        walkR = walkR != null ? walkR : jogR;
        walkB = walkB != null ? walkB : jogB;

        AnimatorStateMachine sm = controller.layers[0].stateMachine;
        AnimatorState run = sm.states.Select(s => s.state).FirstOrDefault(s => s.name == "Run");
        if (run == null) { Debug.LogError("[Characters] Run state not found in the player controller."); return; }

        EnsureFloat(controller, PlayerStrafeLocomotion.LocoXParam);
        EnsureFloat(controller, PlayerStrafeLocomotion.LocoZParam);

        if (run.motion is BlendTree old && AssetDatabase.IsSubAsset(old)) AssetDatabase.RemoveObjectFromAsset(old);
        var tree = new BlendTree
        {
            name = TreeName,
            blendType = BlendTreeType.FreeformDirectional2D,
            blendParameter = PlayerStrafeLocomotion.LocoXParam,
            blendParameterY = PlayerStrafeLocomotion.LocoZParam,
            useAutomaticThresholds = false,
            hideFlags = HideFlags.HideInHierarchy
        };
        AssetDatabase.AddObjectToAsset(tree, controller);
        float w = UALLocomotion.WalkSpeed, j = UALLocomotion.JogSpeed;
        tree.AddChild(walk, new Vector2(0f, w));
        tree.AddChild(jog, new Vector2(0f, j));
        tree.AddChild(walkL, new Vector2(-w, 0f));
        tree.AddChild(jogL, new Vector2(-j, 0f));
        tree.AddChild(walkR, new Vector2(w, 0f));
        tree.AddChild(jogR, new Vector2(j, 0f));
        tree.AddChild(walkB, new Vector2(0f, -w));
        tree.AddChild(jogB, new Vector2(0f, -j));
        run.motion = tree;

        EditorUtility.SetDirty(controller);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Characters] {controller.name}: Run = 2D strafe tree (LocoX / LocoZ, 8 clips). « Player - UAL Locomotion » puts the 1D tree back.");
    }

    static AnimationClip Clip(string name) => AssetDatabase.LoadAssetAtPath<AnimationClip>(UALFolder + name + ".anim");

    static void EnsureFloat(AnimatorController controller, string name)
    {
        foreach (AnimatorControllerParameter p in controller.parameters)
            if (p.name == name)
            {
                if (p.type == AnimatorControllerParameterType.Float) return;
                controller.RemoveParameter(p);
                break;
            }
        controller.AddParameter(name, AnimatorControllerParameterType.Float);
    }
}
