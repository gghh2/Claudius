using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// A full-screen menu laid out as one column of buttons on the left (main menu, pause menu): the shared look and
/// behaviour of <see cref="MainMenuColumn"/> and <see cref="PauseMenuColumn"/>.
///
/// Look: the logo top left, its art lined up with the column (<see cref="LogoSize"/>, <see cref="LogoLeft"/>); the
/// buttons under it, dark translucent, the selected one in the theme's buttonPrimary with the accent bar on its left
/// (<see cref="MainMenuButtonFx"/>); a keyboard shortcut in small muted letters at the right of a button, hidden with
/// the pad; the key help line bottom left (follows the device), the version bottom right.
/// All sizes are reference units of a 1080-high screen: the canvas (or the frame, <see cref="MenuReferenceFrame"/>)
/// is scaled on the height, whatever the aspect (4:3 to 32:9).
///
/// Behaviour: explicit up / down navigation that wraps; the first button gets the focus when the menu shows and
/// each time it comes back from a sub-screen; the arrows bring the focus back after a click in empty space; the
/// shortcuts given with a <see cref="KeyCode"/> are handled here (none: the owner handles the key itself).
/// Sits on the menu's panel: its Update only runs while the menu is shown.
/// </summary>
public abstract class MenuColumn : MonoBehaviour
{
    // ---------- Layout (reference units: the screen is always 1080 high) ----------
    public const float Margin = 72f;                                 // left edge of the logo's art and of the column
    // The logo's visible art fills 85.5 % of the PNG's width (transparent margins): sized and shifted so the art lines up
    // exactly with the button column, left and right edges (user request, 19 Dec.).
    const float LogoArtShare = 0.8554f, LogoArtLeftShare = 0.0718f, LogoAspect = 2172f / 724f;
    public static readonly Vector2 LogoSize = new Vector2(ColumnWidth / LogoArtShare, ColumnWidth / LogoArtShare / LogoAspect);
    public static float LogoLeft => Margin - LogoSize.x * LogoArtLeftShare;
    public const float LogoTop = 56f;
    public static float ColumnTop => LogoTop + LogoSize.y + 36f;     // under the logo
    public const float ColumnWidth = 440f;
    public const float ButtonHeight = 56f;
    public const float ButtonSpacing = 10f;
    /// <summary>Right edge of the menu column (logo included), for the backdrop.</summary>
    public static float ColumnRight => Margin + Mathf.Max(LogoSize.x, ColumnWidth);
    public const float BottomMargin = 30f;
    const float LabelSize = 24f;
    const float LabelPadding = 28f;
    const float AccentWidth = 4f;

    protected struct Entry
    {
        public Button button;
        public string label;
        public string key;          // keyboard shortcut shown at the right (null: none)
        public KeyCode keyCode;     // handled by this component (None: shown only, the owner handles it)
    }

    protected readonly List<Entry> entries = new List<Entry>();
    readonly List<Button> visible = new List<Button>();
    protected RectTransform column;
    GameObject autoFocused;         // what the menu selected itself (moved when a button appears)
    bool started;

    protected void Add(Button b, string label, string key, KeyCode code)
    {
        if (b == null) return;
        entries.Add(new Entry { button = b, label = label, key = key, keyCode = code });
    }

    // ---------- Build helpers ----------

    /// <summary>
    /// The entries' parent becomes the column: anchored top left at (<see cref="Margin"/>, <see cref="ColumnTop"/>)
    /// of its parent, vertical layout sized by its buttons; other children are hidden; buttons re-ordered and styled.
    /// </summary>
    protected void BuildColumn(UITheme theme)
    {
        column = entries.Count > 0 ? entries[0].button.transform.parent as RectTransform : null;
        if (column != null)
        {
            UIThemeApplier.Place(column, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(Margin, -ColumnTop), new Vector2(ColumnWidth, 0f));
            column.localScale = Vector3.one;
            var layout = column.GetComponent<VerticalLayoutGroup>();
            if (layout == null) layout = column.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(0, 0, 0, 0);
            layout.spacing = ButtonSpacing;
            layout.childAlignment = TextAnchor.UpperLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            layout.childScaleWidth = false;
            layout.childScaleHeight = false;
            var fitter = column.GetComponent<ContentSizeFitter>();
            if (fitter == null) fitter = column.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            // Children that are not menu entries are left out of the column.
            var keep = new HashSet<Transform>();
            foreach (Entry e in entries) keep.Add(e.button.transform);
            foreach (Transform child in column)
                if (!keep.Contains(child)) child.gameObject.SetActive(false);
        }
        for (int i = 0; i < entries.Count; i++)
        {
            Entry e = entries[i];
            if (column != null && e.button.transform.parent == column) e.button.transform.SetSiblingIndex(i);
            StyleButton(e, theme);
        }
    }

