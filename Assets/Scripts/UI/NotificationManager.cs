using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections.Generic;

/// <summary>
/// Centralized notification system (toasts). Public API unchanged:
/// ShowNotification / ShowSuccess / ShowError / ShowInfo / ShowWarning.
///
/// Toasts are built in code on a dedicated overlay canvas (sorting 9999,
/// above every panel). Each one is a dark translucent card with a thin
/// coloured accent bar on the left, a small muted category label and the
/// message in white. They slide and fade in at the top centre, stack (newest
/// on top, at most <see cref="MaxVisible"/>) and fade out. A toast keeps its
/// slot in the column while it fades out, so a newcomer never lands on it.
///
/// The category (zone, quest, credits...) is inferred from the message so
/// callers do not change: "Nouvelle zone : L'oratoire" shows the label
/// NOUVELLE ZONE and the text L'oratoire.
///
/// The legacy scene NotificationPanel (flat coloured box) is kept hidden.
/// </summary>
public class NotificationManager : MonoBehaviour
{
    #region Singleton
    private static NotificationManager instance;
    public static NotificationManager Instance
    {
        get
        {
            if (instance == null)
            {
                instance = FindFirstObjectByType<NotificationManager>();
                if (instance == null)
                {
                    Debug.LogError("[NotificationManager] No instance found in scene!");
                }
            }
            return instance;
        }
    }
    #endregion

    [Header("Legacy scene panel (kept hidden, replaced by code-built toasts)")]
    [SerializeField] private GameObject notificationPanel;
    [SerializeField] private TextMeshProUGUI notificationText;
    [SerializeField] private Image backgroundImage;

    // Toasts visible at once; the oldest leaves early when a new one arrives.
    // A constant on purpose: the scene used to serialize 4, which crowded the top of the screen.
    const int MaxVisible = 3;

    [Header("Debug")]
    [SerializeField] private bool enableDebugLogs = false;

    // Layout, in reference pixels (1920x1080, scaled with screen height).
    const float TopMargin = 76f;   // below the compass bar (CompassBar: band + quest distance)
    const float ToastHeight = 62f;  // minimum: label + one line of text
    const float Spacing = 8f;
    // One width for every toast: a stack of ragged widths reads messy. Long messages
    // wrap and the toast grows in height instead, up to MaxLines (then an ellipsis).
    const float ToastWidth = 560f;
    const int MaxLines = 4;
    const float SlideDistance = 14f;
    // Main text padding inside the card (left, right, below the label, bottom).
    const float TextLeft = 20f, TextRight = 18f, TextTop = 26f, TextBottom = 10f;

    // Display time grows with the text: about 18 characters a second, plus a moment to notice it.
    const float ReadCharsPerSecond = 18f;
    const float ReadBaseSeconds = 1.5f;
    const float ReadMaxSeconds = 12f;

    static UITheme Theme => UITheme.Current;
    float fadeInTime => Theme.fadeIn;
    float fadeOutTime => Theme.fadeOut;

    class Toast
    {
        public RectTransform rect;
        public CanvasGroup group;
        public string message;
        public float age;       // seconds since shown
        public float duration;  // time fully shown
        public float y;         // current animated y
        public float height;    // card height, grows with the number of text lines
        public bool leaving;
        public float leaveTimer;
    }

    readonly List<Toast> toasts = new List<Toast>();
    RectTransform stackRoot;

    void Awake()
    {
        if (instance == null)
        {
            instance = this;
        }
        else if (instance != this)
        {
            Destroy(gameObject);
            return;
        }
        HideLegacyPanel();
    }

    void Start()
    {
        HideLegacyPanel();
    }

    void HideLegacyPanel()
    {
        if (notificationPanel != null) notificationPanel.SetActive(false);
    }

    /// <summary>Show a notification. Same message already on screen: its timer restarts instead of stacking a copy.</summary>
    public void ShowNotification(string message, NotificationType type = NotificationType.Info, float duration = -1)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        // Loading a save replays quests, items and discoveries: their toasts are dropped
        // (RestoreScope shows one summary afterwards).
        if (RestoreScope.Active) { RestoreScope.CountDropped(); return; }
        duration = DisplayTime(message, duration);
        if (enableDebugLogs) Debug.Log($"[NotificationManager] '{message}' ({type})");

        foreach (var t in toasts)
        {
            if (!t.leaving && t.message == message)
            {
                t.age = Mathf.Min(t.age, fadeInTime);
                t.duration = duration;
                return;
            }
        }

        if (stackRoot == null) BuildCanvas();

        // Too many: the oldest still showing leaves now.
        int showing = 0;
        foreach (var t in toasts) if (!t.leaving) showing++;
        if (showing >= MaxVisible)
        {
            foreach (var t in toasts) if (!t.leaving) { t.leaving = true; break; }
        }

