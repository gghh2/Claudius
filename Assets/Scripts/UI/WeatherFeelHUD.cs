using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// What the body feels (SPEC_meteo §5.1): a small card over the survival gauges, shown only when it
/// matters: « Trempé », « Mouillé », « Froid », « Grelotte », « Chaud », « Chaleur accablante », « Au sec
/// près du feu »... No thermometer, no weather icon: the colonists have no instruments, and the player
/// reads the sky (realism, ADR 0004). Same style and rules as the load card of SurvivalHUD (own canvas,
/// hidden under full-screen panels). Self-installed in the Game scene.
/// </summary>
public class WeatherFeelHUD : MonoBehaviour
{
    const float RowHeight = 26f;
    const float Width = 170f;
    static readonly Vector2 Origin = new Vector2(14f, 84f); // SurvivalHUD's origin: one row above its load card (slot 4)

    CanvasGroup group;
    TextMeshProUGUI text;
    Image background;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Hook()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != SceneNames.Game || FindFirstObjectByType<WeatherFeelHUD>() != null) return;
        var go = new GameObject("WeatherFeelHUD");
        SceneManager.MoveGameObjectToScene(go, scene);
        go.AddComponent<WeatherFeelHUD>();
    }

    void Awake() { Build(); }

    void Build()
    {
        UITheme theme = UITheme.Current;
        var cgo = new GameObject("WeatherFeelCanvas");
        cgo.transform.SetParent(transform, false);
        Canvas canvas = cgo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 90;
        cgo.AddComponent<CanvasScaler>();
        cgo.AddComponent<DedicatedCanvas>();

        var row = new GameObject("Feel", typeof(RectTransform));
        row.transform.SetParent(cgo.transform, false);
        UIThemeApplier.Place((RectTransform)row.transform, Vector2.zero, Vector2.zero, Vector2.zero,
            Origin + new Vector2(0f, 5 * (RowHeight + 4f)), new Vector2(Width, RowHeight));
        background = row.AddComponent<Image>();
        background.raycastTarget = false;
        theme.StyleCard(background, theme.hudColor);
        group = row.AddComponent<CanvasGroup>();
        group.alpha = 0f;
        group.blocksRaycasts = false;
        group.interactable = false;

        text = theme.CreateText(row.transform, "Text", UITextRole.Small);
        text.alignment = TextAlignmentOptions.MidlineLeft;
        text.raycastTarget = false;
        UIThemeApplier.Place(text.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
            new Vector2(8f, 0f), new Vector2(Width - 12f, RowHeight));
    }

    void Update()
    {
        float dt = Time.unscaledDeltaTime;
        PlayerVitals v = PlayerRegistry.LocalVitals;
        PlayerWeatherExposure e = v != null ? v.GetComponent<PlayerWeatherExposure>() : null;
        string line = e != null && !v.IsDead ? Line(e, out bool warn) : null;
        bool visible = line != null && !UnifiedUIManager.HudShouldHide(keepDuringDialogue: false);
        group.alpha = Mathf.MoveTowards(group.alpha, visible ? 1f : 0f, dt * 3f);
        if (line == null) return;
        if (text.text != line) text.text = line;
        UITheme theme = UITheme.Current;
        text.color = Warn(e) ? theme.accentWarning : theme.textPrimary;
    }

    static bool Warn(PlayerWeatherExposure e) => e.Feel == ThermalFeel.Shivering || e.Feel == ThermalFeel.Hot;

    /// <summary>The card's words, or null when the body is fine and dry.</summary>
    static string Line(PlayerWeatherExposure e, out bool warn)
    {
        warn = Warn(e);
        string wet = e.Wetness >= 0.75f ? "Trempé" : e.Wetness >= 0.35f ? "Mouillé" : null;
        string feel = null;
        switch (e.Feel)
        {
            case ThermalFeel.Shivering: feel = "vous grelottez"; break;
            case ThermalFeel.Cold: feel = "froid"; break;
            case ThermalFeel.Warm: feel = "chaud"; break;
            case ThermalFeel.Hot: feel = "chaleur accablante"; break;
        }
        if (wet == null && feel == null) return null;
        string s = wet != null ? (feel != null ? wet + ", " + feel : wet) : char.ToUpper(feel[0]) + feel.Substring(1);
        if (wet != null && e.FireWarmth > 0.2f) s += " · le feu sèche";
        return s;
    }
}
