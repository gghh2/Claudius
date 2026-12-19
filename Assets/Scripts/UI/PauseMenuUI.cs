using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections;

/// <summary>
/// Pause menu UI controller
/// Handles in-game pause functionality
/// Look and layout: <see cref="PauseMenuColumn"/> (same style as the main menu, lot menu_pause); the keyboard
/// shortcuts shown on its buttons are read here (<see cref="Update"/>).
/// </summary>
public class PauseMenuUI : MonoBehaviour
{
    [Header("UI References")]
    [SerializeField] private GameObject pauseMenuPanel;
    [SerializeField] private GameObject menuContainer;
    
    [Header("Pause Menu Buttons")]
    [SerializeField] private Button resumeButton;
    [SerializeField] private Button respawnButton;
    [SerializeField] private Button saveLoadButton;
    [SerializeField] private Button optionsButton;
    [SerializeField] private Button mainMenuButton;
    [SerializeField] private Button quitButton;
    
    [Header("Options Panel")]
    [Tooltip("Options panel from the scene: its content is rebuilt at runtime by OptionsScreen " +
        "(audio, display, debug). The legacy sliders and toggles of the panel are hidden.")]
    [SerializeField] private GameObject optionsPanel;
    [SerializeField] private Button backFromOptionsButton;
    
    [Header("Debug Controls")]
    [Tooltip("Adds a « Débogage » section (jump height, move speed) to the options screen.")]
    [SerializeField] private bool showDebugControls = false;
    
    // Private variables
    private GameObject player;
    private PlayerControllerCC playerController;
    private Button unstuckButton;

    void Start()
    {
        // Find player
        player = PlayerRegistry.LocalObject;
        if (player != null)
        {
            playerController = player.GetComponent<PlayerControllerCC>();
        }
        
        SetupUI();
        // Labels (« Reprendre »...), order, style and the shortcut letters shown at the right with the keyboard.
        PauseMenuColumn.Attach(pauseMenuPanel, resumeButton, saveLoadButton, optionsButton, unstuckButton,
            respawnButton, mainMenuButton, quitButton);
        
        // Hide panels at start
        if (pauseMenuPanel != null)
            pauseMenuPanel.SetActive(false);
        
        if (optionsPanel != null)
            optionsPanel.SetActive(false);
        
        // Saved volumes, once the audio managers are up.
        if (gameObject.activeInHierarchy) StartCoroutine(ApplyAudioVolumesDelayed());
        else GameSettings.ApplySavedVolumes();
    }
    
    void SetupUI()
    {
        // Setup pause menu buttons
        if (resumeButton != null)
            resumeButton.onClick.AddListener(Resume);
            
        if (respawnButton != null)
            respawnButton.onClick.AddListener(ResetPlayerPosition);

        AddUnstuckButton();

        if (saveLoadButton != null)
            saveLoadButton.onClick.AddListener(ShowSaveMenu);
            
        if (optionsButton != null)
            optionsButton.onClick.AddListener(ShowOptions);
            
        if (mainMenuButton != null)
            mainMenuButton.onClick.AddListener(ReturnToMainMenu);
            
        if (quitButton != null)
            quitButton.onClick.AddListener(QuitGame);
        
        // Themed options screen (replaces the legacy sliders of the panel).
        // « Retour » = same as Échap: back to the pause menu.
        OptionsScreen.Attach(optionsPanel,
            () => { if (UnifiedUIManager.Instance != null) UnifiedUIManager.Instance.NavigateBack(); },
            handleEscape: false,
            debugTarget: showDebugControls ? playerController : null);
    }
    
