using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// UI of « Passer le temps » (SPEC_survie §3.2), built by code, added by
/// <see cref="TimeSkipDirector"/>:
///   - chooser (key H): Attendre / Dormir, duration 1-24 h (- / + buttons, arrows, wheel),
///     « Jusqu'à l'aube » / « Jusqu'au soir », end time, refusal reason when in danger.
///     Entrée confirms, Échap or H closes. Game paused while it is open (UnifiedUIManager panel);
///   - lapse overlay: large clock running, progress bar, « Échap : s'arrêter », darker
///     veil when sleeping. Échap (UnifiedUIManager closes the panel) stops the lapse.
/// P1: Dormir only changes the look and the toast; the gauges come with P2.
/// </summary>
public class TimeSkipPanel : MonoBehaviour
{
    public const KeyCode ToggleKey = KeyCode.H;
    const int ChooserSortingOrder = 150;
    const int LapseSortingOrder = 140;
    const float SleepVeilAlpha = 0.55f;

    TimeSkipDirector director;

    GameObject chooserRoot;
    TextMeshProUGUI nowText;
    TextMeshProUGUI durationText;
    TextMeshProUGUI endText;
    TextMeshProUGUI reasonText;
    TextMeshProUGUI restText;
    Button waitButton;
    Button sleepButton;
    Button confirmButton;

    GameObject lapseRoot;
    Image lapseVeil;
    TextMeshProUGUI lapseClock;
    TextMeshProUGUI lapseHint;
    RectTransform lapseFill;
    bool lapseShown;

    TimeSkipKind kind = TimeSkipKind.Wait;
    float hours = 8f;
    bool canSkip;
    string refusal;
    // E on a berth of a passers' tent (PlayerTentBerth): the sleep is on that berth. Cleared by H.
    PassersTent chosenTent;
    int chosenBerth = -1;

    public bool IsChooserOpen { get { return chooserRoot != null && chooserRoot.activeSelf; } }

    // Seated at a fire (PlayerFireSeat.IsSeated): « [H] Passer le temps » hint.
    static string SeatHint => GameInput.Bracket(GameAction.TimeSkip) + " Passer le temps";
    bool seatHintPad;
    Transform hintPlayer;
    bool seatHintShown;

    void Awake()
    {
        director = GetComponent<TimeSkipDirector>();
    }

    void Start()
    {
        BuildChooser();
        BuildLapse();
        chooserRoot.SetActive(false);
        lapseRoot.SetActive(false);
    }

    void OnDestroy()
    {
        if (chooserRoot != null) Destroy(chooserRoot);
        if (lapseRoot != null) Destroy(lapseRoot);
    }

    // ===== Input =====

