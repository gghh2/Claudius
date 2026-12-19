using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections;

public class StaminaUI : MonoBehaviour
{
    [Header("UI References")]
    public GameObject staminaBarContainer; // Le GameObject parent de la barre
    public Image staminaFillImage; // L'image de remplissage de la barre
    public Image staminaBackgroundImage; // L'image de fond de la barre
    public TextMeshProUGUI staminaText; // Texte optionnel (100/100)
    
    [Header("UI Settings")]
    public bool showStaminaText = true;
    public bool hideWhenFull = true;
    public float fadeSpeed = 2f;
    public float hideDelay = 2f; // Délai avant de cacher quand pleine
    
    [Header("Colors")]
    public Gradient staminaGradient; // Gradient de couleur selon le niveau
    public Color backgroundColor = new Color(0, 0, 0, 0.5f);
    
    [Header("Position & Size")]
    public Vector2 barSize = new Vector2(200, 20);
    public Vector2 screenPosition = new Vector2(10, 10); // Depuis bas-gauche
    
    // Références
    private PlayerControllerCC playerController;
    private CanvasGroup canvasGroup;
    private RectTransform containerRect;
    private float hideTimer = 0f;

    // Themed look, matching the survival gauges (SurvivalHUD: Origin x 14 + icon 22 + 12,
    // track 120 x 7): a thin bar under their tracks, muted colour, no text.
    const float TrackX = 48f;
    const float TrackY = 16f;
    const float TrackWidth = 120f;
    const float TrackHeight = 7f;
    const float LowThreshold = 0.25f;
    RectTransform fillRect;
    // Own sorting over a panel that keeps the status HUD (StatusHudOverPanel): the bar's canvas is the shared one.
    Canvas liftCanvas;
    static readonly Vector3[] Corners = new Vector3[4];
    
    void Start()
    {
        SetupUI();
        FindPlayerController();
    }
    
    void SetupUI()
    {
        // Si les références UI ne sont pas assignées, crée l'UI
        if (staminaBarContainer == null)
        {
            CreateStaminaBar();
        }
        
        // Récupère ou ajoute le CanvasGroup pour le fade
        canvasGroup = staminaBarContainer.GetComponent<CanvasGroup>();
        if (canvasGroup == null)
        {
            canvasGroup = staminaBarContainer.AddComponent<CanvasGroup>();
        }
        
        // Configure la position et taille
        containerRect = staminaBarContainer.GetComponent<RectTransform>();
        if (containerRect != null)
        {
            containerRect.sizeDelta = barSize;
            containerRect.anchorMin = new Vector2(0, 0);
            containerRect.anchorMax = new Vector2(0, 0);
            containerRect.pivot = new Vector2(0, 0);
            containerRect.anchoredPosition = screenPosition;
        }
        
        // Configure les couleurs
        if (staminaBackgroundImage != null)
        {
            staminaBackgroundImage.color = backgroundColor;
        }
        
        ApplyThemedStyle();

        // Cache au départ si hideWhenFull est activé
        if (hideWhenFull)
        {
            canvasGroup.alpha = 0f;
        }
    }
    
    /// <summary>
    /// Overrides the scene look (flat green block + « Stamina » text): thin track like the
    /// survival gauges, fill sized by anchors (no sprite needed), text hidden.
    /// </summary>
    void ApplyThemedStyle()
    {
        if (containerRect != null)
        {
            containerRect.anchorMin = containerRect.anchorMax = containerRect.pivot = Vector2.zero;
            containerRect.anchoredPosition = new Vector2(TrackX, TrackY);
            containerRect.sizeDelta = new Vector2(TrackWidth, TrackHeight);
        }
        if (staminaBackgroundImage != null)
        {
            staminaBackgroundImage.sprite = null;
            staminaBackgroundImage.type = Image.Type.Simple;
            staminaBackgroundImage.color = new Color(1f, 1f, 1f, 0.12f); // same track as the gauges
            staminaBackgroundImage.raycastTarget = false;
            Stretch(staminaBackgroundImage.rectTransform);
        }
        if (staminaFillImage != null)
        {
            staminaFillImage.sprite = null;
            staminaFillImage.type = Image.Type.Simple;
            staminaFillImage.raycastTarget = false;
            fillRect = staminaFillImage.rectTransform;
            Stretch(fillRect);
        }
        showStaminaText = false;
        if (staminaText != null) staminaText.gameObject.SetActive(false);
    }

