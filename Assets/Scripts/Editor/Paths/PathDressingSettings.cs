using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Paths
{
    /// <summary>
    /// Settings of Tools/Claudius/Paths/Dress Paths: which prefabs dress the paths of the
    /// WorldPathNetwork, how sections are classified (forest / slope / meadow / village)
    /// and how dense the dressing is. Asset: Assets/Settings/Paths/PathDressingSettings.asset.
    /// </summary>
    [CreateAssetMenu(menuName = "Claudius/Path Dressing Settings", fileName = "PathDressingSettings")]
    public class PathDressingSettings : ScriptableObject
    {
        public const string AssetPath = "Assets/Settings/Paths/PathDressingSettings.asset";

        [System.Serializable]
        public class WeightedPrefab
        {
            public GameObject prefab;
            [Min(0f)] public float weight = 1f;
            public Vector2 scale = new Vector2(0.8f, 1.1f);
        }

        [System.Serializable]
        public class BranchTarget
        {
            [Tooltip("Name of the branch end in the WorldPathNetwork (the 'to' of the path).")]
            public string name = "Waterfall viewpoint";
            [Tooltip("World X / Z of the trail end (dry ground facing the point of interest).")]
            public Vector2 viewpoint;
            [Tooltip("World X / Z of the area the trail must not enter (plunge pool...).")]
            public Vector2 keepOutCentre;
            [Min(0f)] public float keepOutRadius = 35f;
        }

        [Header("Prefabs")]
        public List<GameObject> stepPrefabs = new List<GameObject>();
        public List<GameObject> flagstonePrefabs = new List<GameObject>();
        public GameObject pavingPrefab;
        public GameObject leafLitterPrefab;
        [Tooltip("Ferns and broad-leaf plants placed just outside the path in forest / slope sections.")]
        public List<WeightedPrefab> edgePlants = new List<WeightedPrefab>();
        [Tooltip("URP decal material of the worn wheel/foot tracks on meadow paths (empty = no tracks).")]
        public Material meadowTrackDecal;

        [Header("Terrain ground")]
        [Tooltip("Packed dark earth + leaf litter, painted under the forest / slope sections.")]
        public TerrainLayer pathEarthLayer;
        [Range(0f, 1f)] public float earthOpacity = 0.95f;
        [Tooltip("Extra width (m) of the earth beyond the path half-width, broken by noise.")]
        [Min(0f)] public float earthEdge = 1.2f;

        [Header("Trail ground shaping (before the stones)")]
        [Tooltip("Smooth and level the terrain under forest / meadow trails (bumps, cross-slope, ledges). "
                 + "Village and ford sections are left alone.")]
        public bool shapeGround = true;
        [Tooltip("Ground profile averaged over this distance (m) on each side along the trail.")]
        [Min(0.5f)] public float groundSmoothWindow = 4f;
        [Tooltip("Max terrain change (m) per Dress Paths run: no trench, no embankment.")]
        [Min(0f)] public float groundMaxChange = 0.6f;
        [Tooltip("Ground within this distance (m) of the smoothed profile is left alone: re-running Dress Paths "
                 + "only moves real bumps / ledges, it does not keep eroding the trail.")]
        [Min(0f)] public float groundTolerance = 0.12f;
        [Tooltip("Trail stretches on ground steeper than this (degrees, cliff edges) are not shaped.")]
        [Range(10f, 80f)] public float groundMaxSlope = 40f;
        [Tooltip("Banks beside the trail steeper than this (degrees, from the trail edge) are eased; gentler ones kept.")]
        [Range(5f, 45f)] public float groundBankSlope = 25f;
        [Tooltip("Width (m) beyond the path half-width over which the levelled band blends into the slope.")]
        [Min(0.5f)] public float groundShoulder = 3.5f;
        [Tooltip("Length (m) along the trail over which the shaping fades in / out near villages, fords and water.")]
        [Min(0.5f)] public float groundRampLength = 6f;

        [Header("Section classification")]
        [Tooltip("Steps instead of flagstones above this slope along the path (degrees).")]
        [Range(3f, 40f)] public float stepMinSlope = 12f;
        [Tooltip("Terrain trees counted within this radius (m) of the path to measure the forest cover.")]
        [Min(2f)] public float forestRadius = 12f;
        [Tooltip("Tree count within the radius that means full forest.")]
        [Min(1f)] public float forestFullCount = 10f;
        [Tooltip("Forest cover (0..1) above which a section is dressed with stones.")]
        [Range(0f, 1f)] public float forestThreshold = 0.35f;
        [Tooltip("Regular paving within this distance (m) of a settlement QuestZone (not ruins).")]
        [Min(0f)] public float villageRadius = 22f;
        [Tooltip("Smoothing (m) of the cover / slope along the path, and minimum length of a section.")]
        [Min(0f)] public float sectionSmoothing = 8f;
        [Min(0f)] public float minSectionLength = 10f;

        [Header("Stones")]
        public Vector2 stoneSpacing = new Vector2(0.6f, 1.2f);
        [Tooltip("Target height (m) between two steps: sets their spacing on steep ground.")]
        [Min(0.05f)] public float stepRise = 0.2f;
        [Min(0.3f)] public float stepMinSpacing = 0.55f;
        [Tooltip("Stone tops sit this far (m) above the ground at their high side.")]
        public float stoneProud = 0.03f;
        [Range(0f, 1f)] public float pairedFlagstoneChance = 0.75f;
        [Tooltip("Off: steps are visual only and the player walks on the terrain under them (the risers stopped the "
                 + "CharacterController, stepOffset 0.3 m). Flagstones and paving never collide.")]
        public bool stepColliders = false;
        [Tooltip("Steps are set this much (m) deeper than the ground at their high side: bedded in, not laid on top.")]
        [Min(0f)] public float stepSink = 0.065f;
        [Tooltip("Fraction of the ground slope a step follows (0 = level tread, 1 = lies on the slope).")]
        [Range(0f, 1f)] public float stepSlopeFollow = 0.4f;
        [Range(0f, 1f)] public float sideStoneChance = 0.35f;
        [Tooltip("No stone at all where the terrain is steeper than this (deg): steps would stick out of a cliff.")]
        [Range(20f, 60f)] public float stoneMaxGroundSlope = 35f;
        public float pavingSpacing = 1.9f;
        // Paving slabs follow the ground (PavingGroundFit): tilted on the mean plane of their real footprint (prefab
        // bounds), raised until their top clears the ground everywhere. Replaces the old pavingSink (lowest ground minus
        // a sink: the uphill side ended under the terrain, BUG dalles sous le sol 2026-12-18).
        [Tooltip("The slab top (highest point of the prefab bounds) clears the highest ground under it by this much (m).")]
        [Range(0f, 0.1f)] public float pavingProud = 0.03f;
        [Tooltip("Steepest tilt (deg) a paving slab takes to follow the ground.")]
        [Range(0f, 25f)] public float pavingMaxTilt = 12f;
        [Tooltip("Most the slab may stand proud of the ground (m, beyond pavingProud) at its lowest point: bumpy or too "
                 + "steep ground gets a smaller slab (pavingSmallScale), else no slab.")]
        [Range(0.02f, 0.3f)] public float pavingMaxRelief = 0.1f;
        [Tooltip("Footprint scale (x, z) of the smaller slab tried where the full one does not fit (0 = never smaller).")]
        [Range(0f, 1f)] public float pavingSmallScale = 0.7f;

        [Header("Leaf litter")]
        public Vector2 litterSpacing = new Vector2(2.2f, 4.5f);
        public Vector2 litterScale = new Vector2(0.8f, 1.4f);

        [Header("Edges")]
        public Vector2 edgeSpacing = new Vector2(0.7f, 1.4f);
        [Tooltip("Distance (m) beyond the path half-width where the edge plants grow.")]
        public Vector2 edgeBand = new Vector2(0.0f, 1.5f);
        [Tooltip("No plant canopy closer than this (m) to the path centreline: stones stay visible.")]
        [Min(0f)] public float plantClearCore = 1.5f;
        [Tooltip("Fraction of a plant's radius allowed to overhang towards the path.")]
        [Range(0f, 1f)] public float plantOverhang = 0.45f;

        [Header("Tree ferns (forest only, the player walks under the fronds)")]
        [Tooltip("Tall tree fern set back from the trail: its crown overhangs the path above head height (empty = none).")]
        public GameObject treeFern;
        [Tooltip("Uniform scale. At 1.4 the frond tips stay above 2.8 m (player 1.83 m).")]
        public Vector2 treeFernScale = new Vector2(1.4f, 2.0f);
        [Tooltip("Distance (m) along the trail between two tree ferns; they alternate sides.")]
        public Vector2 treeFernSpacing = new Vector2(8f, 15f);
        [Tooltip("Trunk distance (m) beyond the path half-width: always off the walkable band.")]
        public Vector2 treeFernBand = new Vector2(1.5f, 3f);
        [Tooltip("Radius (m) kept free around the trunk only: the small edge plants still grow under the crown.")]
        [Min(0.1f)] public float treeFernTrunkClear = 0.8f;
        [Tooltip("Margin (m) kept between a tree fern trunk and the foot of a tall terrain tree "
                 + "(foot radius = TreeScatterer.BaseRadius x width scale: a giant's buttresses reach 3-7 m).")]
        [Min(0f)] public float treeFernTreeClear = 1f;
        [Tooltip("Terrain-tree prototypes taller than this (m, prefab mesh height x instance height scale) count as "
                 + "tall trees for treeFernTreeClear; sticks, rocks, bushes, stumps and logs do not.")]
        [Min(0f)] public float treeFernTallTree = 3f;

        [Header("Edge stones (rocks along the trail)")]
        [Tooltip("Boulder-sized rock prefabs (pivot at the base centre), scaled down to trail-edge size.")]
        public List<WeightedPrefab> edgeStones = new List<WeightedPrefab>();
        public Vector2 edgeStoneSpacing = new Vector2(3f, 6.5f);
        [Tooltip("Distance (m) beyond the path half-width where the edge stones lie.")]
        public Vector2 edgeStoneBand = new Vector2(0.05f, 1.1f);
        [Tooltip("Fraction of the stone height sunk into the ground.")]
        public Vector2 edgeStoneSink = new Vector2(0.15f, 0.3f);
        [Range(0f, 45f)] public float edgeStoneTilt = 20f;
        [Tooltip("Edge stones sticking out less than this (m) above the ground lose their collider: the player is "
                 + "never caught on the trail edge by small rocks; big ones stay solid.")]
        [Min(0f)] public float edgeStoneColliderMinHeight = 0.45f;
        [Tooltip("Chance of an edge stone at each slot on meadow paths (forest / slope: always).")]
        [Range(0f, 1f)] public float meadowEdgeStoneChance = 0.3f;

        [Header("Sticks (fallen branches, forest / slope only)")]
        public List<WeightedPrefab> sticks = new List<WeightedPrefab>();
        public Vector2 stickSpacing = new Vector2(1.6f, 3.8f);
        [Tooltip("Lateral offset (m) relative to the path half-width (negative = on the trail margin).")]
        public Vector2 stickBand = new Vector2(-0.35f, 1.4f);
        [Tooltip("Sticks sink this far (m) into the ground.")]
        public Vector2 stickSink = new Vector2(0f, 0.02f);

        [Header("Meadow tracks")]
        public Vector2 trackDecalSize = new Vector2(3.2f, 4.2f);
        [Min(1f)] public float trackDecalDrawDistance = 70f;

        [Header("Duplicated lanes")]
        [Tooltip("Path stretches running within this distance (m) of an already dressed path are not dressed again "
                 + "(identical or parallel lanes of the network): one readable trail instead of several.")]
        [Min(0f)] public float duplicateLaneDistance = 4f;

        [Header("Trail branches (Add Trail Branches)")]
        public List<BranchTarget> branches = new List<BranchTarget>();

        [Header("Organic network (Paths > Extend Network)")]
        [Tooltip("Meander of the new trails: least-cost routing on a cost multiplied by 1 +- this (Perlin).")]
        [Range(0f, 0.8f)] public float organicNoise = 0.35f;
        [Tooltip("Perlin frequency of the meander (1/m): 0.012 = bends every ~80 m.")]
        [Min(0.001f)] public float organicNoiseScale = 0.012f;
        [Tooltip("Water deeper than this (m) is impassable for the new trails: they cross at shallow fords only.")]
        [Min(0.1f)] public float maxFordDepth = 0.7f;
        [Tooltip("A QuestZone (wild ones included) farther than this from every trail gets a main link.")]
        [Min(5f)] public float zoneLinkMinDistance = 40f;
        [Min(50f)] public float zoneLinkMaxLength = 900f;
        [Tooltip("Main trail ends lying under water (zone moved since Populate World) are trimmed back to the shore.")]
        public bool trimDrownedEnds = true;

        [Tooltip("Extend Periphery: zone links up to this length (mountains, beyond the lakes), switchbacks allowed.")]
        [Min(100f)] public float peripheryLinkMaxLength = 1500f;
        [Tooltip("Extend Periphery: long trails along valleys / lake shores to the areas farthest from the network.")]
        [Min(0)] public int longTrailCount = 6;
        [Min(100f)] public float longTrailSpacing = 600f;
        [Min(50f)] public float longTrailMinFromTrail = 350f;
        [Min(100f)] public float longTrailMaxLength = 1500f;
        [Tooltip("Cost multiplier of the dry cells along the water for the long trails (< 1: they follow the shores).")]
        [Range(0.2f, 1f)] public float shoreAttraction = 0.6f;

        [Tooltip("Secondary paths (sentes): to clearings, width (m), spacing between clearings (m).")]
        [Min(0.6f)] public float secondaryWidth = 2.2f;
        [Min(40f)] public float clearingSpacing = 220f;
        [Range(2f, 25f)] public float clearingMaxSlope = 12f;
        [Tooltip("A clearing: at most this many terrain trees within 12 m.")]
        [Min(0)] public int clearingMaxTrees = 3;
        [Min(10f)] public float clearingMinFromTrail = 70f;
        [Min(50f)] public float secondaryMaxLength = 600f;
        [Min(0)] public int secondaryMaxCount = 40;
        [Tooltip("Loop between two clearings when the way round through the network is this many times longer than the direct link.")]
        [Min(1.1f)] public float secondaryLoopRatio = 1.8f;
        [Min(50f)] public float secondaryLoopMaxLength = 350f;
        [Min(0)] public int secondaryMaxLoops = 12;

        [Tooltip("Game trails: from the shore (drinking places) to the nearest trail.")]
        [Min(0.4f)] public float gameTrailWidth = 1.2f;
        [Min(40f)] public float gameTrailSpacing = 160f;
        [Min(30f)] public float gameTrailMaxLength = 350f;
        [Min(0)] public int gameTrailMaxCount = 50;
        [Tooltip("Road reuse of the game trails (1 = they do not seek the trails, they cut through).")]
        [Range(0.1f, 1f)] public float gameTrailRoadReuse = 0.85f;
        [Tooltip("Game trails never cut trees taller than this (m): they are routed and bent around the big trunks.")]
        [Min(1f)] public float gameTrailKeepTreeHeight = 6f;

        [Tooltip("Smoothing control spacing (m) of the secondary paths / game trails (main: Populate World's).")]
        [Min(4f)] public float secondaryControlSpacing = 14f;
        [Min(4f)] public float gameTrailControlSpacing = 10f;
        [Tooltip("Terrain painting of the new paths: opacity of the path layer, levelling strength.")]
        [Range(0f, 1f)] public float secondaryPaintOpacity = 0.75f;
        [Range(0f, 1f)] public float secondaryFlatten = 0.5f;
        [Range(0f, 1f)] public float gameTrailPaintOpacity = 0.5f;

        [Tooltip("Dressing density of the secondary paths (1 = like a main trail): flagstones, edge plants / stones.")]
        [Range(0f, 1f)] public float secondaryStoneDensity = 0.35f;
        [Range(0f, 1f)] public float secondaryEdgeDensity = 0.5f;
        [Tooltip("Ground shaping cap of the secondary paths, x groundMaxChange (game trails are not shaped).")]
        [Range(0f, 1f)] public float secondaryShapeFactor = 0.6f;
        [Tooltip("Game trails: fallen sticks density (x the forest one) and PathEarth opacity (x earthOpacity).")]
        [Range(0f, 1f)] public float gameTrailStickDensity = 0.3f;
        [Range(0f, 1f)] public float gameTrailEarthOpacity = 0.5f;

        /// <summary>Half-width (m) of a trail of this tier; mainHalf = Populate World's path width / 2.</summary>
        public float HalfWidth(PathTier tier, float mainHalf)
        {
            return tier == PathTier.Secondary ? secondaryWidth * 0.5f : tier == PathTier.GameTrail ? gameTrailWidth * 0.5f : mainHalf;
        }

        [Header("Data-driven dressing (no scene objects)")]
        [Tooltip("Props of the extended trails (or of all trails) go into a PathPropSet asset drawn with GPU instancing, instead of ~2.5 KB prefab instances in the scene file.")]
        public bool dataDrivenDressing = true;
        [Tooltip("Also the main Populate World trails (else they stay scene objects, as before).")]
        public bool dataForAllTrails = true;
        public string propSetPath = "Assets/Settings/Paths/PathProps.asset";
        [Min(10f)] public float dataDrawDistance = 120f;
        [Min(5f)] public float dataColliderRadius = 35f;

        [Header("Roadside vignettes (small scenes that tell a story)")]
        [Tooltip("After the dressing: broken carts, cairns, graves, abandoned camps... (Assets/Settings/Paths/PathVignettes.asset). Data-driven dressing only.")]
        public bool placeVignettes = true;
        public string vignetteSetPath = "Assets/Settings/Paths/PathVignettes.asset";

        [Header("Output")]
        [Min(16f)] public float chunkSize = 64f;
        public int seed = 4242;

        public static PathDressingSettings LoadOrCreate()
        {
            var s = AssetDatabase.LoadAssetAtPath<PathDressingSettings>(AssetPath);
            if (s != null) return s;
            s = CreateInstance<PathDressingSettings>();
            PathAssetBuilder.EnsureFolder("Assets/Settings/Paths");
            AssetDatabase.CreateAsset(s, AssetPath);
            PathAssetBuilder.AssignDefaults(s);
            EditorUtility.SetDirty(s);
            AssetDatabase.SaveAssets();
            return s;
        }
    }
}
