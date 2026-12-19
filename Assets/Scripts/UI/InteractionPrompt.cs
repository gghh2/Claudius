using UnityEngine;
using TMPro;

/// <summary>
/// A prompt target that says itself where its prompt goes (above its own position), instead of the shared
/// <see cref="InteractionPrompt.offset"/>: e.g. the lianas of a trunk, prompt at hand height (BUG-20261218-104841).
/// </summary>
public interface IPromptOffset
{
    bool TryGetPromptOffset(out Vector3 offset);
}

/// <summary>
/// Displays interaction prompts above interactable objects
/// </summary>
public class InteractionPrompt : MonoBehaviour
{
    private static InteractionPrompt instance;
    
    [Header("UI Settings")]
    public GameObject promptPrefab;
    public Vector3 offset = new Vector3(0, 2f, 0);
    public float fadeSpeed = 5f;
    
    private GameObject currentPrompt;
    private TextMeshProUGUI promptText;
    private CanvasGroup canvasGroup;
    private Transform target;
    private Transform lastCaller; // Track who called Show last
    private bool screenFixed;     // prompt about the player himself: fixed on screen, no world anchor
    private IPromptOffset targetOffset; // the target places its own prompt (IPromptOffset), else offset

    // Screen point (fraction of the screen) of the prompts anchored on the player.
    static readonly Vector2 PlayerPromptViewport = new Vector2(0.5f, 0.3f);
    // First person: every prompt sits just under the reticle (see InteractionAim).
    static readonly Vector2 FirstPersonPromptViewport = new Vector2(0.5f, 0.42f);
    
    void Awake()
    {
        if (instance == null)
        {
            instance = this;
            CreatePromptUI();
        }
        else
        {
            Destroy(gameObject);
        }
    }
    
    // Static constructor to ensure instance exists
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Initialize()
    {
        if (instance == null)
        {
            GameObject promptManager = new GameObject("InteractionPromptManager");
            promptManager.AddComponent<InteractionPrompt>();
            DontDestroyOnLoad(promptManager);
            Debug.Log("[InteractionPrompt] Auto-created instance");
        }
    }
    
    void CreatePromptUI()
    {
        // Create UI Canvas if needed
        Canvas canvas = DedicatedCanvas.FindSharedOverlayCanvas();
        if (canvas == null)
        {
            GameObject canvasGO = new GameObject("InteractionCanvas");
            canvas = canvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvasGO.AddComponent<UnityEngine.UI.CanvasScaler>();
            canvasGO.AddComponent<UnityEngine.UI.GraphicRaycaster>();
        }
        
        // Create prompt GameObject
        currentPrompt = new GameObject("InteractionPrompt");
        currentPrompt.transform.SetParent(canvas.transform, false);
        
        // Add CanvasGroup for fading
        canvasGroup = currentPrompt.AddComponent<CanvasGroup>();
        canvasGroup.alpha = 0f;
        
        // Add background
        UnityEngine.UI.Image bg = currentPrompt.AddComponent<UnityEngine.UI.Image>();
        bg.color = new Color(0, 0, 0, 0.8f);
        
        // Add text
        GameObject textGO = new GameObject("Text");
        textGO.transform.SetParent(currentPrompt.transform, false);
        promptText = textGO.AddComponent<TextMeshProUGUI>();
        promptText.text = $"Appuyez sur {GameInput.Label(GameAction.Interact, "E")} pour interagir";
        promptText.fontSize = 18;
        promptText.color = Color.white;
        promptText.alignment = TextAlignmentOptions.Center;
        
        // Setup RectTransform
        RectTransform rt = currentPrompt.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(250, 50);
        
        RectTransform textRT = textGO.GetComponent<RectTransform>();
        textRT.anchorMin = Vector2.zero;
        textRT.anchorMax = Vector2.one;
        textRT.sizeDelta = Vector2.zero;
        textRT.anchoredPosition = Vector2.zero;
        
        currentPrompt.SetActive(false);
    }
    
    public static void Show(string text, Transform targetTransform, Vector3 customOffset = default)
    {
        // Ensure instance exists
        if (instance == null)
        {
            Initialize();
        }
        
        if (instance != null)
        {
            instance.ShowPrompt(text, targetTransform, customOffset);
        }
    }
    
    void ShowPrompt(string text, Transform targetTransform, Vector3 customOffset)
    {
        target = targetTransform;
        lastCaller = targetTransform;
        // Projecting the player (or the camera that follows him) made the prompt sway
        // with the head bob: prompts about the player are pinned to the screen.
        screenFixed = targetTransform != null && targetTransform.GetComponentInParent<PlayerControllerCC>() != null;
        targetOffset = targetTransform != null ? targetTransform.GetComponent<IPromptOffset>() : null;
        promptText.text = text;
        // Wide enough for the line (« Parler à ... (E)   ·   Boutique (B) » would wrap at 250).
        RectTransform rt = currentPrompt.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(Mathf.Clamp(promptText.GetPreferredValues(text).x + 40f, 250f, 700f), rt.sizeDelta.y);
        currentPrompt.SetActive(true);
        
        if (customOffset != default)
            offset = customOffset;
    }
    
    Vector3 CurrentOffset()
    {
        return targetOffset is Object o && o != null && targetOffset.TryGetPromptOffset(out Vector3 own) ? own : offset;
    }

    void HidePrompt()
    {
        target = null;
        lastCaller = null;
        currentPrompt.SetActive(false);
    }
    
    public static void HideIfCaller(Transform caller)
    {
        // Only hide if the caller was the one who showed the prompt
        if (instance != null && instance.lastCaller == caller)
        {
            instance.HidePrompt();
        }
    }
    
    void Update()
    {
        // Check if currentPrompt still exists
        if (currentPrompt == null)
        {
            CreatePromptUI();
            return;
        }
        
        // No interaction hint over a full-screen panel or the dialogue.
        if (UnifiedUIManager.HudShouldHide(keepDuringDialogue: false))
        {
            if (canvasGroup != null) canvasGroup.alpha = 0f;
            return;
        }

        if (currentPrompt.activeSelf)
        {
            // Update position
            if (target != null && Camera.main != null)
            {
                // Check if target GameObject still exists (not just != null)
                try 
                {
                    Vector3 screenPos = InteractionAim.FirstPerson
                        ? new Vector3(Screen.width * FirstPersonPromptViewport.x, Screen.height * FirstPersonPromptViewport.y, 0f)
                        : screenFixed
                        ? new Vector3(Screen.width * PlayerPromptViewport.x, Screen.height * PlayerPromptViewport.y, 0f)
                        : Camera.main.WorldToScreenPoint(target.position + CurrentOffset());
                    currentPrompt.transform.position = screenPos;
                }
                catch (MissingReferenceException)
                {
                    // Target was destroyed, hide the prompt
                    HidePrompt();
                }
            }
            else
            {
                // No target or no camera, hide the prompt
                HidePrompt();
            }
            
            // Fade in
            if (canvasGroup != null)
                canvasGroup.alpha = Mathf.Lerp(canvasGroup.alpha, 1f, Time.deltaTime * fadeSpeed);
        }
        else
        {
            // Fade out
            if (canvasGroup != null)
                canvasGroup.alpha = Mathf.Lerp(canvasGroup.alpha, 0f, Time.deltaTime * fadeSpeed);
        }
    }
}