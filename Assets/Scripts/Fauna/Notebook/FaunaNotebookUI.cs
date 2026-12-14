using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Fauna notebook panel (key K): an open field journal, sketch on the left
/// page, notes on the right page, one double page per observed species.
/// Built at runtime with its own Canvas and registered in
/// <see cref="UnifiedUIManager"/> (panel stack, ESC, pause), so nothing has to
/// be placed in the scene. Lives on the FaunaNotebook object.
/// </summary>
public class FaunaNotebookUI : MonoBehaviour
{
    public const KeyCode ToggleKey = KeyCode.K;

    /// <summary>Above the HUD (credits 90, minimap 91, clock/markers 100), below shop (200), reader (250) and toasts.</summary>
    const int SortingOrder = 150;
    const int MaxPlacesShown = 4;
    /// <summary>Design size of the open book (leather cover), in reference units.</summary>
    static readonly Vector2 BookSize = new Vector2(1600f, 960f);
    const float BookHeightFraction = 0.76f;
    const float BookWidthFraction = 0.92f;
    static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    GameObject root;
    RawImage sketchImage;
    AspectRatioFitter sketchFitter;
    TextMeshProUGUI sketchCaption;
    TextMeshProUGUI emptyText;
    TextMeshProUGUI pageNumber;
    TextMeshProUGUI titleText;
    TextMeshProUGUI notesText;
    TextMeshProUGUI indexText;
    Button previousButton;
    Button nextButton;

    int pageIndex;
    CreatureSpeciesId lastUpdated = CreatureSpeciesId.Unknown;

    public bool IsOpen => root != null && root.activeSelf;

    void Start()
    {
        BuildUI();
        root.SetActive(false);
        FaunaNotebook.EntryUpdated += OnEntryUpdated;
        FaunaNotebook.Reloaded += OnReloaded;
    }

    void OnDestroy()
    {
        FaunaNotebook.EntryUpdated -= OnEntryUpdated;
        FaunaNotebook.Reloaded -= OnReloaded;
        if (root != null) Destroy(root);
    }

    void Update()
    {
        if (root == null) return;
        if (DevConsole.Instance != null && DevConsole.Instance.IsOpen) return;
        if (UIInputUtils.IsTypingInInputField()) return;

        if (Input.GetKeyDown(ToggleKey))
        {
            if (IsOpen) Close();
            else Open();
            return;
        }

        if (!IsOpen) return;
        if (Input.GetKeyDown(KeyCode.LeftArrow)) Turn(-1);
        else if (Input.GetKeyDown(KeyCode.RightArrow)) Turn(1);
    }

    // ===== Open / close =====

    public void Open()
    {
        if (!SceneNames.IsGameActive || FaunaNotebook.Instance == null) return;
        UnifiedUIManager ui = UnifiedUIManager.Instance;
        if (ui != null && ui.IsShowingPanel) return;

        List<FaunaNotebookEntry> entries = FaunaNotebook.Instance.OrderedEntries();
        if (lastUpdated != CreatureSpeciesId.Unknown)
        {
            int i = entries.FindIndex(e => e.species == FaunaSpeciesRegistry.Id(lastUpdated));
            if (i >= 0) pageIndex = i;
            lastUpdated = CreatureSpeciesId.Unknown;
        }
        Refresh();

        if (ui != null)
        {
            ui.RegisterRuntimePanel(UnifiedUIPanelNames.FaunaNotebook, root, SortingOrder);
            ui.NavigateTo(UnifiedUIPanelNames.FaunaNotebook);
        }
        else root.SetActive(true);
    }

    public void Close()
    {
        if (!IsOpen) return;
        UnifiedUIManager ui = UnifiedUIManager.Instance;
        if (ui != null) ui.NavigateBack();
        else root.SetActive(false);
    }

    void Turn(int delta)
    {
        int count = FaunaNotebook.Instance != null ? FaunaNotebook.Instance.Entries.Count : 0;
        if (count == 0) return;
        pageIndex = Mathf.Clamp(pageIndex + delta, 0, count - 1);
        Refresh();
    }

    void OnEntryUpdated(CreatureSpeciesId species, bool isNew)
    {
        lastUpdated = species;
        if (IsOpen) Refresh();
    }

    void OnReloaded()
    {
        pageIndex = 0;
        lastUpdated = CreatureSpeciesId.Unknown;
        if (IsOpen) Refresh();
    }

    // ===== Content =====

