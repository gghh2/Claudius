using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    public class VillagePlan
    {
        public int Index;
        public string Name;              // display-friendly ("Brumeval")
        public Vector3 Center;           // on the ground before flattening
        public int BuildingCount;
        public float RingRadius;         // buildings stand on this ring around the square
        public float FootprintRadius;    // flattened disc
        public float TargetHeight;       // ground height after flattening
        public QuestZoneType ZoneType;
        public float WaterDistance;
        public float SlopeDegrees;
        public bool NearWater;
        public bool InValley;
        public float Score;

        /// <summary>QuestZone.zoneName: snake_case data, formatted by TextFormatter for display.</summary>
        public string ZoneName => "village_" + Name.ToLowerInvariant().Replace(' ', '_');
        public string ObjectName => "Village_" + Name.Replace(' ', '_');
        public string ZoneObjectName => "Zone_Village_" + Name.Replace(' ', '_');

        public string Description =>
            "Village de colons " + (NearWater ? "installé au bord de l'eau" : InValley ? "niché au fond d'une vallée" : "établi sur un plateau") +
            " : " + BuildingCount + " bâtiments autour d'une petite place centrale.";
    }

    public enum FaunaSpecies { Velociraptor, TRex, Brachiosaurus }

    public class FaunaGroupPlan
    {
        public FaunaSpecies Species;
        public Vector3 Center;
        public List<Vector3> Members = new List<Vector3>();
        public float RoamRadius;
        public string Habitat;           // why this spot (for the report)

        public bool IsHunter => Species != FaunaSpecies.Brachiosaurus;
        public string GroupName(int index) =>
            (Species == FaunaSpecies.Velociraptor ? "RaptorPack_" : Species == FaunaSpecies.TRex ? "TRex_" : "BrachioHerd_") + (index + 1);
    }

    /// <summary>A place the path network links (village, island quest zone, shuttle...).</summary>
    public class PathNode
    {
        public string Name;
        public Vector3 Position;
    }

    public class PathPlan
    {
        public string From, To;
        public List<Vector3> Points = new List<Vector3>();   // smoothed centerline, world (y = smoothed ground)
        public float Length;
        public float WaterLength;                            // metres crossed under water (fords)
        public bool IsLoop;                                  // extra link beyond the spanning tree
    }

    /// <summary>Everything Populate World would create, computed without touching the scene.</summary>
    public class WorldPopulationPlan
    {
        public string Source;            // "scene terrains" / "Mountainous preview"
        public Rect Area;
        public float WaterLevel;
        public int Seed;
        public List<VillagePlan> Villages = new List<VillagePlan>();
        public List<FaunaGroupPlan> Fauna = new List<FaunaGroupPlan>();
        public List<PathPlan> Paths = new List<PathPlan>();
        public List<string> Warnings = new List<string>();

        public string Describe()
        {
            var sb = new StringBuilder();
            sb.AppendFormat("[WorldPop] Plan ({0}) seed={1}, area x[{2:0}..{3:0}] z[{4:0}..{5:0}], water={6:0.00} m\n",
                Source, Seed, Area.xMin, Area.xMax, Area.yMin, Area.yMax, WaterLevel);
            sb.AppendFormat("Villages: {0}\n", Villages.Count);
            foreach (VillagePlan v in Villages)
                sb.AppendFormat("  - {0} ({1}, {2}) at ({3:0}, {4:0}, {5:0}) : {6} buildings, footprint r={7:0} m, slope {8:0.0} deg, flatten to y={9:0.0}, water at {10:0} m{11}{12}\n",
                    v.Name, v.ZoneName, v.ZoneType, v.Center.x, v.Center.y, v.Center.z, v.BuildingCount, v.FootprintRadius,
                    v.SlopeDegrees, v.TargetHeight, v.WaterDistance, v.NearWater ? ", shore" : "", v.InValley ? ", valley" : "");

            sb.AppendFormat("Fauna groups: {0} ({1} creatures)\n", Fauna.Count, CreatureCount());
            for (int i = 0; i < Fauna.Count; i++)
            {
                FaunaGroupPlan g = Fauna[i];
                sb.AppendFormat("  - {0} x{1} at ({2:0}, {3:0}, {4:0}), roam {5:0} m, {6}\n",
                    g.Species, g.Members.Count, g.Center.x, g.Center.y, g.Center.z, g.RoamRadius, g.Habitat);
            }
            DescribePaths(sb);
            foreach (string w in Warnings) sb.AppendLine("  ! " + w);
            return sb.ToString();
        }

        public void DescribePaths(StringBuilder sb)
        {
            if (Paths.Count == 0) return;
            float total = 0f;
            foreach (PathPlan p in Paths) total += p.Length;
            sb.AppendFormat("Paths: {0} ({1:0.0} km)\n", Paths.Count, total / 1000f);
            foreach (PathPlan p in Paths)
                sb.AppendFormat("  - {0} <-> {1} : {2:0} m{3}{4}\n", p.From, p.To, p.Length,
                    p.IsLoop ? ", loop" : "", p.WaterLength > 0f ? ", ford ~" + p.WaterLength.ToString("0") + " m" : "");
        }

        public int CreatureCount()
        {
            int n = 0;
            foreach (FaunaGroupPlan g in Fauna) n += g.Members.Count;
            return n;
        }
    }

    /// <summary>Village geometry shared by the site finder and the builder.</summary>
    public static class VillageLayout
    {
        const float RingClearance = 14f;   // between the square edge and the building ring
        const float EdgeMargin = 12f;      // half a building + a little yard beyond the ring

        public static float RingRadius(int buildingCount, WorldPopulationSettings s)
        {
            return Mathf.Max(s.plazaRadius + RingClearance, buildingCount * s.buildingSpacing / (2f * Mathf.PI));
        }

        public static float FootprintRadius(int buildingCount, WorldPopulationSettings s)
        {
            return RingRadius(buildingCount, s) + EdgeMargin;
        }
    }
}
