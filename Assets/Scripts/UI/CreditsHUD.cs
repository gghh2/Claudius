using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Permanent credits display, top-right under the minimap. Driven by
/// PlayerWallet.OnCreditsChanged: the amount rolls to the new value, pulses,
/// and a "+75" / "-120" label floats up and fades. Loading a save updates the
/// amount silently (no gain feedback).
///
/// Own sub-Canvas (overlay, non-blocking: no raycasts). Self-bootstrapped in
/// the Game scene. No emoji: TMP renders
/// them as squares, the coin is a rotated Image.
/// </summary>
public class CreditsHUD : MonoBehaviour
{
    public static CreditsHUD Instance { get; private set; }

    // Layout, shared with the fauna scanner readout placed under it.
    public const float TopOffsetY = -205f;   // under the 180 px minimap at -15
    public const float Height = 34f;
    const float CoinIconSize = 24f; // fits the 34 px pill
    public const float BottomEdgeY = TopOffsetY - Height;

    // Colours from the shared UI theme.
    static Color AmountColor => UITheme.Current.textPrimary;
    static Color GainColor => UITheme.Current.accentSuccess;
    static Color LossColor => UITheme.Current.accentError;
    static Color CoinColor => UITheme.Current.accentCredits;

    const float RollDuration = 0.6f;
    const float PulseDuration = 0.45f;
    const float DeltaDuration = 1.4f;

    CanvasGroup rootGroup;
    RectTransform amountRect;
    TextMeshProUGUI amountText;
    TextMeshProUGUI deltaText;
    RectTransform deltaRect;
    CanvasGroup deltaGroup;

