using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Survival gauges (SPEC_survie §3.1), bottom left above the stamina bar: health, satiety,
/// hydration, energy, each an icon (Assets/UI/Icons: Icon_Health / Hunger / Thirst / Fatigue)
/// and a thin bar. Sober HUD: a gauge shows only below <see cref="ShowBelow"/> (75 %), for a few
/// seconds after it rose (eating, drinking), or always with « hud survie toujours » (console,
/// PlayerPrefs). Low gauges pulse; crossing a level raises a toast (« Vous avez soif. »).
/// Blood in the screen corners (<see cref="BloodScreenOverlay"/>): a splatter on each blow, lasting
/// splatters as health drops, dried stains when starving or parched; the centre stays clear.
/// Hidden under full-screen panels like the minimap (<see cref="UnifiedUIManager.HudShouldHide"/>).
/// Self-bootstrapped in the Game scene; own constant-pixel canvas, no raycasts.
/// </summary>
public class SurvivalHUD : MonoBehaviour
{
    public const string AlwaysShowPref = "Survival.HudAlways";
    const float ShowBelow = 75f;
    const float ShowAfterRiseSeconds = 4f;
    const float RowHeight = 26f;
    const float BarWidth = 120f;
    const float BarHeight = 7f;
    const float IconSize = 22f;
    static readonly Vector2 Origin = new Vector2(14f, 84f); // above the stamina bar (y 10-30) and the clock (y 25-75)

    public static SurvivalHUD Instance { get; private set; }

    class Gauge
    {
        public CanvasGroup group;
        public RectTransform fill;
        public Image fillImage;
        public Image icon;
        public Color color;
        public float shown = -1f;   // displayed value (smoothed)
        public float last = -1f;
        public float riseUntil;
    }

