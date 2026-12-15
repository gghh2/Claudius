using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// One world-space speech bubble (pooled by <see cref="SpeechBubbles"/>): UITheme font and colours,
/// at most two lines, faces the camera, keeps a readable size within limits, fades in and out.
/// Follows its <see cref="SpeechAnchor"/> every frame (an NPC who sits down takes it along).
/// </summary>
public class SpeechBubble : MonoBehaviour
{
    // Canvas units are centimetres (scale 0.01): sizes below are in that unit.
    const float CanvasScale = 0.01f;
    const float MaxWidth = 260f;
    const float FontSize = 15f;
    const int MaxLines = 2;
    const float Padding = 7f;
    /// <summary>Camera distance at which the bubble has its nominal size; scale clamp around it.</summary>
    const float ReferenceDistance = 7f;
    const float MinScale = 0.8f, MaxScale = 2.2f;
    const float FadeIn = 0.2f, FadeOut = 0.5f;

    Canvas canvas;
    CanvasGroup group;
    RectTransform frame;
    TextMeshProUGUI text;
    SpeechAnchor anchor;
    float shownAt, duration;
    float visibility = 1f; // 0 while the rules hide bubbles (panel, overlay, distance)

    public bool Busy { get; private set; }
    public Transform Speaker => anchor != null ? anchor.Root : null;

