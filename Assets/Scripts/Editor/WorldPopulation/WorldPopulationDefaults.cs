using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// Loads the settings asset, creating it with the default catalog (existing
    /// project assets only) when missing. The asset is then the only source of
    /// truth: this code only seeds it.
    /// </summary>
    public static class WorldPopulationDefaults
    {
        public const string SettingsFolder = "Assets/Settings/WorldPopulation";
        public const string SettingsPath = SettingsFolder + "/WorldPopulationSettings.asset";

        const string Buildings = "Assets/Prefabs/Buildings/";
        const string SciFi = "Assets/AssetsStore/Sci-Fi Styled Modular Pack/Prefabs/";
        const string Ruins = "Assets/AssetsStore/Columns ancient  ruins/Prefab/";
        const string Creatures = "Assets/Prefabs/Creatures/";

        public static WorldPopulationSettings LoadOrCreate()
        {
            var settings = AssetDatabase.LoadAssetAtPath<WorldPopulationSettings>(SettingsPath);
            if (settings != null) return settings;

            Vegetation.TerrainPrototypeBaker.EnsureFolder(SettingsFolder);
            settings = ScriptableObject.CreateInstance<WorldPopulationSettings>();
            Fill(settings);
            AssetDatabase.CreateAsset(settings, SettingsPath);
            AssetDatabase.SaveAssets();
            Debug.Log("[WorldPop] Settings created: " + SettingsPath);
            return settings;
        }

        static void Fill(WorldPopulationSettings s)
        {
            s.villageNames = new List<string>
            {
                "Brumeval", "Ombrelac", "Solmerie", "Vervandis", "Azuria", "Nerys",
                "Hautcendre", "Orvalis", "Cendrebois", "Ystrel", "Valombre", "Silea",
                "Korrhan", "Pierrelune", "Lysandre", "Kael-Thar"
            };
            s.zoneTypes = new List<QuestZoneType>
            {
                QuestZoneType.Residential, QuestZoneType.Market, QuestZoneType.Residential,
                QuestZoneType.Engineering, QuestZoneType.Market, QuestZoneType.Residential
            };

            s.buildings = new List<BuildingEntry>
            {
                // Wooden cabin (the one used on the central island, ~13 m wide at x6).
                Building(Buildings + "Solitude_in_the_Woods_0706215514_texture.fbx", BuildingRole.House, 5f, 6f, 3f, 7,
                         Buildings + "Materials/Solitude_in_the_Woods_0706215514_texture.mat"),
                // Sci-fi habitat module.
                Building(SciFi + "Machines/container_big.prefab", BuildingRole.House, 1.8f, 2.2f, 2f, 4),
                Building(SciFi + "Machines/storage_container_big.prefab", BuildingRole.Utility, 1.3f, 1.6f, 1f, 2),
                Building(SciFi + "Machines/generator.prefab", BuildingRole.Utility, 1.2f, 1.5f, 1f, 2),
                Building(SciFi + "Machines/Battery_big.prefab", BuildingRole.Utility, 1f, 1.2f, 0.7f, 1),
                Building(SciFi + "Machines/shield_generator.prefab", BuildingRole.Utility, 1f, 1.1f, 0.6f, 1),
                Building(Buildings + "Magic Tower/Magic_tower.prefab", BuildingRole.Landmark, 1f, 1.3f, 1f, 1),
            };

            s.props = new List<PropEntry>
            {
                Prop(SciFi + "Lights/light_wall_1.prefab", PropPlacement.PathLamp, 1f, 1.2f, 2, 4),
                Prop(SciFi + "Decorative elements/bulletin_board_big.prefab", PropPlacement.PlazaRing, 1f, 1f, 1, 1),
                Prop(SciFi + "Machines/vending_machine.prefab", PropPlacement.PlazaRing, 0.8f, 0.9f, 0, 1),
                Prop(Ruins + "stone cube 1.prefab", PropPlacement.PlazaRing, 0.8f, 1f, 2, 3),
                Prop(SciFi + "Machines/container_small.prefab", PropPlacement.NearBuilding, 0.9f, 1.2f, 2, 5),
                Prop(SciFi + "Machines/storage_container_small.prefab", PropPlacement.NearBuilding, 0.7f, 0.9f, 0, 2),
            };

            s.velociraptorPrefab = Load(Creatures + "Velociraptor.prefab");
            s.trexPrefab = Load(Creatures + "TRex.prefab");
            s.brachiosaurusPrefab = Load(Creatures + "Brachiosaurus.prefab");
        }

        static BuildingEntry Building(string path, BuildingRole role, float minScale, float maxScale, float weight, int max,
                                      string materialPath = null)
        {
            return new BuildingEntry
            {
                prefab = Load(path), role = role, scaleRange = new Vector2(minScale, maxScale),
                weight = weight, maxPerVillage = max,
                material = materialPath != null ? AssetDatabase.LoadAssetAtPath<Material>(materialPath) : null
            };
        }

        static PropEntry Prop(string path, PropPlacement placement, float minScale, float maxScale, int min, int max)
        {
            return new PropEntry
            {
                prefab = Load(path), placement = placement,
                scaleRange = new Vector2(minScale, maxScale), countRange = new Vector2Int(min, max)
            };
        }

        static GameObject Load(string path)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (go == null) Debug.LogWarning("[WorldPop] Default asset not found: " + path);
            return go;
        }
    }
}
