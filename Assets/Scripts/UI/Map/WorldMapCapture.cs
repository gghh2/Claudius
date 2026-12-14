using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Builds the world map background once:
/// - <see cref="Texture"/>: a top-down picture of the ground. An orthographic
///   camera above the union of the active terrains renders a single frame,
///   then switches off. Terrain trees and details are hidden (seen from above
///   they read as noisy stars), every tile is drawn the same way (full-res
///   splat, no baked or realtime lightmap) and lit by a neutral light from the north-west for a
///   soft relief shading, whatever the game hour. No fog.
/// - <see cref="ForestTexture"/>: a muted forest tint computed from the terrain
///   tree density, drawn over the picture by the map.
/// Every scene setting touched for the capture is restored in endCameraRendering.
/// </summary>
public class WorldMapCapture : MonoBehaviour
{
    [Tooltip("Largest side of the map texture (pixels).")]
    public int maxTextureSize = 2048;
    [Tooltip("Largest side of the forest density texture (pixels).")]
    public int forestTextureSize = 512;
    [Tooltip("Ambient light during the capture.")]
    public Color captureAmbient = new Color(0.55f, 0.55f, 0.55f);
    [Tooltip("Relief light (from the north-west) during the capture.")]
    public float reliefLightIntensity = 0.75f;
    [Tooltip("Forest tint at full density (alpha = strongest cover).")]
    public Color forestColor = new Color(0.1f, 0.2f, 0.11f, 0.6f);
    [Tooltip("Trees per density cell giving ~63 % of the full forest tint.")]
    public float treesForHalfCover = 1.2f;
    [Tooltip("Layers drawn on the map.")]
    public LayerMask captureMask = ~(1 << 5); // everything but UI

    static readonly string[] NonTreeNames = { "stone", "rock", "root", "pebble" };

    public RenderTexture Texture { get; private set; }
    public Texture2D ForestTexture { get; private set; }
    /// <summary>World area covered by the textures (XZ; Y = height range).</summary>
    public Bounds WorldBounds { get; private set; }
    public bool IsReady { get; private set; }
    public bool IsCapturing { get; private set; }

    /// <summary>Raised once the textures hold a fresh picture.</summary>
    public event Action Captured;

    Camera cam;
    Light reliefLight;

    // State overridden during the capture.
    struct TerrainState
    {
        public Terrain terrain;
        public bool drawTrees;
        public float basemapDistance;
        public int lightmapIndex;
        public int realtimeLightmapIndex;
    }

    bool overridden;
    bool savedFog;
    SphericalHarmonicsL2 savedAmbient;
    readonly List<Light> disabledLights = new List<Light>();
    readonly List<TerrainState> savedTerrains = new List<TerrainState>();

    void OnEnable()
    {
        RenderPipelineManager.beginCameraRendering += OnBeginCamera;
        RenderPipelineManager.endCameraRendering += OnEndCamera;
    }

