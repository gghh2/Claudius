using UnityEngine;

/// <summary>
/// Runtime counterpart of the editor auto mode, for objects spawned in play mode: call
/// <see cref="Apply"/> once right after instantiating a world prop. Eligible renderers
/// touching the terrain get their twin materials from the baked
/// <see cref="TerrainBlendMaterialMap"/> (no material is created at runtime; a material
/// without a twin is left alone). One-off cost, nothing per frame.
///
/// Everything placed in the editor (villages, campfires, rocks, vegetation prototypes) is
/// already handled at edit time by TerrainBlendAuto: this is only for runtime spawns.
/// </summary>
public static class TerrainBlendRuntime
{
    static TerrainBlendMaterialMap s_Map;
    static bool s_Loaded;

    static TerrainBlendMaterialMap Map
    {
        get
        {
            if (!s_Loaded)
            {
                s_Loaded = true;
                s_Map = Resources.Load<TerrainBlendMaterialMap>(TerrainBlendMaterialMap.ResourceName);
            }
            return s_Map;
        }
    }

    /// <summary>Swaps the eligible materials of root's renderers to their twins. Returns the count swapped.</summary>
    public static int Apply(GameObject root)
    {
        if (root == null || Map == null) return 0;
        int swapped = 0;
        foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (TerrainBlendEligibility.IsExcludedRenderer(renderer)) continue;
            if (!TerrainBlendEligibility.TouchesTerrain(renderer.bounds)) continue;

            Material[] materials = renderer.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < materials.Length; i++)
            {
                if (TerrainBlendEligibility.Classify(materials[i]) != TerrainBlendEligibility.MaterialVerdict.Eligible) continue;
                if (!Map.TryGetTwin(materials[i], out Material twin)) continue;
                materials[i] = twin;
                changed = true;
                swapped++;
            }
            if (changed) renderer.sharedMaterials = materials;
        }
        return swapped;
    }
}
