using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Editor entry points: preview the relief styles as PNG maps, apply one to the
/// scene (center terrain reshaped + 8 neighbour tiles + water plane enlarged),
/// or restore the original center heights.
///
/// The original center heights are kept in WorldGame_Original.asset: every
/// apply starts from them, so styles can be tried one after the other.
/// Applying changes the open scene (tiles, water): save it afterwards.
/// </summary>
public static class WorldReliefMenu
{
    const string CenterDataPath = "Assets/Terrain/WorldGame.asset";
    const string OriginalDataPath = "Assets/Terrain/WorldGame_Original.asset";
    const string WaterObjectName = "WaterBlock_50m";
    const float DefaultWaterLevel = 1.5f;

    // Alphamap layers of WorldGame (see its TerrainLayers list).
    const int LayerGrassDry = 0, LayerGrassB = 2, LayerRock = 4, LayerRockC = 5, LayerHeather = 6;

    [MenuItem("Tools/Claudius/Terrain/Relief - Write Previews")]
    static void WritePreviewsMenu()
    {
        string folder = System.IO.Path.GetFullPath("Temp/WorldRelief");
        WritePreviews(folder);
        EditorUtility.RevealInFinder(folder);
    }

    [MenuItem("Tools/Claudius/Terrain/Relief - Apply Hilly")]
    static void ApplyHillyMenu() => Apply(WorldReliefPreset.Hilly);

    [MenuItem("Tools/Claudius/Terrain/Relief - Apply Mountainous")]
    static void ApplyMountainousMenu() => Apply(WorldReliefPreset.Mountainous);

    [MenuItem("Tools/Claudius/Terrain/Relief - Restore Original Center")]
    static void RestoreOriginal()
    {
        Terrain center = FindCenterTerrain();
        TerrainData original = LoadOrCreateOriginal(center);
        if (center == null || original == null) return;
        int res = original.heightmapResolution;
        Undo.RegisterCompleteObjectUndo(center.terrainData, "Restore original relief");
        center.terrainData.SetHeights(0, 0, original.GetHeights(0, 0, res, res));
        EditorUtility.SetDirty(center.terrainData);
        AssetDatabase.SaveAssets();
        Debug.Log("[Terrain] Original center heights restored (neighbour tiles left as they are).");
    }

    /// <summary>Writes one PNG map per preset into folder. Returns the file paths.</summary>
    public static List<string> WritePreviews(string folder, int cellsPerTile = 256)
    {
        var paths = new List<string>();
        Terrain center = FindCenterTerrain();
        TerrainData original = LoadOrCreateOriginal(center);
        if (center == null || original == null) return paths;

        System.IO.Directory.CreateDirectory(folder);
        float waterLevel = FindWaterLevel();
        foreach (WorldReliefPreset preset in new[] { WorldReliefPreset.Hilly, WorldReliefPreset.Mountainous })
        {
            float[,] heights = CreateGenerator(center, original, preset, waterLevel).Build(cellsPerTile);
            string path = System.IO.Path.Combine(folder, "Relief_" + preset.Name + ".png");
            WorldReliefPreview.Write(heights, center.terrainData.size.x * WorldReliefGenerator.TilesPerSide, waterLevel, path);
            paths.Add(path);
        }
        return paths;
    }

    public static void Apply(WorldReliefPreset preset)
    {
        Terrain center = FindCenterTerrain();
        TerrainData original = LoadOrCreateOriginal(center);
        if (center == null || original == null) return;

        float waterLevel = FindWaterLevel();
        int cells = center.terrainData.heightmapResolution - 1;
        float[,] heights = CreateGenerator(center, original, preset, waterLevel).Build(cells);

        Terrain[,] tiles = WorldTiles.EnsureTiles(center);
        for (int tz = 0; tz < WorldReliefGenerator.TilesPerSide; tz++)
            for (int tx = 0; tx < WorldReliefGenerator.TilesPerSide; tx++)
            {
                Terrain tile = tiles[tx, tz];
                Undo.RegisterCompleteObjectUndo(tile.terrainData, "Apply relief");
                tile.terrainData.SetHeights(0, 0, Slice(heights, tx * cells, tz * cells, cells + 1, tile.terrainData.size.y));
                PaintBySlope(tile, keepExisting: tile == center);
                EditorUtility.SetDirty(tile.terrainData);
            }

        WorldTiles.ConnectNeighbours(tiles);
        EnlargeWater(center);
        AssetDatabase.SaveAssets();
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(center.gameObject.scene);
        Debug.Log($"[Terrain] Relief '{preset.Name}' applied on 3x3 tiles. Save the scene, then re-run the vegetation tool.");
    }

    /// <summary>
    /// Heights (world y, m) the preset would give the 3x3 world, computed in memory
    /// without touching the scene: grid of (cellsPerTile * 3 + 1)^2 points, [z, x],
    /// covering worldArea. Null if the center terrain is missing.
    /// </summary>
    public static float[,] BuildHeights(WorldReliefPreset preset, int cellsPerTile, out Rect worldArea)
    {
        worldArea = default(Rect);
        Terrain center = FindCenterTerrain();
        TerrainData original = LoadOrCreateOriginal(center);
        if (center == null || original == null) return null;

        Vector3 size = center.terrainData.size;
        worldArea = WorldReliefGenerator.WorldArea(center.transform.position, new Vector2(size.x, size.z));
        float[,] heights = CreateGenerator(center, original, preset, FindWaterLevel()).Build(cellsPerTile);
        float baseY = center.transform.position.y;
        if (baseY != 0f)
            for (int z = 0; z < heights.GetLength(0); z++)
                for (int x = 0; x < heights.GetLength(1); x++)
                    heights[z, x] += baseY;
        return heights;
    }

