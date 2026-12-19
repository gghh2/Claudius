using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Draws a <see cref="PathPropSet"/> (path dressing stored as data) with GPU instancing, per chunk, with
/// distance and frustum culling, for every camera (scene view included). The props that keep a collider
/// (solid edge rocks, tree-fern trunks...) get a pooled collider-only copy of their prefab within
/// colliderRadius of a player, in Play mode only (every player on a network host, this machine's own elsewhere:
/// <see cref="PlayerAnchors"/>, ADR 0003 step 0.6).
/// Props whose prefab moves in the wind (a <see cref="WindCloth"/> on its root: the hide racks) are swapped, within
/// liveRadius of the player, for a pooled render-only live copy of their prefab (cloth moving, no collider, no other
/// behaviour), their instanced draw hidden meanwhile (Play mode only).
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
public class PathPropRenderer : MonoBehaviour
{
    const int Batch = 1023;

    public PathPropSet set;
    [Tooltip("Farthest draw distance (m); small props are culled sooner (prop size x 35, at least minDrawDistance).")]
    [Min(10f)] public float drawDistance = 120f;
    [Min(5f)] public float minDrawDistance = 40f;
    [Tooltip("Solid props get their collider within this distance of the player (Play mode).")]
    [Min(5f)] public float colliderRadius = 35f;
    [Tooltip("Props with cloth in the wind (WindCloth on the prefab) are drawn as a live copy within this distance of the player (Play mode).")]
    [Min(5f)] public float liveRadius = 40f;

    struct Part
    {
        public Mesh mesh;
        public int submesh;
        public Material material;
        public Matrix4x4 local;          // prefab root -> renderer
        public ShadowCastingMode shadows;
        public int layer;
        public int prefab;
        public string[] path;            // names from the renderer up to (not including) the prefab root
        public Bounds bounds;            // of the mesh, in prefab space
    }

    class Group                          // one prefab part in one chunk
    {
        public int part;
        public float maxDistance;
        public Matrix4x4[] matrices;
    }

    class ChunkData
    {
        public Bounds bounds;
        public List<Group> groups = new List<Group>();
        public Dictionary<int, Group> byPart = new Dictionary<int, Group>();
    }

    readonly List<Part> parts = new List<Part>();
    readonly List<ChunkData> chunks = new List<ChunkData>();
    readonly Dictionary<Material, Material> instancedMaterials = new Dictionary<Material, Material>();
    readonly Plane[] planes = new Plane[6];
    PathPropSet built;
    byte[] builtData;   // the set's data array when built: a new array (placer, hand edit, undo) means rebuild

    // Per-instance part scales (SetPartScale), re-applied after every Build.
    readonly Dictionary<long, Vector3> partScales = new Dictionary<long, Vector3>();
    readonly List<string> partScaleNames = new List<string>();

    // Whole instances hidden at run time (SetInstanceHidden: a stick picked up), re-applied after every Build.
    readonly HashSet<int> hiddenInstances = new HashSet<int>();

    // Colliders (Play mode)
    readonly Dictionary<int, GameObject> activeColliders = new Dictionary<int, GameObject>();
    readonly Dictionary<int, Stack<GameObject>> colliderPool = new Dictionary<int, Stack<GameObject>>();
    readonly Dictionary<int, GameObject> colliderTemplates = new Dictionary<int, GameObject>();
    Transform player;
    readonly List<Vector3> colliderAnchors = new List<Vector3>();
    float nextColliderUpdate;
    Transform colliderRoot;

    // Live copies (Play mode): props with cloth in the wind near the player
    readonly List<bool> liveCapable = new List<bool>();
    readonly Dictionary<int, GameObject> activeLive = new Dictionary<int, GameObject>();
    readonly Dictionary<int, Stack<GameObject>> livePool = new Dictionary<int, Stack<GameObject>>();
    readonly Dictionary<int, GameObject> liveTemplates = new Dictionary<int, GameObject>();
    Transform liveRoot;

    void OnEnable()
    {
        RenderPipelineManager.beginCameraRendering += Draw;
        Build();
    }