    public static SpeechBubble Create(Transform parent)
    {
        var go = new GameObject("SpeechBubble", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var bubble = go.AddComponent<SpeechBubble>();
        bubble.Build();
        go.SetActive(false);
        return bubble;
    }

    void Build()
    {
        UITheme theme = UITheme.Current;
        canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 5;
        group = gameObject.AddComponent<CanvasGroup>();
        group.interactable = false;
        group.blocksRaycasts = false;
        var rt = (RectTransform)transform;
        rt.sizeDelta = new Vector2(MaxWidth + 2f * Padding, 60f);
        rt.pivot = new Vector2(0.5f, 0f); // the bubble base is the transform position
        rt.localScale = Vector3.one * CanvasScale;

        var frameGo = new GameObject("Frame", typeof(RectTransform), typeof(Image), typeof(ContentSizeFitter), typeof(VerticalLayoutGroup));
        frameGo.transform.SetParent(transform, false);
        frame = (RectTransform)frameGo.transform;
        // Bottom-centre pivot: the bubble grows upwards from its anchor.
        frame.anchorMin = frame.anchorMax = new Vector2(0.5f, 0f);
        frame.pivot = new Vector2(0.5f, 0f);
        frame.anchoredPosition = Vector2.zero;
        var image = frameGo.GetComponent<Image>();
        Color background = theme.toastColor;
        background.a = Mathf.Max(background.a, MinBackgroundAlpha);
        image.color = background;
        image.raycastTarget = false;
        image.material = OnTop(ref sharedFrameMaterial, Canvas.GetDefaultCanvasMaterial());
        var fitter = frameGo.GetComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        var layout = frameGo.GetComponent<VerticalLayoutGroup>();
        int pad = Mathf.RoundToInt(Padding);
        layout.padding = new RectOffset(pad + 2, pad + 2, pad, pad);
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;

        var textGo = new GameObject("Text", typeof(RectTransform), typeof(LayoutElement));
        textGo.transform.SetParent(frameGo.transform, false);
        text = textGo.AddComponent<TextMeshProUGUI>();
        if (theme.font != null) text.font = theme.font;
        text.fontSize = FontSize;
        text.color = theme.textPrimary;
        text.alignment = TextAlignmentOptions.Center;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.overflowMode = TextOverflowModes.Ellipsis;
        text.maxVisibleLines = MaxLines;
        text.raycastTarget = false;
        text.fontSharedMaterial = OnTop(ref sharedTextMaterial, text.fontSharedMaterial);
        textElement = textGo.GetComponent<LayoutElement>();
    }

    LayoutElement textElement;

    // Drawn over the scenery (foliage, roofs): a line half hidden by a fern is unreadable.
    static Material sharedFrameMaterial, sharedTextMaterial;
    const int RenderQueue = 3100;
    /// <summary>Background at least this opaque: a name label behind must not show through the line.</summary>
    const float MinBackgroundAlpha = 0.9f;

    static Material OnTop(ref Material cache, Material source)
    {
        if (cache != null || source == null) return cache != null ? cache : source;
        cache = new Material(source) { name = source.name + " (bubble, on top)" };
        cache.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
        cache.renderQueue = RenderQueue; // after the name labels (TextMeshPro, transparent queue)
        return cache;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { sharedFrameMaterial = null; sharedTextMaterial = null; }

    /// <summary>Shows <paramref name="line"/> above <paramref name="speaker"/> for <paramref name="seconds"/>.</summary>
    public void Show(SpeechAnchor speaker, string line, float seconds)
    {
        anchor = speaker;
        text.text = line;
        // Short lines keep a small bubble; long ones wrap at the maximum width.
        text.textWrappingMode = TextWrappingModes.NoWrap;
        float natural = text.GetPreferredValues(line).x;
        text.textWrappingMode = TextWrappingModes.Normal;
        textElement.preferredWidth = Mathf.Min(natural + 1f, MaxWidth);
        shownAt = Time.unscaledTime;
        duration = seconds;
        lift = targetLift = 0f;
        Busy = true;
        group.alpha = 0f;
        gameObject.SetActive(true);
        LayoutRebuilder.ForceRebuildLayoutImmediate(frame);
        Follow(Camera.main);
    }

    public void Release()
    {
        Busy = false;
        anchor = null;
        gameObject.SetActive(false);
    }

    /// <summary>Per-frame update from <see cref="SpeechBubbles"/>: position, size, fade. False once finished.</summary>
    public bool Tick(Camera cam, bool hiddenByRules)
    {
        if (!Busy) return false;
        if (anchor == null || anchor.Root == null || !anchor.Root.gameObject.activeInHierarchy) { Release(); return false; }
        float age = Time.unscaledTime - shownAt;
        if (age >= duration) { Release(); return false; }

        float life = Mathf.Min(Mathf.Clamp01(age / FadeIn), Mathf.Clamp01((duration - age) / FadeOut));
        visibility = Mathf.MoveTowards(visibility, hiddenByRules ? 0f : 1f, Time.unscaledDeltaTime * 6f);
        group.alpha = life * visibility;
        if (cam != null) Follow(cam);
        return true;
    }

    // Lift applied by the de-overlap pass of SpeechBubbles (world metres along the camera's up).
    float lift, targetLift;
    const float LiftSpeed = 2f;
    static readonly Vector3[] Corners = new Vector3[4];

    /// <summary>Visible on screen this frame (de-overlap candidates only).</summary>
    public bool IsShowing => Busy && group.alpha > 0.01f;

    /// <summary>Screen rectangle of the bubble without its lift, and the world size of one pixel there.</summary>
    public bool ScreenRect(Camera cam, out Rect rect, out float worldPerPixel)
    {
        rect = default;
        worldPerPixel = 0f;
        frame.GetWorldCorners(Corners);
        Vector3 down = cam.transform.up * lift;
        Vector3 lo = cam.WorldToScreenPoint(Corners[0] - down), hi = cam.WorldToScreenPoint(Corners[2] - down);
        if (lo.z <= 0f || hi.z <= 0f) return false;
        rect = Rect.MinMaxRect(Mathf.Min(lo.x, hi.x), Mathf.Min(lo.y, hi.y), Mathf.Max(lo.x, hi.x), Mathf.Max(lo.y, hi.y));
        worldPerPixel = Vector3.Distance(Corners[0], Corners[1]) / Mathf.Max(1f, rect.height);
        return true;
    }

    /// <summary>Lift wanted by the de-overlap pass (eased in <see cref="Follow"/>).</summary>
    public void SetTargetLift(float worldLift) => targetLift = worldLift;

    /// <summary>Distance to the camera, for the de-overlap order (nearest keeps its place).</summary>
    public float CameraDistance(Camera cam) => Vector3.Distance(cam.transform.position, transform.position);

    void Follow(Camera cam)
    {
        if (anchor == null || cam == null) return;
        lift = Mathf.MoveTowards(lift, targetLift, LiftSpeed * Time.unscaledDeltaTime);
        Vector3 pos = anchor.BubbleBase();
        transform.position = pos + cam.transform.up * lift;
        transform.rotation = Quaternion.LookRotation(cam.transform.forward, cam.transform.up);
        float scale = Mathf.Clamp(Vector3.Distance(cam.transform.position, pos) / ReferenceDistance, MinScale, MaxScale);
        transform.localScale = Vector3.one * (CanvasScale * scale);
        canvas.worldCamera = cam;
    }
}
