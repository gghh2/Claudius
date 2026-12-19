using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Name of another player over its avatar, drawn like the NPC names (<see cref="NPCNameDisplay"/>): a plate in the
/// screen overlay of <see cref="SpeechBubbles"/>, theme font, bounded size, kept inside the screen, with a small
/// muted line under the name (« en conversation avec … »). F7 BUG-20261218-203830: the old label was a world-space
/// text, larger and slanted with the camera. Plain class owned by <see cref="NetworkAvatar"/> (remote avatars only).
/// </summary>
public sealed class NetworkAvatarNameTag
{
    // Same look as NPCNameDisplay (canvas units of the 1080-high overlay).
    const float NameFontSize = 18f;
    const string SubSizeTag = "<size=78%>";
    const float PadX = 9f, PadY = 3f;
    const float PlateAlpha = 0.7f;
    const float ReferenceDistance = 7f;
    const float MinScale = 0.85f, MaxScale = 1.1f;
    const float ScreenMargin = 12f;
    const float FadeInSpeed = 1f / 0.15f, FadeOutSpeed = 1f / 0.25f;

    RectTransform root;
    CanvasGroup group;
    TextMeshProUGUI label;
    string shownText;
    float alpha;

    /// <summary>Text of the tag: the name, then an optional muted sub line (null: none).</summary>
    public static string Compose(string name, string subLine)
    {
        if (string.IsNullOrEmpty(subLine)) return name ?? "";
        string muted = UIThemeApplier.Hex(UITheme.Current.textMuted);
        return $"{name}\n{SubSizeTag}<i><color=#{muted}>{subLine}</color></i></size>";
    }

    /// <summary>Per frame: shows (fading) the tag at <paramref name="anchor"/> when <paramref name="want"/>.</summary>
    public void Tick(Camera cam, Vector3 anchor, bool want, string text)
    {
        want &= cam != null && !SpeechBubbles.HiddenByUI();
        if (!want && alpha <= 0f)
        {
            if (root != null && root.gameObject.activeSelf) root.gameObject.SetActive(false);
            return;
        }
        if (root == null) Build();
        if (root == null) return;
        if (want && !root.gameObject.activeSelf) root.gameObject.SetActive(true);
        if (text != shownText)
        {
            shownText = text;
            label.text = text;
            LayoutRebuilder.ForceRebuildLayoutImmediate(root);
        }
        bool placed = cam != null && Place(cam, anchor);
        if (!placed) alpha = 0f;
        else alpha = Mathf.MoveTowards(alpha, want ? 1f : 0f, (want ? FadeInSpeed : FadeOutSpeed) * Time.unscaledDeltaTime);
        group.alpha = alpha;
        bool active = alpha > 0f || want;
        if (root.gameObject.activeSelf != active) root.gameObject.SetActive(active);
    }

    public void Destroy()
    {
        if (root != null) Object.Destroy(root.gameObject);
        root = null;
    }

    void Build()
    {
        SpeechBubbles.GetOverlay(out RectTransform parent, out _, out _);
        if (parent == null) return;
        UITheme theme = UITheme.Current;
        var go = new GameObject("PlayerNameTag", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        go.transform.SetAsFirstSibling(); // under the speech bubbles
        root = (RectTransform)go.transform;
        root.anchorMin = root.anchorMax = Vector2.zero;
        root.pivot = new Vector2(0.5f, 0f);

        group = go.AddComponent<CanvasGroup>();
        group.interactable = false;
        group.blocksRaycasts = false;
        group.alpha = 0f;

        var plate = go.AddComponent<Image>();
        plate.sprite = SpeechBubble.PlateSprite();
        plate.type = Image.Type.Sliced;
        Color background = theme.toastColor;
        background.a = PlateAlpha;
        plate.color = background;
        plate.raycastTarget = false;

        var fitter = go.AddComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        var layout = go.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(Mathf.RoundToInt(PadX), Mathf.RoundToInt(PadX), Mathf.RoundToInt(PadY), Mathf.RoundToInt(PadY));
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;

        var textGo = new GameObject("Text", typeof(RectTransform));
        textGo.transform.SetParent(go.transform, false);
        label = textGo.AddComponent<TextMeshProUGUI>();
        if (theme.font != null) label.font = theme.font;
        label.fontSize = NameFontSize;
        label.color = theme.textPrimary;
        label.alignment = TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.raycastTarget = false;
        shownText = null;
        go.SetActive(false);
    }

    bool Place(Camera cam, Vector3 world)
    {
        Vector3 sp = cam.WorldToScreenPoint(world);
        if (sp.z <= cam.nearClipPlane) return false;
        SpeechBubbles.GetOverlay(out _, out float canvasScale, out Vector2 canvasSize);
        float distance = Vector3.Distance(cam.transform.position, world);
        float scale = Mathf.Clamp(ReferenceDistance / Mathf.Max(0.1f, distance), MinScale, MaxScale);
        root.localScale = new Vector3(scale, scale, 1f);
        Vector2 size = root.rect.size * scale;
        Vector2 p = new Vector2(sp.x, sp.y) / Mathf.Max(0.0001f, canvasScale);
        float minX = ScreenMargin + size.x * 0.5f, maxX = canvasSize.x - ScreenMargin - size.x * 0.5f;
        float x = maxX < minX ? canvasSize.x * 0.5f : Mathf.Clamp(p.x, minX, maxX);
        float y = Mathf.Clamp(p.y, ScreenMargin, Mathf.Max(ScreenMargin, canvasSize.y - ScreenMargin - size.y));
        root.anchoredPosition = new Vector2(x, y);
        return true;
    }
}
