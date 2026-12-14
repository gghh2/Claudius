using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Paths
{
    /// <summary>Where a roadside vignette is anchored on the trail network.</summary>
    public enum VignetteAnchor
    {
        Roadside,        // beside any trail sample that meets the rules
        Junction,        // where a trail ends on another one (fork)
        Ford,            // across a short ford (the anchor frame faces along the trail)
        HamletApproach   // beside a trail entering the ring [minHamletDistance, maxHamletDistance] of a hamlet, at most 2 per hamlet
    }

    /// <summary>How a piece's longest mesh axis is turned before the piece's own rotation.</summary>
    public enum VignetteOrient
    {
        AsModelled,
        LongestUp,       // planted upright (cross post, standing stone)
        LongestForward,  // along the anchor's forward axis (away from the trail; along the trail at a ford)
        LongestSide,     // across it
        LyingFlat        // longest along forward, thinnest up (a panel or a plank laid down)
    }

    /// <summary>How a piece's height is set.</summary>
    public enum VignetteSeat
    {
        Ground,          // mesh bottom on the terrain (minus sink)
        OnPrevious,      // mesh bottom on the top of the previous placed piece (cairn stones, axe on a stump)
        Float            // mesh centre at anchor base height + lift (cross bar, rope lashing, ford deck)
    }

    /// <summary>
    /// Roadside vignettes: small groups of props placed beside the trails by Dress Paths, each telling a story
    /// (why it is there, how it got there). Stored as data (PathProps.asset, story id in the instance's spare
    /// byte) and drawn by PathPropRenderer like the rest of the dressing. Defaults: PathVignetteDefaults.
    /// </summary>
    public class PathVignetteSet : ScriptableObject
    {
        [System.Serializable]
        public class Piece
        {
            public string label;
            [Tooltip("One of these is picked per copy (null entries and non-URP prefabs are skipped).")]
            public List<GameObject> prefabs = new List<GameObject>();
            [Range(0f, 1f)] public float probability = 1f;
            [Tooltip("Anchor frame (m): x = along the trail, z = away from the trail (along the trail at a ford).")]
            public Vector3 offset;
            [Tooltip("Random extra offset (m) on x / z.")]
            public float offsetJitter = 0.15f;
            public VignetteOrient orient = VignetteOrient.AsModelled;
            [Tooltip("Rotation (deg) after orientation: x pitch, y yaw, z roll.")]
            public Vector3 rotation;
            [Tooltip("Random yaw (+-deg).")]
            public float yawJitter = 15f;
            [Tooltip("Random pitch / roll (+-deg).")]
            public float tiltJitter = 3f;
            [Tooltip("Longest mesh dimension (m) after scaling; 0 = the prefab's own size.")]
            public float fitSize;
            [Tooltip("Ford anchor: fitSize is added to the ford length (logs spanning the water).")]
            public bool fitToSpan;
            [Tooltip("Ford anchor: -1 / +1 moves the piece to the near / far bank (offset z added to half the ford length).")]
            public int spanEnd;
            [Tooltip("Non-uniform stretch after fitting (a rock made into a standing stone).")]
            public Vector3 stretch = Vector3.one;
            [Tooltip("Random uniform scale (+- fraction).")]
            public float scaleJitter = 0.08f;
            public VignetteSeat seat = VignetteSeat.Ground;
            [Tooltip("Sunk into the ground / previous piece (m).")]
            public float sink = 0.05f;
            [Tooltip("Float seat: centre height above the anchor base (m).")]
            public float lift;
            [Range(0f, 1f), Tooltip("0 = upright, 1 = follows the terrain normal.")]
            public float alignToGround = 0.6f;
            [Tooltip("Collider spawned near the player (if the prefab has one).")]
            public bool solid;
        }

        [System.Serializable]
        public class Vignette
        {
            public string name;
            [Tooltip("1..255, stored in the instances (0 = ordinary dressing). Keep it stable: the lore pass will key on it.")]
            public byte id;
            public bool enabled = true;
            [TextArea(2, 4)] public string story;
            [TextArea(2, 4), Tooltip("Short in-world text (a note, a remark) for the later lore pass.")]
            public string lore;
            [Tooltip("Source key (e.g. the slug of an imported vignette).")]
            public string key;
            [Tooltip("Comma-separated themes: two vignettes sharing one are near-duplicates and keep familySpacing apart.")]
            public string family;
            public float familySpacing = 600f;

            [Header("Where")]
            public VignetteAnchor anchor = VignetteAnchor.Roadside;
            public bool onMain = true, onSecondary = true, onGameTrail = true;
            [Tooltip("Straight-line distance (m) to the nearest hamlet / village; max 0 = no limit.")]
            public float minHamletDistance, maxHamletDistance;
            [Tooltip("Slope (deg) of the footprint's mean plane.")]
            public float maxSlope = 12f;
            [Tooltip("Bumpiness: the ground may leave the footprint's mean plane by half this (m).")]
            public float maxRelief = 0.7f;
            [Tooltip("Water within this distance (m); 0 = not needed.")]
            public float maxWaterDistance;
            [Tooltip("ShuttleWreck within this distance (m); 0 = not needed.")]
            public float maxWreckDistance;
            public float minWreckDistance;
            [Tooltip("A quest zone whose name contains one of these within maxZoneDistance (empty = not needed).")]
            public List<string> nearZones = new List<string>();
            public float maxZoneDistance = 1000f;
            [Range(0f, 1f), Tooltip("Tree cover around the trail sample (0 = anywhere).")]
            public float minForest;
            [Tooltip("Ford anchor: ford length range (m).")]
            public Vector2 fordLength = new Vector2(1.5f, 10f);
            [Tooltip("Junction anchor: when the forks run out, fall back to ordinary roadside spots.")]
            public bool junctionFallback;

            [Header("How many")]
            public int copies = 5;
            [Tooltip("From another copy of this vignette (m).")]
            public float spacingSame = 400f;
            [Tooltip("From any other vignette (m); the larger of the two vignettes' values applies.")]
            public float spacingOthers = 70f;
            [Tooltip("Signage (cairn, milestone): any other scene may stand as close as this vignette's spacingOthers.")]
            public bool marker;
            [Tooltip("From the trail edge to the anchor (m).")]
            public Vector2 edgeOffset = new Vector2(2f, 4f);
            [Tooltip("Footprint radius (m): no tree, no path stone, no other trail inside.")]
            public float radius = 2.5f;

            public List<Piece> pieces = new List<Piece>();
        }

        public List<Vignette> vignettes = new List<Vignette>();

        public static PathVignetteSet LoadOrCreate(string path)
        {
            var set = AssetDatabase.LoadAssetAtPath<PathVignetteSet>(path);
            if (set != null) return set;
            set = CreateInstance<PathVignetteSet>();
            PathAssetBuilder.EnsureFolder(System.IO.Path.GetDirectoryName(path).Replace('\\', '/'));
            AssetDatabase.CreateAsset(set, path);
            PathVignetteDefaults.Fill(set);
            EditorUtility.SetDirty(set);
            AssetDatabase.SaveAssets();
            return set;
        }
    }
}
