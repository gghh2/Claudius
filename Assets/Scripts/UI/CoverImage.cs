using UnityEngine;

/// <summary>
/// « Cover » layout for a UI image: as large as needed to fill its parent without distortion (like
/// AspectRatioFitter.EnvelopeParent), the overflow cropped on the sides, with a horizontal focus point kept as
/// close to the centre of the screen as the image edges allow. Recomputed when the parent size changes.
/// <see cref="focusOffset"/> moves that target point right of the centre (parent units): the main menu keeps the
/// colonist and the T-rex in the free area right of its left column (lot menu_principal).
/// </summary>
[RequireComponent(typeof(RectTransform))]
public sealed class CoverImage : MonoBehaviour
{
    [SerializeField] float aspect = 16f / 9f;       // width / height of the image
    [SerializeField, Range(0f, 1f)] float focusX = 0.5f;
    [SerializeField] float focusOffset;              // where the focus goes: parent centre + this (parent units)
    Vector2 lastParentSize = new Vector2(-1f, -1f);

    public void Configure(float imageAspect, float focus, float offset = 0f)
    {
        aspect = Mathf.Max(0.01f, imageAspect);
        focusX = Mathf.Clamp01(focus);
        focusOffset = offset;
        lastParentSize = new Vector2(-1f, -1f);
        Layout();
    }

    void OnEnable() { lastParentSize = new Vector2(-1f, -1f); Layout(); }
    void LateUpdate() => Layout();

    void Layout()
    {
        var rt = (RectTransform)transform;
        var parent = rt.parent as RectTransform;
        if (parent == null) return;
        Vector2 p = parent.rect.size;
        if (p == lastParentSize || p.x <= 0f || p.y <= 0f) return;
        lastParentSize = p;

        float w = p.x, h = p.x / aspect;
        if (h < p.y) { h = p.y; w = p.y * aspect; }

        // Left edge (from the parent's left edge) that puts the focus at the target, clamped so no edge shows.
        float left = Mathf.Clamp(p.x * 0.5f + focusOffset - focusX * w, p.x - w, 0f);
        rt.anchorMin = new Vector2(0f, 0.5f);
        rt.anchorMax = new Vector2(0f, 0.5f);
        rt.pivot = new Vector2(0f, 0.5f);
        rt.sizeDelta = new Vector2(w, h);
        rt.anchoredPosition = new Vector2(left, 0f);
    }
}
