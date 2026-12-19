// Assets/Scripts/World/TerrainLightmapGuard.cs
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// No terrain tile uses a baked or realtime lightmap: the world is lit live (sun, ambient, day / night cycle).
/// The central tile of Game.unity still carried a lightmap baked on 24 May 2026, before the world was rebuilt; with
/// realtime GI on, Unity refreshed it now and then and the whole tile came out blown-out white over the ground,
/// the lower part of the objects and the minimap (BUG-20261219-141651, found with the render probe: setting the
/// tile's lightmap index to none cleared it at once). The stale bake was also removed from the scene; this guard
/// keeps any tile (another scene, an old copy) from picking one up again.
/// </summary>
public static class TerrainLightmapGuard
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Install()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        Apply();
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Apply();

    /// <summary>Clears the lightmap of every terrain tile; returns how many had one.</summary>
    public static int Apply()
    {
        int cleared = 0;
        foreach (Terrain t in Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None))
        {
            if (t.lightmapIndex < 0 && t.realtimeLightmapIndex < 0) continue;
            t.lightmapIndex = -1;
            t.realtimeLightmapIndex = -1;
            cleared++;
        }
        if (cleared > 0) Debug.Log($"[Terrain] Lightmap retirée de {cleared} tuile(s) de terrain (éclairage en direct).");
        return cleared;
    }
}
