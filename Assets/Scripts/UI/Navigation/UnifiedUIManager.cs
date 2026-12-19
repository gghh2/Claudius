using UnityEngine;
using UnityEngine.UI;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Unified UI Manager - Central navigation system for all UI panels
/// Uses a stack-based navigation to handle ESCAPE properly
/// </summary>
public class UnifiedUIManager : MonoBehaviour
{
    #region Singleton
    private static UnifiedUIManager instance;
    private static int lastSearchFrame = -1;
    private static bool missingWarned;

    /// <summary>
    /// The manager of the Game scene. Absent in the MainMenu (it does not use it): null there,
    /// with a single warning per Play when it is missing outside the MainMenu.
    /// Callers that also run in the MainMenu use <see cref="Current"/> (silent).
    /// </summary>
    public static UnifiedUIManager Instance
    {
        get
        {
            UnifiedUIManager ui = Current;
            if (ui == null && !missingWarned && !SceneNames.IsMainMenuActive)
            {
                missingWarned = true;
                // DO NOT create a new empty instance: it must exist in the scene with proper references.
                Debug.LogWarning("[UnifiedUIManager] No instance found in scene! Make sure UnifiedUIManager exists in the Game scene.");
            }
            return ui;
        }
    }

    /// <summary>Silent variant of <see cref="Instance"/>: null when absent, the scene searched at most once per frame.</summary>
    public static UnifiedUIManager Current
    {
        get
        {
            if (instance == null && lastSearchFrame != Time.frameCount)
            {
                lastSearchFrame = Time.frameCount;
                instance = FindFirstObjectByType<UnifiedUIManager>();
            }
            return instance;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        instance = null;
        lastSearchFrame = -1;
        missingWarned = false;
    }
    #endregion

    #region UI Panel References
    [Header("UI Panel References")]
    [SerializeField] private GameObject mainMenuPanel;
    [SerializeField] private GameObject pauseMenuPanel;
    [SerializeField] private GameObject optionsPanel;
    [SerializeField] private GameObject saveMenuPanel;
    [SerializeField] private GameObject dialoguePanel;
    [SerializeField] private GameObject historyPanel;
    [SerializeField] private GameObject inventoryPanel;
    [SerializeField] private GameObject questJournalPanel;
    [SerializeField] private GameObject confirmDialog;
    [SerializeField] private GameObject notificationPanel;
    
    [Header("New Panels")]
    [SerializeField] private GameObject adventureJournalPanel;
    #endregion

    #region Layer Management
    [Header("Layer Configuration")]
    [SerializeField] private int baseUILayer = 0;
    [SerializeField] private int dialogueLayer = 10;
    [SerializeField] private int pauseMenuLayer = 20;
    [SerializeField] private int saveMenuLayer = 30;
    [SerializeField] private int confirmDialogLayer = 40;
    [SerializeField] private int notificationLayer = 50;
    #endregion

    #region Navigation State
    // Navigation stack to track panel history
    private Stack<string> navigationStack = new Stack<string>();
    
    // Special state to track if we're in game
    private const string GAME_STATE = "GAME";
    
    // Currently active panel
    private string currentPanel = GAME_STATE;

    /// <summary>True when a UI panel is open (i.e. not plain gameplay). Used by SmartCursorManager.</summary>
    public bool IsShowingPanel => currentPanel != GAME_STATE;

    /// <summary>Name of the current panel ("GAME" when none). Used by the bug report.</summary>
    public string CurrentPanelName => currentPanel;

    /// <summary>
    /// The panel is shown, or waits under panels opened over it (history, bug report F7...) and comes back with
    /// NavigateBack. Used by the dialogue: covered is not closed (F7 BUG-20261218-205322, lot mp_dialogue3).
    /// </summary>
    public bool IsOpenOrCovered(string panelName) => currentPanel == panelName || navigationStack.Contains(panelName);

    /// <summary>
    /// The current panel was opened straight from the game (stack = [GAME]): it can be swapped for
    /// another one by <see cref="SwitchTopLevelPanel"/> (tab bar, BUG-20261218-110846).
    /// </summary>
    public bool IsTopLevelPanel => currentPanel != GAME_STATE && navigationStack.Count == 1 && navigationStack.Peek() == GAME_STATE;

    /// <summary>A panel of that name is known and has its GameObject (scene panels, or runtime ones once registered).</summary>
    public bool HasPanel(string panelName) => panelConfigs.TryGetValue(panelName, out var config) && config.gameObject != null;

    /// <summary>The panel's GameObject, or null when unknown (the tab bar sits on its frame).</summary>
    public GameObject GetPanelObject(string panelName) => panelConfigs.TryGetValue(panelName, out var config) ? config.gameObject : null;

    // While a tab swaps panels: the closed one does not hand the game back (controls, pause) in between.
    private bool switchingPanels;

    /// <summary>
    /// Panels under which the player's status HUD stays shown (survival gauges, stamina, craft goal), above their veil
    /// and beside their frame (<see cref="StatusHudOverPanel"/>; BUG-20261217-213225, BUG-20261218-114946). The rest
    /// of the HUD still steps aside (<see cref="HudShouldHide"/>).
    /// </summary>
    static readonly HashSet<string> PanelsKeepingStatusHud = new HashSet<string>
    {
        // Every in-game panel keeps the player's status HUD (gauges, stamina, craft goal) beside its frame;
        // menus (pause, save, settings, bug report) still hide it.
        UnifiedUIPanelNames.Inventory,
        UnifiedUIPanelNames.Craft,
        UnifiedUIPanelNames.FaunaNotebook,
        UnifiedUIPanelNames.QuestJournal,
        UnifiedUIPanelNames.AdventureJournal,
        UnifiedUIPanelNames.WorldMap,
        UnifiedUIPanelNames.Dialogue,
        UnifiedUIPanelNames.DialogueHistory,
        UnifiedUIPanelNames.TimeSkip,
        UnifiedUIPanelNames.TimeLapse,
    };

    // Panel configurations
    private Dictionary<string, PanelConfig> panelConfigs = new Dictionary<string, PanelConfig>();
    
    // Class to store panel configuration
    private class PanelConfig
    {
        public GameObject gameObject;
        public int sortOrder;
        public bool blocksPause;
        public bool blocksGameplay;
        public bool blocksDirect;
        public bool allowsEscape = true;
        public bool blocksAllInput = false;
        public bool keepsStatusHud;
        public List<string> allowedTransitions = new List<string>();
        
        public PanelConfig(GameObject go, int order, bool blocksPause = false, bool blocksGameplay = true)
        {
            this.gameObject = go;
            this.sortOrder = order;
            this.blocksPause = blocksPause;
            this.blocksGameplay = blocksGameplay;
            this.blocksDirect = blocksGameplay;
        }
    }
    #endregion

    void Awake()
    {
        // instance == this: an earlier Awake already found this one through the getter, before
        // its own Awake; it must still be detached, kept across loads and initialised.
        if (instance == null || instance == this)
        {
            instance = this;
            if (transform.parent != null) transform.SetParent(null);
            DontDestroyOnLoad(gameObject);
            InitializePanels();
        }
        else if (instance != this)
        {
            // Cas save/load : l'ancienne instance persiste (DontDestroyOnLoad)
            // mais ses refs panels (scene-locaux) sont detruites. La nouvelle
            // instance vient de la scene fraichement chargee → on la promeut
            // et on detruit l'ancienne. Sinon UnifiedUIManager.NavigateTo
            // echoue avec "Panel GameObject is null for: Dialogue/PauseMenu".
            Destroy(instance.gameObject);
            instance = this;
            if (transform.parent != null) transform.SetParent(null);
            DontDestroyOnLoad(gameObject);
            InitializePanels();
        }
    }

    void InitializePanels()
    {
        // Configure all panels according to the navigation rules
        ConfigurePanel(UnifiedUIPanelNames.MainMenu, mainMenuPanel, baseUILayer, true, true,
            new[] { UnifiedUIPanelNames.Settings, UnifiedUIPanelNames.SaveMenu });
        
        // Special configuration for MainMenu - doesn't allow escape
        if (panelConfigs.ContainsKey(UnifiedUIPanelNames.MainMenu))
        {
            panelConfigs[UnifiedUIPanelNames.MainMenu].allowsEscape = false;
        }
            
        ConfigurePanel(UnifiedUIPanelNames.PauseMenu, pauseMenuPanel, pauseMenuLayer, false, true,
            new[] { UnifiedUIPanelNames.Settings, UnifiedUIPanelNames.SaveMenu });
            
        ConfigurePanel(UnifiedUIPanelNames.Settings, optionsPanel, pauseMenuLayer + 1, false, true,
            new[] { UnifiedUIPanelNames.PauseMenu, UnifiedUIPanelNames.CharacterEditor });
            
        ConfigurePanel(UnifiedUIPanelNames.SaveMenu, saveMenuPanel, saveMenuLayer, false, true,
            new[] { UnifiedUIPanelNames.PauseMenu });
            
        ConfigurePanel(UnifiedUIPanelNames.Dialogue, dialoguePanel, dialogueLayer, true, true,
            new[] { UnifiedUIPanelNames.DialogueHistory, GAME_STATE });
            
        ConfigurePanel(UnifiedUIPanelNames.DialogueHistory, historyPanel, dialogueLayer + 1, true, true,
            new[] { UnifiedUIPanelNames.Dialogue });
            
        ConfigurePanel(UnifiedUIPanelNames.QuestJournal, questJournalPanel, pauseMenuLayer, true, true,
            new[] { GAME_STATE });
            
        ConfigurePanel(UnifiedUIPanelNames.Inventory, inventoryPanel, pauseMenuLayer, true, true,
            new[] { GAME_STATE });
            
        // NEW: Adventure Journal configuration
        ConfigurePanel(UnifiedUIPanelNames.AdventureJournal, adventureJournalPanel, pauseMenuLayer, true, true,
            new[] { GAME_STATE });
            
        // Confirmation dialog special configuration
        var confirmConfig = ConfigurePanel(UnifiedUIPanelNames.Confirmation, confirmDialog, confirmDialogLayer, false, true);
        if (confirmConfig != null)
        {
            confirmConfig.allowsEscape = false;
            confirmConfig.blocksAllInput = true;
        }
        
        ConfigurePanel(UnifiedUIPanelNames.Notification, notificationPanel, notificationLayer, false, false);
        
        // Setup canvas sorting
        SetupCanvasSorting();
        
        // Start in game state
        navigationStack.Clear();
        currentPanel = GAME_STATE;
        
        // Hide all panels at start (they will be shown as needed)
        HideAllPanelsAtStart();
    }

    PanelConfig ConfigurePanel(string name, GameObject panel, int sortOrder, bool blocksPause, bool blocksGameplay, string[] allowedTransitions = null)
    {
        if (panel != null)
        {
            var config = new PanelConfig(panel, sortOrder, blocksPause, blocksGameplay);
            config.keepsStatusHud = PanelsKeepingStatusHud.Contains(name);
            if (allowedTransitions != null)
            {
                config.allowedTransitions.AddRange(allowedTransitions);
            }
            panelConfigs[name] = config;
            return config;
        }
        return null;
    }

    void SetupCanvasSorting()
    {
        foreach (var config in panelConfigs)
        {
            SetupPanelCanvas(config.Value.gameObject, config.Value.sortOrder);
        }
    }
    
    void HideAllPanelsAtStart()
    {
        // Check if we're in the MainMenu scene
        bool isMainMenuScene = SceneNames.IsMainMenuActive;
        
        foreach (var kvp in panelConfigs)
        {
            if (kvp.Value.gameObject != null)
            {
                // In MainMenu scene, only hide non-MainMenu panels
                // In Game scene, hide all panels
                if (!isMainMenuScene || kvp.Key != UnifiedUIPanelNames.MainMenu)
                {
                    kvp.Value.gameObject.SetActive(false);
                }
            }
        }
        
        // If we're in MainMenu scene, ensure MainMenu is visible and set as current
        if (isMainMenuScene && panelConfigs.ContainsKey(UnifiedUIPanelNames.MainMenu))
        {
            var mainMenuConfig = panelConfigs[UnifiedUIPanelNames.MainMenu];
            if (mainMenuConfig.gameObject != null)
            {
                mainMenuConfig.gameObject.SetActive(true);
                currentPanel = UnifiedUIPanelNames.MainMenu;
                navigationStack.Clear();
            }
        }
    }

    void SetupPanelCanvas(GameObject panel, int sortOrder)
    {
        if (panel == null) return;
        
        Canvas canvas = panel.GetComponent<Canvas>();
        if (canvas == null)
        {
            canvas = panel.AddComponent<Canvas>();
            panel.AddComponent<GraphicRaycaster>();
        }
        
        canvas.overrideSorting = true;
        canvas.sortingOrder = sortOrder;
    }

    void Update()
    {
        // DevConsole ouverte = jeu en pause totale, aucun raccourci ne passe.
        if (DevConsole.Instance != null && DevConsole.Instance.IsOpen) return;

        // A text edit owns the keyboard (save renaming): no Échap navigation, no shortcut.
        if (UIInputUtils.IsKeyboardCaptured) return;

        // Check if a modal dialog is blocking all input
        if (IsModalDialogOpen())
        {
            return;
        }
        
        // A reading page (ReaderPanel) is modal over the panel that opened it: it takes Échap and the
        // shortcuts, so the inventory behind does not close or react with it.
        if (ReaderPanel.OwnsEscape) return;
        // Same for the shop (own panel, over the dialogue or alone): Échap closes it only (BUG-20261215-223825).
        if (ShopUI.OwnsEscape) return;
        // Same for the quit / main menu confirmation: Échap or pad B is « Annuler », the pause stays.
        if (ConfirmationDialogManager.OwnsEscape) return;
        if (UIConfirmPrompt.OwnsEscape) return;   // save menu: overwrite / load / delete prompt

        // Handle ESCAPE key for navigation
        if (Input.GetKeyDown(KeyCode.Escape) || PadEscape())
        {
            HandleEscapeKey();
        }

        // Si l'utilisateur tape dans un InputField (dialogue IA notamment),
        // les raccourcis I/J/L ne doivent PAS se declencher en plus de la
        // frappe. ESC est traite avant pour rester disponible.
        if (UIInputUtils.IsTypingInInputField()) return;

        // Toggle: re-presser la touche du panneau actuellement ouvert le referme
        if (GameInput.Down(GameAction.QuestJournal, KeyCode.J) && currentPanel == UnifiedUIPanelNames.QuestJournal)
        {
            NavigateBack();
            return;
        }
        if (GameInput.Down(GameAction.Inventory, KeyCode.I) && currentPanel == UnifiedUIPanelNames.Inventory)
        {
            NavigateBack();
            return;
        }
        if (GameInput.Down(GameAction.AdventureJournal, KeyCode.L) && currentPanel == UnifiedUIPanelNames.AdventureJournal)
        {
            NavigateBack();
            return;
        }

        // Handle direct shortcuts ONLY from game state
        if (currentPanel == GAME_STATE && !IsAnyBlockingPanelOpen())
        {
            if (GameInput.Down(GameAction.QuestJournal, KeyCode.J))
            {
                NavigateTo(UnifiedUIPanelNames.QuestJournal);
            }
            else if (GameInput.Down(GameAction.Inventory, KeyCode.I))
            {
                NavigateTo(UnifiedUIPanelNames.Inventory);
            }
            // NEW: L for Adventure Journal
            else if (GameInput.Down(GameAction.AdventureJournal, KeyCode.L))
            {
                NavigateTo(UnifiedUIPanelNames.AdventureJournal);
            }
        }
    }

    #region Navigation Methods

    /// <summary>
    /// Navigate to a specific panel
    /// </summary>
    public void NavigateTo(string panelName)
    {
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.UI)) Debug.Log($"[UnifiedUIManager] NavigateTo called: {panelName}");

