using UnityEngine;

/// <summary>
/// Sizes a panel relative to the screen whatever the scaling of the canvas it
/// lives in (the Game scene canvas is "Constant Pixel Size", code-built
/// canvases scale with the screen). The element keeps its design size in
/// reference units (<see cref="UITheme.referenceResolution"/>) and gets a
/// uniform scale so that:
/// - it never exceeds <see cref="maxHeightFraction"/> / <see cref="maxWidthFraction"/> of the screen;
/// - with <see cref="capAtReferenceScale"/>, it is never larger than the theme
///   scale (screen height / reference height), like every themed panel.
/// Re-fits when the screen or the canvas scale changes.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public class UIScreenFit : MonoBehaviour
{
    [Tooltip("Size in reference units. Zero = keep the current rect size.")]
    public Vector2 designSize;
    [Range(0.1f, 1f)] public float maxHeightFraction = 0.9f;
    [Range(0.1f, 1f)] public float maxWidthFraction = 0.95f;
    [Tooltip("Never larger than the theme scale (screen height / reference height).")]
    public bool capAtReferenceScale = true;

    Canvas canvas;
    int lastWidth, lastHeight;
    float lastCanvasScale;

    /// <summary>Adds (or reuses) the component on a target and fits it now.</summary>
    public static UIScreenFit Apply(RectTransform target, Vector2 designSize, float maxHeightFraction,
                                    float maxWidthFraction, bool capAtReferenceScale)
    {
        var fit = target.GetComponent<UIScreenFit>();
        if (fit == null) fit = target.gameObject.AddComponent<UIScreenFit>();
        fit.designSize = designSize;
        fit.maxHeightFraction = maxHeightFraction;
        fit.maxWidthFraction = maxWidthFraction;
        fit.capAtReferenceScale = capAtReferenceScale;
        fit.Refit();
        return fit;
    }

    void OnEnable() => Refit();

    void LateUpdate()
    {
        float canvasScale = RootScale();
        if (Screen.width != lastWidth || Screen.height != lastHeight || !Mathf.Approximately(canvasScale, lastCanvasScale))
            Refit();
    }

    float RootScale()
    {
        if (canvas == null) canvas = GetComponentInParent<Canvas>(true);
        return canvas != null ? canvas.rootCanvas.scaleFactor : 0f;
    }

    public void Refit()
    {
        var rt = (RectTransform)transform;
        float canvasScale = RootScale();
        lastWidth = Screen.width;
        lastHeight = Screen.height;
        lastCanvasScale = canvasScale;
        if (canvasScale <= 0f || Screen.height <= 0) return;

        Vector2 size = designSize;
        if (size.x > 0f && size.y > 0f) rt.sizeDelta = size;
        else size = rt.rect.size;
        if (size.x <= 0f || size.y <= 0f) return;

        // Wanted size of one design unit, in screen pixels.
        float pixels = Mathf.Min(maxHeightFraction * Screen.height / size.y, maxWidthFraction * Screen.width / size.x);
        if (capAtReferenceScale)
            pixels = Mathf.Min(pixels, Screen.height / Mathf.Max(1f, UITheme.Current.referenceResolution.y));

        float s = pixels / canvasScale;
        rt.localScale = new Vector3(s, s, 1f);
    }
}
