using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Options screen styled with the shared <see cref="UITheme"/>, rebuilt at
/// runtime inside an options panel from the scene (pause menu in Game, options
/// page in MainMenu): its legacy content is hidden.
///
/// Two pages behind header tabs:
/// - « Réglages » : Audio (music, effects), Affichage (field of view, clock
///   format), Jeu (survival difficulty), Débogage (world labels; jump height, move speed in game). Values
///   are read again each time the panel opens and written through <see cref="GameSettings"/>;
/// - « Contrôles » : read-only key list from <see cref="ControlsReference"/>
///   (debug keys only while the master debug mode is on).
/// </summary>
public partial class OptionsScreen : MonoBehaviour
{
    static readonly Vector2 PanelSize = new Vector2(760f, 640f);
    const float Pad = 28f;
    const float HeaderHeight = 92f;
    const float FooterHeight = 84f;
    const float RowHeight = 52f;
    const float LabelWidth = 270f;
    const float ValueWidth = 76f;
    const float KeyRowHeight = 40f;
    const float TabWidth = 130f;

    const float DefaultJumpHeight = 2f;
    const float DefaultMoveSpeed = 3f;
    const float DefaultRunSpeed = 4.5f;

    Action onBack;
    bool handleEscape;
    PlayerControllerCC debugTarget;

    RectTransform content;          // settings page
    RectTransform controlsContent;  // controls page
    GameObject settingsPage, controlsPage, resetButton;
    TextMeshProUGUI subtitle;
    Button settingsTab, controlsTab;
    readonly List<Action> syncers = new List<Action>(); // read current values into the widgets
    bool syncing;

    /// <summary>
    /// Builds the themed screen inside <paramref name="panel"/> (once).
    /// <paramref name="onBack"/>: « Retour » button (and Échap if <paramref name="handleEscape"/>,
    /// for scenes without UnifiedUIManager). <paramref name="debugTarget"/>: shows the debug section.
    /// </summary>
    public static OptionsScreen Attach(GameObject panel, Action onBack, bool handleEscape, PlayerControllerCC debugTarget = null)
    {
        if (panel == null) return null;
        var screen = panel.GetComponent<OptionsScreen>();
        if (screen != null) return screen;
        screen = panel.AddComponent<OptionsScreen>();
        screen.onBack = onBack;
        screen.handleEscape = handleEscape;
        screen.debugTarget = debugTarget;
        screen.Build();
        screen.Sync();
        return screen;
    }

    void OnEnable()
    {
        Sync();
        if (settingsPage != null) ShowPage(controls: false);
    }

    void Update()
    {
        if (handleEscape && Time.frameCount > backBlockedFrame && GameInput.MenuBackDown()) Back();
        if (settingsPage == null) return;

        // Pad: LB / RB switch Réglages / Contrôles; the right stick scrolls the page when the selection
        // is not in it (the controls page has no button: GamepadUIFocus cannot scroll it).
        bool controls = controlsPage.activeSelf;
        if (GameInput.PadDown(GameAction.TabNext) && !controls) ShowPage(controls: true);
        else if (GameInput.PadDown(GameAction.TabPrevious) && controls) ShowPage(controls: false);
        PadScroll(controls ? controlsPage : settingsPage);
    }

    static void PadScroll(GameObject page)
    {
        float y = GameInput.Look().y;
        if (y == 0f) return;
        var scroll = page.GetComponent<ScrollRect>();
        if (scroll == null || scroll.content == null) return;
        var es = UnityEngine.EventSystems.EventSystem.current;
        GameObject sel = es != null ? es.currentSelectedGameObject : null;
        if (sel != null && sel.transform.IsChildOf(scroll.transform)) return;   // GamepadUIFocus scrolls it
        RectTransform viewport = scroll.viewport != null ? scroll.viewport : (RectTransform)scroll.transform;
        float overflow = scroll.content.rect.height - viewport.rect.height;
        if (overflow <= 1f) return;
        float delta = y * 1.2f * Time.unscaledDeltaTime * viewport.rect.height / overflow;
        scroll.verticalNormalizedPosition = Mathf.Clamp01(scroll.verticalNormalizedPosition + delta);
    }

