using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Every seat of the world (BUG-20261215-144635): chairs, stools, benches, logs and stumps become generic
/// <see cref="FireSeat"/>s when the Game scene starts, so the player (« [E] S'asseoir », <see cref="PlayerFireSeat"/>)
/// and the NPCs (NPCRoutine.Seats.cs) can sit on them.
///   - what is a seat and where one sits on it: <see cref="SeatShapeSet"/> (<c>Resources/World/SeatShapes</c>), baked
///     from the meshes by Tools/Claudius/World/Seats - Bake shapes after the name rules of <see cref="SeatRules"/>;
///   - scene objects are recognised by their mesh (whatever their name or their parent: hamlets, interiors);
///   - the instanced props of the <see cref="PathPropRenderer"/> sets (no GameObject) by their prefab;
///   - a seat is kept only if it can be used: upright, at sitting height above its floor, dry, with head room
///     and a free spot next to it to walk up to. A stool faces the fire or the table next to it.
/// Nothing is saved and nothing is written to the scene: the seats are rebuilt at each load, so they always match
/// the props that are there. No shape data (tool not run yet): nothing happens, nothing breaks.
/// </summary>
public class SeatIndex : MonoBehaviour
{
    const float MinSeatHeight = 0.15f;      // sitting surface above its floor (m)
    const float MaxSeatHeight = 0.95f;
    const float MaxTilt = 25f;              // degrees off the vertical: a toppled stool is not a seat
    const float ApproachDistance = 0.75f;   // seat centre -> where the sitter walks to
    const float FireRadius = 5f;            // a stool this close to a fire faces it
    const float TableReach = 0.9f;          // ... or the table this close
    const float BodyRadius = 0.3f;
    const float BodyHeight = 1.7f;
    const float MarkerClearance = 0.5f;     // a vigil marker already covers that place
    const double SliceMilliseconds = 3.0;   // work per frame while the index builds

    public static SeatIndex Instance { get; private set; }

    /// <summary>Seats made (after the build).</summary>
    public int Count { get; private set; }
    /// <summary>True once every seat is in place.</summary>
    public bool Ready { get; private set; }

    SeatShapeSet shapes;
    readonly Dictionary<Mesh, SeatShapeSet.Shape> byMesh = new Dictionary<Mesh, SeatShapeSet.Shape>();
    readonly Dictionary<GameObject, SeatShapeSet.Shape> byPrefab = new Dictionary<GameObject, SeatShapeSet.Shape>();
    readonly List<Vector3> fires = new List<Vector3>();
    readonly List<Vector3> markers = new List<Vector3>();
    static readonly RaycastHit[] hits = new RaycastHit[24];
    static readonly Collider[] overlaps = new Collider[24];
    int rejectedHeight, rejectedWet, rejectedBlocked, rejectedTilt;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Instance = null; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        TryInstall();
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => TryInstall();

    static void TryInstall()
    {
        if (Instance != null) return;
        if (Object.FindFirstObjectByType<PlayerControllerCC>() == null) return;   // Game scene only
        SeatShapeSet data = Resources.Load<SeatShapeSet>(SeatShapeSet.ResourcePath);
        if (data == null || data.shapes == null || data.shapes.Count == 0) return;
        var go = new GameObject("SeatIndex");
        var index = go.AddComponent<SeatIndex>();
        index.shapes = data;
    }

    void Awake() { Instance = this; }
    void OnDestroy() { if (Instance == this) Instance = null; }

