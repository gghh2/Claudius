using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Plans the long walks of the NPCs (errands of <see cref="NPCRoutine"/>), without NavMesh:
/// a short trip goes straight; a longer one takes the paths of the
/// <see cref="WorldRouteGraph"/> when one passes close to both ends. A leg that crosses
/// water is refused (the paths themselves are trusted: fords are dressed for walking).
/// A trip that starts or ends on a pontoon (<see cref="PontoonWalkway"/>) goes by its ramp.
/// Local obstacles stay the job of the feelers and the watchdog of <see cref="NPCMovement"/>.
/// Inside a hamlet of the NavMesh pilot (<see cref="NPCNavPilot"/>), the NavMesh plans the way instead.
/// </summary>
public static class NPCTravel
{
    const float DirectMaxDistance = 35f;   // shorter trips go straight
    const float PathMaxAccess = 45f;       // max distance from an end to the network
    const float PathDetourFactor = 2.5f;   // a path route this much longer than the straight line is not worth it
    const float RetryDetourFactor = 4f, RetryDetourSlack = 80f;   // a retry (preferPath) still refuses a path tour longer than this (BUG-20261218-143145)
    const float LongTripDistance = 60f;    // beyond this the paths are taken whenever they pass close (cross-country is slow)
    const float WaterSampleStep = 3f;
    const float RouteStartSkip = 6f;       // route points this close to the start are skipped (no back-and-forth)
    const int WalkableMask = (1 << 0) | (1 << 6); // Default (terrain, floors) + Obstacles (rocks); not Water

    /// <summary>
    /// Waypoints from <paramref name="from"/> to <paramref name="to"/> (last one = to), or null if every
    /// way crosses water. <paramref name="preferPath"/>: the straight line failed, take the paths if any.
    /// </summary>
    public static List<Vector3> Plan(Vector3 from, Vector3 to, bool preferPath = false)
    {
        // NavMesh pilot: both ends in a baked hamlet with a full path between them, the NavMesh finds the way
        // (NPCMovement turns the leg into NavMesh corners). No path graph, no pontoon detour, no water test.
        if (NPCNavPilot.CanWalk(from, to)) return new List<Vector3> { to };

        // Pontoons: on and off a deck only by its ramp (a deck edge is a wall from below, a drop from above).
        PontoonWalkway off = PontoonWalkway.At(from, out bool fromRamp);
        PontoonWalkway on = PontoonWalkway.At(to, out bool toRamp);
        if (off == null && on == null) return PlanGround(from, to, preferPath);
        if (off != null && off == on) return new List<Vector3> { to };   // along the same deck and ramp: straight

        var route = new List<Vector3>();
        Vector3 start = from;
        if (off != null)
        {
            if (!fromRamp) route.Add(off.rampTop);
            route.Add(off.rampFoot);
            route.Add(off.bankEntry);
            start = off.bankEntry;
        }
        List<Vector3> ground = PlanGround(start, on != null ? on.bankEntry : to, preferPath);   // its last point = its end
        if (ground == null) return null;
        route.AddRange(ground);
        if (on != null)
        {
            route.Add(on.rampFoot);
            if (!toRamp) route.Add(on.rampTop);
            route.Add(to);
        }
        return route;
    }

    /// <summary>The ground part of <see cref="Plan"/>: straight, or along the paths.</summary>
    static List<Vector3> PlanGround(Vector3 from, Vector3 to, bool preferPath)
    {
        float direct = WorldRouteGraph.FlatDistance(from, to);
        bool directDry = IsDryLine(from, to);
        if (!preferPath && direct <= DirectMaxDistance && directDry) return new List<Vector3> { to };

        WorldRouteGraph graph = WorldRouteGraph.Current;
        List<Vector3> path = graph != null ? graph.BuildRoute(from, to, PathMaxAccess) : null;
        if (path != null && path.Count > 0)
        {
            TrimStart(path, from);
            float length = path.Count > 0 ? Length(from, path, to) : 0f;
            if (path.Count > 0 && IsDryLine(from, path[0]) && IsDryLine(path[path.Count - 1], to)
                && (preferPath ? length <= direct * RetryDetourFactor + RetryDetourSlack   // blocked 20 m from the tree: no 400 m tour back by the hamlet
                               : !directDry || direct > LongTripDistance || length <= direct * PathDetourFactor))
            {
                path.Add(to);
                return path;
            }
        }
        return directDry ? new List<Vector3> { to } : null;
    }

