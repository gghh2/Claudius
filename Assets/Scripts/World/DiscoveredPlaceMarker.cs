using UnityEngine;

/// <summary>
/// Shows this QuestZone on the mini-map once the player has discovered it
/// (live or restored from the save). Put on villages and major sites.
/// </summary>
[RequireComponent(typeof(QuestZone))]
public class DiscoveredPlaceMarker : MonoBehaviour
{
    const float CheckInterval = 1f;

    [SerializeField] Color color = new Color(1f, 0.75f, 0.3f);

    QuestZone zone;
    MiniMap shownOn;
    float nextCheck;

    void Awake() { zone = GetComponent<QuestZone>(); }

    void Update()
    {
        if (Time.unscaledTime < nextCheck) return;
        nextCheck = Time.unscaledTime + CheckInterval;

        MiniMap map = MiniMap.Instance;
        bool show = map != null && zone.IsDiscovered;
        if (show && shownOn != map)
        {
            map.SetMarker(zone.zoneName, transform.position, color);
            shownOn = map;
        }
        else if (!show && shownOn != null)
        {
            shownOn.RemoveMarker(zone.zoneName);
            shownOn = null;
        }
    }

    void OnDestroy()
    {
        if (shownOn != null) shownOn.RemoveMarker(zone.zoneName);
    }
}
