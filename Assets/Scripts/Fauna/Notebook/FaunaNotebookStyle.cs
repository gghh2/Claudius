using TMPro;
using UnityEngine;

/// <summary>
/// Shared look of the fauna notebook: handwriting TMP fonts (Adelia for
/// titles, Aquiline Two for notes; sources in Assets/Fonts/Handwriting, TMP
/// assets in Resources/Fauna/Fonts), procedural paper textures and ink
/// colours. Everything is created once and cached; a missing font falls back
/// to the TMP default font.
/// </summary>
public static class FaunaNotebookStyle
{
    public static readonly Color Ink = new Color(0.24f, 0.16f, 0.10f, 1f);
    public static readonly Color InkLight = new Color(0.24f, 0.16f, 0.10f, 0.6f);
    public static readonly Color InkRed = new Color(0.55f, 0.16f, 0.10f, 1f);
    public static readonly Color Leather = new Color(0.22f, 0.13f, 0.08f, 1f);

    const string TitleFontResource = "Fauna/Fonts/Adelia SDF";
    const string BodyFontResource = "Fauna/Fonts/AquilineTwo SDF";

    static TMP_FontAsset titleFont;
    static TMP_FontAsset bodyFont;
    static bool fontsLoaded;
    static Texture2D plainPaper;
    static Texture2D gridPaper;
    static Sprite whiteSprite;

    /// <summary>Script font for titles and species names (null: TMP default).</summary>
    public static TMP_FontAsset TitleFont { get { LoadFonts(); return titleFont; } }

    /// <summary>Handwriting font for the notes (null: TMP default).</summary>
    public static TMP_FontAsset BodyFont { get { LoadFonts(); return bodyFont; } }

    static void LoadFonts()
    {
        if (fontsLoaded) return;
        fontsLoaded = true;
        titleFont = Resources.Load<TMP_FontAsset>(TitleFontResource);
        bodyFont = Resources.Load<TMP_FontAsset>(BodyFontResource);
        if (titleFont == null || bodyFont == null)
            Debug.LogWarning("[FaunaNotebook] Police manuscrite introuvable, police par defaut utilisee.");
        // Lets rich text switch to the title font with <font="..."> (see LegibleDigits).
        if (titleFont != null) MaterialReferenceManager.AddFontAsset(titleFont);
    }

    /// <summary>
    /// A number, with what reads as one unit with it: a time « 2 h 45 », a date and
    /// time « 5, 2 h 45 », a count « 3 / 18 ». Never inside a rich-text tag.
    /// </summary>
    static readonly System.Text.RegularExpressions.Regex Numbers =
        new System.Text.RegularExpressions.Regex(@"\d+(?:[,.]\d+)?(?:, \d+ h \d+| h \d+| / \d+)?(?![^<>]*>)");

    /// <summary>
    /// Aquiline Two has old-style figures (« 14 » reads « ıq ») : numbers in
    /// body text are drawn with the title font's clearer digits instead. The
    /// separators next to them go along (« h », « / », « , ») : Aquiline's « h »
    /// swash runs far past its advance and hid under the next digit (« 2Ӏ45 »),
    /// and its « / » reads as a bar.
    /// </summary>
    public static string LegibleDigits(string text)
    {
        TMP_FontAsset digits = TitleFont;
        if (digits == null || BodyFont == null || string.IsNullOrEmpty(text)) return text;
        return Numbers.Replace(text, m => $"<font=\"{digits.name}\"><size=105%>{m.Value}</size></font>");
    }

    public static Sprite WhiteSprite
    {
        get
        {
            if (whiteSprite == null)
                whiteSprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f));
            return whiteSprite;
        }
    }

    /// <summary>Cream paper with fibres, stains and darker edges.</summary>
    public static Texture2D PlainPaper => plainPaper != null ? plainPaper : (plainPaper = MakePaper(false, 11));

    /// <summary>Same paper with a faint field-notebook grid.</summary>
    public static Texture2D GridPaper => gridPaper != null ? gridPaper : (gridPaper = MakePaper(true, 23));

    static Texture2D MakePaper(bool grid, int seed)
    {
        const int w = 512, h = 600;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, false)
        {
            name = grid ? "FaunaPaperGrid" : "FaunaPaper",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        var px = new Color32[w * h];
        var baseColor = new Color(0.93f, 0.88f, 0.77f);
        float ox = seed * 13.7f, oy = seed * 7.3f;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float fine = Mathf.PerlinNoise(ox + x * 0.35f, oy + y * 0.35f) - 0.5f;
                float fibre = Mathf.PerlinNoise(ox + x * 0.02f, oy + y * 0.6f) - 0.5f;
                float stain = Mathf.PerlinNoise(ox + x * 0.006f, oy + y * 0.006f);
                float shade = 1f + fine * 0.05f + fibre * 0.04f - Mathf.Max(0f, stain - 0.62f) * 0.35f;

                // Darker, yellowed edges.
                float ex = Mathf.Min(x, w - 1 - x) / (float)w;
                float ey = Mathf.Min(y, h - 1 - y) / (float)h;
                float edge = Mathf.Clamp01(Mathf.Min(ex, ey) * 9f);
                shade *= Mathf.Lerp(0.82f, 1f, edge);

                Color c = baseColor * shade;
                c.b *= Mathf.Lerp(0.9f, 1f, edge);

                if (grid && (x % 24 == 0 || y % 24 == 0))
                    c = Color.Lerp(c, new Color(0.45f, 0.55f, 0.62f), 0.16f);

                c.a = 1f;
                px[y * w + x] = c;
            }
        }
        tex.SetPixels32(px);
        tex.Apply(false, true);
        return tex;
    }

    public static TextMeshProUGUI ApplyHand(TextMeshProUGUI text, float size, Color color, bool title = false)
    {
        TMP_FontAsset font = title ? TitleFont : BodyFont;
        if (font != null) text.font = font;
        text.fontSize = size;
        text.color = color;
        text.textWrappingMode = TextWrappingModes.Normal;
        return text;
    }
}
