using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using TMPro;
using System.Collections;

/// <summary>
/// Main menu manager - Handles the main menu scene
/// </summary>
public class MainMenuManager : MonoBehaviour
{
    [Header("UI References")]
    [SerializeField] private Button newGameButton;
    [SerializeField] private Button continueButton;
    [SerializeField] private Button loadGameButton;
    [SerializeField] private Button optionsButton;
    [SerializeField] private Button creditsButton;
    [SerializeField] private Button quitButton;
    
    [Header("Panels")]
    [SerializeField] private GameObject mainMenuPanel;
    [SerializeField] private GameObject loadGamePanel;
    [SerializeField] private GameObject optionsPanel;
    [SerializeField] private GameObject creditsPanel;
    
    [Header("Loading Screen")]
    [SerializeField] private GameObject loadingScreen;
    [SerializeField] private Slider loadingBar;
    [SerializeField] private TextMeshProUGUI loadingText;
    
    [Header("Settings")]
    [SerializeField] private string gameSceneName = "Game";
    [SerializeField] private float artificialLoadDelay = 0.5f;
    
    // Audio
    private AudioSource audioSource;
    
    void Start()
    {
        // Setup audio
        audioSource = GetComponent<AudioSource>();
        if (audioSource == null)
        {
            audioSource = gameObject.AddComponent<AudioSource>();
        }
        
        // Setup buttons
        SetupButtons();

        // Themed options page (same screen as the pause menu options); « Retour » / Échap.
        OptionsScreen.Attach(optionsPanel, ShowMainMenu, handleEscape: true);
        
        // Check if continue is available - with delay to ensure SaveGameManager is ready
        StartCoroutine(UpdateContinueButtonDelayed());
        
        // Ensure we're at normal time scale
        Time.timeScale = 1f;
        
        // Hide loading screen
        if (loadingScreen != null)
            loadingScreen.SetActive(false);
        
        // Show main menu
        ShowMainMenu();
        
        // Play menu music if configured
        if (MusicManager.Instance != null)
        {
            //MusicManager.Instance.PlayMenuMusic();
        }
    }
    
    IEnumerator UpdateContinueButtonDelayed()
    {
        // Wait a frame to ensure SaveGameManager is initialized
        yield return null;
        
        // Try multiple times in case SaveGameManager takes time to initialize
        for (int i = 0; i < 5; i++)
        {
            UpdateContinueButton();
            
            // If we found saves, stop trying
            if (continueButton != null && continueButton.interactable)
                break;
                
            yield return new WaitForSeconds(0.1f);
        }
    }
    
    void SetupButtons()
    {
        // New Game
        if (newGameButton != null)
            newGameButton.onClick.AddListener(StartNewGame);
        
        // Continue
        if (continueButton != null)
            continueButton.onClick.AddListener(ContinueGame);
        
        // Load Game
        if (loadGameButton != null)
            loadGameButton.onClick.AddListener(ShowLoadGameMenu);
        
        // Options
        if (optionsButton != null)
            optionsButton.onClick.AddListener(ShowOptions);
        
        // Credits
        if (creditsButton != null)
            creditsButton.onClick.AddListener(ShowCredits);
        
        // Quit
        if (quitButton != null)
            quitButton.onClick.AddListener(QuitGame);
    }
    
    void UpdateContinueButton()
    {
        if (continueButton == null) return;
        
        // Check if we have any save
        bool hasSave = false;
        if (SaveGameManager.Instance != null)
        {
            string[] saves = SaveGameManager.Instance.GetAllSaves();
            hasSave = saves != null && saves.Length > 0;
        }
        
        continueButton.interactable = hasSave;
        
        // Optional: Change text color to indicate disabled state
        TextMeshProUGUI buttonText = continueButton.GetComponentInChildren<TextMeshProUGUI>();
        if (buttonText != null)
        {
            // Use custom colors: #323232 when active, #C3C3C3 when disabled
            buttonText.color = hasSave ? new Color32(0x32, 0x32, 0x32, 0xFF) : new Color32(0xC3, 0xC3, 0xC3, 0xFF);
        }
    }
    
    void StartNewGame()
    {
        PlayClickSound();
        
        // Optional: Show confirmation if save exists
        if (SaveGameManager.Instance != null && SaveGameManager.Instance.GetAllSaves().Length > 0)
        {
            // You could show a confirmation dialog here
            // For now, just start new game
        }
        
        // NOTE: We do NOT clear LastLoadedSave here anymore
        // It will only be updated when the player actually saves or loads a game
        // This way, if they quit without saving, Continue still works with their last save
        
        // Use SceneLoader for reliable loading
        StartCoroutine(LoadGameScene(true));
    }
    
