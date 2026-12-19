using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// Tools/Claudius/World/Monde: populate the world with villages (flattened ground,
    /// buildings, QuestZone for the AI NPCs) and fauna, all under one root.
    /// Recommended order: relief, vegetation, Populate World, then save the scene.
    /// Populate = one Undo step; Clear removes the root and puts moved creatures back.
    /// </summary>
    public static class WorldPopulationMenu
    {
        const int PreviewCellsPerTile = 128;

        [MenuItem("Tools/Claudius/World/Monde/Peupler le monde", priority = 10)]
        static void PopulateMenu() { Populate(); NavMeshDirtyZones.MarkAll("monde peuplé"); }

        [MenuItem("Tools/Claudius/World/Monde/Effacer le contenu peuplé", priority = 11)]
        static void ClearMenu() { NavMeshDirtyZones.MarkAll("contenu peuplé effacé"); Clear(); }

        [MenuItem("Tools/Claudius/World/Monde/Plan (essai à blanc) - terrains actuels", priority = 22)]
        static void PlanSceneMenu() { PlanCurrentTerrains(); }

        [MenuItem("Tools/Claudius/World/Monde/Plan (essai à blanc) - aperçu montagneux", priority = 23)]
        static void PlanPreviewMenu() { PlanMountainousPreview(); }

        [MenuItem("Tools/Claudius/World/Monde/Sélectionner les réglages", priority = 34)]
        static void SelectSettings()
        {
            WorldPopulationSettings s = WorldPopulationDefaults.LoadOrCreate();
            Selection.activeObject = s;
            EditorGUIUtility.PingObject(s);
        }

        /// <summary>Plan on the terrains of the open scene, without changing anything.</summary>
        public static string PlanCurrentTerrains()
        {
            SceneTerrainHeightField field = SceneTerrainHeightField.FromOpenScene();
            if (field.Terrains.Count == 0) return Log("[WorldPop] No terrain in the open scene.", true);
            WorldPopulationPlan plan = WorldPopulationPlanner.Build(WorldPopulationDefaults.LoadOrCreate(), field,
                                                                    field.Terrains.Count + " scene terrain(s)", true);
            if (WorldPopulationScene.FindRoot() != null)
                plan.Warnings.Add("Populated content already in the scene counts as protected: Clear first for an exact plan.");
            return Log(plan.Describe() + FaunaPlacer.DescribeExisting(WorldPopulationDefaults.LoadOrCreate()), false);
        }

        /// <summary>Plan on the Mountainous relief computed in memory (scene untouched).</summary>
        public static string PlanMountainousPreview()
        {
            Rect area;
            float[,] heights = WorldReliefMenu.BuildHeights(WorldReliefPreset.Mountainous, PreviewCellsPerTile, out area);
            if (heights == null) return Log("[WorldPop] Center terrain missing: no preview.", true);
            WorldPopulationPlan plan = WorldPopulationPlanner.Build(WorldPopulationDefaults.LoadOrCreate(),
                                                                    new GridHeightField(heights, area), "Mountainous preview", true);
            return Log(plan.Describe(), false);
        }

        public static string Clear()
        {
            if (Application.isPlaying) return Log("[WorldPop] Leave Play mode first.", true);
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Clear Populated Content");
            string result = WorldPopulationScene.Clear();
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            return Log("[WorldPop] Clear: " + result + ". Terrain flattening is kept (Undo, or re-apply relief / vegetation).", false);
        }

        public static string Populate()
        {
            if (Application.isPlaying) return Log("[WorldPop] Leave Play mode first.", true);
            WorldPopulationSettings s = WorldPopulationDefaults.LoadOrCreate();

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(ScenePlacement.UndoName);
            var report = new StringBuilder();
            report.AppendLine("[WorldPop] Populate World - previous content: " + WorldPopulationScene.Clear());

            SceneTerrainHeightField field = SceneTerrainHeightField.FromOpenScene();
            if (field.Terrains.Count == 0) return Log("[WorldPop] No terrain in the open scene.", true);
            WorldPopulationPlan plan = WorldPopulationPlanner.Build(s, field, field.Terrains.Count + " scene terrain(s)", false);
            report.Append(plan.Describe());

            WorldPopulationRoot root = WorldPopulationScene.CreateRoot(s);
            TerrainEditing.BeginUndo();
            ModelMaterialFixer.ResetCache();
            int treesRemoved = 0;
            foreach (VillagePlan v in plan.Villages)
            {
                VillageTerrainShaper.Flatten(field.Terrains, v.Center, v.FootprintRadius, s.flattenBlendWidth, v.TargetHeight);
                treesRemoved += VillageTerrainShaper.ClearVegetation(field.Terrains, v.Center, v.FootprintRadius);
            }

            Transform villages = ScenePlacement.CreateEmpty("Villages", root.transform, Vector3.zero).transform;
            foreach (VillagePlan v in plan.Villages)
            {
                VillageBuilder.Result built = VillageBuilder.Build(v, villages, s, field, new System.Random(s.seed + 7919 * (v.Index + 1)));
                VillageTerrainShaper.PaintGround(field.Terrains, v.Center, s.plazaRadius, built.BuildingPositions, s.pathWidth,
                                                 v.FootprintRadius, s.plazaTerrainLayer);
                report.AppendFormat("Built {0}: {1} buildings, {2} props, zone '{3}'.\n", v.Name, built.BuildingCount, built.PropCount, v.ZoneName);
            }
            report.AppendFormat("Terrain trees removed in villages: {0}.\n", treesRemoved);

            if (s.buildPaths) BuildPaths(plan, root, s, field, report);

            FaunaPlacer.Place(plan, root, s, field, new System.Random(s.seed + 31337), report);

            Undo.CollapseUndoOperations(undoGroup);
            EditorSceneManager.MarkSceneDirty(root.gameObject.scene);
            Selection.activeGameObject = root.gameObject;
            report.Append("Done. Save the scene (and the project, for the TerrainData) to keep it; Ctrl+Z undoes it all.");
            return Log(report.ToString(), false);
        }

        /// <summary>Routes the network around the villages just built, then shapes and paints the terrain.</summary>
        static void BuildPaths(WorldPopulationPlan plan, WorldPopulationRoot root, WorldPopulationSettings s,
                               SceneTerrainHeightField field, StringBuilder report)
        {
            var warnings = new System.Collections.Generic.List<string>();
            plan.Paths = PathNetworkPlanner.Build(s, field, plan.WaterLevel, plan.Villages, warnings);
            plan.DescribePaths(report);
            foreach (string w in warnings) report.AppendLine("  ! " + w);

            // Protected areas now include the villages: no reshaping under their buildings.
            string painted = PathTerrainPainter.Apply(field.Terrains, plan.Paths, s, plan.WaterLevel, new ProtectedAreaMap(field.Area));
            report.AppendLine("Paths on terrain: " + painted + ".");

            GameObject go = ScenePlacement.CreateEmpty("Paths", root.transform, Vector3.zero);
            var network = go.AddComponent<WorldPathNetwork>();
            foreach (PathPlan p in plan.Paths)
            {
                var path = new WorldPathNetwork.Path { from = p.From, to = p.To };
                for (int i = 0; i < p.Points.Count; i += 2) path.points.Add(Grounded(p.Points[i], field));
                path.points.Add(Grounded(p.Points[p.Points.Count - 1], field));
                network.paths.Add(path);
            }
        }

        static Vector3 Grounded(Vector3 p, IWorldHeightField field) => new Vector3(p.x, field.Height(p.x, p.z), p.z);

        static string Log(string message, bool warning)
        {
            if (warning) Debug.LogWarning(message);
            else Debug.Log(message);
            return message;
        }
    }
}
