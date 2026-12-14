using System.Collections.Generic;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>Ground of the world, wherever it comes from (scene terrains or an in-memory preview).</summary>
    public interface IWorldHeightField
    {
        /// <summary>World rectangle (x, z) covered.</summary>
        Rect Area { get; }
        bool Contains(float x, float z);
        /// <summary>World height (m) of the ground. Very low outside the area.</summary>
        float Height(float x, float z);
        /// <summary>Ground slope in degrees.</summary>
        float Steepness(float x, float z);
    }

    /// <summary>The terrains actually present in the open scene (any number of tiles).</summary>
    public class SceneTerrainHeightField : IWorldHeightField
    {
        const float Outside = -10000f;
        readonly List<Terrain> terrains;

        public Rect Area { get; private set; }
        public IReadOnlyList<Terrain> Terrains => terrains;

        public SceneTerrainHeightField(IEnumerable<Terrain> sceneTerrains)
        {
            terrains = new List<Terrain>(sceneTerrains);
            bool first = true;
            Rect area = default(Rect);
            foreach (Terrain t in terrains)
            {
                Rect r = TileRect(t);
                if (first) { area = r; first = false; continue; }
                area = Rect.MinMaxRect(Mathf.Min(area.xMin, r.xMin), Mathf.Min(area.yMin, r.yMin),
                                       Mathf.Max(area.xMax, r.xMax), Mathf.Max(area.yMax, r.yMax));
            }
            Area = area;
        }

        public static SceneTerrainHeightField FromOpenScene()
        {
            return new SceneTerrainHeightField(Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None));
        }

        public static Rect TileRect(Terrain t)
        {
            Vector3 p = t.transform.position, s = t.terrainData.size;
            return new Rect(p.x, p.z, s.x, s.z);
        }

        public Terrain TerrainAt(float x, float z)
        {
            foreach (Terrain t in terrains)
            {
                Rect r = TileRect(t);
                if (x >= r.xMin && x <= r.xMax && z >= r.yMin && z <= r.yMax) return t;
            }
            return null;
        }

        public bool Contains(float x, float z) => TerrainAt(x, z) != null;

        public float Height(float x, float z)
        {
            Terrain t = TerrainAt(x, z);
            if (t == null) return Outside;
            return t.SampleHeight(new Vector3(x, 0f, z)) + t.transform.position.y;
        }

        public float Steepness(float x, float z)
        {
            Terrain t = TerrainAt(x, z);
            if (t == null) return 90f;
            Rect r = TileRect(t);
            return t.terrainData.GetSteepness((x - r.xMin) / r.width, (z - r.yMin) / r.height);
        }
    }

    /// <summary>A heights grid [z, x] (world y, m) evenly covering a rectangle: relief previews.</summary>
    public class GridHeightField : IWorldHeightField
    {
        const float Outside = -10000f;
        readonly float[,] heights;
        readonly int nx, nz;
        readonly float cellX, cellZ;

        public Rect Area { get; private set; }

        public GridHeightField(float[,] heights, Rect area)
        {
            this.heights = heights;
            nz = heights.GetLength(0);
            nx = heights.GetLength(1);
            Area = area;
            cellX = area.width / (nx - 1);
            cellZ = area.height / (nz - 1);
        }

        public bool Contains(float x, float z) => Area.Contains(new Vector2(x, z));

        public float Height(float x, float z)
        {
            if (!Contains(x, z)) return Outside;
            float gx = Mathf.Clamp((x - Area.xMin) / cellX, 0f, nx - 1.001f);
            float gz = Mathf.Clamp((z - Area.yMin) / cellZ, 0f, nz - 1.001f);
            int ix = (int)gx, iz = (int)gz;
            float fx = gx - ix, fz = gz - iz;
            float a = Mathf.Lerp(heights[iz, ix], heights[iz, ix + 1], fx);
            float b = Mathf.Lerp(heights[iz + 1, ix], heights[iz + 1, ix + 1], fx);
            return Mathf.Lerp(a, b, fz);
        }

        public float Steepness(float x, float z)
        {
            float dx = (Height(x + cellX, z) - Height(x - cellX, z)) / (2f * cellX);
            float dz = (Height(x, z + cellZ) - Height(x, z - cellZ)) / (2f * cellZ);
            return Mathf.Atan(Mathf.Sqrt(dx * dx + dz * dz)) * Mathf.Rad2Deg;
        }
    }
}
