using System.Collections.Generic;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    public enum BuildingRole { House, Utility, Landmark }

    public enum PropPlacement
    {
        PlazaRing,     // around the central square, facing it
        NearBuilding,  // beside a house (crates, containers...)
        PathLamp       // along the paths from the square to the buildings
    }

    [System.Serializable]
    public class BuildingEntry
    {
        public GameObject prefab;
        public BuildingRole role = BuildingRole.House;
        [Tooltip("Material forced on every renderer. Empty = automatic: untextured materials embedded in a model file (FBX) are replaced by the project .mat named like the model.")]
        public Material material;
        [Tooltip("Uniform scale applied on top of the prefab scale (min, max).")]
        public Vector2 scaleRange = Vector2.one;
        [Tooltip("Yaw (deg) added so the model's front faces the square.")]
        public float yawOffset;
        [Min(0f)] public float weight = 1f;
        [Min(1)] public int maxPerVillage = 12;
    }

    [System.Serializable]
    public class PropEntry
    {
        public GameObject prefab;
        public PropPlacement placement = PropPlacement.PlazaRing;
        [Tooltip("Material forced on every renderer. Empty = automatic (see BuildingEntry.material).")]
        public Material material;
        public Vector2 scaleRange = Vector2.one;
        [Tooltip("Number per village (min, max inclusive).")]
        public Vector2Int countRange = new Vector2Int(1, 2);
        public float yawOffset;
    }

    /// <summary>
    /// Every knob of Tools/Claudius/World/Populate World. One asset
    /// (Assets/Settings/WorldPopulation/WorldPopulationSettings.asset), created with
    /// defaults on first use by <see cref="WorldPopulationDefaults"/>; tune it in the inspector.
    /// </summary>
    [CreateAssetMenu(fileName = "WorldPopulationSettings", menuName = "Claudius/World Population Settings")]
    public class WorldPopulationSettings : ScriptableObject
    {
        [Header("General")]
        [Tooltip("Same seed + same terrain = same villages and fauna.")]
        public int seed = 4242;
        [Tooltip("Scene root (scale 1) that receives all the generated content.")]
        public string rootName = "WorldPopulation";

        [Header("Villages - sites")]
        public Vector2Int villageCount = new Vector2Int(4, 6);
        [Min(0f)] public float villageMinSpacing = 450f;
        [Tooltip("Min distance (m) from the hand-placed content of the central island.")]
        [Min(0f)] public float villageMinDistanceFromContent = 300f;
        [Tooltip("Only the 8 outer tiles host villages (the center tile is the hand-made island).")]
        public bool outerTilesOnly = true;
        [Tooltip("Mean slope (deg) of the footprint before flattening.")]
        [Range(1f, 30f)] public float maxVillageSlope = 8f;
        [Tooltip("The whole footprint must stand this high above the water plane (m).")]
        [Min(0f)] public float minHeightAboveWater = 1f;
        [Tooltip("Highest ground (m above the water plane) a village may stand on: valleys and foothills, not summits.")]
        [Min(10f)] public float maxVillageAltitude = 150f;
        [Tooltip("Grid step (m) of the site search.")]
        [Min(5f)] public float candidateStep = 25f;

        [Header("Villages - layout")]
        public Vector2Int buildingsPerVillage = new Vector2Int(5, 12);
        [Tooltip("Radius (m) of the central square (NPC spawn area).")]
        [Min(4f)] public float plazaRadius = 12f;
        [Tooltip("Arc length (m) given to each building on the ring around the square.")]
        [Min(4f)] public float buildingSpacing = 18f;
        [Tooltip("Width (m) of the smooth ramp between the flattened village and the natural ground.")]
        [Min(1f)] public float flattenBlendWidth = 35f;
        [Tooltip("Terrain layer painted on the square and the paths (empty = no painting).")]
        public string plazaTerrainLayer = "Grass_Soil_TerrainLayer";
        [Min(1f)] public float pathWidth = 3f;
        public List<string> villageNames = new List<string>();
        [Tooltip("QuestZone type of each village, in order (cycled).")]
        public List<QuestZoneType> zoneTypes = new List<QuestZoneType>();
        public List<BuildingEntry> buildings = new List<BuildingEntry>();
        [Tooltip("A campfire in the middle of each square, lit from dusk to dawn.")]
        public bool villageCampfire = true;
        [Tooltip("Empty = the generated Assets/Prefabs/World/Campfire/Campfire.prefab.")]
        public GameObject campfirePrefab;
        public List<PropEntry> props = new List<PropEntry>();

        [Header("Fauna - prefabs")]
        public GameObject velociraptorPrefab;
        public GameObject trexPrefab;
        public GameObject brachiosaurusPrefab;
        [Tooltip("Move the creatures already in the scene into the planned groups before spawning new ones.")]
        public bool reuseExistingCreatures = true;

        [Header("Fauna - counts")]
        public int raptorPacks = 4;
        public Vector2Int raptorPackSize = new Vector2Int(2, 4);
        public int trexCount = 2;
        public int brachioHerds = 3;
        public Vector2Int brachioHerdSize = new Vector2Int(1, 3);

        [Header("Fauna - hunters (raptors, T-rex)")]
        [Min(0f)] public float hunterMinDistanceFromVillages = 300f;
        [Min(0f)] public float hunterMinDistanceFromContent = 300f;
        [Min(0f)] public float hunterGroupSpacing = 250f;

        [Header("Fauna - grazers (brachiosaurus)")]
        [Tooltip("Min distance (m) from the village buildings (edge of the footprint).")]
        [Min(0f)] public float grazerMinDistanceFromBuildings = 60f;
        [Min(0f)] public float grazerMinDistanceFromContent = 150f;
        [Tooltip("Herds graze near lakes and rivers: max distance (m) to the water.")]
        [Min(0f)] public float grazerMaxDistanceToWater = 80f;
        [Min(0f)] public float grazerGroupSpacing = 250f;

        [Header("Fauna - terrain and behaviour")]
        [Range(5f, 45f)] public float maxCreatureSlope = 25f;
        [Tooltip("Min distance (m) between two groups of any species.")]
        [Min(0f)] public float anyGroupSpacing = 150f;
        public float raptorPackSpread = 7f;
        public float brachioHerdSpread = 14f;
        [Tooltip("CreatureBrain.roamRadius given to each species (m). The leash is kept >= 2.5x the roam radius.")]
        public float raptorRoamRadius = 30f;
        public float trexRoamRadius = 50f;
        public float brachioRoamRadius = 35f;

        [Header("Paths - network")]
        [Tooltip("Build the path network between villages and points of interest (step of Populate World, after the villages).")]
        public bool buildPaths = true;
        [Tooltip("Also link the quest zones of the central island (and ruins) to the network.")]
        public bool pathLinkIslandZones = true;
        [Tooltip("Scene objects also linked (by name), e.g. the shuttle wreck.")]
        public List<string> pathExtraPointNames = new List<string> { "ShuttleWreck" };
        [Tooltip("Points closer than this (m) are merged into one network node.")]
        [Min(0f)] public float pathClusterRadius = 60f;
        [Tooltip("Extra links added to the spanning tree, where the tree forces a big detour.")]
        [Min(0)] public int pathExtraLoops = 2;
        [Tooltip("An extra link is worth it when going through the network costs this many times the direct route.")]
        [Min(1f)] public float pathLoopMinRatio = 1.6f;

        [Header("Paths - routing cost")]
        [Tooltip("Routing grid cell (m).")]
        [Min(2f)] public float pathGridCell = 8f;
        [Tooltip("Cost of climbing: step cost x (1 + weight x grade^2).")]
        [Min(0f)] public float pathGradeWeight = 40f;
        [Tooltip("Steeper than this (deg): heavily penalised.")]
        [Range(5f, 45f)] public float pathMaxGradeDegrees = 25f;
        [Min(1f)] public float pathSteepPenalty = 20f;
        [Tooltip("Cost multiplier under water: short fords only when there is no way around.")]
        [Min(1f)] public float pathWaterPenalty = 30f;
        [Tooltip("Extra cost per 100 m of altitude above the water: paths prefer valleys.")]
        [Min(0f)] public float pathAltitudeWeight = 0.15f;
        [Tooltip("Cost multiplier on cells already used by a path: routes merge into trunks.")]
        [Range(0.1f, 1f)] public float pathRoadReuse = 0.5f;

        [Header("Paths - shape and terrain")]
        [Min(1f)] public float pathWidthMeters = 3.5f;
        [Tooltip("Control points of the Catmull-Rom curve every N metres of the grid route.")]
        [Min(4f)] public float pathControlSpacing = 20f;
        [Min(0.5f)] public float pathSampleSpacing = 2f;
        [Tooltip("Terrain layer painted on the paths (must exist on the tiles), unless Path Layer Override is set.")]
        public string pathTerrainLayer = "Grass_Soil_TerrainLayer";
        [Tooltip("Optional dedicated TerrainLayer; added to the tiles that lack it.")]
        public TerrainLayer pathLayerOverride;
        [Range(0f, 1f)] public float pathOpacity = 0.9f;
        [Tooltip("Width (m) of the soft border.")]
        [Min(0f)] public float pathEdgeSoftness = 0.8f;
        [Tooltip("Irregularity (m) of the border.")]
        [Min(0f)] public float pathEdgeNoise = 0.7f;
        [Tooltip("How much the cross-slope is levelled under the path (0 = paint only).")]
        [Range(0f, 1f)] public float pathFlattenStrength = 0.8f;
        [Tooltip("Width (m) of the ramp beside the path.")]
        [Min(0.5f)] public float pathFlattenBlend = 3f;
        [Tooltip("Max ground change (m) under a path.")]
        [Min(0f)] public float pathMaxHeightChange = 1.0f;
        [Tooltip("Trees and grass removed this far (m) beyond the path border.")]
        [Min(0f)] public float pathClearMargin = 1.5f;
    }
}
