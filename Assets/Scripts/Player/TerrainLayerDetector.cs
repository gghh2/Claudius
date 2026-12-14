using UnityEngine;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Footstep surface of a terrain point: the dominant TerrainLayer at that point, on the terrain
/// tile actually hit (the world has several tiles), named by keywords of the layer name
/// (grass / heather -> grass, path / earth / soil -> dirt, rock -> stone, sand -> sand).
/// The per-index mappings are only a fallback for layers whose name says nothing.
/// Shared by the player's FootstepSystem and the creatures' CharacterFootsteps.
/// </summary>
[RequireComponent(typeof(FootstepSystem))]
public class TerrainLayerDetector : MonoBehaviour
{
    [Header("Terrain Layer Detection")]
    [Tooltip("Enable terrain layer detection")]
    public bool enableTerrainDetection = true;

    [Header("Fallback Index Mappings")]
    [Tooltip("Only for layers whose NAME has no known keyword: layer index -> surface name. "
             + "Indices differ between layer sets, so prefer naming the TerrainLayer assets.")]
    public TerrainLayerMapping[] terrainLayerMappings = new TerrainLayerMapping[0];

    [Header("Blend Settings")]
    [Tooltip("Minimum blend value to consider a layer (0-1)")]
    [Range(0.1f, 0.9f)]
    public float blendThreshold = 0.3f;

    [Tooltip("Use only the dominant layer")]
    public bool useDominantLayerOnly = true;

    // Keyword -> surface, tested in this order on the lower-case layer name ("Grass_Soil" is grass,
    // "PathEarth" is dirt).
    static readonly string[][] NameKeywords =
    {
        new[] { "path", "dirt" }, new[] { "earth", "dirt" }, new[] { "mud", "dirt" }, new[] { "terre", "dirt" },
        new[] { "grass", "grass" }, new[] { "herbe", "grass" }, new[] { "heather", "grass" }, new[] { "moss", "grass" },
        new[] { "soil", "dirt" }, new[] { "gravel", "stone" },
        new[] { "rock", "stone" }, new[] { "stone", "stone" }, new[] { "pierre", "stone" }, new[] { "cliff", "stone" },
        new[] { "sand", "sand" }, new[] { "sable", "sand" },
        new[] { "metal", "metal" }, new[] { "wood", "wood" }, new[] { "bois", "wood" },
    };

    Dictionary<int, string> layerIndexToSurface;
    readonly Dictionary<TerrainLayer, string> surfaceByLayer = new Dictionary<TerrainLayer, string>();

    void Awake()
    {
        BuildLayerDictionary();
    }

    void BuildLayerDictionary()
    {
        layerIndexToSurface = new Dictionary<int, string>();
        if (terrainLayerMappings == null) return;
        foreach (var mapping in terrainLayerMappings)
        {
            if (mapping != null && !string.IsNullOrEmpty(mapping.surfaceName))
                layerIndexToSurface[mapping.layerIndex] = mapping.surfaceName;
        }
    }

    /// <summary>Surface at a world point, on the terrain tile containing it ("" if none).</summary>
    public string GetCurrentTerrainSurface(Vector3 worldPosition)
    {
        return GetCurrentTerrainSurface(worldPosition, null);
    }

    /// <summary>
    /// Surface at a world point of <paramref name="terrain"/> (the tile the footstep ray hit).
    /// Null terrain: the active tile containing the point. "" when nothing is recognised.
    /// </summary>
    public string GetCurrentTerrainSurface(Vector3 worldPosition, Terrain terrain)
    {
        if (!enableTerrainDetection) return "";
        if (terrain == null) terrain = TerrainAt(worldPosition);
        if (terrain == null || terrain.terrainData == null) return "";
        if (layerIndexToSurface == null) BuildLayerDictionary();

        TerrainData data = terrain.terrainData;
        TerrainLayer[] layers = data.terrainLayers;
        if (layers == null || layers.Length == 0) return "";

        Vector3 local = worldPosition - terrain.transform.position;
        float nx = local.x / data.size.x, nz = local.z / data.size.z;
        if (nx < 0f || nx > 1f || nz < 0f || nz > 1f) return "";

        int ax = Mathf.Clamp(Mathf.FloorToInt(nx * (data.alphamapWidth - 1)), 0, data.alphamapWidth - 1);
        int az = Mathf.Clamp(Mathf.FloorToInt(nz * (data.alphamapHeight - 1)), 0, data.alphamapHeight - 1);
        float[,,] alphamaps = data.GetAlphamaps(ax, az, 1, 1);
        int layerCount = Mathf.Min(layers.Length, alphamaps.GetLength(2));

        if (useDominantLayerOnly)
        {
            int dominant = -1;
            float maxBlend = 0f;
            for (int layer = 0; layer < layerCount; layer++)
            {
                float blend = alphamaps[0, 0, layer];
                if (blend > maxBlend) { maxBlend = blend; dominant = layer; }
            }
            return dominant >= 0 && maxBlend >= blendThreshold ? SurfaceOf(layers, dominant) : "";
        }

        var surfaceBlends = new Dictionary<string, float>();
        for (int layer = 0; layer < layerCount; layer++)
        {
            float blend = alphamaps[0, 0, layer];
            if (blend < blendThreshold) continue;
            string surface = SurfaceOf(layers, layer);
            if (string.IsNullOrEmpty(surface)) continue;
            float sum;
            surfaceBlends.TryGetValue(surface, out sum);
            surfaceBlends[surface] = sum + blend;
        }
        return surfaceBlends.Count > 0 ? surfaceBlends.OrderByDescending(kvp => kvp.Value).First().Key : "";
    }

    /// <summary>Surface of a layer: name keywords first (cached per TerrainLayer), then the index fallback.</summary>
    string SurfaceOf(TerrainLayer[] layers, int index)
    {
        TerrainLayer layer = layers[index];
        if (layer != null)
        {
            string cached;
            if (!surfaceByLayer.TryGetValue(layer, out cached))
            {
                cached = SurfaceFromName(layer.name);
                surfaceByLayer[layer] = cached;
            }
            if (!string.IsNullOrEmpty(cached)) return cached;
        }
        string mapped;
        return layerIndexToSurface.TryGetValue(index, out mapped) ? mapped : "";
    }

    static string SurfaceFromName(string layerName)
    {
        if (string.IsNullOrEmpty(layerName)) return "";
        string lower = layerName.ToLowerInvariant();
        foreach (string[] pair in NameKeywords)
            if (lower.Contains(pair[0])) return pair[1];
        return "";
    }

    static Terrain TerrainAt(Vector3 p)
    {
        foreach (Terrain t in Terrain.activeTerrains)
        {
            if (t == null || t.terrainData == null) continue;
            Vector3 o = t.transform.position, size = t.terrainData.size;
            if (p.x >= o.x && p.x <= o.x + size.x && p.z >= o.z && p.z <= o.z + size.z) return t;
        }
        return null;
    }

    [System.Serializable]
    public class TerrainLayerMapping
    {
        [Tooltip("Terrain layer index (0, 1, 2, etc.)")]
        public int layerIndex;

        [Tooltip("Surface name (grass, dirt, stone, etc.)")]
        public string surfaceName;

        [Tooltip("Description")]
        public string description;

        public TerrainLayerMapping(int index, string surface, string desc = "")
        {
            layerIndex = index;
            surfaceName = surface;
            description = desc;
        }
    }
}
