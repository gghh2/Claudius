using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Claudius.EditorTools.Paths
{
    /// <summary>
    /// Tools/Claudius/Éditeur de props (also Window/Claudius and the Scene view overlay <see cref="PropEditOverlay"/>): hand editing of the data props (<see cref="PathPropSet"/> drawn by
    /// <see cref="PathPropRenderer"/>: path dressing, vignettes, hamlet dressing).
    ///   - Open a zone (circle around the scene-view pivot or a hamlet): its instances become real prefab instances
    ///     (<see cref="PropEditItem"/>) under "_EditProps" in a separate, unsaved, additive scene (Game.unity stays
    ///     clean); the renderer hides the originals meanwhile.
    ///   - Edit with the usual tools (move, rotate, scale, delete, Ctrl+D, drag a prefab in), palette, snap to ground.
    ///   - Commit: per set that changed, backup of the asset, undo record, the zone becomes a hand region and its
    ///     props hand props (<see cref="PropHandLayer"/>), which the placers re-apply after every run.
    ///     Cancel: nothing written.
    /// Play is refused while a zone is open. After a script reload the open zone is recovered from the edit scene.
    /// </summary>
    public class PropEditWindow : EditorWindow
    {
        const string RootName = "_EditProps";
        const string KeyCenter = "Claudius.PropEdit.Center";
        const string KeyRadius = "Claudius.PropEdit.Radius";
        const string KeySets = "Claudius.PropEdit.Sets";        // asset paths of the sets opened, '|' separated
        const string KeyPrevActive = "Claudius.PropEdit.PrevActive";
        const int WarnCount = 1500;

        Vector3 center;
        float radius = 25f;
        readonly Dictionary<PathPropSet, bool> setOn = new Dictionary<PathPropSet, bool>();
        int targetSet;
        int hamletPick = -1;
        Vector2 scroll;
        string previewKey;
        int previewCount;

        // Kept apart from the Tools/Claudius/World clutter: first entry of Tools/Claudius (Ctrl+Shift+E), Window/Claudius,
        // and the Scene view overlay (PropEditOverlay).
        [MenuItem("Tools/Claudius/Éditeur de props... %#e", priority = -100)]
        [MenuItem("Window/Claudius/Éditeur de props", priority = 3000)]
        public static void OpenWindow() => GetWindow<PropEditWindow>("Éditer les props");

        // ---------------------------------------------------------------- session state (in the edit scene)

        public static GameObject FindRoot()
        {
            for (int s = 0; s < SceneManager.sceneCount; s++)
            {
                Scene scene = SceneManager.GetSceneAt(s);
                if (!scene.isLoaded) continue;
                foreach (GameObject go in scene.GetRootGameObjects()) if (go.name == RootName) return go;
            }
            return null;
        }

        public static bool SessionOpen => FindRoot() != null;

        static Vector3 SessionCenter => SessionState.GetVector3(KeyCenter, Vector3.zero);
        static float SessionRadius => SessionState.GetFloat(KeyRadius, 0f);

        /// <summary>Hides again every original of the open zone (a script reload resets the renderers). The whole
        /// stored circle, not only the items still in the edit scene: a prop deleted in the session stays hidden.</summary>
        internal static void HideOpenZone()
        {
            if (!SessionOpen) return;
            Vector3 c = SessionCenter;
            float r = SessionRadius;
            foreach (string path in SessionState.GetString(KeySets, "").Split('|'))
            {
                var set = AssetDatabase.LoadAssetAtPath<PathPropSet>(path);
                PathPropRenderer renderer = set != null ? RendererOf(set) : null;
                if (renderer == null) continue;
                foreach (int i in InZone(set, c, r)) renderer.SetInstanceHidden(i, true);
            }
        }

        static PathPropRenderer RendererOf(PathPropSet set)
        {
            foreach (PathPropRenderer r in Object.FindObjectsByType<PathPropRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (r != null && r.set == set) return r;
            return null;
        }

        static List<PathPropRenderer> Renderers()
        {
            var list = new List<PathPropRenderer>();
            foreach (PathPropRenderer r in Object.FindObjectsByType<PathPropRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (r != null && r.set != null && !list.Exists(x => x.set == r.set)) list.Add(r);
            list.Sort((a, b) => string.CompareOrdinal(a.set.name, b.set.name));
            return list;
        }

        static bool Inside(Vector3 p, Vector3 c, float r)
        {
            float dx = p.x - c.x, dz = p.z - c.z;
            return dx * dx + dz * dz <= r * r;
        }

        // ---------------------------------------------------------------- GUI

        void OnEnable()
        {
            SceneView.duringSceneGui += OnSceneGUI;
            if (SceneView.lastActiveSceneView != null && center == Vector3.zero) center = SceneView.lastActiveSceneView.pivot;
        }

        void OnDisable() => SceneView.duringSceneGui -= OnSceneGUI;

        void OnInspectorUpdate() => Repaint();

        void OnGUI()
        {
            if (EditorApplication.isPlaying) { EditorGUILayout.HelpBox("Pas en mode Play.", MessageType.Info); return; }
            List<PathPropRenderer> renderers = Renderers();
            if (renderers.Count == 0) { EditorGUILayout.HelpBox("Aucun PathPropRenderer dans la scène.", MessageType.Warning); return; }
            scroll = EditorGUILayout.BeginScrollView(scroll);
            if (SessionOpen) SessionGUI(renderers); else ZoneGUI(renderers);
            EditorGUILayout.Space();
            RegionsGUI(renderers);
            EditorGUILayout.EndScrollView();
        }

        void ZoneGUI(List<PathPropRenderer> renderers)
        {
            EditorGUILayout.LabelField("Zone à éditer", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                center = EditorGUILayout.Vector3Field("Centre", center);
                if (GUILayout.Button("Centre = vue", GUILayout.Width(90)) && SceneView.lastActiveSceneView != null)
                    center = SceneView.lastActiveSceneView.pivot;
            }
            var hamlets = new List<NPCHamlet>(Object.FindObjectsByType<NPCHamlet>(FindObjectsSortMode.None));
            hamlets.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            var names = new string[hamlets.Count + 1];
            names[0] = "(hameau...)";
            for (int i = 0; i < hamlets.Count; i++) names[i + 1] = hamlets[i].name;
            int pick = EditorGUILayout.Popup("Centrer sur", hamletPick + 1, names) - 1;
            if (pick != hamletPick && pick >= 0)
            {
                NPCHamlet h = hamlets[pick];
                center = h.Campfire != null ? h.Campfire.transform.position : h.transform.position;
                SceneView.lastActiveSceneView?.LookAt(center);
            }
            hamletPick = pick;
            radius = EditorGUILayout.Slider("Rayon (m)", radius, 3f, 80f);

            EditorGUILayout.LabelField("Jeux de props chargés", EditorStyles.boldLabel);
            foreach (PathPropRenderer r in renderers)
            {
                if (!setOn.ContainsKey(r.set)) setOn[r.set] = true;
                setOn[r.set] = EditorGUILayout.ToggleLeft(r.set.name + "  (" + r.name + ")", setOn[r.set]);
            }

            string key = center.ToString("F2") + radius.ToString("F2");
            foreach (var kv in setOn) key += kv.Value ? kv.Key.GetInstanceID().ToString() : "-";
            if (key != previewKey)
            {
                previewKey = key;
                previewCount = 0;
                foreach (PathPropRenderer r in renderers)
                    if (setOn[r.set]) previewCount += InZone(r.set, center, radius).Count;
            }
            EditorGUILayout.HelpBox(previewCount + " props dans la zone. Ils deviennent des objets éditables dans une scène à part, "
                                    + "non sauvegardée : Game.unity n'est pas modifiée.", MessageType.None);
            using (new EditorGUI.DisabledScope(!AnySetOn()))
                if (GUILayout.Button("Ouvrir la zone", GUILayout.Height(28))) OpenZone(renderers);
        }

        bool AnySetOn()
        {
            foreach (bool on in setOn.Values) if (on) return true;
            return false;
        }

        void SessionGUI(List<PathPropRenderer> renderers)
        {
            GameObject root = FindRoot();
            EditorGUILayout.LabelField("Zone ouverte", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Centre " + SessionCenter.ToString("F1") + ", rayon " + SessionRadius.ToString("F0") + " m");
            int items = root.GetComponentsInChildren<PropEditItem>(true).Length;
            EditorGUILayout.LabelField(items + " props édités sous " + RootName);
            if (GUILayout.Button("Sélectionner la racine")) { Selection.activeGameObject = root; EditorGUIUtility.PingObject(root); }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Ajouter un prop", EditorStyles.boldLabel);
            var sets = new List<PathPropSet>();
            foreach (PathPropRenderer r in renderers) sets.Add(r.set);
            var setNames = sets.ConvertAll(s => s.name).ToArray();
            targetSet = Mathf.Clamp(EditorGUILayout.Popup("Jeu cible", targetSet, setNames), 0, sets.Count - 1);
            PathPropSet target = sets[targetSet];
            EditorGUILayout.HelpBox("Un clic pose le prop au centre de la vue, au sol. Un prefab glissé depuis le projet "
                                    + "dans la scène va aussi dans le jeu cible.", MessageType.None);
            var seen = new HashSet<GameObject>();
            var palette = new List<GameObject>();
            foreach (GameObject p in target.prefabs) if (p != null && seen.Add(p)) palette.Add(p);
            palette.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            int col = 0;
            EditorGUILayout.BeginHorizontal();
            foreach (GameObject p in palette)
            {
                if (GUILayout.Button(p.name, GUILayout.MinWidth(120))) AddProp(root, target, p);
                if (++col % 2 == 0) { EditorGUILayout.EndHorizontal(); EditorGUILayout.BeginHorizontal(); }
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space();
            if (GUILayout.Button("Poser la sélection au sol")) SnapSelection();

            EditorGUILayout.Space();
            using (new EditorGUILayout.HorizontalScope())
            {
                GUI.backgroundColor = new Color(0.6f, 1f, 0.6f);
                if (GUILayout.Button("Valider", GUILayout.Height(30))) { Commit(target); GUIUtility.ExitGUI(); }
                GUI.backgroundColor = new Color(1f, 0.7f, 0.7f);
                if (GUILayout.Button("Annuler", GUILayout.Height(30))
                    && EditorUtility.DisplayDialog("Annuler l'édition", "Abandonner les changements de cette zone ?", "Abandonner", "Continuer"))
                {
                    CloseSession();
                    GUIUtility.ExitGUI();
                }
                GUI.backgroundColor = Color.white;
            }
        }

        void RegionsGUI(List<PathPropRenderer> renderers)
        {
            EditorGUILayout.LabelField("Zones figées à la main", EditorStyles.boldLabel);
            bool any = false;
            foreach (PathPropRenderer r in renderers)
            {
                PathPropSet set = r.set;
                if (set.handRegions == null) continue;
                for (int i = 0; i < set.handRegions.Count; i++)
                {
                    any = true;
                    PathPropSet.HandRegion region = set.handRegions[i];
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.LabelField(set.name + " : " + region.center.ToString("F0") + ", " + region.radius.ToString("F0") + " m");
                        if (GUILayout.Button("Voir", GUILayout.Width(45))) SceneView.lastActiveSceneView?.LookAt(region.center);
                        using (new EditorGUI.DisabledScope(SessionOpen))
                            if (GUILayout.Button("Rendre au placeur", GUILayout.Width(125))
                                && EditorUtility.DisplayDialog("Rendre la zone au placeur",
                                    "Les props posés à la main dans cette zone sont retirés. La zone reste vide jusqu'au prochain "
                                    + "lancement du placeur (Dress Paths ou Hameaux/Habillage - placer). Une copie de sauvegarde est faite.",
                                    "Rendre", "Annuler"))
                            {
                                r.ClearHiddenInstances();
                                PropHandLayer.Release(set, i);
                                r.Build();
                                GUIUtility.ExitGUI();
                            }
                    }
                }
            }
            if (!any) EditorGUILayout.LabelField("(aucune)", EditorStyles.miniLabel);
        }

        void OnSceneGUI(SceneView view)
        {
            bool open = SessionOpen;
            Vector3 c = open ? SessionCenter : center;
            float r = open ? SessionRadius : radius;
            if (r <= 0f) return;
            c.y = Height(c.x, c.z, c.y);
            Handles.color = open ? new Color(1f, 0.8f, 0.2f, 1f) : new Color(0.4f, 0.9f, 1f, 0.8f);
            Handles.DrawWireDisc(c, Vector3.up, r, 2f);
            Handles.Label(c + Vector3.up * 2f, open ? "Zone ouverte" : "Zone à éditer");
        }

        // ---------------------------------------------------------------- open

        static List<int> InZone(PathPropSet set, Vector3 c, float r)
        {
            var list = new List<int>();
            for (int i = 0; i < set.InstanceCount; i++)
            {
                int o = i * PathPropSet.Stride;
                var p = new Vector3(System.BitConverter.ToSingle(set.data, o + 4), 0f, System.BitConverter.ToSingle(set.data, o + 12));
                if (Inside(p, c, r)) list.Add(i);
            }
            return list;
        }

        void OpenZone(List<PathPropRenderer> renderers)
        {
            if (EditorApplication.isPlaying || SessionOpen) return;
            var chosen = renderers.FindAll(r => setOn.TryGetValue(r.set, out bool on) && on);
            int total = 0;
            foreach (PathPropRenderer r in chosen) total += InZone(r.set, center, radius).Count;
            if (total > WarnCount && !EditorUtility.DisplayDialog("Zone chargée", total + " props à ouvrir : cela peut prendre un moment. Continuer ?", "Ouvrir", "Annuler"))
                return;

            // The zone as stored (round trip): open and commit test the very same circle.
            SessionState.SetVector3(KeyCenter, center);
            SessionState.SetFloat(KeyRadius, radius);
            center = SessionCenter;
            radius = SessionRadius;
            Scene previous = SceneManager.GetActiveScene();
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            SceneManager.SetActiveScene(scene);
            var root = new GameObject(RootName);
            var paths = new List<string>();
            try
            {
                foreach (PathPropRenderer r in chosen)
                {
                    PathPropSet set = r.set;
                    paths.Add(AssetDatabase.GetAssetPath(set));
                    foreach (int i in InZone(set, center, radius))
                    {
                        PathPropSet.Instance inst = set.Get(i);
                        GameObject prefab = inst.prefab < set.prefabs.Count ? set.prefabs[inst.prefab] : null;
                        if (prefab == null) continue;
                        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, root.transform);
                        go.transform.SetPositionAndRotation(inst.position, inst.rotation);
                        go.transform.localScale = inst.scale;
                        var item = go.AddComponent<PropEditItem>();
                        item.set = set;
                        item.index = i;
                        item.story = inst.story;
                        item.solid = inst.Solid;
                        item.originalPosition = go.transform.position;
                        item.originalRotation = go.transform.rotation;
                        item.originalScale = go.transform.localScale;
                        r.SetInstanceHidden(i, true);
                    }
                }
            }
            finally
            {
                SessionState.SetString(KeySets, string.Join("|", paths));
                SessionState.SetString(KeyPrevActive, previous.path);
            }
            Selection.activeGameObject = root;
            Debug.Log("[PropEdit] Zone ouverte : " + root.transform.childCount + " props, centre " + center.ToString("F1") + ", rayon " + radius.ToString("F0") + " m.");
        }

        // ---------------------------------------------------------------- edit helpers

        static void AddProp(GameObject root, PathPropSet set, GameObject prefab)
        {
            Vector3 p = SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.pivot : SessionCenter;
            p.y = Height(p.x, p.z, p.y);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, root.transform);
            go.transform.position = p;
            var item = go.AddComponent<PropEditItem>();
            item.set = set;
            item.index = -1;
            item.solid = prefab.GetComponentInChildren<Collider>(true) != null;
            Undo.RegisterCreatedObjectUndo(go, "Ajouter un prop");
            Selection.activeGameObject = go;
        }

        static void SnapSelection()
        {
            foreach (GameObject go in Selection.gameObjects)
            {
                if (go == null || go.GetComponent<PropEditItem>() == null && !PrefabUtility.IsOutermostPrefabInstanceRoot(go)) continue;
                Undo.RecordObject(go.transform, "Poser au sol");
                Vector3 p = go.transform.position;
                p.y = Height(p.x, p.z, p.y);
                go.transform.position = p;
            }
        }

        // ---------------------------------------------------------------- commit / cancel

        struct Edited
        {
            public PathPropSet set;
            public int index;
            public PathPropSet.HandProp prop;
            public bool changed;
        }

        void Commit(PathPropSet target)
        {
            GameObject root = FindRoot();
            if (root == null) return;
            Scene scene = root.scene;
            Vector3 c = SessionCenter;
            float r = SessionRadius;

            // Every outermost prefab instance of the edit scene (props dragged in included).
            var edited = new List<Edited>();
            int skipped = 0;
            foreach (GameObject top in scene.GetRootGameObjects())
                foreach (Transform t in top.GetComponentsInChildren<Transform>(true))
                {
                    GameObject go = t.gameObject;
                    if (go == root) continue;
                    if (!PrefabUtility.IsOutermostPrefabInstanceRoot(go)) { if (go.transform.parent == root.transform && go.GetComponent<PropEditItem>() == null) skipped++; continue; }
                    var prefab = PrefabUtility.GetCorrespondingObjectFromSource(go);
                    if (prefab == null) { skipped++; continue; }
                    PropEditItem item = go.GetComponent<PropEditItem>();
                    PathPropSet set = item != null && item.set != null ? item.set : target;
                    bool solid = item != null ? item.solid : prefab.GetComponentInChildren<Collider>(true) != null;
                    Transform tr = go.transform;
                    Vector3 scale = tr.lossyScale;
                    bool changed = item == null || item.index < 0
                                   || (tr.position - item.originalPosition).sqrMagnitude > 1e-8f
                                   || Quaternion.Angle(tr.rotation, item.originalRotation) > 0.01f
                                   || (scale - item.originalScale).sqrMagnitude > 1e-8f
                                   || solid != (item.index < set.InstanceCount && set.Get(item.index).Solid);
                    edited.Add(new Edited
                    {
                        set = set, index = item != null ? item.index : -1, changed = changed,
                        prop = new PathPropSet.HandProp
                        {
                            prefab = prefab, flags = solid ? PathPropSet.FlagSolid : (byte)0, story = item != null ? item.story : PathPropSet.NoStory,
                            position = tr.position, rotation = tr.rotation, scale = scale
                        }
                    });
                }

            // Sets opened in the session (plus any set a new prop went to).
            var sets = new List<PathPropSet>();
            var openedSets = new HashSet<PathPropSet>();
            foreach (string path in SessionState.GetString(KeySets, "").Split('|'))
            {
                var s = AssetDatabase.LoadAssetAtPath<PathPropSet>(path);
                if (s != null && openedSets.Add(s)) sets.Add(s);
            }
            foreach (Edited e in edited) if (!sets.Contains(e.set)) sets.Add(e.set);

            // Close the edit scene BEFORE recording the undo: closing a scene drops the undo records of the
            // current group, so a record taken before would vanish (Ctrl+Z would not bring the set back).
            // Everything needed below is plain data (prefab assets, transforms), and the renderers un-hide here.
            CloseSession();

            var report = new List<string>();
            foreach (PathPropSet set in sets)
            {
                List<Edited> mine = edited.FindAll(e => e.set == set);
                bool opened = openedSets.Contains(set);   // its zone content was loaded (else: only new props go to it)
                var present = new HashSet<int>();
                bool changed = false;
                foreach (Edited e in mine)
                {
                    changed |= e.changed || (e.index >= 0 && !present.Add(e.index));   // a duplicate (Ctrl+D) keeps its source index
                }
                if (opened)
                    foreach (int i in InZone(set, c, r)) if (!present.Contains(i)) { changed = true; break; }   // deleted
                if (!changed) continue;

                PathPropRenderer renderer = RendererOf(set);
                NavMeshDirtyZones.MarkCircle(c, r, "éditeur de props");
                string backup = PropHandLayer.Backup(set);
                Undo.RegisterCompleteObjectUndo(set, "Valider l'édition des props");
                if (set.handRegions == null) set.handRegions = new List<PathPropSet.HandRegion>();
                if (set.handProps == null) set.handProps = new List<PathPropSet.HandProp>();
                if (opened) set.handProps.RemoveAll(h => Inside(h.position, c, r));   // the hand props of the zone were all opened
                var props = mine.ConvertAll(e => e.prop);
                props.Sort(CompareProps);
                set.handProps.AddRange(props);
                if (opened && !set.handRegions.Exists(x => x.center == c && Mathf.Approximately(x.radius, r)))
                    set.handRegions.Add(new PathPropSet.HandRegion { center = c, radius = r });
                string applied = PropHandLayer.Apply(set, true);
                if (renderer != null) renderer.Build();
                report.Add(set.name + " : " + applied + (backup != null ? " Copie : " + backup : ""));
            }
            if (skipped > 0) report.Add(skipped + " objet(s) sans prefab ignoré(s).");
            Debug.Log("[PropEdit] Validé. " + (report.Count > 0 ? string.Join("\n", report) : "Aucun changement."));
        }

        static int CompareProps(PathPropSet.HandProp a, PathPropSet.HandProp b)
        {
            int n = string.CompareOrdinal(a.prefab.name, b.prefab.name);
            if (n != 0) return n;
            n = a.position.x.CompareTo(b.position.x); if (n != 0) return n;
            n = a.position.z.CompareTo(b.position.z); if (n != 0) return n;
            n = a.position.y.CompareTo(b.position.y); if (n != 0) return n;
            n = a.rotation.y.CompareTo(b.rotation.y); if (n != 0) return n;
            return a.scale.x.CompareTo(b.scale.x);
        }

        /// <summary>Closes the edit scene without saving it; the renderers show every instance again.</summary>
        public static void CloseSession()
        {
            GameObject root = FindRoot();
            foreach (PathPropRenderer r in Object.FindObjectsByType<PathPropRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (r != null) r.ClearHiddenInstances();
            if (root != null)
            {
                Scene scene = root.scene;
                string prev = SessionState.GetString(KeyPrevActive, "");
                Scene back = SceneManager.GetSceneByPath(prev);
                if (back.IsValid() && back.isLoaded) SceneManager.SetActiveScene(back);
                else
                    for (int s = 0; s < SceneManager.sceneCount; s++)
                        if (SceneManager.GetSceneAt(s) != scene) { SceneManager.SetActiveScene(SceneManager.GetSceneAt(s)); break; }
                EditorSceneManager.CloseScene(scene, true);
            }
            SessionState.EraseFloat(KeyRadius);
            SessionState.EraseString(KeySets);
        }

        static float Height(float x, float z, float fallback)
        {
            foreach (Terrain t in Terrain.activeTerrains)
            {
                Vector3 o = t.transform.position, s = t.terrainData.size;
                if (x >= o.x && x <= o.x + s.x && z >= o.z && z <= o.z + s.z) return t.SampleHeight(new Vector3(x, 0f, z)) + o.y;
            }
            return fallback;
        }
    }

    /// <summary>
    /// Keeps an open edit zone consistent: re-hides the originals after a script reload, refuses Play while a zone
    /// is open, and shows everything again if the edit scene was closed by hand.
    /// </summary>
    [InitializeOnLoad]
    static class PropEditGuard
    {
        static PropEditGuard()
        {
            EditorApplication.delayCall += Recover;
            EditorApplication.playModeStateChanged += OnPlayMode;
            EditorApplication.hierarchyChanged += OnHierarchy;
        }

        static void Recover()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            PropEditWindow.HideOpenZone();
        }

        static void OnPlayMode(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.ExitingEditMode || !PropEditWindow.SessionOpen) return;
            EditorApplication.isPlaying = false;
            Debug.LogWarning("[PropEdit] Une zone de props est ouverte : Valider ou Annuler avant de lancer le jeu.");
            EditorUtility.DisplayDialog("Éditer les props", "Une zone est ouverte. Valider ou Annuler avant de lancer le jeu.", "OK");
        }

        static void OnHierarchy()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || PropEditWindow.SessionOpen) return;
            foreach (PathPropRenderer r in Object.FindObjectsByType<PathPropRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (r != null && r.HiddenCount > 0) r.ClearHiddenInstances();
        }
    }
}
