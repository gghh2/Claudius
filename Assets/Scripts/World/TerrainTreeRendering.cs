using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Terrain "trees" here are ordinary meshes (rocks, bushes, alien plants), not
/// SpeedTree: Unity's terrain billboards cannot render them under URP and draw
/// dark-blue blobs past the billboard distance. Keep them as full meshes at any
/// distance (the fog hides them far away anyway), on every terrain of every scene.
/// </summary>
public static class TerrainTreeRendering
{
    const float FullMeshDistance = 2000f;
    const int MaxFullMeshTrees = 10000;
    // Measured (Unity 6.3, URP): prototypes with a LODGroup ignore treeDistance, only their LOD
    // screen heights cull them, and each terrain tree costs one draw call. The big jungle trees
    // stop their mesh LODs at a handoff height; FarForestRenderer draws them farther away as
    // instanced impostors (Tools/Claudius/Rendering/Bake Impostors).
    const float TreeDrawDistance = 600f;
    const float DetailDrawDistance = 70f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        ApplyToAllTerrains();
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => ApplyToAllTerrains();

    public static void ApplyToAllTerrains()
    {
        // Herbes / fougères (shader Claudius/FoliageURP) : fondu tramé avant la limite d'affichage
        // des détails, pour qu'elles n'apparaissent pas d'un coup.
        Shader.SetGlobalVector("_ClaudiusDetailFade", new Vector4(DetailDrawDistance * 0.72f, DetailDrawDistance * 0.95f, 0f, 0f));
        foreach (Terrain terrain in Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None))
        {
            terrain.treeBillboardDistance = FullMeshDistance;
            terrain.treeMaximumFullLODCount = MaxFullMeshTrees;
            terrain.treeDistance = TreeDrawDistance;
            terrain.detailObjectDistance = DetailDrawDistance;
        }
    }
}
