#if UNITY_EDITOR
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Claudius.EditorTools
{
    /// <summary>
    /// Adds swimming to the player's Animator Controller: parameters IsSwimming
    /// (bool) + SwimSpeed (float, 1 = normal stroke), states "Swim" and "SwimIdle"
    /// reached from Any State, back to Idle when IsSwimming turns false.
    ///
    /// Motions: humanoid clips found in <see cref="SwimClipFolder"/> (a clip whose
    /// name contains "tread" = SwimIdle, any other = Swim, e.g. Mixamo
    /// "Swimming" / "Treading Water"). Without clips: Run slowed down (Swim) and
    /// Idle (SwimIdle). Idempotent: run it again after dropping new clips.
    /// </summary>
    public static class SwimAnimatorSetup
    {
        const string ControllerPath = "Assets/AssetsStore/FreeAnimatedSpaceMan/animations_mecanim/space_man_controller.controller";
        public const string SwimClipFolder = "Assets/Models/Player/Swim";
        const string SwimState = "Swim";
        const string SwimIdleState = "SwimIdle";
        const string IsSwimming = "IsSwimming";
        const string SwimSpeed = "SwimSpeed";
        const float MovingThreshold = 0.15f;
        // Run played as a swim stroke: slower than the run cycle.
        const float FallbackSwimPlaybackSpeed = 0.6f;

        [MenuItem("Tools/Claudius/Player/Setup Swim Animator States", priority = 61)]
        public static void Setup()
        {
            Debug.Log("[Swim] " + Apply());
        }

        public static string Apply()
        {
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (controller == null) return "Animator Controller not found: " + ControllerPath;

            AddParameterIfMissing(controller, IsSwimming, AnimatorControllerParameterType.Bool);
            AddParameterIfMissing(controller, SwimSpeed, AnimatorControllerParameterType.Float);

            AnimatorStateMachine machine = controller.layers[0].stateMachine;
            AnimatorState idle = FindState(machine, "Idle");
            AnimatorState run = FindState(machine, "Run");
            if (idle == null || run == null) return "States Idle / Run not found in " + ControllerPath;

            AnimationClip swimClip, treadClip;
            FindSwimClips(out swimClip, out treadClip);

            AnimatorState swim = FindOrAddState(machine, SwimState, new Vector3(520f, 220f, 0f));
            swim.motion = swimClip != null ? swimClip : run.motion;
            swim.speed = swimClip != null ? 1f : FallbackSwimPlaybackSpeed;
            swim.speedParameter = SwimSpeed;
            swim.speedParameterActive = true;

            AnimatorState swimIdle = FindOrAddState(machine, SwimIdleState, new Vector3(520f, 320f, 0f));
            swimIdle.motion = treadClip != null ? treadClip : idle.motion;
            swimIdle.speed = 1f;
            swimIdle.speedParameterActive = false;

            // Rebuild the transitions (idempotent).
            foreach (AnimatorStateTransition t in machine.anyStateTransitions.ToArray())
                if (t.destinationState == swim || t.destinationState == swimIdle)
                    machine.RemoveAnyStateTransition(t);
            foreach (AnimatorStateTransition t in swim.transitions.ToArray()) swim.RemoveTransition(t);
            foreach (AnimatorStateTransition t in swimIdle.transitions.ToArray()) swimIdle.RemoveTransition(t);

            AnimatorStateTransition toSwim = AddAnyState(machine, swim);
            toSwim.AddCondition(AnimatorConditionMode.Greater, MovingThreshold, SwimSpeed);
            AnimatorStateTransition toSwimIdle = AddAnyState(machine, swimIdle);
            toSwimIdle.AddCondition(AnimatorConditionMode.Less, MovingThreshold, SwimSpeed);

            AddExit(swim, idle);
            AddExit(swimIdle, idle);

            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            return string.Format("Swim states ready. Swim = {0}, SwimIdle = {1}.",
                swimClip != null ? swimClip.name : "Run x" + FallbackSwimPlaybackSpeed + " (fallback)",
                treadClip != null ? treadClip.name : "Idle (fallback)");
        }

        static AnimatorStateTransition AddAnyState(AnimatorStateMachine machine, AnimatorState destination)
        {
            AnimatorStateTransition t = machine.AddAnyStateTransition(destination);
            t.canTransitionToSelf = false;
            t.hasExitTime = false;
            t.duration = 0.3f;
            t.AddCondition(AnimatorConditionMode.If, 0f, IsSwimming);
            return t;
        }

        static void AddExit(AnimatorState from, AnimatorState to)
        {
            AnimatorStateTransition t = from.AddTransition(to);
            t.hasExitTime = false;
            t.duration = 0.3f;
            t.AddCondition(AnimatorConditionMode.IfNot, 0f, IsSwimming);
        }

        static void AddParameterIfMissing(AnimatorController controller, string name, AnimatorControllerParameterType type)
        {
            if (controller.parameters.Any(p => p.name == name)) return;
            controller.AddParameter(name, type);
        }

        static AnimatorState FindState(AnimatorStateMachine machine, string name)
        {
            foreach (ChildAnimatorState child in machine.states)
                if (child.state.name == name) return child.state;
            return null;
        }

        static AnimatorState FindOrAddState(AnimatorStateMachine machine, string name, Vector3 position)
        {
            AnimatorState state = FindState(machine, name);
            return state != null ? state : machine.AddState(name, position);
        }

        /// <summary>Humanoid clips in the swim folder: "tread" in the name = treading water, otherwise swimming.</summary>
        static void FindSwimClips(out AnimationClip swim, out AnimationClip tread)
        {
            swim = null;
            tread = null;
            if (!AssetDatabase.IsValidFolder(SwimClipFolder)) return;

            foreach (string guid in AssetDatabase.FindAssets("t:AnimationClip", new[] { SwimClipFolder }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
                {
                    var clip = asset as AnimationClip;
                    if (clip == null || clip.name.StartsWith("__preview__")) continue;
                    string key = (System.IO.Path.GetFileNameWithoutExtension(path) + " " + clip.name).ToLowerInvariant();
                    if (key.Contains("tread")) { if (tread == null) tread = clip; }
                    else if (swim == null) swim = clip;
                }
            }
        }
    }
}
#endif
