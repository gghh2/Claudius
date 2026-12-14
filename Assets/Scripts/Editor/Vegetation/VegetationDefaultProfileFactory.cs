using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Vegetation
{
    /// <summary>
    /// Crée le profil par défaut de la planète à partir des assets existants.
    /// Le profil est ensuite la seule source de vérité : on le retouche dans l'inspecteur
    /// (ce code ne sert qu'à l'amorcer ou à le réinitialiser).
    /// </summary>
    public static class VegetationDefaultProfileFactory
    {
        private const string Rocks = "Assets/AssetsStore/Rocks and Boulders 2/Rocks/Prefabs/";
        private const string JcRocks = "Assets/AssetsStore/JC_StylizedRocks_Lite/Prefabs/";
        private const string TerrainSamples = "Assets/AssetsStore/TerrainSampleAssets/Prefabs/";
        private const string JunglePath = "Assets/Prefabs/Vegetation/Jungle/";
        private const string Alien = "Assets/AssetsStore/3D_Sci-fi_ET_plants_ed_02/URP/Prefabs_URP/";

        [MenuItem("Tools/Claudius/Vegetation/Create Default Profile", priority = 50)]
        public static void CreateMenu()
        {
            var existing = AssetDatabase.LoadAssetAtPath<VegetationScatterProfile>(VegetationMenu.DefaultProfilePath);
            if (existing != null && !EditorUtility.DisplayDialog("Vegetation", "Le profil par défaut existe déjà. Le réinitialiser ?", "Réinitialiser", "Annuler"))
                return;
            Selection.activeObject = CreateOrReset();
        }

        public static VegetationScatterProfile CreateOrReset()
        {
            TerrainPrototypeBaker.EnsureFolder("Assets/Settings/Vegetation");
            var profile = AssetDatabase.LoadAssetAtPath<VegetationScatterProfile>(VegetationMenu.DefaultProfilePath);
            bool create = profile == null;
            if (create) profile = ScriptableObject.CreateInstance<VegetationScatterProfile>();

            profile.seed = 1337;
            profile.maxTreeInstancesPerTerrain = 20000;
            profile.entries.Clear();
            profile.ecology = new VegetationEcologySettings();
            profile.exclusions = new VegetationExclusionSettings();
            profile.ground = new VegetationGroundSettings();
            profile.convertFoliageMaterials = true;
            profile.foliageMaterialFolder = "Assets/Settings/Vegetation/Materials";
            Fill(profile);

            if (create) AssetDatabase.CreateAsset(profile, VegetationMenu.DefaultProfilePath);
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            return profile;
        }

        private static void Fill(VegetationScatterProfile p)
        {
            // Ordre = priorité : les hôtes (canopée, rochers) avant ce qui s'y attache.

            // ===== Canopée : cœurs de forêt denses, lisières en dégradé, limite des arbres rabougrie =====
            var giant = Tree(JunglePath + "JungleGiant", EcologicalRole.ForestCanopy, 0.55f, 13f, 0.8f, 1.2f, true);
            giant.moistureRange = new Vector2(0.4f, 1f);
            giant.altitudeRange = new Vector2(0.5f, 215f); giant.altitudeFade = 70f; giant.stuntNearTreeline = true;
            giant.slopeRange = new Vector2(0f, 32f);
            giant.clusterChildren = 2.5f; giant.clusterRadius = 18f;
            giant.patchSize = 70f; giant.patchCoverage = 0.75f; giant.patchSoftness = 0.2f; // trouées internes
            Add(p, giant);

            // Palmiers : ripisylve en bosquets le long des rives, quelques-uns en lisière.
            var palmShore = Tree(JunglePath + "JunglePalm", EcologicalRole.Riparian, 1.4f, 4f, 0.8f, 1.25f, true);
            palmShore.label = "JunglePalm (rive)";
            palmShore.moistureRange = new Vector2(0.35f, 1f);
            palmShore.altitudeRange = new Vector2(0.3f, 120f); palmShore.altitudeFade = 40f;
            palmShore.clusterChildren = 3f; palmShore.clusterRadius = 9f;
            Add(p, palmShore);
            var palmEdge = Tree(JunglePath + "JunglePalm", EcologicalRole.ForestEdge, 0.25f, 5f, 0.8f, 1.2f, true);
            palmEdge.label = "JunglePalm (lisière)";
            palmEdge.moistureRange = new Vector2(0.4f, 1f);
            palmEdge.altitudeRange = new Vector2(0.3f, 160f); palmEdge.altitudeFade = 50f;
            palmEdge.clusterChildren = 2f; palmEdge.clusterRadius = 8f;
            Add(p, palmEdge);

            // ===== Roches : affleurements (crêtes, faces raides), éboulis triés au pied des pentes, blocs de rive =====
            Add(p, Outcrop(Rocks + "Rock2", 0.03f, 0.5f, 1.0f, 18f));
            Add(p, Outcrop(Rocks + "Rock5A", 0.025f, 0.4f, 0.8f, 12f));
            Add(p, Outcrop(JunglePath + "JungleRockCluster", 0.07f, 0.8f, 1.5f, 7f));
            // Gros blocs : plus loin en aval.
            foreach (var n in new[] { "Rock1A", "Rock3", "Rock6A" })
                Add(p, Scree(Rocks + n, 0.12f, 0.35f, 0.7f, 10f, new Vector2(16f, 45f), 1f, 12f));
            // Blocs moyens.
            foreach (var n in new[] { "Rock1B", "Rock4A", "Rock5B", "Rock6C", "Rock1LOD_grup5" })
                Add(p, Scree(Rocks + n, 0.18f, 0.6f, 1.3f, 4f, new Vector2(6f, 26f), 2f, 7f));
            // Petits blocs : juste au pied de la pente.
            foreach (var n in new[] { "Rock1C", "Rock1D", "Rock4B", "Rock6B", "Rock1LOD_grup4" })
                Add(p, Scree(Rocks + n, 0.3f, 0.6f, 1.2f, 2.5f, new Vector2(1f, 14f), 3f, 4f));
            var shore = Tree(JunglePath + "JungleBoulder", EcologicalRole.Shore, 0.8f, 3f, 0.6f, 1.5f, true);
            shore.label = "JungleBoulder (rive)";
            shore.altitudeRange = new Vector2(0f, 1000f); shore.slopeRange = new Vector2(0f, 60f);
            shore.clusterChildren = 2f; shore.clusterRadius = 6f; shore.patchSize = 60f; shore.patchCoverage = 0.4f;
            Add(p, shore);
            var shoreRock = Scree(Rocks + "Rock6B", 0.5f, 0.6f, 1.3f, 3f, Vector2.zero, 2f, 5f);
            shoreRock.label = "Rock6B (rive)"; shoreRock.role = EcologicalRole.Shore;
            shoreRock.altitudeRange = new Vector2(0f, 1000f); shoreRock.patchSize = 60f; shoreRock.patchCoverage = 0.4f;
            Add(p, shoreRock);
            // Rares blocs isolés dans les prairies.
            var lone = Scree(Rocks + "Rock4A", 0.006f, 0.6f, 1.2f, 20f, Vector2.zero, 0f, 0f);
            lone.label = "Rock4A (isolé)"; lone.role = EcologicalRole.Scatter; lone.patchCoverage = 1f;
            Add(p, lone);

            // ===== Sous-bois : sous et autour des grands arbres =====
            var fern = Tree(JunglePath + "JungleTreeFern", EcologicalRole.Understory, 0.35f, 3f, 0.7f, 1.3f, true);
            fern.moistureRange = new Vector2(0.45f, 1f);
            fern.altitudeRange = new Vector2(0.3f, 150f); fern.altitudeFade = 40f;
            fern.attachTo = EcologicalRole.ForestCanopy; fern.attachCount = 2.5f; fern.attachRadius = 10f;
            fern.clusterChildren = 1.5f; fern.clusterRadius = 6f;
            Add(p, fern);
            var bush = Tree(JunglePath + "JungleBush", EcologicalRole.Understory, 1.3f, 2f, 0.5f, 1.6f, false);
            bush.moistureRange = new Vector2(0.4f, 1f);
            bush.altitudeRange = new Vector2(0.3f, 190f); bush.altitudeFade = 60f;
            bush.attachTo = EcologicalRole.ForestCanopy; bush.attachCount = 3.5f; bush.attachRadius = 12f;
            bush.clusterChildren = 2f; bush.clusterRadius = 5f;
            Add(p, bush);

            // Strate arbustive supplémentaire : buissons le long de l'eau, fourrés en prairie.
            var riverBush = Tree(JunglePath + "JungleBush", EcologicalRole.Riparian, 0.6f, 2f, 0.6f, 1.5f, false);
            riverBush.label = "JungleBush (rive)";
            riverBush.moistureRange = new Vector2(0.35f, 1f);
            riverBush.altitudeRange = new Vector2(0.5f, 120f); riverBush.altitudeFade = 40f;
            riverBush.clusterChildren = 3f; riverBush.clusterRadius = 5f;
            Add(p, riverBush);
            var meadowBush = Tree(JunglePath + "JungleBush", EcologicalRole.Meadow, 0.12f, 2f, 0.5f, 1.3f, false);
            meadowBush.label = "JungleBush (fourrés)";
            meadowBush.moistureRange = new Vector2(0.3f, 1f);
            meadowBush.altitudeRange = new Vector2(0.5f, 170f); meadowBush.altitudeFade = 50f;
            meadowBush.clusterChildren = 4f; meadowBush.clusterRadius = 6f;
            meadowBush.patchSize = 60f; meadowBush.patchCoverage = 0.45f;
            Add(p, meadowBush);
            // Cycadales : lisières et prairies semi-ouvertes, en petits groupes.
            var cycadEdge = Tree(JunglePath + "JungleCycad", EcologicalRole.ForestEdge, 0.3f, 2.5f, 0.7f, 1.4f, false);
            cycadEdge.label = "JungleCycad (lisière)";
            cycadEdge.moistureRange = new Vector2(0.25f, 0.9f);
            cycadEdge.altitudeRange = new Vector2(0.5f, 180f); cycadEdge.altitudeFade = 50f;
            cycadEdge.clusterChildren = 2f; cycadEdge.clusterRadius = 6f;
            Add(p, cycadEdge);
            var cycadMeadow = Tree(JunglePath + "JungleCycad", EcologicalRole.Meadow, 0.05f, 3f, 0.6f, 1.2f, false);
            cycadMeadow.label = "JungleCycad (prairie)";
            cycadMeadow.moistureRange = new Vector2(0.2f, 0.8f);
            cycadMeadow.altitudeRange = new Vector2(0.5f, 200f); cycadMeadow.altitudeFade = 50f;
            cycadMeadow.clusterChildren = 3f; cycadMeadow.clusterRadius = 8f;
            Add(p, cycadMeadow);
            // Prêles géantes : bandes denses au bord de l'eau.
            var horsetail = Tree(JunglePath + "JungleHorsetail", EcologicalRole.Riparian, 0.9f, 1.2f, 0.7f, 1.4f, false);
            horsetail.label = "JungleHorsetail (rive)";
            horsetail.moistureRange = new Vector2(0.45f, 1f);
            horsetail.altitudeRange = new Vector2(0.2f, 60f); horsetail.altitudeFade = 20f;
            horsetail.clusterChildren = 4f; horsetail.clusterRadius = 4f;
            horsetail.patchSize = 30f; horsetail.patchCoverage = 0.6f;
            Add(p, horsetail);

            // ===== Lisières, rives, prairies =====
            foreach (var n in new[] { "Bush_A", "Bush_B" })
            {
                var e = Shrub(TerrainSamples + n, EcologicalRole.ForestEdge, 1.3f, 1.0f, 2.6f, new Vector2(0.3f, 0.85f), 200f);
                e.clusterChildren = 3f; e.clusterRadius = 5f;
                Add(p, e);
            }
            foreach (var n in new[] { "alien_plant_ed_01_URP", "alien_plant_ed_02_URP", "alien_plant_ed_03_URP", "alien_plant_ed_04_URP" })
            {
                var e = Shrub(Alien + n, EcologicalRole.Riparian, 0.3f, 6f, 12f, new Vector2(0.45f, 1f), 40f);
                e.minSpacing = 2.5f; e.tint = new Color(0.8f, 0.9f, 1f); e.colorVariation = 0.4f;
                e.clusterChildren = 2f; e.clusterRadius = 6f; e.clearanceFactor = 0.8f;
                Add(p, e);
            }
            foreach (var n in new[] { "BushDry_A", "BushDry_B" })
            {
                var e = Shrub(TerrainSamples + n, EcologicalRole.Meadow, 0.6f, 1.0f, 2.2f, new Vector2(0f, 0.5f), 235f);
                e.altitudeRange.x = 1.5f; e.clusterChildren = 2f; e.clusterRadius = 6f;
                Add(p, e);
            }

            // ===== Cailloux : autour des rochers et dans les éboulis, pas partout =====
            foreach (var n in new[] { "SM_Rocks_01", "SM_Rocks_02", "SM_Rocks_03", "SM_Rocks_04", "SM_Rocks_05" })
            {
                var e = new VegetationEntry
                {
                    label = n, prefab = Load(JcRocks + n), kind = VegetationKind.Tree, role = EcologicalRole.Scree,
                    densityPer100m2 = 0.03f, minSpacing = 1f, minScale = 0.8f, maxScale = 2f, aspectJitter = 0.2f,
                    tint = new Color(0.85f, 0.82f, 0.78f), colorVariation = 0.4f,
                    slopeRange = new Vector2(0f, 50f), altitudeRange = new Vector2(0.2f, 1000f), screeDistance = new Vector2(0f, 30f),
                    patchCoverage = 1f, sinkFraction = 0.15f, clearanceFactor = 0.6f,
                    attachTo = EcologicalRole.AnyRock, attachCount = 0.2f, attachRadius = 3.5f,
                    // Les plus gros (04, 05) bloquent ; les petits restent enjambables (seuil du baker).
                    colliderMode = PrototypeColliderMode.RockBox
                };
                Add(p, e);
            }

            // ===== Détails =====
            // Tapis « Jurassique » : matériaux convertis en Claudius/FoliageURP (plus de touffes
            // sombres), densités en instances / 100 m² (≈ 1 cellule de détail par m²).
            // Sous-bois : fougères en nappe sous les canopées.
            foreach (var n in new[] { "Fern_A", "Fern_B", "Fern_C" })
                Add(p, Detail(n, EcologicalRole.Understory, 60f, 1f, 2.2f, new Vector2(0.35f, 1f), new Vector2(0.3f, 200f), 50f, 26f, 0.88f, 3));
            foreach (var n in new[] { "Plant_A", "Plant_D" })
                Add(p, Detail(n, EcologicalRole.Understory, 8f, 1f, 1.8f, new Vector2(0.45f, 1f), new Vector2(0.3f, 160f), 40f, 20f, 0.6f, 1));
            // Lisières : fougères et herbes hautes mêlées.
            Add(p, Detail("Fern_C", EcologicalRole.ForestEdge, 30f, 0.9f, 1.9f, new Vector2(0.3f, 1f), new Vector2(0.3f, 200f), 50f, 22f, 0.8f, 2));
            Add(p, Detail("Grass_B", EcologicalRole.ForestEdge, 30f, 1f, 1.8f, new Vector2(0.3f, 1f), new Vector2(0.3f, 200f), 50f, 22f, 0.8f, 2));
            // Prairies humides denses.
            foreach (var n in new[] { "Grass_B", "Grass_C", "Grass_D" })
                Add(p, Detail(n, EcologicalRole.Meadow, 45f, 1f, 1.9f, new Vector2(0.32f, 1f), new Vector2(0.2f, 190f), 60f, 30f, 0.85f, 3));
            // Herbes hautes partout où c'est humide (forêt comprise).
            Add(p, Detail("Grass_A", EcologicalRole.None, 25f, 1.3f, 2.2f, new Vector2(0.55f, 1f), new Vector2(0.2f, 170f), 50f, 24f, 0.75f, 2));
            // Rives : herbes hautes, plantes « prêles » et fougères en bande dense.
            Add(p, Detail("Grass_A", EcologicalRole.Riparian, 70f, 1.2f, 2.3f, new Vector2(0.3f, 1f), new Vector2(0.2f, 150f), 60f, 18f, 0.9f, 3));
            foreach (var n in new[] { "Plant_B", "Plant_C" })
                Add(p, Detail(n, EcologicalRole.Riparian, 20f, 1.2f, 2.1f, new Vector2(0.3f, 1f), new Vector2(0.2f, 120f), 40f, 14f, 0.7f, 2));
            Add(p, Detail("Fern_B", EcologicalRole.Riparian, 20f, 1f, 2f, new Vector2(0.3f, 1f), new Vector2(0.2f, 150f), 50f, 16f, 0.7f, 2));
            // Versants secs : restent plus secs et plus ras.
            foreach (var n in new[] { "GrassDry_A", "GrassDry_B", "GrassDry_C" })
                Add(p, Detail(n, EcologicalRole.Meadow, 30f, 0.9f, 1.6f, new Vector2(0f, 0.42f), new Vector2(1f, 240f), 60f, 35f, 0.75f, 2));
            foreach (var n in new[] { "Heather_A", "Heather_B" })
                Add(p, Detail(n, EcologicalRole.Meadow, 12f, 0.7f, 1.2f, new Vector2(0.05f, 0.55f), new Vector2(20f, 280f), 70f, 30f, 0.55f, 2));
            foreach (var n in new[] { "Plant_A", "Plant_B", "Plant_C", "Plant_D" })
                Add(p, Detail(n, EcologicalRole.Meadow, 5f, 0.9f, 1.6f, new Vector2(0.35f, 1f), new Vector2(0.3f, 140f), 40f, 18f, 0.4f, 1));
        }

        private static VegetationEntry Tree(string path, EcologicalRole role, float density, float spacing, float minScale, float maxScale, bool blocks)
        {
            return new VegetationEntry
            {
                label = path.Substring(path.LastIndexOf('/') + 1), prefab = Load(path), kind = VegetationKind.Tree, role = role,
                densityPer100m2 = density, minSpacing = spacing, minScale = minScale, maxScale = maxScale, aspectJitter = 0.12f,
                tint = new Color(0.85f, 0.95f, 0.8f), colorVariation = 0.3f,
                slopeRange = new Vector2(0f, 32f), moistureRange = new Vector2(0f, 1f),
                patchCoverage = 1f, blocksMovement = blocks
            };
        }

        private static VegetationEntry Outcrop(string path, float density, float minScale, float maxScale, float spacing)
        {
            var e = Rock(path, density, minScale, maxScale, spacing);
            e.role = EcologicalRole.Outcrop;
            e.slopeRange = new Vector2(0f, 55f);
            e.clusterChildren = 1.5f; e.clusterRadius = spacing * 1.5f;
            return e;
        }

        private static VegetationEntry Scree(string path, float density, float minScale, float maxScale, float spacing,
            Vector2 band, float children, float radius)
        {
            var e = Rock(path, density, minScale, maxScale, spacing);
            e.role = EcologicalRole.Scree;
            e.screeDistance = band;
            e.clusterChildren = children; e.clusterRadius = radius;
            return e;
        }

        private static VegetationEntry Rock(string path, float density, float minScale, float maxScale, float spacing)
        {
            return new VegetationEntry
            {
                label = path.Substring(path.LastIndexOf('/') + 1), prefab = Load(path), kind = VegetationKind.Tree,
                densityPer100m2 = density, minSpacing = spacing, minScale = minScale, maxScale = maxScale, aspectJitter = 0.15f,
                tint = new Color(0.8f, 0.78f, 0.75f), colorVariation = 0.5f,
                slopeRange = new Vector2(0f, 55f), altitudeRange = new Vector2(0.3f, 1000f), moistureRange = new Vector2(0f, 1f),
                patchSize = 120f, patchCoverage = 0.7f,
                blocksMovement = true, colliderRadiusFactor = 0.7f, sinkFraction = path.Contains("Jungle") ? 0f : 0.2f, allowedNearRuins = true
            };
        }

        private static VegetationEntry Shrub(string path, EcologicalRole role, float density, float minScale, float maxScale,
            Vector2 moisture, float maxAltitude)
        {
            return new VegetationEntry
            {
                label = path.Substring(path.LastIndexOf('/') + 1), prefab = Load(path), kind = VegetationKind.Tree, role = role,
                densityPer100m2 = density, minSpacing = 1.8f, minScale = minScale, maxScale = maxScale, aspectJitter = 0.15f,
                tint = new Color(0.8f, 0.9f, 0.7f), colorVariation = 0.35f,
                slopeRange = new Vector2(0f, 32f), altitudeRange = new Vector2(0.3f, maxAltitude), altitudeFade = maxAltitude * 0.35f,
                moistureRange = moisture, patchSize = 45f, patchCoverage = 0.6f, clearanceFactor = 0.7f
            };
        }

        private static VegetationEntry Detail(string name, EcologicalRole role, float density, float minScale, float maxScale,
            Vector2 moisture, Vector2 altitude, float altitudeFade, float patch, float coverage, int maxPerCell)
        {
            return new VegetationEntry
            {
                label = name, prefab = Load(TerrainSamples + name), kind = VegetationKind.Detail, role = role,
                densityPer100m2 = density, minScale = minScale, maxScale = maxScale, aspectJitter = 0.2f,
                slopeRange = new Vector2(0f, 35f), altitudeRange = altitude, altitudeFade = altitudeFade, moistureRange = moisture,
                patchSize = patch, patchCoverage = coverage, clearanceFactor = 0.3f, maxPerCell = maxPerCell,
                healthyColor = Color.white, dryColor = new Color(0.86f, 0.82f, 0.62f)
            };
        }

        private static void Add(VegetationScatterProfile p, VegetationEntry e)
        {
            if (e.prefab == null) { Debug.LogWarning("[Vegetation] Prefab introuvable pour « " + e.label + " » : entrée ignorée."); return; }
            p.entries.Add(e);
        }

        private static GameObject Load(string pathWithoutExtension)
        {
            return AssetDatabase.LoadAssetAtPath<GameObject>(pathWithoutExtension + ".prefab");
        }
    }
}