        // Block navigation if a modal dialog is open
        if (IsModalDialogOpen() && panelName != UnifiedUIPanelNames.Confirmation)
        {
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.UI)) Debug.Log("[UnifiedUIManager] Navigation blocked by modal dialog");
            return;
        }

        // Check if transition is allowed
        if (!IsTransitionAllowed(currentPanel, panelName))
        {
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.UI)) Debug.Log($"[UnifiedUIManager] Transition not allowed from {currentPanel} to {panelName}");
            return;
        }
        
        // Check if panel exists in config
        if (!panelConfigs.ContainsKey(panelName))
        {
            Debug.LogError($"[UnifiedUIManager] Panel not found in configs: {panelName}");
            return;
        }
        
        // Check if panel GameObject is assigned
        if (panelConfigs[panelName].gameObject == null)
        {
            Debug.LogError($"[UnifiedUIManager] Panel GameObject is null for: {panelName}");
            return;
        }
        
        // Special handling for notifications
        if (panelName == UnifiedUIPanelNames.Notification)
        {
            ShowPanel(panelName);
            return;
        }
        
        // Special handling for confirmation dialog
        if (panelName == UnifiedUIPanelNames.Confirmation)
        {
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.UI)) Debug.Log("[UnifiedUIManager] NavigateTo: Special handling for Confirmation dialog");
            ShowModalDialog(panelName);
            return;
        }
        
        // Push current state to stack (unless it's the same panel)
        if (currentPanel != panelName)
        {
            navigationStack.Push(currentPanel);
            
            // Hide current panel
            if (currentPanel != GAME_STATE)
            {
                HidePanel(currentPanel);
            }
            
            // Show new panel
            ShowPanel(panelName);
            currentPanel = panelName;
            
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.UI)) Debug.Log($"[UnifiedUIManager] Successfully navigated to: {panelName}");
        }
    }

    /// <summary>
    /// Navigate back to previous panel
    /// </summary>
    public void NavigateBack()
    {
        if (navigationStack.Count > 0)
        {
            // Hide current panel
            if (currentPanel != GAME_STATE)
            {
                HidePanel(currentPanel);
            }
            
            // Pop previous state
            string previousPanel = navigationStack.Pop();
            currentPanel = previousPanel;
            
            // Show previous panel (unless it's game state)
            if (previousPanel != GAME_STATE)
            {
                ShowPanel(previousPanel);
            }
            else
            {
                // Returning to game - ensure everything is restored
                GamePause.Release(this);
                EnablePlayerControl();
                // Le curseur est géré par SmartCursorManager (autorité unique).
            }
        }
    }

    /// <summary>
    /// Replaces the current top-level panel by the one <paramref name="openTarget"/> opens (its usual
    /// Open, which navigates from the game): the stack stays [GAME], the game is not resumed in between.
    /// If the target refuses to open, the previous panel comes back. False when nothing changed.
    /// </summary>
    public bool SwitchTopLevelPanel(System.Action openTarget)
    {
        if (openTarget == null || !IsTopLevelPanel || IsModalDialogOpen()) return false;
        string from = currentPanel;
        switchingPanels = true;
        try
        {
            navigationStack.Pop();
            currentPanel = GAME_STATE;
            HidePanel(from);
            openTarget();
        }
        finally
        {
            switchingPanels = false;
        }

        if (currentPanel != GAME_STATE) return currentPanel != from;
        // Refused (or no panel shown): back to where we were.
        navigationStack.Push(GAME_STATE);
        ShowPanel(from);
        currentPanel = from;
        return false;
    }

    int lastShowFrame = -1;

    /// <summary>
    /// Pad side of Échap: a quick Back from the game (pause), B or a quick Back in a panel. Not on the
    /// frame a panel opened (the B that talked to a PNJ does not close the dialogue it opened). The
    /// button is consumed: the B that closes a panel does not also interact in the game.
    /// </summary>
    bool PadEscape()
    {
        if (Time.frameCount == lastShowFrame) return false;
        if (currentPanel == GAME_STATE)
        {
            if (!GameInput.PadDown(GameAction.Pause)) return false;
            GameInput.Consume(PadButton.Back);
            return true;
        }
        return GameInput.PadMenuBackDown();
    }

    void HandleEscapeKey()
    {
        // Check if a modal dialog is blocking all input
        if (IsModalDialogOpen())
        {
            return;
        }
        
        // Check if current panel allows escape
        if (currentPanel != GAME_STATE && panelConfigs.ContainsKey(currentPanel))
        {
            var config = panelConfigs[currentPanel];
            if (config.allowsEscape)
            {
                NavigateBack();
            }
        }
        else if (currentPanel == GAME_STATE)
        {
            // From game, ESC opens pause menu (not main menu)
            NavigateTo(UnifiedUIPanelNames.PauseMenu);
        }
        // No action for ESC from MainMenu - it doesn't allow escape
    }

    bool IsTransitionAllowed(string from, string to)
    {
        // Always allow transition to game state
        if (to == GAME_STATE) return true;
        
        // Always allow transition from game state
        if (from == GAME_STATE) return true;

        // The bug report (F7) can be opened over any panel
        if (to == UnifiedUIPanelNames.BugReport) return true;
        
        // Check specific panel rules
        if (panelConfigs.ContainsKey(from))
        {
            var config = panelConfigs[from];
            // If no specific transitions defined, allow all
            if (config.allowedTransitions.Count == 0) return true;
            // Otherwise check if transition is in allowed list
            return config.allowedTransitions.Contains(to);
        }
        
        return true;
    }

    bool IsAnyBlockingPanelOpen()
    {
        return currentPanel != GAME_STATE && panelConfigs.ContainsKey(currentPanel) && panelConfigs[currentPanel].blocksDirect;
    }

    bool IsModalDialogOpen()
    {
        // DevConsole se comporte comme un modal qui bloque toute l'UI.
        if (DevConsole.Instance != null && DevConsole.Instance.IsOpen) return true;

        if (panelConfigs.ContainsKey(currentPanel))
        {
            return panelConfigs[currentPanel].blocksAllInput;
        }

        if (currentPanel == UnifiedUIPanelNames.Confirmation &&
            panelConfigs.ContainsKey(UnifiedUIPanelNames.Confirmation))
        {
            var confirmPanel = panelConfigs[UnifiedUIPanelNames.Confirmation];
            return confirmPanel.gameObject != null && confirmPanel.gameObject.activeSelf;
        }

        return false;
    }

    #endregion

    #region Panel Management

    void ShowPanel(string panelName)
    {
        if (panelConfigs.ContainsKey(panelName))
        {
            var config = panelConfigs[panelName];
            if (config.gameObject != null)
            {
                config.gameObject.SetActive(true);
                lastShowFrame = Time.frameCount;
                
                // Handle special cases
                if (config.blocksGameplay)
                {
                    DisablePlayerControl();
                    GamePause.Request(this, "panel " + panelName);
                }
            }
        }
    }

    void HidePanel(string panelName)
    {
        if (panelConfigs.ContainsKey(panelName))
        {
            var config = panelConfigs[panelName];
            if (config.gameObject != null)
            {
                config.gameObject.SetActive(false);

                // Tab switch: the next panel opens right away, the game stays paused.
                if (switchingPanels) return;
                
                // Check if we're returning to game state
                if (currentPanel == GAME_STATE)
                {
                    GamePause.Release(this);
                    EnablePlayerControl();
                }
                else if (config.blocksGameplay)
                {
                    // Check if any other blocking panel is still active
                    bool anyBlockingPanelActive = false;
                    foreach (var kvp in panelConfigs)
                    {
                        if (kvp.Key != panelName && kvp.Value.blocksGameplay && 
                            kvp.Value.gameObject != null && kvp.Value.gameObject.activeSelf)
                        {
                            anyBlockingPanelActive = true;
                            break;
                        }
                    }
                    
                    if (!anyBlockingPanelActive)
                    {
                        GamePause.Release(this);
                        EnablePlayerControl();
                    }
                }
            }
        }
    }

    void DisablePlayerControl()
    {
        var player = PlayerRegistry.Local;
        if (player != null)
        {
            player.EnableControls(false);
        }
        // Le curseur est géré par SmartCursorManager (autorité unique).
    }

    void EnablePlayerControl()
    {
        var player = PlayerRegistry.Local;
        if (player != null)
        {
            player.enabled = true;
            player.EnableControls(true);
            GamePause.Release(this);
        }
        // Le curseur est géré par SmartCursorManager (autorité unique).
    }

    void ShowModalDialog(string dialogName)
    {
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.UI)) Debug.Log($"[UnifiedUIManager] ShowModalDialog called for: {dialogName}");
        
        if (panelConfigs.ContainsKey(dialogName))
        {
            var config = panelConfigs[dialogName];
            if (config.gameObject != null)
            {
                if (GlobalDebugManager.IsDebugEnabled(DebugSystem.UI)) Debug.Log($"[UnifiedUIManager] Activating panel: {dialogName}");
                config.gameObject.SetActive(true);
                config.gameObject.transform.SetAsLastSibling();
                currentPanel = dialogName;
            }
            else
            {
                Debug.LogError($"[UnifiedUIManager] Panel GameObject is NULL for: {dialogName}");
            }
        }
        else
        {
            Debug.LogError($"[UnifiedUIManager] No config found for panel: {dialogName}");
        }
    }

    #endregion

    #region Public API

    /// <summary>
    /// Check if any UI is blocking gameplay
    /// </summary>
    public bool IsBlockingGameplay()
    {
        return currentPanel != GAME_STATE && panelConfigs.ContainsKey(currentPanel) && panelConfigs[currentPanel].blocksGameplay;
    }
    
    /// <summary>
    /// HUD widgets (credits, clock...) call this each frame to step aside while a
    /// gameplay-blocking panel covers the screen. <paramref name="keepDuringDialogue"/>:
    /// the dialogue panel only covers the bottom band, widgets elsewhere may stay.
    /// No scene lookup (and no warning) when the manager is absent, e.g. in the main menu.
    /// </summary>
    public static bool HudShouldHide(bool keepDuringDialogue)
    {
        var ui = instance;
        if (ui == null || !ui.IsBlockingGameplay()) return false;
        return !(keepDuringDialogue && ui.currentPanel == UnifiedUIPanelNames.Dialogue);
    }

    /// <summary>
    /// The current panel keeps the player's status HUD (<see cref="PanelsKeepingStatusHud"/>) and is shown:
    /// its GameObject (the HUD stays beside its frame) and its sorting order (the HUD goes above it).
    /// No scene lookup when the manager is absent.
    /// </summary>
    public static bool TryGetStatusHudPanel(out GameObject panel, out int sortOrder)
    {
        panel = null;
        sortOrder = 0;
        var ui = instance;
        if (ui == null || !ui.panelConfigs.TryGetValue(ui.currentPanel, out var config) || !config.keepsStatusHud) return false;
        if (config.gameObject == null || !config.gameObject.activeInHierarchy) return false;
        panel = config.gameObject;
        sortOrder = config.sortOrder;
        return true;
    }

    /// <summary>
    /// Check if input is currently blocked by a modal dialog
    /// </summary>
    public bool IsInputBlocked()
    {
        return IsModalDialogOpen();
    }
    
    /// <summary>
    /// Close all panels
    /// </summary>
    public void CloseAllPanels()
    {
        foreach (var config in panelConfigs.Values)
        {
            if (config.gameObject != null)
            {
                config.gameObject.SetActive(false);
            }
        }
        
        navigationStack.Clear();
        currentPanel = GAME_STATE;
        
        GamePause.Release(this);
        EnablePlayerControl();
    }

    /// <summary>
    /// Register a panel built at runtime (not wired in the scene), e.g. the
    /// bug report modal. Idempotent. It blocks gameplay, closes with ESC and
    /// can only go back (no transition to other panels).
    /// </summary>
    public void RegisterRuntimePanel(string panelName, GameObject panel, int sortOrder)
    {
        if (panel == null) return;
        if (panelConfigs.TryGetValue(panelName, out var existing) && existing.gameObject == panel) return;

        ConfigurePanel(panelName, panel, sortOrder, false, true, new[] { GAME_STATE });
        SetupPanelCanvas(panel, sortOrder);
    }

    /// <summary>
    /// Fix all panel layers
    /// </summary>
    [ContextMenu("Fix All Panel Layers")]
    public void FixAllPanelLayers()
    {
        SetupCanvasSorting();
    }

    #endregion
}

/// <summary>
/// Panel names for the unified system
/// </summary>
public static class UnifiedUIPanelNames
{
    public const string MainMenu = "MainMenu";
    public const string Inventory = "Inventory";
    public const string QuestJournal = "QuestJournal";
    public const string AdventureJournal = "AdventureJournal";
    public const string Dialogue = "Dialogue";
    public const string DialogueHistory = "DialogueHistory";
    public const string PauseMenu = "PauseMenu";
    public const string SaveMenu = "SaveMenu";
    public const string Settings = "Settings";
    public const string AudioSettings = "AudioSettings";
    public const string Confirmation = "Confirmation";
    public const string Notification = "Notification";
    public const string BugReport = "BugReport";
    public const string FaunaNotebook = "FaunaNotebook";
    public const string WorldMap = "WorldMap";
    public const string TimeSkip = "TimeSkip";     // TimeSkipPanel chooser (H)
    public const string TimeLapse = "TimeLapse";   // TimeSkipPanel overlay while the hours go by
    public const string Craft = "Craft";           // CraftPanel (P)
    public const string CharacterEditor = "CharacterEditor";   // Options > Personnage (CharacterCreatorScreen in game)
}