    /// <summary>
    /// True if no point of the straight segment is under water. The walking surface is
    /// probed (floors and decks count: a platform over the water is dry).
    /// </summary>
    public static bool IsDryLine(Vector3 a, Vector3 b)
    {
        if (!WaterLevel.IsAvailable) return true;
        float distance = WorldRouteGraph.FlatDistance(a, b);
        int steps = Mathf.Max(1, Mathf.CeilToInt(distance / WaterSampleStep));
        float top = Mathf.Max(a.y, b.y) + 3f;
        for (int i = 0; i <= steps; i++)
        {
            Vector3 p = Vector3.Lerp(a, b, i / (float)steps);
            p.y = SurfaceHeight(p, top);
            if (!NPCMovement.IsDryPoint(p)) return false;
        }
        return true;
    }

    /// <summary>Height of what one walks on at (x, z) below <paramref name="top"/> (terrain as fallback).</summary>
    static float SurfaceHeight(Vector3 p, float top)
    {
        RaycastHit hit;
        if (Physics.Raycast(new Vector3(p.x, top, p.z), Vector3.down, out hit, 80f, WalkableMask, QueryTriggerInteraction.Ignore))
            return hit.point.y;
        return WorldRouteGraph.GroundHeight(p, p.y);
    }

    /// <summary>A random dry point within <paramref name="radius"/> of <paramref name="center"/> (center if none found).</summary>
    public static Vector3 DryPointNear(Vector3 center, float radius)
    {
        for (int i = 0; i < 8; i++)
        {
            Vector2 c = Random.insideUnitCircle * radius;
            Vector3 p = center + new Vector3(c.x, 0f, c.y);
            p.y = SurfaceHeight(p, center.y + 3f);
            if (NPCMovement.IsDryPoint(p)) return p;
        }
        return center;
    }

    /// <summary>Drops the first route points that are (nearly) behind the walker.</summary>
    static void TrimStart(List<Vector3> path, Vector3 from)
    {
        int skip = 0;
        while (skip < path.Count - 1 && WorldRouteGraph.FlatDistance(path[skip], from) < RouteStartSkip) skip++;
        if (skip > 0) path.RemoveRange(0, skip);
    }

    static float Length(Vector3 from, List<Vector3> path, Vector3 to)
    {
        float length = WorldRouteGraph.FlatDistance(from, path[0]) + WorldRouteGraph.FlatDistance(path[path.Count - 1], to);
        for (int i = 1; i < path.Count; i++) length += WorldRouteGraph.FlatDistance(path[i - 1], path[i]);
        return length;
    }

    // ───────── Reachability (BUG-20261218-140632) ─────────

    const float ApproachStep = 1.5f;          // body tests this far apart along the last leg (m)
    const float ApproachSideStep = 1.3f;      // a trunk in the way is walked around this far to one side (m)
    static readonly Collider[] bodyOverlap = new Collider[16];

    /// <summary>
    /// True if a walker can get from <paramref name="from"/> to <paramref name="to"/>: a dry route exists
    /// (<see cref="Plan"/>) and its last leg, off the paths (the forest, the bushes), is not barred by a wall of
    /// trunks or rocks (<see cref="WalkableLine"/>). Chore and work spots are picked with it: an NPC no longer
    /// sets off for a spot deep in the jungle where it gets stuck against the giants.
    /// </summary>
    public static bool CanReach(Vector3 from, Vector3 to)
    {
        List<Vector3> route = Plan(from, to);
        if (route == null || route.Count == 0) return false;
        Vector3 legStart = route.Count >= 2 ? route[route.Count - 2] : from;
        return WalkableLine(legStart, to);
    }

    /// <summary>
    /// True if a walker can go straight from <paramref name="a"/> to <paramref name="b"/>: at each step a body-sized
    /// capsule is free, or free a step to either side (one trunk is walked around; a wall of them is not). People,
    /// animals and loose things (rigidbodies) are ignored.
    /// </summary>
    public static bool WalkableLine(Vector3 a, Vector3 b)
    {
        Vector3 d = b - a;
        d.y = 0f;
        float length = d.magnitude;
        if (length < 0.5f) return true;
        Vector3 side = Vector3.Cross(Vector3.up, d / length) * ApproachSideStep;
        int steps = Mathf.Max(1, Mathf.CeilToInt(length / ApproachStep));
        for (int i = 1; i <= steps; i++)
        {
            Vector3 p = Vector3.Lerp(a, b, i / (float)steps);
            if (BodyFree(p) || BodyFree(p + side) || BodyFree(p - side)) continue;
            return false;
        }
        return true;
    }

    static bool BodyFree(Vector3 p)
    {
        p.y = WorldRouteGraph.GroundHeight(p, p.y);
        int n = Physics.OverlapCapsuleNonAlloc(p + Vector3.up * 0.65f, p + Vector3.up * 1.6f, 0.4f, bodyOverlap,
                                               Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Collider c = bodyOverlap[i];
            if (c.attachedRigidbody != null || c is CharacterController) continue;
            return false;
        }
        return true;
    }
}
