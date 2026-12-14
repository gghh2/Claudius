using UnityEngine;

/// <summary>
/// Low-resolution world map used by the forest light pass
/// (AtmosphereRenderFeature): R = canopy density (0 open ground .. 1 dense
/// forest) derived from the terrain tree instances, G = ground height (m).
/// Built once at runtime from all active terrains and published as shader globals.
/// </summary>
public static class ForestDensityMap
{
    static readonly int MapId = Shader.PropertyToID("_AtmoForestMap");
    static readonly int MapSTId = Shader.PropertyToID("_AtmoForestMapST");
    static readonly int ParamsId = Shader.PropertyToID("_AtmoForestParams");

    static Texture2D map;

    /// <summary>Builds the map (cellSize metres per texel) and sets the globals. Returns false without terrains.</summary>
    public static bool Build(float cellSize = 8f, float treesForFullDensity = 2.5f, int blurRadius = 2)
    {
        Terrain[] terrains = Terrain.activeTerrains;
        if (terrains == null || terrains.Length == 0)
        {
            Shader.SetGlobalVector(ParamsId, Vector4.zero);
            return false;
        }

        Bounds bounds = TerrainBounds(terrains[0]);
        for (int i = 1; i < terrains.Length; i++) bounds.Encapsulate(TerrainBounds(terrains[i]));

        float minX = bounds.min.x, minZ = bounds.min.z;
        int w = Mathf.Clamp(Mathf.CeilToInt(bounds.size.x / cellSize), 16, 1024);
        int h = Mathf.Clamp(Mathf.CeilToInt(bounds.size.z / cellSize), 16, 1024);
        float cellX = bounds.size.x / w, cellZ = bounds.size.z / h;

        var trees = new float[w * h];
        foreach (Terrain t in terrains)
        {
            TerrainData td = t.terrainData;
            if (td == null) continue;
            float[] protoHeights = PrototypeHeights(td);
            Vector3 origin = t.transform.position;
            Vector3 size = td.size;
            foreach (TreeInstance inst in td.treeInstances)
            {
                float protoH = inst.prototypeIndex >= 0 && inst.prototypeIndex < protoHeights.Length ? protoHeights[inst.prototypeIndex] : 6f;
                // Bushes and ferns barely count: canopy comes from trees taller than ~6 m.
                float weight = Mathf.Clamp01(protoH * inst.heightScale / 6f);
                if (weight <= 0.05f) continue;
                float x = origin.x + inst.position.x * size.x;
                float z = origin.z + inst.position.z * size.z;
                int cx = Mathf.Clamp((int)((x - minX) / cellX), 0, w - 1);
                int cz = Mathf.Clamp((int)((z - minZ) / cellZ), 0, h - 1);
                trees[cz * w + cx] += weight;
            }
        }

        trees = BoxBlur(trees, w, h, blurRadius);
        trees = BoxBlur(trees, w, h, blurRadius);

        var pixels = new Color[w * h];
        float k = 1f / Mathf.Max(0.1f, treesForFullDensity);
        for (int z = 0; z < h; z++)
        {
            for (int x = 0; x < w; x++)
            {
                int i = z * w + x;
                float density = 1f - Mathf.Exp(-trees[i] * k * 1.5f);
                Vector3 p = new Vector3(minX + (x + 0.5f) * cellX, 0f, minZ + (z + 0.5f) * cellZ);
                pixels[i] = new Color(density, GroundHeight(terrains, p), 0f, 0f);
            }
        }

        if (map != null) Object.Destroy(map);
        map = new Texture2D(w, h, TextureFormat.RGHalf, false, true)
        {
            name = "ForestDensityMap",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.DontSave,
        };
        map.SetPixels(pixels);
        map.Apply(false, true);

        Shader.SetGlobalTexture(MapId, map);
        Shader.SetGlobalVector(MapSTId, new Vector4(1f / bounds.size.x, 1f / bounds.size.z, -minX / bounds.size.x, -minZ / bounds.size.z));
        Shader.SetGlobalVector(ParamsId, new Vector4(1f, 0f, 0f, 0f));
        return true;
    }

    public static void Release()
    {
        if (map != null) Object.Destroy(map);
        map = null;
        Shader.SetGlobalVector(ParamsId, Vector4.zero);
    }

    static Bounds TerrainBounds(Terrain t)
    {
        Vector3 size = t.terrainData != null ? t.terrainData.size : Vector3.zero;
        Vector3 pos = t.transform.position;
        return new Bounds(pos + size * 0.5f, size);
    }

    static float[] PrototypeHeights(TerrainData td)
    {
        TreePrototype[] protos = td.treePrototypes;
        var heights = new float[protos.Length];
        for (int i = 0; i < protos.Length; i++)
        {
            heights[i] = 6f;
            GameObject prefab = protos[i].prefab;
            if (prefab == null) continue;
            // Mesh bounds (renderer bounds are empty on prefab assets).
            float best = 0f;
            foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                best = Mathf.Max(best, mf.sharedMesh.bounds.size.y * Mathf.Abs(mf.transform.lossyScale.y));
            }
            if (best > 0f) heights[i] = best;
        }
        return heights;
    }

    static float GroundHeight(Terrain[] terrains, Vector3 p)
    {
        foreach (Terrain t in terrains)
        {
            Vector3 o = t.transform.position;
            Vector3 s = t.terrainData.size;
            if (p.x >= o.x && p.x <= o.x + s.x && p.z >= o.z && p.z <= o.z + s.z)
                return t.SampleHeight(p) + o.y;
        }
        return 0f;
    }

    static float[] BoxBlur(float[] src, int w, int h, int r)
    {
        if (r <= 0) return src;
        var tmp = new float[src.Length];
        var dst = new float[src.Length];
        float norm = 1f / (2 * r + 1);
        for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                float s = 0f;
                for (int k = -r; k <= r; k++) s += src[z * w + Mathf.Clamp(x + k, 0, w - 1)];
                tmp[z * w + x] = s * norm;
            }
        for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                float s = 0f;
                for (int k = -r; k <= r; k++) s += tmp[Mathf.Clamp(z + k, 0, h - 1) * w + x];
                dst[z * w + x] = s * norm;
            }
        return dst;
    }
}