    IEnumerator Start()
    {
        yield return null;   // the prop renderers and the placed objects of the scene are up
        foreach (SeatShapeSet.Shape s in shapes.shapes)
        {
            if (s == null) continue;
            if (s.mesh != null && s.nodePoints != null && s.nodePoints.Length > 0) byMesh[s.mesh] = s;
            if (s.prefab != null && s.rootPoints != null && s.rootPoints.Length > 0) byPrefab[s.prefab] = s;
        }
        foreach (Campfire f in FindObjectsByType<Campfire>(FindObjectsSortMode.None)) fires.Add(f.transform.position);
        FireSeat.EnsureMarkers();
        foreach (FireSeat f in FireSeat.All) if (f != null && !f.IsGeneric) markers.Add(f.Surface);
        Physics.SyncTransforms();

        var watch = System.Diagnostics.Stopwatch.StartNew();

        // 1. Scene objects, by mesh.
        foreach (MeshFilter mf in FindObjectsByType<MeshFilter>(FindObjectsSortMode.None))
        {
            if (mf == null || mf.sharedMesh == null || !byMesh.TryGetValue(mf.sharedMesh, out SeatShapeSet.Shape shape)) continue;
            Transform node = mf.transform;
            if (Vector3.Angle(node.TransformDirection(shape.nodeUp), Vector3.up) > MaxTilt) { rejectedTilt++; continue; }
            Transform self = SeatObjectRoot(node);
            Vector3 axis = shape.nodeAxis.sqrMagnitude > 1e-6f ? node.TransformDirection(shape.nodeAxis) : Vector3.zero;
            foreach (SeatShapeSet.Point p in shape.nodePoints)
            {
                Vector3 fwd = p.forward.sqrMagnitude > 1e-6f ? node.TransformDirection(p.forward) : Vector3.zero;
                TryAdd(node.TransformPoint(p.position), fwd, axis, shape.kind, self);
            }
            if (watch.Elapsed.TotalMilliseconds > SliceMilliseconds) { yield return null; watch.Restart(); }
        }

        // 2. Instanced props (no GameObject), by prefab.
        foreach (PathPropRenderer r in FindObjectsByType<PathPropRenderer>(FindObjectsSortMode.None))
        {
            PathPropSet set = r != null ? r.set : null;
            if (set == null || set.prefabs == null) continue;
            var ofPrefab = new SeatShapeSet.Shape[set.prefabs.Count];
            bool any = false;
            for (int i = 0; i < ofPrefab.Length; i++)
                if (set.prefabs[i] != null && byPrefab.TryGetValue(set.prefabs[i], out ofPrefab[i])) any = true;
            if (!any) continue;
            int n = set.InstanceCount;
            for (int i = 0; i < n; i++)
            {
                // Only the prefab index is read first: two bytes, most props are not seats.
                int prefab = set.data[i * PathPropSet.Stride] | (set.data[i * PathPropSet.Stride + 1] << 8);
                if (prefab >= ofPrefab.Length || ofPrefab[prefab] == null || r.IsInstanceHidden(i)) continue;
                SeatShapeSet.Shape shape = ofPrefab[prefab];
                PathPropSet.Instance inst = set.Get(i);
                Matrix4x4 m = inst.Matrix;
                if (Vector3.Angle(m.MultiplyVector(Vector3.up), Vector3.up) > MaxTilt) { rejectedTilt++; continue; }
                Vector3 axis = shape.rootAxis.sqrMagnitude > 1e-6f ? m.MultiplyVector(shape.rootAxis) : Vector3.zero;
                foreach (SeatShapeSet.Point p in shape.rootPoints)
                {
                    Vector3 fwd = p.forward.sqrMagnitude > 1e-6f ? m.MultiplyVector(p.forward) : Vector3.zero;
                    TryAdd(m.MultiplyPoint3x4(p.position), fwd, axis, shape.kind, null);
                }
                if (watch.Elapsed.TotalMilliseconds > SliceMilliseconds) { yield return null; watch.Restart(); }
            }
        }

        Ready = true;
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] Sieges du monde : {Count} poses ({shapes.shapes.Count} formes). Ecartes : {rejectedHeight} hauteur, "
                      + $"{rejectedWet} dans l'eau, {rejectedBlocked} bloques, {rejectedTilt} renverses.");
    }

    /// <summary>The object whose colliders are the seat's own: the prefab instance the mesh belongs to (LOD parent included).</summary>
    static Transform SeatObjectRoot(Transform node)
    {
        Transform t = node;
        // LOD meshes and « Model » holders sit one or two levels under the object that carries the colliders.
        for (int i = 0; i < 3 && t.parent != null; i++)
        {
            Transform p = t.parent;
            bool holder = t.name == "Model" || p.name == "Model" || t.name.Contains("_LOD")
                          || p.GetComponent<LODGroup>() != null || p.childCount == 1;
            if (!holder) break;
            t = p;
        }
        return t;
    }

    /// <summary>Checks one place and makes its seat. <paramref name="forward"/> zero = facing to choose.</summary>
    void TryAdd(Vector3 surface, Vector3 forward, Vector3 axis, SeatShapeKind kind, Transform self)
    {
        foreach (Vector3 m in markers)
            if ((m - surface).sqrMagnitude < MarkerClearance * MarkerClearance) return;

        // Floor under the seat: the highest surface below it that is not the seat itself.
        float floor;
        if (!FloorUnder(surface, self, out floor)) { rejectedHeight++; return; }
        float h = surface.y - floor;
        if (h < MinSeatHeight || h > MaxSeatHeight) { rejectedHeight++; return; }
        if (!NPCMovement.IsDryPoint(new Vector3(surface.x, floor, surface.z))) { rejectedWet++; return; }

        // Head room: nothing solid where the chest and the head will be.
        int n = Physics.OverlapSphereNonAlloc(surface + Vector3.up * 0.75f, 0.28f, overlaps, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
            if (!IsSelfOrGround(overlaps[i], self)) { rejectedBlocked++; return; }

        forward.y = 0f;
        axis.y = 0f;
        Vector3 facing = forward.sqrMagnitude > 1e-6f ? forward.normalized : ChooseFacing(surface, axis, kind, self);

        Vector3 right = Vector3.Cross(Vector3.up, facing);
        // Walked to from the front if it is free. At a table: a chair from a side (its back is behind), a stool
        // from behind (a side is the next stool, or the way along the table).
        Vector3[] sides = kind == SeatShapeKind.Linear && axis.sqrMagnitude > 1e-6f
            ? new[] { facing, -facing }
            : kind == SeatShapeKind.Chair
                ? new[] { facing, right, -right, -facing }
                : new[] { facing, -facing, right, -right };
        foreach (Vector3 d in sides)
        {
            Vector3 feet = surface + d * ApproachDistance;
            float y;
            if (!GroundSnap.TryGroundHeight(new Vector3(feet.x, floor, feet.z), self, out y) || Mathf.Abs(y - floor) > 0.5f) continue;
            feet.y = y;
            if (!NPCMovement.IsDryPoint(feet) || !GroundSnap.IsFree(feet, BodyRadius, BodyHeight, self)) continue;
            FireSeat.CreateGeneric(transform, surface, facing, floor, feet, self);
            Count++;
            return;
        }
        rejectedBlocked++;
    }

    static bool IsSelfOrGround(Collider c, Transform self)
    {
        if (c == null || c is TerrainCollider) return true;
        return self != null && c.transform.IsChildOf(self);
    }

    /// <summary>Highest surface under the seat that is not the seat itself (its own collider top is within a hand of the surface).</summary>
    static bool FloorUnder(Vector3 surface, Transform self, out float floor)
    {
        floor = float.NegativeInfinity;
        int n = Physics.RaycastNonAlloc(surface + Vector3.up * 0.05f, Vector3.down, hits, 2.5f, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Collider c = hits[i].collider;
            if (c == null || (self != null && c.transform.IsChildOf(self))) continue;
            float y = hits[i].point.y;
            if (surface.y - y < 0.15f) continue;   // the top of the seat's own collider (instanced props near the player)
            if (y > floor) floor = y;
        }
        float terrain;
        if (GroundSnap.TryTerrainHeight(surface, out terrain) && terrain < surface.y + 0.05f && terrain > floor) floor = terrain;
        return !float.IsNegativeInfinity(floor);
    }

    /// <summary>A seat without a backrest: towards the fire nearby, else the table next to it, else its free side.</summary>
    Vector3 ChooseFacing(Vector3 surface, Vector3 axis, SeatShapeKind kind, Transform self)
    {
        var options = new List<Vector3>(8);
        if (kind == SeatShapeKind.Linear && axis.sqrMagnitude > 1e-6f)
        {
            Vector3 side = Vector3.Cross(Vector3.up, axis.normalized);
            options.Add(side);
            options.Add(-side);
        }
        else
        {
            for (int k = 0; k < 8; k++) options.Add(Quaternion.Euler(0f, k * 45f, 0f) * Vector3.forward);
        }

        // 1. The fire.
        float nearest = FireRadius;
        Vector3 toFire = Vector3.zero;
        foreach (Vector3 f in fires)
        {
            Vector3 d = f - surface;
            if (Mathf.Abs(d.y) > 2f) continue;
            d.y = 0f;
            if (d.magnitude < nearest && d.magnitude > 0.3f) { nearest = d.magnitude; toFire = d.normalized; }
        }
        if (toFire != Vector3.zero)
        {
            // A stool turns right to the fire; a log offers only its two sides.
            if (options.Count > 2) return toFire;
            return Vector3.Dot(options[0], toFire) >= 0f ? options[0] : options[1];
        }

        // 2. A table (anything solid at elbow height within reach).
        float best = TableReach;
        Vector3 table = Vector3.zero;
        foreach (Vector3 d in options)
        {
            int n = Physics.RaycastNonAlloc(surface + Vector3.up * 0.28f, d, hits, TableReach, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                if (IsSelfOrGround(hits[i].collider, self) || hits[i].distance >= best) continue;
                // A wall is not a table: something must end below the head.
                if (hits[i].collider.bounds.max.y > surface.y + 1.1f) continue;
                best = hits[i].distance;
                table = d;
            }
        }
        if (table != Vector3.zero) return table;

        // 3. The side with the most room in front.
        float room = -1f;
        Vector3 open = options[0];
        foreach (Vector3 d in options)
        {
            float free = 3f;
            int n = Physics.RaycastNonAlloc(surface + Vector3.up * 0.5f, d, hits, 3f, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
                if (!IsSelfOrGround(hits[i].collider, self) && hits[i].distance < free) free = hits[i].distance;
            if (free > room + 0.05f) { room = free; open = d; }
        }
        return open;
    }
}
