using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Automatic terrain blending: every eligible MeshRenderer touching the terrain gets its
/// materials swapped to their terrain-blend twins (TerrainBlendTwins), with no per-prefab
/// setup. Eligibility rules: TerrainBlendEligibility (MeshRenderer only, no characters /
/// creatures / UI / physics props, opaque URP Lit / Simple Lit materials, bounds crossing
/// the terrain surface).
///
/// Where the swap is written:
///   - renderer of a prefab instance whose material comes from a project .prefab asset
///     (not under Assets/AssetsStore, not overridden in the scene) → in that PREFAB ASSET. All its instances follow, including
///     ones (re)generated later by the vegetation / world-population tools, with no scene
///     override. The blend shader only acts within ~1 m of the terrain, so instances far from
///     it render exactly as before.
///   - anything else (plain scene objects, scene-level material overrides, model instances)
///     → on the scene renderer itself (undoable; save the scene to keep it).
///
/// Triggers:
///   - Auto mode (default on, Tools/Claudius/Terrain/Auto Terrain Blend - Enabled): objects
///     created / moved / re-parented in a scene are processed right after the change.
///   - Tools/Claudius/Terrain/Auto Terrain Blend - Scan Scene: all loaded scenes, plus the
///     terrains' tree and detail prototypes (prefab assets).
///   - Tools/Claudius/Terrain/Auto Terrain Blend - Remove From Scene: reverts the above.
/// Play mode is never touched (runtime spawns: TerrainBlendRuntime.Apply).
/// </summary>
[InitializeOnLoad]
public static class TerrainBlendAuto
{
    const string EnabledPref = "Claudius.TerrainBlend.AutoEnabled";
    const string MenuRoot = "Tools/Claudius/Terrain/Auto Terrain Blend - ";
    const string ToggleMenu = MenuRoot + "Enabled";
    const string UndoName = "Auto Terrain Blend";

    static readonly HashSet<int> s_Pending = new HashSet<int>();
    static readonly HashSet<string> s_ReportedShaders = new HashSet<string>();
    static readonly HashSet<string> s_ImportedPrefabs = new HashSet<string>();
    static bool s_Applying;

    static TerrainBlendAuto()
    {
        ObjectChangeEvents.changesPublished += OnChangesPublished;
        EditorApplication.update += OnEditorUpdate;
    }

    public static bool Enabled => EditorPrefs.GetBool(EnabledPref, true);

    // --- Menus -------------------------------------------------------------------------

    [MenuItem(ToggleMenu, false, 200)]
    static void Toggle() => EditorPrefs.SetBool(EnabledPref, !Enabled);

    [MenuItem(ToggleMenu, true)]
    static bool ToggleValidate()
    {
        Menu.SetChecked(ToggleMenu, Enabled);
        return true;
    }

    [MenuItem(MenuRoot + "Scan Scene", false, 201)]
    static void ScanSceneMenu() => Debug.Log(ScanScene(dryRun: false, includePrototypes: true));

    [MenuItem(MenuRoot + "Remove From Scene", false, 202)]
    static void RemoveMenu() => Debug.Log(RemoveFromScene(includePrototypes: true));

    // --- Plan --------------------------------------------------------------------------

    class Plan
    {
        public readonly Dictionary<string, HashSet<Material>> PrefabSwaps = new Dictionary<string, HashSet<Material>>();
        public readonly List<(Renderer renderer, int index)> InstanceSwaps = new List<(Renderer, int)>();
        public readonly Dictionary<string, int> SkippedShaders = new Dictionary<string, int>();
        public int Renderers, Excluded, NotTouching, AlreadyBlended, Transparent, AlphaClipped;

        public void AddPrefab(string path, Material m)
        {
            if (!PrefabSwaps.TryGetValue(path, out HashSet<Material> set)) PrefabSwaps[path] = set = new HashSet<Material>();
            set.Add(m);
        }
    }

