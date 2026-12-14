using UnityEngine;

/// <summary>
/// Shared numbers and helpers for the humanoid controllers built on the Quaternius UAL clips
/// (player and NPCs, see CharacterSetupMenu / UALClipImporter):
/// - natural ground speeds of the locomotion clips on the GanzSe body (measured on the UAL
///   root-motion files, 1.83 m mannequin, scaled by the avatars' human scales 0.963 / 1.027);
///   they are the 1D blend tree thresholds, so the blend keeps the feet planted between them;
/// - the playback rate above the fastest clip;
/// - the weight fade of the carry-pose layers (torch / lantern arm);
/// - the body poses of the NPC controller (Pose int parameter) and the seat geometry of the
///   Sitting clips.
/// </summary>
public enum BodyPose { Stand = 0, SitSeat = 1, SitGround = 2, Lie = 3 }

public static class UALLocomotion
{
    public const string PoseParam = "Pose";               // NPC controller: (int)BodyPose
    // Sitting_Idle_Loop on the 1.83 m mannequin (scaled by the body scale): hips height above the
    // feet and hips ahead of the root, i.e. where the seat surface must be. Measured in the editor.
    public const float SeatHipsHeight = 0.48f;
    public const float SeatHipsForward = -0.25f;

    public const float WalkSpeed = 0.92f;   // Walk_Loop
    public const float JogSpeed = 5.0f;     // Jog_Fwd_Loop
    public const float SprintSpeed = 6.9f;  // Sprint_Loop (planted-foot speed measured in game, 2026-12-14; 7.7 slid the feet)
    public const float MaxRate = 1.6f;      // playback rate cap above the fastest clip

    public const string LocoSpeedParam = "LocoSpeed";     // blend tree parameter (m/s, body scale removed)
    public const string MoveRateParam = "MoveAnimSpeed";  // locomotion state speed multiplier
    public const string SprintRateParam = "SprintAnimSpeed";
    public const string TorchLayer = "TorchArm";          // left arm: Idle_Torch_Loop
    public const string LanternLayer = "LanternArm";      // right arm: Idle_Lantern_Loop

    /// <summary>Playback rate once the speed exceeds the clip's own (1 below it).</summary>
    public static float RateAbove(float speed, float clipSpeed)
    {
        return Mathf.Clamp(speed / Mathf.Max(0.01f, clipSpeed), 1f, MaxRate);
    }

    /// <summary>Playback rate matching <paramref name="speed"/> on both sides of the clip's own pace
    /// (a run slower than the sprint clip plays it slower instead of sliding the feet).</summary>
    public static float RateNear(float speed, float clipSpeed)
    {
        return Mathf.Clamp(speed / Mathf.Max(0.01f, clipSpeed), MinRate, MaxRate);
    }

    public const float MinRate = 0.6f;      // playback rate floor below a clip's own pace

    /// <summary>Moves a layer's weight toward on / off at <paramref name="rate"/> per second (no-op without the layer).</summary>
    public static void FadeLayer(Animator animator, int layer, bool on, float rate = 4f)
    {
        if (animator == null || layer < 0 || layer >= animator.layerCount) return;
        float w = Mathf.MoveTowards(animator.GetLayerWeight(layer), on ? 1f : 0f, rate * Time.deltaTime);
        animator.SetLayerWeight(layer, w);
    }
}
