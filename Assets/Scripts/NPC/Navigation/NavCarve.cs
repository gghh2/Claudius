using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Objects that appear during a game (player's fire and camp, felled trunk, billets) cut the baked NavMesh in place
/// with a carving <see cref="NavMeshObstacle"/> (ADR 0006): no rebake in Play. Carving only once at rest
/// (<see cref="NavMeshObstacle.carveOnlyStationary"/>), so a falling trunk or a carried billet costs nothing.
/// One line at each place such an object is created: <c>NavCarve.Add(go)</c>.
/// </summary>
public static class NavCarve
{
    const float MinSide = 0.2f;
    const float RestSeconds = 0.5f;
    const float MoveThreshold = 0.1f;

    /// <summary>
    /// A carving box around the renderers of <paramref name="go"/> (its solid colliders when it has none), in its
    /// own space. Nothing if it already has an obstacle or nothing solid. Returns the obstacle (or null).
    /// </summary>
    public static NavMeshObstacle Add(GameObject go)
    {
        if (go == null) return null;
        NavMeshObstacle o = go.GetComponent<NavMeshObstacle>();
        if (o != null) return o;
        if (!LocalBounds(go, out Bounds b)) return null;
        return Box(go, b.center, b.size);
    }

    /// <summary>A carving box of local <paramref name="center"/> / <paramref name="size"/> on <paramref name="go"/>.</summary>
    public static NavMeshObstacle Box(GameObject go, Vector3 center, Vector3 size)
    {
        if (go == null) return null;
        NavMeshObstacle o = go.GetComponent<NavMeshObstacle>();
        if (o == null) o = go.AddComponent<NavMeshObstacle>();
        o.shape = NavMeshObstacleShape.Box;
        o.center = center;
        o.size = new Vector3(Mathf.Max(MinSide, Mathf.Abs(size.x)), Mathf.Max(MinSide, Mathf.Abs(size.y)), Mathf.Max(MinSide, Mathf.Abs(size.z)));
        o.carving = true;
        o.carveOnlyStationary = true;
        o.carvingTimeToStationary = RestSeconds;
        o.carvingMoveThreshold = MoveThreshold;
        return o;
    }

    /// <summary>Switches the obstacle of <paramref name="go"/> on or off (a billet on the ground / on a shoulder).</summary>
    public static void Set(GameObject go, bool on)
    {
        if (go == null) return;
        NavMeshObstacle o = on ? Add(go) : go.GetComponent<NavMeshObstacle>();
        if (o != null) o.enabled = on;
    }

    /// <summary>Bounds of the renderers (else solid colliders) of <paramref name="go"/>, in its local space.</summary>
    static bool LocalBounds(GameObject go, out Bounds local)
    {
        Bounds acc = default;
        bool any = false;
        Transform t = go.transform;
        void Grow(Bounds w)
        {
            Vector3 c = w.center, e = w.extents;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = c + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
                Vector3 p = t.InverseTransformPoint(corner);
                if (!any) { acc = new Bounds(p, Vector3.zero); any = true; }
                else acc.Encapsulate(p);
            }
        }
        // Renderers first: their bounds follow the transform at once (a collider's wait for the physics sync).
        foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            if (r != null && r.enabled && !(r is ParticleSystemRenderer) && !(r is TrailRenderer) && !(r is LineRenderer)) Grow(r.bounds);
        if (!any)
            foreach (Collider c in go.GetComponentsInChildren<Collider>(true))
                if (c != null && !c.isTrigger) Grow(c.bounds);
        local = acc;
        return any;
    }
}