    void ContinueGame()
    {
        PlayClickSound();
        
        if (SaveGameManager.Instance != null)
        {
            // Get all saves
            string[] saves = SaveGameManager.Instance.GetAllSaves();
            if (saves.Length > 0)
            {
                string saveToLoad = null;
                
                // First, check if we have a "last loaded save" preference
                string lastLoadedSave = PlayerPrefs.GetString("LastLoadedSave", "");
                if (!string.IsNullOrEmpty(lastLoadedSave))
                {
                    // Verify this save still exists
                    foreach (string save in saves)
                    {
                        if (save == lastLoadedSave)
                        {
                            saveToLoad = lastLoadedSave;
                            Debug.Log($"[MainMenu] Continue will load last used save: {saveToLoad}");
                            break;
                        }
                    }
                }
                
                // If no last loaded save or it doesn't exist, find the most recent
                if (string.IsNullOrEmpty(saveToLoad))
                {
                    saveToLoad = FindMostRecentSave(saves);
                    Debug.Log($"[MainMenu] Continue will load most recent save: {saveToLoad}");
                }
                
                // Start loading the game scene
                StartCoroutine(LoadGameScene(false, saveToLoad));
            }
        }
    }
    
    string FindMostRecentSave(string[] saves)
    {
        if (saves.Length == 1)
            return saves[0];
            
        string mostRecent = saves[0];
        System.DateTime mostRecentTime = System.DateTime.MinValue;
        
        foreach (string save in saves)
        {
            // Try to get the save file info from SaveGameManager
            var saveTime = SaveGameManager.Instance.GetSaveDateTime(save);
            if (saveTime > mostRecentTime)
            {
                mostRecentTime = saveTime;
                mostRecent = save;
            }
        }
        
        // Fallback: if we can't get dates, use the highest numbered save
        if (mostRecentTime == System.DateTime.MinValue)
        {
            // Extract numbers and find highest
            int highestNum = -1;
            foreach (string save in saves)
            {
                string numStr = save.Replace("save_", "");
                if (int.TryParse(numStr, out int num))
                {
                    if (num > highestNum)
                    {
                        highestNum = num;
                        mostRecent = save;
                    }
                }
            }
        }
        
        return mostRecent;
    }
    
    void ShowLoadGameMenu()
    {
        PlayClickSound();
        
        if (loadGamePanel != null)
        {
            mainMenuPanel.SetActive(false);
            loadGamePanel.SetActive(true);
            
            // Setup back button if it exists
            SetupLoadGamePanelBackButton();
            
            // The SaveSystemUI or SimpleSaveGameUI should handle the rest
        }
    }
    
    void SetupLoadGamePanelBackButton()
    {
        // Look for a back button in the LoadGamePanel
        Button[] buttons = loadGamePanel.GetComponentsInChildren<Button>();
        foreach (Button btn in buttons)
        {
            if (btn.name.ToLower().Contains("back") || btn.name.ToLower().Contains("retour") || 
                btn.name.ToLower().Contains("close") || btn.name.ToLower().Contains("fermer"))
            {
                // Remove any existing listeners
                btn.onClick.RemoveAllListeners();
                // Add our simple back action
                btn.onClick.AddListener(ShowMainMenu);
            }
        }
    }
    
    void ShowOptions()
    {
        PlayClickSound();
        
        if (optionsPanel != null)
        {
            mainMenuPanel.SetActive(false);
            optionsPanel.SetActive(true); // OptionsScreen owns its « Retour » button
        }
    }
    
    void ShowCredits()
    {
        PlayClickSound();
        
        if (creditsPanel != null)
        {
            mainMenuPanel.SetActive(false);
            creditsPanel.SetActive(true);
            SetupBackButton(creditsPanel);
        }
    }
    
    void SetupBackButton(GameObject panel)
    {
        // Generic method to setup back buttons
        Button[] buttons = panel.GetComponentsInChildren<Button>();
        foreach (Button btn in buttons)
        {
            if (btn.name.ToLower().Contains("back") || btn.name.ToLower().Contains("retour") || 
                btn.name.ToLower().Contains("close") || btn.name.ToLower().Contains("fermer"))
            {
                btn.onClick.RemoveAllListeners();
                btn.onClick.AddListener(ShowMainMenu);
                Debug.Log($"[MainMenu] Back button '{btn.name}' configured");
            }
        }
    }
    
