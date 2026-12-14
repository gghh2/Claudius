using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// Distant forest. Unity terrain trees cost one draw call each and ignore treeDistance when
/// their prototype has a LODGroup (only the LOD screen heights cull them). So the big tree
/// prototypes stop their mesh LODs at a "handoff" screen height, and this renderer draws the
/// smaller (farther) ones as instanced octahedral impostors (Graphics.RenderMeshInstanced,
/// up to 1023 per draw), grouped in spatial cells culled against the camera frustum.
/// A prototype takes part when its prefab carries an inactive child "Impostor" (MeshFilter +
/// Claudius/Impostor material), set up by Tools/Claudius/Rendering/Bake Impostors.
/// The per-instance handoff test runs in the vertex shader (ImpostorFarCull), with the same
/// screen-height measure as LODGroup, so terrain meshes and far impostors meet without a gap.
/// Self-starting, no scene object needed; rebuilds on scene load.
/// </summary>
public class FarForestRenderer : MonoBehaviour
{
    public const float CellSize = 400f;
    // Far crowns grow with distance (+60 % at 2 km) to close the canopy: seen from above, a
    // rainforest shows no ground between trees (References/06_forest_aerial_valley_haze.png).
    public const float CrownGrowth = 0.6f;
    static readonly int GrowId = Shader.PropertyToID("_FarForestGrow");

    static readonly int HandoffId = Shader.PropertyToID("_FarForestHandoff");
    static readonly int LodSizeId = Shader.PropertyToID("_ImpostorLodSize");
    static readonly int LodBiasId = Shader.PropertyToID("_ClaudiusLodBias");
    const int MaxPerDraw = 1023;

    class Batch
    {
        public Mesh mesh;
        public Material material;
        public float lodSize;
        public float handoff;
        public float maxScale;
        public Bounds bounds;
        public readonly List<Matrix4x4[]> chunks = new List<Matrix4x4[]>();
    }

    readonly List<Batch> batches = new List<Batch>();
    readonly List<Material> farMaterials = new List<Material>();
    readonly Plane[] planes = new Plane[6];

