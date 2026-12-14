using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Tools/Claudius/Terrain: "Relief - Add Mountain Detail" runs MountainDetail on the 3x3
/// tiles (one shared grid, so borders match). Before the first run the current heights of
/// every tile are saved as small height-only TerrainData assets in BackupFolder; "Restore
/// Heights Before Mountain Detail" puts them back. Running the pass again starts from that
/// backup (it never stacks on itself).
///
/// Afterwards the ground, the vegetation and the rocks no longer fit the new slopes: run
/// Tools/Claudius/Vegetation/Clear + Generate (all terrains), then save the scene.
/// </summary>
public static class MountainDetailMenu
{
    const string BackupFolder = "Assets/Terrain/Backup_BeforeMountainDetail";

    [MenuItem("Tools/Claudius/Terrain/Relief - Add Mountain Detail", priority = 40)]
    static void ApplyMenu() => Apply(MountainDetailSettings.Default);

    [MenuItem("Tools/Claudius/Terrain/Relief - Restore Heights Before Mountain Detail", priority = 41)]
    static void RestoreMenu() => Restore();

    public static string Apply(MountainDetailSettings settings)
    {
        if (Application.isPlaying) return Log("[Terrain] Leave Play mode first.", true);
        Terrain center = WorldReliefMenu.FindCenterTerrain();
        if (center == null) return Log("[Terrain] Center terrain missing.", true);

        Terrain[,] tiles = WorldTiles.EnsureTiles(center);
        int tilesPerSide = tiles.GetLength(0);
        int res = center.terrainData.heightmapResolution;
        int cells = res - 1;
        Vector3 size = center.terrainData.size;
        foreach (Terrain t in tiles)
            if (t.terrainData.heightmapResolution != res || t.terrainData.size != size)
                return Log("[Terrain] Tiles differ in resolution or size: mountain detail not applied.", true);

        bool hadBackup = Directory.Exists(BackupFolder);
        if (!hadBackup) Backup(tiles);

        // World grid (m), always from the backup: re-running replaces the previous pass.
        int n = cells * tilesPerSide + 1;
        var heights = new float[n, n];
        for (int tz = 0; tz < tilesPerSide; tz++)
            for (int tx = 0; tx < tilesPerSide; tx++)
            {
                Terrain tile = tiles[tx, tz];
                TerrainData source = LoadBackup(tile) ?? tile.terrainData;
                float[,] tileHeights = source.GetHeights(0, 0, res, res);
                float baseY = tile.transform.position.y;
                for (int z = 0; z < res; z++)
                    for (int x = 0; x < res; x++)
                        heights[tz * cells + z, tx * cells + x] = tileHeights[z, x] * size.y + baseY;
            }

        Vector3 o = tiles[0, 0].transform.position;
        var area = new Rect(o.x, o.z, size.x * tilesPerSide, size.z * tilesPerSide);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var detail = new MountainDetail(settings, new Vector2(o.x, o.z), size.x / cells, WorldReliefMenu.FindWaterLevel());
        float[,] result = detail.Apply(heights, new ProtectedAreaMap(area));

        for (int tz = 0; tz < tilesPerSide; tz++)
            for (int tx = 0; tx < tilesPerSide; tx++)
            {
                Terrain tile = tiles[tx, tz];
                float baseY = tile.transform.position.y;
                var slice = new float[res, res];
                for (int z = 0; z < res; z++)
                    for (int x = 0; x < res; x++)
                        slice[z, x] = Mathf.Clamp01((result[tz * cells + z, tx * cells + x] - baseY) / size.y);
                Undo.RegisterCompleteObjectUndo(tile.terrainData, "Add mountain detail");
                tile.terrainData.SetHeights(0, 0, slice);
                EditorUtility.SetDirty(tile.terrainData);
            }

        WorldTiles.ConnectNeighbours(tiles);
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(center.gameObject.scene);
        return Log(string.Format(
            "[Terrain] Mountain detail applied in {0:0.0} s on {1:0}% of the world (up to +{2:0.0} m / -{3:0.0} m). {4}" +
            " Now run Tools/Claudius/Vegetation/Clear + Generate (all terrains), then save the scene.",
            watch.ElapsedMilliseconds / 1000f, detail.Coverage * 100f, detail.MaxRaise, detail.MaxCut,
            hadBackup ? "Started from the existing backup." : "Heights backed up to " + BackupFolder + "."), false);
    }

    public static string Restore()
    {
        if (Application.isPlaying) return Log("[Terrain] Leave Play mode first.", true);
        if (!Directory.Exists(BackupFolder)) return Log("[Terrain] No backup in " + BackupFolder + ".", true);
        Terrain center = WorldReliefMenu.FindCenterTerrain();
        if (center == null) return Log("[Terrain] Center terrain missing.", true);

        int restored = 0;
        foreach (Terrain tile in WorldTiles.EnsureTiles(center))
        {
            TerrainData backup = LoadBackup(tile);
            if (backup == null) continue;
            int res = backup.heightmapResolution;
            Undo.RegisterCompleteObjectUndo(tile.terrainData, "Restore heights before mountain detail");
            tile.terrainData.SetHeights(0, 0, backup.GetHeights(0, 0, res, res));
            EditorUtility.SetDirty(tile.terrainData);
            restored++;
        }
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(center.gameObject.scene);
        return Log("[Terrain] Heights restored on " + restored + " tile(s). Re-run the vegetation, then save the scene.", false);
    }

    /// <summary>Height-only copy of each tile (a few hundred KB each, not the splat / detail / tree data).</summary>
    static void Backup(Terrain[,] tiles)
    {
        Directory.CreateDirectory(BackupFolder);
        foreach (Terrain tile in tiles)
        {
            TerrainData source = tile.terrainData;
            int res = source.heightmapResolution;
            var copy = new TerrainData { heightmapResolution = res };
            copy.size = source.size;
            copy.SetHeights(0, 0, source.GetHeights(0, 0, res, res));
            AssetDatabase.CreateAsset(copy, BackupPath(tile));
        }
        AssetDatabase.SaveAssets();
    }

    static TerrainData LoadBackup(Terrain tile) => AssetDatabase.LoadAssetAtPath<TerrainData>(BackupPath(tile));

    // Keyed by the TerrainData asset (stable), not by the GameObject name.
    static string BackupPath(Terrain tile) =>
        BackupFolder + "/" + Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(tile.terrainData)) + "_Heights.asset";

    static string Log(string message, bool warning)
    {
        if (warning) Debug.LogWarning(message); else Debug.Log(message);
        return message;
    }
}