    static void Collect(MeshRenderer renderer, Plan plan)
    {
        plan.Renderers++;
        if (TerrainBlendEligibility.IsExcludedRenderer(renderer) || IsPlantAsset(renderer)) { plan.Excluded++; return; }
        if (!TerrainBlendEligibility.TouchesTerrain(renderer.bounds)) { plan.NotTouching++; return; }

        Material[] materials = renderer.sharedMaterials;
        for (int i = 0; i < materials.Length; i++)
        {
            Material m = materials[i];
            switch (TerrainBlendEligibility.Classify(m))
            {
                case TerrainBlendEligibility.MaterialVerdict.Eligible:
                    string prefabPath = OwningPrefabAsset(renderer, i, m);
                    if (prefabPath != null) plan.AddPrefab(prefabPath, m);
                    else plan.InstanceSwaps.Add((renderer, i));
                    break;
                case TerrainBlendEligibility.MaterialVerdict.AlreadyBlended: plan.AlreadyBlended++; break;
                case TerrainBlendEligibility.MaterialVerdict.Transparent: plan.Transparent++; break;
                case TerrainBlendEligibility.MaterialVerdict.AlphaClipped: plan.AlphaClipped++; break;
                case TerrainBlendEligibility.MaterialVerdict.OtherShader:
                    plan.SkippedShaders.TryGetValue(m.shader.name, out int n);
                    plan.SkippedShaders[m.shader.name] = n + 1;
                    break;
            }
        }
    }

    // Nearest .prefab asset in which this renderer slot holds this material (i.e. the scene
    // does not override it), or null.
    static string OwningPrefabAsset(Renderer renderer, int index, Material material)
    {
        if (!PrefabUtility.IsPartOfPrefabInstance(renderer)) return null;
        Renderer current = renderer;
        while (true)
        {
            Renderer source = PrefabUtility.GetCorrespondingObjectFromSource(current);
            if (source == null) return null;
            Material[] sourceMaterials = source.sharedMaterials;
            if (index >= sourceMaterials.Length || sourceMaterials[index] != material) return null; // overridden above
            string path = AssetDatabase.GetAssetPath(source);
            // Asset-store / package prefabs are never modified: scene-level swap instead.
            if (path.EndsWith(".prefab")) return IsProjectOwned(path) ? path : null;
            current = source; // model asset (.fbx...): keep looking (none deeper → instance swap)
        }
    }

    // Instances of plant / tree prefabs (Prefabs/Trees, Prefabs/Vegetation except rocks).
    static bool IsPlantAsset(Renderer renderer)
    {
        if (!PrefabUtility.IsPartOfPrefabInstance(renderer)) return false;
        string path = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(renderer).ToLowerInvariant();
        bool vegetation = path.Contains("/trees/") || path.Contains("/vegetation/") || path.Contains("/plants/");
        bool rock = path.Contains("rock") || path.Contains("boulder") || path.Contains("stone");
        return vegetation && !rock;
    }

    static bool IsProjectOwned(string assetPath) =>
        assetPath.StartsWith("Assets/") && !assetPath.StartsWith("Assets/AssetsStore/");

    static void Execute(Plan plan)
    {
        s_Applying = true;
        try
        {
            foreach (KeyValuePair<string, HashSet<Material>> entry in plan.PrefabSwaps)
                SwapInPrefab(entry.Key, m => entry.Value.Contains(m) ? TerrainBlendTwins.GetOrCreateTwin(m) : null);

            foreach ((Renderer renderer, int index) in plan.InstanceSwaps)
            {
                if (renderer == null) continue;
                Material[] materials = renderer.sharedMaterials;
                Material twin = TerrainBlendTwins.GetOrCreateTwin(materials[index]);
                if (twin == null) continue;
                Undo.RecordObject(renderer, UndoName);
                materials[index] = twin;
                renderer.sharedMaterials = materials;
                PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
                EditorSceneManager.MarkSceneDirty(renderer.gameObject.scene);
            }
            AssetDatabase.SaveAssets();
        }
        finally
        {
            s_Applying = false;
        }
        TerrainBlendSystem.MarkDirty();
    }

