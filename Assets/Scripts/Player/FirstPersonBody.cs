using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Player body side of the first-person view: gives the eye point (on the
/// humanoid head bone) and hides the head parts while the view is active.
/// Head parts (hair, eyes, nose, ears, helmet... of the GanzSe modular body)
/// switch to "shadows only", so the player still casts a full shadow. The
/// head skin belongs to the body mesh: the camera sits inside it and its
/// back faces are culled.
/// Added on the player at runtime by <see cref="CameraFollow"/>: nothing to
/// place in the scene.
/// </summary>
public class FirstPersonBody : MonoBehaviour
{
    [Tooltip("Eye point relative to the head bone, in meters at body scale 1 (x right, y up, z forward of the body).")]
    public Vector3 eyeOffset = new Vector3(0f, 0.11f, 0.1f);
    [Tooltip("Eye height above the feet when the rig has no head bone (m).")]
    public float fallbackEyeHeight = 1.7f;
    [Tooltip("How fast the eye follows the animated head (1/s): filters the animation's head bob, " +
             "the player's own movement is never delayed.")]
    public float headBobFilter = 12f;

    // GanzSe category folders and common head part names, matched on whole words.
    static readonly Regex HeadPartPattern = new Regex(
        @"(?<![a-z])(hairs?|heads?|helmets?|hats?|face|eyes?|eyebrows?|brows?|beards?|noses?|ears?)(?![a-z])",
        RegexOptions.Compiled);

    Animator animator;
    Transform head;
    readonly List<Renderer> headRenderers = new List<Renderer>();
    readonly List<ShadowCastingMode> savedModes = new List<ShadowCastingMode>();
    bool hidden;
    Vector3 smoothedLocalEye;
    bool eyeInitialized;

    /// <summary>True while the head parts are hidden (first-person view active).</summary>
    public bool HeadHidden => hidden;

    void Awake() => Resolve();

    void Resolve()
    {
        PlayerControllerCC controller = GetComponent<PlayerControllerCC>();
        animator = controller != null && controller.animator != null
            ? controller.animator
            : GetComponentInChildren<Animator>();
        head = animator != null && animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.Head) : null;
        if (head == null && animator != null) head = FindByName(animator.transform, "head");

        headRenderers.Clear();
        Transform root = animator != null ? animator.transform : transform;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            if (IsHeadPart(r.transform, root)) headRenderers.Add(r);

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
            Debug.Log($"[FirstPerson] Head bone: {(head != null ? head.name : "none")}, {headRenderers.Count} head part(s) to hide.");
    }

    static bool IsHeadPart(Transform t, Transform root)
    {
        for (Transform p = t; p != null && p != root; p = p.parent)
            if (HeadPartPattern.IsMatch(p.name.ToLowerInvariant())) return true;
        return false;
    }

    static Transform FindByName(Transform root, string token)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            if (t.name.ToLowerInvariant().Contains(token)) return t;
        return null;
    }

    /// <summary>
    /// Eye point this frame. Call after the animation (LateUpdate). The body's
    /// own motion is followed exactly; only the head's sway relative to the
    /// body is low-pass filtered, frame-rate independently.
    /// </summary>
    public Vector3 GetEyePosition()
    {
        if (animator == null) Resolve();
        Vector3 rawWorld;
        if (head != null)
        {
            float scale = animator != null ? animator.transform.lossyScale.y : 1f;
            rawWorld = head.position + transform.rotation * (eyeOffset * scale);
        }
        else
        {
            rawWorld = transform.position + Vector3.up * fallbackEyeHeight;
        }

        Vector3 rawLocal = Quaternion.Inverse(transform.rotation) * (rawWorld - transform.position);
        if (!eyeInitialized || headBobFilter <= 0f)
        {
            smoothedLocalEye = rawLocal;
            eyeInitialized = true;
        }
        else
        {
            float k = 1f - Mathf.Exp(-headBobFilter * Time.deltaTime);
            smoothedLocalEye = Vector3.Lerp(smoothedLocalEye, rawLocal, k);
        }
        return transform.position + transform.rotation * smoothedLocalEye;
    }

    /// <summary>Hides (shadows only) or restores the head parts.</summary>
    public void SetHeadHidden(bool hide)
    {
        if (hide == hidden) return;
        if (hide)
        {
            if (headRenderers.Count == 0) Resolve();
            savedModes.Clear();
            foreach (Renderer r in headRenderers)
            {
                savedModes.Add(r != null ? r.shadowCastingMode : ShadowCastingMode.On);
                if (r != null) r.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            }
            eyeInitialized = false;
        }
        else
        {
            for (int i = 0; i < headRenderers.Count && i < savedModes.Count; i++)
                if (headRenderers[i] != null) headRenderers[i].shadowCastingMode = savedModes[i];
        }
        hidden = hide;
    }

    void OnDisable() => SetHeadHidden(false);

    /// <summary>The head parts were swapped (character look, PlayerLook): find them again, keep the view state.</summary>
    public void RefreshParts()
    {
        bool wasHidden = hidden;
        SetHeadHidden(false);
        Resolve();
        if (wasHidden) SetHeadHidden(true);
    }
}
