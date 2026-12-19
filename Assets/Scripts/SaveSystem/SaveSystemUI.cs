using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Save / load page, styled with the shared <see cref="UITheme"/>. Used in two
/// places with the same component:
/// - Game scene (pause menu > Sauvegardes, panel SaveMenu of UnifiedUIManager):
///   save, load, delete;
/// - MainMenu scene (LoadGamePanel): load and delete only.
/// The scene panel is kept (navigation references it) but its legacy content
/// is hidden; a themed card is built inside it at runtime: one row per slot
/// (quick save + <see cref="SaveSlotInfo.SlotCount"/> slots) with real date,
/// game time, last place, credits. Overwriting, deleting and loading over a
/// running game ask for confirmation (<see cref="UIConfirmPrompt"/>).
/// Clicking the name of an existing save renames it (Entrée valide, Échap annule;
/// the keyboard is captured meanwhile, see <see cref="UIInputUtils.CaptureKeyboard"/>).
/// Presentation only: saving / loading go through SaveGameManager as before.
/// </summary>
public class SaveSystemUI : MonoBehaviour
{
    [Header("Main References")]
    [Tooltip("Scene panel shown by the navigation. Its children are replaced at runtime.")]
    [SerializeField] private GameObject saveMenuPanel;
    [Tooltip("Legacy slot rows (hidden at runtime, kept for the scene references).")]
    [SerializeField] private Transform saveSlotContainer;
    [Tooltip("Legacy close button (hidden at runtime).")]
    [SerializeField] private Button closeButton;

    [Header("Settings")]
    [SerializeField] private bool debugMode = false;

    static readonly Vector2 CardSize = new Vector2(980f, 680f);
    const float Pad = 24f;
    const float HeaderHeight = 96f;
    const float FooterHeight = 56f;
    const float RowHeight = 100f;
    const float ButtonHeight = 40f;

    RectTransform card;
    RectTransform listContent;
    TextMeshProUGUI titleText;
    TextMeshProUGUI subtitleText;
    bool built;
    bool wasOpen;

    // Rename in progress (one at a time).
    TMP_InputField renameField;
    bool renameClosing;

    static bool IsMainMenu => SceneNames.IsMainMenuActive;

    #region Lifecycle

    void Start()
    {
        EnsureBuilt();
        // In MainMenu the component sits on the panel itself (it starts when the page opens).
        if (saveMenuPanel != null && !IsMainMenu) saveMenuPanel.SetActive(false);
        SaveGameManager.OnGameSaved += OnGameSaved;
    }

    void OnDestroy()
    {
        SaveGameManager.OnGameSaved -= OnGameSaved;
        UIInputUtils.ReleaseKeyboard(this);
    }

    void Update()
    {
        bool open = saveMenuPanel != null && saveMenuPanel.activeInHierarchy;
        if (open && !wasOpen) OnOpened();
        if (!open && wasOpen) EndRename(commit: false); // closed mid-edit: never keep the keyboard
        wasOpen = open;
        if (!open) return;
        if (UIInputUtils.IsKeyboardCaptured) return; // the Échap belongs to the name field

        // ESC / pad B close the prompt first (in game too: UnifiedUIManager leaves them to it, see
        // UIConfirmPrompt.OwnsEscape). Main menu has no UnifiedUIManager: then they close the page.
        if (UIConfirmPrompt.IsOpen(card))
        {
            if (GameInput.MenuBackDown()) UIConfirmPrompt.Close(card);
        }
        else if (IsMainMenu && GameInput.MenuBackDown()) OnCloseClicked();
    }

    void OnOpened()
    {
        EnsureBuilt();
        UIConfirmPrompt.Close(card);
        Refresh();
    }

    void OnGameSaved() => Refresh();

    /// <summary>Kept for SaveMenuIntegration (fallback without UnifiedUIManager).</summary>
    public void OpenSaveMenu()
    {
        if (saveMenuPanel == null) return;
        saveMenuPanel.SetActive(true);
        OnOpened();
    }

