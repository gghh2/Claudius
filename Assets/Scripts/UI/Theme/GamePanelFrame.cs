using UnityEngine;

/// <summary>
/// The one frame shared by the player's panels reached from the tab bar (<see cref="PanelTabBar"/>):
/// Inventaire, Fabriquer, Carnet, Missions, Journal, Carte. Same design size, same place (centred),
/// same screen fit: switching tabs no longer makes the window jump, and the tab bar sits at the same height.
/// <see cref="Size"/> is driven by the most demanding content: the missions list + detail (was 1040 x 680)
/// with room to spare, and an aspect (1.6) close to the open notebook with its bookmarks (1600 x 1040),
/// letterboxed inside it. Height-wise the frame always takes the theme scale (65 % of the screen height):
/// room is left above for the tab bar and beside it for the status HUD, on 16:9 as on 21:9.
/// The component itself is a marker on the frame's RectTransform: the tab bar and the status HUD
/// (<see cref="StatusHudOverPanel"/>) look for it rather than guessing the frame.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public class GamePanelFrame : MonoBehaviour
{
    /// <summary>Design size of every player panel, in theme reference units (<see cref="UITheme.referenceResolution"/>).</summary>
    public static readonly Vector2 Size = new Vector2(1120f, 700f);
    /// <summary>Most of the screen the frame may take (only bites on unusual aspects; the theme scale caps it first).</summary>
    public const float MaxHeightFraction = 0.86f;
    public const float MaxWidthFraction = 0.92f;

    /// <summary>
    /// Centres <paramref name="frame"/> in its parent at <see cref="Size"/>, scaled to the screen like every themed panel,
    /// and marks it as the panel's frame. Children laid out against the rect follow (anchors, offsets).
    /// </summary>
    public static UIScreenFit Apply(RectTransform frame)
    {
        if (frame == null) return null;
        var centre = new Vector2(0.5f, 0.5f);
        UIThemeApplier.Place(frame, centre, centre, centre, Vector2.zero, Size);
        if (frame.GetComponent<GamePanelFrame>() == null) frame.gameObject.AddComponent<GamePanelFrame>();
        return UIScreenFit.Apply(frame, Size, MaxHeightFraction, MaxWidthFraction, capAtReferenceScale: true);
    }

    /// <summary>Uniform scale that fits content of <paramref name="contentSize"/> (reference units) inside the frame (letterbox).</summary>
    public static float FitInside(Vector2 contentSize)
    {
        if (contentSize.x <= 0f || contentSize.y <= 0f) return 1f;
        return Mathf.Min(Size.x / contentSize.x, Size.y / contentSize.y);
    }

    /// <summary>The marked frame under a panel's root (itself included), active ones only; null when the panel has none.</summary>
    public static RectTransform FindIn(GameObject panel)
    {
        if (panel == null) return null;
        GamePanelFrame frame = panel.GetComponentInChildren<GamePanelFrame>(false);
        return frame != null ? (RectTransform)frame.transform : null;
    }
}
