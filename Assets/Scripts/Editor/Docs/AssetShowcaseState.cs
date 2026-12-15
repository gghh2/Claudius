using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Docs
{
    /// <summary>
    /// Freshness of the asset showcase scene. The builder writes the list of prefabs it saw (manifest); the
    /// postprocessor compares every imported, deleted or moved prefab with it and raises the « à reconstruire » flag.
    /// State lives in Library/ClaudiusDev (per machine, never versioned).
    /// </summary>
    public static class AssetShowcaseState
    {
        static readonly string Dir = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Library", "ClaudiusDev", "AssetShowcase");
        static string ManifestFile => Path.Combine(Dir, "manifest.txt");
        static string StaleFile => Path.Combine(Dir, "stale.txt");
        public static string ReportFile => Path.Combine(Dir, "report.txt");

        static HashSet<string> manifest;
        static HashSet<string> pending;

        public static bool HasManifest => File.Exists(ManifestFile);

        /// <summary>True when the scene was never built here, or prefabs changed since the last build.</summary>
        public static bool IsStale => !HasManifest || Pending.Count > 0;

        public static int PendingCount => Pending.Count;

        static HashSet<string> Manifest
        {
            get
            {
                if (manifest == null) manifest = ReadSet(ManifestFile);
                return manifest;
            }
        }

        static HashSet<string> Pending
        {
            get
            {
                if (pending == null) pending = ReadSet(StaleFile);
                return pending;
            }
        }

        static HashSet<string> ReadSet(string file)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(file))
                    foreach (string line in File.ReadAllLines(file))
                        if (!string.IsNullOrWhiteSpace(line)) set.Add(line.Trim());
            }
            catch (IOException e) { Debug.LogWarning("[Docs] Vitrine : lecture impossible de " + file + " (" + e.Message + ")"); }
            return set;
        }

        /// <summary>Called by the builder: the scene now reflects exactly <paramref name="prefabPaths"/>.</summary>
        public static void MarkBuilt(IEnumerable<string> prefabPaths)
        {
            manifest = new HashSet<string>(prefabPaths, StringComparer.OrdinalIgnoreCase);
            pending = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                Directory.CreateDirectory(Dir);
                var sorted = new List<string>(manifest);
                sorted.Sort(StringComparer.OrdinalIgnoreCase);
                File.WriteAllLines(ManifestFile, sorted);
                if (File.Exists(StaleFile)) File.Delete(StaleFile);
            }
            catch (IOException e) { Debug.LogWarning("[Docs] Vitrine : écriture du manifeste impossible (" + e.Message + ")"); }
        }

        /// <summary>Records prefab changes; returns how many were not already known. Does nothing before the first build.</summary>
        public static int NoteChanges(IEnumerable<string> added, IEnumerable<string> removed)
        {
            if (!HasManifest) return 0;
            int fresh = 0;
            foreach (string path in added)
                if (!Manifest.Contains(path) && Pending.Add(path)) fresh++;
            foreach (string path in removed)
                if (Manifest.Contains(path) && Pending.Add("- " + path)) fresh++;
            if (fresh > 0)
            {
                try
                {
                    Directory.CreateDirectory(Dir);
                    File.WriteAllLines(StaleFile, new List<string>(Pending));
                }
                catch (IOException e) { Debug.LogWarning("[Docs] Vitrine : écriture de l'état impossible (" + e.Message + ")"); }
            }
            return fresh;
        }

        public static void WriteReport(string text)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllText(ReportFile, text);
            }
            catch (IOException e) { Debug.LogWarning("[Docs] Vitrine : écriture du rapport impossible (" + e.Message + ")"); }
        }
    }

    /// <summary>Flags the showcase as stale when prefabs are added, removed or moved.</summary>
    public class AssetShowcaseWatcher : AssetPostprocessor
    {
        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if (!AssetShowcaseState.HasManifest) return;
            List<string> added = Prefabs(imported, moved);
            List<string> removed = Prefabs(deleted, movedFrom);
            if (added.Count == 0 && removed.Count == 0) return;
            int fresh = AssetShowcaseState.NoteChanges(added, removed);
            if (fresh == 0) return;
            string sample = Path.GetFileNameWithoutExtension(added.Count > 0 ? added[0] : removed[0]);
            Debug.LogWarning("[Docs] Scène vitrine À RECONSTRUIRE : " + fresh + " prefab(s) ajouté(s), retiré(s) ou déplacé(s) (ex. « " + sample +
                             " »), " + AssetShowcaseState.PendingCount + " en attente. Menu Tools/Claudius/Docs/Scène vitrine (à reconstruire), " +
                             "et mettre à jour .claude-docs/reference/ASSET_INVENTORY.md.");
        }

        static List<string> Prefabs(string[] a, string[] b)
        {
            var list = new List<string>();
            foreach (string[] source in new[] { a, b })
                foreach (string path in source)
                    if (path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)) list.Add(path);
            return list;
        }
    }
}
