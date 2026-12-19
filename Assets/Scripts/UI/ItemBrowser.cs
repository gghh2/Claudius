using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>One cell of an <see cref="ItemGridView"/>: an item, its look, its corner labels.</summary>
public class ItemCellData
{
    public string key;              // unique in the view (selection)
    public string id;               // item id
    public string name;             // display name (tooltip, initials)
    public Sprite icon;
    public Color accent;            // top line of the cell, selection outline
    public string topRight;         // e.g. stock « ×3 »
    public string bottomRight;      // e.g. quantity « ×2 »
    public string bottomLeft;       // e.g. price « 30 cr »
    public Color bottomLeftColor = Color.white;
    public bool dimmed;             // sold out, already owned: icon greyed
    public string category;         // tooltip
    public Func<string> tooltipBody;
    public object payload;          // caller's own data
    public bool held;               // in the player's hand: « En main » tag and green bar (not the selection)
    public Action activated;        // double-click (inventory: take in hand); null = none
}

/// <summary>
/// Grid of item cells inside a scroll list (inventory « Sac » / « Équipement », shop « Acheter » /
/// « Vendre »): section titles, foldable sections, square cells with icon and corner labels, hover
/// tooltip, click to select (selection updated in place: a click never rebuilds the grid).
/// </summary>
public class ItemGridView
{
    public const float CellSize = 84f;
    public const float CellGap = 8f;
    public const float CellIcon = 52f;

    class CellView
    {
        public ItemCellData data;
        public Button button;
        public Outline outline;
    }

    readonly RectTransform content;
    readonly ItemTooltip tooltip;
    readonly float width;
    readonly List<CellView> cells = new List<CellView>();

    /// <summary>Key of the selected cell (kept across rebuilds by the caller).</summary>
    public string SelectedKey { get; set; }

    /// <summary>A cell was clicked (after the selection is shown).</summary>
    public event Action<ItemCellData> Selected;

    public ItemGridView(RectTransform content, ItemTooltip tooltip, float width)
    {
        this.content = content;
        this.tooltip = tooltip;
        this.width = width;
    }

    /// <summary>Empties the list (out of the layout at once: Destroy waits for the end of the frame).</summary>
    public void Clear()
    {
        foreach (Transform child in content)
        {
            child.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(child.gameObject);
        }
        cells.Clear();
        if (tooltip != null) tooltip.Hide();
    }

    public void SectionTitle(string text)
    {
        var t = UITheme.Current.CreateText(content, "Section_" + text, UITextRole.Label);
        t.text = text;
        t.alignment = TextAlignmentOptions.BottomLeft;
        t.margin = new Vector4(2f, 0f, 0f, 2f);
        AddHeight(t.gameObject, 28f);
    }

    /// <summary>A section title that folds / unfolds its content (« + Épuisé (3) »; the theme font has no triangle glyphs).</summary>
    public void SectionToggle(string text, bool open, Action toggle)
    {
        var theme = UITheme.Current;
        var btn = theme.CreateButton(content, (open ? "-  " : "+  ") + text, UIButtonKind.Secondary);
        var label = btn.GetComponentInChildren<TMP_Text>(true);
        if (label != null)
        {
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.enableAutoSizing = false;
            label.fontSize = theme.labelSize + 2f;
            label.color = theme.textMuted;
            label.margin = new Vector4(10f, 0f, 0f, 0f);
        }
        AddHeight(btn.gameObject, 30f);
        btn.onClick.AddListener(() => toggle?.Invoke());
    }

    public void EmptyLine(string message)
    {
        var t = UITheme.Current.CreateText(content, "Empty", UITextRole.Muted);
        t.text = message;
        t.textWrappingMode = TextWrappingModes.Normal;
        t.alignment = TextAlignmentOptions.TopLeft;
        t.margin = new Vector4(4f, 8f, 4f, 0f);
        AddHeight(t.gameObject, 80f);
    }

