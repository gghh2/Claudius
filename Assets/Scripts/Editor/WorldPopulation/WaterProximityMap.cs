using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// Distance (m) from any point to the nearest water (ground below the water
    /// plane: lakes, rivers, sea), on a coarse grid. Outside the world counts as dry.
    /// </summary>
    public class WaterProximityMap
    {
        const float CellSize = 16f;
        readonly Vector2 min;
        readonly int width, height;
        readonly float[] distance;

        public int WaterCellCount { get; private set; }

        public WaterProximityMap(IWorldHeightField field, float waterLevel)
        {
            Rect area = field.Area;
            min = area.min;
            width = Mathf.CeilToInt(area.width / CellSize) + 1;
            height = Mathf.CeilToInt(area.height / CellSize) + 1;
            distance = new float[width * height];

            for (int z = 0; z < height; z++)
                for (int x = 0; x < width; x++)
                {
                    float wx = Mathf.Min(min.x + x * CellSize, area.xMax), wz = Mathf.Min(min.y + z * CellSize, area.yMax);
                    bool water = field.Contains(wx, wz) && field.Height(wx, wz) < waterLevel;
                    distance[z * width + x] = water ? 0f : float.MaxValue;
                    if (water) WaterCellCount++;
                }
            ChamferDistance.Transform(distance, width, height, CellSize);
        }

        public float DistanceAt(float x, float z) => ChamferDistance.Sample(distance, width, height, min, CellSize, x, z);
    }
}
