using System;
using UnityEngine;

/// <summary>
/// Puts a body that is moved by code (time skip catch-up) back on the ground, in a free spot:
///   - ground: ray cast down from <see cref="ProbeHeight"/> above against every solid,
///     non-character collider (terrain, rocks, floors); <c>Terrain.SampleHeight</c> as fallback
///     when nothing is hit (collider missing or not loaded yet);
///   - free spot: the target itself, else rings up to <c>searchRadius</c> (3 m) around it,
///     tested with <c>Physics.OverlapCapsule</c> (walls, props, other characters block;
///     the terrain and the body itself do not).
/// No position is ever left buried or floating: when no free spot exists, the grounded target is used.
/// </summary>
public static class GroundSnap
{
    public const float DefaultSearchRadius = 3f;
    const float ProbeHeight = 50f;
    const float ProbeDepth = 150f;
    /// <summary>A surface up to this height above the target still counts as « its » ground (a step, a floor).</summary>
    const float StepUp = 1.5f;
    const float CapsuleLift = 0.05f;
    const float RingStep = 0.75f;
    const int PointsPerRing = 8;

    static readonly RaycastHit[] hits = new RaycastHit[32];
    static readonly Collider[] overlaps = new Collider[32];

    /// <summary>
    /// Ground height under (x, z). Picks the highest surface not above <paramref name="near"/>.y + StepUp
    /// (so a roof or a branch overhead is ignored); if every surface is above that (body buried),
    /// the lowest one above it. Terrain height as fallback.
    /// </summary>
    public static bool TryGroundHeight(Vector3 near, Transform self, out float height)
    {
        Vector3 origin = new Vector3(near.x, near.y + ProbeHeight, near.z);
        int n = Physics.RaycastNonAlloc(origin, Vector3.down, hits, ProbeHeight + ProbeDepth, ~0, QueryTriggerInteraction.Ignore);
        float limit = near.y + StepUp;
        float below = float.NegativeInfinity;
        float above = float.PositiveInfinity;
        for (int i = 0; i < n; i++)
        {
            Collider c = hits[i].collider;
            if (c == null || IsCharacter(c, self)) continue;
            float y = hits[i].point.y;
            if (y <= limit) { if (y > below) below = y; }
            else if (y < above) above = y;
        }
        if (!float.IsNegativeInfinity(below)) { height = below; return true; }
        if (!float.IsPositiveInfinity(above)) { height = above; return true; }
        return TryTerrainHeight(near, out height);
    }

    /// <summary>Height of the active terrain tile covering (x, z).</summary>
    public static bool TryTerrainHeight(Vector3 point, out float height)
    {
        Terrain[] terrains = Terrain.activeTerrains;
        for (int i = 0; i < terrains.Length; i++)
        {
            Terrain t = terrains[i];
            if (t == null || t.terrainData == null) continue;
            Vector3 o = t.GetPosition();
            Vector3 size = t.terrainData.size;
            if (point.x < o.x || point.z < o.z || point.x > o.x + size.x || point.z > o.z + size.z) continue;
            height = o.y + t.SampleHeight(point);
            return true;
        }
        height = point.y;
        return false;
    }

    /// <summary>True if a capsule (feet at <paramref name="feet"/>) overlaps nothing solid but the terrain and itself.</summary>
    public static bool IsFree(Vector3 feet, float radius, float bodyHeight, Transform self)
    {
        radius = Mathf.Max(0.1f, radius);
        Vector3 bottom = feet + Vector3.up * (radius + CapsuleLift);
        Vector3 top = feet + Vector3.up * Mathf.Max(radius + CapsuleLift, bodyHeight - radius);
        int n = Physics.OverlapCapsuleNonAlloc(bottom, top, radius, overlaps, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Collider c = overlaps[i];
            if (c == null || c is TerrainCollider) continue;
            if (self != null && c.transform.IsChildOf(self)) continue;
            return false;
        }
        return true;
    }

    /// <summary>
    /// Feet position on the ground at <paramref name="target"/> or in the nearest free spot within
    /// <paramref name="searchRadius"/>. <paramref name="accept"/> (optional) filters the points (e.g. dry).
    /// Returns false when no free spot was found: <paramref name="feet"/> is then the grounded target.
    /// </summary>
    public static bool FindSpot(Vector3 target, float radius, float bodyHeight, Transform self,
                                float searchRadius, Func<Vector3, bool> accept, out Vector3 feet)
    {
        Vector3 fallback = Grounded(target, self);
        feet = fallback;
        if (Accept(fallback, accept) && IsFree(fallback, radius, bodyHeight, self)) return true;

        float startAngle = UnityEngine.Random.Range(0f, 360f);
        for (float r = RingStep; r <= searchRadius + 0.01f; r += RingStep)
        {
            for (int k = 0; k < PointsPerRing; k++)
            {
                float a = (startAngle + k * 360f / PointsPerRing) * Mathf.Deg2Rad;
                Vector3 p = Grounded(target + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r), self);
                if (!Accept(p, accept) || !IsFree(p, radius, bodyHeight, self)) continue;
                feet = p;
                return true;
            }
        }
        return false;
    }

    /// <summary>Radius and height of a body, from its solid collider (world bounds).</summary>
    public static void BodySize(Collider body, out float radius, out float bodyHeight)
    {
        if (body == null) { radius = 0.3f; bodyHeight = 1.8f; return; }
        Bounds b = body.bounds;
        radius = Mathf.Clamp(Mathf.Min(b.extents.x, b.extents.z), 0.1f, 1.5f);
        bodyHeight = Mathf.Max(b.size.y, radius * 2f + 0.1f);
    }

    static Vector3 Grounded(Vector3 p, Transform self)
    {
        float y;
        if (TryGroundHeight(p, self, out y)) p.y = y;
        return p;
    }

    static bool Accept(Vector3 p, Func<Vector3, bool> accept)
    {
        return accept == null || accept(p);
    }

    /// <summary>Bodies that move (the snapped one, NPCs, creatures, player) are not ground.</summary>
    static bool IsCharacter(Collider c, Transform self)
    {
        if (self != null && c.transform.IsChildOf(self)) return true;
        if (c is CharacterController) return true;
        Rigidbody rb = c.attachedRigidbody;
        if (rb != null && !rb.isKinematic) return true;
        return c.GetComponentInParent<NPCMovement>() != null
            || c.GetComponentInParent<CreatureBrain>() != null
            || c.GetComponentInParent<PlayerControllerCC>() != null;
    }
}
