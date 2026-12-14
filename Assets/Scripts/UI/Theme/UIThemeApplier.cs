using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Restyles existing widgets (built in a scene or a prefab) with the shared
/// <see cref="UITheme"/> at runtime, so panels that were not code-built get
/// the same look as the code-built ones (shop, toasts, HUD) without
/// hard-coding colours panel by panel. Every call is idempotent: calling it
/// again (theme tweak, panel re-opened) does not stack decorations.
/// Layout helpers (<see cref="Place"/>, <see cref="Stretch"/>) are here too
/// because restyling a scene panel usually means re-anchoring its widgets.
/// </summary>
public static class UIThemeApplier
{
    const string AccentTopName = "AccentTop";
    const string AccentLeftName = "AccentLeft";
    const string FocusLineName = "FocusLine";

    static UITheme Theme => UITheme.Current;

    // ---------- Surfaces ----------

    /// <summary>Panel / modal background: flat themed colour (drops the scene sprite), optional top accent line.</summary>
    public static void Panel(Image background, UIAccent? topAccent = null, float alpha = -1f)
    {
        if (background == null) return;
        background.sprite = null;
        background.type = Image.Type.Simple;
        Color c = Theme.panelColor;
        if (alpha >= 0f) c.a = alpha;
        background.color = c;
        SetAccent(background.rectTransform, topAccent, top: true);
    }

    /// <summary>Card background (list row, sub-panel), optional left accent bar.</summary>
    public static void Card(Image background, UIAccent? leftAccent = null)
    {
        if (background == null) return;
        background.sprite = null;
        background.type = Image.Type.Simple;
        background.color = Theme.cardColor;
        SetAccent(background.rectTransform, leftAccent, top: false);
    }

    /// <summary>Adds, recolours or hides the accent line of a surface (never stacks a second one).</summary>
    public static Image SetAccent(RectTransform surface, UIAccent? accent, bool top)
    {
        return SetAccentColor(surface, accent.HasValue ? Theme.Accent(accent.Value) : (Color?)null, top);
    }

    public static Image SetAccentColor(RectTransform surface, Color? color, bool top)
    {
        Transform existing = surface.Find(top ? AccentTopName : AccentLeftName);
        if (!color.HasValue)
        {
            if (existing != null) existing.gameObject.SetActive(false);
            return null;
        }
        Image line = existing != null ? existing.GetComponent<Image>() : Theme.AddAccentLine(surface, color.Value, top);
        line.gameObject.SetActive(true);
        line.color = color.Value;
        return line;
    }

    // ---------- Text ----------

    /// <summary>Theme font, size and colour of a role; keeps alignment, wrapping and (optionally) the colour.</summary>
    public static void Text(TMP_Text text, UITextRole role, bool keepColor = false)
    {
        if (text == null) return;
        Color previous = text.color;
        Theme.StyleText(text, role);
        if (keepColor) text.color = previous;
        text.enableAutoSizing = false;
        var outline = text.GetComponent<Outline>();
        if (outline != null) outline.enabled = false;
    }

    // ---------- Controls ----------

    /// <summary>Flat themed button; the label shrinks to fit small scene buttons.</summary>
    public static void Button(Button button, UIButtonKind kind, string label = null)
    {
        if (button == null) return;
        var img = button.targetGraphic as Image ?? button.GetComponent<Image>();
        if (img != null)
        {
            img.sprite = null;
            img.type = Image.Type.Simple;
        }
        Theme.StyleButton(button, kind); // interactable = kind != Disabled

        var text = button.GetComponentInChildren<TMP_Text>(true);
        if (text != null)
        {
            if (label != null) text.text = label;
            text.alignment = TextAlignmentOptions.Center;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.enableAutoSizing = true;
            text.fontSizeMax = Theme.bodySize;
            text.fontSizeMin = Theme.labelSize;
            text.margin = new Vector4(8f, 0f, 8f, 0f);
            var outline = text.GetComponent<Outline>();
            if (outline != null) outline.enabled = false;
        }
    }