    #endregion

    #region Content

    void Refresh()
    {
        if (!built) return;
        EndRename(commit: false); // rows are rebuilt: a pending edit is dropped
        bool mainMenu = IsMainMenu;
        titleText.text = mainMenu ? "Charger une partie" : "Sauvegardes";
        subtitleText.text = mainMenu ? "Choisissez la partie à reprendre." : "Sauvegardez la partie en cours ou reprenez-en une autre.";

        foreach (Transform child in listContent) Destroy(child.gameObject);

        int existing = 0;
        for (int slot = 0; slot <= SaveSlotInfo.SlotCount; slot++)
        {
            SaveSlotInfo info = SaveSlotInfo.Read(SaveSlotInfo.SaveNameForSlot(slot));
            if (info.exists) existing++;
            // Main menu: the quick save row only when it exists (nothing to do on an empty one).
            if (mainMenu && slot == 0 && !info.exists) continue;
            BuildRow(info, mainMenu);
        }

        if (mainMenu && existing == 0)
            subtitleText.text = "Aucune partie sauvegardée pour l'instant.";
    }

    void BuildRow(SaveSlotInfo info, bool mainMenu)
    {
        UITheme theme = UITheme.Current;
        var row = new GameObject("Slot_" + info.saveName, typeof(RectTransform), typeof(Image));
        row.transform.SetParent(listContent, false);
        var bg = row.GetComponent<Image>();
        UIThemeApplier.Card(bg, info.exists ? (info.saveName == SaveSlotInfo.QuicksaveName ? UIAccent.Info : UIAccent.Default) : (UIAccent?)null);
        if (!info.exists) bg.color = new Color(theme.cardColor.r, theme.cardColor.g, theme.cardColor.b, theme.cardColor.a * 0.5f);
        var le = row.AddComponent<LayoutElement>();
        le.minHeight = le.preferredHeight = RowHeight;

        // Buttons, right to left.
        float right = 18f;
        if (info.exists)
            right = AddRowButton(row.transform, "Supprimer", UIButtonKind.Secondary, right, 124f, () => AskDelete(info));
        if (!mainMenu)
            right = AddRowButton(row.transform, "Sauvegarder", info.exists ? UIButtonKind.Secondary : UIButtonKind.Primary, right, 150f, () => AskSave(info));
        if (info.exists)
            right = AddRowButton(row.transform, "Charger", UIButtonKind.Primary, right, 124f, () => AskLoad(info));

        // Credits column, just left of the buttons.
        if (info.exists && info.credits.HasValue)
        {
            var credits = theme.CreateText(row.transform, "Credits", UITextRole.Price);
            credits.alignment = TextAlignmentOptions.MidlineRight;
            credits.text = $"{info.credits.Value} cr";
            UIThemeApplier.Place(credits.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-right - 4f, 0f), new Vector2(110f, 30f));
            right += 118f;
        }

        // Texts: name / game time + place / real date.
        const float left = 22f;
        var name = theme.CreateText(row.transform, "Name", UITextRole.Heading);
        name.fontStyle = FontStyles.Bold;
        name.text = info.Title;
        if (!info.exists) name.color = theme.textMuted;
        UIThemeApplier.Place(name.rectTransform, new Vector2(0f, 1f), Vector2.one, new Vector2(0f, 1f),
            new Vector2(left, -12f), new Vector2(-(left + right), 28f));
        if (info.exists) MakeRenamable(name, info);

        var line2 = theme.CreateText(row.transform, "Details", info.exists ? UITextRole.Body : UITextRole.Small);
        line2.fontSize = theme.smallSize + 1f;
        line2.text = info.exists ? GameLine(info) : (mainMenu ? "Emplacement libre" : "Emplacement libre : sauvegardez ici la partie en cours.");
        if (info.exists) line2.color = theme.textPrimary;
        UIThemeApplier.Place(line2.rectTransform, new Vector2(0f, 1f), Vector2.one, new Vector2(0f, 1f),
            new Vector2(left, -44f), new Vector2(-(left + right), 22f));