    PlayerWallet wallet;
    int targetValue;
    float rollFrom, rollTimer = -1f;
    float pulseTimer = -1f;
    float deltaTimer = -1f;
    int shownDelta;        // summed while the label is visible (3 quick rewards -> "+235")
    Color pulseColor;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void HookSceneLoaded()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (Instance != null || scene.name != SceneNames.Game) return;
        new GameObject("CreditsHUD").AddComponent<CreditsHUD>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        Build();
        rootGroup.alpha = 0f;
    }

    void OnDestroy()
    {
        if (wallet != null) wallet.OnCreditsChanged -= OnCreditsChanged;
        if (Instance == this) Instance = null;
    }

    void Update()
    {
        // Late subscription: the wallet may wake after us, or be replaced.
        if (wallet != PlayerRegistry.LocalWallet)
        {
            if (wallet != null) wallet.OnCreditsChanged -= OnCreditsChanged;
            wallet = PlayerRegistry.LocalWallet;
            if (wallet != null)
            {
                wallet.OnCreditsChanged += OnCreditsChanged;
                SetInstant(wallet.Credits);
            }
        }

        // A full-screen panel (journal, save menu, pause, notebook...) is open: step aside
        // instead of covering its header. Kept during dialogue: it sits at the bottom and
        // quest rewards are paid there, so the gain feedback must stay visible.
        bool visible = wallet != null && !UnifiedUIManager.HudShouldHide(keepDuringDialogue: true);
        rootGroup.alpha = Mathf.MoveTowards(rootGroup.alpha, visible ? 1f : 0f, Time.unscaledDeltaTime * 4f);

        Animate(Time.unscaledDeltaTime);
    }

    void OnCreditsChanged(int newValue)
    {
        if (wallet != null && wallet.LastChangeWasLoad) { SetInstant(newValue); return; }

        int shown = rollTimer >= 0f ? Mathf.RoundToInt(CurrentRolledValue()) : targetValue;
        int delta = newValue - targetValue;
        targetValue = newValue;
        if (delta == 0) return;

        rollFrom = shown;
        rollTimer = 0f;
        pulseTimer = 0f;
        pulseColor = delta > 0 ? GainColor : LossColor;

        // Same-direction changes in quick succession add up on one label.
        bool stillShowing = deltaTimer >= 0f && System.Math.Sign(shownDelta) == System.Math.Sign(delta);
        shownDelta = stillShowing ? shownDelta + delta : delta;
        deltaText.text = shownDelta > 0 ? $"+{Format(shownDelta)}" : $"-{Format(-shownDelta)}";
        deltaText.color = pulseColor;
        deltaTimer = 0f;
    }

    void SetInstant(int value)
    {
        targetValue = value;
        rollTimer = -1f;
        pulseTimer = -1f;
        deltaTimer = -1f;
        deltaGroup.alpha = 0f;
        amountText.text = $"{Format(value)} cr";
        amountText.color = AmountColor;
        amountRect.localScale = Vector3.one;
    }

    float CurrentRolledValue()
    {
        float t = Mathf.Clamp01(rollTimer / RollDuration);
        float eased = 1f - (1f - t) * (1f - t);
        return Mathf.Lerp(rollFrom, targetValue, eased);
    }

    void Animate(float dt)
    {
        if (rollTimer >= 0f)
        {
            rollTimer += dt;
            amountText.text = $"{Format(Mathf.RoundToInt(CurrentRolledValue()))} cr";
            if (rollTimer >= RollDuration)
            {
                rollTimer = -1f;
                amountText.text = $"{Format(targetValue)} cr";
            }
        }

        if (pulseTimer >= 0f)
        {
            pulseTimer += dt;
            float t = Mathf.Clamp01(pulseTimer / PulseDuration);
            float bump = Mathf.Sin(t * Mathf.PI);
            amountRect.localScale = Vector3.one * (1f + 0.12f * bump);
            amountText.color = Color.Lerp(AmountColor, pulseColor, bump);
            if (t >= 1f)
            {
                pulseTimer = -1f;
                amountRect.localScale = Vector3.one;
                amountText.color = AmountColor;
            }
        }

        if (deltaTimer >= 0f)
        {
            deltaTimer += dt;
            float t = Mathf.Clamp01(deltaTimer / DeltaDuration);
            deltaRect.anchoredPosition = new Vector2(-12f, -26f + 22f * t); // rises toward the amount
            deltaGroup.alpha = t < 0.15f ? t / 0.15f : 1f - Mathf.InverseLerp(0.55f, 1f, t);
            if (t >= 1f) { deltaTimer = -1f; deltaGroup.alpha = 0f; shownDelta = 0; }
        }
    }

    /// <summary>"12 500": plain-space thousands separator (always in the TMP font atlas).</summary>
    static string Format(int value) => value.ToString("#,0", System.Globalization.CultureInfo.InvariantCulture).Replace(',', ' ');

    // --- Construction ---

    void Build()
    {
        var cgo = new GameObject("CreditsHUDCanvas");
        cgo.transform.SetParent(transform, false);
        var canvas = cgo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 90; // HUD level: under modal panels, above the world
        // Constant pixel size on purpose: stays aligned under the minimap (also constant pixel size).
        cgo.AddComponent<CanvasScaler>();
        cgo.AddComponent<DedicatedCanvas>(); // other auto-built HUD must not parent itself here
        rootGroup = cgo.AddComponent<CanvasGroup>();
        rootGroup.blocksRaycasts = false;
        rootGroup.interactable = false;

        // Pill background.
        var pill = new GameObject("Pill");
        pill.transform.SetParent(cgo.transform, false);
        var prt = pill.AddComponent<RectTransform>();
        prt.anchorMin = prt.anchorMax = prt.pivot = new Vector2(1f, 1f);
        prt.anchoredPosition = new Vector2(-15f, TopOffsetY);
        prt.sizeDelta = new Vector2(180f, Height);
        var bg = pill.AddComponent<Image>();
        bg.raycastTarget = false;
        UITheme.Current.StyleCard(bg, UITheme.Current.hudColor, UIAccent.Credits);

        // Coin: Icon_Coins on the left (fallback: the gold diamond, rotated square).
        Sprite coinSprite = UIIcons.Get(UIIcons.Coins);
        var coin = new GameObject("Coin");
        coin.transform.SetParent(pill.transform, false);
        var crt = coin.AddComponent<RectTransform>();
        crt.anchorMin = crt.anchorMax = new Vector2(0f, 0.5f);
        crt.anchoredPosition = new Vector2(18f, 0f);
        var cimg = coin.AddComponent<Image>();
        cimg.raycastTarget = false;
        if (coinSprite != null)
        {
            crt.sizeDelta = new Vector2(CoinIconSize, CoinIconSize);
            cimg.sprite = coinSprite;
            cimg.preserveAspect = true;
            cimg.color = Color.white;
        }
        else
        {
            crt.sizeDelta = new Vector2(11f, 11f);
            crt.localRotation = Quaternion.Euler(0f, 0f, 45f);
            cimg.color = CoinColor;
        }

        // Amount, right-aligned.
        var ago = new GameObject("Amount");
        ago.transform.SetParent(pill.transform, false);
        amountRect = ago.AddComponent<RectTransform>();
        amountRect.anchorMin = Vector2.zero;
        amountRect.anchorMax = Vector2.one;
        amountRect.offsetMin = new Vector2(32f, 0f);
        amountRect.offsetMax = new Vector2(-12f, 0f);
        amountRect.pivot = new Vector2(1f, 0.5f);
        amountText = ago.AddComponent<TextMeshProUGUI>();
        UITheme.Current.StyleText(amountText, UITextRole.Heading);
        amountText.fontSize = 20;
        amountText.fontStyle = FontStyles.Bold;
        amountText.alignment = TextAlignmentOptions.MidlineRight;
        amountText.color = AmountColor;
        amountText.raycastTarget = false;
        amountText.text = "0 cr";

        // Floating delta, just under the pill's right edge.
        var dgo = new GameObject("Delta");
        dgo.transform.SetParent(pill.transform, false);
        deltaRect = dgo.AddComponent<RectTransform>();
        deltaRect.anchorMin = deltaRect.anchorMax = new Vector2(1f, 0f);
        deltaRect.pivot = new Vector2(1f, 1f);
        deltaRect.anchoredPosition = new Vector2(-12f, -26f);
        deltaRect.sizeDelta = new Vector2(120f, 24f);
        deltaText = dgo.AddComponent<TextMeshProUGUI>();
        UITheme.Current.StyleText(deltaText, UITextRole.Body);
        deltaText.fontSize = 17;
        deltaText.fontStyle = FontStyles.Bold;
        deltaText.alignment = TextAlignmentOptions.TopRight;
        deltaText.raycastTarget = false;
        deltaGroup = dgo.AddComponent<CanvasGroup>();
        deltaGroup.blocksRaycasts = false;
        deltaGroup.alpha = 0f;
    }
}
