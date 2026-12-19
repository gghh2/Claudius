using UnityEngine;

/// <summary>
/// The player's status HUD (survival gauges, stamina, craft goal) over a panel that keeps it
/// (<see cref="UnifiedUIManager.TryGetStatusHudPanel"/>: inventory, craft; BUG-20261218-114946):
/// the HUD canvases go just above the panel (its veil included) and each widget stays out of the panel's frame,
/// shrunk towards the screen's bottom-left corner when it would overlap it, hidden when even
/// <see cref="MinScale"/> is not enough. Read-only, computed once per frame; presentation only.
/// </summary>
public static class StatusHudOverPanel
{
    /// <summary>Below this scale the widget is hidden rather than shrunk.</summary>
    public const float MinScale = 0.6f;
    /// <summary>Gap kept between a widget and the panel's frame (screen pixels).</summary>
    const float Margin = 10f;
    const float FullScreenFraction = 0.95f;
    const int MaxFrameDepth = 3;

    static readonly Vector3[] Corners = new Vector3[4];
    static int cachedFrame = -1;
    static bool active;
    static bool hasFrame;
    static Rect frameRect;
    static int panelOrder;
    static Camera frameCamera;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        cachedFrame = -1;
        active = hasFrame = false;
        frameCamera = null;
    }

    /// <summary>A panel that keeps the status HUD is open.</summary>
    public static bool Active { get { Refresh(); return active; } }

    /// <summary>Sorting order for a HUD canvas whose usual order is <paramref name="hudOrder"/>: just above the panel while one keeps the HUD.</summary>
    public static int SortingOrder(int hudOrder)
    {
        Refresh();
        return active ? Mathf.Max(hudOrder, panelOrder + 1) : hudOrder;
    }

    /// <summary>
    /// Scale for a widget whose box (screen pixels at scale 1) starts at <paramref name="origin"/> (bottom-left corner)
    /// and grows from that corner by <paramref name="size"/> times the scale: 1 when it does not overlap the panel's frame
    /// (or no panel keeps the HUD), the largest scale that keeps it left of or below the frame otherwise,
    /// 0 when that would be under <see cref="MinScale"/> (hide the widget).
    /// </summary>
    public static float FitScale(Vector2 origin, Vector2 size)
    {
        Refresh();
        if (!active || !hasFrame) return 1f;
        Rect f = frameRect;
        bool clear = origin.x + size.x + Margin <= f.xMin || origin.y + size.y + Margin <= f.yMin
                     || origin.x >= f.xMax + Margin || origin.y >= f.yMax + Margin;
        if (clear) return 1f;
        float sx = size.x > 0f ? (f.xMin - Margin - origin.x) / size.x : 0f;
        float sy = size.y > 0f ? (f.yMin - Margin - origin.y) / size.y : 0f;
        float s = Mathf.Min(1f, Mathf.Max(sx, sy));
        return s >= MinScale ? s : 0f;
    }

    static void Refresh()
    {
        if (cachedFrame == Time.frameCount) return;
        cachedFrame = Time.frameCount;
        active = UnifiedUIManager.TryGetStatusHudPanel(out GameObject panel, out panelOrder);
        hasFrame = active && TryFrameRect(panel, out frameRect);
    }

    /// <summary>Screen rectangle of the panel's frame: its root, or, when the root covers the screen (veil), its largest child that does not.</summary>
    static bool TryFrameRect(GameObject panel, out Rect rect)
    {
        rect = default;
        if (!(panel.transform is RectTransform rt)) return false;
        Canvas c = panel.GetComponentInParent<Canvas>();
        frameCamera = c != null && c.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay ? c.rootCanvas.worldCamera : null;
        RectTransform frame = GamePanelFrame.FindIn(panel);   // the player panels' shared frame
        if (frame == null) frame = FindFrame(rt, 0);
        if (frame == null) return false;
        rect = ScreenRect(frame);
        return rect.width > 0f && rect.height > 0f;
    }

    static RectTransform FindFrame(RectTransform rt, int depth)
    {
        if (!IsFullScreen(ScreenRect(rt))) return rt;
        if (depth >= MaxFrameDepth) return null;

        RectTransform best = null;
        float bestArea = 0f;
        foreach (Transform child in rt)
        {
            if (!child.gameObject.activeInHierarchy || !(child is RectTransform crt) || child.GetComponent<ItemTooltip>() != null) continue;
            Rect r = ScreenRect(crt);
            if (IsFullScreen(r)) continue;
            float area = r.width * r.height;
            if (area > bestArea) { bestArea = area; best = crt; }
        }
        if (best != null) return best;

        foreach (Transform child in rt)
        {
            if (!child.gameObject.activeInHierarchy || !(child is RectTransform crt)) continue;
            RectTransform inner = FindFrame(crt, depth + 1);
            if (inner != null) return inner;
        }
        return null;
    }

    static bool IsFullScreen(Rect r) =>
        r.width >= Screen.width * FullScreenFraction && r.height >= Screen.height * FullScreenFraction;

    static Rect ScreenRect(RectTransform rt)
    {
        rt.GetWorldCorners(Corners);
        Vector2 a = RectTransformUtility.WorldToScreenPoint(frameCamera, Corners[0]);
        Vector2 b = RectTransformUtility.WorldToScreenPoint(frameCamera, Corners[2]);
        return Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
    }
}
