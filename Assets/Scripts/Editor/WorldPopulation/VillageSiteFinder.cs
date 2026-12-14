using System.Collections.Generic;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// Picks the village sites: gentle, dry footprints far from the central island,
    /// preferably on lake / river shores and valley floors, well spread out.
    /// </summary>
    public static class VillageSiteFinder
    {
        const float ValleyRingRadius = 250f;   // surroundings compared with the site to detect a valley
        const float ShoreReach = 250f;         // water closer than footprint + this adds to the score
        const float ShoreDistance = 120f;      // water closer than footprint + this: "shore" village
        const float ShoreMaxHeight = 30f;      // above water: full shore bonus up to half of it, none beyond 1.5x

        public static void Find(PlanningContext ctx, WorldPopulationPlan plan, System.Random rng)
        {
            WorldPopulationSettings s = ctx.Settings;
            float radius = VillageLayout.FootprintRadius(Mathf.Max(s.buildingsPerVillage.x, s.buildingsPerVillage.y), s);
            float margin = radius + s.flattenBlendWidth;
            Rect area = ctx.Field.Area;

            // Drawn first: count and names do not depend on the terrain.
            int wanted = WorldPopulationPlanner.Range(rng, s.villageCount);
            var names = new List<string>(s.villageNames);
            WorldPopulationPlanner.Shuffle(names, rng);

            var candidates = new List<VillagePlan>();
            for (float z = area.yMin + margin; z <= area.yMax - margin; z += s.candidateStep)
                for (float x = area.xMin + margin; x <= area.xMax - margin; x += s.candidateStep)
                {
                    if (s.outerTilesOnly && ctx.HasCenterTile && ctx.CenterTile.Contains(new Vector2(x, z))) continue;
                    if (ctx.Protected.DistanceAt(x, z) < s.villageMinDistanceFromContent + radius) continue;
                    VillagePlan site = Evaluate(ctx, x, z, radius);
                    if (site == null) continue;
                    site.Score += (float)rng.NextDouble() * 0.15f; // breaks ties between near-identical spots
                    candidates.Add(site);
                }
            candidates.Sort((a, b) => b.Score.CompareTo(a.Score));

            foreach (VillagePlan site in candidates)
            {
                if (plan.Villages.Count >= wanted) break;
                if (TooClose(site, plan.Villages, s.villageMinSpacing)) continue;
                Finish(site, plan.Villages.Count, names, ctx, rng);
                plan.Villages.Add(site);
            }

            if (plan.Villages.Count < wanted)
                plan.Warnings.Add($"Only {plan.Villages.Count}/{wanted} village sites found ({candidates.Count} valid spots before spacing)" +
                                  (s.outerTilesOnly ? "; villages are limited to the outer tiles (are they in the scene?)." : "."));
        }

        /// <summary>Null when the footprint is too steep or touches the water.</summary>
        static VillagePlan Evaluate(PlanningContext ctx, float x, float z, float radius)
        {
            WorldPopulationSettings s = ctx.Settings;
            var heights = new List<float>(25) { ctx.Field.Height(x, z) };
            if (!SampleRing(ctx.Field, x, z, radius * 0.5f, 8, heights)) return null;
            if (!SampleRing(ctx.Field, x, z, radius, 16, heights)) return null;

            float min = float.MaxValue, max = float.MinValue;
            foreach (float h in heights) { min = Mathf.Min(min, h); max = Mathf.Max(max, h); }
            if (min < ctx.WaterLevel + s.minHeightAboveWater) return null;
            if (max > ctx.WaterLevel + s.maxVillageAltitude) return null;   // no village on the summits
            float slope = Mathf.Atan((max - min) / (2f * radius)) * Mathf.Rad2Deg;
            if (slope > s.maxVillageSlope) return null;

            heights.Sort();
            float median = heights[heights.Count / 2];

            var ring = new List<float>(12);
            SampleRing(ctx.Field, x, z, ValleyRingRadius, 12, ring);
            float ringMean = median;
            if (ring.Count > 0) { ringMean = 0f; foreach (float h in ring) ringMean += h; ringMean /= ring.Count; }

            float waterDistance = ctx.Water.DistanceAt(x, z);
            float flatness = 1f - slope / s.maxVillageSlope;
            // Water at the foot of a cliff does not make a shore village.
            float shoreAccess = Mathf.Clamp01(1f - (median - ctx.WaterLevel - ShoreMaxHeight * 0.5f) / ShoreMaxHeight);
            float shore = Mathf.Clamp01(1f - (waterDistance - radius) / ShoreReach) * shoreAccess;
            float valley = Mathf.Clamp01((ringMean - median) / 40f);
            float lowland = 1f - Mathf.Clamp01((median - ctx.WaterLevel) / 120f);

            return new VillagePlan
            {
                Center = new Vector3(x, median, z),
                SlopeDegrees = slope,
                WaterDistance = waterDistance,
                NearWater = waterDistance < radius + ShoreDistance && shoreAccess > 0.5f,
                InValley = valley > 0.3f,
                Score = 1f * flatness + 1.2f * shore + 0.8f * valley + 0.5f * lowland,
            };
        }

        /// <summary>Adds the heights of count points on a circle. False if one of them is outside the world.</summary>
        static bool SampleRing(IWorldHeightField field, float x, float z, float r, int count, List<float> into)
        {
            bool allInside = true;
            for (int i = 0; i < count; i++)
            {
                float a = i * Mathf.PI * 2f / count;
                float px = x + Mathf.Cos(a) * r, pz = z + Mathf.Sin(a) * r;
                if (!field.Contains(px, pz)) { allInside = false; continue; }
                into.Add(field.Height(px, pz));
            }
            return allInside;
        }

        static bool TooClose(VillagePlan site, List<VillagePlan> chosen, float spacing)
        {
            foreach (VillagePlan v in chosen)
                if (FlatDistance(site.Center, v.Center) < spacing) return true;
            return false;
        }

        static void Finish(VillagePlan site, int index, List<string> names, PlanningContext ctx, System.Random rng)
        {
            WorldPopulationSettings s = ctx.Settings;
            site.Index = index;
            site.Name = index < names.Count ? names[index] : "Colonie " + (index + 1);
            site.BuildingCount = WorldPopulationPlanner.Range(rng, s.buildingsPerVillage);
            site.RingRadius = VillageLayout.RingRadius(site.BuildingCount, s);
            site.FootprintRadius = VillageLayout.FootprintRadius(site.BuildingCount, s);
            site.TargetHeight = Mathf.Max(site.Center.y, ctx.WaterLevel + s.minHeightAboveWater + 0.5f);
            site.ZoneType = s.zoneTypes.Count > 0 ? s.zoneTypes[index % s.zoneTypes.Count] : QuestZoneType.Residential;
        }

        public static float FlatDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }
    }
}
