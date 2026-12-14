using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Semantic accent of a UI element (toast type, row kind, HUD readout...).</summary>
public enum UIAccent { Default, Info, Success, Warning, Error, Zone, Quest, Credits, Equipment, Fauna }

/// <summary>Text roles: size, weight and colour come from the theme.</summary>
public enum UITextRole { Title, Heading, Body, Small, Label, Price, Muted }

/// <summary>Button looks.</summary>
public enum UIButtonKind { Primary, Secondary, Disabled }

/// <summary>
/// Shared look of every code-built panel: realistic sci-fi survival style
/// (dark translucent panels, a thin coloured accent, clean sans-serif, no
/// saturated flat colours). One asset, Resources/UI/UITheme, edited in the
/// Inspector; code reads it through <see cref="Current"/> and styles widgets
/// with the helpers below instead of hard-coding colours and sizes.
///
/// Exception on purpose: the fauna notebook keeps its handwritten-paper page,
/// but its HUD chrome should use these colours.
/// </summary>
[CreateAssetMenu(fileName = "UITheme", menuName = "Claudius/UI Theme")]
public class UITheme : ScriptableObject
{
    const string ResourcePath = "UI/UITheme";

    [Header("Fonts (empty = TMP default font)")]
    public TMP_FontAsset font;
    public float titleSize = 30f;
    public float headingSize = 21f;
    public float bodySize = 19f;
    public float smallSize = 15f;
    public float labelSize = 13f;
    [Tooltip("Letter spacing of the small upper-case category labels.")]
    public float labelSpacing = 6f;

    [Header("Text colours")]
    public Color textPrimary = new Color(0.93f, 0.95f, 0.97f);
    public Color textMuted = new Color(0.64f, 0.68f, 0.73f);
    public Color textDisabled = new Color(0.5f, 0.52f, 0.55f);

    [Header("Surfaces")]
    [Tooltip("Main panels and modals: near-opaque, a modal over another panel must not show its text through.")]
    public Color panelColor = new Color(0.035f, 0.045f, 0.06f, 0.98f);
    [Tooltip("Cards inside a panel (list rows), toasts and HUD pills.")]
    public Color cardColor = new Color(0.07f, 0.085f, 0.105f, 0.9f);
    [Tooltip("Floating HUD (credits, naturalist guide readout).")]
    public Color hudColor = new Color(0.03f, 0.04f, 0.055f, 0.72f);
    [Tooltip("Toasts: translucent so the world stays readable behind.")]
    public Color toastColor = new Color(0.035f, 0.045f, 0.06f, 0.78f);
    [Tooltip("Full-screen dimmer behind modals.")]
    public Color dimmerColor = new Color(0f, 0f, 0f, 0.6f);
    [Tooltip("Light veil behind an object laid over the world (fauna notebook): the scenery stays visible.")]
    public Color veilColor = new Color(0f, 0f, 0f, 0.35f);
    [Tooltip("Text input fields.")]
    public Color inputColor = new Color(0.1f, 0.12f, 0.15f, 1f);

    [Header("Accents")]
    public Color accentDefault = new Color(0.45f, 0.75f, 0.92f);
    public Color accentInfo = new Color(0.45f, 0.72f, 0.95f);
    public Color accentSuccess = new Color(0.45f, 0.85f, 0.55f);
    public Color accentWarning = new Color(0.98f, 0.66f, 0.28f);
    public Color accentError = new Color(0.95f, 0.38f, 0.35f);
    public Color accentZone = new Color(0.35f, 0.85f, 0.8f);
    public Color accentQuest = new Color(0.95f, 0.78f, 0.35f);
    public Color accentCredits = new Color(1f, 0.82f, 0.35f);
    public Color accentEquipment = new Color(0.5f, 0.88f, 1f);
    public Color accentFauna = new Color(0.62f, 0.9f, 0.5f);
    [Tooltip("Thickness of accent bars and lines (reference pixels).")]
    public float accentThickness = 3f;

