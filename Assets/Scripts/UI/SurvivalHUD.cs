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
/// Hidden under full-screen panels like the minimap (<see cref="UnifiedUIManager.HudShouldHide"/>), but not under
/// the panels that keep the status HUD (inventory, craft: <see cref="StatusHudOverPanel"/>, BUG-20261217-213225,
/// BUG-20261218-114946): there every gauge shows, full or not, above the panel's veil and shrunk if it would overlap it.
/// Self-bootstrapped in the Game scene; own constant-pixel canvas, no raycasts.
/// </summary>
public class SurvivalHUD : MonoBehaviour
{
    public const string AlwaysShowPref = "Survival.HudAlways";
    /// <summary>Usual sorting order of the status HUD canvases (like the credits); raised over a panel that keeps it.</summary>
    public const int HudSortingOrder = 90;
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
        public bool wantShow;       // the bar is meant to be visible (before the fade)
    }

    // Flask charges: small pips right of the thirst bar, only when the flask is owned.
    const float PipSize = 8f;
    const float PipGap = 4f;
    const float FlaskShowAfterChangeSeconds = 4f;
    CanvasGroup flaskGroup;
    Image[] flaskPips;
    int flaskShown = -1;
    float flaskShowUntil;

    readonly Gauge[] gauges = new Gauge[4]; // health, satiety, hydration, energy
    // Load (F7 230645): a small card over the gauges while the bag is over 100 % (« Surchargé ») or 130 % (« Trop lourd »).
    CanvasGroup loadGroup;
    TextMeshProUGUI loadText;
    Image loadIcon;
    CanvasGroup rootGroup;
    Canvas canvas;
    CanvasScaler scaler;
    Vector2 extent; // top-right corner of everything drawn (pixels at scale 1, from the screen's bottom-left)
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
        if (vitals != PlayerRegistry.LocalVitals) Bind(PlayerRegistry.LocalVitals);
        float dt = Time.unscaledDeltaTime;

        bool covered = UnifiedUIManager.HudShouldHide(keepDuringDialogue: false);
        bool overPanel = StatusHudOverPanel.Active;
        float fit = overPanel ? StatusHudOverPanel.FitScale(Vector2.zero, extent) : 1f;
        if (fit > 0f && !Mathf.Approximately(scaler.scaleFactor, fit)) scaler.scaleFactor = fit;
        canvas.sortingOrder = StatusHudOverPanel.SortingOrder(HudSortingOrder);
        showAll = overPanel && fit > 0f;
        bool visible = vitals != null && (overPanel ? showAll : !covered);
        rootGroup.alpha = Mathf.MoveTowards(rootGroup.alpha, visible ? 1f : 0f, dt * 4f);
        if (vitals == null) return;

        NeedsProfile p = vitals.Profile;
        NeedsState n = vitals.Needs;
        UpdateGauge(gauges[0], vitals.Health, vitals.Health < 25f, dt);
        UpdateGauge(gauges[1], n.satiety, n.satiety < p.criticalThreshold, dt);
        UpdateGauge(gauges[2], n.hydration, n.hydration < p.criticalThreshold, dt);
        UpdateGauge(gauges[3], n.energy, n.energy < p.criticalThreshold, dt);
        UpdateFlask(dt);
        UpdateLoad(dt);

        blood.Tick(dt, vitals, vitals != null && !covered);
    }

    // A panel that keeps the status HUD is open (inventory, craft): every gauge shows, full or not.
    bool showAll;

    void UpdateGauge(Gauge g, float value, bool critical, float dt)
    {
        if (g.last >= 0f && value > g.last + 0.5f) g.riseUntil = Time.unscaledTime + ShowAfterRiseSeconds;
        g.last = value;
        g.shown = g.shown < 0f ? value : Mathf.MoveTowards(g.shown, value, dt * 60f);
        g.fill.anchorMax = new Vector2(Mathf.Clamp01(g.shown / 100f), 1f);

        bool show = AlwaysShow || showAll || value < ShowBelow || Time.unscaledTime < g.riseUntil;
        g.wantShow = show;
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

    /// <summary>Pips follow the thirst bar, and show a few seconds after a sip or a refill.</summary>
    void UpdateFlask(float dt)
    {
        bool has = vitals.HasFlask;
        int charges = vitals.FlaskCharges;
        if (has && flaskShown >= 0 && charges != flaskShown) flaskShowUntil = Time.unscaledTime + FlaskShowAfterChangeSeconds;
        flaskShown = has ? charges : -1;

        bool show = has && (gauges[2].wantShow || Time.unscaledTime < flaskShowUntil);
        flaskGroup.alpha = Mathf.MoveTowards(flaskGroup.alpha, show ? 1f : 0f, dt * 3f);
        if (!has) return;

        Color full = Color.Lerp(gauges[2].color, Color.white, 0.2f);
        Color empty = new Color(1f, 1f, 1f, 0.16f);
        for (int i = 0; i < flaskPips.Length; i++) flaskPips[i].color = i < charges ? full : empty;
    }

    void UpdateLoad(float dt)
    {
        LoadLevel level = vitals.Load;
        loadGroup.alpha = Mathf.MoveTowards(loadGroup.alpha, level != LoadLevel.Normal ? 1f : 0f, dt * 3f);
        if (level == LoadLevel.Normal) return;
        var theme = UITheme.Current;
        bool block = level == LoadLevel.TooHeavy;
        string text = block ? "Trop lourd" : "Surchargé";
        if (loadText.text != text) loadText.text = text;
        Color c = block ? theme.accentError : theme.accentWarning;
        loadText.color = c;
        loadIcon.color = Color.Lerp(c, Color.white, 0.35f);
    }

    // ===== Build =====

    void Build()
    {
        UITheme theme = UITheme.Current;
        var cgo = new GameObject("SurvivalHUDCanvas");
        cgo.transform.SetParent(transform, false);
        canvas = cgo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = HudSortingOrder; // HUD level, like the credits
        scaler = cgo.AddComponent<CanvasScaler>(); // constant pixel size, like the minimap and the credits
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
        BuildFlaskPips(cgo.transform, theme);
        BuildLoad(cgo.transform, theme);

        // Right: the flask pips beside the bars; top: the load card (slot 4).
        int pips = PlayerVitals.FlaskMaxCharges;
        float right = Origin.x + IconSize + BarWidth + 22f + 4f + pips * PipSize + (pips - 1) * PipGap + 12f;
        extent = new Vector2(right, Origin.y + 4 * (RowHeight + 4f) + RowHeight);
    }

    /// <summary>The load card, one row over the health gauge (slot 4): the basket icon and « Surchargé ».</summary>
    void BuildLoad(Transform parent, UITheme theme)
    {
        var row = new GameObject("Load", typeof(RectTransform));
        row.transform.SetParent(parent, false);
        UIThemeApplier.Place((RectTransform)row.transform, Vector2.zero, Vector2.zero, Vector2.zero,
            Origin + new Vector2(0f, 4 * (RowHeight + 4f)), new Vector2(IconSize + BarWidth + 22f, RowHeight));
        Image bg = row.AddComponent<Image>();
        bg.raycastTarget = false;
        theme.StyleCard(bg, theme.hudColor);
        loadGroup = row.AddComponent<CanvasGroup>();
        loadGroup.alpha = 0f;
        loadGroup.blocksRaycasts = false;

        loadIcon = UIIcons.CreateImage(row.transform, UIIcons.ForItem(EquipmentCatalog.BackBasket), IconSize, "Icon");
        loadIcon.raycastTarget = false;
        UIThemeApplier.Place(loadIcon.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
            new Vector2(4f, 0f), new Vector2(IconSize, IconSize));

        loadText = theme.CreateText(row.transform, "Text", UITextRole.Small);
        loadText.alignment = TextAlignmentOptions.MidlineLeft;
        loadText.raycastTarget = false;
        loadText.text = "Surchargé";
        UIThemeApplier.Place(loadText.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
            new Vector2(IconSize + 12f, 0f), new Vector2(BarWidth, RowHeight));
    }

    void BuildFlaskPips(Transform parent, UITheme theme)
    {
        int count = PlayerVitals.FlaskMaxCharges;
        float width = count * PipSize + (count - 1) * PipGap + 12f;
        var box = new GameObject("FlaskCharges", typeof(RectTransform));
        box.transform.SetParent(parent, false);
        UIThemeApplier.Place((RectTransform)box.transform, Vector2.zero, Vector2.zero, Vector2.zero,
            Origin + new Vector2(IconSize + BarWidth + 22f + 4f, 1 * (RowHeight + 4f)), new Vector2(width, RowHeight));
        Image bg = box.AddComponent<Image>();
        bg.raycastTarget = false;
        theme.StyleCard(bg, theme.hudColor);
        flaskGroup = box.AddComponent<CanvasGroup>();
        flaskGroup.alpha = 0f;
        flaskGroup.blocksRaycasts = false;

        flaskPips = new Image[count];
        for (int i = 0; i < count; i++)
        {
            var pip = new GameObject("Pip" + i, typeof(RectTransform));
            pip.transform.SetParent(box.transform, false);
            Image img = pip.AddComponent<Image>();
            img.raycastTarget = false;
            UIThemeApplier.Place(img.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(6f + i * (PipSize + PipGap), 0f), new Vector2(PipSize, PipSize));
            flaskPips[i] = img;
        }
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