    void Update()
    {
        // SIMPLE CHECK: Shortcuts work ONLY when pause menu panel is visible
        // This prevents shortcuts from working during dialogues or other UI states
        if (pauseMenuPanel != null && pauseMenuPanel.activeInHierarchy)
        {
            // C - Continue/Resume
            if (Input.GetKeyDown(KeyCode.C))
            {
                Resume();
            }
            // R - Respawn
            else if (Input.GetKeyDown(KeyCode.R))
            {
                ResetPlayerPosition();
            }
            // U - Se débloquer (not D: a move key on AZERTY)
            else if (Input.GetKeyDown(KeyCode.U))
            {
                Unstick();
            }
            // O - Options (only if not already in options)
            else if (Input.GetKeyDown(KeyCode.O) && (optionsPanel == null || !optionsPanel.activeSelf))
            {
                ShowOptions();
            }
            // Q - Quit
            else if (Input.GetKeyDown(KeyCode.Q))
            {
                QuitGame();
            }
        }
    }
    
    // Player input while the pause menu is open: owned by UnifiedUIManager alone
    // (PauseMenu panel has blocksGameplay = true -> EnableControls(false) / GamePause request,
    // restored when returning to the game).
    //
    // This component used to toggle PlayerControllerCC.enabled from its own
    // OnEnable / OnDisable. But it lives on the always-active "UI" root, not on
    // the pause panel: OnEnable ran at scene load (isPaused = true with no menu),
    // and any later disable + enable of the component (script reload in Play
    // mode, "UI" root toggled) ran OnDisable then OnEnable -> controller
    // disabled with no panel open and the player stuck. Removed on purpose.

    public void Resume()
    {
        // Use UnifiedUIManager for navigation
        if (UnifiedUIManager.Instance != null)
        {
            UnifiedUIManager.Instance.NavigateBack();
        }
        // Resume du temps in-game (la vraie action utilisateur, par opposition
        // à OnPauseMenuClosed qui peut être déclenché par le scene-load).
        GameClock.Instance?.Resume();
    }
    
    void ShowSaveMenu()
    {
        Debug.Log("[PauseMenu] ShowSaveMenu called");
        
        if (UnifiedUIManager.Instance != null)
        {
            Debug.Log("[PauseMenu] UnifiedUIManager found, navigating to SaveMenu");
            UnifiedUIManager.Instance.NavigateTo(UnifiedUIPanelNames.SaveMenu);
        }
        else
        {
            Debug.LogError("[PauseMenu] UnifiedUIManager.Instance is null!");
        }
    }
    
    void ResetPlayerPosition()
    {
        if (player != null)
        {
            // Point de départ de la scène, ou position de la dernière sauvegarde chargée.
            PlayerRespawn.TeleportToSpawn(player);
            Resume();
        }
    }
    
    /// <summary>
    /// « Se débloquer » (BUG-20261214-194540): a copy of the respawn button, right under it, built
    /// at runtime (the scene is untouched). The buttons' container grows by one row.
    /// </summary>
    void AddUnstuckButton()
    {
        if (respawnButton == null || unstuckButton != null) return;
        Transform row = respawnButton.transform;
        unstuckButton = Instantiate(respawnButton, row.parent, false);
        unstuckButton.name = "UnstuckButton";
        unstuckButton.onClick.RemoveAllListeners(); // persistent listeners of the copy stay off
        for (int i = 0; i < unstuckButton.onClick.GetPersistentEventCount(); i++)
            unstuckButton.onClick.SetPersistentListenerState(i, UnityEngine.Events.UnityEventCallState.Off);
        unstuckButton.onClick.AddListener(Unstick);
        unstuckButton.transform.SetSiblingIndex(row.GetSiblingIndex() + 1);
        TMP_Text tmp = unstuckButton.GetComponentInChildren<TMP_Text>(true);
        if (tmp != null) tmp.text = "Se débloquer (U)";
        else
        {
            Text text = unstuckButton.GetComponentInChildren<Text>(true);
            if (text != null) text.text = "Se débloquer (U)";
        }

        // One more row: the vertical layout would squeeze every button otherwise.
        RectTransform container = row.parent as RectTransform;
        RectTransform rowRect = row as RectTransform;
        if (container != null && rowRect != null)
        {
            var layout = container.GetComponent<VerticalLayoutGroup>();
            float spacing = layout != null ? layout.spacing : 0f;
            container.sizeDelta += new Vector2(0f, rowRect.rect.height + spacing);
        }
    }