    [Header("Buttons")]
    public Color buttonPrimary = new Color(0.16f, 0.36f, 0.33f, 1f);
    public Color buttonSecondary = new Color(0.17f, 0.19f, 0.23f, 1f);
    public Color buttonDisabled = new Color(0.13f, 0.14f, 0.16f, 1f);
    [Tooltip("Multiplier applied on hover.")]
    public float buttonHoverBrighten = 1.3f;
    [Tooltip("Multiplier applied while pressed.")]
    public float buttonPressedDarken = 0.8f;
    public float buttonFadeDuration = 0.08f;

    [Header("Layout")]
    public Vector2 referenceResolution = new Vector2(1920, 1080);
    [Range(0f, 1f)] public float matchWidthOrHeight = 1f;
    public float padding = 16f;
    public float spacing = 8f;

    [Header("Motion")]
    public float fadeIn = 0.25f;
    public float fadeOut = 0.4f;
    public float toastDuration = 3f;

    // ---------- Access ----------

    static UITheme current;

    /// <summary>The project theme (Resources/UI/UITheme), or built-in defaults if the asset is missing.</summary>
    public static UITheme Current
    {
        get
        {
            if (current == null)
            {
                current = Resources.Load<UITheme>(ResourcePath);
                if (current == null)
                {
                    Debug.LogWarning($"[UITheme] Resources/{ResourcePath} not found, using defaults.");
                    current = CreateInstance<UITheme>();
                }
            }
            return current;
        }
    }

    public Color Accent(UIAccent accent)
    {
        switch (accent)
        {
            case UIAccent.Info:      return accentInfo;
            case UIAccent.Success:   return accentSuccess;
            case UIAccent.Warning:   return accentWarning;
            case UIAccent.Error:     return accentError;
            case UIAccent.Zone:      return accentZone;
            case UIAccent.Quest:     return accentQuest;
            case UIAccent.Credits:   return accentCredits;
            case UIAccent.Equipment: return accentEquipment;
            case UIAccent.Fauna:     return accentFauna;
            default:                 return accentDefault;
        }
    }

    // ---------- Helpers ----------

    /// <summary>Screen scaling shared by every themed canvas.</summary>
    public void StyleScaler(CanvasScaler scaler)
    {
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = referenceResolution;
        scaler.matchWidthOrHeight = matchWidthOrHeight;
    }

    /// <summary>Applies size, weight and colour of a text role.</summary>
    public void StyleText(TMP_Text text, UITextRole role)
    {
        if (font != null) text.font = font;
        else if (TMP_Settings.defaultFontAsset != null) text.font = TMP_Settings.defaultFontAsset;
        text.characterSpacing = 0f;
        switch (role)
        {
            case UITextRole.Title:
                text.fontSize = titleSize; text.fontStyle = FontStyles.Bold; text.color = textPrimary; break;
            case UITextRole.Heading:
                text.fontSize = headingSize; text.fontStyle = FontStyles.Normal; text.color = textPrimary; break;
            case UITextRole.Body:
                text.fontSize = bodySize; text.fontStyle = FontStyles.Normal; text.color = textPrimary; break;
            case UITextRole.Small:
                text.fontSize = smallSize; text.fontStyle = FontStyles.Normal; text.color = textMuted; break;
            case UITextRole.Muted:
                text.fontSize = bodySize; text.fontStyle = FontStyles.Normal; text.color = textMuted; break;
            case UITextRole.Label:
                text.fontSize = labelSize; text.fontStyle = FontStyles.Bold | FontStyles.UpperCase;
                text.color = textMuted; text.characterSpacing = labelSpacing; break;
            case UITextRole.Price:
                text.fontSize = headingSize; text.fontStyle = FontStyles.Bold; text.color = accentCredits; break;
        }
    }

