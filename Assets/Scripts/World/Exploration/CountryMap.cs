using UnityEngine;

/// <summary>
/// The colonists' country map (<see cref="EquipmentCatalog.CountryMap"/>, bought from explorers, guides,
/// pedlars...). Owning it lifts the map fog around every hamlet and major place and along the main trails:
/// the player sees where things are, he still has to go there to discover them (their name only shows once
/// discovered, PlaceDiscovery). Applied by <see cref="MapExplorationTracker"/> once per game (the fog it lifts
/// goes into the saved exploration mask: nothing else to save).
/// </summary>
public static class CountryMap
{
    const float HamletRadius = 170f;
    const float MajorPlaceRadius = 110f;
    const float TrailRadius = 28f;
    const float TrailStep = 20f;

    /// <summary>The player owns the country map (multi: the player's own equipment when it lives on him).</summary>
    public static bool IsOwnedBy(GameObject player)
    {
        PlayerEquipment equipment = player != null ? player.GetComponentInChildren<PlayerEquipment>() : null;
        if (equipment == null) equipment = PlayerRegistry.LocalEquipment;
        return equipment != null && equipment.Has(EquipmentCatalog.CountryMap);
    }

    /// <summary>Lifts the fog where the map shows something (idempotent).</summary>
    public static void Reveal()
    {
        var hamlets = NPCHamlet.All;
        for (int i = 0; i < hamlets.Count; i++)
            if (hamlets[i] != null) MapExploration.Reveal(hamlets[i].GatheringPoint, HamletRadius);

        foreach (QuestZone zone in Object.FindObjectsByType<QuestZone>(FindObjectsSortMode.None))
            if (zone != null && zone.isMajorPlace) MapExploration.Reveal(zone.transform.position, MajorPlaceRadius);

        WorldPathNetwork network = Object.FindFirstObjectByType<WorldPathNetwork>();
        if (network != null && network.paths != null)
        {
            foreach (WorldPathNetwork.Path path in network.paths)
            {
                if (path == null || path.tier != PathTier.Main || path.points == null) continue;
                for (int i = 1; i < path.points.Count; i++)
                {
                    Vector3 a = path.points[i - 1], b = path.points[i];
                    int steps = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(a, b) / TrailStep));
                    for (int s = 0; s <= steps; s++) MapExploration.Reveal(Vector3.Lerp(a, b, s / (float)steps), TrailRadius);
                }
            }
        }
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.UI))
            Debug.Log("[Map] Carte du pays : brouillard levé autour des hameaux, des grands lieux et des sentiers.");
    }
}