    void Unstick()
    {
        string refused = PlayerUnstuck.TryUnstick(PlayerRegistry.LocalIdentity);
        if (refused == null)
        {
            Resume();
            if (NotificationManager.Instance != null) NotificationManager.Instance.ShowInfo("Débloqué.", 2f);
            return;
        }
        if (NotificationManager.Instance != null) NotificationManager.Instance.ShowWarning(refused, 3f);
    }

    IEnumerator ApplyAudioVolumesDelayed()
    {
        yield return new WaitForSeconds(0.5f);
        GameSettings.ApplySavedVolumes();
    }
    
    // (la gestion du curseur est entièrement déléguée à SmartCursorManager)
    
    void ShowOptions()
    {
        if (UnifiedUIManager.Instance != null)
        {
            UnifiedUIManager.Instance.NavigateTo(UnifiedUIPanelNames.Settings);
        }
    }
    
    void ReturnToMainMenu()
    {
        // Show confirmation dialog
        if (ConfirmationDialogManager.Instance != null)
        {
            ConfirmationDialogManager.Instance.ShowDialog(
                "Retourner au menu principal ? Toute progression non sauvegardée sera perdue.",
                () => {
                    // Close pause menu
                    Resume();

                    // Clean up the game session
                    CleanupGameSession();

                    // Return to main menu
                    SceneNavigationManager.ReturnToMainMenu();
                },
                null,
                "Menu principal",
                "Menu principal",
                "Annuler");
        }
    }
    
    void CleanupGameSession()
    {
        // Stop all music
        MusicManager musicManager = FindFirstObjectByType<MusicManager>();
        if (musicManager != null)
        {
            musicManager.StopMusic();
        }
        
        // Stop all sound effects
        SoundEffectsManager sfxManager = FindFirstObjectByType<SoundEffectsManager>();
        if (sfxManager != null)
        {
            sfxManager.StopAllSounds();
        }
        
        // Stop footsteps
        FootstepSystem footsteps = FindFirstObjectByType<FootstepSystem>();
        if (footsteps != null)
        {
            footsteps.enabled = false;
        }
        
        // Optionally clear quests and other game state
        // This depends on if you want to reset everything or keep progress
        // QuestManager.Instance?.ClearAllQuests();
        // QuestJournal.Instance?.ClearAllQuests();
    }
    
    void QuitGame()
    {
        // Demande confirmation — toute progression non sauvegardée sera perdue.
        if (ConfirmationDialogManager.Instance != null)
        {
            ConfirmationDialogManager.Instance.ShowDialog(
                "Quitter le jeu ? Toute progression non sauvegardée sera perdue.",
                PerformQuit,
                null,
                "Quitter le jeu",
                "Quitter",
                "Annuler");
        }
        else
        {
            // Pas de dialogue disponible : quitte directement.
            PerformQuit();
        }
    }

    void PerformQuit()
    {
        #if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
        #else
            Application.Quit();
        #endif
    }
    
    void OnDestroy()
    {
        GamePause.ResetAll("pause menu destroyed");
        
        if (resumeButton != null)
            resumeButton.onClick.RemoveListener(Resume);
            
        if (respawnButton != null)
            respawnButton.onClick.RemoveListener(ResetPlayerPosition);
            
        if (saveLoadButton != null)
            saveLoadButton.onClick.RemoveListener(ShowSaveMenu);
            
        if (optionsButton != null)
            optionsButton.onClick.RemoveListener(ShowOptions);
            
        if (mainMenuButton != null)
            mainMenuButton.onClick.RemoveListener(ReturnToMainMenu);
            
        if (quitButton != null)
            quitButton.onClick.RemoveListener(QuitGame);

    }
}