    static void StyleButton(Entry e, UITheme theme)
    {
        Button b = e.button;
        var le = b.GetComponent<LayoutElement>();
        if (le == null) le = b.gameObject.AddComponent<LayoutElement>();
        le.minHeight = le.preferredHeight = ButtonHeight;
        le.flexibleHeight = 0f;

        var img = b.targetGraphic as Image ?? b.GetComponent<Image>();
        if (img != null)
        {
            img.sprite = null;
            img.type = Image.Type.Simple;
            img.color = Color.white;   // tint comes from the ColorBlock
            b.targetGraphic = img;
        }
        Color normal = theme.panelColor;
        normal.a = 0.55f;
        Color lit = theme.buttonPrimary;
        lit.a = 0.92f;
        var colors = b.colors;
        colors.normalColor = normal;
        colors.highlightedColor = normal;    // hovering selects (MainMenuButtonFx): one lit button at a time
        colors.selectedColor = lit;
        colors.pressedColor = Scale(lit, theme.buttonPressedDarken);
        colors.disabledColor = new Color(normal.r, normal.g, normal.b, 0.35f);
        colors.colorMultiplier = 1f;
        colors.fadeDuration = theme.buttonFadeDuration;
        b.colors = colors;
        b.transition = Selectable.Transition.ColorTint;

        // Label: left aligned, larger than a panel button (title screen). The legacy Text, if any, gets the same words.
        TMP_Text label = null;
        foreach (TMP_Text t in b.GetComponentsInChildren<TMP_Text>(true))
            if (t.name != "Key") { label = t; break; }
        if (label != null)
        {
            UIThemeApplier.Text(label, UITextRole.Heading);
            label.fontSize = LabelSize;
            label.enableAutoSizing = false;
            label.text = e.label;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.margin = new Vector4(LabelPadding, 0f, e.key != null ? 56f : LabelPadding, 0f);
            label.raycastTarget = false;
            UIThemeApplier.Stretch(label.rectTransform);
        }
        var legacy = b.GetComponentInChildren<Text>(true);
        if (legacy != null) legacy.text = e.label;

        // Keyboard shortcut at the right, muted, keyboard / mouse only (the pad has no letter keys).
        if (e.key != null && b.transform.Find("Key") == null)
        {
            var key = theme.CreateText(b.transform, "Key", UITextRole.Small);
            key.alignment = TextAlignmentOptions.MidlineRight;
            key.color = theme.textMuted;
            UIThemeApplier.Place(key.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(1f, 0.5f),
                new Vector2(-20f, 0f), new Vector2(40f, 0f));
            InputHintText.Bind(key, e.key, "");
        }

        // Accent bar on the left, shown while selected (same colour as the pad's selection frame).
        Transform bar = b.transform.Find("AccentLeft");
        Image accent = bar != null ? bar.GetComponent<Image>() : theme.AddAccentLine((RectTransform)b.transform, theme.accentQuest, top: false);
        accent.color = theme.accentQuest;
        ((RectTransform)accent.transform).sizeDelta = new Vector2(AccentWidth, 0f);

        var fx = b.GetComponent<MainMenuButtonFx>();
        if (fx == null) fx = b.gameObject.AddComponent<MainMenuButtonFx>();
        fx.Init(accent.gameObject, label, theme.textPrimary, Color.white);
    }

    /// <summary>The version bottom right of <paramref name="parent"/>: its « VersionText » when it has one, else a new one.</summary>
    protected static TMP_Text BuildVersion(UITheme theme, RectTransform parent)
    {
        Transform old = parent.Find("VersionText");
        TMP_Text text = old != null ? old.GetComponent<TMP_Text>() : null;
        if (text == null) text = theme.CreateText(parent, "VersionText", UITextRole.Small);
        UIThemeApplier.Text(text, UITextRole.Small);
        text.color = theme.textMuted;
        text.text = VersionLine();
        text.alignment = TextAlignmentOptions.BottomRight;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.raycastTarget = false;
        UIThemeApplier.Place(text.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
            new Vector2(-Margin * 0.5f, BottomMargin), new Vector2(600f, 24f));
        return text;
    }

    /// <summary>« v0.1.0 · WarpZone » (Player Settings); the default company name of a new Unity project is left out.</summary>
    public static string VersionLine()
    {
        string v = Application.version ?? "";
        if (v.Length > 0 && v[0] != 'v' && v[0] != 'V') v = "v" + v;
        string company = Application.companyName;
        if (string.IsNullOrEmpty(company) || company == "DefaultCompany") return v;
        return v.Length > 0 ? v + "  ·  " + company : company;
    }

