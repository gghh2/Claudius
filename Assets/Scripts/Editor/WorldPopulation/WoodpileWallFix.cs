using System.Collections.Generic;
using Claudius.EditorTools.Paths;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// BUG-20261217-215514 « il casse sa maison à la hache ? »: the hamlet dressing laid the firewood piles of the round
    /// huts (and of half the stilt huts) turned a quarter the wrong way, the chopping block (Prop_Firewood « Block »)
    /// inside the hut or under its floor; the splitter of the Woodpile chore then chopped at the wall from outside.
    /// The placer is fixed for its next run (HamletDressingPlacer); this menu fixes the set as it is now, without
    /// re-running the dressing: each pile whose block is walled in (<see cref="BuildingEnclosure"/>) is turned on the
    /// spot (half a turn, else a quarter either way) to the first turn where its block is free and its stack does not
    /// cut into the house; then the axes are laid again on the blocks (« Outils posés - Placer »).
    /// Re-runnable: a pile already right is left alone. Backup of the set first (Library/ClaudiusDev/PropEditBackups).
    /// Needs Game.unity open (the houses' colliders). The check menu only reports.
    /// </summary>
    public static class WoodpileWallFix
    {
        const string SetPath = "Assets/Settings/Hamlets/HamletPropSet.asset";
        const string Firewood = "Prop_Firewood";
        static readonly float[] Turns = { 180f, 90f, -90f };

        [MenuItem("Tools/Claudius/World/Hameaux/Tas de bois - vérifier les billots (rapport)", priority = 125)]
        public static void Check() => Run(false);

        [MenuItem("Tools/Claudius/World/Hameaux/Tas de bois - sortir les billots des maisons", priority = 126)]
        public static void Fix() => Run(true);

        static void Run(bool apply)
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[Woodpile] Pas en Play."); return; }
            if (PropEditWindow.SessionOpen) { Debug.LogWarning("[Woodpile] Une zone de l'éditeur de props est ouverte : la valider ou l'annuler d'abord."); return; }
            var set = AssetDatabase.LoadAssetAtPath<PathPropSet>(SetPath);
            if (set == null) { Debug.LogWarning("[Woodpile] " + SetPath + " absent."); return; }
            if (apply) NavMeshDirtyZones.MarkHamlets("billots des tas de bois");
            if (Object.FindObjectsByType<NPCHome>(FindObjectsSortMode.None).Length == 0)
            {
                Debug.LogWarning("[Woodpile] Aucune maison de PNJ dans la scène ouverte : ouvrir Game.unity.");
                return;
            }
            int prefab = -1;
            for (int p = 0; p < set.prefabs.Count; p++) if (set.prefabs[p] != null && set.prefabs[p].name == Firewood) { prefab = p; break; }
            if (prefab < 0) { Debug.Log("[Woodpile] Aucun tas de bois dans le set."); return; }
            if (!TryPart(set.prefabs[prefab], "Block", out Bounds block) || !TryPart(set.prefabs[prefab], "Stack", out Bounds stack))
            {
                Debug.LogWarning("[Woodpile] " + Firewood + " sans ses parties Block / Stack (Colliders) : rien fait.");
                return;
            }
            Physics.SyncTransforms();

            bool backedUp = false;
            int piles = 0, walled = 0, turned = 0, stuck = 0;
            for (int i = 0; i < set.InstanceCount; i++)
            {
                PathPropSet.Instance inst = set.Get(i);
                if (inst.prefab != prefab) continue;
                piles++;
                if (!Bad(inst.position, inst.rotation, inst.scale, block)) continue;
                walled++;
                Quaternion best = inst.rotation;
                bool found = false, fallback = false;
                foreach (float turn in Turns)
                {
                    Quaternion r = Quaternion.Euler(0f, turn, 0f) * inst.rotation;
                    if (Bad(inst.position, r, inst.scale, block)) continue;
                    if (!CutsIn(inst.position, r, inst.scale, stack)) { best = r; found = true; break; }
                    if (!fallback) { best = r; fallback = true; }
                }
                string where = $"({inst.position.x:F1}, {inst.position.z:F1}) près de {NearestHome(inst.position)}";
                if (!found && !fallback)
                {
                    stuck++;
                    Debug.LogWarning($"[Woodpile] Billot dans un mur {where} : aucun quart de tour ne le sort, à déplacer à la main (Éditer les props).");
                    continue;
                }
                float from = inst.rotation.eulerAngles.y, to = best.eulerAngles.y;
                Debug.Log($"[Woodpile] Billot dans un mur {where} : {(apply ? "tourné" : "à tourner")} de {from:F0}° à {to:F0}°"
                          + (found ? "" : " (la pile touche encore le mur)"));
                if (!apply) continue;
                if (!backedUp)
                {
                    PropHandLayer.Backup(set);
                    Undo.RegisterCompleteObjectUndo(set, "Tas de bois - billots");
                    backedUp = true;
                }
                WriteRotation(set, i, best);
                if ((inst.flags & PathPropSet.FlagHand) != 0) UpdateHandProp(set, set.prefabs[prefab], inst.position, best);
                turned++;
            }

            string summary = $"[Woodpile] {piles} tas de bois, {walled} billot(s) dans un mur, {turned} tourné(s), {stuck} à reprendre à la main.";
            if (!apply || turned == 0) { Debug.Log(summary + (apply ? "" : " (rapport seul)")); return; }
            EditorUtility.SetDirty(set);
            AssetDatabase.SaveAssetIfDirty(set);
            Debug.Log(summary + " Les haches sont reposées sur les billots :");
            ChoreToolDecorPlacer.Place();   // re-lays the axes across the blocks where they now are (and saves, re-applies the hand layer)
            foreach (PathPropRenderer r in Object.FindObjectsByType<PathPropRenderer>(FindObjectsSortMode.None))
                if (r != null && r.set == set) r.Build();
            SceneView.RepaintAll();
        }

        /// <summary>The pile's block, so turned, is walled in or under a low floor.</summary>
        static bool Bad(Vector3 position, Quaternion rotation, Vector3 scale, Bounds block)
        {
            Vector3 p = Matrix4x4.TRS(position, rotation, scale).MultiplyPoint3x4(block.center);
            p.y = Height(p.x, p.z, position.y);
            return BuildingEnclosure.IsWalledIn(p) || BuildingEnclosure.IsUnderLowCover(p);
        }

        /// <summary>The pile's stack, so turned, cuts into a building (its core: leaning on a wall is fine).</summary>
        static bool CutsIn(Vector3 position, Quaternion rotation, Vector3 scale, Bounds stack)
        {
            Matrix4x4 m = Matrix4x4.TRS(position, rotation, scale);
            Vector3 c = m.MultiplyPoint3x4(stack.center) + Vector3.up * 0.1f;
            Vector3 half = Vector3.Scale(stack.extents, new Vector3(Mathf.Abs(scale.x) * 0.85f, Mathf.Abs(scale.y) * 0.7f, Mathf.Abs(scale.z) * 0.5f));
            foreach (Collider col in Physics.OverlapBox(c, half, rotation, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                if (!(col is TerrainCollider)) return true;
            return false;
        }

        static void WriteRotation(PathPropSet set, int index, Quaternion r)
        {
            int o = index * PathPropSet.Stride + 16;
            float[] f = { r.x, r.y, r.z, r.w };
            for (int k = 0; k < 4; k++) System.Buffer.BlockCopy(System.BitConverter.GetBytes(f[k]), 0, set.data, o + k * 4, 4);
        }

        /// <summary>A hand-placed pile (Éditer les props): its hand prop turns too, or the next re-apply would undo it.</summary>
        static void UpdateHandProp(PathPropSet set, GameObject prefab, Vector3 position, Quaternion r)
        {
            if (set.handProps == null) return;
            for (int h = 0; h < set.handProps.Count; h++)
            {
                PathPropSet.HandProp hp = set.handProps[h];
                if (hp.prefab != prefab || (hp.position - position).sqrMagnitude > 1e-4f) continue;
                hp.rotation = r;
                set.handProps[h] = hp;
                return;
            }
        }

        /// <summary>Bounds, in prefab root space, of the box collider(s) of the part named <paramref name="part"/>.</summary>
        static bool TryPart(GameObject prefab, string part, out Bounds result)
        {
            result = default;
            bool found = false;
            Transform root = prefab.transform;
            foreach (Transform t in prefab.GetComponentsInChildren<Transform>(true))
            {
                if (t.name != part) continue;
                foreach (BoxCollider bc in t.GetComponentsInChildren<BoxCollider>(true))
                {
                    Vector3 c = bc.center, e = bc.size * 0.5f;
                    for (int i = 0; i < 8; i++)
                    {
                        Vector3 corner = c + Vector3.Scale(e, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                        Vector3 p = root.InverseTransformPoint(bc.transform.TransformPoint(corner));
                        if (!found) { result = new Bounds(p, Vector3.zero); found = true; }
                        else result.Encapsulate(p);
                    }
                }
            }
            return found;
        }

        static string NearestHome(Vector3 p)
        {
            NPCHome best = null;
            float bestSq = float.MaxValue;
            foreach (NPCHome h in Object.FindObjectsByType<NPCHome>(FindObjectsSortMode.None))
            {
                Vector3 d = h.transform.position - p;
                d.y = 0f;
                if (d.sqrMagnitude < bestSq) { bestSq = d.sqrMagnitude; best = h; }
            }
            return best != null ? $"{(best.transform.parent != null ? best.transform.parent.name + "/" : "")}{best.name} ({Mathf.Sqrt(bestSq):F1} m)" : "aucune maison";
        }

        static float Height(float x, float z, float fallback)
        {
            foreach (Terrain t in Terrain.activeTerrains)
            {
                if (t == null || t.terrainData == null) continue;
                Vector3 o = t.transform.position, s = t.terrainData.size;
                if (x >= o.x && x <= o.x + s.x && z >= o.z && z <= o.z + s.z) return t.SampleHeight(new Vector3(x, 0f, z)) + o.y;
            }
            return fallback;
        }
    }
}