    public void Grid(string name, List<ItemCellData> entries)
    {
        var gridGO = new GameObject(name, typeof(RectTransform));
        gridGO.transform.SetParent(content, false);
        var grid = gridGO.AddComponent<GridLayoutGroup>();
        grid.cellSize = new Vector2(CellSize, CellSize);
        grid.spacing = new Vector2(CellGap, CellGap);
        grid.startCorner = GridLayoutGroup.Corner.UpperLeft;
        grid.startAxis = GridLayoutGroup.Axis.Horizontal;
        grid.childAlignment = TextAnchor.UpperLeft;
        grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        grid.constraintCount = Mathf.Max(1, Mathf.FloorToInt((width - 12f + CellGap) / (CellSize + CellGap)));
        foreach (ItemCellData e in entries) BuildCell(gridGO.transform, e);
    }

    /// <summary>Selects a cell by its data (also from code: the first cell after a rebuild).</summary>
    public void Select(ItemCellData data)
    {
        SelectedKey = data != null ? data.key : null;
        foreach (CellView view in cells) ApplySelection(view);
        if (data != null) Selected?.Invoke(data);
    }

    void BuildCell(Transform parent, ItemCellData data)
    {
        var theme = UITheme.Current;

        var cell = new GameObject("Cell_" + data.id, typeof(RectTransform));
        cell.transform.SetParent(parent, false);
        var bg = cell.AddComponent<Image>();
        UIThemeApplier.Card(bg);
        UIThemeApplier.SetAccentColor(bg.rectTransform, data.accent, top: true);

        // Whole cell is clickable; the background tint shows hover / selection.
        bg.color = Color.white;
        var button = cell.AddComponent<Button>();
        button.targetGraphic = bg;
        var colors = button.colors;
        colors.colorMultiplier = 1f;
        colors.fadeDuration = theme.buttonFadeDuration;
        button.colors = colors;
        Navigation nav = button.navigation;
        nav.mode = Navigation.Mode.None;
        button.navigation = nav;
        button.onClick.AddListener(() => Clicked(data));

        var view = new CellView { data = data, button = button };
        cells.Add(view);
        ApplySelection(view);

        if (data.icon != null)
        {
            Image icon = UIIcons.CreateImage(cell.transform, data.icon, CellIcon);
            UIThemeApplier.Place(icon.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, 4f), new Vector2(CellIcon, CellIcon));
            if (data.dimmed) icon.color = new Color(1f, 1f, 1f, 0.35f);
        }
        else
        {
            var initials = theme.CreateText(cell.transform, "Initials", UITextRole.Heading);
            initials.text = Initials(data.name);
            initials.color = theme.textMuted;
            initials.alignment = TextAlignmentOptions.Center;
            initials.raycastTarget = false;
            UIThemeApplier.Stretch(initials.rectTransform, new Vector2(4f, 8f), new Vector2(4f, 4f));
        }

        if (data.held) HeldMark(cell.transform, theme);
        Corner(cell.transform, "TopRight", data.topRight, TextAlignmentOptions.TopRight, theme.textPrimary);
        Corner(cell.transform, "BottomRight", data.bottomRight, TextAlignmentOptions.BottomRight, theme.textPrimary);
        Corner(cell.transform, "BottomLeft", data.bottomLeft, TextAlignmentOptions.BottomLeft, data.bottomLeftColor);

