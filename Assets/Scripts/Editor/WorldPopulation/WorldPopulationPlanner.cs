using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>Read-only view of the world shared by the site finders.</summary>
    public class PlanningContext
    {
        public WorldPopulationSettings Settings;
        public IWorldHeightField Field;
        public float WaterLevel;
        public ProtectedAreaMap Protected;
        public WaterProximityMap Water;
        public bool HasCenterTile;
        public Rect CenterTile;

        /// <summary>Ground where a creature can stand: inside the world, dry, not too steep.</summary>
        public bool IsWalkable(float x, float z, float maxSlope)
        {
            return Field.Contains(x, z)
                && Field.Height(x, z) >= WaterLevel + 0.5f
                && Field.Steepness(x, z) <= maxSlope;
        }
    }

    /// <summary>
    /// Builds a <see cref="WorldPopulationPlan"/> (villages, then fauna that depends
    /// on them) from a ground description. Never modifies the scene.
    /// </summary>
    public static class WorldPopulationPlanner
    {
        /// <param name="includePaths">Dry runs plan the paths too; Populate routes them later, around the built villages.</param>
        public static WorldPopulationPlan Build(WorldPopulationSettings settings, IWorldHeightField field, string source, bool includePaths)
        {
            float waterLevel = WorldReliefMenu.FindWaterLevel();
            var ctx = new PlanningContext
            {
                Settings = settings,
                Field = field,
                WaterLevel = waterLevel,
                Protected = new ProtectedAreaMap(field.Area),
                Water = new WaterProximityMap(field, waterLevel),
            };
            Terrain center = WorldReliefMenu.FindCenterTerrain();
            if (center != null)
            {
                ctx.HasCenterTile = true;
                ctx.CenterTile = SceneTerrainHeightField.TileRect(center);
            }

            var plan = new WorldPopulationPlan { Source = source, Area = field.Area, WaterLevel = waterLevel, Seed = settings.seed };
            if (ctx.Water.WaterCellCount == 0) plan.Warnings.Add("No ground below the water plane: no lake/river, herds placed anywhere.");

            VillageSiteFinder.Find(ctx, plan, new System.Random(settings.seed));
            FaunaSiteFinder.Find(ctx, plan, new System.Random(settings.seed ^ 0x5F3759));
            if (includePaths && settings.buildPaths)
                plan.Paths = PathNetworkPlanner.Build(settings, field, waterLevel, plan.Villages, plan.Warnings);
            return plan;
        }

        /// <summary>Fisher-Yates shuffle, deterministic for a given generator.</summary>
        public static void Shuffle<T>(System.Collections.Generic.IList<T> list, System.Random rng)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                T tmp = list[i]; list[i] = list[j]; list[j] = tmp;
            }
        }

        public static float Range(System.Random rng, float min, float max) => min + (float)rng.NextDouble() * (max - min);

        /// <summary>Inclusive integer range.</summary>
        public static int Range(System.Random rng, Vector2Int range) => rng.Next(Mathf.Min(range.x, range.y), Mathf.Max(range.x, range.y) + 1);
    }
}
