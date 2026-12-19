using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// One speech bubble (pooled by <see cref="SpeechBubbles"/>): a dark rounded plate with the UITheme
/// font, at most <see cref="MaxLines"/> lines wrapped at <see cref="MaxWidth"/>, fading in and out.
/// Follows its <see cref="SpeechAnchor"/> every frame (an NPC who sits down takes it along).
///
/// Drawn in the screen-space overlay canvas of <see cref="SpeechBubbles"/>, not in the world
/// (BUG-20261217-213341): a world-space bubble writes no depth, so the atmosphere composite
/// (<see cref="AtmosphereRenderFeature"/>, height fog and clouds, after the transparents) painted the
/// sky over it: the plate vanished and the text washed out against a light sky. On screen the bubble
/// also keeps a bounded size (a speaker at arm's length no longer gets a giant line) and stays
/// inside the screen (clamped to its edges, hidden when the speaker is behind the camera or well off view).
/// </summary>
public class SpeechBubble : MonoBehaviour
{
    // Canvas units: a 1080-pixel-high reference (CanvasScaler of SpeechBubbles).
    const float MaxWidth = 340f;
    const float FontSize = 19f;
    const int MaxLines = 3;
    const float PadX = 11f, PadY = 6f;
    /// <summary>Camera distance of the nominal size; nearer grows, farther shrinks, within the clamp.</summary>
    const float ReferenceDistance = 7f;
    const float MinScale = 0.8f, MaxScale = 1.15f;
    /// <summary>Gap kept between the bubble and its speaker's name label (canvas units).</summary>
    const float LabelGap = 4f;
    /// <summary>Gap kept between the bubble and the screen edges.</summary>
    const float ScreenMargin = 12f;
    /// <summary>How far off view (fraction of the screen) the speaker may be and the bubble still shows, clamped.</summary>
    const float OffViewSlack = 0.12f;
    const float FadeIn = 0.2f, FadeOut = 0.5f;
    const float PlateAlpha = 0.82f;

    RectTransform rt;
    CanvasGroup group;
    TextMeshProUGUI text;
    LayoutElement textElement;
    SpeechAnchor anchor;
    float shownAt, duration;
    float visibility = 1f; // 0 while the rules hide bubbles (panel, overlay, distance, off view)
    bool inView;
    float cameraDistance;
    Rect restRect;         // canvas units, clamped, without the lift (de-overlap)

    string line;
    string speakerTag;     // first name, or null (the player's own bubble)
    bool tagShown;
    const string TagSizeTag = "<size=80%>";

    public bool Busy { get; private set; }
    public Transform Speaker => anchor != null ? anchor.Root : null;

    public static SpeechBubble Create(RectTransform parent)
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
        rt = (RectTransform)transform;
        // Bottom-centre pivot at the canvas origin: anchoredPosition is the bubble base in canvas units.
        rt.anchorMin = rt.anchorMax = Vector2.zero;
        rt.pivot = new Vector2(0.5f, 0f);

        group = gameObject.AddComponent<CanvasGroup>();
        group.interactable = false;
        group.blocksRaycasts = false;

        var plate = gameObject.AddComponent<Image>();
        plate.sprite = PlateSprite();
        plate.type = Image.Type.Sliced;
        Color background = theme.toastColor;
        background.a = Mathf.Max(background.a, PlateAlpha);
        plate.color = background;
        plate.raycastTarget = false;

        var fitter = gameObject.AddComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        var layout = gameObject.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(Mathf.RoundToInt(PadX), Mathf.RoundToInt(PadX), Mathf.RoundToInt(PadY), Mathf.RoundToInt(PadY));
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;