    public void ShowMainMenu()
    {
        PlayClickSound();
        
        if (mainMenuPanel != null)
            mainMenuPanel.SetActive(true);
        
        if (loadGamePanel != null)
            loadGamePanel.SetActive(false);
        
        if (optionsPanel != null)
            optionsPanel.SetActive(false);
        
        if (creditsPanel != null)
            creditsPanel.SetActive(false);
    }

    public void LoadGameWithSave(string saveName)
	{
	    Debug.Log($"[MainMenu] LoadGameWithSave called with: {saveName}");
	    StartCoroutine(LoadGameScene(false, saveName));
	}
    
    void QuitGame()
    {
        PlayClickSound();
        
	#if UNITY_EDITOR
	        UnityEditor.EditorApplication.isPlaying = false;
	#else
	        Application.Quit();
	#endif
	    }
    
    public IEnumerator LoadGameScene(bool isNewGame, string saveToLoad = null)
    {
        // Ensure this GameObject stays active during loading
        gameObject.SetActive(true);
        
        // CRITICAL: Store save info BEFORE any yields to prevent coroutine interruption issues
        if (!isNewGame && !string.IsNullOrEmpty(saveToLoad))
        {
            PlayerPrefs.SetString("LoadOnStart", saveToLoad);
        }
        else
        {
            PlayerPrefs.DeleteKey("LoadOnStart");
        }
        PlayerPrefs.SetString("PreviousScene", "MainMenu");
        PlayerPrefs.Save();
        
        // Hide all panels
        if (mainMenuPanel != null)
            mainMenuPanel.SetActive(false);
        if (loadGamePanel != null)
            loadGamePanel.SetActive(false);
        if (optionsPanel != null)
            optionsPanel.SetActive(false);
        if (creditsPanel != null)
            creditsPanel.SetActive(false);
            
        // Themed loading screen (persists into the Game scene; GameLoadingManager
        // hides it once the save is applied). The scene's legacy LoadingScreen stays hidden.
        if (loadingScreen != null)
            loadingScreen.SetActive(false);
        if (loadingBar != null)
            loadingBar.value = 0f;
        if (loadingText != null)
            loadingText.text = "";
        if (isNewGame || string.IsNullOrEmpty(saveToLoad))
        {
            LoadingScreenUI.Show("Nouvelle partie", "Arrivée à la colonie");
            ControlsHintUI.Show();
        }
        else
        {
            SaveSlotInfo slot = SaveSlotInfo.Read(saveToLoad);
            LoadingScreenUI.Show(slot.Title, slot.DetailsLine());
        }
        
        // Small delay for UI feedback
        yield return new WaitForSecondsRealtime(0.1f);
        
        // Start async loading
        AsyncOperation asyncLoad = SceneManager.LoadSceneAsync(gameSceneName);
        if (asyncLoad == null)
        {
            Debug.LogError($"[MainMenu] Failed to load scene: {gameSceneName}");
            yield break;
        }

        asyncLoad.allowSceneActivation = false;
        
        // Update loading bar
        float timer = 0f;
        while (!asyncLoad.isDone)
        {
            timer += Time.unscaledDeltaTime;
            float progress = Mathf.Clamp01(asyncLoad.progress / 0.9f);

            // The last part of the bar is kept for the Game scene start-up (see LoadingScreenUI).
            LoadingScreenUI.SetProgress(progress * 0.85f, $"Chargement du monde...  {(progress * 100f):F0} %");
            
            // Allow scene activation when ready
            if (asyncLoad.progress >= 0.9f)
            {
                // Add artificial delay if desired
                if (artificialLoadDelay > 0)
                {
                    yield return new WaitForSecondsRealtime(artificialLoadDelay);
                }
                
                asyncLoad.allowSceneActivation = true;
            }
            
            // Safety timeout
            if (timer > 30f)
            {
                Debug.LogError("[MainMenu] Loading timeout!");
                asyncLoad.allowSceneActivation = true;
                break;
            }
            
            yield return null;
        }
    }
    
    void PlayClickSound()
    {
        if (SoundEffectsManager.Instance != null)
        {
            SoundEffectsManager.Instance.PlaySound("UI_Click");
        }
    }
}
