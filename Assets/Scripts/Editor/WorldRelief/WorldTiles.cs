using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// The 3x3 grid of terrain tiles around the center (existing) terrain. Missing
/// neighbours are created in the scene from the unused TerrainData_* assets in
/// Assets/Terrain, with the same size, layers and render settings as the center.
/// </summary>
public static class WorldTiles
{
    const string TerrainFolder = "Assets/Terrain";
    const string SpareDataPrefix = "TerrainData_";

    /// <summary>tiles[x, z], x and z in 0..2; [1, 1] is the center.</summary>
    public static Terrain[,] EnsureTiles(Terrain center)
    {
        int n = WorldReliefGenerator.TilesPerSide;
        var tiles = new Terrain[n, n];
        Vector3 size = center.terrainData.size;
        Terrain[] existing = Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None);
        Queue<TerrainData> spare = SpareData(existing);

        for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                Vector3 position = center.transform.position + new Vector3((x - 1) * size.x, 0f, (z - 1) * size.z);
                Terrain tile = FindAt(existing, position) ?? CreateTile(center, position, x, z, spare);
                tiles[x, z] = tile;
            }
        return tiles;
    }

    public static void ConnectNeighbours(Terrain[,] tiles)
    {
        int n = tiles.GetLength(0);
        for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
                tiles[x, z].SetNeighbors(
                    x > 0 ? tiles[x - 1, z] : null,
                    z < n - 1 ? tiles[x, z + 1] : null,
                    x < n - 1 ? tiles[x + 1, z] : null,
                    z > 0 ? tiles[x, z - 1] : null);
    }

    static Terrain FindAt(Terrain[] terrains, Vector3 position)
    {
        foreach (Terrain t in terrains)
            if ((t.transform.position - position).sqrMagnitude < 1f) return t;
        return null;
    }

    static Queue<TerrainData> SpareData(Terrain[] usedBy)
    {
        var used = new HashSet<TerrainData>();
        foreach (Terrain t in usedBy) used.Add(t.terrainData);

        var spare = new Queue<TerrainData>();
        foreach (string guid in AssetDatabase.FindAssets("t:TerrainData", new[] { TerrainFolder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (!System.IO.Path.GetFileName(path).StartsWith(SpareDataPrefix)) continue;
            var data = AssetDatabase.LoadAssetAtPath<TerrainData>(path);
            if (data != null && !used.Contains(data)) spare.Enqueue(data);
        }
        return spare;
    }

    static Terrain CreateTile(Terrain center, Vector3 position, int x, int z, Queue<TerrainData> spare)
    {
        TerrainData data = spare.Count > 0 ? spare.Dequeue() : CreateData(center, x, z);
        PrepareData(data, center.terrainData);

        GameObject go = Terrain.CreateTerrainGameObject(data);
        go.name = $"Terrain_{x - 1}_{z - 1}";
        go.layer = center.gameObject.layer;
        go.tag = center.gameObject.tag;
        go.transform.SetParent(center.transform.parent, false);
        go.transform.position = position;
        GameObjectUtility.SetStaticEditorFlags(go, GameObjectUtility.GetStaticEditorFlags(center.gameObject));

        Terrain tile = go.GetComponent<Terrain>();
        tile.materialTemplate = center.materialTemplate;
        tile.heightmapPixelError = center.heightmapPixelError;
        tile.basemapDistance = center.basemapDistance;
        tile.drawInstanced = center.drawInstanced;
        tile.shadowCastingMode = center.shadowCastingMode;
        tile.detailObjectDistance = center.detailObjectDistance;
        tile.treeDistance = center.treeDistance;
        tile.groupingID = center.groupingID;
        tile.allowAutoConnect = center.allowAutoConnect;

        Undo.RegisterCreatedObjectUndo(go, "Create terrain tile");
        return tile;
    }

    static TerrainData CreateData(Terrain center, int x, int z)
    {
        var data = new TerrainData();
        string path = AssetDatabase.GenerateUniqueAssetPath($"{TerrainFolder}/{SpareDataPrefix}Tile_{x - 1}_{z - 1}.asset");
        AssetDatabase.CreateAsset(data, path);
        return data;
    }

    /// <summary>Same resolution, size and ground layers as the center tile.</summary>
    static void PrepareData(TerrainData data, TerrainData center)
    {
        data.heightmapResolution = center.heightmapResolution;
        data.alphamapResolution = center.alphamapResolution;
        data.baseMapResolution = center.baseMapResolution;
        data.size = center.size;
        data.terrainLayers = center.terrainLayers;
        EditorUtility.SetDirty(data);
    }
}