        var toast = BuildToast(message, type, duration);
        toasts.Add(toast);
    }

    void Update()
    {
        string summary;
        NotificationType summaryType;
        if (RestoreScope.TryTakeSummary(out summary, out summaryType)) ShowNotification(summary, summaryType);

        if (toasts.Count == 0) return;
        float dt = Time.unscaledDeltaTime;

        // Newest at the top: walk from the end. Toasts have their own heights,
        // so the column is the sum of the heights above, not a fixed row size.
        float offset = 0f;
        float newerY = float.MaxValue; // y of the toast just above (newer) in the column
        float newerHeight = 0f;
        for (int i = toasts.Count - 1; i >= 0; i--)
        {
            var t = toasts[i];
            t.age += dt;
            if (!t.leaving && t.age >= fadeInTime + t.duration) t.leaving = true;

            float targetY = -TopMargin - offset;
            float alpha;
            float slide = 0f;
            if (t.leaving)
            {
                t.leaveTimer += dt;
                float k = Mathf.Clamp01(t.leaveTimer / Mathf.Max(0.01f, fadeOutTime));
                alpha = 1f - k;                         // fades in place: no drift onto its neighbour
            }
            else
            {
                float k = Mathf.Clamp01(t.age / Mathf.Max(0.01f, fadeInTime));
                float eased = 1f - (1f - k) * (1f - k);
                alpha = eased;
                // Drops into place from above; only the top toast, nothing is above it.
                if (i == toasts.Count - 1) slide = SlideDistance * (1f - eased);
            }
            // Every toast, leaving ones included, keeps its slot until gone:
            // the ones below never climb onto a toast that is still fading out.
            offset += t.height + Spacing;

            // Smoothly follow the stack when toasts above/below come and go.
            t.y = Mathf.Lerp(t.y, targetY, 1f - Mathf.Exp(-14f * dt));
            // Hard rule: never closer than the newer toast's height to it. A burst
            // (scene load: "Partie chargée" + quests) spawns several toasts in one
            // frame at the top; they are pushed down at once instead of overlapping.
            if (newerY != float.MaxValue) t.y = Mathf.Min(t.y, newerY - (newerHeight + Spacing));
            newerY = t.y;
            newerHeight = t.height;
            t.rect.anchoredPosition = new Vector2(0f, t.y + slide);
            t.group.alpha = alpha;

            if (t.leaving && t.leaveTimer >= fadeOutTime)
            {
                Destroy(t.rect.gameObject);
                toasts.RemoveAt(i);
            }
        }
    }

    // ---------- Construction ----------

    void BuildCanvas()
    {
        var cgo = new GameObject("NotificationCanvas");
        cgo.transform.SetParent(transform, false);
        var canvas = cgo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        // 9999 = above everything (gameplay modals 10-200, DevConsole 5000,
        // bug report 6000). Toasts are short-lived and must stay visible.
        canvas.sortingOrder = 9999;
        Theme.StyleScaler(cgo.AddComponent<CanvasScaler>());
        cgo.AddComponent<DedicatedCanvas>();

        var root = new GameObject("Stack");
        root.transform.SetParent(cgo.transform, false);
        stackRoot = root.AddComponent<RectTransform>();
        stackRoot.anchorMin = new Vector2(0f, 0f);
        stackRoot.anchorMax = new Vector2(1f, 1f);
        stackRoot.offsetMin = Vector2.zero;
        stackRoot.offsetMax = Vector2.zero;
    }

    Toast BuildToast(string message, NotificationType type, float duration)
    {
        SplitMessage(message, type, out string label, out string text, out Color accent);

        var go = new GameObject("Toast");
        go.transform.SetParent(stackRoot, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        var group = go.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;
        group.alpha = 0f;

        var bg = go.AddComponent<Image>();
        bg.raycastTarget = false;
        Theme.StyleCard(bg, Theme.toastColor);
        Theme.AddAccentLine(rt, accent, top: false);
        var topLine = Theme.AddAccentLine(rt, accent, top: true);
        topLine.color = new Color(accent.r, accent.g, accent.b, 0.25f); // faint

        var labelText = Theme.CreateText(rt, "Label", UITextRole.Label);
        labelText.color = Color.Lerp(Theme.textMuted, accent, 0.5f);
        labelText.text = label;
        var lr = labelText.rectTransform;
        lr.anchorMin = new Vector2(0f, 1f);
        lr.anchorMax = new Vector2(1f, 1f);
        lr.pivot = new Vector2(0f, 1f);
        lr.offsetMin = new Vector2(20f, -26f);
        lr.offsetMax = new Vector2(-18f, -8f);

        var mainText = Theme.CreateText(rt, "Text", UITextRole.Heading);
        mainText.text = text;
        var mr = mainText.rectTransform;
        mr.anchorMin = new Vector2(0f, 0f);
        mr.anchorMax = new Vector2(1f, 1f);
        mr.offsetMin = new Vector2(TextLeft, TextBottom);
        mr.offsetMax = new Vector2(-TextRight, -TextTop);
        // Wraps on words; past MaxLines the rect is full and the ellipsis applies.
        mainText.textWrappingMode = TextWrappingModes.Normal;
        mainText.overflowMode = TextOverflowModes.Ellipsis;

        // Fixed width, height measured from the wrapped text.
        float height = MeasureHeight(mainText, text);
        rt.sizeDelta = new Vector2(ToastWidth, height);

        float startY = -TopMargin;
        rt.anchoredPosition = new Vector2(0f, startY);
        return new Toast { rect = rt, group = group, message = message, duration = duration, y = startY, height = height };
    }

    /// <summary>Card height for the wrapped text, at least <see cref="ToastHeight"/>, at most <see cref="MaxLines"/> lines.</summary>
    static float MeasureHeight(TextMeshProUGUI mainText, string text)
    {
        float width = ToastWidth - TextLeft - TextRight;
        float oneLine = mainText.GetPreferredValues("Ag", width, 0f).y;
        float wanted = string.IsNullOrEmpty(text) ? oneLine : mainText.GetPreferredValues(text, width, 0f).y;
        // Few pixels of slack so the last allowed line is never dropped by rounding.
        float textHeight = Mathf.Min(wanted, oneLine * MaxLines) + 2f;
        return Mathf.Max(ToastHeight, Mathf.Ceil(TextTop + textHeight + TextBottom));
    }

    /// <summary>
    /// Time fully shown: long enough to read the message. The theme duration is the default
    /// for short messages; an explicit duration is kept unless the text needs longer.
    /// </summary>
    static float DisplayTime(string message, float requested)
    {
        float reading = Mathf.Min(ReadMaxSeconds, ReadBaseSeconds + message.Trim().Length / ReadCharsPerSecond);
        float baseTime = requested < 0f ? Theme.toastDuration : requested;
        return Mathf.Max(baseTime, reading);
    }

    /// <summary>
    /// Category label + main text + accent colour, inferred from the message
    /// ("Prefix : rest" uses the prefix as label) and the notification type.
    /// </summary>
    void SplitMessage(string message, NotificationType type, out string label, out string text, out Color accent)
    {
        string m = message.Trim();
        string lower = m.ToLowerInvariant();
        text = m;
        label = null;

        int sep = m.IndexOf(" : ", System.StringComparison.Ordinal);
        if (sep < 0) sep = m.IndexOf(": ", System.StringComparison.Ordinal);
        if (sep > 0 && sep <= 28)
        {
            label = m.Substring(0, sep).Trim();
            text = m.Substring(sep + (m[sep] == ' ' ? 3 : 2)).Trim();
            if (text.Length > 0) text = char.ToUpper(text[0]) + text.Substring(1);
        }

        if (lower.Contains("zone") || lower.Contains("découvert") || lower.Contains("lieu"))
        {
            accent = Theme.Accent(UIAccent.Zone);
            if (label == null) label = "Exploration";
        }
        else if (lower.Contains("crédit"))
        {
            accent = Theme.Accent(type == NotificationType.Warning || type == NotificationType.Error ? UIAccent.Warning : UIAccent.Credits);
            if (label == null) label = "Crédits";
        }
        else if (lower.Contains("quête") || lower.Contains("mission") || lower.Contains("objectif"))
        {
            accent = Theme.Accent(UIAccent.Quest);
            if (label == null) label = "Quête";
        }
        else
        {
            accent = GetColorForType(type);
            if (label == null) label = LabelForType(type);
        }
    }

    static Color GetColorForType(NotificationType type)
    {
        switch (type)
        {
            case NotificationType.Success: return Theme.Accent(UIAccent.Success);
            case NotificationType.Error:   return Theme.Accent(UIAccent.Error);
            case NotificationType.Warning: return Theme.Accent(UIAccent.Warning);
            default:                       return Theme.Accent(UIAccent.Info);
        }
    }

    static string LabelForType(NotificationType type)
    {
        switch (type)
        {
            case NotificationType.Success: return "Succès";
            case NotificationType.Error:   return "Erreur";
            case NotificationType.Warning: return "Attention";
            default:                       return "Info";
        }
    }

    /// <summary>Quick success notification</summary>
    public void ShowSuccess(string message, float duration = -1)
    {
        ShowNotification(message, NotificationType.Success, duration);
    }

    /// <summary>Quick error notification</summary>
    public void ShowError(string message, float duration = -1)
    {
        ShowNotification(message, NotificationType.Error, duration);
    }

    /// <summary>Quick info notification</summary>
    public void ShowInfo(string message, float duration = -1)
    {
        ShowNotification(message, NotificationType.Info, duration);
    }

    /// <summary>Quick warning notification</summary>
    public void ShowWarning(string message, float duration = -1)
    {
        ShowNotification(message, NotificationType.Warning, duration);
    }

    [ContextMenu("Test Success Notification")]
    public void TestSuccessNotification() { ShowSuccess("+75 crédits"); }

    [ContextMenu("Test Error Notification")]
    public void TestErrorNotification() { ShowError("Test : erreur"); }

    [ContextMenu("Test Info Notification")]
    public void TestInfoNotification() { ShowInfo("Nouvelle zone : L'oratoire"); }

    [ContextMenu("Test Warning Notification")]
    public void TestWarningNotification() { ShowWarning("Crédits insuffisants"); }
}

public enum NotificationType
{
    Info,
    Success,
    Error,
    Warning
}