        var hover = cell.AddComponent<UIHoverHandler>();
        hover.Entered = () =>
        {
            if (tooltip != null) tooltip.Show(data.name, data.category, data.accent, data.tooltipBody != null ? data.tooltipBody() : "");
        };
        hover.Exited = () => { if (tooltip != null) tooltip.Hide(); };
    }

    // Double-click: a second click on the same cell within DoubleClickSeconds (unscaled: panels pause the game).
    const float DoubleClickSeconds = 0.35f;
    string lastClickKey;
    float lastClickTime = -1f;

    void Clicked(ItemCellData data)
    {
        bool twice = data.key == lastClickKey && Time.unscaledTime - lastClickTime <= DoubleClickSeconds;
        lastClickKey = twice ? null : data.key;
        lastClickTime = Time.unscaledTime;
        Select(data);
        if (twice && data.activated != null) data.activated();
    }

    /// <summary>« En main »: a tag at the top left and a bar along the bottom, in the success colour.</summary>
    static void HeldMark(Transform cell, UITheme theme)
    {
        var bar = new GameObject("HeldBar", typeof(RectTransform));
        bar.transform.SetParent(cell, false);
        var img = bar.AddComponent<Image>();
        img.color = theme.accentSuccess;
        img.raycastTarget = false;
        var rt = img.rectTransform;
        rt.anchorMin = new Vector2(0f, 0f);
        rt.anchorMax = new Vector2(1f, 0f);
        rt.pivot = new Vector2(0.5f, 0f);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = new Vector2(0f, 3f);
        Corner(cell, "Held", "En main", TextAlignmentOptions.TopLeft, theme.accentSuccess);
    }

    static void Corner(Transform cell, string name, string text, TextAlignmentOptions alignment, Color color)
    {
        if (string.IsNullOrEmpty(text)) return;
        var t = UITheme.Current.CreateText(cell, name, UITextRole.Small);
        t.text = text;
        t.color = color;
        t.fontStyle = FontStyles.Bold;
        t.alignment = alignment;
        t.raycastTarget = false;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        UIThemeApplier.Stretch(t.rectTransform, new Vector2(6f, 4f), new Vector2(7f, 4f));
    }

    void ApplySelection(CellView view)
    {
        var theme = UITheme.Current;
        bool selected = view.data.key == SelectedKey;
        Color baseColor = selected ? Shade(theme.cardColor, 2.1f, 1f) : theme.cardColor;
        var colors = view.button.colors;
        colors.normalColor = baseColor;
        colors.highlightedColor = Shade(baseColor, 1.45f, 1f);
        colors.selectedColor = baseColor;
        colors.pressedColor = Shade(baseColor, 0.85f, 1f);
        view.button.colors = colors;

        if (selected && view.outline == null)
        {
            Color accent = view.data.accent;
            view.outline = view.button.gameObject.AddComponent<Outline>();
            view.outline.effectColor = new Color(accent.r, accent.g, accent.b, 0.9f);
            view.outline.effectDistance = new Vector2(1.5f, -1.5f);
        }
        if (view.outline != null) view.outline.enabled = selected;
    }

    public static string Initials(string name)
    {
        if (string.IsNullOrEmpty(name)) return "?";
        var sb = new System.Text.StringBuilder();
        foreach (string word in name.Split(' ', '\'', '-'))
        {
            if (word.Length == 0 || !char.IsLetter(word[0])) continue;
            if (word.Length <= 2 && sb.Length > 0) continue; // « de », « la »
            sb.Append(char.ToUpperInvariant(word[0]));
            if (sb.Length == 2) break;
        }
        return sb.Length > 0 ? sb.ToString() : name.Substring(0, 1).ToUpperInvariant();
    }

    public static void AddHeight(GameObject go, float height)
    {
        var le = go.GetComponent<LayoutElement>();
        if (le == null) le = go.AddComponent<LayoutElement>();
        le.minHeight = height;
        le.preferredHeight = height;
        le.flexibleHeight = 0f;
    }

    static Color Shade(Color c, float k, float alpha) =>
        new Color(Mathf.Clamp01(c.r * k), Mathf.Clamp01(c.g * k), Mathf.Clamp01(c.b * k), alpha);
}

