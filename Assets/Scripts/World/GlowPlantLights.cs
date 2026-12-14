using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Glowing alien plants light their surroundings at night. They are terrain trees (no
/// per-instance GameObject), so a small pool of point lights follows the camera: every few
/// tenths of a second the nearest glowing instances get a light, coloured like their emissive
/// material, faded in / out and scaled by the night amount. No shadows, small ranges: a fixed,
/// cheap share of the URP additional-light budget (Forward+ clustered loop).
/// Glowing prototypes are detected automatically: an enabled _EMISSION keyword and a
/// non-black _EmissionColor on one of the prefab's materials.
/// </summary>
public class GlowPlantLights : MonoBehaviour
{
    [Tooltip("Lights in the pool (the nearest glowing plants get one).")]
    [SerializeField] int poolSize = 12;
    [Tooltip("Plants farther than this from the camera get no light (m).")]
    [SerializeField] float radius = 35f;
    [Tooltip("Light intensity once night has fallen.")]
    [SerializeField] float intensity = 2f;
    [Tooltip("Light range per metre of glowing blossom, clamped below (the halo must read from the third-person camera).")]
    [SerializeField] float rangePerMetre = 8f;
    [SerializeField] Vector2 rangeClamp = new Vector2(6f, 14f);
    [Tooltip("WorldDaylight.Night range over which the glow ramps up: full strength from dusk on, not only at deep night.")]
    [SerializeField] Vector2 nightRamp = new Vector2(0.05f, 0.55f);
    [Tooltip("Share of the light kept in daylight (the sun drowns it anyway).")]
    [Range(0f, 1f)] [SerializeField] float dayFactor = 0f;
    [Tooltip("Fade in / out duration (real seconds) when a plant enters or leaves the pool.")]
    [SerializeField] float fadeTime = 0.6f;
    [Tooltip("Pool refresh period (real seconds).")]
    [SerializeField] float refreshInterval = 0.25f;

    static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    struct GlowInstance
    {
        public Vector3 position;   // light position (centre of the blossom), world space
        public Color color;        // normalised emissive colour
        public float range;
    }

    class Slot
    {
        public Light light;
        public int instance = -1;  // index in instances, -1 = free
        public float fade;
        public bool leaving;
    }

    static GlowPlantLights instance;

    readonly List<GlowInstance> instances = new List<GlowInstance>();
    readonly List<Slot> slots = new List<Slot>();
    readonly List<int> candidates = new List<int>();
    readonly HashSet<int> wanted = new HashSet<int>();
    float nextRefresh;
    bool scanned;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Install()
    {
        if (instance != null) return;
        var go = new GameObject("GlowPlantLights");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<GlowPlantLights>();
    }

    /// <summary>
    /// 1 at a glowing plant, falling linearly to 0 at <paramref name="radius"/> (horizontal distance
    /// to the nearest one); 0 when none is known yet. Used by the fireflies to gather around them.
    /// </summary>
    public static float Proximity01(Vector3 p, float radius)
    {
        if (instance == null || instance.instances.Count == 0 || radius <= 0f) return 0f;
        float best = radius * radius;
        foreach (GlowInstance g in instance.instances)
        {
            float dx = g.position.x - p.x, dz = g.position.z - p.z;
            float d2 = dx * dx + dz * dz;
            if (d2 < best) best = d2;
        }
        return 1f - Mathf.Sqrt(best) / radius;
    }

    void OnEnable() => UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
    void OnDisable() => UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoaded;

    void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
    {
        scanned = false;
        foreach (Slot s in slots) Release(s);
    }

    void Update()
    {
        if (!SceneNames.IsGameActive)
        {
            foreach (Slot s in slots) Release(s);
            return;
        }
        if (!scanned) Scan();
        if (instances.Count == 0) return;

        Camera cam = Camera.main;
        if (cam == null) return;
        float dusk = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(nightRamp.x, nightRamp.y, WorldDaylight.Night));
        float night = Mathf.Lerp(dayFactor, 1f, dusk);

        if (Time.unscaledTime >= nextRefresh)
        {
            nextRefresh = Time.unscaledTime + refreshInterval;
            Reassign(cam.transform.position, night > 0.001f);
        }

        float step = Time.unscaledDeltaTime / Mathf.Max(0.01f, fadeTime);
        foreach (Slot s in slots)
        {
            if (s.instance < 0) continue;
            s.fade = Mathf.MoveTowards(s.fade, s.leaving ? 0f : 1f, step);
            if (s.leaving && s.fade <= 0f) { Release(s); continue; }
            s.light.intensity = intensity * night * s.fade;
            s.light.enabled = s.light.intensity > 0.001f;
        }
    }

    // ===== Instances =====

    void Scan()
    {
        scanned = true;
        instances.Clear();
        int prototypes = 0;
        foreach (Terrain terrain in Terrain.activeTerrains)
        {
            if (terrain == null || terrain.terrainData == null) continue;
            TerrainData data = terrain.terrainData;
            TreePrototype[] protos = data.treePrototypes;
            var glow = new GlowInfo[protos.Length];
            bool any = false;
            for (int p = 0; p < protos.Length; p++)
            {
                glow[p] = GlowInfo.From(protos[p].prefab);
                any |= glow[p].valid;
            }
            if (!any) continue;

            Vector3 origin = terrain.GetPosition();
            Vector3 size = data.size;
            foreach (TreeInstance tree in data.treeInstances)
            {
                if (tree.prototypeIndex < 0 || tree.prototypeIndex >= glow.Length) continue;
                GlowInfo info = glow[tree.prototypeIndex];
                if (!info.valid) continue;
                Vector3 basePos = origin + Vector3.Scale(tree.position, size);
                Vector3 scale = new Vector3(tree.widthScale, tree.heightScale, tree.widthScale);
                Vector3 offset = Quaternion.Euler(0f, tree.rotation * Mathf.Rad2Deg, 0f) * Vector3.Scale(info.centre, scale);
                instances.Add(new GlowInstance
                {
                    position = basePos + offset,
                    color = info.color,
                    range = Mathf.Clamp(info.size * tree.widthScale * rangePerMetre, rangeClamp.x, rangeClamp.y),
                });
            }
            foreach (GlowInfo g in glow) if (g.valid) prototypes++;
        }
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Ambience))
            Debug.Log($"[GlowPlants] {instances.Count} glowing plants ({prototypes} prototype(s) on the terrains).");
    }

    struct GlowInfo
    {
        public bool valid;
        public Color color;
        public Vector3 centre;  // blossom centre in prefab space
        public float size;      // blossom size (m) at scale 1

        public static GlowInfo From(GameObject prefab)
        {
            var info = new GlowInfo();
            if (prefab == null) return info;
            foreach (MeshRenderer renderer in prefab.GetComponentsInChildren<MeshRenderer>(true))
            {
                var filter = renderer.GetComponent<MeshFilter>();
                Mesh mesh = filter != null ? filter.sharedMesh : null;
                if (mesh == null) continue;
                Material[] materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    Material m = materials[i];
                    if (m == null || !m.IsKeywordEnabled("_EMISSION") || !m.HasProperty(EmissionColorId)) continue;
                    Color e = m.GetColor(EmissionColorId);
                    float peak = Mathf.Max(e.r, Mathf.Max(e.g, e.b));
                    if (peak < 0.05f) continue;

                    Bounds b = i < mesh.subMeshCount ? mesh.GetSubMesh(i).bounds : mesh.bounds;
                    Matrix4x4 toPrefab = prefab.transform.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
                    Vector3 centre = toPrefab.MultiplyPoint3x4(b.center);
                    Vector3 extents = toPrefab.MultiplyVector(b.extents);
                    float size = 2f * Mathf.Max(Mathf.Abs(extents.x), Mathf.Abs(extents.z));
                    if (!info.valid || size > info.size)
                    {
                        info.valid = true;
                        info.color = new Color(e.r / peak, e.g / peak, e.b / peak, 1f);
                        info.centre = centre;
                        info.size = size;
                    }
                }
            }
            return info;
        }
    }

    // ===== Pool =====

    void Reassign(Vector3 from, bool lit)
    {
        // Nearest glowing plants within the radius.
        candidates.Clear();
        wanted.Clear();
        if (lit)
        {
            float r2 = radius * radius;
            for (int i = 0; i < instances.Count; i++)
                if ((instances[i].position - from).sqrMagnitude <= r2) candidates.Add(i);
            candidates.Sort((a, b) =>
                (instances[a].position - from).sqrMagnitude.CompareTo((instances[b].position - from).sqrMagnitude));
            for (int i = 0; i < candidates.Count && i < poolSize; i++) wanted.Add(candidates[i]);
        }

        // Lights whose plant left the set fade out; plants already lit keep their light.
        foreach (Slot s in slots)
        {
            if (s.instance < 0) continue;
            if (wanted.Remove(s.instance)) s.leaving = false;
            else s.leaving = true;
        }

        // New plants take free slots (or grow the pool up to its size).
        foreach (int index in wanted)
        {
            Slot slot = FreeSlot();
            if (slot == null) break;
            GlowInstance g = instances[index];
            slot.instance = index;
            slot.fade = 0f;
            slot.leaving = false;
            slot.light.transform.position = g.position;
            slot.light.color = g.color;
            slot.light.range = g.range;
            slot.light.intensity = 0f;
        }
    }

    Slot FreeSlot()
    {
        foreach (Slot s in slots) if (s.instance < 0) return s;
        if (slots.Count >= poolSize) return null;

        var go = new GameObject("GlowPlantLight");
        go.transform.SetParent(transform, false);
        var light = go.AddComponent<Light>();
        light.type = LightType.Point;
        light.shadows = LightShadows.None;
        light.renderMode = LightRenderMode.ForcePixel;
        light.intensity = 0f;
        light.enabled = false;
        var slot = new Slot { light = light };
        slots.Add(slot);
        return slot;
    }

    static void Release(Slot s)
    {
        s.instance = -1;
        s.fade = 0f;
        s.leaving = false;
        if (s.light != null) { s.light.intensity = 0f; s.light.enabled = false; }
    }
}
