using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Star-shaped collision of a terrain tree with buttress roots, in prefab-local
/// space at scale 1 (measured from the mesh by TreeCollisionShapeBaker).
/// The terrain itself only supports one primitive collider on the root of a tree
/// prototype (the thin trunk capsule); the buttresses are added near the player
/// by <see cref="TreeColliderProxyPool"/>.
/// </summary>
[CreateAssetMenu(menuName = "Claudius/Vegetation/Tree Collision Shape")]
public class TreeCollisionShape : ScriptableObject
{
    [Serializable]
    public struct Buttress
    {
        [Tooltip("Direction in the prefab XZ plane, degrees from +X toward +Z.")]
        public float angleDeg;
        [Tooltip("Inner end of the top edge: distance from the axis (m) and height (m).")]
        public float innerRadius, innerHeight;
        [Tooltip("Tip of the top edge, near the ground: distance (m) and height (m).")]
        public float tipRadius, tipHeight;
        [Tooltip("Thickness across the root (m).")]
        public float thickness;
    }

    [Tooltip("Tree prototype prefab this shape belongs to.")]
    public GameObject prefab;
    [Tooltip("Radius of the trunk capsule put on the prefab root (m).")]
    public float trunkRadius = 1f;
    public List<Buttress> buttresses = new List<Buttress>();

    /// <summary>
    /// World-space box of one buttress for a tree instance (position on the
    /// ground, yaw in degrees, width / height scales).
    /// </summary>
    public static void BoxFor(in Buttress b, Vector3 root, float yawDeg, float widthScale, float heightScale,
        out Vector3 center, out Quaternion rotation, out Vector3 size)
    {
        float a = b.angleDeg * Mathf.Deg2Rad;
        Vector3 dir = Quaternion.Euler(0f, yawDeg, 0f) * new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
        Vector3 inner = root + dir * (b.innerRadius * widthScale) + Vector3.up * (b.innerHeight * heightScale);
        Vector3 tip = root + dir * (b.tipRadius * widthScale) + Vector3.up * (b.tipHeight * heightScale);

        Vector3 along = tip - inner;                    // down and outward, along the top edge
        float length = along.magnitude;
        along /= Mathf.Max(length, 1e-4f);
        Vector3 side = Vector3.Cross(Vector3.up, dir).normalized;
        Vector3 below = Vector3.Cross(along, side);     // perpendicular to the edge, in the root plane
        if (below.y > 0f) below = -below;

        // Just deep enough for the lower face (parallel to the top edge) to pass under the
        // ground at the foot of the inner end: distance from (inner radius, ground) to the
        // edge line. Deeper boxes stick out through the trunk on the far side
        // (BUG-20261213-230338: an innerHeight 4 m root made a ~10 m slab, wall in the void).
        float rise = inner.y - root.y;
        float horizontal = new Vector2(along.x, along.z).magnitude;
        float depth = rise * horizontal + 0.3f;
        center = (inner + tip) * 0.5f + below * (depth * 0.5f);
        rotation = Quaternion.LookRotation(along, -below);
        // A negative width scale mirrors X and Z (a half turn): positions above stay right, sizes must be positive.
        size = new Vector3(b.thickness * Mathf.Abs(widthScale), Mathf.Abs(depth), length);
    }
}