    void Refresh()
    {
        if (root == null || FaunaNotebook.Instance == null) return;
        List<FaunaNotebookEntry> entries = FaunaNotebook.Instance.OrderedEntries();
        indexText.text = FaunaNotebookStyle.LegibleDigits(BuildIndex(entries));

        bool empty = entries.Count == 0;
        emptyText.gameObject.SetActive(empty);
        sketchImage.gameObject.SetActive(!empty);
        previousButton.gameObject.SetActive(!empty);
        nextButton.gameObject.SetActive(!empty);
        if (empty)
        {
            titleText.text = "Carnet de faune";
            notesText.text = "";
            sketchCaption.text = "";
            pageNumber.text = "";
            return;
        }

        pageIndex = Mathf.Clamp(pageIndex, 0, entries.Count - 1);
        FaunaNotebookEntry entry = entries[pageIndex];
        FaunaSpeciesRegistry.TryParse(entry.species, out CreatureSpeciesId species);

        Texture2D sketch = FaunaNotebook.Instance.GetSketch(species);
        sketchImage.texture = sketch;
        sketchImage.color = sketch != null ? Color.white : Color.clear;
        if (sketch != null) sketchFitter.aspectRatio = (float)sketch.width / sketch.height;
        sketchCaption.text = string.IsNullOrEmpty(entry.sketchPng)
            ? "Esquisse de référence"
            : FaunaNotebookStyle.LegibleDigits($"Esquisse du {FormatGameTime(entry.sketchMinutes)}");

        titleText.text = FaunaSpeciesRegistry.DisplayName(species);
        notesText.text = FaunaNotebookStyle.LegibleDigits(BuildNotes(entry));
        pageNumber.text = FaunaNotebookStyle.LegibleDigits($"{pageIndex + 1} / {entries.Count}");
        previousButton.interactable = pageIndex > 0;
        nextButton.interactable = pageIndex < entries.Count - 1;
    }

    static string BuildNotes(FaunaNotebookEntry e)
    {
        var sb = new StringBuilder();
        sb.Append("<b>Taille :</b> ").AppendLine(FormatSize(e));

        sb.Append("<b>Comportements :</b> ");
        var labels = new List<string>();
        foreach (string key in FaunaBehaviourReader.Ordered)
            if (e.behaviours.Contains(key)) labels.Add(FaunaBehaviourReader.Label(key));
        foreach (string key in e.behaviours)
            if (System.Array.IndexOf(FaunaBehaviourReader.Ordered, key) < 0) labels.Add(FaunaBehaviourReader.Label(key));
        sb.AppendLine(labels.Count > 0 ? string.Join(", ", labels) : "aucun noté");

        sb.Append("<b>Lieux :</b> ");
        var places = new List<string>();
        for (int i = 0; i < e.places.Count && i < MaxPlacesShown; i++) places.Add(FaunaNotebook.DescribePlace(e.places[i]));
        sb.Append(string.Join(", ", places));
        if (e.places.Count > MaxPlacesShown) sb.Append($" (+{e.places.Count - MaxPlacesShown})");
        sb.AppendLine();

        sb.Append("<b>Première observation :</b> ").AppendLine(FormatGameTime(e.firstSeenMinutes));
        if (e.sightings > 1) sb.Append("<b>Dernière observation :</b> ").AppendLine(FormatGameTime(e.lastSeenMinutes));
        sb.Append("<b>Observations :</b> ").Append(e.sightings).AppendLine();

        if (e.noticedCount * 2 > e.sightings) sb.AppendLine().Append("<i>Farouche : m'a souvent repéré.</i>");
        else if (e.noticedCount == 0) sb.AppendLine().Append("<i>Observé sans être vu.</i>");
        return sb.ToString();
    }

    static string FormatSize(FaunaNotebookEntry e)
    {
        if (e.heightM <= 0f) return "non estimée";
        if (e.measured)
            return $"{e.heightM.ToString("0.00", French)} m de haut, {e.lengthM.ToString("0.00", French)} m de long (estimé avec le guide du naturaliste)";
        return $"environ {RoundByEye(e.heightM)} m de haut, {RoundByEye(e.lengthM)} m de long";
    }

    /// <summary>Estimate by eye: finer for small animals.</summary>
    static string RoundByEye(float meters)
    {
        float step = meters < 2f ? 0.1f : meters < 10f ? 0.5f : 1f;
        float v = Mathf.Max(step, Mathf.Round(meters / step) * step);
        return v.ToString(step < 1f ? "0.#" : "0", French);
    }

