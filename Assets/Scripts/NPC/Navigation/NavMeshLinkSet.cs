using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The NavMesh links of the world (ADR 0006), written by the world bake (WorldNavMeshBaker) and added at load by
/// <see cref="NavMeshLinkLoader"/>: seams between two blocks that the NavMesh does not join by itself (two
/// resolutions, or tiles not stitched), and pontoon ramps whose foot stands in the water. Plain data, no GameObject
/// per link: there can be hundreds.
/// </summary>
public class NavMeshLinkSet : ScriptableObject
{
    [System.Serializable]
    public struct Link
    {
        [Tooltip("Owner of the link: « seam:x:<bx>:<bz> », « seam:z:<bx>:<bz> » or « ramp:<object> ». Rebuilt by owner.")]
        public string key;
        public Vector3 start;
        public Vector3 end;
        public float width;
    }

    [Tooltip("Agent type of the links (the « PNJ » type of the bake).")]
    public int agentTypeID;
    public List<Link> links = new List<Link>();

    /// <summary>Removes the links of the owners for which <paramref name="match"/> is true; returns how many.</summary>
    public int RemoveWhere(System.Predicate<string> match) => links.RemoveAll(l => match(l.key));
}
