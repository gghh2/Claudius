using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Is a point of the ground inside a building, or under a low floor (BUG-20261217-215514 « il casse sa maison à la
/// hache »: a woodpile's chopping block laid inside a round hut, the splitter chopping at the wall from outside)?
/// A hut is a hollow, non-convex mesh collider: an overlap test at a point inside it finds nothing, so the test
/// looks from outside instead: horizontal rays come toward the point from <see cref="Directions"/> sides; when one
/// building (an <see cref="NPCHome"/>, else a single collider) stops most of them before they reach it, the point is
/// walled in. A door lets one or two rays through, a lone tree or a fence stops one or two: not enough.
/// Runtime (chore sites, NPCRoutine.Chores.cs) and editor (the woodpile fix menu) share it. Read-only physics queries.
/// </summary>
public static class BuildingEnclosure
{
    /// <summary>Rays toward the point, evenly spread.</summary>
    public const int Directions = 8;
    /// <summary>Rays stopped by the same building to call the point walled in.</summary>
    public const int WalledRays = 5;
    /// <summary>Rays start this far from the point (m): beyond the walls of a hut, short of the next house.</summary>
    public const float Reach = 6f;
    /// <summary>Rays stop this short of the point (m): its own prop (a chopping block) does not count.</summary>
    public const float StopShort = 0.5f;
    /// <summary>Height of the rays above the ground (m): wall height, over the low fences and the woodpiles' top.</summary>
    public const float RayHeight = 1.4f;

    static readonly Dictionary<Object, int> counts = new Dictionary<Object, int>();

    /// <summary>
    /// True if <paramref name="ground"/> (a point on the ground) is walled in by one building: most rays from around
    /// are stopped by it before they reach the point.
    /// </summary>
    public static bool IsWalledIn(Vector3 ground)
    {
        counts.Clear();
        Vector3 target = ground + Vector3.up * RayHeight;
        for (int i = 0; i < Directions; i++)
        {
            Vector3 dir = Quaternion.Euler(0f, i * (360f / Directions), 0f) * Vector3.forward;
            Vector3 from = target + dir * Reach;
            if (!Physics.Raycast(from, -dir, out RaycastHit hit, Reach - StopShort, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                continue;
            if (hit.collider is TerrainCollider) continue;
            Object owner = Owner(hit.collider);
            counts.TryGetValue(owner, out int n);
            counts[owner] = ++n;
            if (n >= WalledRays) return true;
        }
        return false;
    }

    /// <summary>
    /// True if something solid lies over <paramref name="ground"/> between <paramref name="low"/> and
    /// <paramref name="high"/> metres above it (a stilt hut's floor: no chopping under it). The eaves of the huts
    /// (2.4 m and up) are above the default band.
    /// </summary>
    public static bool IsUnderLowCover(Vector3 ground, float low = 0.7f, float high = 2.0f)
    {
        Vector3 from = ground + Vector3.up * high;
        if (!Physics.Raycast(from, Vector3.down, out RaycastHit hit, high - low, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            return false;
        return !(hit.collider is TerrainCollider);
    }

    /// <summary>The building a collider belongs to: its house (NPCHome), else the collider itself.</summary>
    static Object Owner(Collider c)
    {
        NPCHome home = c.GetComponentInParent<NPCHome>();
        return home != null ? (Object)home : c;
    }
}