    static string FormatGameTime(float totalMinutes)
    {
        int day = 1 + Mathf.FloorToInt(totalMinutes / (24f * 60f));
        int hour = Mathf.FloorToInt(totalMinutes % (24f * 60f) / 60f);
        int minute = Mathf.FloorToInt(totalMinutes % 60f);
        return $"jour {day}, {hour}h{minute:00}";
    }

    static string BuildIndex(List<FaunaNotebookEntry> entries)
    {
        var known = new HashSet<string>();
        foreach (FaunaNotebookEntry e in entries) known.Add(e.species);
        var names = new List<string>();
        foreach (CreatureSpeciesId s in FaunaSpeciesRegistry.All)
            names.Add(known.Contains(FaunaSpeciesRegistry.Id(s)) ? FaunaSpeciesRegistry.DisplayName(s) : "?");
        return $"Espèces observées : {entries.Count} / {FaunaSpeciesRegistry.All.Count}\n<size=80%>{string.Join(",  ", names)}</size>";
    }

    // ===== Layout =====

    void BuildUI()
    {
        root = new GameObject("FaunaNotebookPanel");
        DontDestroyOnLoad(root);
        var canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SortingOrder;
        UITheme theme = UITheme.Current;
        theme.StyleScaler(root.AddComponent<CanvasScaler>());
        root.AddComponent<GraphicRaycaster>();
        root.AddComponent<DedicatedCanvas>();

        // Light veil: the book is laid over the world, the scenery stays visible around it.
        var backdrop = NewImage("Backdrop", root.transform, theme.veilColor);
        Stretch(backdrop.rectTransform);

        // The book keeps its design size and is scaled to ~3/4 of the screen height
        // (narrower screens: 92 % of the width), centred.
        var book = new GameObject("Book", typeof(RectTransform));
        book.transform.SetParent(root.transform, false);
        var bookRT = (RectTransform)book.transform;
        Place(bookRT, Vector2.zero, BookSize);
        UIScreenFit.Apply(bookRT, BookSize, BookHeightFraction, BookWidthFraction, capAtReferenceScale: false);

        // Soft drop shadow under the cover: the book is "posed" on the screen.
        var shadow = NewImage("Shadow", book.transform, new Color(0f, 0f, 0f, 0.45f));
        Place(shadow.rectTransform, new Vector2(10f, -14f), BookSize + new Vector2(16f, 16f));
        var shadowOuter = NewImage("ShadowOuter", book.transform, new Color(0f, 0f, 0f, 0.18f));
        Place(shadowOuter.rectTransform, new Vector2(14f, -20f), BookSize + new Vector2(44f, 44f));
        shadowOuter.transform.SetAsFirstSibling();

        var cover = NewImage("Cover", book.transform, FaunaNotebookStyle.Leather);
        Place(cover.rectTransform, Vector2.zero, BookSize);

        RawImage left = NewRaw("LeftPage", cover.transform, FaunaNotebookStyle.PlainPaper);
        Place(left.rectTransform, new Vector2(-388f, 0f), new Vector2(770f, 900f));
        RawImage right = NewRaw("RightPage", cover.transform, FaunaNotebookStyle.GridPaper);
        Place(right.rectTransform, new Vector2(388f, 0f), new Vector2(770f, 900f));

        var gutter = NewImage("Gutter", cover.transform, new Color(0.1f, 0.06f, 0.03f, 0.35f));
        Place(gutter.rectTransform, Vector2.zero, new Vector2(14f, 900f));

        // ---- Left page: header, sketch, caption, page turn
        var header = NewText("Header", left.transform, 44f, FaunaNotebookStyle.InkLight, true);
        header.text = "Carnet de faune";
        header.alignment = TextAlignmentOptions.TopLeft;
        Place(header.rectTransform, new Vector2(0f, 395f), new Vector2(680f, 70f));

        sketchImage = NewRaw("Sketch", left.transform, null);
        Place(sketchImage.rectTransform, new Vector2(0f, 70f), new Vector2(690f, 518f));
        sketchFitter = sketchImage.gameObject.AddComponent<AspectRatioFitter>();
        sketchFitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
        sketchFitter.aspectRatio = 4f / 3f;
        // The fitter needs a parent rect: wrap the sketch in a frame.
        var frame = new GameObject("SketchFrame", typeof(RectTransform));
        frame.transform.SetParent(left.transform, false);
        Place((RectTransform)frame.transform, new Vector2(0f, 70f), new Vector2(690f, 518f));
        sketchImage.transform.SetParent(frame.transform, false);

        sketchCaption = NewText("Caption", left.transform, 32f, FaunaNotebookStyle.InkLight);
        sketchCaption.alignment = TextAlignmentOptions.Center;
        Place(sketchCaption.rectTransform, new Vector2(0f, -225f), new Vector2(680f, 40f));

        emptyText = NewText("Empty", left.transform, 36f, FaunaNotebookStyle.Ink);
        emptyText.alignment = TextAlignmentOptions.Center;
        emptyText.text = "Aucune créature observée pour l'instant.\n\nApprochez-vous discrètement d'un animal, " +
                         "gardez-le dans votre champ de vision quelques secondes : son esquisse s'ajoutera ici.";
        Place(emptyText.rectTransform, new Vector2(0f, 40f), new Vector2(620f, 500f));

        previousButton = NewButton("Previous", left.transform, "<", new Vector2(-150f, -380f), () => Turn(-1));
        nextButton = NewButton("Next", left.transform, ">", new Vector2(150f, -380f), () => Turn(1));
        pageNumber = NewText("PageNumber", left.transform, 34f, FaunaNotebookStyle.Ink);
        pageNumber.alignment = TextAlignmentOptions.Center;
        Place(pageNumber.rectTransform, new Vector2(0f, -380f), new Vector2(200f, 50f));

        // ---- Right page: species, notes, index, hint
        titleText = NewText("Title", right.transform, 84f, FaunaNotebookStyle.Ink, true);
        titleText.alignment = TextAlignmentOptions.Left;
        titleText.textWrappingMode = TextWrappingModes.NoWrap;
        titleText.enableAutoSizing = true;
        titleText.fontSizeMin = 40f;
        titleText.fontSizeMax = 80f;
        Place(titleText.rectTransform, new Vector2(0f, 345f), new Vector2(660f, 120f));
        var underline = NewImage("Underline", right.transform, FaunaNotebookStyle.InkRed);
        Place(underline.rectTransform, new Vector2(-150f, 282f), new Vector2(340f, 3f));
        underline.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 0.6f);

