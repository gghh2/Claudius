using System;
using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// One-key in-game bug report (F7). Captures a screenshot of the game view
/// (before the modal appears), collects the technical context, then opens a
/// small modal for an optional one-line description.
/// On "Valider", writes .claude-docs/bugs/BUG-*.{png,md} and a line in
/// .claude-docs/BUGS.md (see <see cref="BugReportStore"/>).
///
/// The modal is a UnifiedUIManager panel (registered at runtime) so ESC,
/// pause and player input blocking behave like the other panels. Without a
/// UnifiedUIManager (MainMenu), it pauses and handles ESC by itself.
/// Auto-bootstrapped, persistent across scenes.
/// </summary>
public class BugReporter : MonoBehaviour
{
    public static BugReporter Instance { get; private set; }

    [SerializeField] KeyCode reportKey = KeyCode.F7;

    // Above every UI panel (shop 200, DevConsole 5000) so F7 works from anywhere; below toasts (9999).
    const int PanelSortOrder = 6000;

    GameObject panel;
    TMP_InputField descriptionField;
    TextMeshProUGUI infoLabel;

    BugReportSnapshot pending;
    bool capturing;
    bool usesUIManager;
    bool dialogueInputWasInteractable;

    public bool IsOpen { get { return panel != null && panel.activeSelf; } }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void AutoBootstrap()
    {
        if (Instance == null)
        {
            new GameObject("BugReporter").AddComponent<BugReporter>();
        }
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        if (transform.parent != null) transform.SetParent(null);
        DontDestroyOnLoad(gameObject);

        BuildUI();
        panel.SetActive(false);
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    void Update()
    {
        // Closed from outside (ESC through UnifiedUIManager, CloseAllPanels...).
        if (pending != null && !capturing && !IsOpen)
        {
            EndSession();
            return;
        }

        if (IsOpen)
        {
            if (!usesUIManager && GameInput.MenuBackDown()) Close();
            return;
        }

        if (!capturing && GameInput.Down(GameAction.BugReport, reportKey) && CanOpen())
        {
            StartCoroutine(CaptureAndOpen());
        }
    }

    bool CanOpen()
    {
        if (DevConsole.Instance != null && DevConsole.Instance.IsOpen) return false;
        UnifiedUIManager ui = FindUIManager();
        if (ui != null && ui.IsInputBlocked()) return false; // confirmation modal
        return true;
    }

    static UnifiedUIManager FindUIManager()
    {
        // Not UnifiedUIManager.Instance: it logs a warning when absent (MainMenu).
        return FindFirstObjectByType<UnifiedUIManager>();
    }

    // ===================== Flow =====================

    IEnumerator CaptureAndOpen()
    {
        capturing = true;

        UnifiedUIManager ui = FindUIManager();
        string activePanel = ui != null ? ui.CurrentPanelName : "(pas de UnifiedUIManager)";

        BugReportSnapshot snap = null;
        try
        {
            snap = BugReportContextCollector.Collect(activePanel);
        }
        catch (Exception e)
        {
            Debug.LogError("[BugReport] Context collection failed: " + e);
        }

        if (snap == null)
        {
            capturing = false;
            yield break;
        }

        // Screenshot of the frame as the player sees it, modal not shown yet.
        yield return new WaitForEndOfFrame();
        snap.Screenshot = ScreenCapture.CaptureScreenshotAsTexture();

        capturing = false;
        Open(snap);
    }

    void Open(BugReportSnapshot snap)
    {
        pending = snap;
        descriptionField.text = "";
        infoLabel.text = snap.Id + " — " + snap.ZoneLabel + " " + BugReportContextCollector.V(snap.ReferencePosition, "F0");

        usesUIManager = false;
        UnifiedUIManager ui = FindUIManager();
        if (ui != null)
        {
            ui.RegisterRuntimePanel(UnifiedUIPanelNames.BugReport, panel, PanelSortOrder);
            ui.NavigateTo(UnifiedUIPanelNames.BugReport);
            usesUIManager = ui.CurrentPanelName == UnifiedUIPanelNames.BugReport;
        }

        if (!usesUIManager)
        {
            panel.SetActive(true);
            GamePause.Request(this, "bug report");
            var player = PlayerRegistry.Local;
            if (player != null) player.EnableControls(false);
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
        }

        // The game clock runs on unscaled time: pause it explicitly.
        if (GameClock.Instance != null) GameClock.Instance.Pause();

        // Stop the dialogue input field from grabbing focus / keystrokes.
        if (DialogueUI.Instance != null && DialogueUI.Instance.playerInputField != null)
        {
            TMP_InputField f = DialogueUI.Instance.playerInputField;
            dialogueInputWasInteractable = f.interactable;
            f.interactable = false;
            f.DeactivateInputField();
        }

        EventSystem es = EventSystem.current;
        if (es != null) es.SetSelectedGameObject(descriptionField.gameObject);
        descriptionField.ActivateInputField();
        descriptionField.Select();
    }

    void Validate()
    {
        if (pending == null) return;

        string description = SanitizeDescription(descriptionField.text);
        string mdPath = null;
        try
        {
            mdPath = BugReportStore.Save(pending, description);
            Debug.Log("[BugReport] Report written: " + mdPath);
        }
        catch (Exception e)
        {
            Debug.LogError("[BugReport] Could not write the report to " + BugReportStore.BugsDirectory + ": " + e);
        }

        Close();

        NotificationManager notifications = FindFirstObjectByType<NotificationManager>();
        if (notifications != null)
        {
            if (mdPath != null) notifications.ShowSuccess($"Bug signalé ({GameInput.Label(GameAction.BugReport, "F7")})");
            else notifications.ShowError("Échec du rapport de bug (voir la console)");
        }
    }

    void Close()
    {
        if (!IsOpen)
        {
            EndSession();
            return;
        }

        if (usesUIManager)
        {
            UnifiedUIManager ui = FindUIManager();
            if (ui != null && ui.CurrentPanelName == UnifiedUIPanelNames.BugReport) ui.NavigateBack();
            else panel.SetActive(false);
        }
        else
        {
            panel.SetActive(false);
            var player = PlayerRegistry.Local;
            if (player != null) player.EnableControls(true);
        }
        EndSession();
    }

    /// <summary>Undo the side effects of Open, whatever closed the panel.</summary>
    void EndSession()
    {
        if (pending != null && pending.Screenshot != null) Destroy(pending.Screenshot);
        pending = null;
        GamePause.Release(this); // fallback pause (no UnifiedUIManager), also when closed from outside

        if (GameClock.Instance != null) GameClock.Instance.Resume();

        if (DialogueUI.Instance != null && DialogueUI.Instance.playerInputField != null)
        {
            DialogueUI.Instance.playerInputField.interactable = dialogueInputWasInteractable;
        }

        descriptionField.DeactivateInputField();
        EventSystem es = EventSystem.current;
        if (es != null) es.SetSelectedGameObject(null);
    }

    static string SanitizeDescription(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        return raw.Replace("\r", " ").Replace("\n", " ").Trim();
    }

    // ===================== UI =====================

    void BuildUI()
    {
        var canvasGo = new GameObject("BugReportCanvas");
        canvasGo.transform.SetParent(transform, false);
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = PanelSortOrder;
        var theme = UITheme.Current;
        theme.StyleScaler(canvasGo.AddComponent<CanvasScaler>());
        canvasGo.AddComponent<GraphicRaycaster>();
        canvasGo.AddComponent<DedicatedCanvas>(); // auto-built HUD (minimap...) must not live here

        // Panel = full-screen dimmer with its own sub-Canvas (UnifiedUIManager convention).
        panel = new GameObject("BugReportPanel");
        panel.transform.SetParent(canvasGo.transform, false);
        Stretch(panel.AddComponent<RectTransform>());
        var subCanvas = panel.AddComponent<Canvas>();
        subCanvas.overrideSorting = true;
        subCanvas.sortingOrder = PanelSortOrder;
        panel.AddComponent<GraphicRaycaster>();
        panel.AddComponent<Image>().color = theme.dimmerColor;

        var window = new GameObject("Window");
        window.transform.SetParent(panel.transform, false);
        var wrt = window.AddComponent<RectTransform>();
        wrt.anchorMin = wrt.anchorMax = new Vector2(0.5f, 0.5f);
        wrt.sizeDelta = new Vector2(760, 260);
        theme.StylePanel(window.AddComponent<Image>(), UIAccent.Warning);

        TextMeshProUGUI title = CreateText(window.transform, "Title", "Signaler un bug", 30, FontStyles.Bold);
        theme.StyleText(title, UITextRole.Title);
        Place(title.rectTransform, new Vector2(24, -18), new Vector2(-24, -58));

        infoLabel = CreateText(window.transform, "Info", "", 18, FontStyles.Normal);
        theme.StyleText(infoLabel, UITextRole.Small);
        Place(infoLabel.rectTransform, new Vector2(24, -60), new Vector2(-24, -88));

        descriptionField = CreateInputField(window.transform);
        Place((RectTransform)descriptionField.transform, new Vector2(24, -100), new Vector2(-24, -152));
        descriptionField.onSubmit.AddListener(_ => Validate());

        TextMeshProUGUI hint = CreateText(window.transform, "Hint", "Entrée : valider    Échap : annuler", 16, FontStyles.Italic);
        // Pad: no text entry without a keyboard (virtual keyboard: BACKLOG), but B / Back cancel.
        InputHintText.Bind(hint, "Entrée : valider    Échap : annuler", "Entrée (clavier) : valider    B : annuler");
        theme.StyleText(hint, UITextRole.Small);
        hint.fontStyle = FontStyles.Italic;
        Place(hint.rectTransform, new Vector2(24, -170), new Vector2(-24, -194));

        Button cancel = theme.CreateButton(window.transform, "Annuler", UIButtonKind.Secondary);
        var crt = (RectTransform)cancel.transform;
        crt.anchorMin = crt.anchorMax = crt.pivot = new Vector2(1f, 0f);
        crt.sizeDelta = new Vector2(160, 44);
        crt.anchoredPosition = new Vector2(-196, 18);
        cancel.onClick.AddListener(Close);

        Button ok = theme.CreateButton(window.transform, "Valider", UIButtonKind.Primary);
        var ort = (RectTransform)ok.transform;
        ort.anchorMin = ort.anchorMax = ort.pivot = new Vector2(1f, 0f);
        ort.sizeDelta = new Vector2(160, 44);
        ort.anchoredPosition = new Vector2(-24, 18);
        ok.onClick.AddListener(Validate);
    }

    static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    /// <summary>Full-width row between two vertical offsets from the top.</summary>
    static void Place(RectTransform rt, Vector2 topLeft, Vector2 bottomRight)
    {
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.offsetMin = new Vector2(topLeft.x, bottomRight.y);
        rt.offsetMax = new Vector2(bottomRight.x, topLeft.y);
    }

    static TextMeshProUGUI CreateText(Transform parent, string name, string text, float size, FontStyles style)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<RectTransform>();
        var t = go.AddComponent<TextMeshProUGUI>();
        t.text = text;
        t.fontSize = size;
        t.fontStyle = style;
        t.color = Color.white;
        t.alignment = TextAlignmentOptions.MidlineLeft;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.overflowMode = TextOverflowModes.Ellipsis;
        t.raycastTarget = false;
        return t;
    }