    void Back() => onBack?.Invoke();

    void Sync()
    {
        syncing = true;
        foreach (Action s in syncers) s();
        syncing = false;
    }

    // ---------- Construction ----------

    void Build()
    {
        var theme = UITheme.Current;
        var panel = (RectTransform)transform;

        foreach (Transform child in panel) child.gameObject.SetActive(false);

        var bg = GetComponent<Image>();
        if (bg == null) bg = gameObject.AddComponent<Image>();
        UIThemeApplier.Panel(bg, UIAccent.Info, alpha: 1f);
        UIThemeApplier.Place(panel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, PanelSize);
        UIScreenFit.Apply(panel, PanelSize, 0.9f, 0.92f, capAtReferenceScale: true);

        var body = new GameObject("ThemedOptions", typeof(RectTransform));
        body.transform.SetParent(panel, false);
        var bodyRT = (RectTransform)body.transform;
        UIThemeApplier.Stretch(bodyRT);

        // ---- Header
        var title = theme.CreateText(bodyRT, "Title", UITextRole.Title);
        title.text = "Options";
        UIThemeApplier.Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(Pad, -24f), new Vector2(360f, 44f));
        subtitle = theme.CreateText(bodyRT, "Subtitle", UITextRole.Small);
        UIThemeApplier.Place(subtitle.rectTransform, new Vector2(0f, 1f), Vector2.one, new Vector2(0f, 1f),
            new Vector2(Pad, -66f), new Vector2(-2f * Pad, 22f));

        // ---- Sections (scrollable: the debug section may not fit on small screens)
        var scroll = UIThemeApplier.CreateScrollList(bodyRT, "Sections", out content, 6f);
        UIThemeApplier.Stretch((RectTransform)scroll.transform, new Vector2(Pad, FooterHeight), new Vector2(Pad, HeaderHeight + 6f));
        settingsPage = scroll.gameObject;

        var controlsScroll = UIThemeApplier.CreateScrollList(bodyRT, "Controls", out controlsContent, 6f);
        UIThemeApplier.Stretch((RectTransform)controlsScroll.transform, new Vector2(Pad, FooterHeight), new Vector2(Pad, HeaderHeight + 6f));
        controlsPage = controlsScroll.gameObject;

        // ---- Tabs (header, right)
        controlsTab = theme.CreateButton(bodyRT, "Contrôles", UIButtonKind.Secondary);
        UIThemeApplier.Place((RectTransform)controlsTab.transform, Vector2.one, Vector2.one, Vector2.one,
            new Vector2(-Pad, -26f), new Vector2(TabWidth, 36f));
        controlsTab.onClick.AddListener(() => ShowPage(controls: true));
        settingsTab = theme.CreateButton(bodyRT, "Réglages", UIButtonKind.Secondary);
        UIThemeApplier.Place((RectTransform)settingsTab.transform, Vector2.one, Vector2.one, Vector2.one,
            new Vector2(-(Pad + TabWidth + 6f), -26f), new Vector2(TabWidth, 36f));
        settingsTab.onClick.AddListener(() => ShowPage(controls: false));

        // Character (OptionsScreen.Character.cs, F7 BUG-20261219-140503): edit the look in game, or the next games' one.
        BuildCharacterSection();

        Section("Audio");
        SliderRow("Musique", 0f, 1f, false,
            () => GameSettings.MusicVolume, v => GameSettings.MusicVolume = v, Percent);
        SliderRow("Effets et ambiance", 0f, 1f, false,
            () => GameSettings.SfxVolume, v => GameSettings.SfxVolume = v, Percent);

        Section("Affichage");
        SliderRow("Champ de vision horizontal (vue subjective)", GameSettings.MinFieldOfView, GameSettings.MaxFieldOfView, true,
            () => GameSettings.FieldOfView, v => GameSettings.FieldOfView = v, v => $"{Mathf.RoundToInt(v)}°");
        ChoiceRow("Format de l'heure", "24 h", "12 h",
            () => GameSettings.Use12HourClock, v => GameSettings.Use12HourClock = v);
        ChoiceRow("Boussole", "Masquée", "Affichée",
            () => GameSettings.ShowCompass, v => GameSettings.ShowCompass = v);