    /// <summary>New TMP text child styled for a role (no raycast, single line with ellipsis).</summary>
    public TextMeshProUGUI CreateText(Transform parent, string name, UITextRole role)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<RectTransform>();
        var t = go.AddComponent<TextMeshProUGUI>();
        StyleText(t, role);
        t.alignment = TextAlignmentOptions.MidlineLeft;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.overflowMode = TextOverflowModes.Ellipsis;
        t.raycastTarget = false;
        return t;
    }

    /// <summary>Panel / modal background, optionally with a thin accent line along its top.</summary>
    public void StylePanel(Image background, UIAccent? topAccent = null)
    {
        background.color = panelColor;
        if (topAccent.HasValue) AddAccentLine(background.rectTransform, Accent(topAccent.Value), top: true);
    }

    /// <summary>Card (row, toast, HUD pill) background, optionally with an accent bar on the left.</summary>
    public void StyleCard(Image background, Color color, UIAccent? leftAccent = null)
    {
        background.color = color;
        if (leftAccent.HasValue) AddAccentLine(background.rectTransform, Accent(leftAccent.Value), top: false);
    }

    /// <summary>Thin accent: a bar on the left edge, or a line along the top edge.</summary>
    public Image AddAccentLine(RectTransform parent, Color color, bool top)
    {
        var go = new GameObject(top ? "AccentTop" : "AccentLeft");
        go.transform.SetParent(parent, false);
        var rt = go.AddComponent<RectTransform>();
        if (top)
        {
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(0f, Mathf.Max(1f, accentThickness * 0.67f));
        }
        else
        {
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 0.5f);
            rt.sizeDelta = new Vector2(accentThickness, 0f);
        }
        var img = go.AddComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    /// <summary>Button colours (normal / hover / pressed / disabled) and its label.</summary>
    public void StyleButton(Button button, UIButtonKind kind)
    {
        var img = button.targetGraphic as Image ?? button.GetComponent<Image>();
        if (img != null)
        {
            img.color = Color.white; // tint comes from the ColorBlock
            button.targetGraphic = img;
        }
        Color baseColor = kind == UIButtonKind.Primary ? buttonPrimary
                        : kind == UIButtonKind.Secondary ? buttonSecondary : buttonDisabled;
        var colors = button.colors;
        colors.normalColor = baseColor;
        colors.highlightedColor = Scale(baseColor, buttonHoverBrighten);
        colors.selectedColor = baseColor;
        colors.pressedColor = Scale(baseColor, buttonPressedDarken);
        colors.disabledColor = buttonDisabled;
        colors.colorMultiplier = 1f;
        colors.fadeDuration = buttonFadeDuration;
        button.colors = colors;
        button.interactable = kind != UIButtonKind.Disabled;

        var label = button.GetComponentInChildren<TMP_Text>(true);
        if (label != null)
        {
            StyleText(label, UITextRole.Heading);
            label.fontSize = bodySize;
            label.color = kind == UIButtonKind.Disabled ? textDisabled : textPrimary;
        }
    }

    /// <summary>New themed button with a centred label.</summary>
    public Button CreateButton(Transform parent, string label, UIButtonKind kind)
    {
        var go = new GameObject("Button_" + label);
        go.transform.SetParent(parent, false);
        go.AddComponent<RectTransform>();
        var img = go.AddComponent<Image>();
        var button = go.AddComponent<Button>();
        button.targetGraphic = img;
        var t = CreateText(go.transform, "Label", UITextRole.Body);
        t.alignment = TextAlignmentOptions.Center;
        t.text = label;
        var trt = t.rectTransform;
        trt.anchorMin = Vector2.zero;
        trt.anchorMax = Vector2.one;
        trt.offsetMin = Vector2.zero;
        trt.offsetMax = Vector2.zero;
        StyleButton(button, kind);
        return button;
    }

    static Color Scale(Color c, float k) => new Color(Mathf.Clamp01(c.r * k), Mathf.Clamp01(c.g * k), Mathf.Clamp01(c.b * k), c.a);
}
