using UnityEngine;

/// <summary>
/// Open water (lakes, rivers) drawn as a transparent blue overlay for the maps,
/// over the same world rectangle as the fog of war (<see cref="MapExploration.Area"/>):
/// the world map stretches it over the whole picture, the mini-map frames it
/// with the fog's uvRect (like <see cref="MapPathLayer"/>).
///
/// Why an overlay: the water shader (Claudius/WaterURP) fades its alpha with the
/// scene depth, computed for a perspective camera. Seen by the orthographic map
/// cameras the depth difference collapses to ~0, so the water is fully
/// transparent and the maps only show the lake bed (F7 BUG-20261217-215819).
///
/// The world has one flat water plane (<see cref="WaterLevel"/>) with lakes and
/// rivers carved into the terrain below it: a pixel is water where the terrain
/// is under the plane. Deeper water is darker. Built once from the terrain
/// heightmaps (no physics, no rendering); <see cref="Invalidate"/> rebuilds it.
/// </summary>
public static class MapWaterLayer
{
    const int Resolution = 1024;          // ~3 m per pixel over 3 km, same as the trails
    const float MinDepth = 0.1f;          // under this, wet sand: not drawn
    const float EdgeSoftness = 0.5f;      // metres of depth over which the bank fades in
    const float DeepDepth = 5f;           // depth of the darkest blue
    const float RetryDelay = 3f;

    static readonly Color ShallowColor = new Color(0.40f, 0.64f, 0.80f, 0.85f);
    static readonly Color DeepColor = new Color(0.13f, 0.30f, 0.52f, 0.92f);

    static Texture2D texture;
    static float nextTry;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        texture = null;
        nextTry = 0f;
    }

    /// <summary>Water overlay, or null while the scene has no water plane or no terrain.</summary>
    public static Texture2D Texture
    {
        get
        {
            if (texture == null && Time.unscaledTime >= nextTry)
            {
                nextTry = Time.unscaledTime + RetryDelay;
                Build();
            }
            return texture;
        }
    }

    /// <summary>Rebuilds the overlay at the next access (terrain or water changed).</summary>
    public static void Invalidate()
    {
        if (texture != null) Object.Destroy(texture);
        texture = null;
        nextTry = 0f;
    }

    struct Tile
    {
        public float x0, z0, sx, sz, sy, y0;
        public int res;
        public float[,] heights;
    }

    static void Build()
    {
        if (!WaterLevel.IsAvailable) return;
        Terrain[] terrains = Terrain.activeTerrains;
        if (terrains == null || terrains.Length == 0) return;

        var tiles = new Tile[terrains.Length];
        int tileCount = 0;
        foreach (Terrain terrain in terrains)
        {
            TerrainData data = terrain != null ? terrain.terrainData : null;
            if (data == null) continue;
            int res = data.heightmapResolution;
            Vector3 origin = terrain.GetPosition();
            tiles[tileCount++] = new Tile
            {
                x0 = origin.x, z0 = origin.z, y0 = origin.y,
                sx = data.size.x, sz = data.size.z, sy = data.size.y,
                res = res,
                heights = data.GetHeights(0, 0, res, res),
            };
        }
        if (tileCount == 0) return;

        Rect area = MapExploration.Area;
        float level = WaterLevel.Height;
        float cellX = area.width / Resolution, cellZ = area.height / Resolution;
        var pixels = new Color32[Resolution * Resolution];
        Color32 clear = new Color32(0, 0, 0, 0);
        int waterPixels = 0;

        for (int z = 0; z < Resolution; z++)
        {
            float wz = area.yMin + (z + 0.5f) * cellZ;
            for (int x = 0; x < Resolution; x++)
            {
                float wx = area.xMin + (x + 0.5f) * cellX;
                int i = z * Resolution + x;
                pixels[i] = clear;
                if (!WaterLevel.Covers(new Vector3(wx, level, wz))) continue;
                if (!TryHeight(tiles, tileCount, wx, wz, out float ground)) continue;
                float depth = level - ground;
                if (depth < MinDepth) continue;

                Color c = Color.Lerp(ShallowColor, DeepColor, Mathf.SmoothStep(0f, 1f, depth / DeepDepth));
                c.a *= Mathf.SmoothStep(0f, 1f, (depth - MinDepth) / EdgeSoftness);
                pixels[i] = c;
                waterPixels++;
            }
        }

        texture = new Texture2D(Resolution, Resolution, TextureFormat.RGBA32, false);
        texture.name = "MapWater";
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.filterMode = FilterMode.Bilinear;
        texture.SetPixels32(pixels);
        texture.Apply(false);

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.UI))
            Debug.Log($"[WorldMap] Water layer built: level {level:F2} m, {waterPixels} water pixels of {pixels.Length}.");
    }

    /// <summary>Terrain height (bilinear on the heightmap) at a world XZ point, from the tile containing it.</summary>
    static bool TryHeight(Tile[] tiles, int count, float wx, float wz, out float height)
    {
        for (int t = 0; t < count; t++)
        {
            Tile tile = tiles[t];
            float u = (wx - tile.x0) / tile.sx, v = (wz - tile.z0) / tile.sz;
            if (u < 0f || u > 1f || v < 0f || v > 1f) continue;
            float fx = u * (tile.res - 1), fz = v * (tile.res - 1);
            int ix = Mathf.Min((int)fx, tile.res - 2), iz = Mathf.Min((int)fz, tile.res - 2);
            float ax = fx - ix, az = fz - iz;
            float[,] h = tile.heights; // [z, x]
            float h0 = Mathf.Lerp(h[iz, ix], h[iz, ix + 1], ax);
            float h1 = Mathf.Lerp(h[iz + 1, ix], h[iz + 1, ix + 1], ax);
            height = tile.y0 + Mathf.Lerp(h0, h1, az) * tile.sy;
            return true;
        }
        height = 0f;
        return false;
    }
}