        Section("Jeu");
        // Machine setting (PlayerPrefs, never in the game save); static API, so it works in the main menu too.
        SliderRow("Sensibilité de la souris", CameraFollow.MinMouseSensitivity, CameraFollow.MaxMouseSensitivity, false,
            () => CameraFollow.MouseSensitivity, CameraFollow.SetMouseSensitivity, Percent);
        // Pad (GameInput): right stick speed, and the dead zone of both sticks.
        SliderRow("Manette : sensibilité du stick droit", GameInput.MinLookSensitivity, GameInput.MaxLookSensitivity, false,
            () => GameInput.LookSensitivity, GameInput.SetLookSensitivity, Percent);
        SliderRow("Manette : zone morte des sticks", GameInput.MinDeadZone, GameInput.MaxDeadZone, false,
            () => GameInput.DeadZone, GameInput.SetDeadZone, Percent);
        ChoiceRow("Point de visée au centre", "Masqué", "Affiché",
            () => GameSettings.ShowCenterDot, v => GameSettings.ShowCenterDot = v);
        MultiChoiceRow("Difficulté",
            new[] { SurvivalSettings.Label(SurvivalDifficulty.Detente), SurvivalSettings.Label(SurvivalDifficulty.Normal),
                    SurvivalSettings.Label(SurvivalDifficulty.Rude) },
            () => (int)GameSettings.Difficulty, i => GameSettings.Difficulty = (SurvivalDifficulty)i);
        MultiChoiceRow("Bavardages des PNJ",
            new[] { NPCChatterSettings.Label(NPCChatterMode.Auto), NPCChatterSettings.Label(NPCChatterMode.Templates),
                    NPCChatterSettings.Label(NPCChatterMode.AI) },
            () => (int)GameSettings.NpcChatter, i => GameSettings.NpcChatter = (NPCChatterMode)i);

        // Engine, OpenAI key, Ollama: OptionsScreen.AI.cs (lot cle_hote).
        BuildAISection();

        // Debug: world inspection toggles everywhere (persisted), player tuning in game only.
        Section("Débogage");
        ChoiceRow("Afficher la faune", "Non", "Oui",
            () => GameSettings.DebugShowFauna, v => GameSettings.DebugShowFauna = v);
        ChoiceRow("Afficher la flore", "Non", "Oui",
            () => GameSettings.DebugShowFlora, v => GameSettings.DebugShowFlora = v);
        if (debugTarget != null)
        {
            PlayerControllerCC pc = debugTarget;
            SliderRow("Hauteur de saut", 0.5f, 5f, false,
                () => pc != null ? pc.jumpHeight : DefaultJumpHeight,
                v => { if (pc != null) pc.jumpHeight = v; }, v => v.ToString("F1"));
            SliderRow("Vitesse de marche", 1f, 50f, false,
                () => pc != null ? pc.moveSpeed : DefaultMoveSpeed,
                v => { if (pc != null) pc.moveSpeed = v; }, v => v.ToString("F1"));
            SliderRow("Vitesse de course", 1f, 50f, false,
                () => pc != null ? pc.runSpeed : DefaultRunSpeed,
                v => { if (pc != null) pc.runSpeed = v; }, v => v.ToString("F1"));
        }

        // ---- Footer
        var divider = new GameObject("Divider", typeof(RectTransform), typeof(Image));
        divider.transform.SetParent(bodyRT, false);
        var dimg = divider.GetComponent<Image>();
        dimg.color = new Color(1f, 1f, 1f, 0.06f);
        dimg.raycastTarget = false;
        UIThemeApplier.Place((RectTransform)divider.transform, Vector2.zero, new Vector2(1f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0f, FooterHeight - 12f), new Vector2(-2f * Pad, 1f));

        var reset = theme.CreateButton(bodyRT, "Réinitialiser", UIButtonKind.Secondary);
        UIThemeApplier.Place((RectTransform)reset.transform, Vector2.zero, Vector2.zero, Vector2.zero,
            new Vector2(Pad, 20f), new Vector2(180f, 44f));
        reset.onClick.AddListener(ResetAll);
        resetButton = reset.gameObject;

