using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Themed loading screen: title artwork (<see cref="MenuBackdrop"/>, plain dark background if missing), name of the game being loaded
/// (« Emplacement 2 » / « Nouvelle partie ») with its summary, a thin progress
/// bar and a status line. Built at runtime, persistent across the scene change
/// (MainMenu → Game) so there is no flash of the half-initialised world: the
/// main menu shows it (<see cref="MainMenuManager"/>), GameLoadingManager hides
/// it once the save is applied. A failsafe hides it if nobody does.
/// </summary>
public class LoadingScreenUI : MonoBehaviour
{
    const int SortingOrder = 1000; // above every panel and toast
    const float FailsafeSeconds = 20f;
    /// <summary>
    /// While the scene it was shown on is still the active one (the next scene still loading: a network client
    /// joining a big world can take well over 20 s), the failsafe waits up to this long. F7 « écran de chargement
    /// puis le salon, puis le monde ».
    /// </summary>
    const float StillLoadingFailsafeSeconds = 180f;

    static LoadingScreenUI instance;

    CanvasGroup group;
    TextMeshProUGUI titleText;
    TextMeshProUGUI detailsText;
    TextMeshProUGUI statusText;
    RectTransform fill;

    float targetProgress;
    float shownProgress;
    float fadeDirection; // +1 fading in, -1 fading out, 0 idle
    float visibleSince = -1f;
    int shownOnScene = -1;   // handle of the active scene when shown

    public static bool IsVisible => instance != null && instance.gameObject.activeSelf && instance.fadeDirection >= 0f;

    // ---------- API ----------

    public static void Show(string title, string details)
    {
        LoadingScreenUI ui = Ensure();
        ui.titleText.text = title ?? "";
        ui.detailsText.text = details ?? "";
        ui.statusText.text = "Chargement...";
        ui.targetProgress = ui.shownProgress = 0f;
        ui.fill.anchorMax = new Vector2(0f, 1f);
        ui.gameObject.SetActive(true);
        ui.group.alpha = 1f; // appears at once: it hides the menu being torn down
        ui.fadeDirection = 0f;
        ui.visibleSince = Time.unscaledTime;
        ui.shownOnScene = SceneManager.GetActiveScene().handle;
    }

    /// <summary>Progress 0..1 (the bar eases toward it) and an optional status line.</summary>
    public static void SetProgress(float progress, string status = null)
    {
        if (instance == null || !instance.gameObject.activeSelf) return;
        instance.targetProgress = Mathf.Max(instance.targetProgress, Mathf.Clamp01(progress));
        if (status != null) instance.statusText.text = status;
    }

    /// <summary>Completes the bar and fades out.</summary>
    public static void Hide()
    {
        if (instance == null || !instance.gameObject.activeSelf) return;
        instance.targetProgress = 1f;
        instance.statusText.text = "Prêt";
        instance.fadeDirection = -1f;
    }

    // ---------- Lifecycle ----------

    static LoadingScreenUI Ensure()
    {
        if (instance != null) return instance;
        var go = new GameObject("LoadingScreenUI");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<LoadingScreenUI>();
        instance.Build();
        return instance;
    }

