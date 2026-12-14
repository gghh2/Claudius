using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Vegetation
{
    /// <summary>
    /// Réglages d'aspect partagés, appliqués à chaque « Clear + Generate » (idempotents) :
    ///  - palette naturelle des couches de terrain vertes (teinte TerrainLayer.diffuseRemapMax,
    ///    honorée par le shader de terrain ; les textures ne sont pas retouchées) ;
    ///  - feuillage Jungle sur FoliageURP (vent, teinte olive) ;
    ///  - LOD cross-fade sur les prefabs Jungle (pas de « pop » à l'apparition).
    /// </summary>
    public static class VegetationLookTools
    {
        private const string JunglePrefabs = "Assets/Prefabs/Vegetation/Jungle";

        // Multiplicateurs de couleur (réf. photos jungle humide) : herbes vert profond peu jaune, sol
        // brun-rouge. Les couches du terrain sont des copies dans Assets/Settings/Terrain (même nom).
        private static readonly Dictionary<string, Color> LayerTints = new Dictionary<string, Color>
        {
            { "Grass_A_TerrainLayer", new Color(0.5f, 0.78f, 0.55f, 1f) },
            { "Grass_B_TerrainLayer", new Color(0.5f, 0.78f, 0.55f, 1f) },
            // Litière brune sous canopée (plus foncée, moins rosée) : couvre jusqu'à ~85 % du sol en forêt dense.
            { "Grass_Soil_TerrainLayer", new Color(0.62f, 0.5f, 0.4f, 1f) },
            { "Heather_TerrainLayer", new Color(0.9f, 0.88f, 0.82f, 1f) },
            // Paille sèche ramenée vers le brun-olive de litière (réf. 07/09) : plus de taches jaunes en clairière.
            { "Grass_Dry_TerrainLayer", new Color(0.55f, 0.58f, 0.4f, 1f) },
            // Roche gris-brun moyen-sombre (réf. montagnes humides) : les textures sources sont très
            // claires et virent au blanc « neige » sous l'étalonnage final ; le bleu lointain vient du ciel.
            { "Rock_TerrainLayer", new Color(0.62f, 0.58f, 0.54f, 1f) },
            { "rock_C_TerrainLayer", new Color(0.66f, 0.62f, 0.55f, 1f) },
        };

        [MenuItem("Tools/Claudius/Vegetation/Apply Natural Look (palette, jungle wind, LOD cross-fade)", priority = 61)]
        public static void ApplyAll()
        {
            ApplyTerrainLayerPalette();
            FoliageMaterialConverter.ApplyToJungleFoliage();
            EnableJungleCrossFade();
            AssetDatabase.SaveAssets();
        }

        public static int ApplyTerrainLayerPalette()
        {
            int changed = 0;
            var seen = new HashSet<TerrainLayer>();
            foreach (var terrain in Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None))
                foreach (var layer in terrain.terrainData.terrainLayers)
                {
                    if (layer == null || !seen.Add(layer) || !LayerTints.TryGetValue(layer.name, out var tint)) continue;
                    if (layer.diffuseRemapMax == (Vector4)tint) continue;
                    layer.diffuseRemapMax = tint;
                    EditorUtility.SetDirty(layer);
                    changed++;
                }
            return changed;
        }

        public static int EnableJungleCrossFade()
        {
            int changed = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { JunglePrefabs }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    bool dirty = false;
                    foreach (var lod in root.GetComponentsInChildren<LODGroup>(true))
                    {
                        if (lod.fadeMode == LODFadeMode.CrossFade && lod.animateCrossFading) continue;
                        lod.fadeMode = LODFadeMode.CrossFade;
                        lod.animateCrossFading = true;
                        dirty = true;
                    }
                    if (dirty) { PrefabUtility.SaveAsPrefabAsset(root, path); changed++; }
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
            }
            return changed;
        }
    }
}