        var back = theme.CreateButton(bodyRT, "Retour", UIButtonKind.Primary);
        UIThemeApplier.Place((RectTransform)back.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
            new Vector2(-Pad, 20f), new Vector2(160f, 44f));
        back.onClick.AddListener(Back);

        var hint = theme.CreateText(bodyRT, "Hint", UITextRole.Small);
        InputHintText.Bind(hint, "Échap : retour", "B : retour   ·   LB / RB : onglets");
        hint.color = theme.textDisabled;
        hint.alignment = TextAlignmentOptions.Center;
        UIThemeApplier.Place(hint.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0f, 30f), new Vector2(340f, 24f));

        ShowPage(controls: false);
    }

    void ShowPage(bool controls)
    {
        if (controls) BuildControls(); // rebuilt each time: the debug lines follow the debug mode
        settingsPage.SetActive(!controls);
        controlsPage.SetActive(controls);
        resetButton.SetActive(!controls);
        subtitle.text = controls
            ? "Touches actuelles (non modifiables pour l'instant)."
            : "Les réglages sont enregistrés immédiatement.";
        UIThemeApplier.Button(settingsTab, controls ? UIButtonKind.Secondary : UIButtonKind.Primary, "Réglages");
        UIThemeApplier.Button(controlsTab, controls ? UIButtonKind.Primary : UIButtonKind.Secondary, "Contrôles");
    }

    void BuildControls()
    {
        for (int i = controlsContent.childCount - 1; i >= 0; i--)
            Destroy(controlsContent.GetChild(i).gameObject);

        bool debug = GlobalDebugManager.Instance != null && GlobalDebugManager.Instance.masterDebugEnabled;
        bool any = false;
        ControlsReference.Category? current = null;
        foreach (ControlsReference.Binding b in ControlsReference.All)
        {
            if (b.category == ControlsReference.Category.Debogage && !debug) continue;
            if (current != b.category)
            {
                current = b.category;
                SectionIn(controlsContent, ControlsReference.Title(b.category), first: !any);
            }
            KeyRow(b.action, b.keys);
            any = true;
        }
    }

    void KeyRow(string action, string keys)
    {
        var theme = UITheme.Current;
        var row = new GameObject("Key_" + action, typeof(RectTransform), typeof(Image));
        row.transform.SetParent(controlsContent, false);
        var bg = row.GetComponent<Image>();
        UIThemeApplier.Card(bg);
        bg.raycastTarget = false;
        AddHeight(row, KeyRowHeight);
        var rt = (RectTransform)row.transform;

        var l = theme.CreateText(rt, "Action", UITextRole.Body);
        l.text = action;
        l.textWrappingMode = TextWrappingModes.NoWrap;
        l.overflowMode = TextOverflowModes.Ellipsis;
        UIThemeApplier.Place(l.rectTransform, Vector2.zero, new Vector2(0.58f, 1f), new Vector2(0f, 0.5f),
            new Vector2(18f, 0f), new Vector2(-18f, 0f));

        var k = theme.CreateText(rt, "Keys", UITextRole.Body);
        k.text = keys;
        k.color = theme.accentInfo;
        k.fontStyle = FontStyles.Bold;
        k.alignment = TextAlignmentOptions.MidlineRight;
        k.textWrappingMode = TextWrappingModes.NoWrap;
        k.overflowMode = TextOverflowModes.Ellipsis;
        UIThemeApplier.Place(k.rectTransform, new Vector2(0.58f, 0f), Vector2.one, new Vector2(1f, 0.5f),
            new Vector2(-18f, 0f), new Vector2(-18f, 0f));
    }

    void ResetAll()
    {
        GameSettings.ResetToDefaults();
        CameraFollow.SetMouseSensitivity(1f);
        GameInput.SetLookSensitivity(GameInput.DefaultLookSensitivity);
        GameInput.SetDeadZone(GameInput.DefaultDeadZone);
        if (debugTarget != null)
        {
            debugTarget.jumpHeight = DefaultJumpHeight;
            debugTarget.moveSpeed = DefaultMoveSpeed;
            debugTarget.runSpeed = DefaultRunSpeed;
        }
        Sync();
    }

    static string Percent(float v) => $"{Mathf.RoundToInt(v * 100f)} %";

    void Section(string title) => SectionIn(content, title, first: content.childCount == 0);

    static void SectionIn(RectTransform parent, string title, bool first)
    {
        var theme = UITheme.Current;
        var t = theme.CreateText(parent, "Section_" + title, UITextRole.Label);
        t.text = title;
        t.color = theme.accentInfo;
        t.alignment = TextAlignmentOptions.BottomLeft;
        t.margin = new Vector4(2f, 0f, 0f, 4f);
        AddHeight(t.gameObject, first ? 26f : 40f);
    }

    RectTransform Row(string label)
    {
        var theme = UITheme.Current;
        var row = new GameObject("Row_" + label, typeof(RectTransform), typeof(Image));
        row.transform.SetParent(content, false);
        var bg = row.GetComponent<Image>();
        UIThemeApplier.Card(bg);
        bg.raycastTarget = false;
        AddHeight(row, RowHeight);
        var rt = (RectTransform)row.transform;

        var l = theme.CreateText(rt, "Label", UITextRole.Body);
        l.text = label;
        UIThemeApplier.Place(l.rectTransform, Vector2.zero, new Vector2(0f, 1f), new Vector2(0f, 0.5f),
            new Vector2(18f, 0f), new Vector2(LabelWidth, 0f));
        return rt;
    }

    void SliderRow(string label, float min, float max, bool whole,
        Func<float> read, Action<float> write, Func<float, string> format)
    {
        var theme = UITheme.Current;
        RectTransform row = Row(label);

        var value = theme.CreateText(row, "Value", UITextRole.Body);
        value.alignment = TextAlignmentOptions.MidlineRight;
        value.color = theme.textPrimary;
        UIThemeApplier.Place(value.rectTransform, new Vector2(1f, 0f), Vector2.one, new Vector2(1f, 0.5f),
            new Vector2(-18f, 0f), new Vector2(ValueWidth, 0f));

        Slider slider = CreateSlider(row);
        var srt = (RectTransform)slider.transform;
        srt.anchorMin = new Vector2(0f, 0.5f);
        srt.anchorMax = new Vector2(1f, 0.5f);
        srt.pivot = new Vector2(0.5f, 0.5f);
        srt.offsetMin = new Vector2(18f + LabelWidth + 12f, -11f);
        srt.offsetMax = new Vector2(-(18f + ValueWidth + 14f), 11f);
        slider.minValue = min;
        slider.maxValue = max;
        slider.wholeNumbers = whole;

        slider.onValueChanged.AddListener(v =>
        {
            value.text = format(v);
            if (!syncing) write(v);
        });
        syncers.Add(() =>
        {
            float v = Mathf.Clamp(read(), min, max);
            slider.SetValueWithoutNotify(v);
            value.text = format(v);
        });
    }

    void ChoiceRow(string label, string offLabel, string onLabel, Func<bool> read, Action<bool> write)
    {
        var theme = UITheme.Current;
        RectTransform row = Row(label);
        const float w = 92f;
        Button off = theme.CreateButton(row, offLabel, UIButtonKind.Secondary);
        Button on = theme.CreateButton(row, onLabel, UIButtonKind.Secondary);
        UIThemeApplier.Place((RectTransform)on.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
            new Vector2(-18f, 0f), new Vector2(w, 34f));
        UIThemeApplier.Place((RectTransform)off.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
            new Vector2(-(18f + w + 6f), 0f), new Vector2(w, 34f));

        Action show = () =>
        {
            bool v = read();
            UIThemeApplier.Button(off, v ? UIButtonKind.Secondary : UIButtonKind.Primary, offLabel);
            UIThemeApplier.Button(on, v ? UIButtonKind.Primary : UIButtonKind.Secondary, onLabel);
        };
        off.onClick.AddListener(() => { write(false); show(); });
        on.onClick.AddListener(() => { write(true); show(); });
        syncers.Add(show);
    }

    /// <summary>One button per option (right-aligned), the current one in Primary.</summary>
    void MultiChoiceRow(string label, string[] options, Func<int> read, Action<int> write)
    {
        var theme = UITheme.Current;
        RectTransform row = Row(label);
        const float w = 92f;
        var buttons = new Button[options.Length];
        for (int i = 0; i < options.Length; i++)
        {
            buttons[i] = theme.CreateButton(row, options[i], UIButtonKind.Secondary);
            float right = 18f + (options.Length - 1 - i) * (w + 6f);
            UIThemeApplier.Place((RectTransform)buttons[i].transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-right, 0f), new Vector2(w, 34f));
        }

        Action show = () =>
        {
            int current = read();
            for (int i = 0; i < buttons.Length; i++)
                UIThemeApplier.Button(buttons[i], i == current ? UIButtonKind.Primary : UIButtonKind.Secondary, options[i]);
        };
        for (int i = 0; i < buttons.Length; i++)
        {
            int index = i;
            buttons[i].onClick.AddListener(() => { write(index); show(); });
        }
        syncers.Add(show);
    }

    /// <summary>Thin track, accent fill, round-ish handle: same look on every slider.</summary>
    static Slider CreateSlider(Transform parent)
    {
        var theme = UITheme.Current;
        var go = new GameObject("Slider", typeof(RectTransform));
        go.transform.SetParent(parent, false);

        var track = NewImage("Track", go.transform, new Color(1f, 1f, 1f, 0.10f));
        var trt = track.rectTransform;
        trt.anchorMin = new Vector2(0f, 0.5f);
        trt.anchorMax = new Vector2(1f, 0.5f);
        trt.sizeDelta = new Vector2(0f, 6f);
        trt.anchoredPosition = Vector2.zero;

        var fillArea = new GameObject("Fill Area", typeof(RectTransform));
        fillArea.transform.SetParent(go.transform, false);
        var fart = (RectTransform)fillArea.transform;
        fart.anchorMin = new Vector2(0f, 0.5f);
        fart.anchorMax = new Vector2(1f, 0.5f);
        fart.sizeDelta = new Vector2(0f, 6f);
        fart.anchoredPosition = Vector2.zero;
        var fill = NewImage("Fill", fillArea.transform, theme.accentInfo);
        fill.rectTransform.sizeDelta = Vector2.zero;

        var handleArea = new GameObject("Handle Slide Area", typeof(RectTransform));
        handleArea.transform.SetParent(go.transform, false);
        var hart = (RectTransform)handleArea.transform;
        hart.anchorMin = Vector2.zero;
        hart.anchorMax = Vector2.one;
        hart.offsetMin = new Vector2(8f, 0f);
        hart.offsetMax = new Vector2(-8f, 0f);
        var handle = NewImage("Handle", handleArea.transform, theme.textPrimary);
        handle.raycastTarget = true;
        handle.rectTransform.sizeDelta = new Vector2(16f, 0f);

        var slider = go.AddComponent<Slider>();
        slider.fillRect = fill.rectTransform;
        slider.handleRect = handle.rectTransform;
        slider.targetGraphic = handle;
        slider.direction = Slider.Direction.LeftToRight;
        var colors = slider.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = theme.accentInfo;
        colors.pressedColor = theme.accentInfo;
        colors.selectedColor = Color.white;
        colors.fadeDuration = theme.buttonFadeDuration;
        slider.colors = colors;
        // Reachable with the pad (stick / d-pad left-right then moves it; BUG-20261218-151841).
        Navigation nav = slider.navigation;
        nav.mode = Navigation.Mode.Automatic;
        slider.navigation = nav;

        // Clicking anywhere on the row's track area moves the handle.
        var hit = go.AddComponent<Image>();
        hit.color = new Color(0f, 0f, 0f, 0f);
        return slider;
    }

    static Image NewImage(string name, Transform parent, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    static void AddHeight(GameObject go, float height)
    {
        var le = go.GetComponent<LayoutElement>();
        if (le == null) le = go.AddComponent<LayoutElement>();
        le.minHeight = height;
        le.preferredHeight = height;
        le.flexibleHeight = 0f;
    }
}
