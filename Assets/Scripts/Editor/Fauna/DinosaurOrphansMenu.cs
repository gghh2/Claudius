using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Fauna
{
    /// <summary>
    /// Clean-up after the Made_Rex dinosaurs (BACKLOG « Nettoyage après le GO dinosaures »): the assets
    /// they replaced, moved to the OS trash only when nothing references them any more.
    ///   - the old raptor controller and the two override controllers (now &lt;Species&gt;Animator.controller);
    ///   - the home-made Pterosaur prefab, mesh and flap material (now the Pterodactyl prefab);
    ///   - the raptor's old RoughnessMetallic texture (now MetallicSmoothness).
    /// The Pterosaurs flyer config loses its old mesh / material references first (they only serve the
    /// InstancedMesh mode, and it is in Prefab mode with the Pterodactyl). References are searched in
    /// every scene, prefab, asset, controller and material of Assets/ (direct dependencies), the
    /// candidates excepted. The showcase scene (AssetShowcase.unity) does not block: rebuild it after.
    /// « Dry Run » lists without deleting.
    /// </summary>
    public static class DinosaurOrphansMenu
    {
        static readonly string[] Candidates =
        {
            "Assets/Models/Dinosaurs/Velociraptor/Velociraptor.controller",
            "Assets/Models/Dinosaurs/Brachiosaurus/Brachiosaurus.overrideController",
            "Assets/Models/Dinosaurs/TRex/TRex.overrideController",
            "Assets/Prefabs/Creatures/Flyers/Pterosaur.prefab",
            "Assets/Models/Fauna/Flyers/Pterosaur.fbx",
            "Assets/Materials/Fauna/Flyers/Pterosaur_Flap.mat",
            "Assets/Models/Dinosaurs/Velociraptor/Textures/Velociraptor_RoughnessMetallic.png",
        };

        const string PterosaursConfig = "Assets/Settings/Fauna/Resources/Flyers/Pterosaurs.asset";
        const string ShowcaseScene = "Assets/Scenes/AssetShowcase.unity";
        static readonly string[] ReferrerExtensions = { ".unity", ".prefab", ".asset", ".controller", ".overrideController", ".mat", ".playable", ".anim" };

        [MenuItem("Tools/Claudius/Fauna/Dinosaurs - Delete Orphan Assets (Dry Run)")]
        public static void DryRun() { Run(false); }

        [MenuItem("Tools/Claudius/Fauna/Dinosaurs - Delete Orphan Assets")]
        public static void Delete() { Run(true); }

        static void Run(bool delete)
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[Fauna] Not in Play mode."); return; }
            var report = new StringBuilder(delete ? "[Fauna] Orphans - delete\n" : "[Fauna] Orphans - dry run\n");
            if (delete) DetachPterosaurConfig(report);
            AssetDatabase.SaveAssets();

            var present = Candidates.Where(p => AssetDatabase.LoadMainAssetAtPath(p) != null).ToList();
            var candidateSet = new HashSet<string>(present);
            var referrers = present.ToDictionary(p => p, p => new List<string>());
            string[] all = AssetDatabase.GetAllAssetPaths()
                .Where(p => p.StartsWith("Assets/") && ReferrerExtensions.Any(e => p.EndsWith(e)) && !candidateSet.Contains(p))
                .ToArray();
            try
            {
                for (int i = 0; i < all.Length; i++)
                {
                    if (i % 200 == 0) EditorUtility.DisplayProgressBar("Orphans", all[i], (float)i / all.Length);
                    foreach (string dep in AssetDatabase.GetDependencies(all[i], false))
                        if (referrers.TryGetValue(dep, out List<string> list)) list.Add(all[i]);
                }
            }
            finally { EditorUtility.ClearProgressBar(); }

            var deletable = new List<string>();
            foreach (string p in present)
            {
                List<string> blocking = referrers[p].Where(r => r != ShowcaseScene).ToList();
                if (!delete && p == "Assets/Models/Fauna/Flyers/Pterosaur.fbx" || !delete && p == "Assets/Materials/Fauna/Flyers/Pterosaur_Flap.mat")
                    blocking.Remove(PterosaursConfig);   // detached by the real run
                if (blocking.Count == 0)
                {
                    deletable.Add(p);
                    report.AppendFormat("  {0} {1}{2}\n", delete ? "deleted" : "would delete", p,
                        referrers[p].Contains(ShowcaseScene) ? " (showcase: rebuild it)" : "");
                }
                else report.AppendFormat("  ! kept {0}: used by {1}\n", p, string.Join(", ", blocking));
            }
            foreach (string p in Candidates.Except(present)) report.AppendFormat("  (already gone) {0}\n", p);

            if (delete && deletable.Count > 0)
            {
                var failed = new List<string>();
                AssetDatabase.MoveAssetsToTrash(deletable.ToArray(), failed);
                foreach (string f in failed) report.AppendFormat("  ! could not delete {0}\n", f);
                AssetDatabase.Refresh();
            }
            Debug.Log(report.ToString());
        }

        /// <summary>The Pterosaurs config in Prefab mode with the Pterodactyl: its old mesh / material go.</summary>
        static void DetachPterosaurConfig(StringBuilder report)
        {
            var cfg = AssetDatabase.LoadAssetAtPath<FlyingCreatureConfig>(PterosaursConfig);
            if (cfg == null) return;
            if (cfg.renderMode != FlyerRenderMode.Prefab || cfg.prefab == null || !cfg.prefab.name.Contains("Pterodactyl"))
            {
                report.Append("  ! Pterosaurs config not in Prefab mode with the Pterodactyl: run Pterodactyl - Build Animator, Prefab And Config first\n");
                return;
            }
            if (cfg.mesh == null && cfg.material == null) return;
            cfg.mesh = null;
            cfg.material = null;
            EditorUtility.SetDirty(cfg);
            report.Append("  Pterosaurs config: old mesh / material references cleared\n");
        }
    }
}