    public static FarForestRenderer Instance { get; private set; }
    public int InstanceCount { get; private set; }
    public int DrawsLastFrame { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        EnsureInstance();
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => EnsureInstance();

    static void EnsureInstance()
    {
        if (Instance == null)
        {
            var go = new GameObject("FarForestRenderer") { hideFlags = HideFlags.DontSave };
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<FarForestRenderer>();
        }
        Instance.Rebuild();
    }

    /// <summary>Rebuilds the instance lists from every terrain (call after changing trees at runtime).</summary>
    public void Rebuild()
    {
        ReleaseMaterials();
        batches.Clear();
        InstanceCount = 0;

        // Impostor material -> far copy with the handoff parameters.
        var farByMaterial = new Dictionary<Material, Material>();
        var lookup = new Dictionary<(Material, Vector2Int), Batch>();
        var pending = new Dictionary<Batch, List<Matrix4x4>>();

        foreach (var terrain in FindObjectsByType<Terrain>(FindObjectsSortMode.None))
        {
            var data = terrain.terrainData;
            if (data == null) continue;
            var prototypes = data.treePrototypes;
            var meshes = new Mesh[prototypes.Length];
            var materials = new Material[prototypes.Length];
            var lodSizes = new float[prototypes.Length];
            var handoffs = new float[prototypes.Length];
            for (int i = 0; i < prototypes.Length; i++)
            {
                var prefab = prototypes[i].prefab;
                var child = prefab != null ? prefab.transform.Find("Impostor") : null;
                // Active impostor = regular LOD, already drawn by the terrain.
                if (child == null || child.gameObject.activeSelf) continue;
                var mf = child.GetComponent<MeshFilter>();
                var mr = child.GetComponent<MeshRenderer>();
                var lodGroup = prefab.GetComponent<LODGroup>();
                if (mf == null || mr == null || lodGroup == null || mf.sharedMesh == null || mr.sharedMaterial == null) continue;
                var lods = lodGroup.GetLODs();
                if (lods.Length == 0) continue;

                Material far;
                if (!farByMaterial.TryGetValue(mr.sharedMaterial, out far))
                {
                    far = new Material(mr.sharedMaterial) { name = mr.sharedMaterial.name + " (far)", enableInstancing = true };
                    far.SetFloat(HandoffId, lods[lods.Length - 1].screenRelativeTransitionHeight);
                    far.SetFloat(LodSizeId, lodGroup.size);
                    far.SetFloat(GrowId, CrownGrowth);
                    farByMaterial[mr.sharedMaterial] = far;
                    farMaterials.Add(far);
                }
                meshes[i] = mf.sharedMesh;
                materials[i] = far;
                lodSizes[i] = lodGroup.size;
                handoffs[i] = lods[lods.Length - 1].screenRelativeTransitionHeight;
            }

            Vector3 origin = terrain.GetPosition();
            Vector3 size = data.size;
            foreach (var tree in data.treeInstances)
            {
                int p = tree.prototypeIndex;
                if (p < 0 || p >= meshes.Length || meshes[p] == null) continue;
                Vector3 pos = origin + Vector3.Scale(tree.position, size);
                var cell = new Vector2Int(Mathf.FloorToInt(pos.x / CellSize), Mathf.FloorToInt(pos.z / CellSize));
                Batch batch;
                if (!lookup.TryGetValue((materials[p], cell), out batch))
                {
                    batch = new Batch { mesh = meshes[p], material = materials[p], lodSize = lodSizes[p], handoff = handoffs[p], bounds = new Bounds(pos, Vector3.zero) };
                    lookup[(materials[p], cell)] = batch;
                    pending[batch] = new List<Matrix4x4>();
                    batches.Add(batch);
                }
                var scale = new Vector3(tree.widthScale, tree.heightScale, tree.widthScale);
                var m = Matrix4x4.TRS(pos, Quaternion.Euler(0f, tree.rotation * Mathf.Rad2Deg, 0f), scale);
                pending[batch].Add(m);
                batch.maxScale = Mathf.Max(batch.maxScale, Mathf.Max(tree.widthScale, tree.heightScale));
                var mb = meshes[p].bounds;
                batch.bounds.Encapsulate(new Bounds(m.MultiplyPoint3x4(mb.center), Vector3.Scale(mb.size, scale)));
                InstanceCount++;
            }
        }

        foreach (var pair in pending)
        {
            var list = pair.Value;
            for (int i = 0; i < list.Count; i += MaxPerDraw)
                pair.Key.chunks.Add(list.GetRange(i, Mathf.Min(MaxPerDraw, list.Count - i)).ToArray());
        }
    }

    void LateUpdate()
    {
        DrawsLastFrame = 0;
        var cam = Camera.main;
        if (cam == null || batches.Count == 0) return;

        float bias = QualitySettings.lodBias;
        Shader.SetGlobalFloat(LodBiasId, bias);
        GeometryUtility.CalculateFrustumPlanes(cam, planes);
        Vector3 camPos = cam.transform.position;
        // Screen height h of an object of size s at distance d: h = s * m11 / (2 d).
        float m11 = cam.orthographic ? 1f : cam.projectionMatrix.m11;

        foreach (var batch in batches)
        {
            if (batch.bounds.SqrDistance(camPos) > cam.farClipPlane * cam.farClipPlane) continue;
            // Whole cell still close enough for the terrain to draw its meshes: nothing to do.
            float handoffDistance = batch.lodSize * batch.maxScale * bias * m11 / (2f * batch.handoff * 1.03f);
            if (FarthestDistance(batch.bounds, camPos) < handoffDistance) continue;
            if (!GeometryUtility.TestPlanesAABB(planes, batch.bounds)) continue;

            var rp = new RenderParams(batch.material)
            {
                camera = cam,
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
                worldBounds = batch.bounds,
                layer = 0,
            };
            foreach (var chunk in batch.chunks)
            {
                Graphics.RenderMeshInstanced(rp, batch.mesh, 0, chunk);
                DrawsLastFrame++;
            }
        }
    }

    static float FarthestDistance(Bounds b, Vector3 p)
    {
        Vector3 d = new Vector3(
            Mathf.Max(Mathf.Abs(p.x - b.min.x), Mathf.Abs(p.x - b.max.x)),
            Mathf.Max(Mathf.Abs(p.y - b.min.y), Mathf.Abs(p.y - b.max.y)),
            Mathf.Max(Mathf.Abs(p.z - b.min.z), Mathf.Abs(p.z - b.max.z)));
        return d.magnitude;
    }

    void ReleaseMaterials()
    {
        foreach (var m in farMaterials) if (m != null) Destroy(m);
        farMaterials.Clear();
    }

    void OnDestroy()
    {
        ReleaseMaterials();
        if (Instance == this) Instance = null;
    }
}