    /// <summary>The key help line bottom left of <paramref name="parent"/>, following the device.</summary>
    protected static TMP_Text BuildHint(UITheme theme, RectTransform parent, string keyboard, string pad)
    {
        Transform old = parent.Find("MenuHint");
        if (old != null) return old.GetComponent<TMP_Text>();
        var hint = theme.CreateText(parent, "MenuHint", UITextRole.Small);
        hint.color = theme.textDisabled;
        hint.alignment = TextAlignmentOptions.BottomLeft;
        UIThemeApplier.Place(hint.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f),
            new Vector2(Margin, BottomMargin), new Vector2(900f, 24f));
        InputHintText.Bind(hint, keyboard, pad);
        return hint;
    }

    // ---------- Navigation ----------

    /// <summary>
    /// Call after showing / hiding a button: explicit up / down chain over the visible ones (wrapping), and the
    /// focus moves to the new first button if the player has not moved it yet.
    /// </summary>
    public void RefreshNavigation()
    {
        visible.Clear();
        foreach (Entry e in entries)
            if (e.button != null && e.button.gameObject.activeSelf && e.button.interactable) visible.Add(e.button);
        for (int i = 0; i < visible.Count; i++)
        {
            Navigation nav = visible[i].navigation;
            nav.mode = Navigation.Mode.Explicit;
            nav.selectOnUp = visible[(i - 1 + visible.Count) % visible.Count];
            nav.selectOnDown = visible[(i + 1) % visible.Count];
            nav.selectOnLeft = null;
            nav.selectOnRight = null;
            visible[i].navigation = nav;
        }
        if (column != null) LayoutRebuilder.MarkLayoutForRebuild(column);

        EventSystem es = EventSystem.current;
        if (es == null || !isActiveAndEnabled) return;
        GameObject sel = es.currentSelectedGameObject;
        if (sel == null || sel == autoFocused || !IsOurs(sel)) FocusFirst();
    }

    protected virtual void OnEnable()
    {
        // Back from a sub-screen (options, save menu, credits...): focus again on the first button.
        if (started) FocusFirst();
    }

    protected virtual void Start()
    {
        started = true;
        FocusFirst();
    }

    /// <summary>Selects the first usable button (no sound: the player did not choose it).</summary>
    public void FocusFirst()
    {
        EventSystem es = EventSystem.current;
        if (es == null || visible.Count == 0) return;
        Button first = null;
        foreach (Button b in visible)
            if (b != null && b.gameObject.activeInHierarchy && b.interactable) { first = b; break; }
        if (first == null) return;
        MainMenuButtonFx.Silent = true;
        // Still « selected » from before the menu was hidden: the button cleared its own state when it was
        // disabled, so it is deselected first to be lit again.
        if (es.currentSelectedGameObject == first.gameObject) es.SetSelectedGameObject(null);
        es.SetSelectedGameObject(first.gameObject);
        MainMenuButtonFx.Silent = false;
        autoFocused = first.gameObject;
    }

    bool IsOurs(GameObject go)
    {
        foreach (Button b in visible) if (b != null && b.gameObject == go) return true;
        return false;
    }

    /// <summary>False while something else owns the keyboard over the menu (a confirmation): no focus taken back.</summary>
    protected virtual bool MayTakeFocus => true;

    protected virtual void Update()
    {
        // Keyboard: a click on empty space drops the selection; the arrows bring it back (not Entrée: it would also
        // validate the button in the same frame).
        EventSystem es = EventSystem.current;
        if (es != null && MayTakeFocus)
        {
            GameObject sel = es.currentSelectedGameObject;
            bool lost = sel == null || !sel.activeInHierarchy || !IsOurs(sel);
            if (lost && (Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.DownArrow)))
                FocusFirst();
        }

        // Shortcuts shown on the buttons. Not while a text field has the keyboard.
        if (!Input.anyKeyDown || TextFieldFocused(es)) return;
        foreach (Entry e in entries)
        {
            if (e.keyCode == KeyCode.None || !Input.GetKeyDown(e.keyCode)) continue;
            if (e.button != null && e.button.gameObject.activeInHierarchy && e.button.interactable)
            {
                es?.SetSelectedGameObject(e.button.gameObject);
                e.button.onClick.Invoke();
            }
            return;
        }
    }

    static bool TextFieldFocused(EventSystem es)
    {
        GameObject sel = es != null ? es.currentSelectedGameObject : null;
        if (sel == null) return false;
        var tmp = sel.GetComponent<TMP_InputField>();
        if (tmp != null && tmp.isFocused) return true;
        var legacy = sel.GetComponent<InputField>();
        return legacy != null && legacy.isFocused;
    }

    static Color Scale(Color c, float k) => new Color(Mathf.Clamp01(c.r * k), Mathf.Clamp01(c.g * k), Mathf.Clamp01(c.b * k), c.a);
}
