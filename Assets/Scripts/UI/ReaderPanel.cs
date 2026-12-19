using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Reading page for any readable item (note, letter, notebook, scroll...). Self-built singleton,
/// opened with <see cref="Show(string, string, string)"/>.
///
/// The look follows the item (<see cref="StyleFor"/>, words of its id or title):
///   Letter   : a sheet with a fold line (lettre, missive, message, rapport...)
///   Notebook : a page torn from a notebook, ruled, red margin (carnet, journal, registre, livre...)
///   Scrap    : a loose scrap, torn on every side (note, page, parchemin, carte, schéma...)
///   Stone    : a dark slab for engravings (inscription, tablette, stèle...)
/// Paper is drawn procedurally (no texture asset); the text uses the handwriting fonts of the
/// fauna notebook (<see cref="FaunaNotebookStyle"/>) in brown ink.
///
/// The page is modal: a dark veil hides the panel behind (inventory), a click on the veil or
/// Échap closes the page only (UnifiedUIManager leaves that Échap alone, see <see cref="OwnsEscape"/>).
/// </summary>
public class ReaderPanel : MonoBehaviour
{
    public enum PaperStyle { Letter, Notebook, Scrap, Stone }

    public static ReaderPanel Instance { get; private set; }

    // Layout in reference pixels (1920x1080, scaled with the screen like every themed panel).
    const float VeilAlpha = 0.86f;
    const int SortingOrder = 250;

    GameObject root;
    RectTransform paper;
    Image paperImage;
    Image shadow;
    TextMeshProUGUI titleText;
    TextMeshProUGUI bodyText;
    TextMeshProUGUI hintText;
    int closedFrame = -1;

    public bool IsOpen => root != null && root.activeSelf;

