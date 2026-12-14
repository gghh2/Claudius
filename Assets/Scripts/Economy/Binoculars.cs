using UnityEngine;

/// <summary>
/// "jumelles" equipment: while the key is held, the main camera's field of
/// view narrows (x3 magnification by default), then eases back on release.
/// Inactive unless the player owns the item. Released immediately while a UI
/// panel is open or while typing, so a save made
/// from the pause menu never stores the zoomed FOV.
/// Installed on the player by EquipmentEffects.
/// </summary>
public class Binoculars : MonoBehaviour
{
    public KeyCode holdKey = KeyCode.G;
    [Tooltip("Magnification: the field of view is divided by this factor.")]
    public float magnification = 3f;
    [Tooltip("Speed of the FOV transition (higher = snappier).")]
    public float smoothing = 10f;

    Camera cam;
    float baseFov = -1f;   // captured when zooming starts; -1 = not zoomed
    float blend;           // 0 = normal, 1 = full magnification

    /// <summary>True while the view is (even partly) magnified.</summary>
    public bool IsZooming => blend > 0.001f;

    void Update()
    {
        if (cam == null) cam = Camera.main;
        if (cam == null || cam.orthographic) return;

        bool owned = PlayerEquipment.Instance != null && PlayerEquipment.Instance.Has(EquipmentCatalog.Binoculars);
        bool blocked = (UnifiedUIManager.Instance != null && UnifiedUIManager.Instance.IsBlockingGameplay())
                       || UIInputUtils.IsTypingInInputField()
                       || (ShopUI.Instance != null && ShopUI.Instance.IsOpen);
        bool want = owned && !blocked && Input.GetKey(holdKey);

        if (blocked && baseFov > 0f)
        {
            // Snap back: never leave a zoomed camera under a menu.
            cam.fieldOfView = baseFov;
            baseFov = -1f;
            blend = 0f;
            return;
        }

        if (want && baseFov < 0f) baseFov = cam.fieldOfView;
        if (baseFov < 0f) return;

        blend = Mathf.MoveTowards(blend, want ? 1f : 0f, Time.unscaledDeltaTime * smoothing * 0.5f);
        float eased = blend * blend * (3f - 2f * blend);
        cam.fieldOfView = Mathf.Lerp(baseFov, baseFov / Mathf.Max(1f, magnification), eased);

        if (!want && blend <= 0f)
        {
            cam.fieldOfView = baseFov;
            baseFov = -1f;
        }
    }

    void OnDisable()
    {
        if (cam != null && baseFov > 0f) cam.fieldOfView = baseFov;
        baseFov = -1f;
        blend = 0f;
    }
}