    void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
        RenderPipelineManager.endCameraRendering -= OnEndCamera;
        RestoreScene();
        if (cam != null) cam.enabled = false;
        IsCapturing = false;
    }

    void OnDestroy()
    {
        if (Texture != null)
        {
            Texture.Release();
            Destroy(Texture);
        }
        if (ForestTexture != null) Destroy(ForestTexture);
    }

    /// <summary>Union of the active terrains (fallback: 1 km around the origin).</summary>
    public static Bounds ComputeWorldBounds()
    {
        bool any = false;
        var bounds = new Bounds();
        foreach (Terrain terrain in Terrain.activeTerrains)
        {
            if (terrain == null || terrain.terrainData == null) continue;
            Vector3 size = terrain.terrainData.size;
            var b = new Bounds(terrain.GetPosition() + size * 0.5f, size);
            if (!any) { bounds = b; any = true; }
            else bounds.Encapsulate(b);
        }
        if (!any) bounds = new Bounds(Vector3.zero, new Vector3(1000f, 100f, 1000f));
        return bounds;
    }

    /// <summary>Renders the picture during this frame (no-op if already capturing).</summary>
    public void RequestCapture()
    {
        if (IsCapturing) return;
        Bounds bounds = ComputeWorldBounds();
        WorldBounds = bounds;

        Vector2 span = new Vector2(Mathf.Max(1f, bounds.size.x), Mathf.Max(1f, bounds.size.z));
        Vector2Int size = FitSize(span, maxTextureSize);
        if (Texture == null || Texture.width != size.x || Texture.height != size.y)
        {
            if (Texture != null) { Texture.Release(); Destroy(Texture); }
            Texture = new RenderTexture(size.x, size.y, 24, RenderTextureFormat.ARGB32);
            Texture.name = "WorldMapRT";
            Texture.useMipMap = true;
            Texture.autoGenerateMips = true;
            Texture.filterMode = FilterMode.Trilinear;
            Texture.wrapMode = TextureWrapMode.Clamp;
            Texture.Create();
        }

        BuildForestTexture(bounds, FitSize(span, forestTextureSize));

        EnsureCamera();
        cam.targetTexture = Texture;
        cam.orthographicSize = span.y * 0.5f;
        cam.aspect = span.x / span.y;
        cam.transform.SetPositionAndRotation(
            new Vector3(bounds.center.x, bounds.max.y + 30f, bounds.center.z),
            Quaternion.Euler(90f, 0f, 0f)); // north (+Z) = top of the picture
        cam.nearClipPlane = 1f;
        cam.farClipPlane = bounds.size.y + 80f;
        cam.cullingMask = captureMask;

        IsCapturing = true;
        cam.enabled = true;
    }

    static Vector2Int FitSize(Vector2 span, int maxSide)
    {
        if (span.x >= span.y) return new Vector2Int(maxSide, Mathf.Max(16, Mathf.RoundToInt(maxSide * span.y / span.x)));
        return new Vector2Int(Mathf.Max(16, Mathf.RoundToInt(maxSide * span.x / span.y)), maxSide);
    }

    void EnsureCamera()
    {
        if (cam != null) return;
        var go = new GameObject("WorldMapCaptureCamera");
        go.transform.SetParent(transform, false);
        cam = go.AddComponent<Camera>();
        cam.enabled = false;
        cam.orthographic = true;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.05f, 0.06f, 0.08f, 1f);
        cam.depth = -3;
        cam.allowHDR = false;
        cam.allowMSAA = false;
        cam.useOcclusionCulling = false;
        UniversalAdditionalCameraData urp = cam.GetUniversalAdditionalCameraData();
        if (urp != null)
        {
            urp.renderShadows = false;
            urp.renderPostProcessing = false;
            urp.requiresDepthTexture = false;
            urp.requiresColorTexture = false;
        }

        // Neutral relief light: from the north-west, 45 degrees high (map convention).
        var lightGo = new GameObject("WorldMapReliefLight");
        lightGo.transform.SetParent(transform, false);
        lightGo.transform.rotation = Quaternion.Euler(45f, 135f, 0f);
        reliefLight = lightGo.AddComponent<Light>();
        reliefLight.type = LightType.Directional;
        reliefLight.color = Color.white;
        reliefLight.intensity = reliefLightIntensity;
        reliefLight.shadows = LightShadows.None;
        reliefLight.enabled = false;
    }

    // ---------- Forest density ----------

    void BuildForestTexture(Bounds bounds, Vector2Int size)
    {
        int w = size.x, h = size.y;
        var counts = new float[w * h];
        float cellX = Mathf.Max(1f, bounds.size.x) / w;
        float cellZ = Mathf.Max(1f, bounds.size.z) / h;

        foreach (Terrain terrain in Terrain.activeTerrains)
        {
            TerrainData data = terrain != null ? terrain.terrainData : null;
            if (data == null) continue;
            bool[] isTree = TreePrototypeMask(data);
            Vector3 origin = terrain.GetPosition();
            Vector3 tsize = data.size;
            foreach (TreeInstance tree in data.treeInstances)
            {
                if (tree.prototypeIndex < 0 || tree.prototypeIndex >= isTree.Length || !isTree[tree.prototypeIndex]) continue;
                float x = origin.x + tree.position.x * tsize.x;
                float z = origin.z + tree.position.z * tsize.z;
                int cx = Mathf.FloorToInt((x - bounds.min.x) / cellX);
                int cz = Mathf.FloorToInt((z - bounds.min.z) / cellZ);
                if (cx < 0 || cz < 0 || cx >= w || cz >= h) continue;
                counts[cz * w + cx] += 1f;
            }
        }

        counts = BoxBlur(BoxBlur(counts, w, h), w, h);

        if (ForestTexture == null || ForestTexture.width != w || ForestTexture.height != h)
        {
            if (ForestTexture != null) Destroy(ForestTexture);
            ForestTexture = new Texture2D(w, h, TextureFormat.RGBA32, false);
            ForestTexture.name = "WorldMapForest";
            ForestTexture.wrapMode = TextureWrapMode.Clamp;
            ForestTexture.filterMode = FilterMode.Bilinear;
        }
        var pixels = new Color32[w * h];
        float k = Mathf.Max(0.01f, treesForHalfCover);
        for (int i = 0; i < pixels.Length; i++)
        {
            float cover = 1f - Mathf.Exp(-counts[i] / k);
            Color c = forestColor;
            c.a = forestColor.a * cover;
            pixels[i] = c;
        }
        ForestTexture.SetPixels32(pixels);
        ForestTexture.Apply(false);
    }

    /// <summary>True for prototypes that are real trees (terrain "trees" also hold rocks and roots).</summary>
    static bool[] TreePrototypeMask(TerrainData data)
    {
        TreePrototype[] prototypes = data.treePrototypes;
        var mask = new bool[prototypes.Length];
        for (int i = 0; i < prototypes.Length; i++)
        {
            string name = prototypes[i].prefab != null ? prototypes[i].prefab.name.ToLowerInvariant() : "";
            bool tree = true;
            foreach (string word in NonTreeNames)
                if (name.Contains(word)) { tree = false; break; }
            mask[i] = tree;
        }
        return mask;
    }

    static float[] BoxBlur(float[] src, int w, int h)
    {
        var dst = new float[src.Length];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float sum = 0f;
                int n = 0;
                for (int dy = -1; dy <= 1; dy++)
                {
                    int yy = y + dy;
                    if (yy < 0 || yy >= h) continue;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int xx = x + dx;
                        if (xx < 0 || xx >= w) continue;
                        sum += src[yy * w + xx];
                        n++;
                    }
                }
                dst[y * w + x] = sum / n;
            }
        }
        return dst;
    }

    // ---------- Capture-time scene overrides ----------

    void OnBeginCamera(ScriptableRenderContext context, Camera camera)
    {
        if (camera != cam || overridden) return;
        overridden = true;

        savedFog = RenderSettings.fog;
        savedAmbient = RenderSettings.ambientProbe;

        RenderSettings.fog = false;
        var flat = new SphericalHarmonicsL2();
        flat.AddAmbientLight(captureAmbient);
        RenderSettings.ambientProbe = flat;

        disabledLights.Clear();
        foreach (Light light in FindObjectsByType<Light>(FindObjectsSortMode.None))
        {
            if (light == reliefLight || light.type != LightType.Directional || !light.enabled) continue;
            light.enabled = false;
            disabledLights.Add(light);
        }
        if (reliefLight != null)
        {
            reliefLight.intensity = reliefLightIntensity;
            reliefLight.enabled = true;
        }

        // Same rendering on every tile: no trees / grass, full-resolution splat, no baked or realtime lightmap.
        savedTerrains.Clear();
        foreach (Terrain terrain in Terrain.activeTerrains)
        {
            if (terrain == null) continue;
            savedTerrains.Add(new TerrainState
            {
                terrain = terrain,
                drawTrees = terrain.drawTreesAndFoliage,
                basemapDistance = terrain.basemapDistance,
                lightmapIndex = terrain.lightmapIndex,
                realtimeLightmapIndex = terrain.realtimeLightmapIndex,
            });
            terrain.drawTreesAndFoliage = false;
            terrain.basemapDistance = 100000f;
            terrain.lightmapIndex = -1;
            terrain.realtimeLightmapIndex = -1; // the central tile has realtime GI: darker, visible seam
        }
    }

    void OnEndCamera(ScriptableRenderContext context, Camera camera)
    {
        if (camera != cam) return;
        RestoreScene();
        cam.enabled = false;
        IsCapturing = false;
        IsReady = true;
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.UI))
            Debug.Log($"[WorldMap] Terrain captured: {Texture.width}x{Texture.height}, bounds {WorldBounds}");
        Captured?.Invoke();
    }

    void RestoreScene()
    {
        if (!overridden) return;
        overridden = false;
        RenderSettings.fog = savedFog;
        RenderSettings.ambientProbe = savedAmbient;
        if (reliefLight != null) reliefLight.enabled = false;
        foreach (Light light in disabledLights)
            if (light != null) light.enabled = true;
        disabledLights.Clear();
        foreach (TerrainState state in savedTerrains)
        {
            if (state.terrain == null) continue;
            state.terrain.drawTreesAndFoliage = state.drawTrees;
            state.terrain.basemapDistance = state.basemapDistance;
            state.terrain.lightmapIndex = state.lightmapIndex;
            state.terrain.realtimeLightmapIndex = state.realtimeLightmapIndex;
        }
        savedTerrains.Clear();
    }
}
