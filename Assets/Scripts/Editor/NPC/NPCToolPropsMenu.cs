using UnityEditor;
using UnityEngine;

/// <summary>
/// Builds Resources/NPC/NPCToolProps.asset: the models of the NPC chore tools (re-runnable).
/// Only empty slots are filled, so grips tuned by hand are kept. A pack absent on this machine
/// leaves its slot empty: the primitive tool is used.
/// </summary>
public static class NPCToolPropsMenu
{
    const string AssetFolder = "Assets/Resources/NPC";
    const string AssetPath = AssetFolder + "/NPCToolProps.asset";

    const string AxePrefab = "Assets/Gardening_Tools_Pack_26_PBR_objects/Prefabs/Axe_001.prefab";
    const string SicklePrefab = "Assets/Gardening_Tools_Pack_26_PBR_objects/Prefabs/Sickle_001.prefab";
    // Broad blade (12 cm): reads as a hide scraper. Knife_002 is the narrower alternative.
    const string ScraperPrefab = "Assets/Gardening_Tools_Pack_26_PBR_objects/Prefabs/Knife_003.prefab";
    const string RodPrefab = "Assets/Prefabs/Props/Fishing/FishingRod.prefab";       // CC-BY-NC, see ArtSource/IMPORTED_ASSETS_LICENCES.txt
    const string LanternPrefab = "Assets/Prefabs/Props/Rustic/Hand_Lantern.prefab";   // ours (Blender), same family as the wall lantern
    const string BasketPrefab = "Assets/project/3D model Pack Baskets/Prefabs/light/Basket_01_light.prefab"; // pack not in the repository

    [MenuItem("Tools/Claudius/Characters/NPC - Tool Props")]
    public static void Build()
    {
        if (!AssetDatabase.IsValidFolder(AssetFolder)) AssetDatabase.CreateFolder("Assets/Resources", "NPC");
        var props = AssetDatabase.LoadAssetAtPath<NPCToolProps>(AssetPath);
        if (props == null)
        {
            props = ScriptableObject.CreateInstance<NPCToolProps>();
            AssetDatabase.CreateAsset(props, AssetPath);
        }
        int missing = 0;
        Fill(props.axe, AxePrefab, ref missing);
        Fill(props.sickle, SicklePrefab, ref missing);
        Fill(props.basket, BasketPrefab, ref missing);
        Fill(props.scraper, ScraperPrefab, ref missing);
        Fill(props.lantern, LanternPrefab, ref missing);
        Fill(props.rod, RodPrefab, ref missing);
        EditorUtility.SetDirty(props);
        AssetDatabase.SaveAssetIfDirty(props);
        Debug.Log($"[NPC] {AssetPath} : 6 outils, {missing} modèle(s) absent(s) (outil en primitives à la place).");
    }

    static void Fill(NPCToolProps.Entry entry, string path, ref int missing)
    {
        if (entry.prefab != null) return;
        entry.prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (entry.prefab == null)
        {
            missing++;
            Debug.LogWarning("[NPC] Modèle d'outil absent sur cette machine : " + path);
        }
    }
}