    readonly Gauge[] gauges = new Gauge[4]; // health, satiety, hydration, energy
    CanvasGroup rootGroup;
    BloodScreenOverlay blood;
    PlayerVitals vitals;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void HookSceneLoaded()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (Instance != null || scene.name != SceneNames.Game) return;
        new GameObject("SurvivalHUD").AddComponent<SurvivalHUD>();
    }

    public static bool AlwaysShow
    {
        get { return PlayerPrefs.GetInt(AlwaysShowPref, 0) == 1; }
        set { PlayerPrefs.SetInt(AlwaysShowPref, value ? 1 : 0); PlayerPrefs.Save(); }
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        Build();
    }

    void OnDestroy()
    {
        Bind(null);
        if (Instance == this) Instance = null;
    }

    void Bind(PlayerVitals v)
    {
        if (vitals == v) return;
        if (vitals != null) { vitals.LevelCrossed -= OnLevelCrossed; vitals.Damaged -= OnDamaged; }
        vitals = v;
        if (vitals != null) { vitals.LevelCrossed += OnLevelCrossed; vitals.Damaged += OnDamaged; }
    }

    void Update()
    {
        if (vitals != PlayerVitals.Instance) Bind(PlayerVitals.Instance);
        float dt = Time.unscaledDeltaTime;

        bool visible = vitals != null && !UnifiedUIManager.HudShouldHide(keepDuringDialogue: false);
        rootGroup.alpha = Mathf.MoveTowards(rootGroup.alpha, visible ? 1f : 0f, dt * 4f);
        if (vitals == null) return;

        NeedsProfile p = vitals.Profile;
        NeedsState n = vitals.Needs;
        UpdateGauge(gauges[0], vitals.Health, vitals.Health < 25f, dt);
        UpdateGauge(gauges[1], n.satiety, n.satiety < p.criticalThreshold, dt);
        UpdateGauge(gauges[2], n.hydration, n.hydration < p.criticalThreshold, dt);
        UpdateGauge(gauges[3], n.energy, n.energy < p.criticalThreshold, dt);

        blood.Tick(dt, vitals, visible);
    }

    void UpdateGauge(Gauge g, float value, bool critical, float dt)
    {
        if (g.last >= 0f && value > g.last + 0.5f) g.riseUntil = Time.unscaledTime + ShowAfterRiseSeconds;
        g.last = value;
        g.shown = g.shown < 0f ? value : Mathf.MoveTowards(g.shown, value, dt * 60f);
        g.fill.anchorMax = new Vector2(Mathf.Clamp01(g.shown / 100f), 1f);

        bool show = AlwaysShow || value < ShowBelow || Time.unscaledTime < g.riseUntil;
        g.group.alpha = Mathf.MoveTowards(g.group.alpha, show ? 1f : 0f, dt * 3f);

        float pulse = critical ? 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 6f) : 0f;
        g.fillImage.color = Color.Lerp(g.color, Color.white, pulse * 0.45f);
        g.icon.rectTransform.localScale = Vector3.one * (1f + 0.12f * pulse);
    }

    void OnDamaged(float amount, DamageCause cause)
    {
        // Hunger, thirst and exhaustion wear the body slowly: their stains say it, no splatter.
        if (cause == DamageCause.Hunger || cause == DamageCause.Thirst || cause == DamageCause.Exhaustion) return;
        Vector2? from = null;
        if (cause == DamageCause.CreatureBite && vitals != null)
            from = BloodScreenOverlay.NearestCreatureDirection(vitals.transform.position);
        blood.Hit(amount, from);
    }

    /// <summary>Console « sang » : a blow from a side without damage (gauche, droite, avant, arriere).</summary>
    public static string DebugHit(string side, float amount)
    {
        if (Instance == null) return "SurvivalHUD absent (scène Game)";
        Vector2? from = null;
        switch (side)
        {
            case "gauche": from = new Vector2(-1f, 0.3f); break;
            case "droite": from = new Vector2(1f, 0.3f); break;
            case "avant": from = new Vector2(0.4f, 1f); break;
            case "arriere": from = new Vector2(-0.4f, -1f); break;
        }
        Instance.blood.Hit(amount, from);
        return "Éclaboussure " + (side ?? "au hasard") + " (" + amount + ")";
    }

    void OnLevelCrossed(NeedKind kind, NeedLevel level)
    {
        string msg = Message(kind, level);
        if (msg == null || NotificationManager.Instance == null) return;
        if (level == NeedLevel.Low) NotificationManager.Instance.ShowInfo(msg);
        else NotificationManager.Instance.ShowWarning(msg);
    }

    static string Message(NeedKind k, NeedLevel l)
    {
        switch (l)
        {
            case NeedLevel.Low:
                return k == NeedKind.Satiety ? "Vous avez faim." : k == NeedKind.Hydration ? "Vous avez soif." : "Vous êtes fatigué.";
            case NeedLevel.Critical:
                return k == NeedKind.Satiety ? "Vous êtes affamé." : k == NeedKind.Hydration ? "Vous êtes assoiffé." : "Vous êtes épuisé.";
            case NeedLevel.Empty:
                return k == NeedKind.Satiety ? "Vous mourez de faim !" : k == NeedKind.Hydration ? "Vous mourez de soif !" : "Vous tombez d'épuisement !";
            default:
                return null;
        }
    }

    // ===== Build =====

    void Build()
    {
        UITheme theme = UITheme.Current;
        var cgo = new GameObject("SurvivalHUDCanvas");
        cgo.transform.SetParent(transform, false);
        Canvas canvas = cgo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 90; // HUD level, like the credits
        cgo.AddComponent<CanvasScaler>(); // constant pixel size, like the minimap and the credits
        cgo.AddComponent<DedicatedCanvas>();
        rootGroup = cgo.AddComponent<CanvasGroup>();
        rootGroup.blocksRaycasts = false;
        rootGroup.interactable = false;
        rootGroup.alpha = 0f;

        // Blood in the corners (own canvas, under the HUD).
        blood = new BloodScreenOverlay(transform);

        Color violet = new Color(0.68f, 0.56f, 0.95f);
        gauges[0] = BuildGauge(cgo.transform, theme, 3, UIIcons.SurvivalNeed.Health, theme.accentError);
        gauges[1] = BuildGauge(cgo.transform, theme, 2, UIIcons.SurvivalNeed.Hunger, theme.accentQuest);
        gauges[2] = BuildGauge(cgo.transform, theme, 1, UIIcons.SurvivalNeed.Thirst, theme.accentInfo);
        gauges[3] = BuildGauge(cgo.transform, theme, 0, UIIcons.SurvivalNeed.Fatigue, violet);
    }

    Gauge BuildGauge(Transform parent, UITheme theme, int slot, UIIcons.SurvivalNeed need, Color color)
    {
        var g = new Gauge { color = color };
        var row = new GameObject("Gauge_" + need, typeof(RectTransform));
        row.transform.SetParent(parent, false);
        var rrt = (RectTransform)row.transform;
        UIThemeApplier.Place(rrt, Vector2.zero, Vector2.zero, Vector2.zero,
            Origin + new Vector2(0f, slot * (RowHeight + 4f)), new Vector2(IconSize + BarWidth + 22f, RowHeight));
        Image bg = row.AddComponent<Image>();
        bg.raycastTarget = false;
        theme.StyleCard(bg, theme.hudColor);
        g.group = row.AddComponent<CanvasGroup>();
        g.group.alpha = 0f;

        g.icon = UIIcons.CreateImage(row.transform, UIIcons.Need(need), IconSize, "Icon");
        g.icon.raycastTarget = false;
        g.icon.color = Color.Lerp(color, Color.white, 0.35f);
        UIThemeApplier.Place(g.icon.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
            new Vector2(4f, 0f), new Vector2(IconSize, IconSize));

        var track = new GameObject("Track", typeof(RectTransform));
        track.transform.SetParent(row.transform, false);
        Image timg = track.AddComponent<Image>();
        timg.raycastTarget = false;
        timg.color = new Color(1f, 1f, 1f, 0.12f);
        UIThemeApplier.Place(timg.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
            new Vector2(IconSize + 12f, 0f), new Vector2(BarWidth, BarHeight));

        var fill = new GameObject("Fill", typeof(RectTransform));
        fill.transform.SetParent(track.transform, false);
        g.fillImage = fill.AddComponent<Image>();
        g.fillImage.raycastTarget = false;
        g.fillImage.color = color;
        g.fill = g.fillImage.rectTransform;
        UIThemeApplier.Stretch(g.fill);
        g.fill.anchorMax = new Vector2(1f, 1f);
        return g;
    }
}