/// <summary>
/// Detail pane of the selected item (inventory, shop): icon, category, name, label / value rows,
/// description, characteristics, up to two text blocks (mission, excerpt), a note, a progress
/// bar (craft) and two action buttons at the bottom (« Lire » / « Consommer », « Acheter »,
/// « Vendre », « Fabriquer »), sometimes a third one (<see cref="SetThirdButton"/>: the inventory's « Poser au sol »
/// next to « Cuire 1 » / « Cuire tout »).
/// </summary>
public class ItemDetailPane
{
    const float Pad = 24f;
    const float InfoLabelWidth = 130f;
    const int MaxRows = 4;
    const float ButtonWidth = 160f;
    const float ButtonGap = 12f;
    const float ButtonHeight = 44f;
    const float NarrowButtonWidth = 116f;

    GameObject root;
    ScrollRect scroll;
    TextMeshProUGUI empty;
    GameObject iconRow;
    Image icon;
    TextMeshProUGUI category;
    TextMeshProUGUI title;
    readonly GameObject[] rows = new GameObject[MaxRows];
    readonly TextMeshProUGUI[] rowLabels = new TextMeshProUGUI[MaxRows];
    readonly TextMeshProUGUI[] rowValues = new TextMeshProUGUI[MaxRows];
    TextMeshProUGUI description;
    TextMeshProUGUI specs;
    readonly List<GameObject> blocks = new List<GameObject>();
    readonly List<TextMeshProUGUI> blockLabels = new List<TextMeshProUGUI>();
    readonly List<TextMeshProUGUI> blockValues = new List<TextMeshProUGUI>();
    TextMeshProUGUI note;
    GameObject progress;
    RectTransform progressFill;

    /// <summary>The pane itself (to show / hide it with its tab).</summary>
    public GameObject Pane { get; private set; }

    /// <summary>Main action (bottom left).</summary>
    public Button Primary { get; private set; }
    /// <summary>Second action, right of the main one.</summary>
    public Button Secondary { get; private set; }
    /// <summary>Third action, hidden unless <see cref="SetThirdButton"/> is used (the three then share the row).</summary>
    public Button Tertiary { get; private set; }
    RectTransform paneTransform;

