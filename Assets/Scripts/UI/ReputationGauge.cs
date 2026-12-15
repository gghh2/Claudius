using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Small horizontal gauge of a hamlet's regard (SPEC_reputation, user decision 1): a dark track, a mark
/// in the middle (unknown, 0), and a bar growing right (liked) or left (distrusted) from it, coloured by
/// tier with the <see cref="UITheme"/> accents. Built at runtime under any RectTransform.
/// </summary>
public class ReputationGauge
{
    public RectTransform Root { get; private set; }
    Image fill;

    /// <summary>Tier colour: error red (wary), warning orange (cold), muted (neutral), success green (liked), credits gold (one of us).</summary>
    public static Color ColorFor(ReputationTier t)
    {
        UITheme theme = UITheme.Current;
        switch (t)
        {
            case ReputationTier.Wary: return theme.accentError;
            case ReputationTier.Cold: return theme.accentWarning;
            case ReputationTier.Liked: return theme.accentSuccess;
            case ReputationTier.OneOfUs: return theme.accentCredits;
            default: return theme.textMuted;
        }
    }

    public static ReputationGauge Create(Transform parent, Vector2 size)
    {
        var g = new ReputationGauge();
        var rootGo = new GameObject("ReputationGauge", typeof(RectTransform));
        rootGo.transform.SetParent(parent, false);
        g.Root = (RectTransform)rootGo.transform;
        g.Root.anchorMin = g.Root.anchorMax = new Vector2(0.5f, 0.5f);
        g.Root.pivot = new Vector2(0f, 0.5f);
        g.Root.sizeDelta = size;

        // Track: card colour framed by a light line, readable over the dark map and the fog.
        Image track = rootGo.AddComponent<Image>();
        Color card = UITheme.Current.cardColor;
        track.color = new Color(card.r, card.g, card.b, 0.95f);
        track.raycastTarget = false;
        Color frame = UITheme.Current.textMuted;
        rootGo.AddComponent<Outline>().effectColor = new Color(frame.r, frame.g, frame.b, 0.55f);

        g.fill = NewChild(g.Root, "Fill", Color.white);
        Image mid = NewChild(g.Root, "Middle", UITheme.Current.textPrimary);
        RectTransform m = mid.rectTransform;
        m.anchorMin = new Vector2(0.5f, 0f);
        m.anchorMax = new Vector2(0.5f, 1f);
        m.sizeDelta = new Vector2(1.5f, 2f);
        m.anchoredPosition = Vector2.zero;
        return g;
    }

    /// <summary>Shows <paramref name="score"/> (-100..+100).</summary>
    public void Set(float score)
    {
        float t = Mathf.Clamp(score, HamletReputation.MinScore, HamletReputation.MaxScore) / (2f * HamletReputation.MaxScore);
        RectTransform r = fill.rectTransform;
        r.anchorMin = new Vector2(Mathf.Min(0.5f, 0.5f + t), 0f);
        r.anchorMax = new Vector2(Mathf.Max(0.5f, 0.5f + t), 1f);
        r.offsetMin = r.offsetMax = Vector2.zero;
        fill.color = ColorFor(HamletReputation.TierOf(score));
    }

    public void SetActive(bool active) => Root.gameObject.SetActive(active);

    static Image NewChild(RectTransform parent, string name, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        Image img = go.AddComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
        return img;
    }
}
