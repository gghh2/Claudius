using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 3D preview of the character creator (lot mp_perso): a GanzSe modular body in its idle pose, two neutral
/// lights and a camera rendering into a texture shown by the creator's RawImage. Everything sits far from the
/// menu scene, on its own layer (camera and lights see only it), without shadows: the menu scene neither shows
/// in the preview nor gets lit by it. Built in code, destroyed with the creator: no scene change.
/// </summary>
public sealed class CharacterPreviewStage : MonoBehaviour
{
    /// <summary>Unused layer (TagManager: 11 to 31 are free) for the preview only.</summary>
    public const int PreviewLayer = 31;
    static readonly Vector3 StagePosition = new Vector3(0f, 4000f, 8000f);

    const float BodyDistance = 3.6f, BodyTargetHeight = 0.95f, BodyFov = 32f;
    const float FaceDistance = 1.25f, FaceFov = 22f;
    const float DefaultYaw = 200f; // three-quarter view, facing the camera

    Camera cam;
    Transform turntable;
    Transform body;
    Animator animator;
    RenderTexture texture;
    float yaw = DefaultYaw;
    float focus;        // 0 = whole body, 1 = face
    float focusTarget;

    public RenderTexture Texture => texture;

    /// <summary>Creates the stage (camera, lights, empty turntable) and its render texture.</summary>
    public static CharacterPreviewStage Create(int width, int height)
    {
        var root = new GameObject("CharacterPreviewStage");
        root.transform.position = StagePosition;
        var stage = root.AddComponent<CharacterPreviewStage>();
        stage.Build(width, height);
        return stage;
    }

    void Build(int width, int height)
    {
        texture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { name = "CharacterPreview", antiAliasing = 4 };
        texture.Create();

        turntable = new GameObject("Turntable").transform;
        turntable.SetParent(transform, false);

        var camGo = new GameObject("PreviewCamera");
        camGo.transform.SetParent(transform, false);
        cam = camGo.AddComponent<Camera>();
        cam.targetTexture = texture;
        cam.clearFlags = CameraClearFlags.SolidColor;
        Color bg = UITheme.Current.cardColor;
        cam.backgroundColor = new Color(bg.r, bg.g, bg.b, 1f);
        cam.cullingMask = 1 << PreviewLayer;
        cam.nearClipPlane = 0.05f;
        cam.farClipPlane = 30f;
        cam.depth = -50f;
        cam.useOcclusionCulling = false;
        UniversalAdditionalCameraData urp = cam.GetUniversalAdditionalCameraData();
        if (urp != null)
        {
            urp.renderShadows = false;
            urp.renderPostProcessing = false;
            urp.requiresDepthTexture = false;
            urp.requiresColorTexture = false;
        }

        AddLight("KeyLight", new Vector3(35f, 150f, 0f), 1.15f, new Color(1f, 0.96f, 0.9f));
        AddLight("FillLight", new Vector3(20f, 320f, 0f), 0.45f, new Color(0.85f, 0.9f, 1f));
        UpdateCamera(true);
    }

    void AddLight(string lightName, Vector3 euler, float intensity, Color colour)
    {
        var go = new GameObject(lightName);
        go.transform.SetParent(transform, false);
        go.transform.rotation = Quaternion.Euler(euler);
        var l = go.AddComponent<Light>();
        l.type = LightType.Directional;
        l.intensity = intensity;
        l.color = colour;
        l.shadows = LightShadows.None;
        l.cullingMask = 1 << PreviewLayer;
        l.renderMode = LightRenderMode.ForcePixel;
    }

    /// <summary>Dresses the preview body with <paramref name="look"/> (the body is built on first use).</summary>
    public void Show(CharacterAppearance look)
    {
        if (body == null && !BuildBody()) return;
        CharacterAppearanceApplier.Apply(body, look);
        CharacterAppearanceApplier.SetLayer(body, PreviewLayer);
    }

    bool BuildBody()
    {
        NPCAppearanceConfig config = NPCAppearanceConfig.Load();
        if (config == null || config.modularCharacterPrefab == null)
        {
            Debug.LogWarning($"[Player] Aperçu du personnage impossible : Resources/{NPCAppearanceConfig.ResourcePath} sans prefab.");
            return false;
        }
        GameObject go = Instantiate(config.modularCharacterPrefab, turntable);
        go.name = "PreviewBody";
        go.transform.localPosition = Vector3.zero;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = Vector3.one * config.bodyScale;
        body = go.transform;
        animator = go.GetComponent<Animator>();
        if (animator != null)
        {
            animator.runtimeAnimatorController = config.animatorController; // Speed 0: idle
            animator.applyRootMotion = false;
            animator.updateMode = AnimatorUpdateMode.UnscaledTime;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        }
        CharacterAppearanceApplier.SetLayer(body, PreviewLayer);
        return true;
    }

    /// <summary>Turns the character (degrees, positive = to the right).</summary>
    public void Rotate(float degrees) => yaw = Mathf.Repeat(yaw - degrees, 360f);

    public void ResetView() { yaw = DefaultYaw; }

    /// <summary>Frames the face (true) or the whole body.</summary>
    public void SetFaceFocus(bool face) => focusTarget = face ? 1f : 0f;

    public bool FaceFocus => focusTarget > 0.5f;

    void LateUpdate()
    {
        turntable.localRotation = Quaternion.Euler(0f, yaw, 0f);
        focus = Mathf.MoveTowards(focus, focusTarget, Time.unscaledDeltaTime * 3f);
        UpdateCamera(false);
    }

    void UpdateCamera(bool snap)
    {
        if (cam == null) return;
        float t = Mathf.SmoothStep(0f, 1f, focus);
        Vector3 bodyTarget = transform.position + Vector3.up * BodyTargetHeight;
        Vector3 faceTarget = transform.position + Vector3.up * 1.72f;
        if (animator != null && animator.isHuman)
        {
            Transform head = animator.GetBoneTransform(HumanBodyBones.Head);
            if (head != null) faceTarget = new Vector3(transform.position.x, head.position.y + 0.08f, transform.position.z);
        }
        Vector3 target = Vector3.Lerp(bodyTarget, faceTarget, t);
        float distance = Mathf.Lerp(BodyDistance, FaceDistance, t);
        cam.fieldOfView = Mathf.Lerp(BodyFov, FaceFov, t);
        // The camera looks along +Z at the turntable (stage axes, never moved), slightly from above.
        Vector3 dir = Quaternion.Euler(6f, 0f, 0f) * Vector3.back;
        cam.transform.position = target + dir * distance;
        cam.transform.rotation = Quaternion.LookRotation(target - cam.transform.position, Vector3.up);
    }

    void OnDestroy()
    {
        if (cam != null) cam.targetTexture = null;
        if (texture != null)
        {
            texture.Release();
            Destroy(texture);
        }
    }
}
