using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// Gives spawned objects their real materials. Raw model files (FBX...) come with
    /// the importer's embedded materials, untextured (plain white); the textured
    /// material is a separate .mat (ex. Prefabs/Buildings/Materials/&lt;model&gt;.mat).
    /// Rule per renderer slot: explicit material of the catalog entry if set;
    /// otherwise, if the slot is missing, built-in or embedded in a model file,
    /// the project .mat named like that material or like the model file.
    /// </summary>
    public static class ModelMaterialFixer
    {
        static readonly string[] ModelExtensions = { ".fbx", ".obj", ".blend", ".dae", ".3ds", ".max" };
        static readonly Dictionary<string, Material> cache = new Dictionary<string, Material>();

        /// <summary>Call once per Populate (the project may have changed in between).</summary>
        public static void ResetCache() { cache.Clear(); }

        /// <summary>Returns the number of slots replaced.</summary>
        public static int Apply(GameObject instance, GameObject source, Material explicitMaterial)
        {
            string sourcePath = source != null ? AssetDatabase.GetAssetPath(source) : null;
            string modelName = string.IsNullOrEmpty(sourcePath) ? null : System.IO.Path.GetFileNameWithoutExtension(sourcePath);
            string modelFolder = string.IsNullOrEmpty(sourcePath) ? null : System.IO.Path.GetDirectoryName(sourcePath).Replace('\\', '/');
            int replaced = 0;
            foreach (Renderer r in instance.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer) continue;
                Material[] slots = r.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < slots.Length; i++)
                {
                    Material wanted = explicitMaterial;
                    if (wanted == null && NeedsReplacement(slots[i]))
                        // Model name anywhere first; the slot's own name only next to the model
                        // (generic names like "Material" exist in many packs).
                        wanted = FindProjectMaterial(modelName, null)
                              ?? FindProjectMaterial(slots[i] != null ? slots[i].name : null, modelFolder);
                    if (wanted == null || wanted == slots[i]) continue;
                    slots[i] = wanted;
                    changed = true;
                    replaced++;
                }
                if (changed) r.sharedMaterials = slots;
            }
            return replaced;
        }

        static bool NeedsReplacement(Material m)
        {
            if (m == null) return true;
            string path = AssetDatabase.GetAssetPath(m);
            if (string.IsNullOrEmpty(path) || path.StartsWith("Resources/") || path.StartsWith("Library/")) return true; // built-in default
            string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            return System.Array.IndexOf(ModelExtensions, ext) >= 0;                                         // embedded in the model
        }

        /// <summary>Standalone .mat named exactly name (under folder if given; backup folders ignored), null if none.</summary>
        static Material FindProjectMaterial(string name, string folder)
        {
            if (string.IsNullOrEmpty(name)) return null;
            string key = name + "|" + folder;
            Material found;
            if (cache.TryGetValue(key, out found)) return found;
            string[] guids = string.IsNullOrEmpty(folder)
                ? AssetDatabase.FindAssets(name + " t:Material")
                : AssetDatabase.FindAssets(name + " t:Material", new[] { folder });
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.EndsWith(".mat") || path.Contains("/ORIGINAL/") || path.Contains("/_Recovery/")) continue;
                if (System.IO.Path.GetFileNameWithoutExtension(path) != name) continue;
                found = AssetDatabase.LoadAssetAtPath<Material>(path);
                break;
            }
            cache[key] = found;
            return found;
        }
    }
}
