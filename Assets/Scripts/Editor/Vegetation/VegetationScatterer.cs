using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Vegetation
{
    /// <summary>
    /// Orchestration : peint (ou efface) la végétation d'un profil dans les TerrainData.
    /// Ne touche que les prototypes gérés par le profil : la peinture à la main sur
    /// d'autres prototypes est préservée. Le relief est relu à chaque génération :
    /// relancer après un remodelage suffit.
    /// </summary>
    public static class VegetationScatterer
    {
        public static string Generate(VegetationScatterProfile profile, IList<Terrain> terrains)
        {
            var report = new StringBuilder();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            // Les rochers-objets de la génération précédente sont retirés AVANT de photographier
            // la scène (sinon leurs colliders deviendraient des obstacles).
            foreach (var terrain in terrains) RockObjectPlacer.Clear(terrain);
            VegetationLookTools.ApplyAll();
            var exclusions = new VegetationExclusionMap(profile.exclusions);
            var fields = new VegetationEcologyFields(terrains, exclusions.WaterLevel, profile.ecology, profile.seed);
            var habitat = new VegetationHabitat(profile.ecology);
            report.AppendLine("[Vegetation] Génération « " + profile.name + " » — " + exclusions.Describe()
                              + ", champs écologiques en " + watch.ElapsedMilliseconds + " ms");

            var prototypes = VegetationPrototypeSync.ResolvePrototypes(profile, report);
            var totals = new long[profile.entries.Count];
            int totalTrees = 0; long totalDetails = 0;

            for (int t = 0; t < terrains.Count; t++)
            {
                var terrain = terrains[t];
                var data = terrain.terrainData;
                // Pas d'Undo : un instantané complet du TerrainData (détails 1024² × N couches) coûte des centaines de Mo.
                // Retour arrière = « Clear » ou git (les TerrainData sont versionnés).
                VegetationPrototypeSync.ClearManaged(profile, data);
                var treeIndex = VegetationPrototypeSync.SyncTreePrototypes(profile, data, prototypes);
                var detailIndex = VegetationPrototypeSync.SyncDetailPrototypes(profile, data, prototypes);

                var ctx = new VegetationPlacementContext(terrain, fields, habitat, exclusions);
                string ground = profile.ground != null && profile.ground.enabled ? new TerrainSplatPainter(profile, ctx).Run() : null;
                var counts = new int[profile.entries.Count];
                int trees = new TreeScatterer(profile, ctx, treeIndex, t).Run(counts);
                int rockObjects = RockObjectPlacer.Convert(profile, terrain, treeIndex, t, exclusions.WaterLevel);
                long details = new DetailPainter(profile, ctx, detailIndex, t).Run(counts);
                totalTrees += trees; totalDetails += details;
                for (int i = 0; i < counts.Length; i++) totals[i] += counts[i];

                EditorUtility.SetDirty(data);
                terrain.Flush();
                report.AppendLine("  " + terrain.name + " : " + trees + " arbres/décor (dont " + rockObjects + " rochers en objets posés sur la pente), " + details + " détails");
                if (ground != null) report.AppendLine(ground);
            }

            AssetDatabase.SaveAssets();
            report.AppendLine("  Par entrée (tous terrains) :");
            for (int i = 0; i < profile.entries.Count; i++)
                if (profile.entries[i].IsValid)
                    report.AppendLine("    " + profile.entries[i].label + " [" + profile.entries[i].kind + "/" + profile.entries[i].role + "] : " + totals[i]);
            report.AppendLine("  TOTAL arbres/décor = " + totalTrees + ", instances de détail = " + totalDetails + " (" + watch.ElapsedMilliseconds + " ms)");
            return report.ToString();
        }

        public static string Clear(VegetationScatterProfile profile, IList<Terrain> terrains)
        {
            foreach (var terrain in terrains)
            {
                VegetationPrototypeSync.ClearManaged(profile, terrain.terrainData);
                RockObjectPlacer.Clear(terrain);
                EditorUtility.SetDirty(terrain.terrainData);
                terrain.Flush();
            }
            AssetDatabase.SaveAssets();
            return "[Vegetation] Profil « " + profile.name + " » effacé sur " + terrains.Count + " terrain(s).";
        }
    }
}
