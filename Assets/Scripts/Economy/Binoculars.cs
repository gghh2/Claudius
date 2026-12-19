using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// "jumelles" equipment: while the observe key is held (<see cref="FaunaObservationTracker.ObserveKey"/>, the
/// same key as observing the fauna), the view goes through the player's eyes (<see cref="CameraFollow.BeginScopeView"/>:
/// first person, heading of the third-person camera, mouse look as usual), then the field of view narrows (x3
/// magnification by default) behind a soft dark vignette. On release it eases back, then the exact third-person
/// view returns (<see cref="CameraFollow.EndScopeView"/>). Farther and smaller animals then pass the
/// observation's size rule. Inactive unless the player owns the item. Released immediately while a UI
/// panel is open or while typing, so a save made from the pause menu never stores the zoomed FOV.
/// Installed on the player by EquipmentEffects.
/// </summary>
public class Binoculars : MonoBehaviour
{
    public KeyCode holdKey = FaunaObservationTracker.ObserveKey;
    [Tooltip("Magnification: the field of view is divided by this factor.")]
    public float magnification = 3f;
    [Tooltip("Speed of the FOV transition (higher = snappier).")]
    public float smoothing = 10f;
    [Tooltip("Darkness of the vignette edges at full magnification (0-1).")]
    public float vignetteStrength = 0.85f;

    const int VignetteSortingOrder = 4;   // under the observation HUD (5)

    Camera cam;
    CameraFollow follow;
    float baseFov = -1f;   // captured when zooming starts; -1 = not zoomed
    float blend;           // 0 = normal, 1 = full magnification
    GameObject vignetteRoot;
    CanvasGroup vignetteGroup;

    /// <summary>True while the view is (even partly) magnified.</summary>
    public bool IsZooming => blend > 0.001f;

    void Update()
    {
        if (cam == null) { cam = Camera.main; follow = cam != null ? cam.GetComponent<CameraFollow>() : null; }
        if (cam == null || cam.orthographic) return;

        bool owned = PlayerRegistry.LocalEquipment != null && PlayerRegistry.LocalEquipment.Has(EquipmentCatalog.Binoculars);
        bool blocked = (UnifiedUIManager.Instance != null && UnifiedUIManager.Instance.IsBlockingGameplay())
                       || UIInputUtils.IsTypingInInputField()
                       || (ShopUI.Instance != null && ShopUI.Instance.IsOpen);
        bool want = owned && !blocked && (GameInput.Held(GameAction.Observe, holdKey) || FaunaObservationTracker.SimulatedHold);

        if (blocked && baseFov > 0f)
        {
            // Snap back: never leave a zoomed camera (or the scope view) under a menu.
            Release();
            return;
        }

        if (want && baseFov < 0f)
        {
            // Eyes first: the first-person FOV is the one magnified.
            if (follow != null && follow.isActiveAndEnabled)
            {
                follow.BeginScopeView();
                baseFov = follow.ViewFov;
            }
            else baseFov = cam.fieldOfView;
        }
        if (baseFov < 0f) return;

        blend = Mathf.MoveTowards(blend, want ? 1f : 0f, Time.unscaledDeltaTime * smoothing * 0.5f);
        float eased = blend * blend * (3f - 2f * blend);
        cam.fieldOfView = Mathf.Lerp(baseFov, baseFov / Mathf.Max(1f, magnification), eased);
        SetVignette(eased);

        if (!want && blend <= 0f) Release();
    }

    /// <summary>Unmagnified view, then back to the third-person view the scope started from.</summary>
    void Release()
    {
        if (cam != null && baseFov > 0f) cam.fieldOfView = baseFov;
        baseFov = -1f;
        blend = 0f;
        SetVignette(0f);
        if (follow != null) follow.EndScopeView();
    }

    void OnDisable()
    {
        Release();
    }

    void OnDestroy()
    {
        if (vignetteRoot != null) Destroy(vignetteRoot);
    }

    void SetVignette(float amount)
    {
        if (amount <= 0f && vignetteRoot == null) return;
        if (vignetteRoot == null) BuildVignette();
        vignetteGroup.alpha = amount;
        if (vignetteRoot.activeSelf != amount > 0f) vignetteRoot.SetActive(amount > 0f);
    }

    /// <summary>Full-screen overlay: transparent centre, dark round edges (procedural texture, no asset).</summary>
    void BuildVignette()
    {
        vignetteRoot = new GameObject("BinocularsVignette");
        var canvas = vignetteRoot.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = VignetteSortingOrder;
        vignetteGroup = vignetteRoot.AddComponent<CanvasGroup>();
        vignetteGroup.blocksRaycasts = false;
        vignetteGroup.interactable = false;

        const int size = 128;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "BinocularsVignette" };
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) / size * 2f - 1f, dy = (y + 0.5f) / size * 2f - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.55f, 1.05f, r)) * vignetteStrength;
                pixels[y * size + x] = new Color32(0, 0, 0, (byte)Mathf.RoundToInt(a * 255f));
            }
        tex.SetPixels32(pixels);
        tex.Apply();

        var image = new GameObject("Vignette", typeof(RectTransform), typeof(RawImage));
        image.transform.SetParent(vignetteRoot.transform, false);
        var rt = (RectTransform)image.transform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        RawImage raw = image.GetComponent<RawImage>();
        raw.texture = tex;
        raw.raycastTarget = false;
    }
}