    static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        rt.localScale = Vector3.one;
    }

    static Color BarColor(float percentage)
    {
        UITheme theme = UITheme.Current;
        Color muted = Color.Lerp(theme.accentSuccess, theme.textMuted, 0.55f);
        return percentage < LowThreshold ? Color.Lerp(theme.accentWarning, theme.textMuted, 0.3f) : muted;
    }

    void CreateStaminaBar()
    {
        // Trouve ou crée le Canvas
        Canvas canvas = DedicatedCanvas.FindSharedOverlayCanvas();
        if (canvas == null)
        {
            GameObject canvasGO = new GameObject("Canvas");
            canvas = canvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvasGO.AddComponent<CanvasScaler>();
            canvasGO.AddComponent<GraphicRaycaster>();
        }
        
        // Crée le container de la barre
        staminaBarContainer = new GameObject("StaminaBar");
        staminaBarContainer.transform.SetParent(canvas.transform, false);
        
        // Ajoute le RectTransform
        RectTransform containerRT = staminaBarContainer.AddComponent<RectTransform>();
        
        // Crée le fond de la barre
        GameObject backgroundGO = new GameObject("Background");
        backgroundGO.transform.SetParent(staminaBarContainer.transform, false);
        staminaBackgroundImage = backgroundGO.AddComponent<Image>();
        staminaBackgroundImage.color = backgroundColor;
        
        RectTransform bgRT = backgroundGO.GetComponent<RectTransform>();
        bgRT.anchorMin = Vector2.zero;
        bgRT.anchorMax = Vector2.one;
        bgRT.sizeDelta = Vector2.zero;
        bgRT.anchoredPosition = Vector2.zero;
        
        // Crée la barre de remplissage
        GameObject fillGO = new GameObject("Fill");
        fillGO.transform.SetParent(staminaBarContainer.transform, false);
        staminaFillImage = fillGO.AddComponent<Image>();
        staminaFillImage.color = Color.green;
        staminaFillImage.type = Image.Type.Filled;
        staminaFillImage.fillMethod = Image.FillMethod.Horizontal;
        staminaFillImage.fillOrigin = (int)Image.OriginHorizontal.Left;
        
        RectTransform fillRT = fillGO.GetComponent<RectTransform>();
        fillRT.anchorMin = Vector2.zero;
        fillRT.anchorMax = Vector2.one;
        fillRT.sizeDelta = Vector2.zero;
        fillRT.anchoredPosition = Vector2.zero;
        
        // Crée le texte (optionnel)
        if (showStaminaText)
        {
            GameObject textGO = new GameObject("StaminaText");
            textGO.transform.SetParent(staminaBarContainer.transform, false);
            staminaText = textGO.AddComponent<TextMeshProUGUI>();
            staminaText.text = "Stamina 100/100";
            staminaText.fontSize = 14;
            staminaText.color = Color.black;
            staminaText.alignment = TextAlignmentOptions.Center;
            
            RectTransform textRT = textGO.GetComponent<RectTransform>();
            textRT.anchorMin = Vector2.zero;
            textRT.anchorMax = Vector2.one;
            textRT.sizeDelta = Vector2.zero;
            textRT.anchoredPosition = Vector2.zero;
        }
        
        // Configure le gradient par défaut
        if (staminaGradient == null || staminaGradient.colorKeys.Length == 0)
        {
            staminaGradient = new Gradient();
            GradientColorKey[] colorKeys = new GradientColorKey[3];
            colorKeys[0] = new GradientColorKey(Color.red, 0.0f);
            colorKeys[1] = new GradientColorKey(Color.yellow, 0.5f);
            colorKeys[2] = new GradientColorKey(Color.green, 1.0f);
            
            GradientAlphaKey[] alphaKeys = new GradientAlphaKey[2];
            alphaKeys[0] = new GradientAlphaKey(1.0f, 0.0f);
            alphaKeys[1] = new GradientAlphaKey(1.0f, 1.0f);
            
            staminaGradient.SetKeys(colorKeys, alphaKeys);
        }
    }
    
    void FindPlayerController()
    {
        playerController = PlayerRegistry.Local;
        
        if (playerController == null)
        {
            Debug.LogError("❌ PlayerControllerCC non trouvé !");
        }
        else
        {
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.UI))
                Debug.Log("[UI] StaminaUI connectée au PlayerControllerCC");
        }
    }
    
    void Update()
    {
        if (playerController == null) return;
        
        // Récupère le pourcentage de stamina
        float staminaPercentage = playerController.GetCurrentStaminaPercentage();
        
        // Met à jour la barre
        UpdateStaminaBar(staminaPercentage);
        
        // Gère la visibilité
        UpdateVisibility(staminaPercentage);
    }
    
    void UpdateStaminaBar(float percentage)
    {
        // Met à jour le remplissage
        if (staminaFillImage != null)
        {
            if (fillRect != null) fillRect.anchorMax = new Vector2(Mathf.Clamp01(percentage), 1f);
            staminaFillImage.color = BarColor(percentage);
        }
        
        // Met à jour le texte
        if (showStaminaText && staminaText != null && playerController.useStamina)
        {
            float current = playerController.currentStamina;
            float max = playerController.maxStamina;
            staminaText.text = $"Stamina : {Mathf.RoundToInt(current)}/{Mathf.RoundToInt(max)}";
        }
    }
    
    void UpdateVisibility(float percentage)
    {
        // Like the other HUD elements: hidden under full-screen panels and the dialogue, but shown in full with the
        // survival gauges over the panels that keep the status HUD: inventory, craft (BUG-20261217-213225,
        // BUG-20261218-114946), above their veil; hidden if it would overlap their frame.
        bool overPanel = StatusHudOverPanel.Active && playerController.useStamina;
        LiftOverPanel(overPanel);
        if (overPanel)
        {
            canvasGroup.alpha = ClearOfPanel() ? 1f : 0f;
            hideTimer = 0f;
            return;
        }
        if (UnifiedUIManager.HudShouldHide(keepDuringDialogue: false))
        {
            canvasGroup.alpha = 0f;
            return;
        }

        if (!hideWhenFull || !playerController.useStamina)
        {
            canvasGroup.alpha = 1f;
            return;
        }
        
        bool shouldShow = percentage < 0.99f || playerController.IsSprinting();
        
        if (shouldShow)
        {
            // Montre la barre (utilise unscaledDeltaTime pour continuer pendant la pause)
            canvasGroup.alpha = Mathf.Lerp(canvasGroup.alpha, 1f, Time.unscaledDeltaTime * fadeSpeed);
            hideTimer = 0f;
        }
        else
        {
            // Commence le timer pour cacher (utilise unscaledDeltaTime)
            hideTimer += Time.unscaledDeltaTime;
            
            if (hideTimer >= hideDelay)
            {
                canvasGroup.alpha = Mathf.Lerp(canvasGroup.alpha, 0f, Time.unscaledDeltaTime * fadeSpeed);
            }
        }
    }

    /// <summary>Over a panel that keeps the HUD, the bar draws above it (a nested canvas with its own order); otherwise as before.</summary>
    void LiftOverPanel(bool over)
    {
        if (!over && liftCanvas == null) return;
        if (liftCanvas == null)
        {
            liftCanvas = staminaBarContainer.GetComponent<Canvas>();
            if (liftCanvas == null) liftCanvas = staminaBarContainer.AddComponent<Canvas>();
        }
        if (liftCanvas.overrideSorting != over) liftCanvas.overrideSorting = over;
        if (over) liftCanvas.sortingOrder = StatusHudOverPanel.SortingOrder(SurvivalHUD.HudSortingOrder);
    }

    /// <summary>The bar (screen pixels, overlay canvas) does not overlap the panel's frame.</summary>
    bool ClearOfPanel()
    {
        if (containerRect == null) return true;
        containerRect.GetWorldCorners(Corners);
        Vector2 min = Corners[0], max = Corners[2];
        return StatusHudOverPanel.FitScale(min, max - min) >= 1f;
    }
}