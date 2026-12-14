using System.Collections.Generic;
using System.Text;
using Claudius.EditorTools.WorldPopulation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Claudius.EditorTools.Water
{
    /// <summary>
    /// Tools/Claudius/Water: waterfalls on the cliffs above the lakes / rivers, and
    /// rapids around river rocks. Run AFTER the relief and the vegetation are final
    /// (the falls follow the cliff faces; the rapids follow the scattered rocks).
    ///
    /// Place Waterfalls: restores any previous waterfall terrain edits, finds the
    /// sites, carves pools / outflows / lip notches (backed up in
    /// Assets/Terrain/Backup_BeforeWaterfalls.asset), builds everything under the
    /// "Waterfalls" root. Clear removes the objects and restores the heights.
    /// The scene is only marked dirty: save it yourself.
    /// </summary>
    public static class WaterfallMenu
    {
        const string Menu = "Tools/Claudius/Water/";

        [MenuItem(Menu + "Place Waterfalls", priority = 10)]
        static void PlaceMenu() => Place(true);

        [MenuItem(Menu + "Place Waterfalls (no terrain edits)", priority = 11)]
        static void PlaceNoCarveMenu() => Place(false);

        [MenuItem(Menu + "Preview Waterfall Sites (log only)", priority = 12)]
        static void PreviewMenu() => Preview();

        [MenuItem(Menu + "Clear Waterfalls + Restore Heights", priority = 13)]
        static void ClearMenu() => Clear();

        [MenuItem(Menu + "Restore Heights Before Waterfalls", priority = 14)]
        static void RestoreMenu() => RestoreHeights();

        [MenuItem(Menu + "Place Rapids (river rocks)", priority = 30)]
        static void RapidsMenu() => PlaceRapids();

        [MenuItem(Menu + "Clear Rapids", priority = 31)]
        static void ClearRapidsMenu()
        {
            RapidsPlacer.Clear();
            MarkDirty();
        }

        /// <summary>Re-run after any vegetation regeneration (it rewrites all terrain trees/details).</summary>
        [MenuItem(Menu + "Clear Vegetation Behind Falls", priority = 32)]
        static void ClearVegetationMenu() => ClearVegetation();

        public static string ClearVegetation()
        {
            if (Application.isPlaying) return Log("[Water] Leave Play mode first.", true);
            string result = WaterfallVegetationClearer.Clear();
            MarkDirty();
            return Log(result, false);
        }

        [MenuItem(Menu + "Rebuild Falls (keep sites, no terrain edit)", priority = 15)]
        static void RebuildFallsMenu() => RebuildFalls();

        public static string RebuildFalls()
        {
            if (Application.isPlaying) return Log("[Water] Leave Play mode first.", true);
            int n = WaterfallBuilder.RebuildFalls(WorldReliefMenu.FindWaterLevel());
            AssetDatabase.SaveAssets();
            MarkDirty();
            return Log("[Water] " + n + " fall(s) rebuilt (sheet, wet rock, particles). Save the scene.", false);
        }

        [MenuItem(Menu + "Reapply Water Audio (falls + rapids)", priority = 16)]
        static void ReapplyAudioMenu() => ReapplyAudio();

        public static string ReapplyAudio()
        {
            if (Application.isPlaying) return Log("[Water] Leave Play mode first.", true);
            string result = WaterfallBuilder.ReapplyAudio();
            AssetDatabase.SaveAssets();
            MarkDirty();
            return Log(result, false);
        }

        [MenuItem(Menu + "Rebuild Waterfall Prefab + Materials", priority = 50)]
        static void RebuildAssetsMenu()
        {
            WaterfallAssets.Prefab(true);
            AssetDatabase.SaveAssets();
            Debug.Log("[Water] Waterfall prefab rebuilt: " + WaterfallAssets.PrefabPath);
        }

        // ------------------------------------------------------------------

        public static string Preview()
        {
            if (Application.isPlaying) return Log("[Water] Leave Play mode first.", true);
            var log = new StringBuilder();
            List<WaterfallSite> sites = FindSites(log);
            foreach (WaterfallSite s in sites) log.AppendLine(s.ToString());
            return Log(log.ToString(), false);
        }

        public static string Place(bool carve)
        {
            if (Application.isPlaying) return Log("[Water] Leave Play mode first.", true);
            var log = new StringBuilder();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Place waterfalls");

            RemoveObjects();
            Vector2Int restored = WaterfallTerrainCarver.Restore();
            if (restored.x + restored.y > 0)
                log.AppendFormat("[Water] Previous terrain edits: {0} patch(es) restored, {1} skipped (changed since).\n", restored.x, restored.y);

            float waterLevel = WorldReliefMenu.FindWaterLevel();
            SceneTerrainHeightField field = SceneTerrainHeightField.FromOpenScene();
            if (field.Terrains.Count == 0) return Log("[Water] No terrain in the open scene.", true);
            var protectedMap = new ProtectedAreaMap(field.Area);
            List<WaterfallSite> sites = WaterfallSiteFinder.Find(field, waterLevel, WaterfallSiteSettings.Default,
                                                                 protectedMap, Viewers(), log);
            if (sites.Count == 0) return Log(log + "[Water] No waterfall site found.", true);

            if (carve)
            {
                WaterfallHeightsBackup backup = WaterfallTerrainCarver.CreateBackup();
                TerrainEditing.BeginUndo();
                int trees = 0;
                foreach (WaterfallSite site in sites)
                {
                    WaterfallTerrainCarver.Carve(site, field, waterLevel, protectedMap, backup);
                    trees += VillageTerrainShaper.ClearVegetation(field.Terrains, site.PoolCenter, site.PoolRadius + 2f);
                    for (int i = 1; i < site.Outflow.Count; i += 2)
                        trees += VillageTerrainShaper.ClearVegetation(field.Terrains, site.Outflow[i], site.Big ? 5f : 3f);
                }
                EditorUtility.SetDirty(backup);
                AssetDatabase.SaveAssets();
                log.AppendFormat("[Water] Terrain: {0} patch(es) carved (backup {1}), {2} terrain trees removed.\n",
                                 backup.patches.Count, WaterfallTerrainCarver.BackupPath, trees);
            }

            Transform root = WaterfallBuilder.EnsureRoot();
            var rng = new System.Random(4242);
            foreach (WaterfallSite site in sites)
            {
                GameObject go = WaterfallBuilder.Build(site, root, field, waterLevel, protectedMap, rng);
                WaterfallInfo info = go.GetComponent<WaterfallInfo>();
                log.AppendFormat("{0} -> {1} rocks, {2} plants\n", site, info.rocks, info.plants);
            }
            AssetDatabase.SaveAssets();
            MarkDirty();
            log.AppendFormat("[Water] {0} waterfall(s) placed in {1:0.0} s. Save the scene.", sites.Count, watch.ElapsedMilliseconds / 1000f);
            return Log(log.ToString(), false);
        }

        public static string Clear()
        {
            if (Application.isPlaying) return Log("[Water] Leave Play mode first.", true);
            RemoveObjects();
            string heights = RestoreHeights();
            MarkDirty();
            return Log("[Water] Waterfalls removed. " + heights, false);
        }

        public static string RestoreHeights()
        {
            if (Application.isPlaying) return Log("[Water] Leave Play mode first.", true);
            if (WaterfallTerrainCarver.LoadBackup() == null) return Log("[Water] No waterfall height backup.", false);
            Vector2Int r = WaterfallTerrainCarver.Restore();
            MarkDirty();
            return Log(string.Format("[Water] Heights restored: {0} patch(es), {1} skipped (terrain changed since).", r.x, r.y), false);
        }

        public static string PlaceRapids()
        {
            if (Application.isPlaying) return Log("[Water] Leave Play mode first.", true);
            string result = RapidsPlacer.PlaceAll(WorldReliefMenu.FindWaterLevel());
            MarkDirty();
            return Log(result, false);
        }

        static List<WaterfallSite> FindSites(StringBuilder log)
        {
            float waterLevel = WorldReliefMenu.FindWaterLevel();
            SceneTerrainHeightField field = SceneTerrainHeightField.FromOpenScene();
            var protectedMap = new ProtectedAreaMap(field.Area);
            return WaterfallSiteFinder.Find(field, waterLevel, WaterfallSiteSettings.Default, protectedMap, Viewers(), log);
        }

        static void RemoveObjects()
        {
            GameObject old = GameObject.Find("/" + WaterfallBuilder.RootName);
            if (old != null) Undo.DestroyObjectImmediate(old);
        }

        /// <summary>Points the falls should be seen from: path points, villages, quest zones.</summary>
        static List<Vector3> Viewers()
        {
            var list = new List<Vector3>();
            foreach (WorldPathNetwork net in Object.FindObjectsByType<WorldPathNetwork>(FindObjectsSortMode.None))
                foreach (WorldPathNetwork.Path p in net.paths)
                    for (int i = 0; i < p.points.Count; i += 4) list.Add(p.points[i]);
            foreach (QuestZone z in Object.FindObjectsByType<QuestZone>(FindObjectsSortMode.None))
                list.Add(z.transform.position);
            GameObject villages = GameObject.Find("Villages");
            if (villages != null)
                foreach (Transform v in villages.transform) list.Add(v.position);
            return list;
        }

        static void MarkDirty()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (scene.IsValid()) EditorSceneManager.MarkSceneDirty(scene);
        }

        static string Log(string message, bool warning)
        {
            if (warning) Debug.LogWarning(message); else Debug.Log(message);
            return message;
        }
    }
}