    static TMP_InputField CreateInputField(Transform parent)
    {
        var go = new GameObject("DescriptionField");
        go.transform.SetParent(parent, false);
        go.AddComponent<RectTransform>();
        go.AddComponent<Image>().color = UITheme.Current.inputColor;
        var field = go.AddComponent<TMP_InputField>();
        field.lineType = TMP_InputField.LineType.SingleLine;
        field.characterLimit = 300;

        var area = new GameObject("TextArea");
        area.transform.SetParent(go.transform, false);
        var art = area.AddComponent<RectTransform>();
        Stretch(art);
        art.offsetMin = new Vector2(12, 4);
        art.offsetMax = new Vector2(-12, -4);
        area.AddComponent<RectMask2D>();

        TextMeshProUGUI placeholder = CreateText(area.transform, "Placeholder", "Description (optionnelle)", 20, FontStyles.Italic);
        placeholder.color = UITheme.Current.textDisabled;
        Stretch(placeholder.rectTransform);

        TextMeshProUGUI text = CreateText(area.transform, "Text", "", 20, FontStyles.Normal);
        text.overflowMode = TextOverflowModes.Overflow;
        Stretch(text.rectTransform);

        field.textViewport = art;
        field.textComponent = text;
        field.placeholder = placeholder;
        return field;
    }
}