    /// <summary>
    /// Text field: dark flat well, themed text and placeholder, accent caret
    /// and selection, plus a thin bottom line that lights up while focused.
    /// </summary>
    public static void InputField(TMP_InputField field, UIAccent focusAccent = UIAccent.Default, string placeholder = null)
    {
        if (field == null) return;
        var theme = Theme;
        Color accent = theme.Accent(focusAccent);

        var bg = field.targetGraphic as Image ?? field.GetComponent<Image>();
        if (bg != null)
        {
            bg.sprite = null;
            bg.type = Image.Type.Simple;
            bg.color = Color.white; // tint comes from the ColorBlock
        }
        var colors = field.colors;
        colors.normalColor = theme.inputColor;
        colors.highlightedColor = Brighten(theme.inputColor, 1.15f);
        colors.selectedColor = Brighten(theme.inputColor, 1.15f);
        colors.pressedColor = theme.inputColor;
        colors.disabledColor = theme.buttonDisabled;
        colors.colorMultiplier = 1f;
        colors.fadeDuration = theme.buttonFadeDuration;
        field.colors = colors;

        if (field.textComponent != null)
        {
            Text(field.textComponent, UITextRole.Body);
            field.textComponent.alignment = TextAlignmentOptions.MidlineLeft;
        }
        if (field.pointSize > 0f) field.pointSize = theme.bodySize;

        var ph = field.placeholder as TMP_Text;
        if (ph != null)
        {
            Text(ph, UITextRole.Body);
            ph.color = theme.textDisabled;
            ph.fontStyle = FontStyles.Italic;
            ph.alignment = TextAlignmentOptions.MidlineLeft;
            if (placeholder != null) ph.text = placeholder;
        }

        if (field.textViewport != null)
        {
            field.textViewport.offsetMin = new Vector2(theme.padding, field.textViewport.offsetMin.y);
            field.textViewport.offsetMax = new Vector2(-theme.padding, field.textViewport.offsetMax.y);
        }

        field.customCaretColor = true;
        field.caretColor = accent;
        field.caretWidth = 2;
        field.selectionColor = new Color(accent.r, accent.g, accent.b, 0.35f);

        // Focus line along the bottom edge.
        var rt = (RectTransform)field.transform;
        Transform existing = rt.Find(FocusLineName);
        Image line;
        if (existing != null) line = existing.GetComponent<Image>();
        else
        {
            var go = new GameObject(FocusLineName, typeof(RectTransform));
            go.transform.SetParent(rt, false);
            var lrt = (RectTransform)go.transform;
            lrt.anchorMin = new Vector2(0f, 0f);
            lrt.anchorMax = new Vector2(1f, 0f);
            lrt.pivot = new Vector2(0.5f, 0f);
            lrt.sizeDelta = new Vector2(0f, Mathf.Max(1f, theme.accentThickness * 0.67f));
            line = go.AddComponent<Image>();
            line.raycastTarget = false;
            Image captured = line;
            field.onSelect.AddListener(_ => captured.color = Theme.Accent(focusAccent));
            field.onDeselect.AddListener(_ => captured.color = IdleLine());
        }
        line.color = field.isFocused ? accent : IdleLine();
    }

    static Color IdleLine()
    {
        Color m = Theme.textMuted;
        return new Color(m.r, m.g, m.b, 0.35f);
    }

    /// <summary>Thin, discreet scrollbar.</summary>
    public static void Scrollbar(Scrollbar bar)
    {
        if (bar == null) return;
        var track = bar.GetComponent<Image>();
        if (track != null)
        {
            track.sprite = null;
            track.color = new Color(1f, 1f, 1f, 0.05f);
        }
        var handle = bar.handleRect != null ? bar.handleRect.GetComponent<Image>() : null;
        if (handle != null)
        {
            handle.sprite = null;
            handle.color = Color.white;
            bar.targetGraphic = handle;
            Color m = Theme.textMuted;
            var colors = bar.colors;
            colors.normalColor = new Color(m.r, m.g, m.b, 0.45f);
            colors.highlightedColor = new Color(m.r, m.g, m.b, 0.7f);
            colors.pressedColor = Theme.accentDefault;
            colors.selectedColor = colors.normalColor;
            colors.colorMultiplier = 1f;
            bar.colors = colors;
        }
    }

    /// <summary>Scroll view: transparent background, themed scrollbars.</summary>
    public static void ScrollView(ScrollRect scroll)
    {
        if (scroll == null) return;
        var bg = scroll.GetComponent<Image>();
        if (bg != null) bg.color = new Color(0f, 0f, 0f, 0f);
        if (scroll.viewport != null)
        {
            var vbg = scroll.viewport.GetComponent<Image>();
            if (vbg != null && scroll.viewport.GetComponent<Mask>() == null) vbg.color = new Color(0f, 0f, 0f, 0f);
        }
        Scrollbar(scroll.verticalScrollbar);
        Scrollbar(scroll.horizontalScrollbar);
    }