        string multiplayer = info.MultiplayerLine; // null in solo: nothing more shown
        if (info.exists && (info.SavedAtText != null || multiplayer != null))
        {
            var line3 = theme.CreateText(row.transform, "SavedAt", UITextRole.Small);
            line3.text = info.SavedAtText != null ? "Sauvegardé le " + info.SavedAtText : "";
            if (multiplayer != null)
                line3.text += (line3.text.Length > 0 ? "   ·   " : "")
                    + $"<color=#{ColorUtility.ToHtmlStringRGB(theme.accentInfo)}><noparse>{multiplayer}</noparse></color>";
            line3.color = theme.textDisabled;
            UIThemeApplier.Place(line3.rectTransform, new Vector2(0f, 1f), Vector2.one, new Vector2(0f, 1f),
                new Vector2(left, -68f), new Vector2(-(left + right), 20f));
        }
    }

    /// <summary>Game time, last place, active quests (the real date has its own line).</summary>
    static string GameLine(SaveSlotInfo info)
    {
        var parts = new System.Collections.Generic.List<string>();
        if (info.gameTime != null) parts.Add(info.gameTime);
        if (info.place != null) parts.Add(info.place);
        if (info.activeQuests > 0) parts.Add(info.activeQuests > 1 ? $"{info.activeQuests} quêtes en cours" : "1 quête en cours");
        return parts.Count > 0 ? string.Join("   ·   ", parts) : "Partie sauvegardée";
    }

    float AddRowButton(Transform row, string label, UIButtonKind kind, float right, float width, UnityEngine.Events.UnityAction onClick)
    {
        Button b = UITheme.Current.CreateButton(row, label, kind);
        UIThemeApplier.Button(b, kind);
        UIThemeApplier.Place((RectTransform)b.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
            new Vector2(-right, 0f), new Vector2(width, ButtonHeight));
        b.onClick.AddListener(onClick);
        return right + width + 8f;
    }

    #endregion

    #region Actions

    void AskSave(SaveSlotInfo info)
    {
        if (!info.exists) { PerformSave(info.saveName); return; }
        UIConfirmPrompt.Show(card, "Écraser la sauvegarde ?",
            $"« {info.Title} »" + (info.SavedAtText != null ? $", sauvegardée le {info.SavedAtText}," : "") + " sera remplacée par la partie en cours.",
            "Écraser", () => PerformSave(info.saveName), destructive: true);
    }

    void AskLoad(SaveSlotInfo info)
    {
        if (IsMainMenu) { LoadFromMainMenu(info.saveName); return; }
        UIConfirmPrompt.Show(card, $"Charger « {info.Title} » ?",
            "La progression non sauvegardée de la partie en cours sera perdue.",
            "Charger", () => StartCoroutine(PerformLoad(info)));
    }

    void AskDelete(SaveSlotInfo info)
    {
        UIConfirmPrompt.Show(card, $"Supprimer « {info.Title} » ?",
            "Cette sauvegarde sera définitivement effacée.",
            "Supprimer", () =>
            {
                SaveGameManager.Instance.DeleteSave(info.saveName);
                Refresh();
                if (NotificationManager.Instance != null) NotificationManager.Instance.ShowInfo("Sauvegarde supprimée");
            }, destructive: true);
    }

    void LoadFromMainMenu(string saveName)
    {
        if (debugMode) Debug.Log($"[SaveSystem] Loading save from MainMenu: {saveName}");
        MainMenuManager mainMenu = FindFirstObjectByType<MainMenuManager>();
        if (mainMenu == null)
        {
            Debug.LogError("[SaveSystem] MainMenuManager not found!");
            return;
        }
        PlayerPrefs.SetString("LoadOnStart", saveName);
        PlayerPrefs.Save();
        mainMenu.StartCoroutine(mainMenu.LoadGameScene(false, saveName));
    }

    void PerformSave(string saveName)
    {
        SaveGameManager.Instance.SaveGame(saveName);
        if (NotificationManager.Instance != null)
            NotificationManager.Instance.ShowSuccess($"Partie sauvegardée : {SaveSlotInfo.Read(saveName).Title}");
        Refresh();
        StartCoroutine(CloseAfterDelay(0.5f));
    }

    /// <summary>In-game load: the themed loading screen covers the swap.</summary>
    IEnumerator PerformLoad(SaveSlotInfo info)
    {
        LoadingScreenUI.Show(info.Title, info.DetailsLine());
        LoadingScreenUI.SetProgress(0.5f, "Restauration de la partie...");
        yield return null; // let the screen draw before the (synchronous) load
        SaveGameManager.Instance.LoadGame(info.saveName);
        yield return null;
        CloseAllMenus();
        GamePause.ResetAll("save loaded");
        LoadingScreenUI.Hide();
        RestoreScope.ShowSummary($"Partie chargée : {info.Title}");
    }

    IEnumerator CloseAfterDelay(float delay)
    {
        yield return new WaitForSecondsRealtime(delay);
        CloseAllMenus();
        GamePause.ResetAll("save menu closed");
    }

    void OnCloseClicked()
    {
        UIConfirmPrompt.Close(card);
        if (IsMainMenu)
        {
            if (saveMenuPanel != null) saveMenuPanel.SetActive(false);
            MainMenuManager mainMenu = FindFirstObjectByType<MainMenuManager>();
            if (mainMenu != null) mainMenu.ShowMainMenu();
            else
            {
                GameObject mainMenuPanel = GameObject.Find("MainMenuPanel");
                if (mainMenuPanel != null) mainMenuPanel.SetActive(true);
            }
        }
        else if (UnifiedUIManager.Instance != null)
        {
            UnifiedUIManager.Instance.NavigateBack();
        }
        else
        {
            if (saveMenuPanel != null) saveMenuPanel.SetActive(false);
            GameObject pausePanel = GameObject.Find("PauseMenuPanel");
            if (pausePanel != null) pausePanel.SetActive(true);
        }
    }

    void CloseAllMenus()
    {
        if (UnifiedUIManager.Instance != null)
        {
            UnifiedUIManager.Instance.CloseAllPanels();
            return;
        }
        if (saveMenuPanel != null) saveMenuPanel.SetActive(false);
        GameObject pausePanel = GameObject.Find("PauseMenuPanel");
        if (pausePanel != null) pausePanel.SetActive(false);
        PauseMenuUI pauseMenu = FindFirstObjectByType<PauseMenuUI>();
        if (pauseMenu != null) pauseMenu.Resume();
    }

    #endregion

    #region Rename

    /// <summary>The name becomes a button: hover tint, click opens the edit field in place.</summary>
    void MakeRenamable(TextMeshProUGUI name, SaveSlotInfo info)
    {
        UITheme theme = UITheme.Current;
        name.raycastTarget = true;
        var button = name.gameObject.AddComponent<Button>();
        button.targetGraphic = name;
        var colors = button.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = theme.accentInfo;
        colors.pressedColor = theme.accentInfo;
        colors.selectedColor = Color.white;
        colors.colorMultiplier = 1f;
        colors.fadeDuration = theme.buttonFadeDuration;
        button.colors = colors;
        Navigation nav = button.navigation;
        nav.mode = Navigation.Mode.None;
        button.navigation = nav;
        button.onClick.AddListener(() => BeginRename(name, info));
    }

    void BeginRename(TextMeshProUGUI name, SaveSlotInfo info)
    {
        if (renameField != null || UIConfirmPrompt.IsOpen(card)) return;
        UITheme theme = UITheme.Current;

        renameField = CreateNameField(name.rectTransform.parent, theme);
        var rt = (RectTransform)renameField.transform;
        RectTransform src = name.rectTransform;
        rt.anchorMin = src.anchorMin;
        rt.anchorMax = src.anchorMax;
        rt.pivot = src.pivot;
        rt.anchoredPosition = src.anchoredPosition + new Vector2(-6f, 4f);
        rt.sizeDelta = new Vector2(src.sizeDelta.x + 12f, 36f); // same width as the name, a bit taller
        renameField.characterLimit = SaveSlotInfo.MaxNameLength;
        UIThemeApplier.InputField(renameField, UIAccent.Info, SaveSlotInfo.DisplayName(info.saveName));
        renameField.text = info.customName ?? "";
        name.gameObject.SetActive(false);

        renameClosing = false;
        string saveName = info.saveName;
        renameField.onSubmit.AddListener(_ => FinishRename(saveName, commit: true));
        renameField.onEndEdit.AddListener(_ =>
            FinishRename(saveName, commit: renameField != null && !renameField.wasCanceled)); // Échap = cancel, click elsewhere = keep

        UIInputUtils.CaptureKeyboard(this);
        renameField.gameObject.SetActive(true);
        renameField.Select();
        renameField.ActivateInputField();
    }

    void FinishRename(string saveName, bool commit)
    {
        if (renameField == null || renameClosing) return;
        renameClosing = true;
        string text = renameField.text;
        if (commit && SaveGameManager.Instance != null)
        {
            string clean = text == null ? "" : text.Trim();
            if (clean.Length > SaveSlotInfo.MaxNameLength) clean = clean.Substring(0, SaveSlotInfo.MaxNameLength);
            SaveGameManager.Instance.RenameSave(saveName, clean);
        }
        EndRename(commit: false);
        Refresh();
    }

    /// <summary>Removes the edit field and gives the keyboard back (the name text comes back with the next refresh).</summary>
    void EndRename(bool commit)
    {
        if (renameField == null) { UIInputUtils.ReleaseKeyboard(this); return; }
        TMP_InputField field = renameField;
        renameField = null;
        renameClosing = true;
        field.onSubmit.RemoveAllListeners();
        field.onEndEdit.RemoveAllListeners();
        Transform row = field.transform.parent;
        if (row != null)
        {
            Transform name = row.Find("Name");
            if (name != null) name.gameObject.SetActive(true);
        }
        Destroy(field.gameObject);
        UIInputUtils.ReleaseKeyboard(this);
    }

    /// <summary>Single-line TMP field built in code (inactive until configured).</summary>
    static TMP_InputField CreateNameField(Transform parent, UITheme theme)
    {
        var go = new GameObject("NameField", typeof(RectTransform), typeof(Image));
        go.SetActive(false);
        go.transform.SetParent(parent, false);

        var area = new GameObject("Text Area", typeof(RectTransform), typeof(RectMask2D));
        area.transform.SetParent(go.transform, false);
        var art = (RectTransform)area.transform;
        art.anchorMin = Vector2.zero;
        art.anchorMax = Vector2.one;
        art.offsetMin = new Vector2(10f, 2f);
        art.offsetMax = new Vector2(-10f, -2f);

        TextMeshProUGUI placeholder = theme.CreateText(art, "Placeholder", UITextRole.Body);
        UIThemeApplier.Stretch(placeholder.rectTransform);
        TextMeshProUGUI text = theme.CreateText(art, "Text", UITextRole.Body);
        UIThemeApplier.Stretch(text.rectTransform);
        text.textWrappingMode = TextWrappingModes.NoWrap;

        var field = go.AddComponent<TMP_InputField>();
        field.targetGraphic = go.GetComponent<Image>();
        field.textViewport = art;
        field.textComponent = text;
        field.placeholder = placeholder;
        field.lineType = TMP_InputField.LineType.SingleLine;
        field.restoreOriginalTextOnEscape = true;
        return field;
    }

    #endregion

    #region Layout

    void EnsureBuilt()
    {
        if (built || saveMenuPanel == null) return;
        built = true;
        UITheme theme = UITheme.Current;
        var panel = (RectTransform)saveMenuPanel.transform;

        // Legacy content (hand-placed rows, title, buttons) is replaced.
        foreach (Transform child in panel) child.gameObject.SetActive(false);
        if (saveSlotContainer != null) saveSlotContainer.gameObject.SetActive(false);
        if (closeButton != null) closeButton.gameObject.SetActive(false);

        // The panel itself becomes the dimmer behind the card.
        Image dim = saveMenuPanel.GetComponent<Image>();
        if (dim == null) dim = saveMenuPanel.AddComponent<Image>();
        dim.sprite = null;
        dim.type = Image.Type.Simple;
        dim.color = theme.dimmerColor;
        dim.raycastTarget = true;

        var cardGO = new GameObject("ThemedSaveMenu", typeof(RectTransform), typeof(Image));
        cardGO.transform.SetParent(panel, false);
        card = (RectTransform)cardGO.transform;
        UIThemeApplier.Place(card, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, CardSize);
        UIThemeApplier.Panel(cardGO.GetComponent<Image>(), UIAccent.Default, alpha: 1f);
        UIScreenFit.Apply(card, CardSize, 0.9f, 0.92f, capAtReferenceScale: true);

        titleText = theme.CreateText(card, "Title", UITextRole.Title);
        UIThemeApplier.Place(titleText.rectTransform, new Vector2(0f, 1f), Vector2.one, new Vector2(0f, 1f),
            new Vector2(Pad, -20f), new Vector2(-(2f * Pad + 160f), 40f));
        subtitleText = theme.CreateText(card, "Subtitle", UITextRole.Small);
        UIThemeApplier.Place(subtitleText.rectTransform, new Vector2(0f, 1f), Vector2.one, new Vector2(0f, 1f),
            new Vector2(Pad, -60f), new Vector2(-(2f * Pad + 160f), 22f));

        Button back = theme.CreateButton(card, IsMainMenu ? "Retour" : "Fermer", UIButtonKind.Secondary);
        UIThemeApplier.Button(back, UIButtonKind.Secondary);
        UIThemeApplier.Place((RectTransform)back.transform, Vector2.one, Vector2.one, Vector2.one,
            new Vector2(-Pad, -24f), new Vector2(140f, ButtonHeight));
        back.onClick.AddListener(OnCloseClicked);

        ScrollRect scroll = UIThemeApplier.CreateScrollList(card, "Slots", out listContent, theme.spacing);
        var listRT = (RectTransform)scroll.transform;
        listRT.anchorMin = Vector2.zero;
        listRT.anchorMax = Vector2.one;
        listRT.offsetMin = new Vector2(Pad, FooterHeight);
        listRT.offsetMax = new Vector2(-Pad + 8f, -HeaderHeight);

        var hint = theme.CreateText(card, "Hint", UITextRole.Small);
        InputHintText.Bind(hint, () => IsMainMenu
            ? GameInput.Pick("Cliquez sur un nom pour le renommer     Échap : retour", "A : choisir     B : retour")
            : GameInput.Pick("Cliquez sur un nom pour le renommer     F5 sauvegarde rapide, F9 chargement rapide     Échap : retour",
                             "A : choisir     Back + Start : sauvegarde rapide     B : retour"));
        hint.color = theme.textDisabled;
        UIThemeApplier.Place(hint.rectTransform, Vector2.zero, new Vector2(1f, 0f), Vector2.zero,
            new Vector2(Pad, 16f), new Vector2(-2f * Pad, 24f));
    }

    #endregion
}
