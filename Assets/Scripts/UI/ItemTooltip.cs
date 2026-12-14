using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Floating info card that follows the mouse over a panel (inventory cells): name,
/// category, then free text (description, characteristics). Built at runtime as the
/// last child of its panel so it draws above the panel's content; never blocks clicks.
/// </summary>
public class ItemTooltip : MonoBehaviour
{
    const float Width = 300f;
    const float Pad = 14f;
    static readonly Vector2 MouseOffset = new Vector2(18f, -18f);

    RectTransform rt;
    RectTransform panel;
    Canvas canvas;
    Image accent;
    TextMeshProUGUI title;
    TextMeshProUGUI category;
    TextMeshProUGUI body;

    /// <summary>Creates the (hidden) tooltip inside <paramref name="panel"/>.</summary>
    public static ItemTooltip Create(RectTransform panel)
    {
        UITheme theme = UITheme.Current;
        var go = new GameObject("ItemTooltip", typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
        go.transform.SetParent(panel, false);
        var tip = go.AddComponent<ItemTooltip>();
        tip.panel = panel;
        tip.rt = (RectTransform)go.transform;
        tip.rt.anchorMin = tip.rt.anchorMax = new Vector2(0.5f, 0.5f);
        tip.rt.pivot = new Vector2(0f, 1f);
        tip.rt.sizeDelta = new Vector2(Width, 0f);

        var bg = go.GetComponent<Image>();
        Color c = theme.panelColor;
        bg.color = new Color(c.r * 1.6f, c.g * 1.5f, c.b * 1.3f, 0.97f); // a little warmer than the panel
        bg.raycastTarget = false;
        var group = go.GetComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;

        var layout = go.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset((int)Pad, (int)Pad, (int)Pad + 2, (int)Pad);
        layout.spacing = 4f;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        var fitter = go.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        tip.accent = new GameObject("Accent", typeof(RectTransform), typeof(Image), typeof(LayoutElement)).GetComponent<Image>();
        tip.accent.transform.SetParent(go.transform, false);
        tip.accent.GetComponent<LayoutElement>().ignoreLayout = true;
        tip.accent.raycastTarget = false;
        UIThemeApplier.Place(tip.accent.rectTransform, new Vector2(0f, 1f), Vector2.one, new Vector2(0.5f, 1f),
            Vector2.zero, new Vector2(0f, theme.accentThickness));

        tip.category = theme.CreateText(go.transform, "Category", UITextRole.Label);
        tip.title = theme.CreateText(go.transform, "Title", UITextRole.Heading);
        tip.title.fontStyle = FontStyles.Bold;
        tip.title.textWrappingMode = TextWrappingModes.Normal;
        tip.body = theme.CreateText(go.transform, "Body", UITextRole.Small);
        tip.body.textWrappingMode = TextWrappingModes.Normal;
        tip.body.lineSpacing = 4f;
        foreach (TextMeshProUGUI t in new[] { tip.category, tip.title, tip.body })
        {
            t.raycastTarget = false;
            t.alignment = TextAlignmentOptions.TopLeft;
        }

        go.SetActive(false);
        return tip;
    }

    public void Show(string titleText, string categoryText, Color accentColor, string bodyText)
    {
        title.text = titleText;
        category.text = categoryText;
        category.color = accentColor;
        accent.color = accentColor;
        body.text = bodyText ?? "";
        body.gameObject.SetActive(!string.IsNullOrEmpty(bodyText));
        transform.SetAsLastSibling();
        gameObject.SetActive(true);
        Follow();
    }

    public void Hide()
    {
        if (gameObject.activeSelf) gameObject.SetActive(false);
    }

    void LateUpdate() => Follow();

    // Next to the mouse, kept inside the panel (flips left / up near the edges).
    void Follow()
    {
        if (canvas == null) canvas = panel.GetComponentInParent<Canvas>();
        Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        Vector2 local;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(panel, Input.mousePosition, cam, out local)) return;
        local -= panel.rect.center; // anchors are at the panel centre

        Vector2 size = new Vector2(Width, LayoutUtility.GetPreferredHeight(rt));
        Vector2 half = panel.rect.size * 0.5f;
        Vector2 pos = local + MouseOffset;
        if (pos.x + size.x > half.x - 8f) pos.x = local.x - MouseOffset.x - size.x;
        if (pos.y - size.y < -half.y + 8f) pos.y = local.y - MouseOffset.y + size.y;
        pos.x = Mathf.Clamp(pos.x, -half.x + 8f, Mathf.Max(-half.x + 8f, half.x - size.x - 8f));
        pos.y = Mathf.Clamp(pos.y, Mathf.Min(half.y - 8f, -half.y + size.y + 8f), half.y - 8f);
        rt.anchoredPosition = pos;
    }
}

/// <summary>Pointer enter / exit callbacks for a UI element (tooltips).</summary>
public class UIHoverHandler : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    public Action Entered;
    public Action Exited;

    public void OnPointerEnter(PointerEventData eventData) => Entered?.Invoke();
    public void OnPointerExit(PointerEventData eventData) => Exited?.Invoke();
    void OnDisable() => Exited?.Invoke();
}
