using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Paths
{
    /// <summary>
    /// Tools/Claudius/Paths/Dalles - recaler sur le sol: re-seats every paving slab (PathPaving_*) already stored in the
    /// prop sets (<see cref="PathPropSet"/>: placer props and hand props of the zones tuned by hand) with
    /// <see cref="PavingGroundFit"/>, the rule Dress Paths now uses. Nothing else is regenerated. Each slab keeps its
    /// x, z, heading and scale; its tilt and height follow the ground. A slab that does not fit gets the smaller size,
    /// else it is removed. Per set changed: backup in Library/ClaudiusDev/PropEditBackups, one undo step.
    /// Refused while a zone of the prop editor is open (its indices would no longer match). Re-runnable: a second run
    /// changes nothing. The dry run only reports.
    /// </summary>
    public static class PavingRealignMenu
    {
        const string Menu = "Tools/Claudius/Paths/";
        const string UndoName = "Dalles - recaler sur le sol";
        const float MovedEpsilon = 0.002f;     // m
        const float TurnedEpsilon = 0.05f;     // deg

        [MenuItem(Menu + "Dalles - recaler sur le sol", priority = 12)]
        static void RealignMenu() { Realign(false); }

        [MenuItem(Menu + "Dalles - recaler sur le sol (simulation)", priority = 13)]
        static void DryRunMenu() { Realign(true); }

        class Tally
        {
            public int total, moved, smaller, removed, unchanged, offTerrain;
            public float worstBefore;   // deepest the old top went under the ground (m)
            public readonly List<string> removedAt = new List<string>();
        }

        public static string Realign(bool dryRun)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return Fail("[Paths] Dalles : quitter le mode Play d'abord.");
            if (PropEditWindow.SessionOpen)
                return Fail("[Paths] Dalles - recaler sur le sol : refusé, une zone de l'éditeur de props est ouverte. "
                            + "Valider ou Annuler la zone d'abord (Tools > Claudius > Éditeur de props), puis relancer.");
            if (Terrain.activeTerrains.Length == 0) return Fail("[Paths] Dalles : aucun terrain chargé (ouvrir Game.unity).");

            PathDressingSettings s = PathDressingSettings.LoadOrCreate();
            PavingGroundFit.Params prm = PavingGroundFit.Params.From(s);
            var report = new StringBuilder("[Paths] Dalles - recaler sur le sol" + (dryRun ? " (simulation, rien n'est écrit)" : "") + "\n");
            int sets = 0;
            if (!dryRun)
            {
                Undo.IncrementCurrentGroup();
                Undo.SetCurrentGroupName(UndoName);
            }
            int group = Undo.GetCurrentGroup();

            foreach (string guid in AssetDatabase.FindAssets("t:PathPropSet"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var set = AssetDatabase.LoadAssetAtPath<PathPropSet>(path);
                if (set == null || set.data == null || set.prefabs == null) continue;
                var paving = new HashSet<int>();
                for (int i = 0; i < set.prefabs.Count; i++)
                    if (PavingGroundFit.IsPaving(set.prefabs[i], s.pavingPrefab)) paving.Add(i);
                bool handPaving = set.handProps != null && set.handProps.Exists(h => PavingGroundFit.IsPaving(h.prefab, s.pavingPrefab));
                if (paving.Count == 0 && !handPaving) continue;

                var t = new Tally();
                byte[] data = RealignData(set, paving, prm, t, out List<PathPropSet.Chunk> chunks);
                List<PathPropSet.HandProp> hand = RealignHand(set, s.pavingPrefab, prm, t);
                sets++;
                report.AppendFormat("  {0} : {1} dalles, {2} recalées (dont {3} réduites), {4} retirées, {5} déjà bien posées{6}. "
                                    + "Avant : jusqu'à {7:0.00} m sous le sol.\n",
                                    set.name, t.total, t.moved, t.smaller, t.removed, t.unchanged,
                                    t.offTerrain > 0 ? ", " + t.offTerrain + " hors terrain laissées telles quelles" : "", t.worstBefore);
                if (t.removedAt.Count > 0)
                    report.Append("    retirées à : ").Append(string.Join(" ; ", t.removedAt.GetRange(0, Mathf.Min(30, t.removedAt.Count))))
                          .Append(t.removedAt.Count > 30 ? " ..." : "").Append('\n');
                if (dryRun || t.moved + t.removed == 0) continue;

                string backup = PropHandLayer.Backup(set);
                Undo.RegisterCompleteObjectUndo(set, UndoName);
                set.data = data;      // a new array: the renderers rebuild (also after an undo)
                set.chunks = chunks;
                if (hand != null) set.handProps = hand;
                EditorUtility.SetDirty(set);
                AssetDatabase.SaveAssetIfDirty(set);
                // Hand instances come from handProps: re-applied (the regions are unchanged, nothing else is dropped).
                PropHandLayer.Apply(set);
                foreach (PathPropRenderer r in Object.FindObjectsByType<PathPropRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (r != null && r.set == set) r.Build();
                if (backup != null) report.Append("    copie : ").Append(backup).Append('\n');
            }
            if (!dryRun) Undo.CollapseUndoOperations(group);
            if (sets == 0) report.Append("  Aucune dalle dans les jeux de props.\n");
            else if (!dryRun) report.Append("  Ctrl+Z annule. Relancer l'outil ne change plus rien.");
            Debug.Log(report.ToString());
            return report.ToString();
        }

        /// <summary>Placer instances (hand instances copied as they are: <see cref="PropHandLayer.Apply"/> rewrites them).</summary>
        static byte[] RealignData(PathPropSet set, HashSet<int> paving, PavingGroundFit.Params prm, Tally t, out List<PathPropSet.Chunk> chunks)
        {
            var buffer = new List<byte>(set.data.Length);
            chunks = new List<PathPropSet.Chunk>();
            foreach (PathPropSet.Chunk c in set.chunks)
            {
                int start = buffer.Count / PathPropSet.Stride;
                Bounds b = c.bounds;
                for (int i = c.start; i < c.start + c.count && i < set.InstanceCount; i++)
                {
                    PathPropSet.Instance inst = set.Get(i);
                    if ((inst.flags & PathPropSet.FlagHand) == 0 && paving.Contains(inst.prefab))
                    {
                        GameObject prefab = set.prefabs[inst.prefab];
                        if (!Seat(prefab, ref inst.position, ref inst.rotation, ref inst.scale, prm, t)) continue;
                        b.Encapsulate(inst.position);
                    }
                    PathPropSet.Write(buffer, inst.prefab, inst.flags, inst.position, inst.rotation, inst.scale, inst.story);
                }
                int count = buffer.Count / PathPropSet.Stride - start;
                if (count > 0) chunks.Add(new PathPropSet.Chunk { bounds = b, start = start, count = count });
            }
            return buffer.ToArray();
        }

        /// <summary>Hand props (zones tuned by hand); null when there are none to change.</summary>
        static List<PathPropSet.HandProp> RealignHand(PathPropSet set, GameObject settingsPaving, PavingGroundFit.Params prm, Tally t)
        {
            if (set.handProps == null || set.handProps.Count == 0) return null;
            var list = new List<PathPropSet.HandProp>(set.handProps.Count);
            foreach (PathPropSet.HandProp h0 in set.handProps)
            {
                PathPropSet.HandProp h = h0;
                if (PavingGroundFit.IsPaving(h.prefab, settingsPaving) && !Seat(h.prefab, ref h.position, ref h.rotation, ref h.scale, prm, t))
                    continue;
                list.Add(h);
            }
            return list;
        }

        /// <summary>False: the slab is removed. Off-terrain slabs are kept untouched.</summary>
        static bool Seat(GameObject prefab, ref Vector3 position, ref Quaternion rotation, ref Vector3 scale, PavingGroundFit.Params prm, Tally t)
        {
            t.total++;
            Bounds local = PavingGroundFit.PrefabBounds(prefab);
            t.worstBefore = Mathf.Max(t.worstBefore, Buried(local, position, rotation, scale));
            Quaternion yaw = PavingGroundFit.YawOf(rotation);
            PavingGroundFit.Status st = PavingGroundFit.Fit(local, scale, position, yaw, prm, out PavingGroundFit.Result r);
            switch (st)
            {
                case PavingGroundFit.Status.NoGround:
                    t.offTerrain++;
                    return true;
                case PavingGroundFit.Status.TooRough:
                    t.removed++;
                    t.removedAt.Add(position.ToString("F0"));
                    return false;
            }
            bool changed = Mathf.Abs(r.position.y - position.y) > MovedEpsilon || Quaternion.Angle(r.rotation, rotation) > TurnedEpsilon
                           || (r.scale - scale).sqrMagnitude > 1e-6f;
            if (!changed) { t.unchanged++; return true; }
            t.moved++;
            if (st == PavingGroundFit.Status.Smaller) t.smaller++;
            position = r.position;
            rotation = r.rotation;
            scale = r.scale;
            return true;
        }

        /// <summary>How far (m) the ground rises above the slab's top at worst, on a 5 x 5 grid of its footprint (report only).</summary>
        static float Buried(Bounds local, Vector3 position, Quaternion rotation, Vector3 scale)
        {
            float worst = 0f;
            for (int j = 0; j < 5; j++)
                for (int i = 0; i < 5; i++)
                {
                    Vector3 q = new Vector3(local.center.x + local.extents.x * 0.92f * (i / 2f - 1f), local.max.y,
                                            local.center.z + local.extents.z * 0.92f * (j / 2f - 1f));
                    Vector3 w = position + rotation * Vector3.Scale(q, scale);
                    float g = TerrainQuery.Height(w.x, w.z);
                    if (!float.IsNaN(g)) worst = Mathf.Max(worst, g - w.y);
                }
            return worst;
        }

        static string Fail(string message)
        {
            Debug.LogError(message);
            if (SceneView.lastActiveSceneView != null) SceneView.lastActiveSceneView.ShowNotification(new GUIContent(message), 6f);
            return message;
        }
    }
}