    static WorldReliefGenerator CreateGenerator(Terrain center, TerrainData original, WorldReliefPreset preset, float waterLevel)
    {
        TerrainData data = center.terrainData;
        int res = original.heightmapResolution;
        float[,] normalized = original.GetHeights(0, 0, res, res);
        var meters = new float[res, res];
        for (int z = 0; z < res; z++)
            for (int x = 0; x < res; x++)
                meters[z, x] = normalized[z, x] * data.size.y;

        Vector3 origin = center.transform.position;
        var tileSize = new Vector2(data.size.x, data.size.z);
        var protectedAreas = new ProtectedAreaMap(WorldReliefGenerator.WorldArea(origin, tileSize));
        return new WorldReliefGenerator(preset, origin, tileSize, meters, protectedAreas, waterLevel);
    }

    static float[,] Slice(float[,] meters, int x0, int z0, int size, float heightScale)
    {
        var slice = new float[size, size];
        for (int z = 0; z < size; z++)
            for (int x = 0; x < size; x++)
                slice[z, x] = Mathf.Clamp01(meters[z0 + z, x0 + x] / heightScale);
        return slice;
    }

    /// <summary>
    /// Ground textures from slope and altitude. On the center tile the existing
    /// painting is kept and only rock is blended in on new steep slopes.
    /// </summary>
    static void PaintBySlope(Terrain tile, bool keepExisting)
    {
        TerrainData data = tile.terrainData;
        int res = data.alphamapResolution, layers = data.alphamapLayers;
        if (layers <= LayerHeather) return; // layer list not set up as expected: leave the painting alone
        float[,,] maps = keepExisting ? data.GetAlphamaps(0, 0, res, res) : new float[res, res, layers];

        for (int z = 0; z < res; z++)
            for (int x = 0; x < res; x++)
            {
                float u = x / (float)(res - 1), v = z / (float)(res - 1);
                float slope = data.GetSteepness(u, v);
                float height = data.GetInterpolatedHeight(u, v);
                float rock = Mathf.Clamp01((slope - 28f) / 12f);
                float highRock = Mathf.Clamp01((height - 160f) / 60f);

                if (keepExisting)
                {
                    if (rock <= 0f) continue;
                    for (int l = 0; l < layers; l++) maps[z, x, l] *= 1f - rock;
                    maps[z, x, LayerRock] += rock;
                    continue;
                }

                float heather = Mathf.Clamp01((height - 25f) / 40f) * (1f - rock);
                float lush = Mathf.PerlinNoise(u * 12f, v * 12f) * (1f - rock) * (1f - heather);
                maps[z, x, LayerRock] = rock * (1f - highRock);
                maps[z, x, LayerRockC] = rock * highRock;
                maps[z, x, LayerHeather] = heather;
                maps[z, x, LayerGrassB] = lush * 0.6f;
                maps[z, x, LayerGrassDry] = Mathf.Max(0f, 1f - rock - heather - lush * 0.6f);
            }
        data.SetAlphamaps(0, 0, maps);
    }

    /// <summary>The water plane covers the 3x3 world so lakes and rivers fill everywhere.</summary>
    static void EnlargeWater(Terrain center)
    {
        GameObject water = GameObject.Find(WaterObjectName);
        Renderer r = water != null ? water.GetComponent<Renderer>() : null;
        if (r == null) { Debug.LogWarning($"[Terrain] {WaterObjectName} not found: water plane not enlarged."); return; }

        Vector3 size = center.terrainData.size;
        float needed = Mathf.Max(size.x, size.z) * WorldReliefGenerator.TilesPerSide + 200f;
        float current = Mathf.Max(r.bounds.size.x, r.bounds.size.z);
        Undo.RecordObject(water.transform, "Enlarge water");
        if (current < needed)
        {
            Vector3 s = water.transform.localScale;
            float factor = needed / current;
            water.transform.localScale = new Vector3(s.x * factor, s.y, s.z * factor);
        }
        Vector3 worldCenter = center.transform.position + new Vector3(size.x * 0.5f, 0f, size.z * 0.5f);
        Vector3 offset = water.transform.position - r.bounds.center;
        water.transform.position = new Vector3(worldCenter.x + offset.x, water.transform.position.y, worldCenter.z + offset.z);
    }

    public static float FindWaterLevel()
    {
        GameObject water = GameObject.Find(WaterObjectName);
        Renderer r = water != null ? water.GetComponent<Renderer>() : null;
        return r != null ? r.bounds.center.y : DefaultWaterLevel;
    }

    public static Terrain FindCenterTerrain()
    {
        foreach (Terrain t in Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None))
            if (AssetDatabase.GetAssetPath(t.terrainData) == CenterDataPath) return t;
        Debug.LogError($"[Terrain] No terrain using {CenterDataPath} in the open scene.");
        return null;
    }

    static TerrainData LoadOrCreateOriginal(Terrain center)
    {
        if (center == null) return null;
        var original = AssetDatabase.LoadAssetAtPath<TerrainData>(OriginalDataPath);
        if (original != null) return original;
        if (!AssetDatabase.CopyAsset(CenterDataPath, OriginalDataPath))
        {
            Debug.LogError($"[Terrain] Could not save the original heights to {OriginalDataPath}.");
            return null;
        }
        return AssetDatabase.LoadAssetAtPath<TerrainData>(OriginalDataPath);
    }
}
