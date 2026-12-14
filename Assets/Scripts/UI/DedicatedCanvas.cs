using UnityEngine;

/// <summary>
/// Marks a Canvas that belongs to a single widget (credits HUD, scanner
/// readout, shop, toasts, bug report...). Auto-built HUD pieces that look for
/// "a screen canvas to live in" must skip it, or they inherit its sorting
/// (e.g. the minimap drawn above every panel) and its fades.
/// Use <see cref="FindSharedOverlayCanvas"/> instead of FindFirstObjectByType&lt;Canvas&gt;().
/// </summary>
[DisallowMultipleComponent]
public class DedicatedCanvas : MonoBehaviour
{
    /// <summary>
    /// The shared HUD canvas: active, screen-space, root, not dedicated to a
    /// widget; the lowest sorting order wins (panels and modals sort higher).
    /// Null if none.
    /// </summary>
    public static Canvas FindSharedOverlayCanvas()
    {
        Canvas best = null;
        foreach (var c in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
        {
            if (!c.isRootCanvas || c.renderMode == RenderMode.WorldSpace || !c.isActiveAndEnabled) continue;
            if (c.GetComponent<DedicatedCanvas>() != null) continue;
            if (best == null || c.sortingOrder < best.sortingOrder) best = c;
        }
        return best;
    }
}