    /// <summary>
    /// Builds the pane in <paramref name="parent"/> between the given offsets (stretched), with one
    /// text block per entry of <paramref name="blockHeights"/>.
    /// </summary>
    public static ItemDetailPane Build(RectTransform parent, Vector2 offsetMin, Vector2 offsetMax, string emptyText, params float[] blockHeights)
    {
        var theme = UITheme.Current;
        var p = new ItemDetailPane();

        var pane = new GameObject("Details", typeof(RectTransform), typeof(Image));
        pane.transform.SetParent(parent, false);
        p.Pane = pane;
        var paneRT = (RectTransform)pane.transform;
        p.paneTransform = paneRT;
        paneRT.anchorMin = Vector2.zero;
        paneRT.anchorMax = Vector2.one;
        paneRT.offsetMin = offsetMin;
        paneRT.offsetMax = offsetMax;
        var paneBg = pane.GetComponent<Image>();
        UIThemeApplier.Card(paneBg);
        paneBg.raycastTarget = false;

        p.empty = theme.CreateText(paneRT, "Empty", UITextRole.Muted);
        p.empty.text = emptyText;
        p.empty.alignment = TextAlignmentOptions.Center;
        p.empty.textWrappingMode = TextWrappingModes.Normal;
        UIThemeApplier.Stretch(p.empty.rectTransform, new Vector2(Pad, 0f), new Vector2(Pad, 0f));

        // The content scrolls inside a clipped viewport (F7 BUG-20261218-104422): a long description
        // (« Carte manuscrite tracée à la main... ») was squeezed to one line with « ... » when the
        // rows, the specs and the blocks did not leave it room above the buttons.
        var viewport = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
        viewport.transform.SetParent(paneRT, false);
        var viewportRT = (RectTransform)viewport.transform;
        UIThemeApplier.Stretch(viewportRT, new Vector2(Pad, 100f), new Vector2(Pad, 20f));
        var viewportImg = viewport.GetComponent<Image>();
        viewportImg.color = Color.clear;   // catches the mouse wheel; draws nothing
        viewportImg.raycastTarget = true;

        p.root = new GameObject("Content", typeof(RectTransform));
        p.root.transform.SetParent(viewportRT, false);
        var rootRT = (RectTransform)p.root.transform;
        rootRT.anchorMin = new Vector2(0f, 1f);
        rootRT.anchorMax = Vector2.one;
        rootRT.pivot = new Vector2(0.5f, 1f);
        rootRT.offsetMin = Vector2.zero;
        rootRT.offsetMax = Vector2.zero;
        var fitter = p.root.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;

        p.scroll = viewport.AddComponent<ScrollRect>();
        p.scroll.viewport = viewportRT;
        p.scroll.content = rootRT;
        p.scroll.horizontal = false;
        p.scroll.vertical = true;
        p.scroll.movementType = ScrollRect.MovementType.Clamped;
        p.scroll.scrollSensitivity = 30f;
        p.scroll.inertia = false;

        var layout = p.root.AddComponent<VerticalLayoutGroup>();
        layout.spacing = 8f;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        // Icon (64 px), top left of the pane; the row is hidden when the item has none.
        p.iconRow = new GameObject("IconRow", typeof(RectTransform));
        p.iconRow.transform.SetParent(rootRT, false);
        ItemGridView.AddHeight(p.iconRow, UIIcons.DetailSize);
        p.icon = UIIcons.CreateImage(p.iconRow.transform, null, UIIcons.DetailSize);
        UIThemeApplier.Place(p.icon.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
            Vector2.zero, new Vector2(UIIcons.DetailSize, UIIcons.DetailSize));

        p.category = theme.CreateText(rootRT, "Category", UITextRole.Label);
        ItemGridView.AddHeight(p.category.gameObject, 22f);

        p.title = theme.CreateText(rootRT, "Name", UITextRole.Heading);
        p.title.fontStyle = FontStyles.Bold;
        p.title.textWrappingMode = TextWrappingModes.Normal;
        p.title.overflowMode = TextOverflowModes.Ellipsis;
        p.title.alignment = TextAlignmentOptions.TopLeft;
        p.title.enableAutoSizing = true;
        p.title.fontSizeMax = theme.headingSize + 2f;
        p.title.fontSizeMin = theme.smallSize;
        ItemGridView.AddHeight(p.title.gameObject, 34f);

        for (int i = 0; i < MaxRows; i++)
        {
            var row = new GameObject("Row" + i, typeof(RectTransform));
            row.transform.SetParent(rootRT, false);
            ItemGridView.AddHeight(row, 26f);
            var l = theme.CreateText(row.transform, "Label", UITextRole.Label);
            UIThemeApplier.Place(l.rectTransform, Vector2.zero, new Vector2(0f, 1f), new Vector2(0f, 0.5f),
                Vector2.zero, new Vector2(InfoLabelWidth, 0f));
            var v = theme.CreateText(row.transform, "Value", UITextRole.Body);
            UIThemeApplier.Stretch(v.rectTransform, new Vector2(InfoLabelWidth, 0f), Vector2.zero);
            p.rows[i] = row;
            p.rowLabels[i] = l;
            p.rowValues[i] = v;
            row.SetActive(false);
        }

        // Description and characteristics: as tall as their text (TMP preferred height).
        p.description = theme.CreateText(rootRT, "Description", UITextRole.Muted);
        p.description.textWrappingMode = TextWrappingModes.Normal;
        p.description.overflowMode = TextOverflowModes.Overflow;   // whole text; the content scrolls
        p.description.alignment = TextAlignmentOptions.TopLeft;

        p.specs = theme.CreateText(rootRT, "Specs", UITextRole.Small);
        p.specs.color = theme.textPrimary;
        p.specs.textWrappingMode = TextWrappingModes.Normal;
        p.specs.overflowMode = TextOverflowModes.Overflow;
        p.specs.alignment = TextAlignmentOptions.TopLeft;
        p.specs.lineSpacing = 6f;

        foreach (float h in blockHeights)
        {
            var block = new GameObject("Block" + p.blocks.Count, typeof(RectTransform));
            block.transform.SetParent(rootRT, false);
            ItemGridView.AddHeight(block, h);
            var bl = theme.CreateText(block.transform, "Label", UITextRole.Label);
            UIThemeApplier.Place(bl.rectTransform, new Vector2(0f, 1f), Vector2.one, new Vector2(0f, 1f),
                Vector2.zero, new Vector2(0f, 20f));
            var bv = theme.CreateText(block.transform, "Value", UITextRole.Body);
            bv.textWrappingMode = TextWrappingModes.Normal;
            bv.overflowMode = TextOverflowModes.Ellipsis;
            bv.alignment = TextAlignmentOptions.TopLeft;
            UIThemeApplier.Stretch(bv.rectTransform, Vector2.zero, new Vector2(0f, 24f));
            p.blocks.Add(block);
            p.blockLabels.Add(bl);
            p.blockValues.Add(bv);
            block.SetActive(false);
        }

        // Note (a refusal reason...) just above the buttons.
        p.note = theme.CreateText(paneRT, "Note", UITextRole.Small);
        p.note.textWrappingMode = TextWrappingModes.Normal;
        p.note.alignment = TextAlignmentOptions.BottomLeft;
        UIThemeApplier.Place(p.note.rectTransform, Vector2.zero, new Vector2(1f, 0f), Vector2.zero,
            new Vector2(Pad, 72f), new Vector2(-2f * Pad, 22f));

        // Progress bar (timed craft), between the note and the buttons; hidden until used.
        var track = new GameObject("Progress", typeof(RectTransform), typeof(Image));
        track.transform.SetParent(paneRT, false);
        var trackImg = track.GetComponent<Image>();
        trackImg.color = new Color(1f, 1f, 1f, 0.12f);
        trackImg.raycastTarget = false;
        UIThemeApplier.Place((RectTransform)track.transform, Vector2.zero, new Vector2(1f, 0f), Vector2.zero,
            new Vector2(Pad, 66f), new Vector2(-2f * Pad, 5f));
        var fill = new GameObject("Fill", typeof(RectTransform), typeof(Image));
        fill.transform.SetParent(track.transform, false);
        var fillImg = fill.GetComponent<Image>();
        fillImg.color = theme.accentSuccess;
        fillImg.raycastTarget = false;
        p.progressFill = (RectTransform)fill.transform;
        UIThemeApplier.Stretch(p.progressFill);
        p.progressFill.anchorMax = new Vector2(0f, 1f);
        p.progress = track;
        track.SetActive(false);

        p.Primary = theme.CreateButton(paneRT, "", UIButtonKind.Primary);
        p.Secondary = theme.CreateButton(paneRT, "", UIButtonKind.Secondary);
        p.Tertiary = theme.CreateButton(paneRT, "", UIButtonKind.Secondary);
        p.LayoutButtons(ButtonWidth);

        p.ShowEmpty(null);
        return p;
    }