    void Update()
    {
        if (chooserRoot == null) return;
        UpdateSeatHint();
        if (lapseShown) { UpdateLapse(); return; }
        if (DevConsole.Instance != null && DevConsole.Instance.IsOpen) return;
        if (UIInputUtils.IsTypingInInputField()) return;

        if (NetTimeSkip.BlocksSkipKey) return; // network vote (mp_temps): H answers the invitation
        if (GameInput.Down(GameAction.TimeSkip, ToggleKey))
        {
            if (IsChooserOpen) Close();
            else Open();
            return;
        }
        if (!IsChooserOpen) return;

        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) { Confirm(); return; }
        if (GameInput.Down(GameAction.PagePrevious, KeyCode.LeftArrow)) StepHours(-1f);
        if (GameInput.Down(GameAction.PageNext, KeyCode.RightArrow)) StepHours(1f);
        float wheel = Input.mouseScrollDelta.y;
        if (wheel > 0.01f) StepHours(1f);
        else if (wheel < -0.01f) StepHours(-1f);
    }

    void LateUpdate()
    {
        // Échap during the lapse: UnifiedUIManager closed our panel -> stop where we are.
        if (lapseShown && lapseRoot != null && !lapseRoot.activeSelf)
        {
            lapseShown = false;
            if (TimeSkipDirector.IsLapsing && director != null) director.Cancel();
        }
    }

    // ===== Chooser =====

    public void Open() => OpenWith(null, -1, kind);

    /// <summary>
    /// Opens on « Dormir », the sleep on berth <paramref name="berth"/> of <paramref name="tent"/> (E on it,
    /// BUG-20261217-224553): the place line and the request at the start are for that berth.
    /// </summary>
    public void OpenToSleep(PassersTent tent, int berth) => OpenWith(tent, berth, TimeSkipKind.Sleep);

    void OpenWith(PassersTent tent, int berth, TimeSkipKind startKind)
    {
        if (!SceneNames.IsGameActive || chooserRoot == null || TimeSkipDirector.IsBusy) return;
        UnifiedUIManager ui = UnifiedUIManager.Instance;
        if (ui != null && ui.IsShowingPanel) return;
        chosenTent = tent;
        chosenBerth = tent != null ? berth : -1;
        kind = startKind;

        canSkip = director != null && director.CanSkip(out refusal);
        hours = Mathf.Clamp(Mathf.Round(hours), TimeSkipDirector.MinHours, TimeSkipDirector.MaxHours);
        Refresh();

        if (ui != null)
        {
            ui.RegisterRuntimePanel(UnifiedUIPanelNames.TimeSkip, chooserRoot, ChooserSortingOrder);
            ui.NavigateTo(UnifiedUIPanelNames.TimeSkip);
        }
        else chooserRoot.SetActive(true);
    }

    public void Close()
    {
        if (!IsChooserOpen) return;
        UnifiedUIManager ui = UnifiedUIManager.Instance;
        if (ui != null && ui.CurrentPanelName == UnifiedUIPanelNames.TimeSkip) ui.NavigateBack();
        else chooserRoot.SetActive(false);
    }

    void Confirm()
    {
        if (!canSkip || director == null) return;
        TimeSkipKind k = kind;
        float h = hours;
        PassersTent tent = chosenTent;
        int berth = chosenBerth;
        Close();
        director.Begin(k, h, tent, berth);
    }

    void SetKind(TimeSkipKind value)
    {
        kind = value;
        Refresh();
    }

    void StepHours(float delta)
    {
        hours = Mathf.Clamp(Mathf.Round(hours) + delta, TimeSkipDirector.MinHours, TimeSkipDirector.MaxHours);
        Refresh();
    }

    void Preset(float targetHour)
    {
        if (director == null) return;
        hours = Mathf.Min(director.HoursUntil(targetHour), TimeSkipDirector.MaxPresetHours);
        Refresh();
    }

    void Refresh()
    {
        if (chooserRoot == null) return;
        GameClock clock = GameClock.Instance;
        if (clock != null)
        {
            nowText.text = clock.FormatNow();
            float end = clock.TotalMinutes + hours * 60f;
            endText.text = (kind == TimeSkipKind.Sleep ? "Réveil : " : "Fin : ") + FormatMinutes(end);
        }
        durationText.text = FormatDuration(hours);

        UIThemeApplier.Button(waitButton, kind == TimeSkipKind.Wait ? UIButtonKind.Primary : UIButtonKind.Secondary);
        UIThemeApplier.Button(sleepButton, kind == TimeSkipKind.Sleep ? UIButtonKind.Primary : UIButtonKind.Secondary);

        // Survival (P2): the place where one sleeps, and when the body will stop the skip.
        string survival = null;
        string bodyRefusal = null;
        if (director != null && clock != null)
        {
            SleepQuality q = SleepQuality.None;
            if (kind == TimeSkipKind.Sleep)
            {
                PlayerControllerCC pc = PlayerRegistry.Local;
                if (pc != null)
                {
                    RestSpotInfo spot = RestSpot.Evaluate(pc.transform.position, pc.gameObject, chosenTent, chosenBerth);
                    q = spot.quality;
                    survival = RestSpot.Describe(spot);
                }
            }
            string refusalBody, stop;
            float allowed = director.AllowedHours(kind, hours, q, out refusalBody, out stop);
            if (allowed < 0.25f) bodyRefusal = refusalBody;
            else if (allowed < hours - 0.01f)
            {
                string end = "S'arrêtera vers " + FormatMinutes(clock.TotalMinutes + allowed * 60f) + " : " + stop + ".";
                survival = survival != null ? survival + "\n" + end : end;
            }
        }
        restText.gameObject.SetActive(survival != null);
        restText.text = survival ?? "";

        bool allowedNow = canSkip && bodyRefusal == null;
        UIThemeApplier.Button(confirmButton, allowedNow ? UIButtonKind.Primary : UIButtonKind.Disabled,
                              kind == TimeSkipKind.Sleep ? "Dormir" : "Attendre");
        reasonText.gameObject.SetActive(!allowedNow);
        reasonText.text = !canSkip ? (refusal ?? "") : (bodyRefusal ?? "");
    }

    // ===== Lapse overlay =====

    public void ShowLapse(TimeSkipKind skipKind)
    {
        if (lapseRoot == null) return;
        lapseVeil.color = new Color(0f, 0f, 0f, skipKind == TimeSkipKind.Sleep ? SleepVeilAlpha : 0f);
        lapseHint.text = (skipKind == TimeSkipKind.Sleep ? "Vous dormez…" : "Le temps passe…")
                         + "   " + GameInput.Label(GameAction.MenuBack, "Échap") + " : s'arrêter";
        UpdateLapse();

        UnifiedUIManager ui = UnifiedUIManager.Instance;
        if (ui != null)
        {
            ui.RegisterRuntimePanel(UnifiedUIPanelNames.TimeLapse, lapseRoot, LapseSortingOrder);
            ui.NavigateTo(UnifiedUIPanelNames.TimeLapse); // blocks gameplay: creatures ignore the player, HUD steps aside
        }
        if (!lapseRoot.activeSelf) lapseRoot.SetActive(true);
        lapseShown = true;
    }

    public void HideLapse()
    {
        lapseShown = false;
        if (lapseRoot == null || !lapseRoot.activeSelf) return;
        UnifiedUIManager ui = UnifiedUIManager.Instance;
        if (ui != null && ui.CurrentPanelName == UnifiedUIPanelNames.TimeLapse) ui.NavigateBack();
        else lapseRoot.SetActive(false);
    }

    /// <summary>Shows « [H] Passer le temps » while the player sits at a fire and the chooser is closed.</summary>
    void UpdateSeatHint()
    {
        bool want = !lapseShown && !IsChooserOpen && PlayerRegistry.LocalFireSeat?.IsSeated == true;
        if (want == seatHintShown && (!want || seatHintPad == GameInput.UsingPad)) return;
        if (hintPlayer == null)
        {
            PlayerControllerCC pc = PlayerRegistry.Local;
            if (pc == null) return;
            hintPlayer = pc.transform;
        }
        seatHintShown = want;
        seatHintPad = GameInput.UsingPad;
        if (want) InteractionPrompt.Show(SeatHint, hintPlayer);
        else InteractionPrompt.HideIfCaller(hintPlayer);
    }

    void UpdateLapse()
    {
        if (GameClock.Instance != null) lapseClock.text = GameClock.Instance.FormatNow();
        float p = director != null ? director.LapseProgress : 0f;
        lapseFill.anchorMax = new Vector2(p, 1f);
    }

    // ===== Formatting =====

    /// <summary>« 8 h », « 15 h 40 ».</summary>
    public static string FormatDuration(float h)
    {
        int total = Mathf.RoundToInt(h * 60f);
        int hh = total / 60;
        int mm = total % 60;
        return mm == 0 ? hh + " h" : hh + " h " + mm.ToString("00");
    }

    /// <summary>« Jour 4 — 06:00 » for any clock time (same 12 / 24 h choice as the clock HUD).</summary>
    public static string FormatMinutes(float totalMinutes)
    {
        int day = 1 + Mathf.FloorToInt(totalMinutes / 1440f);
        int hour = Mathf.FloorToInt(Mathf.Repeat(totalMinutes, 1440f) / 60f);
        int minute = Mathf.FloorToInt(Mathf.Repeat(totalMinutes, 60f));
        string hm;
        if (GameClock.Use12HourFormat)
        {
            int h12 = hour % 12;
            if (h12 == 0) h12 = 12;
            hm = h12 + ":" + minute.ToString("00") + (hour < 12 ? " AM" : " PM");
        }
        else hm = hour.ToString("00") + ":" + minute.ToString("00");
        return "Jour " + day + " — " + hm;
    }

    // ===== Build =====

    void BuildChooser()
    {
        UITheme theme = UITheme.Current;
        chooserRoot = NewCanvas("TimeSkipPanel", ChooserSortingOrder);

        Image dimmer = NewImage("Dimmer", chooserRoot.transform, theme.dimmerColor);
        UIThemeApplier.Stretch(dimmer.rectTransform);

        Image card = NewImage("Card", chooserRoot.transform, Color.white);
        UIThemeApplier.Place(card.rectTransform, Half, Half, Half, Vector2.zero, new Vector2(560f, 450f));
        theme.StylePanel(card, UIAccent.Info);
        Transform c = card.transform;

        TextMeshProUGUI title = theme.CreateText(c, "Title", UITextRole.Title);
        title.text = "Passer le temps";
        Row(title.rectTransform, -24f, 44f);
        // Hourglass (32 px) just left of the centred title.
        Image titleIcon = UIIcons.CreateImage(c, UIIcons.Get(UIIcons.Hourglass), UIIcons.ListSize, "TitleIcon");
        UIThemeApplier.Place(titleIcon.rectTransform, Top, Top, Top,
            new Vector2(-(title.preferredWidth * 0.5f + 12f + UIIcons.ListSize * 0.5f), -30f),
            new Vector2(UIIcons.ListSize, UIIcons.ListSize));

        nowText = theme.CreateText(c, "Now", UITextRole.Muted);
        Row(nowText.rectTransform, -70f, 28f);

        waitButton = NewButton(c, "Wait", "Attendre", -112f, -100f, 180f);
        sleepButton = NewButton(c, "Sleep", "Dormir", -112f, 100f, 180f);
        waitButton.onClick.AddListener(() => SetKind(TimeSkipKind.Wait));
        sleepButton.onClick.AddListener(() => SetKind(TimeSkipKind.Sleep));
        ButtonIcon(waitButton, UIIcons.Hourglass);
        ButtonIcon(sleepButton, UIIcons.Bed);

        Button minus = NewButton(c, "Minus", "−", -172f, -120f, 56f);
        Button plus = NewButton(c, "Plus", "+", -172f, 120f, 56f);
        UIThemeApplier.Button(minus, UIButtonKind.Secondary);
        UIThemeApplier.Button(plus, UIButtonKind.Secondary);
        minus.onClick.AddListener(() => StepHours(-1f));
        plus.onClick.AddListener(() => StepHours(1f));
        durationText = theme.CreateText(c, "Duration", UITextRole.Heading);
        durationText.alignment = TextAlignmentOptions.Center;
        UIThemeApplier.Place(durationText.rectTransform, Top, Top, Top, new Vector2(0f, -172f), new Vector2(160f, 40f));

        Button dawn = NewButton(c, "Dawn", "Jusqu'à l'aube", -228f, -110f, 200f);
        Button dusk = NewButton(c, "Dusk", "Jusqu'au soir", -228f, 110f, 200f);
        UIThemeApplier.Button(dawn, UIButtonKind.Secondary);
        UIThemeApplier.Button(dusk, UIButtonKind.Secondary);
        dawn.onClick.AddListener(() => Preset(director != null ? director.SunriseHour : 6f));
        dusk.onClick.AddListener(() => Preset(director != null ? director.SunsetHour : 18f));

        endText = theme.CreateText(c, "End", UITextRole.Body);
        endText.alignment = TextAlignmentOptions.Center;
        Row(endText.rectTransform, -280f, 28f);

        reasonText = theme.CreateText(c, "Reason", UITextRole.Body);
        reasonText.alignment = TextAlignmentOptions.Center;
        reasonText.color = theme.accentWarning;
        Row(reasonText.rectTransform, -354f, 28f);

        restText = theme.CreateText(c, "Rest", UITextRole.Small);
        restText.alignment = TextAlignmentOptions.Center;
        restText.color = theme.textMuted;
        restText.textWrappingMode = TextWrappingModes.Normal;
        Row(restText.rectTransform, -308f, 44f);

        Button cancel = NewButton(c, "Cancel", "Annuler (Échap)", -394f, -110f, 200f);
        TMP_Text cancelLabel = cancel.GetComponentInChildren<TMP_Text>(true);
        if (cancelLabel != null) InputHintText.Bind(cancelLabel, "Annuler (Échap)", "Annuler (B)");
        UIThemeApplier.Button(cancel, UIButtonKind.Secondary);
        cancel.onClick.AddListener(Close);
        confirmButton = NewButton(c, "Confirm", "Attendre", -394f, 110f, 200f);
        confirmButton.onClick.AddListener(Confirm);
    }

    void BuildLapse()
    {
        UITheme theme = UITheme.Current;
        lapseRoot = NewCanvas("TimeLapseOverlay", LapseSortingOrder);

        lapseVeil = NewImage("Veil", lapseRoot.transform, new Color(0f, 0f, 0f, 0f));
        UIThemeApplier.Stretch(lapseVeil.rectTransform);
        lapseVeil.raycastTarget = true; // no click goes through while time passes

        lapseClock = theme.CreateText(lapseRoot.transform, "Clock", UITextRole.Title);
        lapseClock.alignment = TextAlignmentOptions.Center;
        lapseClock.fontSize = lapseClock.fontSize * 1.6f;
        UIThemeApplier.Place(lapseClock.rectTransform, Top, Top, Top, new Vector2(0f, -60f), new Vector2(700f, 70f));

        Image track = NewImage("Track", lapseRoot.transform, new Color(1f, 1f, 1f, 0.15f));
        UIThemeApplier.Place(track.rectTransform, Top, Top, Top, new Vector2(0f, -138f), new Vector2(420f, 4f));
        Image fill = NewImage("Fill", track.transform, theme.accentInfo);
        lapseFill = fill.rectTransform;
        UIThemeApplier.Stretch(lapseFill);
        lapseFill.anchorMax = new Vector2(0f, 1f);

        lapseHint = theme.CreateText(lapseRoot.transform, "Hint", UITextRole.Small);
        lapseHint.alignment = TextAlignmentOptions.Center;
        UIThemeApplier.Place(lapseHint.rectTransform, Top, Top, Top, new Vector2(0f, -156f), new Vector2(700f, 28f));
    }

    static readonly Vector2 Half = new Vector2(0.5f, 0.5f);
    static readonly Vector2 Top = new Vector2(0.5f, 1f);

    static GameObject NewCanvas(string name, int sortingOrder)
    {
        var root = new GameObject(name);
        var canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = sortingOrder;
        UITheme.Current.StyleScaler(root.AddComponent<CanvasScaler>());
        root.AddComponent<GraphicRaycaster>();
        return root;
    }

    static Image NewImage(string name, Transform parent, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var image = go.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    /// <summary>Full-width line at <paramref name="y"/> from the card top.</summary>
    static void Row(RectTransform rt, float y, float height)
    {
        UIThemeApplier.Place(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), Top, new Vector2(0f, y), new Vector2(-48f, height));
        TMP_Text t = rt.GetComponent<TMP_Text>();
        if (t != null) t.alignment = TextAlignmentOptions.Center;
    }

    /// <summary>24 px icon on the left edge of a 40 px button (the label stays centred).</summary>
    static void ButtonIcon(Button button, string iconName)
    {
        const float size = 24f;
        Image icon = UIIcons.CreateImage(button.transform, UIIcons.Get(iconName), size);
        UIThemeApplier.Place(icon.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
            new Vector2(12f, 0f), new Vector2(size, size));
    }

    /// <summary>Button centred at <paramref name="x"/>, <paramref name="y"/> from the card top.</summary>
    static Button NewButton(Transform parent, string name, string label, float y, float x, float width)
    {
        Image bg = NewImage(name, parent, Color.white);
        bg.raycastTarget = true;
        UIThemeApplier.Place(bg.rectTransform, Top, Top, Top, new Vector2(x, y), new Vector2(width, 40f));
        var button = bg.gameObject.AddComponent<Button>();
        button.targetGraphic = bg;

        TextMeshProUGUI text = UITheme.Current.CreateText(bg.transform, "Label", UITextRole.Body);
        UIThemeApplier.Stretch(text.rectTransform);
        UIThemeApplier.Button(button, UIButtonKind.Primary, label);
        return button;
    }
}
