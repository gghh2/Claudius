using System.Collections.Generic;
using UnityEngine;

namespace Claudius.EditorTools.Paths
{
    /// <summary>
    /// Rules of Tools/Claudius/World/Gather Nodes (Lot C1): which existing props (path dressing and
    /// hamlet dressing data, <see cref="PathPropSet"/>; terrain trees) get a gather node next to
    /// them, of which kind and how often. Asset: Assets/Settings/Paths/GatherNodeRules.asset
    /// (created with these defaults on the first run; tune it, then run the placer again — node
    /// ids are stable, the emptied state of nodes that did not move survives).
    /// </summary>
    [CreateAssetMenu(menuName = "Claudius/Gather Node Rules", fileName = "GatherNodeRules")]
    public class GatherNodeRules : ScriptableObject
    {
        public const string AssetPath = "Assets/Settings/Paths/GatherNodeRules.asset";

        [System.Serializable]
        public class Rule
        {
            [Tooltip("Words looked for in the prefab name (case ignored); any one matches. First matching rule wins.")]
            public string[] words = new string[0];
            public GatherKind kind;
            [Tooltip("Chance that one prop of this rule gets a node (before the hamlet bonus).")]
            [Range(0f, 1f)] public float chance = 0.2f;
            [Tooltip("Chance for a TERRAIN tree of this rule (near the trails). Negative: chance × Terrain Tree Factor.")]
            [Range(-1f, 1f)] public float terrainChance = -1f;

            public float TerrainChance(float factor) => terrainChance >= 0f ? terrainChance : chance * factor;
        }

        public List<Rule> rules = new List<Rule>
        {
            new Rule { words = new[] { "branch", "stick", "deadwood", "firewood", "log", "twig", "stump" }, kind = GatherKind.Branch, chance = 0.35f },
            new Rule { words = new[] { "fern", "vine", "liana", "reed", "tallgrass", "grass_tall" }, kind = GatherKind.Fibre, chance = 0.2f },
            new Rule { words = new[] { "flint", "pebble", "gravel", "scree", "rock", "stone", "boulder" }, kind = GatherKind.Flint, chance = 0.08f },
            new Rule { words = new[] { "herb", "glow", "flower", "mushroom", "bush", "shrub", "plant" }, kind = GatherKind.Herbs, chance = 0.15f },
            new Rule { words = new[] { "pine", "conifer", "fir", "spruce", "resin" }, kind = GatherKind.Resin, chance = 0.05f },
        };

        [Header("Density")]
        [Tooltip("Chance multiplier for props within Hamlet Radius of a hamlet (NPCHamlet).")]
        public float hamletBonus = 2f;
        public float hamletRadius = 60f;
        [Tooltip("Terrain trees (not on the paths) use the rules too, with their chance × this. 0: paths and hamlets only.")]
        [Range(0f, 1f)] public float terrainTreeFactor = 0.02f;
        [Tooltip("Terrain trees count only within this distance (m, flat) of a path or hamlet prop or of a hamlet: nodes cluster along the trails. 0: no limit.")]
        public float terrainTreeMaxDistance = 40f;
        [Tooltip("Two nodes of the same kind are at least this far apart (m).")]
        public float minSpacing = 7f;
        [Tooltip("Hard cap on the total node count.")]
        public int maxNodes = 2500;
        [Tooltip("Distance from the prop to the node (m): beside it, where the player kneels.")]
        public Vector2 offsetFromProp = new Vector2(0.6f, 1.2f);
        [Tooltip("Seed of the chance draws (same seed + same props = same nodes).")]
        public int seed = 1214;

        [Header("Clearance (visible nodes)")]
        [Tooltip("Free margin (m) kept around the low footprint (below Footprint Height) of terrain trees, rocks, bushes and solid props.")]
        public float clearance = 0.25f;
        [Tooltip("Height (m, prefab space × instance height) below which a prefab's geometry counts as its footprint (trunk, buttresses, low leaves).")]
        public float footprintHeight = 1.2f;
        [Tooltip("Attempts around one prop before giving it up.")]
        public int placementTries = 6;

        [Header("Resin")]
        [Tooltip("Resin nodes only within this distance (m, flat) of a path or hamlet prop: tapped trees along the trails. 0: no limit.")]
        public float resinMaxTrailDistance = 6f;
        [Tooltip("Chance multiplier for resin trees that pass the trail test (keeps the count while moving them to the trails).")]
        public float resinTrailBoost = 4f;
    }
}
