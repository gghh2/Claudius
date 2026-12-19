using UnityEngine;

/// <summary>
/// A full-screen frame laid out in reference units of a 1080-high screen, whatever the scaling of the canvas it lives
/// in (lot menu_pause): it covers its parent and gets a uniform scale so that its height is always
/// <see cref="ReferenceHeight"/> units, its width following the aspect (1440 in 4:3, 3840 in 32:9).
/// The same result as a CanvasScaler matched on the height, for a menu that sits in a shared canvas whose scaler
/// must not change (the Game scene's UI canvas is « Constant Pixel Size »). Re-fits when the parent's size changes.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public sealed class MenuReferenceFrame : MonoBehaviour
{
    public const float ReferenceHeight = 1080f;

    Vector2 lastParentSize;

    /// <summary>A new frame named <paramref name="name"/> covering <paramref name="parent"/>, or the existing one.</summary>
    public static RectTransform Create(RectTransform parent, string name)
    {
        Transform t = parent.Find(name);
        if (t == null)
        {
            var go = new GameObject(name, typeof(RectTransform));
            t = go.transform;
            t.SetParent(parent, false);
        }
        var frame = t.GetComponent<MenuReferenceFrame>();
        if (frame == null) frame = t.gameObject.AddComponent<MenuReferenceFrame>();
        frame.Refit();
        return (RectTransform)t;
    }

    void OnEnable() => Refit();

    void LateUpdate()
    {
        var parent = transform.parent as RectTransform;
        if (parent != null && parent.rect.size != lastParentSize) Refit();
    }

    public void Refit()
    {
        var rt = (RectTransform)transform;
        var parent = rt.parent as RectTransform;
        if (parent == null) return;
        Vector2 size = parent.rect.size;
        lastParentSize = size;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = Vector2.zero;
        rt.localRotation = Quaternion.identity;
        if (size.x <= 0f || size.y <= 0f) return;
        float s = size.y / ReferenceHeight;
        rt.sizeDelta = new Vector2(size.x / s, ReferenceHeight);
        rt.localScale = new Vector3(s, s, 1f);
    }
}