    // Replaces, in the prefab's (non-excluded) renderers, each material for which swap returns non-null.
    static bool SwapInPrefab(string prefabPath, System.Func<Material, Material> swap)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
        bool changed = false;
        try
        {
            foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (TerrainBlendEligibility.IsExcludedRenderer(renderer)) continue;
                Material[] materials = renderer.sharedMaterials;
                bool rendererChanged = false;
                for (int i = 0; i < materials.Length; i++)
                {
                    if (materials[i] == null) continue;
                    Material replacement = swap(materials[i]);
                    if (replacement != null && replacement != materials[i])
                    {
                        materials[i] = replacement;
                        rendererChanged = true;
                    }
                }
                if (rendererChanged)
                {
                    renderer.sharedMaterials = materials;
                    changed = true;
                }
            }
            if (changed) PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
        return changed;
    }

    // --- Scan / remove -----------------------------------------------------------------

    /// <summary>Processes every MeshRenderer of the loaded scenes (and the terrain prototypes).</summary>
    public static string ScanScene(bool dryRun, bool includePrototypes)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return "[TerrainBlend] Scan skipped: play mode.";

        var plan = new Plan();
        foreach (MeshRenderer renderer in Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (renderer.gameObject.scene.IsValid() && !EditorUtility.IsPersistent(renderer))
                Collect(renderer, plan);

        var prototypes = new HashSet<string>();
        if (includePrototypes)
            foreach (string path in PrototypePrefabs())
                prototypes.Add(path);

        string report = Describe(plan, prototypes, dryRun ? "Scan (dry run)" : "Scan");
        if (dryRun) return report;

        foreach (string path in prototypes)
            SwapInPrefab(path, m => TerrainBlendEligibility.Classify(m) == TerrainBlendEligibility.MaterialVerdict.Eligible
                ? TerrainBlendTwins.GetOrCreateTwin(m) : null);
        Execute(plan);
        TerrainBlendTwins.RebuildMap();
        return report;
    }

    /// <summary>Puts the original materials back (scene renderers, their prefabs, terrain prototypes).</summary>
    public static string RemoveFromScene(bool includePrototypes)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return "[TerrainBlend] Remove skipped: play mode.";

        var prefabs = new HashSet<string>();
        int instances = 0;
        foreach (MeshRenderer renderer in Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            Material[] materials = renderer.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < materials.Length; i++)
            {
                Material m = materials[i];
                if (m == null || m.shader == null || m.shader.name != TerrainBlendEligibility.BlendShaderName) continue;
                string prefabPath = OwningPrefabAsset(renderer, i, m);
                if (prefabPath != null) { prefabs.Add(prefabPath); continue; }
                Material source = TerrainBlendTwins.FindSource(m);
                if (source == null) continue;
                if (!changed) Undo.RecordObject(renderer, UndoName);
                materials[i] = source;
                changed = true;
            }
            if (changed)
            {
                renderer.sharedMaterials = materials;
                PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
                EditorSceneManager.MarkSceneDirty(renderer.gameObject.scene);
                instances++;
            }
        }
        if (includePrototypes)
            foreach (string path in PrototypePrefabs()) prefabs.Add(path);

        int prefabCount = 0;
        s_Applying = true;
        try
        {
            foreach (string path in prefabs)
                if (SwapInPrefab(path, m => m.shader != null && m.shader.name == TerrainBlendEligibility.BlendShaderName
                        ? TerrainBlendTwins.FindSource(m) : null))
                    prefabCount++;
        }
        finally
        {
            s_Applying = false;
        }
        return $"[TerrainBlend] Remove: {instances} scene renderer(s) and {prefabCount} prefab(s) back on their original materials "
               + $"(twins kept in {TerrainBlendTwins.TwinFolder}).";
    }

    static IEnumerable<string> PrototypePrefabs()
    {
        var seen = new HashSet<string>();
        foreach (Terrain terrain in Terrain.activeTerrains)
        {
            TerrainData data = terrain != null ? terrain.terrainData : null;
            if (data == null) continue;
            foreach (TreePrototype tree in data.treePrototypes)
                if (tree.prefab != null) Add(tree.prefab);
            foreach (DetailPrototype detail in data.detailPrototypes)
                if (detail.usePrototypeMesh && detail.prototype != null) Add(detail.prototype);
        }
        return seen;

        void Add(GameObject prefab)
        {
            string path = AssetDatabase.GetAssetPath(prefab);
            string lower = path.ToLowerInvariant();
            bool plant = (lower.Contains("/trees/") || lower.Contains("/vegetation/")) && !lower.Contains("rock") && !lower.Contains("boulder");
            if (path.EndsWith(".prefab") && IsProjectOwned(path) && !plant) seen.Add(path);
        }
    }

    static string Describe(Plan plan, HashSet<string> prototypes, string label)
    {
        var sb = new StringBuilder();
        sb.Append($"[TerrainBlend] {label}: {plan.Renderers} mesh renderer(s); ");
        sb.Append($"{plan.PrefabSwaps.Count} prefab(s) and {plan.InstanceSwaps.Count} scene material slot(s) to blend");
        if (prototypes.Count > 0) sb.Append($", {prototypes.Count} terrain prototype prefab(s) checked");
        sb.Append($"; already blended {plan.AlreadyBlended}, excluded renderers {plan.Excluded}, not touching terrain {plan.NotTouching}, ");
        sb.Append($"skipped transparent {plan.Transparent}, alpha-clipped {plan.AlphaClipped}.");
        if (plan.SkippedShaders.Count > 0)
        {
            sb.Append("\nSkipped (shader not URP Lit / Simple Lit): ");
            foreach (KeyValuePair<string, int> s in plan.SkippedShaders) sb.Append($"{s.Key} ×{s.Value}; ");
        }
        if (plan.PrefabSwaps.Count > 0)
        {
            sb.Append("\nPrefabs: ");
            foreach (string path in plan.PrefabSwaps.Keys) sb.Append(System.IO.Path.GetFileNameWithoutExtension(path)).Append(", ");
        }
        return sb.ToString();
    }

    // --- Auto mode ---------------------------------------------------------------------

    /// <summary>
    /// A project prefab was (re)written — e.g. the vegetation tool regenerated its *_TR
    /// prefabs: re-blend the terrain prototypes among them and the scene instances of them
    /// that touch the terrain.
    /// </summary>
    public static void OnPrefabsImported(List<string> prefabPaths)
    {
        if (s_Applying || !Enabled || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) return;
        var imported = new HashSet<string>();
        foreach (string path in prefabPaths)
            if (path.EndsWith(".prefab") && IsProjectOwned(path) && !path.StartsWith(TerrainBlendTwins.TwinFolder))
                imported.Add(path);
        if (imported.Count == 0) return;

        var plan = new Plan();
        foreach (MeshRenderer renderer in Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (!PrefabUtility.IsPartOfPrefabInstance(renderer) || EditorUtility.IsPersistent(renderer)) continue;
            if (imported.Contains(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(renderer)))
                Collect(renderer, plan);
        }

        s_Applying = true;
        try
        {
            foreach (string path in PrototypePrefabs())
                if (imported.Contains(path))
                    SwapInPrefab(path, m => TerrainBlendEligibility.Classify(m) == TerrainBlendEligibility.MaterialVerdict.Eligible
                        ? TerrainBlendTwins.GetOrCreateTwin(m) : null);
        }
        finally
        {
            s_Applying = false;
        }

        if (plan.PrefabSwaps.Count == 0 && plan.InstanceSwaps.Count == 0) return;
        Execute(plan);
        Debug.Log(Describe(plan, new HashSet<string>(), "Auto (prefabs reimported)"));
    }

    static void OnChangesPublished(ref ObjectChangeEventStream stream)
    {
        if (s_Applying || !Enabled || EditorApplication.isPlayingOrWillChangePlaymode) return;

        for (int i = 0; i < stream.length; i++)
        {
            switch (stream.GetEventType(i))
            {
                case ObjectChangeKind.CreateGameObjectHierarchy:
                    stream.GetCreateGameObjectHierarchyEvent(i, out CreateGameObjectHierarchyEventArgs created);
                    s_Pending.Add(created.instanceId);
                    break;
                case ObjectChangeKind.ChangeGameObjectStructureHierarchy:
                    stream.GetChangeGameObjectStructureHierarchyEvent(i, out ChangeGameObjectStructureHierarchyEventArgs hierarchy);
                    s_Pending.Add(hierarchy.instanceId);
                    break;
                case ObjectChangeKind.ChangeGameObjectStructure:
                    stream.GetChangeGameObjectStructureEvent(i, out ChangeGameObjectStructureEventArgs structure);
                    s_Pending.Add(structure.instanceId);
                    break;
                case ObjectChangeKind.ChangeGameObjectParent:
                    stream.GetChangeGameObjectParentEvent(i, out ChangeGameObjectParentEventArgs parent);
                    s_Pending.Add(parent.instanceId);
                    break;
                case ObjectChangeKind.ChangeGameObjectOrComponentProperties:
                    stream.GetChangeGameObjectOrComponentPropertiesEvent(i, out ChangeGameObjectOrComponentPropertiesEventArgs props);
                    s_Pending.Add(props.instanceId);
                    break;
            }
        }

    }

    // Polled from EditorApplication.update (not delayCall: one throwing delayCall handler
    // elsewhere drops every other queued handler).
    static void OnEditorUpdate()
    {
        if (s_ImportedPrefabs.Count > 0 && !EditorApplication.isCompiling)
        {
            var paths = new List<string>(s_ImportedPrefabs);
            s_ImportedPrefabs.Clear();
            try { OnPrefabsImported(paths); }
            catch (System.Exception e) { Debug.LogException(e); }
        }
        if (s_Pending.Count > 0 && !EditorApplication.isCompiling)
        {
            try { ProcessPending(); }
            catch (System.Exception e) { Debug.LogException(e); }
        }
    }

    /// <summary>Queues prefab paths written to disk (called by the asset postprocessor).</summary>
    public static void QueueImportedPrefabs(IEnumerable<string> paths)
    {
        foreach (string path in paths)
            if (path.EndsWith(".prefab")) s_ImportedPrefabs.Add(path);
    }

    static void ProcessPending()
    {
        if (s_Pending.Count == 0) return;
        var ids = new List<int>(s_Pending);
        s_Pending.Clear();
        if (!Enabled || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) return;

        var plan = new Plan();
        var visited = new HashSet<MeshRenderer>();
        foreach (int id in ids)
        {
#pragma warning disable CS0618 // the change-event args only expose int instance ids in 6.3
            Object o = EditorUtility.InstanceIDToObject(id);
#pragma warning restore CS0618
            GameObject go = o as GameObject ?? (o as Component)?.gameObject;
            if (go == null || EditorUtility.IsPersistent(go) || !go.scene.IsValid()) continue;
            if (PrefabStageUtility.GetPrefabStage(go) != null) continue; // prefab mode: no terrain there
            foreach (MeshRenderer renderer in go.GetComponentsInChildren<MeshRenderer>(true))
                if (visited.Add(renderer)) Collect(renderer, plan);
        }

        foreach (KeyValuePair<string, int> s in plan.SkippedShaders)
            if (s_ReportedShaders.Add(s.Key))
                Debug.Log($"[TerrainBlend] Auto: skipped material(s) on shader '{s.Key}' (not URP Lit / Simple Lit).");

        if (plan.PrefabSwaps.Count == 0 && plan.InstanceSwaps.Count == 0) return;
        Execute(plan);
        Debug.Log(Describe(plan, new HashSet<string>(), "Auto"));
    }
}
