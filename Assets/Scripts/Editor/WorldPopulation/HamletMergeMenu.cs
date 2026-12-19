using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// Village of La Grange (BUG-20261218-105653, user decision of 2026-12-18): Le Perche and the Ancien Obélisque, whose
    /// fires lie 22 and 36 m from the fire of La Grange, become two quarters of one village. In Game.unity:
    ///   - the houses and lanterns of the two hamlets join La Grange's <see cref="NPCHamlet"/> (key « grange »: its pen,
    ///     its stores and its reputation in the saves stay valid); their keys go to its MergedZoneIds (the save migration,
    ///     <see cref="HamletMerges"/>);
    ///   - every scene reference to the two hamlets (NPCHome.hamlet, PassersTent.hamlet...) and every « hamlet » string
    ///     field holding their key point at the village;
    ///   - their NPCHamlet component is removed; the GameObjects stay (houses, quarter fires, lantern posts, and the name
    ///     the vegetation clearing anchors and the dressing groups use); their fires stay as quarter hearths (daylight
    ///     behaviour, no villager lights them: the evening gathers at La Grange's fire);
    ///   - one tower and one passers' tent: the watchtower and the tent of the merged hamlets are removed when La Grange
    ///     has its own (else theirs is kept and renamed for the village).
    /// The quest zones (Le Perche, Ancien Obélisque, the barn, the forge) are not touched: they stay places.
    /// Dry run first (report only). Apply: Game.unity saved first if modified, a copy in Library/ClaudiusDev/SceneBackups,
    /// then saved after. Re-runnable: a second run finds nothing to merge and only clears what is left over.
    /// </summary>
    public static class HamletMergeMenu
    {
        const string Root = "Tools/Claudius/World/Hameaux/";
        const string BackupFolder = "Library/ClaudiusDev/SceneBackups";
        const string VillageKey = "grange";
        static readonly string[] AbsorbedKeys = { "Le Perche", "Ancien Obelisque" };
        const string TowerPrefix = "Watchtower_", TentPrefix = "PassersTent_";

        [MenuItem(Root + "Village La Grange - fusion : plan (essai à blanc)", priority = 106)]
        static void PlanMenu() => Debug.Log(Run(false));

        [MenuItem(Root + "Village La Grange - fusionner Le Perche et l'Obélisque (sauve la scène)", priority = 107)]
        static void ApplyMenu() => Debug.Log(Run(true));   // no dialog: also run through the MCP (execute_menu_item)

        public static string Run(bool apply)
        {
            var report = new StringBuilder("[Hamlet] Village La Grange — " + (apply ? "fusion" : "plan (essai à blanc)") + "\n");
            if (EditorApplication.isPlayingOrWillChangePlaymode) return report.Append("Pas en Play.").ToString();
            Scene scene = SceneManager.GetActiveScene();
            if (scene.name != "Game") return report.Append("Ouvrir Game.unity (scène active : " + scene.name + ").").ToString();

            var hamlets = new List<NPCHamlet>(Object.FindObjectsByType<NPCHamlet>(FindObjectsInactive.Include, FindObjectsSortMode.None));
            NPCHamlet village = hamlets.Find(h => ZoneIdAliases.Same(HamletStores.KeyOf(h), VillageKey));
            if (village == null) return report.Append("Hameau « " + VillageKey + " » introuvable : rien n'est fait.").ToString();
            var absorbed = new List<NPCHamlet>();
            foreach (NPCHamlet h in hamlets)
                if (h != village && Array.Exists(AbsorbedKeys, k => ZoneIdAliases.Same(HamletStores.KeyOf(h), k))) absorbed.Add(h);

            var absorbedKeys = new List<string>(AbsorbedKeys);   // the known keys too: a re-run still fixes stray strings
            var absorbedNames = new List<string>();
            foreach (string k in AbsorbedKeys) absorbedNames.Add(HamletObjectName(k));
            foreach (NPCHamlet h in absorbed)
            {
                if (!absorbedKeys.Contains(HamletStores.KeyOf(h))) absorbedKeys.Add(HamletStores.KeyOf(h));
                if (!absorbedNames.Contains(h.name)) absorbedNames.Add(h.name);
            }
            Vector3 fire = village.Campfire != null ? village.Campfire.transform.position : village.GatheringPoint;
            report.AppendFormat("Village : {0} (clé « {1} »), feu à ({2:F0}, {3:F0}), {4} maisons, {5} lanternes.\n",
                village.name, HamletStores.KeyOf(village), fire.x, fire.z, Count(village.Homes), Count(village.Lanterns));
            if (absorbed.Count == 0)
                report.Append("Aucun hameau à fusionner (déjà fait ? clés fusionnées : ")
                      .Append(village.MergedZoneIds.Count > 0 ? string.Join(", ", ToArray(village.MergedZoneIds)) : "aucune").Append(").\n");
            foreach (NPCHamlet h in absorbed)
            {
                Vector3 f = h.Campfire != null ? h.Campfire.transform.position : h.GatheringPoint;
                report.AppendFormat("Quartier : {0} (clé « {1} »), feu à {2:F0} m du feu du village, {3} maisons, {4} lanternes.\n",
                    h.name, HamletStores.KeyOf(h), Flat(f - fire), Count(h.Homes), Count(h.Lanterns));
            }
            if (apply && !SaveFirst(scene, "avant_fusion_village")) return report.Append("Rien n'est fait.").ToString();

            int changes = 0;

            // 1. Houses and lanterns of the quarters join the village; their keys are remembered for the saves.
            if (absorbed.Count > 0)
            {
                var homes = new List<NPCHome>();
                var lamps = new List<NightLight>();
                foreach (NPCHome home in village.Homes) if (home != null && !homes.Contains(home)) homes.Add(home);
                foreach (NightLight l in village.Lanterns) if (l != null && !lamps.Contains(l)) lamps.Add(l);
                foreach (NPCHamlet h in absorbed)
                {
                    foreach (NPCHome home in h.Homes) if (home != null && !homes.Contains(home)) homes.Add(home);
                    foreach (NightLight l in h.Lanterns) if (l != null && !lamps.Contains(l)) lamps.Add(l);
                }
                var merged = new List<string>(village.MergedZoneIds);
                foreach (NPCHamlet h in absorbed) if (!merged.Contains(HamletStores.KeyOf(h))) merged.Add(HamletStores.KeyOf(h));
                report.AppendFormat("  {0} : {1} maisons ({2} lits), {3} lanternes ; clés fusionnées : {4}\n",
                    village.name, homes.Count, Beds(homes), lamps.Count, string.Join(", ", merged.ToArray()));
                changes++;
                if (apply)
                {
                    Undo.RecordObject(village, "Fusion du village");
                    village.Setup(village.ZoneId, GatheringOf(village), village.Campfire, lamps, homes);
                    village.SetMergedZoneIds(merged);
                    EditorUtility.SetDirty(village);
                }
            }

            // 2. Every scene reference to a quarter's NPCHamlet, every « hamlet » string field holding its key -> the village.
            changes += Repoint(absorbed, absorbedKeys, village, apply, report);

            // 3. The quarters lose their NPCHamlet (the GameObject, its houses, fire and name stay).
            foreach (NPCHamlet h in absorbed)
            {
                report.Append("  ").Append(h.name).Append(" : composant NPCHamlet retiré (le quartier garde maisons, feu, lanternes)\n");
                changes++;
                if (apply) Undo.DestroyObjectImmediate(h);
            }

            // 4. One watchtower, one passers' tent.
            changes += KeepOne(TowerPrefix, village.name, absorbedNames, apply, report, "tour de guet");
            changes += KeepOne(TentPrefix, village.name, absorbedNames, apply, report, "tente des passants");

            if (apply)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                bool saved = EditorSceneManager.SaveScene(scene);
                report.AppendFormat("{0} changement(s) appliqué(s), scène {1}.\n", changes, saved ? "sauvée" : "NON sauvée (à sauver à la main)");
                report.Append("Ensuite : Play, console F11 « hameaux habitants » (habitants par hameau), charger une ancienne partie " +
                              "(réserves, réputation, caisse du village fusionnées : ligne « [SaveGame] Hameaux fusionnés » dans la console).");
            }
            else report.AppendFormat("{0} changement(s) à appliquer.", changes);
            return report.ToString();
        }

        // ───────────────────────── References ─────────────────────────

        static int Repoint(List<NPCHamlet> absorbed, List<string> keys, NPCHamlet village, bool apply, StringBuilder report)
        {
            if (absorbed.Count == 0 && keys.Count == 0) return 0;
            var targets = new HashSet<Object>();
            foreach (NPCHamlet h in absorbed) targets.Add(h);
            string villageKey = HamletStores.KeyOf(village);
            int changes = 0;
            foreach (MonoBehaviour mb in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (mb == null || mb is NPCHamlet || !MayReferToHamlets(mb.GetType())) continue;
                var so = new SerializedObject(mb);
                SerializedProperty it = so.GetIterator();
                bool dirty = false;
                while (it.Next(true))
                {
                    if (it.propertyType == SerializedPropertyType.ObjectReference)
                    {
                        if (it.objectReferenceValue == null || !targets.Contains(it.objectReferenceValue)) continue;
                        report.AppendFormat("  {0} ({1}) : {2} -> {3}\n", PathOf(mb.transform), mb.GetType().Name, it.propertyPath, village.name);
                        changes++;
                        if (apply) { it.objectReferenceValue = village; dirty = true; }
                    }
                    else if (it.propertyType == SerializedPropertyType.String
                             && it.name.IndexOf("hamlet", StringComparison.OrdinalIgnoreCase) >= 0
                             && keys.Exists(k => ZoneIdAliases.Same(k, it.stringValue)))
                    {
                        report.AppendFormat("  {0} ({1}) : {2} « {3} » -> « {4} »\n", PathOf(mb.transform), mb.GetType().Name,
                            it.propertyPath, it.stringValue, villageKey);
                        changes++;
                        if (apply) { it.stringValue = villageKey; dirty = true; }
                    }
                }
                if (dirty)
                {
                    Undo.RecordObject(mb, "Fusion du village");
                    so.ApplyModifiedProperties();
                }
            }
            return changes;
        }

        static readonly Dictionary<Type, bool> typeCache = new Dictionary<Type, bool>();

        /// <summary>The type serializes (maybe nested, in a list) an NPCHamlet reference or a string field named « …hamlet… ».</summary>
        static bool MayReferToHamlets(Type t)
        {
            if (typeCache.TryGetValue(t, out bool known)) return known;
            typeCache[t] = false;   // cycles
            bool found = Scan(t, 0);
            typeCache[t] = found;
            return found;
        }

        static bool Scan(Type t, int depth)
        {
            if (t == null || depth > 3) return false;
            for (Type k = t; k != null && k != typeof(MonoBehaviour) && k != typeof(object); k = k.BaseType)
                foreach (FieldInfo f in k.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (!f.IsPublic && f.GetCustomAttribute<SerializeField>() == null) continue;
                    if (f.IsNotSerialized) continue;
                    Type ft = Element(f.FieldType);
                    if (typeof(NPCHamlet).IsAssignableFrom(ft)) return true;
                    if (ft == typeof(string) && f.Name.IndexOf("hamlet", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                    if (!ft.IsPrimitive && !ft.IsEnum && ft != typeof(string) && !typeof(Object).IsAssignableFrom(ft)
                        && ft.IsSerializable && ft.Namespace != "UnityEngine" && Scan(ft, depth + 1))
                        return true;
                }
            return false;
        }

        static Type Element(Type t)
        {
            if (t.IsArray) return t.GetElementType();
            if (t.IsGenericType && typeof(IList).IsAssignableFrom(t)) return t.GetGenericArguments()[0];
            return t;
        }

        // ───────────────────────── Tower, tent ─────────────────────────

        /// <summary>
        /// Objects named prefix + a quarter's name (« Watchtower_Hamlet_Le_Perche »): removed when the village has its own
        /// (prefix + village name), else the first one is renamed for the village and the others removed.
        /// </summary>
        static int KeepOne(string prefix, string villageName, List<string> quarterNames, bool apply, StringBuilder report, string what)
        {
            bool villageHasOne = FindRoots(prefix + villageName).Count > 0;
            int changes = 0;
            foreach (string q in quarterNames)
                foreach (GameObject go in FindRoots(prefix + q))
                {
                    changes++;
                    if (!villageHasOne)
                    {
                        report.AppendFormat("  {0} : gardée comme {1} du village, renommée {2}\n", PathOf(go.transform), what, prefix + villageName);
                        villageHasOne = true;
                        if (apply) { Undo.RecordObject(go, "Fusion du village"); go.name = prefix + villageName; }
                        continue;
                    }
                    report.AppendFormat("  {0} : {1} en trop, retirée\n", PathOf(go.transform), what);
                    if (apply) Undo.DestroyObjectImmediate(go);
                }
            return changes;
        }

        static List<GameObject> FindRoots(string name)
        {
            var list = new List<GameObject>();
            foreach (Transform t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (t != null && t.name == name) list.Add(t.gameObject);
            // nested copies (a renamed child inside another match) are not expected; keep the outermost only
            list.RemoveAll(g => list.Exists(o => o != g && g.transform.IsChildOf(o.transform)));
            return list;
        }

        // ───────────────────────── Helpers ─────────────────────────

        /// <summary>Hamlet GameObject name the home placer gives a zone (NPCHomePlacer: « Le Perche » -> Hamlet_Le_Perche).</summary>
        static string HamletObjectName(string zone)
        {
            var sb = new StringBuilder();
            foreach (char c in zone) sb.Append(char.IsLetterOrDigit(c) ? c : '_');
            string label = sb.ToString();
            return "Hamlet_" + (label.Length > 0 ? char.ToUpperInvariant(label[0]) + label.Substring(1) : label);
        }

        static Transform GatheringOf(NPCHamlet hm)
        {
            var so = new SerializedObject(hm);
            SerializedProperty p = so.FindProperty("gatheringPoint");
            return p != null ? p.objectReferenceValue as Transform : null;
        }

        static bool SaveFirst(Scene scene, string tag)
        {
            if (scene.isDirty && !EditorSceneManager.SaveScene(scene)) { Debug.LogError("[Hamlet] La scène n'a pas pu être sauvée."); return false; }
            try
            {
                Directory.CreateDirectory(BackupFolder);
                string copy = $"{BackupFolder}/{scene.name}_{DateTime.Now:yyyyMMdd_HHmmss}_{tag}.unity";
                File.Copy(scene.path, copy, true);
                Debug.Log("[Hamlet] Copie de la scène : " + copy);
            }
            catch (Exception e) { Debug.LogWarning("[Hamlet] Copie de sauvegarde impossible : " + e.Message); }
            return true;
        }

        static int Count<T>(IReadOnlyList<T> list) where T : Object
        {
            int n = 0;
            foreach (T x in list) if (x != null) n++;
            return n;
        }

        static int Beds(List<NPCHome> homes)
        {
            int n = 0;
            foreach (NPCHome h in homes) n += h.Capacity;
            return n;
        }

        static string[] ToArray(IReadOnlyList<string> list)
        {
            var a = new string[list.Count];
            for (int i = 0; i < a.Length; i++) a[i] = list[i];
            return a;
        }

        static string PathOf(Transform t)
        {
            var sb = new StringBuilder(t.name);
            for (Transform p = t.parent; p != null; p = p.parent) sb.Insert(0, p.name + "/");
            return sb.ToString();
        }

        static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
    }
}
