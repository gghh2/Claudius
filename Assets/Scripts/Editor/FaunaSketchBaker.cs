using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Editor: bakes one reference sketch per creature prefab with the runtime
/// sketch renderer (Resources/Fauna/Sketches/&lt;species_id&gt;.png). Used by the
/// fauna notebook when a page has no runtime sketch. Prefabs are opened in an
/// isolated preview scene: the open scenes are never touched.
/// </summary>
public static class FaunaSketchBaker
{
    const string CreaturesFolder = "Assets/Prefabs/Creatures";
    const string OutputFolder = "Assets/Resources/Fauna/Sketches";

    [MenuItem("Tools/Fauna/Bake Reference Sketches")]
    public static void BakeAll()
    {
        Directory.CreateDirectory(OutputFolder);
        int baked = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { CreaturesFolder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetDirectoryName(path).Replace('\\', '/') != CreaturesFolder) continue; // not Flyers/
            if (BakePrefab(path)) baked++;
        }
        AssetDatabase.Refresh();
        Debug.Log($"[FaunaNotebook] {baked} esquisse(s) de référence générée(s) dans {OutputFolder}");
    }

    /// <summary>Bakes the sketch of one creature prefab. False if it is not a known species.</summary>
    public static bool BakePrefab(string prefabPath)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
        try
        {
            CreatureBrain brain = root.GetComponent<CreatureBrain>();
            CreatureSpeciesId species = CreatureSpecies.Identify(root.name);
            if (brain == null || species == CreatureSpeciesId.Unknown) return false;

            PoseIdle(root);
            Texture2D sketch = FaunaSketchRenderer.Capture(root, species.GetHashCode() * 7919);
            if (sketch == null) return false;

            string file = $"{OutputFolder}/{FaunaSpeciesRegistry.Id(species)}.png";
            File.WriteAllBytes(file, sketch.EncodeToPNG());
            Object.DestroyImmediate(sketch);
            AssetDatabase.ImportAsset(file);
            if (AssetImporter.GetAtPath(file) is TextureImporter importer)
            {
                importer.textureType = TextureImporterType.Default;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = false;
                importer.sRGBTexture = true;
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.SaveAndReimport();
            }
            return true;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    /// <summary>Samples the Idle clip so that the reference sketch is not a bind pose.</summary>
    static void PoseIdle(GameObject root)
    {
        Animator animator = root.GetComponentInChildren<Animator>();
        if (animator == null || animator.runtimeAnimatorController == null) return;
        foreach (AnimationClip clip in animator.runtimeAnimatorController.animationClips)
        {
            if (clip == null || !clip.name.ToLowerInvariant().Contains("idle")) continue;
            clip.SampleAnimation(animator.gameObject, clip.length * 0.3f);
            return;
        }
    }
}