    /// <summary>
    /// True while the page is open, and during the frame it closed on Échap: the UI manager
    /// must not take that same key press to close the panel behind.
    /// </summary>
    public static bool OwnsEscape => Instance != null && (Instance.IsOpen || Instance.closedFrame == Time.frameCount);

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        BuildUI();
        SetVisible(false);
    }

    void Update()
    {
        if (DevConsole.Instance != null && DevConsole.Instance.IsOpen) return;
        if (IsOpen && GameInput.MenuBackDown()) Close();
    }

    /// <summary>Old entry point: style chosen from the title alone.</summary>
    public static void Show(string title, string body) => Show(title, body, null);

    /// <summary>Opens the page; <paramref name="itemId"/> (and the title) pick the paper style.</summary>
    public static void Show(string title, string body, string itemId)
    {
        if (Instance == null) new GameObject("ReaderPanel").AddComponent<ReaderPanel>();
        Instance.Open(title, body, StyleFor(itemId, title));
    }

    public void Open(string title, string body) => Open(title, body, StyleFor(null, title));

    public void Open(string title, string body, PaperStyle style)
    {
        ApplyStyle(style);
        titleText.text = title ?? "";
        bool hand = style != PaperStyle.Stone && FaunaNotebookStyle.BodyFont != null;
        bodyText.text = hand ? FaunaNotebookStyle.LegibleDigits(body ?? "") : (body ?? "");
        SetVisible(true);
    }

    public void Close()
    {
        if (!IsOpen) return;
        closedFrame = Time.frameCount;
        SetVisible(false);
    }

    void SetVisible(bool v)
    {
        root.SetActive(v);
        if (v)
        {
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
        }
    }

    // ───────────────────────── Style choice ─────────────────────────

    static readonly string[] StoneWords = { "inscription", "inscriptum", "tablette", "stele", "gravure", "archeologique", "pierre" };
    static readonly string[] NotebookWords = { "carnet", "journal", "registre", "livre", "manuel", "cahier", "almanach" };
    static readonly string[] LetterWords = { "lettre", "missive", "message", "courrier", "billet", "ordre", "rapport", "avertissement",
                                             "recu", "bordereau", "liste", "requete", "testament", "lettr" };
    static readonly string[] ScrapWords = { "note", "page", "feuille", "fragment", "parchemin", "manuscrit", "schema", "plan", "carte",
                                            "mappe", "mapa", "recette", "priere", "chant", "croquis", "dessin" };

    /// <summary>Paper style from the words of the id, then of the title; a plain sheet when nothing matches.</summary>
    public static PaperStyle StyleFor(string itemId, string title)
    {
        var words = new HashSet<string>(Words(itemId));
        words.UnionWith(Words(title));
        if (Any(words, NotebookWords)) return PaperStyle.Notebook;
        if (Any(words, LetterWords)) return PaperStyle.Letter;
        if (Any(words, ScrapWords)) return PaperStyle.Scrap;
        if (Any(words, StoneWords)) return PaperStyle.Stone;
        return PaperStyle.Letter;
    }

    static bool Any(HashSet<string> words, string[] keys)
    {
        foreach (string k in keys) if (words.Contains(k)) return true;
        return false;
    }

    /// <summary>Lower case, no accents, split on anything but letters and digits, final « s » dropped.</summary>
    static IEnumerable<string> Words(string s)
    {
        if (string.IsNullOrEmpty(s)) yield break;
        string d = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (char ch in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : ' ');
        }
        foreach (string w in sb.ToString().Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries))
            yield return w.Length > 3 && w.EndsWith("s") ? w.Substring(0, w.Length - 1) : w;
    }

    // ───────────────────────── Look ─────────────────────────

    struct Look
    {
        public Vector2 size;
        public float tilt;
        public Vector4 margins;   // left, top, right, bottom of the text block
        public float titleSize, bodySize;
    }

    static Look LookOf(PaperStyle style)
    {
        switch (style)
        {
            case PaperStyle.Notebook:
                return new Look { size = new Vector2(700, 820), tilt = 0.8f, margins = new Vector4(120, 70, 60, 70), titleSize = 46, bodySize = 31 };
            case PaperStyle.Scrap:
                return new Look { size = new Vector2(660, 700), tilt = -1.6f, margins = new Vector4(70, 70, 70, 70), titleSize = 44, bodySize = 31 };
            case PaperStyle.Stone:
                return new Look { size = new Vector2(700, 600), tilt = 0f, margins = new Vector4(60, 50, 60, 60), titleSize = 38, bodySize = 30 };
            default:
                return new Look { size = new Vector2(680, 820), tilt = -0.6f, margins = new Vector4(80, 70, 80, 70), titleSize = 46, bodySize = 31 };
        }
    }

    void ApplyStyle(PaperStyle style)
    {
        Look look = LookOf(style);
        paper.sizeDelta = look.size;
        paper.localRotation = Quaternion.Euler(0f, 0f, look.tilt);
        shadow.rectTransform.sizeDelta = look.size;
        shadow.rectTransform.localRotation = paper.localRotation;

        // Title: a band at the top (anchors stretch across the top edge).
        var tr = titleText.rectTransform;
        tr.offsetMin = new Vector2(look.margins.x, -(look.margins.y + look.titleSize * 1.5f));
        tr.offsetMax = new Vector2(-look.margins.z, -look.margins.y);
        var br = bodyText.rectTransform;
        br.offsetMin = new Vector2(look.margins.x, look.margins.w);
        br.offsetMax = new Vector2(-look.margins.z, -(look.margins.y + look.titleSize * 1.6f));

        if (style == PaperStyle.Stone)
        {
            paperImage.sprite = null;
            paperImage.color = new Color(0.20f, 0.19f, 0.17f, 1f);
            UITheme theme = UITheme.Current;
            theme.StyleText(titleText, UITextRole.Title);
            theme.StyleText(bodyText, UITextRole.Body);
            titleText.fontSize = look.titleSize;
            bodyText.fontSize = look.bodySize;
            titleText.color = new Color(0.86f, 0.82f, 0.72f);
            bodyText.color = new Color(0.86f, 0.83f, 0.76f);
            hintText.color = new Color(0.75f, 0.72f, 0.65f, 0.8f);
        }
        else
        {
            paperImage.sprite = PaperSprite(style);
            paperImage.color = Color.white;
            FaunaNotebookStyle.ApplyHand(titleText, look.titleSize, FaunaNotebookStyle.Ink, title: true);
            FaunaNotebookStyle.ApplyHand(bodyText, look.bodySize, FaunaNotebookStyle.Ink);
            titleText.fontStyle = FontStyles.Normal;
            bodyText.fontStyle = FontStyles.Normal;
            hintText.color = new Color(0.85f, 0.80f, 0.70f, 0.85f);
        }
        titleText.alignment = TextAlignmentOptions.Center;
        bodyText.alignment = TextAlignmentOptions.TopLeft;
        bodyText.textWrappingMode = TextWrappingModes.Normal;
        // Long texts shrink to fit the page rather than run off it.
        bodyText.enableAutoSizing = true;
        bodyText.fontSizeMax = look.bodySize;
        bodyText.fontSizeMin = Mathf.Round(look.bodySize * 0.6f);
        bodyText.overflowMode = TextOverflowModes.Ellipsis;
        bodyText.lineSpacing = style == PaperStyle.Stone ? 0f : 6f;
    }

    // ───────────────────────── Procedural paper ─────────────────────────

    static readonly Dictionary<PaperStyle, Sprite> sprites = new Dictionary<PaperStyle, Sprite>();

    static Sprite PaperSprite(PaperStyle style)
    {
        if (sprites.TryGetValue(style, out Sprite s) && s != null) return s;
        Look look = LookOf(style);
        Texture2D tex = MakePaper(style, Mathf.RoundToInt(look.size.x * 0.75f), Mathf.RoundToInt(look.size.y * 0.75f));
        s = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
        s.name = tex.name;
        sprites[style] = s;
        return s;
    }

    /// <summary>
    /// Cream paper with fibres, stains and yellowed edges (same recipe as the fauna notebook),
    /// plus per style: fold line (letter), ruling and red margin with a torn top (notebook),
    /// torn edges all round (scrap). Torn edges are cut in the alpha.
    /// </summary>
    static Texture2D MakePaper(PaperStyle style, int w, int h)
    {
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, false)
        {
            name = "ReaderPaper_" + style,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        int seed = 31 + (int)style * 17;
        float ox = seed * 13.7f, oy = seed * 7.3f;
        Color baseColor = style == PaperStyle.Scrap ? new Color(0.90f, 0.83f, 0.68f) : new Color(0.93f, 0.88f, 0.77f);
        float tear = style == PaperStyle.Scrap ? 14f : style == PaperStyle.Notebook ? 10f : 2.5f;
        bool tornAll = style == PaperStyle.Scrap;
        float lineStep = h / 22f;
        var px = new Color32[w * h];

        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                // Edge cut: distance inside the sheet minus a noisy ragged depth.
                float dl = x - Ragged(ox, y, tear * (tornAll ? 1f : 0.25f));
                float dr = (w - 1 - x) - Ragged(ox + 50f, y, tear * (tornAll ? 1f : 0.25f));
                float db = y - Ragged(oy + 90f, x, tear * (tornAll ? 1f : 0.25f));
                float dt = (h - 1 - y) - Ragged(oy + 130f, x, tear);   // the top is the torn side of a notebook page
                float inside = Mathf.Min(Mathf.Min(dl, dr), Mathf.Min(db, dt));
                if (inside <= 0f) { px[y * w + x] = new Color32(0, 0, 0, 0); continue; }

                float fine = Mathf.PerlinNoise(ox + x * 0.35f, oy + y * 0.35f) - 0.5f;
                float fibre = Mathf.PerlinNoise(ox + x * 0.02f, oy + y * 0.6f) - 0.5f;
                float stain = Mathf.PerlinNoise(ox + x * 0.006f, oy + y * 0.006f);
                float shade = 1f + fine * 0.05f + fibre * 0.04f - Mathf.Max(0f, stain - 0.62f) * 0.35f;
                // Yellowed, darker rim (follows the torn outline).
                float edge = Mathf.Clamp01(inside / 38f);
                shade *= Mathf.Lerp(0.78f, 1f, edge);
                Color c = baseColor * shade;
                c.b *= Mathf.Lerp(0.88f, 1f, edge);

                if (style == PaperStyle.Notebook)
                {
                    float ly = (h - 1 - y - lineStep * 2.2f) % lineStep;
                    if (y < h - lineStep * 2.2f && ly >= 0f && ly < 1.2f) c = Color.Lerp(c, new Color(0.45f, 0.55f, 0.66f), 0.28f);
                    if (Mathf.Abs(x - w * 0.14f) < 1.0f) c = Color.Lerp(c, new Color(0.70f, 0.25f, 0.22f), 0.45f);
                }
                else if (style == PaperStyle.Letter)
                {
                    // Two folds: a faint crease, lighter on one side.
                    for (int k = 1; k <= 2; k++)
                    {
                        float d = y - h * k / 3f;
                        if (Mathf.Abs(d) < 2.5f) c *= d < 0f ? 0.90f : 1.03f;
                    }
                }
                // Soft anti-aliased alpha at the cut.
                c.a = Mathf.Clamp01(inside / 1.5f);
                px[y * w + x] = c;
            }
        }
        tex.SetPixels32(px);
        tex.Apply(false, true);
        return tex;
    }

    /// <summary>Ragged depth along an edge: two octaves of noise, 0..amplitude.</summary>
    static float Ragged(float seed, int t, float amplitude)
    {
        if (amplitude <= 0f) return 0f;
        float n = Mathf.PerlinNoise(seed, t * 0.045f) * 0.7f + Mathf.PerlinNoise(seed + 9f, t * 0.21f) * 0.3f;
        return n * amplitude;
    }

    // ───────────────────────── Construction ─────────────────────────

    void BuildUI()
    {
        UITheme theme = UITheme.Current;
        var cgo = new GameObject("ReaderCanvas");
        cgo.transform.SetParent(transform, false);
        var canvas = cgo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SortingOrder;
        theme.StyleScaler(cgo.AddComponent<CanvasScaler>());
        cgo.AddComponent<GraphicRaycaster>();

        // Full-screen veil: hides the panel behind (inventory) and catches every click;
        // a click on it closes the page.
        root = new GameObject("ReaderRoot");
        root.transform.SetParent(cgo.transform, false);
        var rt = root.AddComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        var veil = root.AddComponent<Image>();
        veil.color = new Color(0.02f, 0.02f, 0.03f, VeilAlpha);
        var veilButton = root.AddComponent<Button>();
        veilButton.transition = Selectable.Transition.None;
        veilButton.onClick.AddListener(Close);

        shadow = NewImage(root.transform, "Shadow", new Color(0f, 0f, 0f, 0.45f));
        shadow.rectTransform.anchoredPosition = new Vector2(10f, -14f);
        shadow.raycastTarget = false;

        paperImage = NewImage(root.transform, "Paper", Color.white);
        paper = paperImage.rectTransform;
        paperImage.raycastTarget = true;   // a click on the page does not close it

        titleText = NewText(paper, "Title");
        var tr = titleText.rectTransform;
        tr.anchorMin = new Vector2(0f, 1f);
        tr.anchorMax = new Vector2(1f, 1f);
        tr.pivot = new Vector2(0.5f, 1f);

        bodyText = NewText(paper, "Body");
        var br = bodyText.rectTransform;
        br.anchorMin = Vector2.zero;
        br.anchorMax = Vector2.one;

        hintText = theme.CreateText(root.transform, "Hint", UITextRole.Label);
        InputHintText.Bind(hintText, "Échap ou clic : refermer", "B : refermer");
        hintText.alignment = TextAlignmentOptions.Center;
        var hr = hintText.rectTransform;
        hr.anchorMin = new Vector2(0.5f, 0f);
        hr.anchorMax = new Vector2(0.5f, 0f);
        hr.pivot = new Vector2(0.5f, 0f);
        hr.anchoredPosition = new Vector2(0f, 40f);
        hr.sizeDelta = new Vector2(600f, 30f);

        ApplyStyle(PaperStyle.Letter);
    }

    static Image NewImage(Transform parent, string name, Color color)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var r = go.AddComponent<RectTransform>();
        r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
        r.pivot = new Vector2(0.5f, 0.5f);
        var img = go.AddComponent<Image>();
        img.color = color;
        return img;
    }

    static TextMeshProUGUI NewText(Transform parent, string name)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<RectTransform>();
        var t = go.AddComponent<TextMeshProUGUI>();
        t.raycastTarget = false;
        t.richText = true;
        return t;
    }
}