        notesText = NewText("Notes", right.transform, 37f, FaunaNotebookStyle.Ink);
        notesText.alignment = TextAlignmentOptions.TopLeft;
        notesText.lineSpacing = -12f;
        notesText.paragraphSpacing = 4f;
        // Long entries (several places, last sighting, remark) shrink instead of running into the index.
        notesText.enableAutoSizing = true;
        notesText.fontSizeMin = 24f;
        notesText.fontSizeMax = 37f;
        Place(notesText.rectTransform, new Vector2(0f, 20f), new Vector2(660f, 480f));

        indexText = NewText("Index", right.transform, 30f, FaunaNotebookStyle.InkLight);
        indexText.alignment = TextAlignmentOptions.BottomLeft;
        Place(indexText.rectTransform, new Vector2(0f, -330f), new Vector2(660f, 80f));

        var hint = NewText("Hint", right.transform, 26f, FaunaNotebookStyle.InkLight);
        hint.alignment = TextAlignmentOptions.BottomRight;
        hint.text = "Flèches : feuilleter     K ou Échap : fermer";
        Place(hint.rectTransform, new Vector2(0f, -405f), new Vector2(660f, 36f));
    }

    static Image NewImage(string name, Transform parent, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var image = go.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = name == "Backdrop" || name == "Cover";
        return image;
    }

    static RawImage NewRaw(string name, Transform parent, Texture texture)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(RawImage));
        go.transform.SetParent(parent, false);
        var raw = go.GetComponent<RawImage>();
        raw.texture = texture;
        raw.raycastTarget = false;
        return raw;
    }

    static TextMeshProUGUI NewText(string name, Transform parent, float size, Color color, bool title = false)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var text = go.AddComponent<TextMeshProUGUI>();
        FaunaNotebookStyle.ApplyHand(text, size, color, title);
        text.raycastTarget = false;
        return text;
    }

    static Button NewButton(string name, Transform parent, string glyph, Vector2 position, UnityEngine.Events.UnityAction onClick)
    {
        var image = NewImage(name, parent, new Color(0.24f, 0.16f, 0.10f, 0.12f));
        image.raycastTarget = true;
        Place(image.rectTransform, position, new Vector2(70f, 56f));
        var button = image.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(onClick);
        var label = NewText("Label", image.transform, 44f, FaunaNotebookStyle.Ink);
        label.text = glyph;
        label.alignment = TextAlignmentOptions.Center;
        Stretch(label.rectTransform);
        return button;
    }

    static void Place(RectTransform rt, Vector2 position, Vector2 size)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = position;
        rt.sizeDelta = size;
    }

    static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
    }
}
