using System.Text;
using Claudius.EditorTools.WorldPopulation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Claudius.EditorTools.Paths
{
    /// <summary>
    /// Tools/Claudius/Paths: dresses the paths of the WorldPathNetwork (built by Populate World) with
    /// stone steps / flagstones / leaf litter / fern borders in forest and on slopes, paving near the
    /// settlements and worn-track decals in meadows, and paints the dark-earth ground under them.
    /// Run AFTER relief, vegetation and Populate World (it samples the final terrain). Re-runnable:
    /// clears the PathDressing root, then regenerates. One Undo step.
    /// </summary>
    public static class PathDressingMenu
    {
        const string Menu = "Tools/Claudius/Paths/";

        [MenuItem(Menu + "Dress Paths", priority = 10)]
        static void DressMenu() { Dress(); NavMeshDirtyZones.MarkAll("habillage des sentiers"); }

        [MenuItem(Menu + "Clear Path Dressing", priority = 11)]
        static void ClearMenu() { NavMeshDirtyZones.MarkAll("habillage des sentiers effacé"); Clear(); }

        [MenuItem(Menu + "Add Trail Branches (to the settings' viewpoints)", priority = 20)]
        static void BranchMenu()
        {
            if (Application.isPlaying) { Log("[Paths] Leave Play mode first.", true); return; }
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Add Trail Branches");
            Log("[Paths] Add Trail Branches\n" + PathBranchBuilder.BuildAll(PathDressingSettings.LoadOrCreate())
                + "Run Dress Paths to dress them.", false);
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        }

        [MenuItem(Menu + "Extend Network (organic: zone links, sentes, game trails)", priority = 21)]
        static void ExtendMenu()
        {
            if (Application.isPlaying) { Log("[Paths] Leave Play mode first.", true); return; }
            Log("[Paths] Extend Network\n" + PathNetworkExtender.Extend(PathDressingSettings.LoadOrCreate())
                + "Run Dress Paths to dress them, then save the scene and the project (TerrainData).", false);
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        }

        [MenuItem(Menu + "Extend Periphery (long links to the far zones, valley / shore trails)", priority = 22)]
        static void ExtendPeripheryMenu()
        {
            if (Application.isPlaying) { Log("[Paths] Leave Play mode first.", true); return; }
            Log("[Paths] Extend Periphery\n" + PathNetworkExtender.ExtendPeriphery(PathDressingSettings.LoadOrCreate())
                + "Run Dress Paths to dress them.", false);
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        }

        [MenuItem(Menu + "Remove Extended Trails (network only, the terrain keeps them)", priority = 22)]
        static void RemoveExtendedMenu()
        {
            if (Application.isPlaying) { Log("[Paths] Leave Play mode first.", true); return; }
            Log("[Paths] " + PathNetworkExtender.RemoveOrganic(), false);
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        }

        [MenuItem(Menu + "Report Sections (dry run)", priority = 30)]
        static void ReportMenu() { Report(); }

        [MenuItem(Menu + "Build Path Assets (prefabs, materials, terrain layer)", priority = 50)]
        static void BuildAssetsMenu() { Debug.Log(PathAssetBuilder.BuildAll()); }

        [MenuItem(Menu + "Select Settings", priority = 51)]
        static void SelectSettings()
        {
            PathDressingSettings s = PathDressingSettings.LoadOrCreate();
            Selection.activeObject = s;
            EditorGUIUtility.PingObject(s);
        }

        public static string Clear()
        {
            if (Application.isPlaying) return Log("[Paths] Leave Play mode first.", true);
            GameObject root = GameObject.Find("/" + PathDressingPlacer.RootName);
            if (root == null) return Log("[Paths] Nothing to clear.", false);
            Undo.DestroyObjectImmediate(root);
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            return Log("[Paths] PathDressing cleared (the painted PathEarth ground is kept; Undo to revert it).", false);
        }

        public static string Report()
        {
            WorldPathNetwork network = Object.FindFirstObjectByType<WorldPathNetwork>();
            if (network == null) return Log("[Paths] No WorldPathNetwork in the scene: run Populate World first.", true);
            var sampler = new PathSectionSampler(network, PathDressingSettings.LoadOrCreate(), WorldReliefMenu.FindWaterLevel(),
                                                 WorldPopulationDefaults.LoadOrCreate().pathWidthMeters * 0.5f);
            return Log("[Paths] " + DescribeSections(sampler), false);
        }

        public static string Dress()
        {
            if (Application.isPlaying) return Log("[Paths] Leave Play mode first.", true);
            WorldPathNetwork network = Object.FindFirstObjectByType<WorldPathNetwork>();
            if (network == null) return Log("[Paths] No WorldPathNetwork in the scene: run Populate World first.", true);
            PathDressingSettings s = PathDressingSettings.LoadOrCreate();
            if (s.stepPrefabs.Count == 0 && s.flagstonePrefabs.Count == 0)
                return Log("[Paths] No stone prefab in the settings: run Build Path Assets.", true);
            if (s.treeFern == null)
            {
                // Settings asset created before the tree ferns: fill in the default and save that asset only.
                s.treeFern = AssetDatabase.LoadAssetAtPath<GameObject>(PathAssetBuilder.TreeFernPath);
                EditorUtility.SetDirty(s);
                AssetDatabase.SaveAssetIfDirty(s);
            }

            var watch = System.Diagnostics.Stopwatch.StartNew();
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Dress Paths");
            var report = new StringBuilder("[Paths] Dress Paths\n");

            GameObject old = GameObject.Find("/" + PathDressingPlacer.RootName);
            if (old != null) Undo.DestroyObjectImmediate(old);

            float half = WorldPopulationDefaults.LoadOrCreate().pathWidthMeters * 0.5f;
            float water = WorldReliefMenu.FindWaterLevel();
            var sampler = new PathSectionSampler(network, s, water, half);
            if (s.shapeGround)
            {
                // Terrain first (bumps, cross-slope, ledges under the trails), then re-sample it for the stones.
                report.AppendLine("  Shape: " + PathGroundShaper.Apply(sampler, s, half));
                sampler = new PathSectionSampler(network, s, water, half);
            }
            report.AppendLine("  " + DescribeSections(sampler));

            var root = new GameObject(PathDressingPlacer.RootName);
            SceneManagerMove(root, network.gameObject);
            PathPropDataBuilder data = s.dataDrivenDressing ? new PathPropDataBuilder(s.chunkSize) : null;
            var placer = new PathDressingPlacer(sampler, s, half, root.transform, data);
            placer.PlaceAll();
            PathVignettePlacer vignettes = null;
            if (data != null && s.placeVignettes)
            {
                // Roadside vignettes (broken cart, cairn, grave...): same data set, story id in each instance.
                vignettes = new PathVignettePlacer(sampler, s, PathVignetteSet.LoadOrCreate(s.vignetteSetPath), data, placer);
                vignettes.PlaceAll();
            }
            if (data != null && data.Count > 0)
            {
                // Extended (or all) trails: one data asset drawn with GPU instancing instead of scene objects.
                PathPropSet set = data.Save(s.propSetPath);
                // Zones tuned by hand (Éditer les props) win over the placers: theirs dropped, the hand props added.
                string hand = PropHandLayer.Apply(set);
                if (hand != null) report.AppendLine("  " + hand);
                var renderer = root.AddComponent<PathPropRenderer>();
                renderer.set = set;
                renderer.drawDistance = s.dataDrawDistance;
                renderer.colliderRadius = s.dataColliderRadius;
                if (vignettes != null && vignettes.Props > 0) PathVignettePlacer.SetupNightGlow(renderer);
                renderer.Build();
                long bytes = new System.IO.FileInfo(s.propSetPath).Length;
                report.AppendFormat("  Data: {0} props ({1} solid) in {2} ({3:0.0} MB, {4} chunks), not in the scene\n",
                                    data.Count, data.Solid, s.propSetPath, bytes / 1048576f, set.chunks.Count);
            }
            Undo.RegisterCreatedObjectUndo(root, "Dress Paths");
            report.AppendLine("  Placed: " + placer.Describe());
            if (vignettes != null)
                report.Append("  Vignettes: " + vignettes.Describe())
                      .AppendFormat("    {0} grass / fern detail cells cleared under them\n", vignettes.ClearDetails());
            report.AppendLine("  Ground: " + PathGroundPainter.Apply(sampler, s, half));

            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(root.scene);
            report.AppendFormat("  Done in {0:0.0} s. Save the scene (and the project, for the TerrainData).", watch.Elapsed.TotalSeconds);
            return Log(report.ToString(), false);
        }

        static void SceneManagerMove(GameObject go, GameObject sameSceneAs)
        {
            if (go.scene != sameSceneAs.scene)
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, sameSceneAs.scene);
        }

        static string DescribeSections(PathSectionSampler sampler)
        {
            return string.Format("{0} paths, {1:0} m sampled (main {7:0} m, secondary {8:0} m, game trails {9:0} m): forest/slope {2:0} m, meadow {3:0} m, village {4:0} m, ford {5:0} m (water {6:0.0} m)",
                                 sampler.Paths.Count, sampler.TotalLength, sampler.SectionLength(PathSection.Forest),
                                 sampler.SectionLength(PathSection.Meadow), sampler.SectionLength(PathSection.Village),
                                 sampler.SectionLength(PathSection.Ford), sampler.WaterLevel,
                                 sampler.TierLength(PathTier.Main), sampler.TierLength(PathTier.Secondary), sampler.TierLength(PathTier.GameTrail));
        }

        static string Log(string message, bool warning)
        {
            if (warning) Debug.LogWarning(message);
            else Debug.Log(message);
            return message;
        }
    }
}
