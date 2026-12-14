using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Places (QuestZone.zoneName) the player has discovered in the current game.
/// Cleared each time the Game scene loads (new game), restored from the save by
/// SaveGameManager. Read by QuestZone (first-visit toast) and DiscoveredPlaceMarker.
/// </summary>
public static class PlaceDiscovery
{
    static readonly HashSet<string> discovered = new HashSet<string>();
    static bool hooked;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        discovered.Clear();
        hooked = false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Hook()
    {
        if (hooked) return;
        hooked = true;
        // A save is applied after the scene load (GameLoadingManager waits), so
        // clearing here never erases restored discoveries.
        SceneManager.sceneLoaded += (scene, mode) => { if (scene.name == SceneNames.Game) discovered.Clear(); };
    }

    // Renamed zones are stored under their new id (old saves: "Hangar" -> "grange").
    public static bool IsDiscovered(string placeId) => !string.IsNullOrEmpty(placeId) && discovered.Contains(ZoneIdAliases.Resolve(placeId));

    /// <summary>True if the place was not known yet.</summary>
    public static bool MarkDiscovered(string placeId) => !string.IsNullOrEmpty(placeId) && discovered.Add(ZoneIdAliases.Resolve(placeId));

    public static PlaceDiscoverySaveData GetSaveData() => new PlaceDiscoverySaveData { places = new List<string>(discovered) };

    /// <summary>Replaces the discoveries with the saved ones (null = old save without them: none).</summary>
    public static void LoadSaveData(PlaceDiscoverySaveData data)
    {
        discovered.Clear();
        if (data == null || data.places == null) return;
        // Old saves may hold pre-rename ids ("Hangar" = "grange", see ZoneIdAliases).
        foreach (string place in data.places) MarkDiscovered(ZoneIdAliases.Resolve(place));
    }
}

[System.Serializable]
public class PlaceDiscoverySaveData
{
    public List<string> places = new List<string>();
}
