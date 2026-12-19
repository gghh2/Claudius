using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// toits_retournes (2026-12-17): the thatch slabs of several Blender models were wound inside out (top face towards
    /// the inside): the game, which culls back faces, showed the underside of the roofs. The models were re-exported with
    /// the winding fixed (same geometry). Their split collision (LOD1 MeshCollider, roof part = NoStandSurface, saved in
    /// &lt;asset&gt;_Collision.asset) still held the old triangles, classified by the old winding (the roof part was the
    /// underside): it is rebuilt here from the re-exported LOD1, same split heights as the factories.
    /// Poste_Watchtower: its render meshes and collider are opened copies (Open/*_Open.asset, WatchtowerRailOpening):
    /// the MeshFilters are pointed back at the FBX meshes, the collision rebuilt, then the rail opened again
    /// (the Open/*.asset files are updated in place).
    /// Re-runnable. Prefabs only (scene instances follow). Not in Play.
    /// </summary>
    public static class RoofWindingRefreshMenu
    {
        static readonly (string asset, string modelFolder, string prefabFolder, float roofFrom)[] Targets =
        {
            ("Granary_Raised", RusticPropFactory.ModelFolder, RusticPropFactory.PrefabFolder, 2.5f),
            ("Grange_Barn", RusticPropFactory.ModelFolder, RusticPropFactory.PrefabFolder, 2.3f),
            ("MushroomTree_Giant", RusticPropFactory.ModelFolder, RusticPropFactory.PrefabFolder, float.MaxValue),
            ("Poste_Watchtower", RusticPropFactory.ModelFolder, RusticPropFactory.PrefabFolder, 8.1f),
            ("SettlerHut_Stilts", SettlerPrefabFactory.ModelFolder, SettlerPrefabFactory.PrefabFolder, 3.3f),
            ("SettlerShelter_Tin", SettlerPrefabFactory.ModelFolder, SettlerPrefabFactory.PrefabFolder, 2.2f),
        };

        const string Watchtower = "Poste_Watchtower";
        const string OpenSuffix = "_Open";

        [MenuItem("Tools/Claudius/World/Archives (ponctuel)/Toits retournés - collisions après réexport", priority = 502)]
        public static void Refresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("[Roofs] Pas en Play."); return; }
            var log = new List<string>();
            bool tower = false;
            foreach (var (asset, modelFolder, prefabFolder, roofFrom) in Targets)
                if (RefreshOne(asset, modelFolder, prefabFolder, roofFrom, log) && asset == Watchtower) tower = true;
            AssetDatabase.SaveAssets();
            if (tower) WatchtowerRailOpening.Open();   // re-opens the rail on the fresh meshes and collider
            Debug.Log("[Roofs] Collisions refaites depuis les LOD1 réexportés :\n" + string.Join("\n", log));
        }

        static bool RefreshOne(string asset, string modelFolder, string prefabFolder, float roofFrom, List<string> log)
        {
            string path = prefabFolder + "/" + asset + ".prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null) { log.Add(asset + " : prefab absent"); return false; }
            string dir = modelFolder + "/" + asset;
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                Transform model = root.transform.Find("Model");
                if (model == null) { log.Add(asset + " : pas d'enfant Model, rien fait"); return false; }

                int repointed = asset == Watchtower ? RepointOpenedMeshes(root, dir + "/" + asset + ".fbx") : 0;

                Transform lod1 = SettlerPrefabFactory.FindChild(model, asset + "_LOD1");
                MeshFilter mf = lod1 != null ? lod1.GetComponent<MeshFilter>() : null;
                if (mf == null || mf.sharedMesh == null) { log.Add(asset + " : pas de LOD1, collision gardée"); return false; }
                if (mf.sharedMesh.name.EndsWith(OpenSuffix)) { log.Add(asset + " : LOD1 encore ouvert, collision gardée"); return false; }

                int removed = 0, keptRoof = 0;
                foreach (MeshCollider mc in model.GetComponentsInChildren<MeshCollider>(true))
                {
                    GameObject go = mc.gameObject;
                    Object.DestroyImmediate(mc);
                    removed++;
                    if (go.name != "RoofCollider") continue;
                    // only Transform + NoStandSurface left: the factory's own roof child
                    bool plain = go.GetComponents<Component>().All(c => c is Transform || c is NoStandSurface);
                    if (plain) Object.DestroyImmediate(go);
                    else keptRoof++;
                }
                SettlerPrefabFactory.AddSplitColliders(lod1, mf.sharedMesh, model, roofFrom, dir + "/" + asset + "_Collision.asset", asset);
                PrefabUtility.SaveAsPrefabAsset(root, path);
                log.Add($"{asset} : collision refaite ({removed} ancien(s) MeshCollider)"
                        + (repointed > 0 ? $", {repointed} maillage(s) remis sur le FBX" : "")
                        + (keptRoof > 0 ? $", ATTENTION {keptRoof} RoofCollider gardé(s) (autres composants) : à vérifier" : ""));
                return true;
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        /// <summary>MeshFilters on an opened copy (name ends with _Open) pointed back at the FBX mesh of the same name.</summary>
        static int RepointOpenedMeshes(GameObject root, string fbx)
        {
            var meshes = new Dictionary<string, Mesh>();
            foreach (Mesh m in AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<Mesh>())
                if (!meshes.ContainsKey(m.name)) meshes.Add(m.name, m);
            int n = 0;
            foreach (MeshFilter f in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (f.sharedMesh == null || !f.sharedMesh.name.EndsWith(OpenSuffix)) continue;
                string source = f.sharedMesh.name.Substring(0, f.sharedMesh.name.Length - OpenSuffix.Length);
                if (!meshes.TryGetValue(source, out Mesh m)) { Debug.LogWarning($"[Roofs] {fbx} : pas de maillage {source}"); continue; }
                f.sharedMesh = m;
                n++;
            }
            return n;
        }
    }
}
