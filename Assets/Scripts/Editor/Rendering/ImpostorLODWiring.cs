using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Claudius.EditorTools.Rendering
{
    /// <summary>
    /// Adds the baked impostor as the last LOD of a prefab's LODGroup (child "Impostor" at the
    /// root, quad mesh + Claudius/Impostor material). Idempotent: an existing impostor LOD is
    /// replaced. Used by the impostor baker and by TerrainPrototypeBaker (the _TR prefabs are
    /// rebuilt on each vegetation generation, the impostor LOD is re-appended there).
    /// </summary>
    public static class ImpostorLODWiring
    {
        public const string ChildName = "Impostor";
        public const string RootFolder = "Assets/Rendering/Impostors";

        // Screen-relative height under which the mesh LODs give way to the impostor, and under
        // which the impostor itself is culled. Overridable per asset in the material
        // (_ImpostorLodStart / _ImpostorLodCull).
        public const float DefaultStartHeight = 0.04f;
        public const float DefaultCullHeight = 0.0015f;

        public static string Folder(string key) { return RootFolder + "/" + key; }
        public static string MaterialPath(string key) { return Folder(key) + "/" + key + "_Impostor.mat"; }
        public static string MeshPath(string key) { return Folder(key) + "/" + key + "_ImpostorQuad.asset"; }

        public static bool HasImpostor(string key)
        {
            return AssetDatabase.LoadAssetAtPath<Material>(MaterialPath(key)) != null
                && AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath(key)) != null;
        }

        /// <summary>No-op unless an impostor was baked for <paramref name="key"/> (default: root name).</summary>
        public static bool AppendIfBaked(GameObject root, string key = null)
        {
            if (root == null) return false;
            if (string.IsNullOrEmpty(key)) key = root.name;
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath(key));
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath(key));
            if (material == null || mesh == null) return false;
            var lodGroup = root.GetComponent<LODGroup>();
            if (lodGroup == null) return false;

            RemoveImpostor(root);

            var child = new GameObject(ChildName);
            child.transform.SetParent(root.transform, false);
            child.layer = root.layer;
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = child.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.On;
            renderer.receiveShadows = true;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            renderer.allowOcclusionWhenDynamic = true;

            float start = material.HasProperty("_ImpostorLodStart") ? material.GetFloat("_ImpostorLodStart") : DefaultStartHeight;
            float cull = material.HasProperty("_ImpostorLodCull") ? material.GetFloat("_ImpostorLodCull") : DefaultCullHeight;

            var lods = new List<LOD>();
            foreach (var lod in lodGroup.GetLODs())
            {
                var renderers = new List<Renderer>();
                foreach (var r in lod.renderers) if (r != null) renderers.Add(r);
                if (renderers.Count > 0) lods.Add(new LOD(lod.screenRelativeTransitionHeight, renderers.ToArray()));
            }
            if (lods.Count == 0) return false;

            // Heights must strictly decrease: the last mesh LOD ends at `start` (or halfway to
            // the previous LOD if that one already ends lower), the impostor ends at `cull`.
            float previous = lods.Count >= 2 ? lods[lods.Count - 2].screenRelativeTransitionHeight : 1f;
            start = Mathf.Min(Mathf.Max(start, lods[lods.Count - 1].screenRelativeTransitionHeight), previous * 0.7f);
            var last = lods[lods.Count - 1];
            last.screenRelativeTransitionHeight = start;
            lods[lods.Count - 1] = last;
            lods.Add(new LOD(Mathf.Min(cull, start * 0.5f), new Renderer[] { renderer }));

            lodGroup.SetLODs(lods.ToArray());
            lodGroup.fadeMode = LODFadeMode.CrossFade;
            lodGroup.animateCrossFading = true;
            lodGroup.RecalculateBounds();
            return true;
        }

        /// <summary>
        /// Terrain-tree mode: Unity terrain trees are drawn one draw call each, whatever the LOD,
        /// so the impostor is NOT a LOD here. The last mesh LOD culls at the handoff height
        /// (_ImpostorLodStart) and the impostor child is kept inactive, as data for
        /// FarForestRenderer which draws the far trees instanced from that height on.
        /// </summary>
        public static bool AttachForFarForest(GameObject root, string key = null)
        {
            if (root == null) return false;
            if (string.IsNullOrEmpty(key)) key = root.name;
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath(key));
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath(key));
            var lodGroup = root.GetComponent<LODGroup>();
            if (material == null || mesh == null || lodGroup == null) return false;

            RemoveImpostor(root);

            var child = new GameObject(ChildName);
            child.transform.SetParent(root.transform, false);
            child.layer = root.layer;
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = child.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            child.SetActive(false);

            float handoff = material.HasProperty("_ImpostorLodStart") ? material.GetFloat("_ImpostorLodStart") : DefaultStartHeight;
            var lods = lodGroup.GetLODs();
            if (lods.Length == 0) return false;
            float previous = lods.Length >= 2 ? lods[lods.Length - 2].screenRelativeTransitionHeight : 1f;
            lods[lods.Length - 1].screenRelativeTransitionHeight = Mathf.Min(handoff, previous * 0.7f);
            lodGroup.SetLODs(lods);
            lodGroup.RecalculateBounds();
            return true;
        }

        /// <summary>True if the prefab carries an impostor used by FarForestRenderer (inactive, not a LOD).</summary>
        public static bool IsFarForestImpostor(GameObject root)
        {
            var child = root.transform.Find(ChildName);
            return child != null && !child.gameObject.activeSelf;
        }

        /// <summary>Removes the impostor child and its LOD entry (returns true if one was found).</summary>
        public static bool RemoveImpostor(GameObject root)
        {
            var existing = root.transform.Find(ChildName);
            if (existing == null) return false;
            var lodGroup = root.GetComponent<LODGroup>();
            var existingRenderer = existing.GetComponent<Renderer>();
            if (lodGroup != null)
            {
                var kept = new List<LOD>();
                foreach (var lod in lodGroup.GetLODs())
                {
                    var renderers = new List<Renderer>();
                    foreach (var r in lod.renderers) if (r != null && r != existingRenderer) renderers.Add(r);
                    if (renderers.Count > 0) kept.Add(new LOD(lod.screenRelativeTransitionHeight, renderers.ToArray()));
                }
                // The previous last LOD keeps the impostor's cull height.
                var all = lodGroup.GetLODs();
                if (kept.Count > 0 && all.Length > kept.Count)
                {
                    var last = kept[kept.Count - 1];
                    last.screenRelativeTransitionHeight = all[all.Length - 1].screenRelativeTransitionHeight;
                    kept[kept.Count - 1] = last;
                }
                lodGroup.SetLODs(kept.ToArray());
            }
            Object.DestroyImmediate(existing.gameObject);
            return true;
        }

        /// <summary>Appends (or refreshes) the impostor in a prefab asset (LOD or far-forest mode).</summary>
        public static bool WirePrefab(string prefabPath, string key, bool farForest = false)
        {
            var contents = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                bool ok = farForest ? AttachForFarForest(contents, key) : AppendIfBaked(contents, key);
                if (!ok) return false;
                PrefabUtility.SaveAsPrefabAsset(contents, prefabPath);
                return true;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        /// <summary>Removes the impostor LOD from a prefab asset.</summary>
        public static bool UnwirePrefab(string prefabPath)
        {
            var contents = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                if (!RemoveImpostor(contents)) return false;
                PrefabUtility.SaveAsPrefabAsset(contents, prefabPath);
                return true;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        /// <summary>Terrains cache their tree prototypes: refresh after a prefab LOD change.</summary>
        public static void RefreshTerrains()
        {
            foreach (var terrain in Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None))
                if (terrain.terrainData != null) terrain.terrainData.RefreshPrototypes();
        }
    }
}