        var textGo = new GameObject("Text", typeof(RectTransform), typeof(LayoutElement));
        textGo.transform.SetParent(transform, false);
        text = textGo.AddComponent<TextMeshProUGUI>();
        if (theme.font != null) text.font = theme.font;
        text.fontSize = FontSize;
        text.color = theme.textPrimary;
        text.alignment = TextAlignmentOptions.Center;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.overflowMode = TextOverflowModes.Ellipsis;
        text.maxVisibleLines = MaxLines;
        text.raycastTarget = false;
        textElement = textGo.GetComponent<LayoutElement>();
    }

    // A small white rounded square (radius 8 px), 9-sliced: the plate keeps round corners at any size.
    static Sprite rounded;
    const int SpriteSize = 32, Radius = 8;

    /// <summary>The rounded plate sprite (shared with the NPC name labels).</summary>
    public static Sprite PlateSprite()
    {
        if (rounded != null) return rounded;
        var tex = new Texture2D(SpriteSize, SpriteSize, TextureFormat.RGBA32, false)
        {
            name = "SpeechBubbleRounded",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.DontSave,
        };
        var pixels = new Color32[SpriteSize * SpriteSize];
        for (int y = 0; y < SpriteSize; y++)
            for (int x = 0; x < SpriteSize; x++)
            {
                // Distance to the nearest corner centre, only inside the corner squares.
                float cx = Mathf.Clamp(x + 0.5f, Radius, SpriteSize - Radius);
                float cy = Mathf.Clamp(y + 0.5f, Radius, SpriteSize - Radius);
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(cx, cy));
                byte a = (byte)Mathf.RoundToInt(255f * Mathf.Clamp01(Radius - d + 0.5f));
                pixels[y * SpriteSize + x] = new Color32(255, 255, 255, a);
            }
        tex.SetPixels32(pixels);
        tex.Apply(false, true);
        rounded = Sprite.Create(tex, new Rect(0, 0, SpriteSize, SpriteSize), new Vector2(0.5f, 0.5f), 100f,
            0, SpriteMeshType.FullRect, new Vector4(Radius, Radius, Radius, Radius));
        rounded.hideFlags = HideFlags.DontSave;
        return rounded;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { rounded = null; }

    /// <summary>Shows <paramref name="line"/> above <paramref name="speaker"/> for <paramref name="seconds"/>.</summary>
    public void Show(SpeechAnchor speaker, string line, float seconds, string speakerTag = null)
    {
        anchor = speaker;
        this.line = line;
        this.speakerTag = speakerTag;
        tagShown = tagShown && !string.IsNullOrEmpty(speakerTag);   // a pooled bubble keeps the screen's rule
        ApplyText();
        shownAt = Time.unscaledTime;
        duration = seconds;
        lift = targetLift = 0f;
        Busy = true;
        group.alpha = 0f;
        gameObject.SetActive(true);
        LayoutRebuilder.ForceRebuildLayoutImmediate(rt);
    }

    /// <summary>« (Nina) » before the line, small and muted (several bubbles on screen); rebuilt only on change.</summary>
    public void SetSpeakerTagShown(bool show)
    {
        show = show && !string.IsNullOrEmpty(speakerTag);
        if (show == tagShown) return;
        tagShown = show;
        ApplyText();
        LayoutRebuilder.ForceRebuildLayoutImmediate(rt);
    }

    void ApplyText()
    {
        string shown = tagShown
            ? $"{TagSizeTag}<color=#{UIThemeApplier.Hex(UITheme.Current.textMuted)}>({speakerTag})</color></size> {line}"
            : line;
        text.text = shown;
        // Short lines keep a small bubble; long ones wrap at the maximum width.
        text.textWrappingMode = TextWrappingModes.NoWrap;
        float natural = text.GetPreferredValues(shown).x;
        text.textWrappingMode = TextWrappingModes.Normal;
        textElement.preferredWidth = Mathf.Min(natural + 1f, MaxWidth);
    }

    public void Release()
    {
        Busy = false;
        anchor = null;
        gameObject.SetActive(false);
    }

    /// <summary>
    /// Per-frame update from <see cref="SpeechBubbles"/>: position, size, fade. <paramref name="canvasScale"/> is the
    /// canvas scale factor (screen pixels per canvas unit), <paramref name="canvasSize"/> its size in units. False once finished.
    /// </summary>
    public bool Tick(Camera cam, bool hiddenByRules, float canvasScale, Vector2 canvasSize)
    {
        if (!Busy) return false;
        if (anchor == null || anchor.Root == null || !anchor.Root.gameObject.activeInHierarchy) { Release(); return false; }
        float age = Time.unscaledTime - shownAt;
        if (age >= duration) { Release(); return false; }

        inView = cam != null && Follow(cam, canvasScale, canvasSize);
        float life = Mathf.Min(Mathf.Clamp01(age / FadeIn), Mathf.Clamp01((duration - age) / FadeOut));
        bool hidden = hiddenByRules || !inView;
        // Off view: gone at once (no ghost sliding along the edge); the rules fade.
        visibility = !inView ? 0f : Mathf.MoveTowards(visibility, hidden ? 0f : 1f, Time.unscaledDeltaTime * 6f);
        group.alpha = life * visibility;
        return true;
    }

    // Lift applied by the de-overlap pass of SpeechBubbles (canvas units, upwards).
    float lift, targetLift;
    const float LiftSpeed = 320f;

    /// <summary>Visible on screen this frame (de-overlap candidates only).</summary>
    public bool IsShowing => Busy && inView && group.alpha > 0.01f;

    /// <summary>Rectangle of the bubble in canvas units, clamped to the screen, without its lift.</summary>
    public Rect RestRect => restRect;

    /// <summary>Lift wanted by the de-overlap pass (canvas units, eased in <see cref="Follow"/>).</summary>
    public void SetTargetLift(float canvasLift) => targetLift = canvasLift;

    /// <summary>Distance to the camera at the last tick, for the de-overlap order (nearest keeps its place).</summary>
    public float CameraDistance => cameraDistance;

    /// <summary>Places the bubble over its speaker; false when the speaker is behind the camera or well off view.</summary>
    bool Follow(Camera cam, float canvasScale, Vector2 canvasSize)
    {
        Vector3 world = anchor.BubbleBase();
        Vector3 sp = cam.WorldToScreenPoint(world);
        if (sp.z <= cam.nearClipPlane) return false;
        float w = Screen.width, h = Screen.height;
        if (sp.x < -OffViewSlack * w || sp.x > (1f + OffViewSlack) * w || sp.y < -OffViewSlack * h) return false;

        cameraDistance = Vector3.Distance(cam.transform.position, world);
        float scale = Mathf.Clamp(ReferenceDistance / Mathf.Max(0.1f, cameraDistance), MinScale, MaxScale);
        rt.localScale = new Vector3(scale, scale, 1f);

        Vector2 size = rt.rect.size * scale;
        Vector2 p = new Vector2(sp.x, sp.y) / Mathf.Max(0.0001f, canvasScale);
        // Above the top edge (a speaker close by): the bubble comes down to the edge, never off screen.
        float x = ClampCentered(p.x, size.x, canvasSize.x);
        // Above the speaker's name label when it shows (eased with its fade): the name never under the bubble.
        NPCNameDisplay label = anchor.Label;
        if (label != null && label.TryGetScreenTop(out float labelTop, out float labelAlpha) && labelTop + LabelGap > p.y)
            p.y = Mathf.Lerp(p.y, labelTop + LabelGap, labelAlpha);
        float y = Mathf.Clamp(p.y, ScreenMargin, Mathf.Max(ScreenMargin, canvasSize.y - ScreenMargin - size.y));
        restRect = new Rect(x - size.x * 0.5f, y, size.x, size.y);

        lift = Mathf.MoveTowards(lift, targetLift, LiftSpeed * Time.unscaledDeltaTime);
        float yl = Mathf.Min(y + lift, Mathf.Max(ScreenMargin, canvasSize.y - ScreenMargin - size.y));
        rt.anchoredPosition = new Vector2(x, yl);
        return true;
    }

    static float ClampCentered(float centre, float width, float span)
    {
        float min = ScreenMargin + width * 0.5f, max = span - ScreenMargin - width * 0.5f;
        return max < min ? span * 0.5f : Mathf.Clamp(centre, min, max);
    }
}