    /// <summary>Nothing selected: the empty message (or <paramref name="text"/>).</summary>
    public void ShowEmpty(string text)
    {
        root.SetActive(false);
        empty.gameObject.SetActive(true);
        if (text != null) empty.text = text;
        note.text = "";
        progress.SetActive(false);
        HideButtons();
    }

    /// <summary>Starts showing an item: header filled, rows / blocks / note / buttons cleared.</summary>
    public void Show(Sprite iconSprite, string categoryText, Color accent, string name)
    {
        // Another item: back to the top. The same one refreshed (craft, balance): the scroll stays.
        bool sameItem = root.activeSelf && title.text == name && category.text == categoryText;
        root.SetActive(true);
        if (scroll != null && !sameItem) { scroll.StopMovement(); ((RectTransform)root.transform).anchoredPosition = Vector2.zero; }
        empty.gameObject.SetActive(false);
        UIIcons.SetSprite(icon, iconSprite);
        iconRow.SetActive(iconSprite != null);
        category.text = categoryText;
        category.color = accent;
        title.text = name;
        for (int i = 0; i < MaxRows; i++) rows[i].SetActive(false);
        foreach (GameObject b in blocks) b.SetActive(false);
        SetDescription(null);
        SetSpecs(null);
        note.text = "";
        progress.SetActive(false);
        HideButtons();
    }

