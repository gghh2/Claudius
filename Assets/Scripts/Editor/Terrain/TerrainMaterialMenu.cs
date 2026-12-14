using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Switches the material template of every terrain of the open scene(s) between the
/// hex-tiled terrain material (Claudius/TerrainLitHexTiled: no visible texture repetition)
/// and URP's default terrain material. Undo-able; marks the scene dirty: save it afterwards.
///
/// Hex tiling itself can also be toggled on the material (Enable Hex Tiling) without
/// changing the terrains.
/// </summary>
public static class TerrainMaterialMenu
{
    const string HexTiledMaterialPath = "Assets/Materials/Terrain/TerrainHexTiled.mat";
    const string UrpDefaultMaterialPath = "Packages/com.unity.render-pipelines.universal/Runtime/Materials/TerrainLit.mat";

    [MenuItem("Tools/Claudius/Terrain/Use Hex-Tiled Material")]
    static void UseHexTiled() => Assign(HexTiledMaterialPath);

    [MenuItem("Tools/Claudius/Terrain/Use URP Default Material")]
    static void UseUrpDefault() => Assign(UrpDefaultMaterialPath);

    [MenuItem("Tools/Claudius/Terrain/Select Hex-Tiled Material")]
    static void SelectHexTiled()
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(HexTiledMaterialPath);
        if (material == null)
        {
            Debug.LogError($"[Terrain] Material not found: {HexTiledMaterialPath}");
            return;
        }
        Selection.activeObject = material;
        EditorGUIUtility.PingObject(material);
    }

    static void Assign(string materialPath)
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
        if (material == null)
        {
            Debug.LogError($"[Terrain] Material not found: {materialPath}");
            return;
        }

        Terrain[] terrains = Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        if (terrains.Length == 0)
        {
            Debug.LogWarning("[Terrain] No terrain in the open scene(s).");
            return;
        }

        Undo.RecordObjects(terrains, $"Terrain material: {material.name}");
        int changed = 0;
        foreach (Terrain terrain in terrains)
        {
            if (terrain.materialTemplate == material)
                continue;
            terrain.materialTemplate = material;
            EditorUtility.SetDirty(terrain);
            EditorSceneManager.MarkSceneDirty(terrain.gameObject.scene);
            changed++;
        }

        Debug.Log($"[Terrain] Material template '{material.name}' set on {changed}/{terrains.Length} terrain(s)."
                  + (changed > 0 ? " Save the scene to keep it." : ""));
    }
}
