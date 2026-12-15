using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Where one sits on each seat-like prefab (<see cref="SeatRules"/>): written by the editor tool
/// (Tools/Claudius/World/Seats - Bake shapes, which reads the meshes), read at run time by <see cref="SeatIndex"/>.
/// A shape is found by its prefab (the instanced props of a <see cref="PathPropSet"/>) or by its main mesh
/// (a scene object, whatever its name). Loaded from <c>Resources/World/SeatShapes</c>.
/// </summary>
public class SeatShapeSet : ScriptableObject
{
    public const string ResourcePath = "World/SeatShapes";

    [System.Serializable]
    public struct Point
    {
        [Tooltip("Centre of the sitting surface.")]
        public Vector3 position;
        [Tooltip("Facing of the sitter (flat). Zero: any facing (stool, stump) or either side (bench, log).")]
        public Vector3 forward;
    }

    [System.Serializable]
    public class Shape
    {
        public string prefabName;
        public GameObject prefab;
        public SeatShapeKind kind;
        [Tooltip("Main mesh of the prefab (LOD0): how a scene object is recognised.")]
        public Mesh mesh;
        [Tooltip("Long axis of a bench or a log, in the prefab root's space (zero otherwise).")]
        public Vector3 rootAxis;
        public Point[] rootPoints = new Point[0];
        [Tooltip("The same, in the space of the object that holds the main mesh.")]
        public Vector3 nodeAxis;
        public Vector3 nodeUp = Vector3.up;
        public Point[] nodePoints = new Point[0];
    }

    public List<Shape> shapes = new List<Shape>();
}