    /// <summary>
    /// Thin themed vertical scrollbar along the right edge of a parent
    /// (no keyboard navigation: it must not steal the focus of an input field).
    /// </summary>
    public static Scrollbar CreateVerticalScrollbar(RectTransform parent, float width, string name = "Scrollbar")
    {
        var barGO = new GameObject(name, typeof(RectTransform));
        var barRT = (RectTransform)barGO.transform;
        barRT.SetParent(parent, false);
        Place(barRT, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(1f, 0.5f), Vector2.zero, new Vector2(width, 0f));
        barGO.AddComponent<Image>();

        var areaGO = new GameObject("Sliding Area", typeof(RectTransform));
        var areaRT = (RectTransform)areaGO.transform;
        areaRT.SetParent(barRT, false);
        Stretch(areaRT);

        var handleGO = new GameObject("Handle", typeof(RectTransform));
        var handleRT = (RectTransform)handleGO.transform;
        handleRT.SetParent(areaRT, false);
        handleRT.offsetMin = Vector2.zero;
        handleRT.offsetMax = Vector2.zero;
        handleGO.AddComponent<Image>();

        var bar = barGO.AddComponent<Scrollbar>();
        bar.handleRect = handleRT;
        bar.direction = UnityEngine.UI.Scrollbar.Direction.BottomToTop;
        Navigation nav = bar.navigation;
        nav.mode = Navigation.Mode.None;
        bar.navigation = nav;
        Scrollbar(bar);
        return bar;
    }

    /// <summary>
    /// Vertical scroll list: masked viewport, top-anchored content that grows
    /// with its children (vertical layout), thin scrollbar hidden when
    /// everything fits. Add rows to <paramref name="content"/> with a LayoutElement.
    /// </summary>
    public static ScrollRect CreateScrollList(Transform parent, string name, out RectTransform content, float spacing, float scrollbarWidth = 6f)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        var hit = go.AddComponent<Image>(); // catches the mouse wheel over empty space
        hit.color = new Color(0f, 0f, 0f, 0f);

        var vpGO = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
        var vpRT = (RectTransform)vpGO.transform;
        vpRT.SetParent(rt, false);
        Stretch(vpRT, Vector2.zero, new Vector2(scrollbarWidth + 6f, 0f));

        var contentGO = new GameObject("Content", typeof(RectTransform));
        content = (RectTransform)contentGO.transform;
        content.SetParent(vpRT, false);
        Place(content, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), Vector2.zero, Vector2.zero);
        var layout = contentGO.AddComponent<VerticalLayoutGroup>();
        layout.spacing = spacing;
        layout.childAlignment = TextAnchor.UpperLeft;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        var fitter = contentGO.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var scroll = go.AddComponent<ScrollRect>();
        scroll.content = content;
        scroll.viewport = vpRT;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.inertia = false;
        scroll.scrollSensitivity = 30f;
        scroll.verticalScrollbar = CreateVerticalScrollbar(rt, scrollbarWidth);
        scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        return scroll;
    }

    // ---------- Layout ----------

    /// <summary>Anchors a rect to a point / edge and sets its position and size.</summary>
    public static void Place(RectTransform rt, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 position, Vector2 size)
    {
        if (rt == null) return;
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.pivot = pivot;
        rt.anchoredPosition = position;
        rt.sizeDelta = size;
        rt.localScale = Vector3.one;
        rt.localRotation = Quaternion.identity;
    }

    /// <summary>Fills the parent, with optional insets (left, bottom) / (right, top) as positive values.</summary>
    public static void Stretch(RectTransform rt, Vector2 insetMin = default, Vector2 insetMax = default)
    {
        if (rt == null) return;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = insetMin;
        rt.offsetMax = -insetMax;
        rt.localScale = Vector3.one;
    }

    public static string Hex(Color c) => ColorUtility.ToHtmlStringRGB(c);

    /// <summary>
    /// A per-NPC (data) colour made legible on the dark UI and in the dark world:
    /// same hue, brightness raised and saturation capped (dark blue -> light blue).
    /// Already light colours are left as they are.
    /// </summary>
    public static Color ReadableOnDark(Color c)
    {
        Color.RGBToHSV(c, out float h, out float s, out float v);
        Color r = Color.HSVToRGB(h, Mathf.Min(s, 0.6f), Mathf.Max(v, 0.95f));
        r.a = c.a;
        return r;
    }

    static Color Brighten(Color c, float k) => new Color(Mathf.Clamp01(c.r * k), Mathf.Clamp01(c.g * k), Mathf.Clamp01(c.b * k), c.a);
}