    void OnEnable() => SceneManager.sceneLoaded += OnSceneLoaded;
    void OnDisable() => SceneManager.sceneLoaded -= OnSceneLoaded;

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (fadeDirection < 0f) return;
        if (visibleSince >= 0f) visibleSince = Time.unscaledTime;   // the failsafe counts from the arrival in the new scene
        SetProgress(0.92f, "Préparation de la planète...");
    }

    void Update()
    {
        float dt = Time.unscaledDeltaTime;
        shownProgress = Mathf.MoveTowards(shownProgress, targetProgress, dt * 1.5f);
        fill.anchorMax = new Vector2(shownProgress, 1f);

        if (fadeDirection < 0f)
        {
            float duration = Mathf.Max(0.05f, UITheme.Current.fadeOut);
            group.alpha = Mathf.MoveTowards(group.alpha, 0f, dt / duration);
            if (group.alpha <= 0f)
            {
                fadeDirection = 0f;
                gameObject.SetActive(false);
            }
        }
        else if (visibleSince >= 0f && Time.unscaledTime - visibleSince > FailsafeDelay())
        {
            Debug.LogWarning("[LoadingScreen] Still visible after the failsafe delay, hiding it.");
            Hide();
        }
    }

    float FailsafeDelay() =>
        SceneManager.GetActiveScene().handle == shownOnScene ? StillLoadingFailsafeSeconds : FailsafeSeconds;

    // ---------- Layout ----------

    void Build()
    {
        UITheme theme = UITheme.Current;
        var canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SortingOrder;
        theme.StyleScaler(gameObject.AddComponent<CanvasScaler>());
        gameObject.AddComponent<GraphicRaycaster>(); // swallows clicks while loading
        gameObject.AddComponent<DedicatedCanvas>();
        group = gameObject.AddComponent<CanvasGroup>();

        var root = (RectTransform)transform;

        var bg = NewImage("Background", root, new Color(theme.panelColor.r, theme.panelColor.g, theme.panelColor.b, 1f));
        bg.raycastTarget = true;
        UIThemeApplier.Stretch(bg.rectTransform);

        // Title artwork (same as the main menu, cover mode) with a dark veil at the bottom for the text and the bar;
        // without the artwork, the plain background and the former soft band.
        var art = NewImage("Artwork", root, Color.white);
        if (MenuBackdrop.ApplyCover(art))
            MenuBackdrop.AddBottomVeil(root, 420f, 0.85f);
        else
        {
            Destroy(art.gameObject);
            var band = NewImage("Band", root, new Color(0f, 0f, 0f, 0.35f));
            UIThemeApplier.Place(band.rectTransform, Vector2.zero, new Vector2(1f, 0f), new Vector2(0.5f, 0f), Vector2.zero, new Vector2(0f, 300f));
        }

        // Official logo, smaller, at the top (nothing when missing: the text below is unchanged).
        MenuBackdrop.AddLogo(root, new Vector2(540f, 180f), 36f);

        const float side = 120f;
        var kicker = theme.CreateText(root, "Kicker", UITextRole.Label);
        kicker.text = "Chargement";
        kicker.color = theme.accentDefault;
        UIThemeApplier.Place(kicker.rectTransform, Vector2.zero, new Vector2(1f, 0f), Vector2.zero,
            new Vector2(side, 210f), new Vector2(-2f * side, 22f));

        titleText = theme.CreateText(root, "Title", UITextRole.Title);
        titleText.fontSize = theme.titleSize * 1.5f;
        UIThemeApplier.Place(titleText.rectTransform, Vector2.zero, new Vector2(1f, 0f), Vector2.zero,
            new Vector2(side, 150f), new Vector2(-2f * side, 58f));

        detailsText = theme.CreateText(root, "Details", UITextRole.Muted);
        UIThemeApplier.Place(detailsText.rectTransform, Vector2.zero, new Vector2(1f, 0f), Vector2.zero,
            new Vector2(side, 118f), new Vector2(-2f * side, 28f));

        var track = NewImage("Track", root, new Color(1f, 1f, 1f, 0.08f));
        UIThemeApplier.Place(track.rectTransform, Vector2.zero, new Vector2(1f, 0f), Vector2.zero,
            new Vector2(side, 84f), new Vector2(-2f * side, 4f));
        var fillImg = NewImage("Fill", track.rectTransform, theme.accentDefault);
        fill = fillImg.rectTransform;
        fill.anchorMin = Vector2.zero;
        fill.anchorMax = new Vector2(0f, 1f);
        fill.offsetMin = Vector2.zero;
        fill.offsetMax = Vector2.zero;

        statusText = theme.CreateText(root, "Status", UITextRole.Small);
        statusText.alignment = TextAlignmentOptions.MidlineRight;
        UIThemeApplier.Place(statusText.rectTransform, Vector2.zero, new Vector2(1f, 0f), Vector2.zero,
            new Vector2(side, 48f), new Vector2(-2f * side, 24f));

        gameObject.SetActive(false);
    }

    static Image NewImage(string name, RectTransform parent, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
        return img;
    }
}
