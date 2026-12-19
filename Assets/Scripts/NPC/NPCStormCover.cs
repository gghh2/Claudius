using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Places where a villager caught out in a storm waits for it to pass (user decision of 2026-12-16: they no
/// longer walk home, they take cover where they are), one villager per place:
///   - <see cref="Kind.Roof"/>: under the roof of a building marked <see cref="StormShelter"/> (Roof: tin shelters, forge
///     shelter, barn, granary, healer's and herbalist's corners, watchtower; Tools/Claudius/World/Abris d'orage - Marquer),
///     sampled once: a free standing spot, dry, with a roof overhead and not walled in on all four sides; the marker's
///     <see cref="StormShelter.Places"/> spots nearest the middle are kept;
///   - <see cref="Kind.Doorway"/>: on the threshold of a house marked StormShelter (Doorway), side by side; no Doorway
///     marker in the scene (menu not run yet): every <see cref="NPCHome.Door"/>, one place each, as before;
///   - <see cref="Kind.Tree"/>: the computed fallback (abris_marqueur: no marker): under a big tree, a terrain tree or a
///     tree object (giant mushroom, palm, tree fern), beside the trunk.
/// abris_marqueur (user decision of 2026-12-16): the markers replace the list of prefab names (which also caught the
/// hamlet object « Hamlet_Grange » and the drinking point « Shore_Hamlet_Grange »).
/// <see cref="TryClaim"/> is the request (validates then reserves), <see cref="Release"/> gives the place back.
/// World side (host in multiplayer); not saved (a storm cover is re-sought after a load).
/// </summary>
public static class NPCStormCover
{
    public enum Kind { Roof, Doorway, Tree }

    public struct Spot
    {
        public long Key;
        public Vector3 Position;
        public Vector3 Facing;   // horizontal, the way it looks while waiting (out from under the cover)
        public Kind Kind;
    }

    struct Canopy { public Vector3 Foot; public float Radius; }

    // Tree objects with a wide crown.
    static readonly string[] CanopyPrefixes = { "MushroomTree_Giant", "JunglePalm", "JungleTreeFern" };

    const float RoofSampleStep = 1.5f;
    const float DoorwaySpacing = 0.75f;   // between two places on a threshold, along the wall
    const int MaxSamplesPerProp = 80;
    const float BodyRadius = 0.3f;
    const float RoofProbe = 10f;
    const float EnclosedProbe = 6f;
    const float MinTreeHeight = 4.5f;
    const float MinCrownRadius = 1.5f;
    const float TreeCell = 16f;
    const float MaxHeightGap = 3f;      // a spot this much above / below the walker is not for it (platforms)
    const float RoofFactor = 1f;        // cost per metre by kind: a roof first, then a threshold, then a tree
    const float DoorwayFactor = 1.15f;
    const float TreeFactor = 1.3f;
    const float TreeIndexMaxAge = 600f; // real seconds: felled trees drop out of the index after a while
    const int MaxChecks = 12;

    static readonly List<Spot> roofSpots = new List<Spot>();
    static readonly List<Spot> doorSpots = new List<Spot>();
    static readonly List<Spot> sampled = new List<Spot>();
    static bool doorMarkers;
    static readonly List<Canopy> canopyObjects = new List<Canopy>();
    static readonly Dictionary<long, List<Canopy>> treeGrid = new Dictionary<long, List<Canopy>>();
    static readonly Dictionary<long, GameObject> holders = new Dictionary<long, GameObject>();
    static readonly Dictionary<GameObject, long> held = new Dictionary<GameObject, long>();
    static readonly List<KeyValuePair<float, Spot>> candidates = new List<KeyValuePair<float, Spot>>();
    static readonly Collider[] overlap = new Collider[8];
    static bool propsIndexed;
    static float treesIndexedAt = -1f;
    static bool hooked;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Clear();
        holders.Clear();
        held.Clear();
        hooked = false;
    }

    static void Clear()
    {
        roofSpots.Clear();
        doorSpots.Clear();
        doorMarkers = false;
        canopyObjects.Clear();
        treeGrid.Clear();
        propsIndexed = false;
        treesIndexedAt = -1f;
    }

    static void Hook()
    {
        if (hooked) return;
        hooked = true;
        SceneManager.sceneLoaded += (s, m) => { Clear(); holders.Clear(); held.Clear(); };
    }

    static bool Log => GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC);

    // ───────────────────────── Requests ─────────────────────────

    /// <summary>
    /// Request: the best free cover within <paramref name="radius"/> of <paramref name="from"/> for <paramref name="who"/>
    /// (its previous one given back), reserved for it. <paramref name="refused"/>: keys it could not reach this storm.
    /// </summary>
    public static bool TryClaim(GameObject who, Vector3 from, float radius, ICollection<long> refused, out Spot spot)
    {
        spot = default;
        if (who == null) return false;
        Hook();
        Release(who);
        EnsureIndex();
        candidates.Clear();
        float r2 = radius * radius;

        foreach (Spot s in roofSpots) Consider(s, from, r2, refused, RoofFactor);
        foreach (Spot s in doorSpots) Consider(s, from, r2, refused, DoorwayFactor);
        if (!doorMarkers)
            foreach (NPCHome h in NPCHome.All)
            {
                // No Doorway marker in the scene (Abris d'orage - Marquer not run): every house door, one place.
                if (h == null) continue;
                Vector3 f = h.DoorFacing * Vector3.forward;
                f.y = 0f;
                Vector3 p = h.Door;
                Consider(new Spot { Key = KeyOf(p), Position = p, Facing = f.sqrMagnitude > 0.01f ? f.normalized : Vector3.forward, Kind = Kind.Doorway },
                         from, r2, refused, DoorwayFactor);
            }
        foreach (Canopy c in canopyObjects) ConsiderTree(c, from, r2, refused);
        int cx = Mathf.FloorToInt(from.x / TreeCell), cz = Mathf.FloorToInt(from.z / TreeCell), n = Mathf.CeilToInt(radius / TreeCell);
        for (int dx = -n; dx <= n; dx++)
            for (int dz = -n; dz <= n; dz++)
                if (treeGrid.TryGetValue(CellKey(cx + dx, cz + dz), out List<Canopy> list))
                    foreach (Canopy c in list) ConsiderTree(c, from, r2, refused);

        candidates.Sort((a, b) => a.Key.CompareTo(b.Key));
        int checks = 0;
        foreach (var kv in candidates)
        {
            Spot s = kv.Value;
            if (s.Kind != Kind.Roof && ++checks > MaxChecks) break;
            if (s.Kind != Kind.Roof && !StandFree(s.Position, who)) continue; // roofs were checked when sampled
            holders[s.Key] = who;
            held[who] = s.Key;
            spot = s;
            return true;
        }
        return false;
    }

    /// <summary>Gives <paramref name="who"/>'s cover back.</summary>
    public static void Release(GameObject who)
    {
        if (who == null || !held.TryGetValue(who, out long key)) return;
        held.Remove(who);
        if (holders.TryGetValue(key, out GameObject g) && g == who) holders.Remove(key);
    }

    static void Consider(Spot s, Vector3 from, float r2, ICollection<long> refused, float factor)
    {
        Vector3 d = s.Position - from;
        if (Mathf.Abs(d.y) > MaxHeightGap) return;
        d.y = 0f;
        float sq = d.sqrMagnitude;
        if (sq > r2) return;
        if (refused != null && refused.Contains(s.Key)) return;
        if (holders.TryGetValue(s.Key, out GameObject g) && g != null && g.activeInHierarchy) return;
        candidates.Add(new KeyValuePair<float, Spot>(Mathf.Sqrt(sq) * factor, s));
    }

    /// <summary>Three places around the trunk, under the crown.</summary>
    static void ConsiderTree(Canopy c, Vector3 from, float r2, ICollection<long> refused)
    {
        Vector3 d = c.Foot - from;
        d.y = 0f;
        float reach = Mathf.Sqrt(r2) + c.Radius;
        if (d.sqrMagnitude > reach * reach) return;
        float off = Mathf.Clamp(c.Radius * 0.4f, 0.9f, 2f);
        float a0 = Mathf.Repeat(c.Foot.x * 12.9898f + c.Foot.z * 78.233f, 360f);
        for (int k = 0; k < 3; k++)
        {
            float a = (a0 + 120f * k) * Mathf.Deg2Rad;
            Vector3 dir = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
            Vector3 p = c.Foot + dir * off;
            if (!GroundSnap.TryTerrainHeight(p, out float y)) y = c.Foot.y;
            p.y = y;
            Consider(new Spot { Key = KeyOf(p), Position = p, Facing = dir, Kind = Kind.Tree }, from, r2, refused, TreeFactor);
        }
    }

    /// <summary>Dry, and room to stand (the asker's own body aside).</summary>
    static bool StandFree(Vector3 ground, GameObject who)
    {
        if (!NPCMovement.IsDryPoint(ground)) return false;
        int n = Physics.OverlapCapsuleNonAlloc(ground + Vector3.up * (0.45f + BodyRadius), ground + Vector3.up * (1.8f - BodyRadius),
                                               BodyRadius, overlap, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Collider c = overlap[i];
            if (c == null || (who != null && c.transform.IsChildOf(who.transform))) continue;
            if (c is TerrainCollider) continue;
            return false;
        }
        return true;
    }

    static long KeyOf(Vector3 p) => ((long)Mathf.RoundToInt(p.x * 2f) << 32) ^ (uint)Mathf.RoundToInt(p.z * 2f);
    static long CellKey(int x, int z) => ((long)x << 32) ^ (uint)z;

    // ───────────────────────── Index ─────────────────────────

    static void EnsureIndex()
    {
        if (!propsIndexed) IndexProps();
        if (treesIndexedAt < 0f || Time.unscaledTime - treesIndexedAt > TreeIndexMaxAge) IndexTerrainTrees();
    }

    static bool Matches(string name, string[] prefixes)
    {
        foreach (string p in prefixes) if (name.StartsWith(p, System.StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>Topmost object of a match (a building inside a building is the same building).</summary>
    static bool AncestorMatches(Transform t, string[] prefixes)
    {
        for (Transform p = t.parent; p != null; p = p.parent) if (Matches(p.name, prefixes)) return true;
        return false;
    }

    static void IndexProps()
    {
        propsIndexed = true;
        roofSpots.Clear();
        doorSpots.Clear();
        canopyObjects.Clear();
        int roofs = 0, roofMarkers = 0, doors = 0;
        doorMarkers = false;
        foreach (StormShelter m in StormShelter.All)
        {
            if (m == null || !m.isActiveAndEnabled) continue;
            if (m.ShelterKind == StormShelter.Kind.Roof)
            {
                roofMarkers++;
                if (SampleRoof(m.transform, m.Places)) roofs++;
            }
            else
            {
                doorMarkers = true;
                doors++;
                AddThreshold(m);
            }
        }
        foreach (Transform t in Object.FindObjectsByType<Transform>(FindObjectsSortMode.None))
        {
            if (t == null || !t.gameObject.activeInHierarchy) continue;
            if (Matches(t.name, CanopyPrefixes) && !AncestorMatches(t, CanopyPrefixes)
                && TryBounds(t, out Bounds b) && b.size.y >= MinTreeHeight)
            {
                float r = Mathf.Max(b.extents.x, b.extents.z);
                if (r >= MinCrownRadius) canopyObjects.Add(new Canopy { Foot = t.position, Radius = r });
            }
        }
        if (Log)
        {
            Debug.Log($"[NPC] Abris d'orage : {roofSpots.Count} places sous {roofs}/{roofMarkers} toits marqués, "
                      + (doorMarkers ? $"{doorSpots.Count} places sur {doors} seuils marqués" : "seuils : toutes les portes (aucun marqueur de seuil)")
                      + $", {canopyObjects.Count} arbres-objets.");
            if (roofMarkers == 0 && !doorMarkers)
                Debug.LogWarning("[NPC] Abris d'orage : aucun marqueur StormShelter dans la scène (Tools/Claudius/World/Abris d'orage - Marquer).");
        }
    }

    /// <summary>The threshold of a Doorway marker: its places side by side along the wall, the middle one first.</summary>
    static void AddThreshold(StormShelter m)
    {
        m.Threshold(out Vector3 door, out Vector3 outward);
        Vector3 along = Vector3.Cross(Vector3.up, outward);
        for (int i = 0; i < m.Places; i++)
        {
            float off = (i + 1) / 2 * DoorwaySpacing * (i % 2 == 0 ? 1f : -1f);   // 0, -0.75, +0.75, -1.5...
            Vector3 p = door + along * off;
            if (i > 0)
            {
                if (!GroundSnap.TryTerrainHeight(p, out float y)) y = door.y;
                p.y = Mathf.Abs(y - door.y) < 0.5f ? y : door.y;
            }
            doorSpots.Add(new Spot { Key = KeyOf(p), Position = p, Facing = outward, Kind = Kind.Doorway });
        }
    }

    static bool TryBounds(Transform t, out Bounds bounds)
    {
        bounds = default;
        bool any = false;
        foreach (Renderer r in t.GetComponentsInChildren<Renderer>())
        {
            if (!r.enabled || r is ParticleSystemRenderer) continue;
            if (!any) { bounds = r.bounds; any = true; } else bounds.Encapsulate(r.bounds);
        }
        return any;
    }

    /// <summary>
    /// Standing spots under the roof of <paramref name="prop"/>, the <paramref name="places"/> nearest its middle (the
    /// driest). True if it gave at least one.
    /// </summary>
    static bool SampleRoof(Transform prop, int places)
    {
        if (!TryBounds(prop, out Bounds b) || b.size.x > 40f || b.size.z > 40f) return false;
        int samples = 0;
        sampled.Clear();
        for (float x = b.min.x + 0.5f; x <= b.max.x - 0.5f && samples < MaxSamplesPerProp; x += RoofSampleStep)
            for (float z = b.min.z + 0.5f; z <= b.max.z - 0.5f && samples < MaxSamplesPerProp; z += RoofSampleStep)
            {
                samples++;
                Vector3 p = new Vector3(x, b.min.y, z);
                if (!GroundSnap.TryTerrainHeight(p, out float y)) continue;
                // A low floor (barn boards) is the ground there.
                if (Physics.Raycast(new Vector3(x, y + 1f, z), Vector3.down, out RaycastHit floor, 1.5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                    && floor.point.y - y <= 0.5f)
                    y = Mathf.Max(y, floor.point.y);
                p.y = y;
                if (!NPCMovement.IsDryPoint(p)) continue;
                if (Physics.CheckCapsule(p + Vector3.up * (0.45f + BodyRadius), p + Vector3.up * (1.8f - BodyRadius), BodyRadius,
                                         Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
                if (!Physics.Raycast(p + Vector3.up * 1.9f, Vector3.up, RoofProbe, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
                if (Enclosed(p)) continue;
                Vector3 out_ = p - b.center;
                out_.y = 0f;
                sampled.Add(new Spot
                {
                    Key = KeyOf(p), Position = p, Kind = Kind.Roof,
                    Facing = out_.sqrMagnitude > 0.01f ? out_.normalized : prop.forward,
                });
            }
        Vector3 mid = b.center;
        sampled.Sort((x, y) => FlatSq(x.Position - mid).CompareTo(FlatSq(y.Position - mid)));
        for (int i = 0; i < sampled.Count && i < places; i++) roofSpots.Add(sampled[i]);
        return sampled.Count > 0;
    }

    static float FlatSq(Vector3 v) => v.x * v.x + v.z * v.z;

    /// <summary>Walls on the four sides: inside a closed room (no way in to plan for): not a cover spot.</summary>
    static bool Enclosed(Vector3 ground)
    {
        Vector3 o = ground + Vector3.up * 1.2f;
        return Physics.Raycast(o, Vector3.forward, EnclosedProbe, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
            && Physics.Raycast(o, Vector3.back, EnclosedProbe, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
            && Physics.Raycast(o, Vector3.left, EnclosedProbe, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
            && Physics.Raycast(o, Vector3.right, EnclosedProbe, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
    }

    /// <summary>The big terrain trees (crown and height from the prototype's meshes), in cells.</summary>
    static void IndexTerrainTrees()
    {
        treesIndexedAt = Time.unscaledTime;
        treeGrid.Clear();
        int count = 0;
        foreach (Terrain terrain in Terrain.activeTerrains)
        {
            TerrainData data = terrain != null ? terrain.terrainData : null;
            if (data == null) continue;
            TreePrototype[] protos = data.treePrototypes;
            var crown = new float[protos.Length];
            var height = new float[protos.Length];
            for (int p = 0; p < protos.Length; p++) PrototypeSize(protos[p].prefab, out crown[p], out height[p]);
            Vector3 origin = terrain.GetPosition(), size = data.size;
            foreach (TreeInstance inst in data.treeInstances)
            {
                int p = inst.prototypeIndex;
                if (p < 0 || p >= protos.Length) continue;
                float r = crown[p] * inst.widthScale;
                if (height[p] * inst.heightScale < MinTreeHeight || r < MinCrownRadius) continue;
                Vector3 foot = origin + Vector3.Scale(inst.position, size);
                long key = CellKey(Mathf.FloorToInt(foot.x / TreeCell), Mathf.FloorToInt(foot.z / TreeCell));
                if (!treeGrid.TryGetValue(key, out List<Canopy> list)) treeGrid[key] = list = new List<Canopy>();
                list.Add(new Canopy { Foot = foot, Radius = r });
                count++;
            }
        }
        if (Log) Debug.Log($"[NPC] Abris d'orage : {count} grands arbres du terrain.");
    }

    /// <summary>Crown radius and height of a tree prefab at scale 1 (its meshes' bounds; 0 if none).</summary>
    static void PrototypeSize(GameObject prefab, out float crown, out float height)
    {
        crown = height = 0f;
        if (prefab == null) return;
        Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix;
        bool found = false;
        Bounds b = default;
        foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            Bounds m = mf.sharedMesh.bounds;
            Matrix4x4 tr = toRoot * mf.transform.localToWorldMatrix;
            for (int k = 0; k < 8; k++)
            {
                Vector3 corner = m.center + Vector3.Scale(m.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
                Vector3 pt = tr.MultiplyPoint3x4(corner);
                if (!found) { b = new Bounds(pt, Vector3.zero); found = true; } else b.Encapsulate(pt);
            }
        }
        if (!found) return;
        height = b.max.y;
        crown = Mathf.Max(b.extents.x, b.extents.z);
    }
}
