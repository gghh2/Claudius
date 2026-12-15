using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Gather nodes stored as data, not scene objects (Lot C1), written by
/// Tools/Claudius/World/Gather Nodes (<c>GatherNodePlacer</c>, editor) next to existing props
/// (path dressing, rocks, vegetation), denser along the paths and around the hamlets.
/// Loaded at run time from <c>Resources/World/GatherNodes</c> by <see cref="GatherNodes"/>.
///   - <see cref="nodes"/>: one entry per node, with a STABLE id (hash of kind and position, see
///     <see cref="StableId"/>): the save keeps the emptied nodes by id, so re-running the placer
///     keeps the state of the nodes that did not move;
///   - <see cref="visuals"/>: optional prefab per <see cref="GatherKind"/> (a pile of branches, a flint,
///     a herb tuft), shown near the player while the node can be gathered and hidden once emptied.
///     A null visual: the node relies on the prop it was placed by.
/// </summary>
public class GatherNodeSet : ScriptableObject
{
    public const string ResourcePath = "World/GatherNodes";

    [System.Serializable]
    public struct Node
    {
        public uint id;
        public GatherKind kind;
        public Vector3 position;   // on the ground (feet of the gatherer)
        public float yaw;          // of the visual
    }

    [Tooltip("Optional visual per GatherKind (index = (int)kind): Branch, Fibre, Flint, Herbs, Resin.")]
    public GameObject[] visuals = new GameObject[5];
    [Tooltip("Uniform scale applied to the visuals.")]
    public float visualScale = 1f;
    public List<Node> nodes = new List<Node>();

    public GameObject VisualFor(GatherKind kind)
    {
        int i = (int)kind;
        return visuals != null && i >= 0 && i < visuals.Length ? visuals[i] : null;
    }

    /// <summary>
    /// Stable id of a node: FNV-1a of its kind and its position rounded to 25 cm. Never 0.
    /// The placer resolves the rare collisions by nudging the position.
    /// </summary>
    public static uint StableId(GatherKind kind, Vector3 position)
    {
        unchecked
        {
            uint h = 2166136261u;
            h = (h ^ (uint)kind) * 16777619u;
            h = (h ^ (uint)Mathf.RoundToInt(position.x * 4f)) * 16777619u;
            h = (h ^ (uint)Mathf.RoundToInt(position.y * 4f)) * 16777619u;
            h = (h ^ (uint)Mathf.RoundToInt(position.z * 4f)) * 16777619u;
            return h == 0u ? 1u : h;
        }
    }
}
