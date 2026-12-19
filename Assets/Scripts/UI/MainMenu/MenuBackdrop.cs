using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Title artwork shared by the main menu and the loading screen (Resources/UI/Backgrounds/title_bg.png, 1939×811:
/// jungle, the colonist seen from behind at x ≈ 975, a T-rex on a rock at x ≈ 1380).
/// Shown full screen in « cover » mode (<see cref="CoverImage"/>): fills any aspect ratio, cropped on the sides,
/// never stretched, centred on <see cref="FocusX"/> so the colonist and the T-rex stay in view in 16:9 and 16:10.
/// When the image is missing, nothing changes (the scene's own background, or the loading screen's plain colour).
/// Also the official logo (Resources/UI/Logo/claudius_logo.png, 2172×724, transparent): top left of the
/// main menu (in place of the scene's logo image), smaller at the top of the loading screen. Missing: unchanged.
/// Main menu (lot menu_principal, BUG-20261219-132619): one column on the left (<see cref="MainMenuColumn"/>), so the
/// artwork's colonist and T-rex are framed in the free area on the right, and a dark veil fades from the left edge
/// (opaque behind the buttons) toward the centre.
/// </summary>
public static class MenuBackdrop
{
    public const string ResourcePath = "UI/Backgrounds/title_bg";
    public const string LogoPath = "UI/Logo/claudius_logo";
    /// <summary>Horizontal point of the artwork kept at the centre of the screen, in pixels of the source image.</summary>
    const float FocusPixelX = 1150f;
    const float SourceWidth = 1939f;
    public static float FocusX => FocusPixelX / SourceWidth;
    /// <summary>Main menu: centre of the colonist (x ≈ 975) + T-rex (to x ≈ 1510) group, in pixels of the source image.</summary>
    const float MenuGroupPixelX = 1243f;
    /// <summary>Main menu veil: reference units from the left edge; opaque up to <see cref="VeilSolid"/> of it.</summary>
    const float VeilWidth = 900f;
    const float VeilSolid = 0.55f;
    const float VeilAlpha = 0.78f;

    static Sprite cached, cachedLogo;
    static Texture2D sideTexture;
    static Texture2D fadeTexture;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { cached = null; cachedLogo = null; sideTexture = null; fadeTexture = null; }

    /// <summary>The artwork as a sprite (imported as Sprite, or as a plain texture), or null when missing.</summary>
    public static Sprite Load() => cached != null ? cached : (cached = LoadSprite(ResourcePath));

    /// <summary>The official logo as a sprite, or null when missing.</summary>
    public static Sprite LoadLogo() => cachedLogo != null ? cachedLogo : (cachedLogo = LoadSprite(LogoPath));

    static Sprite LoadSprite(string path)
    {
        Sprite sprite = Resources.Load<Sprite>(path);
        if (sprite == null)
        {
            var tex = Resources.Load<Texture2D>(path);
            if (tex != null)
                sprite = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
        }
        if (sprite == null) Debug.LogWarning("[MenuBackdrop] Resources/" + path + " missing: former look kept.");
        return sprite;
    }

    /// <summary>
    /// Main menu: the official logo at the top left of the menu panel, <paramref name="size"/> (reference units) at
    /// <paramref name="margin"/> from the left edge and <paramref name="top"/> from the top. Reuses the panel's own « Logo »
    /// image when there is one (laid in the scene by hand), else the scene's « LogoContainer/Logo », else a new one; the
    /// old « LogoContainer » is hidden. Missing logo file: the scene's image keeps its own sprite, only moved.
    /// Safe to call more than once.
    /// </summary>
    public static Image ApplyLogoToMainMenu(GameObject mainMenuPanel, Vector2 size, float margin, float top)
    {
        if (mainMenuPanel == null) return null;
        Transform panel = mainMenuPanel.transform;
        Transform container = panel.Find("LogoContainer");
        Transform t = panel.Find("Logo");
        if (t == null && container != null) t = container.Find("Logo");
        Image image = t != null ? t.GetComponent<Image>() : null;
        Sprite logo = LoadLogo();
        if (image == null)
        {
            if (logo == null) return null;
            var go = new GameObject("Logo", typeof(RectTransform), typeof(Image));
            image = go.GetComponent<Image>();
        }
        if (container != null) container.gameObject.SetActive(false);   // its text title and its small box

        var rt = (RectTransform)image.transform;
        rt.SetParent(panel, false);
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = new Vector2(margin, -top);
        rt.sizeDelta = size;
        rt.localScale = Vector3.one;
        rt.localRotation = Quaternion.identity;
        image.gameObject.SetActive(true);
        if (logo != null) SetLogo(image, logo);
        else { image.preserveAspect = true; image.raycastTarget = false; }
        return image;
    }

    /// <summary>A logo image at the top centre of <paramref name="parent"/>; null when the logo is missing.</summary>
    public static Image AddLogo(RectTransform parent, Vector2 size, float topMargin)
    {
        Sprite logo = LoadLogo();
        if (logo == null || parent == null) return null;
        var go = new GameObject("Logo", typeof(RectTransform), typeof(Image));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        PlaceTopCentre(rt, size, topMargin);
        var image = go.GetComponent<Image>();
        SetLogo(image, logo);
        return image;
    }

    static void PlaceTopCentre(RectTransform rt, Vector2 size, float topMargin)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.anchoredPosition = new Vector2(0f, -topMargin);
        rt.sizeDelta = size;
        rt.localScale = Vector3.one;
    }

    static void SetLogo(Image image, Sprite logo)
    {
        image.sprite = logo;
        image.type = Image.Type.Simple;
        image.preserveAspect = true;
        image.color = Color.white;
        image.raycastTarget = false;
    }

    /// <summary>
    /// Puts the artwork on <paramref name="image"/> in cover mode (its parent is the area to fill).
    /// Returns false (image untouched) when the artwork is missing.
    /// </summary>
    public static bool ApplyCover(Image image)
    {
        if (image == null) return false;
        Sprite sprite = Load();
        if (sprite == null) return false;
        image.sprite = sprite;
        image.type = Image.Type.Simple;
        image.preserveAspect = false;
        image.color = Color.white;
        var cover = image.GetComponent<CoverImage>();
        if (cover == null) cover = image.gameObject.AddComponent<CoverImage>();
        cover.Configure(sprite.rect.width / Mathf.Max(1f, sprite.rect.height), FocusX);
        return true;
    }

    /// <summary>
    /// Main menu backdrop: the artwork on the scene's « Background » (sibling of the menu panel, under the root canvas)
    /// in cover mode, its colonist + T-rex group centred in the area right of the menu column
    /// (<paramref name="columnRight"/>, reference units from the left edge), a dark veil fading from the left edge, and
    /// a light one along the bottom (version and key hints). The logo is placed by <see cref="ApplyLogoToMainMenu"/>.
    /// Missing artwork: the scene's background stays as it is, the veils are still added (buttons readable).
    /// Safe to call more than once.
    /// </summary>
    public static void ApplyToMainMenu(GameObject mainMenuPanel, float columnRight)
    {
        if (mainMenuPanel == null) return;
        Transform canvas = mainMenuPanel.transform.parent;
        Image background = null;
        if (canvas != null)
        {
            Transform t = canvas.Find("Background");
            if (t != null) background = t.GetComponent<Image>();
        }
        if (ApplyCover(background))
        {
            // Focus point = the group's centre, placed in the middle of the free area: centre + columnRight / 2.
            background.GetComponent<CoverImage>().Configure(AspectOf(Load()), MenuGroupPixelX / SourceWidth, columnRight * 0.5f);
        }

        Transform panel = mainMenuPanel.transform;
        Transform old = panel.Find("ButtonsShade");   // central band of the previous layout
        if (old != null) Object.Destroy(old.gameObject);

        if (panel.Find("BottomVeil") == null)
        {
            RawImage bottom = AddBottomVeil((RectTransform)panel, 150f, 0.5f);
            bottom.transform.SetAsFirstSibling();
        }
        if (panel.Find("SideVeil") == null)
            AddSideVeil((RectTransform)panel, columnRight).transform.SetAsFirstSibling();   // behind the logo and the buttons
    }

    /// <summary>
    /// The dark veil of the menus, full height on the left of <paramref name="parent"/>: opaque behind a menu column
    /// ending at <paramref name="columnRight"/> (reference units from the left edge), then fading toward the centre.
    /// Main menu, and the pause menu over the game (lot menu_pause). Named « SideVeil ».
    /// </summary>
    public static RawImage AddSideVeil(RectTransform parent, float columnRight)
    {
        var go = new GameObject("SideVeil", typeof(RectTransform), typeof(RawImage));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = new Vector2(0f, 0f);
        rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 0.5f);
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = new Vector2(Mathf.Max(VeilWidth, columnRight + 200f), 0f);
        var raw = go.GetComponent<RawImage>();
        raw.texture = SideFade();
        raw.color = new Color(0.02f, 0.03f, 0.025f, VeilAlpha);
        raw.raycastTarget = false;
        return raw;
    }

    static float AspectOf(Sprite s) => s.rect.width / Mathf.Max(1f, s.rect.height);

    /// <summary>
    /// A dark veil fading upward from the bottom edge, for text over the artwork (loading screen).
    /// <paramref name="height"/> in reference pixels; <paramref name="alpha"/> at the bottom edge.
    /// </summary>
    public static RawImage AddBottomVeil(RectTransform parent, float height, float alpha)
    {
        var go = new GameObject("BottomVeil", typeof(RectTransform), typeof(RawImage));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = new Vector2(1f, 0f);
        rt.pivot = new Vector2(0.5f, 0f);
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = new Vector2(0f, height);
        var raw = go.GetComponent<RawImage>();
        raw.texture = VerticalFade();
        raw.color = new Color(0f, 0f, 0f, alpha);
        raw.raycastTarget = false;
        return raw;
    }

    /// <summary>64×1 alpha profile: opaque on the left up to <see cref="VeilSolid"/>, then eased (smoothstep) to 0 on the right.</summary>
    static Texture2D SideFade()
    {
        if (sideTexture != null) return sideTexture;
        const int w = 64;
        sideTexture = new Texture2D(w, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "MenuSideProfile" };
        for (int i = 0; i < w; i++)
        {
            float u = (i + 0.5f) / w;                                  // 0 left .. 1 right
            float a = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(VeilSolid, 1f, u));
            sideTexture.SetPixel(i, 0, new Color(1f, 1f, 1f, a));
        }
        sideTexture.Apply(false, true);
        return sideTexture;
    }

    /// <summary>1×64 alpha profile: 1 at the bottom, 0 at the top (eased).</summary>
    static Texture2D VerticalFade()
    {
        if (fadeTexture != null) return fadeTexture;
        const int h = 64;
        fadeTexture = new Texture2D(1, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "MenuFadeProfile" };
        for (int i = 0; i < h; i++)
        {
            float t = (i + 0.5f) / h;                                  // 0 bottom .. 1 top
            fadeTexture.SetPixel(0, i, new Color(1f, 1f, 1f, 1f - Mathf.SmoothStep(0f, 1f, t)));
        }
        fadeTexture.Apply(false, true);
        return fadeTexture;
    }
}
