using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Mouse target on a world-map quest marker (<see cref="WorldMapUI"/>): hover
/// shows the quest's name, a click makes it the tracked quest. A press that
/// turned into a map drag is not a click.
/// </summary>
public class MapMarkerHit : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
{
    /// <summary>Pointer travel (px) beyond which the press was a drag, not a click.</summary>
    const float ClickSlop = 8f;

    /// <summary>Quest shown by this marker this frame; empty when the marker is not a quest.</summary>
    public string questId;
    public System.Action<MapMarkerHit> Clicked;
    public System.Action<MapMarkerHit, bool> Hovered;

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (Hovered != null) Hovered(this, true);
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        if (Hovered != null) Hovered(this, false);
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left) return;
        if ((eventData.position - eventData.pressPosition).sqrMagnitude > ClickSlop * ClickSlop) return;
        if (Clicked != null) Clicked(this);
    }
}
