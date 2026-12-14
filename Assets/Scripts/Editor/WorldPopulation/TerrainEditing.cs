using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// Shared helpers of the terrain steps (villages, paths): Undo snapshots once per
    /// tile and per Populate, map index rectangles covering a world rectangle, layers.
    /// </summary>
    public static class TerrainEditing
    {
        static readonly HashSet<TerrainData> recorded = new HashSet<TerrainData>();

        /// <summary>Call once per Populate, before the first terrain change.</summary>
        public static void BeginUndo() { recorded.Clear(); }

        /// <summary>Full snapshot (heights, trees, details, layers, splat textures) once per tile and per Populate.</summary>
        public static void RecordUndo(TerrainData data)
        {
            if (!recorded.Add(data)) return;
            var objects = new List<Object> { data };
            objects.AddRange(data.alphamapTextures);
            Undo.RegisterCompleteObjectUndo(objects.ToArray(), ScenePlacement.UndoName);
        }

        public static bool Overlaps(Terrain t, Rect world)
        {
            return SceneTerrainHeightField.TileRect(t).Overlaps(world);
        }

        public static Rect Square(Vector3 center, float r) => new Rect(center.x - r, center.z - r, 2f * r, 2f * r);

        /// <summary>
        /// Index rectangle of the samples of a map (resolution samples per side,
        /// cellsPerSide intervals across the tile) covering the world rectangle. False if none.
        /// </summary>
        public static bool Patch(Terrain t, Rect world, int resolution, int cellsPerSide, out RectInt cells)
        {
            cells = default(RectInt);
            if (!Overlaps(t, world)) return false;
            Rect rect = SceneTerrainHeightField.TileRect(t);
            int x0 = Mathf.Clamp(Mathf.FloorToInt((world.xMin - rect.xMin) / rect.width * cellsPerSide), 0, resolution - 1);
            int x1 = Mathf.Clamp(Mathf.CeilToInt((world.xMax - rect.xMin) / rect.width * cellsPerSide), 0, resolution - 1);
            int z0 = Mathf.Clamp(Mathf.FloorToInt((world.yMin - rect.yMin) / rect.height * cellsPerSide), 0, resolution - 1);
            int z1 = Mathf.Clamp(Mathf.CeilToInt((world.yMax - rect.yMin) / rect.height * cellsPerSide), 0, resolution - 1);
            if (x1 < x0 || z1 < z0) return false;
            cells = new RectInt(x0, z0, x1 - x0 + 1, z1 - z0 + 1);
            return true;
        }

        /// <summary>Index of the layer named layerName on this tile, -1 if absent.</summary>
        public static int LayerIndex(TerrainData data, string layerName)
        {
            if (string.IsNullOrEmpty(layerName)) return -1;
            TerrainLayer[] layers = data.terrainLayers;
            for (int i = 0; i < layers.Length; i++)
                if (layers[i] != null && layers[i].name == layerName) return i;
            return -1;
        }

        /// <summary>Index of layer on this tile; appended (Undo recorded) when missing. -1 if layer is null.</summary>
        public static int EnsureLayer(TerrainData data, TerrainLayer layer)
        {
            if (layer == null) return -1;
            int index = LayerIndex(data, layer.name);
            if (index >= 0) return index;
            RecordUndo(data);
            var layers = new List<TerrainLayer>(data.terrainLayers) { layer };
            data.terrainLayers = layers.ToArray();
            EditorUtility.SetDirty(data);
            return layers.Count - 1;
        }
    }
}
