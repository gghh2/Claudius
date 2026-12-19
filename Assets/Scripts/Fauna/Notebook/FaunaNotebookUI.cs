using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Fauna notebook panel (key K): an open field journal, sketch on the left
/// page, notes on the right page, one double page per observed species.
/// Bookmarks stick out of the top of the book, one per observed species,
/// with a sepia miniature of its reference sketch: click one to open its page.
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
    /// <summary>Height of the current bookmark above the cover (book units): part of the book, kept inside the frame.</summary>
    const float BookmarkRise = TabHeight - TabHidden + TabRaise;
    static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    GameObject root;
    RawImage sketchImage;
    AspectRatioFitter sketchFitter;
    TextMeshProUGUI sketchCaption;
    TextMeshProUGUI emptyText;
    TextMeshProUGUI titleText;
    TextMeshProUGUI notesText;
    TextMeshProUGUI indexText;
    TextMeshProUGUI studyStamp;
    Button previousButton;
    Button nextButton;
    RectTransform tabStrip;
    readonly List<SpeciesTab> tabs = new List<SpeciesTab>();
    readonly Dictionary<CreatureSpeciesId, TabThumbnail> thumbnails = new Dictionary<CreatureSpeciesId, TabThumbnail>();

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
        foreach (TabThumbnail t in thumbnails.Values)
            if (t.Texture != null) Destroy(t.Texture);
        thumbnails.Clear();
        if (root != null) Destroy(root);
    }

    void Update()
    {
        if (root == null) return;
        if (DevConsole.Instance != null && DevConsole.Instance.IsOpen) return;
        if (UIInputUtils.IsTypingInInputField()) return;

        if (GameInput.Down(GameAction.FaunaNotebook, ToggleKey))
        {
            if (IsOpen) Close();
            else Open();
            return;
        }

        if (!IsOpen) return;
        if (GameInput.Down(GameAction.PagePrevious, KeyCode.LeftArrow)) Turn(-1);
        else if (GameInput.Down(GameAction.PageNext, KeyCode.RightArrow)) Turn(1);
    }

    // ===== Open / close =====

    public void Open()
    {
        if (!SceneNames.IsGameActive || FaunaNotebook.Instance == null) return;
        UnifiedUIManager ui = UnifiedUIManager.Instance;
        if (ui != null && ui.IsShowingPanel) return;
        // The notebook is an object now, the « carnet du naturaliste » (merged with the guide, 2026-12-18).
        if (!FaunaNotebook.PlayerHasNotebook)
        {
            if (NotificationManager.Instance != null) NotificationManager.Instance.ShowWarning(FaunaNotebook.MissingNotebookMessage);
            return;
        }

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

    void Turn(int delta) => GoTo(pageIndex + delta);

    void GoTo(int index)
    {
        int count = FaunaNotebook.Instance != null ? FaunaNotebook.Instance.Entries.Count : 0;
        if (count == 0) return;
        pageIndex = Mathf.Clamp(index, 0, count - 1);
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
        pageIndex = Mathf.Clamp(pageIndex, 0, Mathf.Max(0, entries.Count - 1));
        RefreshTabs(entries);

        bool empty = entries.Count == 0;
        emptyText.gameObject.SetActive(empty);
        studyStamp.gameObject.SetActive(!empty);
        sketchImage.gameObject.SetActive(!empty);
        previousButton.gameObject.SetActive(!empty);
        nextButton.gameObject.SetActive(!empty);
        if (empty)
        {
            titleText.text = "Carnet du naturaliste";
            notesText.text = "";
            sketchCaption.text = "";
            FitRightPage();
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
        FaunaStudy.Progress study = FaunaStudy.Evaluate(entry);
        notesText.text = FaunaNotebookStyle.LegibleDigits(BuildNotes(entry, species, study));
        ShowStamp(study);
        FitRightPage();
        // No page number: the bookmarks say where we are (BUG-20261218-110531). Each arrow shows
        // only when there is a page on its side.
        previousButton.gameObject.SetActive(pageIndex > 0);
        nextButton.gameObject.SetActive(pageIndex < entries.Count - 1);
    }

    static string BuildNotes(FaunaNotebookEntry e, CreatureSpeciesId species, FaunaStudy.Progress study)
    {
        var sb = new StringBuilder();
        sb.Append("<b>Taille :</b> ").AppendLine(FormatSize(e));

        // « 5 / 8 »: the behaviours of the species already noted (BUG-20261218-104619).
        sb.Append("<b>Comportements</b> (").Append(study.BehavioursSeen).Append(" / ").Append(study.BehavioursExpected).Append(") <b>:</b> ");
        // « Abattu » is noted by the hunt, it is not something the animal does: own remark below.
        var labels = new List<string>();
        foreach (string key in FaunaBehaviourReader.Ordered)
            if (key != FaunaBehaviourReader.Killed && e.behaviours.Contains(key)) labels.Add(FaunaBehaviourReader.Label(key));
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

        // Remarks on one line, in italics.
        var remarks = new List<string>();
        // « Souvent » needs a few sightings: a single one (a kill counts as noticed) says nothing yet.
        if (e.sightings >= 2 && e.noticedCount * 2 > e.sightings) remarks.Add("Farouche : m'a souvent repéré.");
        else if (e.noticedCount == 0) remarks.Add("Observé sans être vu.");
        if (e.behaviours.Contains(FaunaBehaviourReader.Killed)) remarks.Add("Déjà abattu à la chasse.");
        if (remarks.Count > 0) sb.Append("<i>").Append(string.Join("  ", remarks)).AppendLine("</i>");

        sb.Append(StudyLine(study));
        return sb.ToString();
    }

    /// <summary>« Étude complète » or what is still to note (BUG-20261218-104619).</summary>
    static string StudyLine(FaunaStudy.Progress study)
    {
        if (study.Complete) return "<b>Étude complète :</b> esquisse, taille, comportements et observations relevés.";
        var missing = new List<string>();
        if (!study.HasSketch) missing.Add("une esquisse sur le vif");
        if (!study.HasSize) missing.Add("sa taille");
        int behaviours = study.BehavioursMissing;
        if (behaviours > 0) missing.Add(behaviours == 1 ? "un comportement" : $"{behaviours} comportements");
        int sightings = study.SightingsMissing;
        if (sightings > 0) missing.Add(sightings == 1 ? "une observation de plus" : $"{sightings} observations de plus");
        string list = missing.Count == 1 ? missing[0]
                    : string.Join(", ", missing.GetRange(0, missing.Count - 1)) + " et " + missing[missing.Count - 1];
        return "<b>Reste à observer :</b> " + list + ".";
    }

    static string FormatSize(FaunaNotebookEntry e)
    {
        if (e.heightM <= 0f) return "non estimée";
        if (e.measured)
            return $"{e.heightM.ToString("0.00", French)} m de haut, {e.lengthM.ToString("0.00", French)} m de long (mesurée, {GameInput.Label(GameAction.Identify, "N")})";
        // BUG-20261218-104651: say how to get the exact measure (identify the creature aimed at, N).
        return $"environ {RoundByEye(e.heightM)} m de haut, {RoundByEye(e.lengthM)} m de long, à l'œil " +
               $"<size=85%>(mesure exacte : viser la bête et l'identifier, {GameInput.Label(GameAction.Identify, "N")})</size>";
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
        return $"jour {day}, {hour} h {minute:00}";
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

    // ===== Study stamp, right page layout =====

    /// <summary>Red stamp « Étude complète », else the progress of the study in light ink.</summary>
    void ShowStamp(FaunaStudy.Progress study)
    {
        if (study.Complete)
        {
            studyStamp.text = "Étude complète";
            studyStamp.color = FaunaNotebookStyle.InkRed;
            studyStamp.fontSize = StampSize;
            studyStamp.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -6f);
        }
        else
        {
            studyStamp.text = FaunaNotebookStyle.LegibleDigits($"Étude : {study.Done} / {study.Total}");
            studyStamp.color = FaunaNotebookStyle.InkLight;
            studyStamp.fontSize = StampSize * 0.75f;
            studyStamp.rectTransform.localRotation = Quaternion.identity;
        }
    }

    /// <summary>Right page text column, in page units: under the title's underline, above the hint.</summary>
    const float NotesTop = 262f, IndexBottom = -382f, ColumnWidth = 660f, ColumnGap = 16f;
    const float NotesMaxSize = 37f, NotesMinSize = 20f, IndexMaxSize = 30f, IndexMinSize = 18f, IndexMaxHeight = 120f;
    const float StampSize = 52f;

    /// <summary>
    /// Stacks the index at the bottom of the right page and the notes above it, each shrunk until it
    /// fits (BUG-20261218-104619: the index ran over the last notes). Measured with TMP's preferred
    /// size, so nothing overlaps whatever the length (places, remarks, number of species).
    /// </summary>
    void FitRightPage()
    {
        float indexHeight = Fit(indexText, IndexMaxSize, IndexMinSize, IndexMaxHeight);
        PlaceColumn(indexText.rectTransform, IndexBottom + indexHeight, IndexBottom);

        float notesBottom = IndexBottom + indexHeight + ColumnGap;
        Fit(notesText, NotesMaxSize, NotesMinSize, NotesTop - notesBottom);
        PlaceColumn(notesText.rectTransform, NotesTop, notesBottom);
    }

    /// <summary>Largest font size (step 1) whose text height fits <paramref name="maxHeight"/>; returns that height.</summary>
    static float Fit(TextMeshProUGUI text, float maxSize, float minSize, float maxHeight)
    {
        text.enableAutoSizing = false;
        string content = text.text ?? "";
        if (content.Length == 0) { text.fontSize = maxSize; return 0f; }
        float size = maxSize, height = 0f;
        for (; size >= minSize; size -= 1f)
        {
            text.fontSize = size;
            height = text.GetPreferredValues(content, ColumnWidth, 100000f).y;   // unbounded height: the whole text
            if (height <= maxHeight) break;
        }
        if (size < minSize) text.fontSize = minSize;
        return Mathf.Min(height, maxHeight);
    }

    static void PlaceColumn(RectTransform rt, float top, float bottom)
    {
        Place(rt, new Vector2(0f, (top + bottom) * 0.5f), new Vector2(ColumnWidth, Mathf.Max(1f, top - bottom)));
    }

    // ===== Bookmarks =====

    /// <summary>Tab size in book units; the foot (<see cref="TabHidden"/>) is hidden behind the cover.</summary>
    const float TabMaxWidth = 84f, TabMinWidth = 40f, TabHeight = 100f, TabGap = 4f;
    const float TabHidden = 34f;
    /// <summary>The tab of the open page stands higher.</summary>
    const float TabRaise = 14f;
    /// <summary>Span of the top edge used by the tabs (the cover corners stay free).</summary>
    const float TabSpan = 1540f;
    const int ThumbnailWidth = 128;

    /// <summary>Aged index-tab papers (cream, ochre, sage, faded rose), by species.</summary>
    static readonly Color[] TabTints =
    {
        new Color(0.96f, 0.92f, 0.82f),
        new Color(0.93f, 0.84f, 0.64f),
        new Color(0.84f, 0.88f, 0.76f),
        new Color(0.94f, 0.82f, 0.76f),
    };
    /// <summary>Sepia ink for the miniature sketch.</summary>
    static readonly Color ThumbnailInk = new Color(0.62f, 0.48f, 0.34f, 1f);

    class SpeciesTab
    {
        public RectTransform Rect;
        public RawImage Paper;
        public RawImage Icon;
        public AspectRatioFitter Fitter;
        public TextMeshProUGUI Letter;
        public int Index;
    }

    /// <summary>Miniature of a sketch, cropped to the drawing (uv rect of the drawn part).</summary>
    class TabThumbnail
    {
        public Texture Source;
        public Texture2D Texture;
        public Rect Uv;
    }

    void RefreshTabs(List<FaunaNotebookEntry> entries)
    {
        int count = entries.Count;
        while (tabs.Count < count) tabs.Add(NewTab(tabs.Count));

        float width = count > 0 ? Mathf.Clamp((TabSpan - (count - 1) * TabGap) / count, TabMinWidth, TabMaxWidth) : TabMaxWidth;
        float left = -TabSpan * 0.5f + width * 0.5f;
        float baseY = BookSize.y * 0.5f - TabHidden + TabHeight * 0.5f;

        for (int i = 0; i < tabs.Count; i++)
        {
            SpeciesTab tab = tabs[i];
            bool shown = i < count;
            tab.Rect.gameObject.SetActive(shown);
            if (!shown) continue;

            FaunaSpeciesRegistry.TryParse(entries[i].species, out CreatureSpeciesId species);
            bool current = i == pageIndex;
            tab.Index = i;
            tab.Rect.gameObject.name = "Bookmark_" + entries[i].species;
            Place(tab.Rect, new Vector2(left + i * (width + TabGap), baseY + (current ? TabRaise : 0f)), new Vector2(width, TabHeight));

            int slot = IndexOf(FaunaSpeciesRegistry.All, species);
            Color paper = TabTints[(slot < 0 ? i : slot) % TabTints.Length];
            tab.Paper.color = current ? paper : paper * new Color(0.84f, 0.82f, 0.80f, 1f);

            TabThumbnail thumb = Thumbnail(species);
            bool hasIcon = thumb != null && thumb.Texture != null;
            tab.Icon.gameObject.SetActive(hasIcon);
            tab.Letter.gameObject.SetActive(!hasIcon);
            if (hasIcon)
            {
                tab.Icon.texture = thumb.Texture;
                tab.Icon.uvRect = thumb.Uv;
                float aspect = thumb.Uv.height > 0f
                    ? thumb.Uv.width * thumb.Texture.width / (thumb.Uv.height * thumb.Texture.height)
                    : 4f / 3f;
                tab.Fitter.aspectRatio = Mathf.Max(0.1f, aspect);
                Color ink = ThumbnailInk;
                ink.a = current ? 1f : 0.8f;
                tab.Icon.color = ink;
            }
            else
            {
                string name = FaunaSpeciesRegistry.DisplayName(species);
                tab.Letter.text = string.IsNullOrEmpty(name) ? "?" : name.Substring(0, 1);
                tab.Letter.color = current ? FaunaNotebookStyle.Ink : FaunaNotebookStyle.InkLight;
            }
        }
    }

    static int IndexOf(IReadOnlyList<CreatureSpeciesId> list, CreatureSpeciesId value)
    {
        for (int i = 0; i < list.Count; i++)
            if (list[i] == value) return i;
        return -1;
    }

    SpeciesTab NewTab(int index)
    {
        var tab = new SpeciesTab { Index = index };
        tab.Paper = NewRaw("Bookmark", tabStrip, FaunaNotebookStyle.PlainPaper);
        tab.Paper.raycastTarget = true;
        // A strip of the paper texture: the yellowed edge reads as the worn top of the tab.
        tab.Paper.uvRect = new Rect(0.1f + 0.07f * (index % 10), 0.62f, 0.12f, 0.38f);
        tab.Rect = tab.Paper.rectTransform;
        var shadow = tab.Paper.gameObject.AddComponent<Shadow>();
        shadow.effectColor = new Color(0f, 0f, 0f, 0.35f);
        shadow.effectDistance = new Vector2(2f, -2f);

        var button = tab.Paper.gameObject.AddComponent<Button>();
        button.targetGraphic = tab.Paper;
        ColorBlock colors = button.colors;
        colors.highlightedColor = new Color(1f, 0.97f, 0.9f, 1f);
        colors.pressedColor = new Color(0.85f, 0.8f, 0.72f, 1f);
        colors.selectedColor = Color.white;
        button.colors = colors;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(() => GoTo(tab.Index));

        // Visible part of the tab (above the cover): the miniature sits there.
        float visible = TabHeight - TabHidden;
        var frame = new GameObject("IconFrame", typeof(RectTransform));
        frame.transform.SetParent(tab.Rect, false);
        var frameRT = (RectTransform)frame.transform;
        frameRT.anchorMin = new Vector2(0f, 1f);
        frameRT.anchorMax = new Vector2(1f, 1f);
        frameRT.pivot = new Vector2(0.5f, 1f);
        frameRT.anchoredPosition = new Vector2(0f, -7f);
        frameRT.sizeDelta = new Vector2(-10f, visible - 14f);

        tab.Icon = NewRaw("Icon", frame.transform, null);
        tab.Fitter = tab.Icon.gameObject.AddComponent<AspectRatioFitter>();
        tab.Fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;

        tab.Letter = NewText("Letter", frame.transform, 44f, FaunaNotebookStyle.Ink, true);
        tab.Letter.alignment = TextAlignmentOptions.Center;
        tab.Letter.textWrappingMode = TextWrappingModes.NoWrap;
        Stretch(tab.Letter.rectTransform);
        return tab;
    }

    /// <summary>
    /// Miniature for the tab: the baked reference sketch (same drawing for every game),
    /// else the page's own sketch, else null (the tab shows the initial).
    /// </summary>
    TabThumbnail Thumbnail(CreatureSpeciesId species)
    {
        FaunaNotebook notebook = FaunaNotebook.Instance;
        if (notebook == null || species == CreatureSpeciesId.Unknown) return null;
        Texture source = notebook.GetFallbackSketch(species);
        if (source == null) source = notebook.GetSketch(species);
        if (source == null) return null;

        if (thumbnails.TryGetValue(species, out TabThumbnail cached) && cached.Source == source && cached.Texture != null)
            return cached;
        if (cached != null && cached.Texture != null) Destroy(cached.Texture);

        var thumb = new TabThumbnail { Source = source };
        thumb.Texture = Downscale(source, ThumbnailWidth, out thumb.Uv);
        thumbnails[species] = thumb;
        return thumb;
    }

    /// <summary>
    /// GPU downscale by halves (the sketches have no mipmaps: a direct shrink would
    /// shimmer), read back to find the drawn part (alpha) and crop to it.
    /// </summary>
    static Texture2D Downscale(Texture source, int targetWidth, out Rect uv)
    {
        uv = new Rect(0f, 0f, 1f, 1f);
        int w = source.width, h = source.height;
        if (w <= 0 || h <= 0) return null;
        int tw = Mathf.Min(targetWidth, w);
        int th = Mathf.Max(1, Mathf.RoundToInt(tw * (float)h / w));

        RenderTexture previous = RenderTexture.active;
        Texture current = source;
        RenderTexture temp = null;
        while (w / 2 >= tw)
        {
            w /= 2; h /= 2;
            RenderTexture next = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            next.filterMode = FilterMode.Bilinear;
            Graphics.Blit(current, next);
            if (temp != null) RenderTexture.ReleaseTemporary(temp);
            temp = next;
            current = next;
        }
        RenderTexture final = RenderTexture.GetTemporary(tw, th, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        Graphics.Blit(current, final);
        if (temp != null) RenderTexture.ReleaseTemporary(temp);

        var tex = new Texture2D(tw, th, TextureFormat.RGBA32, false, false)
        {
            name = "FaunaTab_" + source.name,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        RenderTexture.active = final;
        tex.ReadPixels(new Rect(0, 0, tw, th), 0, 0, false);
        tex.Apply(false, false);
        RenderTexture.active = previous;
        RenderTexture.ReleaseTemporary(final);

        // Crop to the drawing, with a small margin.
        Color32[] px = tex.GetPixels32();
        int minX = tw, minY = th, maxX = -1, maxY = -1;
        for (int y = 0; y < th; y++)
            for (int x = 0; x < tw; x++)
                if (px[y * tw + x].a > 24)
                {
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
        if (maxX >= minX && maxY >= minY)
        {
            const int margin = 2;
            minX = Mathf.Max(0, minX - margin); minY = Mathf.Max(0, minY - margin);
            maxX = Mathf.Min(tw - 1, maxX + margin); maxY = Mathf.Min(th - 1, maxY + margin);
            uv = new Rect((float)minX / tw, (float)minY / th, (float)(maxX - minX + 1) / tw, (float)(maxY - minY + 1) / th);
        }
        return tex;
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

        // The book lies in the frame shared by the player's panels (GamePanelFrame: same size and place as the
        // inventory, the missions, the map...). It keeps its design size and proportions and is scaled to fit
        // the frame, bookmarks included (letterbox), centred.
        var frameGo = new GameObject("Frame", typeof(RectTransform));
        frameGo.transform.SetParent(root.transform, false);
        var panelFrameRT = (RectTransform)frameGo.transform;
        GamePanelFrame.Apply(panelFrameRT);

        var book = new GameObject("Book", typeof(RectTransform));
        book.transform.SetParent(panelFrameRT, false);
        var bookRT = (RectTransform)book.transform;
        float bookScale = GamePanelFrame.FitInside(BookSize + new Vector2(0f, BookmarkRise));
        Place(bookRT, new Vector2(0f, -BookmarkRise * 0.5f * bookScale), BookSize);
        bookRT.localScale = new Vector3(bookScale, bookScale, 1f);

        // Soft drop shadow under the cover: the book is "posed" on the screen.
        var shadow = NewImage("Shadow", book.transform, new Color(0f, 0f, 0f, 0.45f));
        Place(shadow.rectTransform, new Vector2(10f, -14f), BookSize + new Vector2(16f, 16f));
        var shadowOuter = NewImage("ShadowOuter", book.transform, new Color(0f, 0f, 0f, 0.18f));
        Place(shadowOuter.rectTransform, new Vector2(14f, -20f), BookSize + new Vector2(44f, 44f));
        shadowOuter.transform.SetAsFirstSibling();

        // Bookmarks, one per observed species, sticking out of the top of the book.
        // Built before the cover: their foot is hidden behind it.
        var strip = new GameObject("Bookmarks", typeof(RectTransform));
        strip.transform.SetParent(book.transform, false);
        tabStrip = (RectTransform)strip.transform;
        Place(tabStrip, Vector2.zero, BookSize);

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
        header.text = "Carnet du naturaliste";
        header.alignment = TextAlignmentOptions.TopLeft;
        Place(header.rectTransform, new Vector2(0f, 395f), new Vector2(680f, 70f));

        // Study of the species (BUG-20261218-104619): a red stamp once complete, else « Étude : 6 / 11 ».
        studyStamp = NewText("StudyStamp", left.transform, StampSize, FaunaNotebookStyle.InkRed, true);
        // Between the caption and the page turn, where the page is free.
        studyStamp.alignment = TextAlignmentOptions.Center;
        studyStamp.textWrappingMode = TextWrappingModes.NoWrap;
        Place(studyStamp.rectTransform, new Vector2(0f, -302f), new Vector2(460f, 76f));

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
        // Long entries (several places, last sighting, remarks) shrink instead of running into the
        // index: FitRightPage, on every refresh. Truncated as a last resort, never drawn over it.
        notesText.overflowMode = TextOverflowModes.Truncate;
        Place(notesText.rectTransform, new Vector2(0f, 20f), new Vector2(ColumnWidth, 480f));

        indexText = NewText("Index", right.transform, IndexMaxSize, FaunaNotebookStyle.InkLight);
        indexText.alignment = TextAlignmentOptions.BottomLeft;
        indexText.overflowMode = TextOverflowModes.Truncate;
        Place(indexText.rectTransform, new Vector2(0f, -330f), new Vector2(ColumnWidth, 80f));

        var hint = NewText("Hint", right.transform, 26f, FaunaNotebookStyle.InkLight);
        hint.alignment = TextAlignmentOptions.BottomRight;
        InputHintText.Bind(hint, "Flèches ou onglets : feuilleter     K ou Échap : fermer",
            "LT / RT : feuilleter     croix gauche ou B : fermer");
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
        // Discreet: a pencil glyph on a clear hit area, which only shows a faint shade under the mouse.
        var image = NewImage(name, parent, new Color(0.24f, 0.16f, 0.10f, 1f));
        image.raycastTarget = true;
        Place(image.rectTransform, position, new Vector2(70f, 56f));
        var button = image.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        ColorBlock colors = button.colors;
        colors.normalColor = new Color(1f, 1f, 1f, 0f);
        colors.selectedColor = new Color(1f, 1f, 1f, 0f);
        colors.highlightedColor = new Color(1f, 1f, 1f, 0.10f);
        colors.pressedColor = new Color(1f, 1f, 1f, 0.18f);
        colors.disabledColor = new Color(1f, 1f, 1f, 0f);
        colors.colorMultiplier = 1f;
        button.colors = colors;
        button.onClick.AddListener(onClick);
        var label = NewText("Label", image.transform, 44f, FaunaNotebookStyle.InkLight);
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
