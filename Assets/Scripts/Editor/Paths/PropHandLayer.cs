using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Paths
{
    /// <summary>
    /// The hand layer of a <see cref="PathPropSet"/> (Tools/Claudius/World/Éditer les props): zones tuned by hand
    /// (<see cref="PathPropSet.handRegions"/>) and the props placed there (<see cref="PathPropSet.handProps"/>).
    /// <see cref="Apply"/> is called by the edit window on commit and by the placers (Dress Paths, hamlet dressing)
    /// after they rewrote the set, so hand edits survive a re-run:
    ///   - every instance flagged <see cref="PathPropSet.FlagHand"/> (the previous application) is dropped;
    ///   - every placer instance inside a hand region is dropped;
    ///   - every hand prop is appended, flagged FlagHand, in chunks of <see cref="HandChunk"/> m.
    /// Deterministic and idempotent: applying twice gives the same bytes. Untouched chunks keep their bounds.
    /// </summary>
    public static class PropHandLayer
    {
        const float HandChunk = 32f;
        const float ChunkMargin = 8f;   // same margin as the placers (props' own size)
        public const string BackupFolder = "Library/ClaudiusDev/PropEditBackups";
        const int BackupsKept = 10;

        /// <summary>Re-applies the hand layer; saves the asset. Null when the set has no hand layer (nothing done).</summary>
        public static string Apply(PathPropSet set, bool fromEditWindow = false)
        {
            if (set == null || set.data == null) return null;
            if (!fromEditWindow && PropEditWindow.SessionOpen)
            {
                // A placer rewrote the set under an open zone: its indices no longer match. The zone is dropped.
                Debug.LogError("[PropEdit] Un placeur a réécrit " + set.name + " pendant qu'une zone était ouverte : "
                               + "la zone est fermée sans valider. Rouvrir la zone et refaire les changements.");
                PropEditWindow.CloseSession();
            }
            if (set.handRegions == null) set.handRegions = new List<PathPropSet.HandRegion>();
            if (set.handProps == null) set.handProps = new List<PathPropSet.HandProp>();
            bool layer = set.handRegions.Count > 0 || set.handProps.Count > 0;
            if (!layer && !HasHandInstances(set)) return null;

            var buffer = new List<byte>(set.data.Length + set.handProps.Count * PathPropSet.Stride);
            var chunks = new List<PathPropSet.Chunk>();
            int dropped = 0;
            foreach (PathPropSet.Chunk c in set.chunks)
            {
                int start = buffer.Count / PathPropSet.Stride;
                bool lost = false;
                Bounds b = default;
                for (int i = c.start; i < c.start + c.count && i < set.InstanceCount; i++)
                {
                    PathPropSet.Instance inst = set.Get(i);
                    if ((inst.flags & PathPropSet.FlagHand) != 0) { lost = true; continue; }
                    if (set.InHandRegion(inst.position)) { lost = true; dropped++; continue; }
                    if (buffer.Count / PathPropSet.Stride == start) b = new Bounds(inst.position, Vector3.zero); else b.Encapsulate(inst.position);
                    PathPropSet.Write(buffer, inst.prefab, inst.flags, inst.position, inst.rotation, inst.scale, inst.story);
                }
                int count = buffer.Count / PathPropSet.Stride - start;
                if (count == 0) continue;
                if (lost) b.Expand(ChunkMargin); else b = c.bounds;
                chunks.Add(new PathPropSet.Chunk { bounds = b, start = start, count = count });
            }

            // Hand props, grouped by cell (sorted keys: deterministic).
            while (set.colliderBoxes.Count < set.prefabs.Count) set.colliderBoxes.Add(default);
            var cells = new SortedDictionary<long, List<int>>();
            int missing = 0;
            for (int h = 0; h < set.handProps.Count; h++)
            {
                if (set.handProps[h].prefab == null) { missing++; continue; }
                Vector3 p = set.handProps[h].position;
                long key = ((long)Mathf.FloorToInt(p.x / HandChunk) << 32) ^ (uint)Mathf.FloorToInt(p.z / HandChunk);
                if (!cells.TryGetValue(key, out List<int> list)) cells[key] = list = new List<int>();
                list.Add(h);
            }
            foreach (List<int> list in cells.Values)
            {
                int start = buffer.Count / PathPropSet.Stride;
                Bounds b = new Bounds(set.handProps[list[0]].position, Vector3.zero);
                foreach (int h in list)
                {
                    PathPropSet.HandProp hp = set.handProps[h];
                    int prefab = PrefabIndex(set, hp.prefab, (hp.flags & PathPropSet.FlagSolid) != 0);
                    b.Encapsulate(hp.position);
                    byte flags = (byte)((hp.flags & PathPropSet.FlagSolid) | PathPropSet.FlagHand);
                    PathPropSet.Write(buffer, prefab, flags, hp.position, hp.rotation, hp.scale, hp.story);
                }
                b.Expand(ChunkMargin);
                chunks.Add(new PathPropSet.Chunk { bounds = b, start = start, count = list.Count });
            }

            set.chunks = chunks;
            set.data = buffer.ToArray();
            EditorUtility.SetDirty(set);
            AssetDatabase.SaveAssetIfDirty(set);
            return string.Format("Hand layer: {0} zone(s), {1} hand prop(s), {2} placer prop(s) dropped in the zones{3}.",
                                 set.handRegions.Count, set.handProps.Count - missing, dropped,
                                 missing > 0 ? ", " + missing + " with a missing prefab skipped" : "");
        }

        static bool HasHandInstances(PathPropSet set)
        {
            for (int i = 0; i < set.InstanceCount; i++)
                if ((set.data[i * PathPropSet.Stride + 2] & PathPropSet.FlagHand) != 0) return true;
            return false;
        }

        /// <summary>Index of the prefab in the set (appended if absent); a solid prefab without collider gets a fitted box.</summary>
        static int PrefabIndex(PathPropSet set, GameObject prefab, bool solid)
        {
            int index = set.prefabs.IndexOf(prefab);
            if (index < 0)
            {
                index = set.prefabs.Count;
                set.prefabs.Add(prefab);
                set.colliderBoxes.Add(default);
            }
            if (solid && !set.colliderBoxes[index].IsSet && prefab.GetComponentInChildren<Collider>(true) == null
                && PathColliderBox.Fit(prefab, out Bounds b))
                set.colliderBoxes[index] = new PathPropSet.ColliderBox { center = b.center, size = b.size };
            return index;
        }

        /// <summary>
        /// Gives a zone back to the placers: the region and its hand props are removed (backup + undo first).
        /// Its content stays empty until the placer runs again.
        /// </summary>
        public static void Release(PathPropSet set, int region)
        {
            if (set == null || region < 0 || region >= set.handRegions.Count) return;
            Backup(set);
            Undo.RegisterCompleteObjectUndo(set, "Rendre une zone au placeur");
            PathPropSet.HandRegion r = set.handRegions[region];
            set.handRegions.RemoveAt(region);
            set.handProps.RemoveAll(h => r.Contains(h.position));
            Apply(set);
        }

        /// <summary>Copy of the asset file as it is on disk (pending changes saved first), the 10 latest kept per set.</summary>
        public static string Backup(PathPropSet set)
        {
            string path = AssetDatabase.GetAssetPath(set);
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            AssetDatabase.SaveAssetIfDirty(set);
            Directory.CreateDirectory(BackupFolder);
            string name = Path.GetFileNameWithoutExtension(path);
            string target = Path.Combine(BackupFolder, name + "_" + System.DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".asset");
            File.Copy(path, target, true);
            var old = new List<string>(Directory.GetFiles(BackupFolder, name + "_*.asset"));
            old.Sort(System.StringComparer.Ordinal);
            for (int i = 0; i < old.Count - BackupsKept; i++) File.Delete(old[i]);
            return target;
        }
    }
}
