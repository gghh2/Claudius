using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Discreet one-line hint shown at the start of a new game, pointing to the
/// controls page (Échap › Options › Contrôles). Requested by the main menu
/// before the scene change; waits for the loading screen to go away, stays
/// ~20 s, then fades. Hidden while a panel or dialogue covers the HUD.
/// Built at runtime, self-destroys when done.
/// </summary>
public class ControlsHintUI : MonoBehaviour
{
    public static string Message => GameInput.Pick("Échap › Options › Contrôles pour la liste des touches",
                                                   "Back › Options › Contrôles pour la liste des boutons");

    const int SortingOrder = 40; // under panels and toasts
    const float VisibleSeconds = 20f;
    const float FadeSeconds = 1.5f;
    const float StartDelay = 1f;

    static ControlsHintUI instance;

    CanvasGroup group;
    float shownTime;     // time accumulated while actually visible
    float readySince = -1f;

    /// <summary>Shows the hint once the loading screen is gone (survives the scene change).</summary>
    public static void Show()
    {
        if (instance != null) { instance.shownTime = 0f; return; }
        var go = new GameObject("ControlsHintUI");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<ControlsHintUI>();
        instance.Build();
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    void Update()
    {
        float dt = Time.unscaledDeltaTime;

        if (readySince < 0f)
        {
            group.alpha = 0f;
            if (!LoadingScreenUI.IsVisible) readySince = Time.unscaledTime;
            return;
        }
        if (Time.unscaledTime - readySince < StartDelay) return;

        bool covered = UnifiedUIManager.HudShouldHide(false);
        float target = covered ? 0f : 1f;
        if (!covered) shownTime += dt;

        if (shownTime >= VisibleSeconds)
        {
            target = 0f;
            if (group.alpha <= 0f) { Destroy(gameObject); return; }
        }
        group.alpha = Mathf.MoveTowards(group.alpha, target, dt / FadeSeconds);
    }

    void Build()
    {
        UITheme theme = UITheme.Current;
        var canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SortingOrder;
        theme.StyleScaler(gameObject.AddComponent<CanvasScaler>());
        gameObject.AddComponent<DedicatedCanvas>();
        group = gameObject.AddComponent<CanvasGroup>();
        group.alpha = 0f;
        group.blocksRaycasts = false;
        group.interactable = false;

        var root = (RectTransform)transform;
        var text = theme.CreateText(root, "Hint", UITextRole.Small);
        InputHintText.Bind(text, () => Message);
        text.alignment = TextAlignmentOptions.Center;
        text.raycastTarget = false;
        UIThemeApplier.Place(text.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0.5f, 0f), new Vector2(0f, 36f), new Vector2(900f, 28f));
    }
}
