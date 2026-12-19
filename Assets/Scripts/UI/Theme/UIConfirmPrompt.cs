using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Themed yes / no prompt drawn over a host panel (overwrite a save, delete
/// it, load and lose progress...). Self-contained: it does not need
/// ConfirmationDialogManager (absent from MainMenu.unity) nor UnifiedUIManager.
/// One prompt per host; showing a new one replaces the previous one.
/// </summary>
public static class UIConfirmPrompt
{
    const string OverlayName = "ConfirmPrompt";
    static readonly Vector2 CardSize = new Vector2(560f, 230f);

    public static bool IsOpen(Transform host) => host != null && host.Find(OverlayName) != null;

    static Transform lastHost;

    /// <summary>
    /// A prompt is up (the last one shown, still there): Échap / pad B are its « Annuler » (its host closes
    /// it), so UnifiedUIManager leaves them alone (they used to close the save menu behind it).
    /// </summary>
    public static bool OwnsEscape => lastHost != null && IsOpen(lastHost);

    public static void Close(Transform host)
    {
        Transform existing = host != null ? host.Find(OverlayName) : null;
        if (existing != null) UnityEngine.Object.Destroy(existing.gameObject);
    }

    /// <param name="destructive">Red accent (delete, overwrite) instead of the default one.</param>
    public static void Show(Transform host, string title, string message, string confirmLabel,
                            Action onConfirm, bool destructive = false, Action onCancel = null)
    {
        if (host == null) return;
        Close(host);
        lastHost = host;
        UITheme theme = UITheme.Current;

        // Dimmer over the whole host: blocks clicks on the panel behind.
        var overlay = new GameObject(OverlayName, typeof(RectTransform), typeof(Image));
        overlay.transform.SetParent(host, false);
        overlay.transform.SetAsLastSibling();
        UIThemeApplier.Stretch((RectTransform)overlay.transform);
        overlay.GetComponent<Image>().color = theme.dimmerColor;

        var card = new GameObject("Card", typeof(RectTransform), typeof(Image));
        card.transform.SetParent(overlay.transform, false);
        var cardRT = (RectTransform)card.transform;
        UIThemeApplier.Place(cardRT, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, CardSize);
        UIThemeApplier.Panel(card.GetComponent<Image>(), destructive ? UIAccent.Error : UIAccent.Default, alpha: 1f);

        TextMeshProUGUI titleText = theme.CreateText(cardRT, "Title", UITextRole.Heading);
        titleText.fontStyle = FontStyles.Bold;
        titleText.text = title;
        UIThemeApplier.Place(titleText.rectTransform, new Vector2(0f, 1f), Vector2.one, new Vector2(0.5f, 1f),
            new Vector2(0f, -22f), new Vector2(-2f * 28f, 30f));

        TextMeshProUGUI body = theme.CreateText(cardRT, "Message", UITextRole.Muted);
        body.text = message;
        body.textWrappingMode = TextWrappingModes.Normal;
        body.alignment = TextAlignmentOptions.TopLeft;
        UIThemeApplier.Stretch(body.rectTransform, new Vector2(28f, 84f), new Vector2(28f, 62f));

        Button cancel = theme.CreateButton(cardRT, "Annuler", UIButtonKind.Secondary);
        UIThemeApplier.Place((RectTransform)cancel.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
            new Vector2(-28f - 190f - 12f, 22f), new Vector2(150f, 44f));
        cancel.onClick.AddListener(() => { Close(host); onCancel?.Invoke(); });

        Button confirm = theme.CreateButton(cardRT, confirmLabel, UIButtonKind.Primary);
        UIThemeApplier.Place((RectTransform)confirm.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
            new Vector2(-28f, 22f), new Vector2(190f, 44f));
        if (destructive)
        {
            Color e = theme.accentError;
            Color baseColor = new Color(e.r * 0.55f, e.g * 0.45f, e.b * 0.45f, 1f);
            var colors = confirm.colors;
            colors.normalColor = baseColor;
            colors.selectedColor = baseColor;
            colors.highlightedColor = new Color(Mathf.Clamp01(baseColor.r * theme.buttonHoverBrighten),
                Mathf.Clamp01(baseColor.g * theme.buttonHoverBrighten), Mathf.Clamp01(baseColor.b * theme.buttonHoverBrighten), 1f);
            colors.pressedColor = new Color(baseColor.r * 0.8f, baseColor.g * 0.8f, baseColor.b * 0.8f, 1f);
            confirm.colors = colors;
        }
        confirm.onClick.AddListener(() => { Close(host); onConfirm?.Invoke(); });

        // Pad: « Annuler » selected first (the row behind keeps the selection otherwise).
        var es = UnityEngine.EventSystems.EventSystem.current;
        if (GameInput.UsingPad && es != null) es.SetSelectedGameObject(cancel.gameObject);
    }
}
