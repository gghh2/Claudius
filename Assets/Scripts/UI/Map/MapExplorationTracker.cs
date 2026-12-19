using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Reveals the exploration mask around the player (a few times per second,
/// not every frame): <see cref="WalkRadius"/> on foot, plus a patch around the point aimed with the
/// binoculars. Discovered places are revealed too, and so is what the player's country map
/// shows once he owns it (<see cref="CountryMap"/>). Added by MiniMap.
/// </summary>
public class MapExplorationTracker : MonoBehaviour
{
    public const float WalkRadius = 60f;
    public const float BinocularsRange = 400f;
    public const float BinocularsRadius = 45f;
    public const float PlaceRadius = 40f;
    const float Interval = 0.5f;
    const float PlaceCheckInterval = 2f;

    Transform player;
    Binoculars binoculars;
    float nextTick;
    float nextPlaceCheck;
    int lastGeneration = -1;
    readonly HashSet<string> revealedPlaces = new HashSet<string>();
    bool countryMapApplied;

    void Update()
    {
        if (Time.unscaledTime < nextTick) return;
        nextTick = Time.unscaledTime + Interval;

        // A load or a new game replaced the mask: places must be stamped again.
        if (MapExploration.Generation != lastGeneration)
        {
            revealedPlaces.Clear();
            countryMapApplied = false;
            lastGeneration = MapExploration.Generation;
        }

        if (player == null)
        {
            GameObject p = PlayerRegistry.LocalObject;
            if (p == null) return;
            player = p.transform.root;
            binoculars = player.GetComponentInChildren<Binoculars>();
        }

        MapExploration.Reveal(player.position, WalkRadius);
        RevealBinocularsTarget();

        if (Time.unscaledTime >= nextPlaceCheck)
        {
            nextPlaceCheck = Time.unscaledTime + PlaceCheckInterval;
            RevealDiscoveredPlaces();
            if (!countryMapApplied && CountryMap.IsOwnedBy(player.gameObject))
            {
                CountryMap.Reveal();
                countryMapApplied = true;
            }
        }
    }

    void RevealBinocularsTarget()
    {
        if (binoculars == null) binoculars = player.GetComponentInChildren<Binoculars>();
        if (binoculars == null || !binoculars.IsZooming) return;
        Camera cam = Camera.main;
        if (cam == null) return;
        if (Physics.Raycast(cam.transform.position, cam.transform.forward, out RaycastHit hit, BinocularsRange,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            MapExploration.Reveal(hit.point, BinocularsRadius);
    }

    void RevealDiscoveredPlaces()
    {
        foreach (QuestZone zone in FindObjectsByType<QuestZone>(FindObjectsSortMode.None))
        {
            if (zone == null || !zone.IsDiscovered || revealedPlaces.Contains(zone.zoneName)) continue;
            MapExploration.Reveal(zone.transform.position, PlaceRadius);
            revealedPlaces.Add(zone.zoneName);
        }
    }
}