    void HideButtons()
    {
        Primary.gameObject.SetActive(false);
        Secondary.gameObject.SetActive(false);
        Tertiary.gameObject.SetActive(false);
        LayoutButtons(ButtonWidth);
    }

    /// <summary>
    /// Shows the third action, right of the second one: the three buttons are narrowed to share the bottom row
    /// (back to two wide buttons at the next <see cref="Show"/>).
    /// </summary>
    public void SetThirdButton(string label, UIButtonKind kind, Action onClick)
    {
        float inner = paneTransform.rect.width - 2f * Pad;
        LayoutButtons(inner > 0f ? Mathf.Min(ButtonWidth, (inner - 2f * ButtonGap) / 3f) : NarrowButtonWidth);
        SetButton(Tertiary, label, kind, onClick);
    }

    void LayoutButtons(float width)
    {
        Button[] row = { Primary, Secondary, Tertiary };
        for (int i = 0; i < row.Length; i++)
            UIThemeApplier.Place((RectTransform)row[i].transform, Vector2.zero, Vector2.zero, Vector2.zero,
                new Vector2(Pad + i * (width + ButtonGap), 20f), new Vector2(width, ButtonHeight));
    }

    /// <summary>Label / value row <paramref name="index"/> (0..3).</summary>
    public void SetRow(int index, string label, string value, Color? valueColor = null)
    {
        if (index < 0 || index >= MaxRows) return;
        rows[index].SetActive(true);
        rowLabels[index].text = label;
        rowValues[index].text = value;
        rowValues[index].color = valueColor ?? UITheme.Current.textPrimary;
    }

    public void SetDescription(string text)
    {
        description.text = text ?? "";
        description.gameObject.SetActive(!string.IsNullOrEmpty(text));
    }

    public void SetSpecs(List<string> lines)
    {
        bool any = lines != null && lines.Count > 0;
        specs.text = any ? string.Join("\n", lines) : "";
        specs.gameObject.SetActive(any);
    }

    /// <summary>Text block <paramref name="index"/> (in the order of the heights given to Build).</summary>
    public void SetBlock(int index, string label, string value, Color? color = null, bool italic = false)
    {
        if (index < 0 || index >= blocks.Count) return;
        blocks[index].SetActive(true);
        blockLabels[index].text = label;
        blockValues[index].text = value;
        blockValues[index].color = color ?? UITheme.Current.textMuted;
        blockValues[index].fontStyle = italic ? FontStyles.Italic : FontStyles.Normal;
    }

    public void SetNote(string text, Color? color = null)
    {
        note.text = text ?? "";
        note.color = color ?? UITheme.Current.textMuted;
    }

    /// <summary>Progress bar above the buttons: <paramref name="t"/> in 0..1, or null to hide it.</summary>
    public void SetProgress(float? t)
    {
        progress.SetActive(t.HasValue);
        if (t.HasValue) progressFill.anchorMax = new Vector2(Mathf.Clamp01(t.Value), 1f);
    }

    /// <summary>Shows an action button with its label, kind and click.</summary>
    public static void SetButton(Button button, string label, UIButtonKind kind, Action onClick)
    {
        button.gameObject.SetActive(true);
        UIThemeApplier.Button(button, kind, label);
        button.onClick.RemoveAllListeners();
        if (onClick != null) button.onClick.AddListener(() => onClick());
    }
}
