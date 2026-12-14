using System.Collections.Generic;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// Picks the fauna groups: hunters (T-rex alone, raptor packs) only in the
    /// wild, far from villages and the central island; brachiosaurus herds on
    /// lake / river shores, possibly near villages but never in them.
    /// </summary>
    public static class FaunaSiteFinder
    {
        const float CandidateStep = 30f;
        const float MinWaterDistance = 12f;    // herds stand on the shore, not in the water
        const int MemberAttempts = 10;

        struct Spot
        {
            public Vector3 Position;
            public float VillageDistance;      // to the nearest village center
            public float VillageEdgeDistance;  // to the nearest village footprint edge
            public float WaterDistance;
            public float ContentDistance;
        }

        public static void Find(PlanningContext ctx, WorldPopulationPlan plan, System.Random rng)
        {
            WorldPopulationSettings s = ctx.Settings;
            List<Spot> spots = CollectSpots(ctx, plan.Villages);
            WorldPopulationPlanner.Shuffle(spots, rng);

            var hunterSpots = spots.FindAll(p => p.ContentDistance >= s.hunterMinDistanceFromContent
                                              && p.VillageDistance >= s.hunterMinDistanceFromVillages);

            PickGroups(ctx, plan, rng, hunterSpots, FaunaSpecies.TRex, s.trexCount, new Vector2Int(1, 1), 0f, s.trexRoamRadius, HunterHabitat);
            PickGroups(ctx, plan, rng, hunterSpots, FaunaSpecies.Velociraptor, s.raptorPacks, s.raptorPackSize, s.raptorPackSpread, s.raptorRoamRadius, HunterHabitat);

            // Herds: shore first, then farther from the water if the world has too few shores.
            int herdsWanted = s.brachioHerds;
            foreach (float waterReach in new[] { s.grazerMaxDistanceToWater, s.grazerMaxDistanceToWater * 3f, float.MaxValue })
            {
                int missing = herdsWanted - Count(plan, FaunaSpecies.Brachiosaurus);
                if (missing <= 0) break;
                float reach = waterReach;
                var grazerSpots = spots.FindAll(p => p.ContentDistance >= s.grazerMinDistanceFromContent
                                                  && p.VillageEdgeDistance >= s.grazerMinDistanceFromBuildings
                                                  && p.WaterDistance >= MinWaterDistance
                                                  && p.WaterDistance <= reach);
                int before = Count(plan, FaunaSpecies.Brachiosaurus);
                PickGroups(ctx, plan, rng, grazerSpots, FaunaSpecies.Brachiosaurus, missing, s.brachioHerdSize, s.brachioHerdSpread, s.brachioRoamRadius, GrazerHabitat);
                if (reach != s.grazerMaxDistanceToWater && Count(plan, FaunaSpecies.Brachiosaurus) > before)
                    plan.Warnings.Add($"Some brachiosaurus herds are farther than {s.grazerMaxDistanceToWater:0} m from the water (not enough shores).");
            }

            Check(plan, FaunaSpecies.TRex, s.trexCount);
            Check(plan, FaunaSpecies.Velociraptor, s.raptorPacks);
            Check(plan, FaunaSpecies.Brachiosaurus, s.brachioHerds);
        }

        static List<Spot> CollectSpots(PlanningContext ctx, List<VillagePlan> villages)
        {
            var spots = new List<Spot>();
            Rect area = ctx.Field.Area;
            for (float z = area.yMin + 20f; z <= area.yMax - 20f; z += CandidateStep)
                for (float x = area.xMin + 20f; x <= area.xMax - 20f; x += CandidateStep)
                {
                    if (!ctx.IsWalkable(x, z, ctx.Settings.maxCreatureSlope)) continue;
                    var spot = new Spot
                    {
                        Position = new Vector3(x, ctx.Field.Height(x, z), z),
                        VillageDistance = float.MaxValue,
                        VillageEdgeDistance = float.MaxValue,
                        WaterDistance = ctx.Water.DistanceAt(x, z),
                        ContentDistance = ctx.Protected.DistanceAt(x, z),
                    };
                    foreach (VillagePlan v in villages)
                    {
                        float d = VillageSiteFinder.FlatDistance(spot.Position, v.Center);
                        spot.VillageDistance = Mathf.Min(spot.VillageDistance, d);
                        spot.VillageEdgeDistance = Mathf.Min(spot.VillageEdgeDistance, d - v.FootprintRadius);
                    }
                    spots.Add(spot);
                }
            return spots;
        }

        delegate string HabitatLabel(Spot spot);

        static string HunterHabitat(Spot p) =>
            $"wild ({(p.VillageDistance == float.MaxValue ? "no village" : p.VillageDistance.ToString("0") + " m from a village")}, {p.ContentDistance:0} m from the island)";

        static string GrazerHabitat(Spot p) =>
            $"water at {(p.WaterDistance > 1e6f ? "-" : p.WaterDistance.ToString("0"))} m, {(p.VillageEdgeDistance == float.MaxValue ? "no village" : p.VillageEdgeDistance.ToString("0") + " m from village edge")}";

        static void PickGroups(PlanningContext ctx, WorldPopulationPlan plan, System.Random rng, List<Spot> spots,
                               FaunaSpecies species, int count, Vector2Int size, float spread, float roam, HabitatLabel habitat)
        {
            WorldPopulationSettings s = ctx.Settings;
            bool hunter = species != FaunaSpecies.Brachiosaurus;
            int placed = 0;
            foreach (Spot spot in spots)
            {
                if (placed >= count) break;
                if (!FarEnough(spot.Position, plan.Fauna, hunter, s)) continue;

                var group = new FaunaGroupPlan { Species = species, Center = spot.Position, RoamRadius = roam, Habitat = habitat(spot) };
                int members = WorldPopulationPlanner.Range(rng, size);
                for (int i = 0; i < members; i++) group.Members.Add(MemberPosition(ctx, rng, spot.Position, spread, i));
                plan.Fauna.Add(group);
                placed++;
            }
        }

        static bool FarEnough(Vector3 p, List<FaunaGroupPlan> groups, bool hunter, WorldPopulationSettings s)
        {
            foreach (FaunaGroupPlan g in groups)
            {
                float d = VillageSiteFinder.FlatDistance(p, g.Center);
                float min = s.anyGroupSpacing;
                if (g.IsHunter == hunter) min = Mathf.Max(min, hunter ? s.hunterGroupSpacing : s.grazerGroupSpacing);
                if (d < min) return false;
            }
            return true;
        }

        static Vector3 MemberPosition(PlanningContext ctx, System.Random rng, Vector3 center, float spread, int index)
        {
            if (index == 0 || spread <= 0f) return center;
            for (int attempt = 0; attempt < MemberAttempts; attempt++)
            {
                float a = WorldPopulationPlanner.Range(rng, 0f, Mathf.PI * 2f);
                float r = WorldPopulationPlanner.Range(rng, spread * 0.4f, spread);
                float x = center.x + Mathf.Cos(a) * r, z = center.z + Mathf.Sin(a) * r;
                if (ctx.IsWalkable(x, z, ctx.Settings.maxCreatureSlope)) return new Vector3(x, ctx.Field.Height(x, z), z);
            }
            float fx = center.x + index * 2.5f;
            return new Vector3(fx, ctx.Field.Height(fx, center.z), center.z);
        }

        static int Count(WorldPopulationPlan plan, FaunaSpecies species)
        {
            int n = 0;
            foreach (FaunaGroupPlan g in plan.Fauna) if (g.Species == species) n++;
            return n;
        }

        static void Check(WorldPopulationPlan plan, FaunaSpecies species, int wanted)
        {
            int n = Count(plan, species);
            if (n < wanted) plan.Warnings.Add($"Only {n}/{wanted} {species} group(s) placed: not enough valid wild ground.");
        }
    }
}