    void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= Draw;
        foreach (Material m in instancedMaterials.Values) if (m != null) DestroyImmediate(m);
        instancedMaterials.Clear();
        if (colliderRoot != null) DestroyImmediate(colliderRoot.gameObject);
        activeColliders.Clear();
        colliderPool.Clear();
        colliderTemplates.Clear();
        if (liveRoot != null) DestroyImmediate(liveRoot.gameObject);
        activeLive.Clear();
        livePool.Clear();
        liveTemplates.Clear();
        built = null;
    }

    /// <summary>Re-reads the set (the editor calls it after Dress Paths rewrote the asset).</summary>
    public void Build()
    {
        parts.Clear();
        chunks.Clear();
        liveCapable.Clear();
        built = set;
        builtData = set != null ? set.data : null;
        if (set == null || set.data == null || set.data.Length == 0) return;

        // Renderable parts of every prefab (LOD 0 only).
        var prefabParts = new List<List<int>>();
        var prefabReach = new List<float>();
        PathPropNightGlow nightGlow = GetComponent<PathPropNightGlow>();   // optional: night-only glow (runtime copies)
        foreach (GameObject prefab in set.prefabs)
        {
            var list = new List<int>();
            float size = 1f;
            WindCloth wind = prefab != null ? prefab.GetComponent<WindCloth>() : null;
            liveCapable.Add(wind != null && wind.regions != null && wind.regions.Length > 0);
            if (prefab != null)
                foreach (MeshRenderer r in Lod0Renderers(prefab))
                {
                    MeshFilter mf = r.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null) continue;
                    Matrix4x4 local = prefab.transform.worldToLocalMatrix * r.transform.localToWorldMatrix;
                    size = Mathf.Max(size, mf.sharedMesh.bounds.size.magnitude);
                    Material[] mats = r.sharedMaterials;
                    string[] path = PathOf(r.transform, prefab.transform);
                    Bounds bounds = TransformBounds(local, mf.sharedMesh.bounds);
                    for (int sm = 0; sm < mf.sharedMesh.subMeshCount && sm < mats.Length; sm++)
                    {
                        if (mats[sm] == null) continue;
                        list.Add(parts.Count);
                        parts.Add(new Part
                        {
                            mesh = mf.sharedMesh, submesh = sm, material = Instanced(nightGlow != null ? nightGlow.Runtime(mats[sm]) : mats[sm]), local = local,
                            shadows = r.shadowCastingMode, layer = r.gameObject.layer,
                            prefab = prefabParts.Count, path = path, bounds = bounds
                        });
                    }
                }
            prefabParts.Add(list);
            prefabReach.Add(Mathf.Clamp(size * 35f, minDrawDistance, drawDistance));
        }

        foreach (PathPropSet.Chunk c in set.chunks)
        {
            var data = new ChunkData { bounds = c.bounds };
            var byPart = new Dictionary<int, List<Matrix4x4>>();
            for (int i = c.start; i < c.start + c.count; i++)
            {
                PathPropSet.Instance inst = set.Get(i);
                if (inst.prefab >= prefabParts.Count) continue;
                Matrix4x4 m = inst.Matrix;
                foreach (int p in prefabParts[inst.prefab])
                {
                    List<Matrix4x4> l;
                    if (!byPart.TryGetValue(p, out l)) byPart[p] = l = new List<Matrix4x4>();
                    l.Add(m * parts[p].local);
                }
            }
            foreach (var kv in byPart)
            {
                int prefab = PrefabOfPart(prefabParts, kv.Key);
                var g = new Group { part = kv.Key, maxDistance = prefabReach[prefab], matrices = kv.Value.ToArray() };
                data.groups.Add(g);
                data.byPart[kv.Key] = g;
            }
            chunks.Add(data);
        }
        foreach (var kv in partScales) ApplyPartScale((int)(kv.Key >> 16), partScaleNames[(int)(kv.Key & 0xFFFF)], kv.Value);
        foreach (int i in hiddenInstances) ApplyInstanceHidden(i, true);
        foreach (int i in activeLive.Keys) ApplyInstanceHidden(i, true);   // their live copy draws them
    }

    // ------------------------------------------------------------------ per-instance hide

    /// <summary>
    /// Hides (or shows again) the whole instance <paramref name="instance"/>: drawn with a zero scale,
    /// no collider. Kept across rebuilds; not saved here (the owner re-applies its state, e.g.
    /// <c>GatherNodes</c> for the sticks picked up). False if there is no such instance.
    /// </summary>
    public bool SetInstanceHidden(int instance, bool hidden)
    {
        if (set == null || instance < 0 || instance >= set.InstanceCount) return false;
        if (built != set) Build();
        if (hidden ? !hiddenInstances.Add(instance) : !hiddenInstances.Remove(instance)) return true;   // no change
        if (hidden && activeColliders.TryGetValue(instance, out GameObject collider)) collider.SetActive(false);   // released at the next update
        return ApplyInstanceHidden(instance, hidden);
    }

    public bool IsInstanceHidden(int instance) => hiddenInstances.Contains(instance);

    public int HiddenCount => hiddenInstances.Count;

    /// <summary>Shows every hidden instance again (the editor, before the set is rewritten: indices change).</summary>
    public void ClearHiddenInstances()
    {
        if (hiddenInstances.Count == 0) return;
        hiddenInstances.Clear();
        Build();
    }

    bool ApplyInstanceHidden(int instance, bool hidden)
    {
        if (!hidden && activeLive.ContainsKey(instance)) return true;   // drawn by its live copy
        if (!SlotOf(instance, out int chunk, out int slot)) return false;
        PathPropSet.Instance inst = set.Get(instance);
        Matrix4x4 root = hidden ? Matrix4x4.TRS(inst.position, Quaternion.identity, Vector3.zero) : inst.Matrix;
        for (int p = 0; p < parts.Count; p++)
        {
            if (parts[p].prefab != inst.prefab) continue;
            if (!chunks[chunk].byPart.TryGetValue(p, out Group g) || slot >= g.matrices.Length) continue;
            g.matrices[slot] = root * parts[p].local;
        }
        if (!hidden)   // shown again: its own part scales come back
            foreach (var kv in partScales)
                if ((int)(kv.Key >> 16) == instance) ApplyPartScale(instance, partScaleNames[(int)(kv.Key & 0xFFFF)], kv.Value);
        return true;
    }

    /// <summary>Chunk of the instance and its slot in that chunk's groups (its rank among the same prefab).</summary>
    bool SlotOf(int instance, out int chunk, out int slot)
    {
        chunk = -1;
        slot = 0;
        if (set == null || instance < 0 || instance >= set.InstanceCount) return false;
        int prefab = set.Get(instance).prefab;
        for (int c = 0; c < set.chunks.Count; c++)
        {
            PathPropSet.Chunk ch = set.chunks[c];
            if (instance < ch.start || instance >= ch.start + ch.count) continue;
            chunk = c;
            for (int i = ch.start; i < instance; i++) if (set.Get(i).prefab == prefab) slot++;
            break;
        }
        return chunk >= 0 && chunk < chunks.Count;
    }

    // ------------------------------------------------------------------ per-instance part scale

    /// <summary>
    /// Scales the part <paramref name="partName"/> (a node of the prefab: every mesh under it) of
    /// instance <paramref name="instance"/>, about the bottom centre of that part (Vector3.zero hides
    /// it, Vector3.one restores it). Kept across rebuilds. Used by gameplay state shown on the dressing
    /// (hamlet woodpiles and baskets, <c>HamletStoresDisplay</c>). False if the instance has no such part.
    /// </summary>
    public bool SetPartScale(int instance, string partName, Vector3 scale)
    {
        if (set == null || instance < 0 || instance >= set.InstanceCount || string.IsNullOrEmpty(partName)) return false;
        if (built != set) Build();
        int name = partScaleNames.IndexOf(partName);
        if (name < 0) { name = partScaleNames.Count; partScaleNames.Add(partName); }
        long key = ((long)instance << 16) | (uint)name;
        if (scale == Vector3.one) partScales.Remove(key); else partScales[key] = scale;
        if (activeColliders.TryGetValue(instance, out GameObject collider)) ApplyHiddenColliders(instance, collider);
        return ApplyPartScale(instance, partName, scale);
    }

    /// <summary>Colliders under a part hidden by SetPartScale (scale zero, same node name) are switched off.</summary>
    void ApplyHiddenColliders(int instance, GameObject go)
    {
        foreach (Collider c in go.GetComponentsInChildren<Collider>(true))
        {
            bool hidden = false;
            for (Transform t = c.transform; t != null && t != go.transform && !hidden; t = t.parent)
            {
                int name = partScaleNames.IndexOf(t.name);
                hidden = name >= 0 && partScales.TryGetValue(((long)instance << 16) | (uint)name, out Vector3 s) && s == Vector3.zero;
            }
            c.enabled = !hidden;
        }
    }

    /// <summary>Index of a prefab of the set by name (-1 if absent).</summary>
    public int PrefabIndex(string prefabName)
    {
        if (set == null) return -1;
        for (int i = 0; i < set.prefabs.Count; i++) if (set.prefabs[i] != null && set.prefabs[i].name == prefabName) return i;
        return -1;
    }

    bool ApplyPartScale(int instance, string partName, Vector3 scale)
    {
        if (hiddenInstances.Contains(instance)) return true;   // re-applied when it is shown again
        if (activeLive.ContainsKey(instance)) return true;     // its live copy is released at the next update, then re-applied
        if (!SlotOf(instance, out int chunk, out int slot)) return false;
        PathPropSet.Instance inst = set.Get(instance);

        // Pivot: bottom centre of the whole part, in prefab space.
        bool found = false;
        Bounds pb = default;
        for (int p = 0; p < parts.Count; p++)
        {
            if (parts[p].prefab != inst.prefab || System.Array.IndexOf(parts[p].path, partName) < 0) continue;
            if (found) pb.Encapsulate(parts[p].bounds); else { pb = parts[p].bounds; found = true; }
        }
        if (!found) return false;
        Vector3 pivot = new Vector3(pb.center.x, pb.min.y, pb.center.z);
        Matrix4x4 around = Matrix4x4.Translate(pivot) * Matrix4x4.Scale(scale) * Matrix4x4.Translate(-pivot);
        Matrix4x4 root = inst.Matrix;
        for (int p = 0; p < parts.Count; p++)
        {
            if (parts[p].prefab != inst.prefab || System.Array.IndexOf(parts[p].path, partName) < 0) continue;
            if (!chunks[chunk].byPart.TryGetValue(p, out Group g) || slot >= g.matrices.Length) continue;
            g.matrices[slot] = root * around * parts[p].local;
        }
        return true;
    }

    static string[] PathOf(Transform t, Transform root)
    {
        var names = new List<string>();
        for (; t != null && t != root; t = t.parent) names.Add(t.name);
        return names.ToArray();
    }

    static Bounds TransformBounds(Matrix4x4 m, Bounds b)
    {
        Vector3 c = m.MultiplyPoint3x4(b.center), e = b.extents;
        Vector3 x = m.MultiplyVector(new Vector3(e.x, 0f, 0f)), y = m.MultiplyVector(new Vector3(0f, e.y, 0f)), z = m.MultiplyVector(new Vector3(0f, 0f, e.z));
        Vector3 ext = new Vector3(Mathf.Abs(x.x) + Mathf.Abs(y.x) + Mathf.Abs(z.x),
                                  Mathf.Abs(x.y) + Mathf.Abs(y.y) + Mathf.Abs(z.y),
                                  Mathf.Abs(x.z) + Mathf.Abs(y.z) + Mathf.Abs(z.z));
        return new Bounds(c, ext * 2f);
    }

    static int PrefabOfPart(List<List<int>> prefabParts, int part)
    {
        for (int i = 0; i < prefabParts.Count; i++) if (prefabParts[i].Contains(part)) return i;
        return 0;
    }

    static IEnumerable<MeshRenderer> Lod0Renderers(GameObject prefab)
    {
        LODGroup lod = prefab.GetComponentInChildren<LODGroup>(true);
        if (lod != null && lod.lodCount > 0)
        {
            foreach (Renderer r in lod.GetLODs()[0].renderers)
                if (r is MeshRenderer mr) yield return mr;
            yield break;
        }
        // Some packs (Ata Khani) carry a "_Collider" proxy mesh with the default material: not drawn.
        foreach (MeshRenderer r in prefab.GetComponentsInChildren<MeshRenderer>(true))
            if (!r.name.EndsWith("_Collider")) yield return r;
    }

    Material Instanced(Material m)
    {
        if (m.enableInstancing) return m;
        Material copy;
        if (!instancedMaterials.TryGetValue(m, out copy))
        {
            copy = new Material(m) { enableInstancing = true, hideFlags = HideFlags.DontSave };
            instancedMaterials[m] = copy;
        }
        return copy;
    }

    void Draw(ScriptableRenderContext context, Camera cam)
    {
        if (built != set || (set != null && !ReferenceEquals(builtData, set.data))) Build();
        if (chunks.Count == 0 || cam == null) return;
        if (cam.cameraType != CameraType.Game && cam.cameraType != CameraType.SceneView) return;
        GeometryUtility.CalculateFrustumPlanes(cam, planes);
        Vector3 eye = cam.transform.position;
        foreach (ChunkData c in chunks)
        {
            float d2 = c.bounds.SqrDistance(eye);
            if (d2 > drawDistance * drawDistance || !GeometryUtility.TestPlanesAABB(planes, c.bounds)) continue;
            foreach (Group g in c.groups)
            {
                if (d2 > g.maxDistance * g.maxDistance) continue;
                Part p = parts[g.part];
                var rp = new RenderParams(p.material)
                {
                    camera = cam, layer = p.layer, shadowCastingMode = p.shadows, receiveShadows = true,
                    worldBounds = c.bounds,
                    // Default is Off: no ambient / probe light, props in shade render black.
                    lightProbeUsage = LightProbeUsage.BlendProbes
                };
                for (int start = 0; start < g.matrices.Length; start += Batch)
                    Graphics.RenderMeshInstanced(rp, p.mesh, p.submesh, g.matrices,
                                                 Mathf.Min(Batch, g.matrices.Length - start), start);
            }
        }
    }

    // ------------------------------------------------------------------ colliders near the player

    void Update()
    {
        if (!Application.isPlaying || set == null || Time.time < nextColliderUpdate) return;
        nextColliderUpdate = Time.time + 0.5f;
        if (player == null)
        {
            player = PlayerRegistry.LocalTransform;
            if (player == null) return;
        }
        if (colliderRoot == null)
        {
            colliderRoot = new GameObject("PathPropColliders").transform;
            colliderRoot.SetParent(transform, false);
        }

        Vector3 at = player.position;
        PlayerAnchors.Fill(colliderAnchors);
        if (colliderAnchors.Count == 0) colliderAnchors.Add(at);
        float r2 = colliderRadius * colliderRadius;
        var wanted = new HashSet<int>();
        foreach (PathPropSet.Chunk c in set.chunks)
        {
            if (!ChunkNearAnchor(c.bounds, r2)) continue;
            for (int i = c.start; i < c.start + c.count; i++)
            {
                PathPropSet.Instance inst = set.Get(i);
                if (!inst.Solid || !NearAnchor(inst.position, r2) || hiddenInstances.Contains(i)) continue;
                if (!wanted.Add(i)) continue;
                if (activeColliders.ContainsKey(i)) continue;
                GameObject go = TakeCollider(inst.prefab);
                if (go == null) continue;
                go.transform.SetPositionAndRotation(inst.position, inst.rotation);
                go.transform.localScale = inst.scale;
                ApplyHiddenColliders(i, go);   // pooled copies may carry another instance's hidden parts
                go.SetActive(true);
                activeColliders[i] = go;
            }
        }
        var release = new List<int>();
        foreach (var kv in activeColliders) if (!wanted.Contains(kv.Key)) release.Add(kv.Key);
        foreach (int i in release)
        {
            GameObject go = activeColliders[i];
            activeColliders.Remove(i);
            go.SetActive(false);
            colliderPool[set.Get(i).prefab].Push(go);
        }
        UpdateLive(at);
    }

    bool ChunkNearAnchor(Bounds bounds, float r2)
    {
        for (int a = 0; a < colliderAnchors.Count; a++)
            if (bounds.SqrDistance(colliderAnchors[a]) <= r2) return true;
        return false;
    }

    bool NearAnchor(Vector3 position, float r2)
    {
        for (int a = 0; a < colliderAnchors.Count; a++)
            if ((position - colliderAnchors[a]).sqrMagnitude <= r2) return true;
        return false;
    }

    // ------------------------------------------------------------------ live copies near the player (cloth in the wind)

    void UpdateLive(Vector3 at)
    {
        if (!liveCapable.Contains(true) && activeLive.Count == 0) return;
        if (liveRoot == null)
        {
            liveRoot = new GameObject("PathPropLive").transform;
            liveRoot.SetParent(transform, false);
        }
        float r2 = liveRadius * liveRadius;
        var wanted = new HashSet<int>();
        foreach (PathPropSet.Chunk c in set.chunks)
        {
            if (c.bounds.SqrDistance(at) > r2) continue;
            for (int i = c.start; i < c.start + c.count; i++)
            {
                PathPropSet.Instance inst = set.Get(i);
                if (inst.prefab >= liveCapable.Count || !liveCapable[inst.prefab] || (inst.position - at).sqrMagnitude > r2
                    || hiddenInstances.Contains(i) || HasPartScale(i)) continue;
                wanted.Add(i);
                if (activeLive.ContainsKey(i)) continue;
                GameObject go = TakeLive(inst.prefab);
                if (go == null) continue;
                go.transform.SetPositionAndRotation(inst.position, inst.rotation);
                go.transform.localScale = inst.scale;
                go.SetActive(true);
                ApplyInstanceHidden(i, true);   // before it is registered: the instanced copy goes
                activeLive[i] = go;
            }
        }
        var release = new List<int>();
        foreach (var kv in activeLive) if (!wanted.Contains(kv.Key)) release.Add(kv.Key);
        foreach (int i in release)
        {
            GameObject go = activeLive[i];
            activeLive.Remove(i);
            if (go != null)
            {
                go.SetActive(false);
                livePool[set.Get(i).prefab].Push(go);
            }
            if (!hiddenInstances.Contains(i)) ApplyInstanceHidden(i, false);   // instanced again (with its part scales)
        }
    }

    bool HasPartScale(int instance)
    {
        foreach (long key in partScales.Keys) if ((int)(key >> 16) == instance) return true;
        return false;
    }

    GameObject TakeLive(int prefab)
    {
        Stack<GameObject> pool;
        if (!livePool.TryGetValue(prefab, out pool)) livePool[prefab] = pool = new Stack<GameObject>();
        if (pool.Count > 0) return pool.Pop();
        GameObject template;
        if (!liveTemplates.TryGetValue(prefab, out template))
        {
            GameObject source = prefab < set.prefabs.Count ? set.prefabs[prefab] : null;
            if (source == null) return null;
            // Made under an inactive holder: no Awake / OnEnable of the prefab's behaviours.
            var holder = new GameObject("Templates").transform;
            holder.SetParent(liveRoot, false);
            holder.gameObject.SetActive(false);
            template = Instantiate(source, holder);
            template.name = source.name + " (live)";
            // Render-only copy: its cloth moves; the collider copy (if solid) stays the colliders' business.
            foreach (Collider col in template.GetComponentsInChildren<Collider>(true)) DestroyImmediate(col);
            foreach (MonoBehaviour b in template.GetComponentsInChildren<MonoBehaviour>(true))
                if (!(b is WindCloth)) DestroyImmediate(b);
            liveTemplates[prefab] = template;
        }
        GameObject copy = Instantiate(template, liveRoot);
        copy.name = template.name;
        copy.SetActive(false);
        return copy;
    }

    GameObject TakeCollider(int prefab)
    {
        Stack<GameObject> pool;
        if (!colliderPool.TryGetValue(prefab, out pool)) colliderPool[prefab] = pool = new Stack<GameObject>();
        if (pool.Count > 0) return pool.Pop();
        GameObject template;
        if (!colliderTemplates.TryGetValue(prefab, out template))
        {
            GameObject source = prefab < set.prefabs.Count ? set.prefabs[prefab] : null;
            if (source == null) return null;
            template = Instantiate(source, colliderRoot);
            template.SetActive(false);
            template.name = source.name + " (collider)";
            // Collider-only copy: no rendering, no behaviour.
            foreach (LODGroup l in template.GetComponentsInChildren<LODGroup>(true)) DestroyImmediate(l);
            foreach (Renderer r in template.GetComponentsInChildren<Renderer>(true)) DestroyImmediate(r);
            foreach (MonoBehaviour b in template.GetComponentsInChildren<MonoBehaviour>(true)) DestroyImmediate(b);
            // No collider in the prefab (a third-party log or bench a vignette marks solid): the box fitted at dress time.
            if (template.GetComponentInChildren<Collider>(true) == null && set.TryGetColliderBox(prefab, out PathPropSet.ColliderBox box))
            {
                var bc = template.AddComponent<BoxCollider>();
                bc.center = box.center;
                bc.size = box.size;
            }
            colliderTemplates[prefab] = template;
        }
        return Instantiate(template, colliderRoot);
    }
}
