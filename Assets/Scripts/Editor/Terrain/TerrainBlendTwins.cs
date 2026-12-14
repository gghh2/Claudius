using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Single source of truth for terrain-blend materials: for an opaque URP Lit / Simple Lit
/// material, its "twin" is a copy on Claudius/LitTerrainBlend in
/// Assets/Materials/TerrainBlend/&lt;name&gt;_TerrainBlend.mat (the original is never modified:
/// asset-store materials stay intact). The twin remembers its original (importer userData)
/// and is re-synced from it whenever the original is saved / reimported, keeping its own
/// blend settings. Every twin is recorded in Resources/TerrainBlendMaterialMap.asset for the
/// runtime helper (TerrainBlendRuntime).
/// </summary>
public static class TerrainBlendTwins
{
    public const string TwinFolder = "Assets/Materials/TerrainBlend";
    const string TwinSuffix = "_TerrainBlend";
    const string SourceTag = "TerrainBlendSource:";
    const string MapPath = "Assets/Resources/" + TerrainBlendMaterialMap.ResourceName + ".asset";

    static readonly string[] BlendProperties =
    {
        "_TerrainBlendHeight", "_TerrainBlendNoise", "_TerrainBlendNoiseScale", "_TerrainBlendContrast",
        "_TerrainBlendNormalStrength", "_TerrainBlendTopCoverage", "_TerrainBlendTopThreshold", "_TerrainBlendFloorProtect",
    };

    static readonly Dictionary<Material, Material> s_Cache = new Dictionary<Material, Material>();
    static TerrainBlendMaterialMap s_Map;
    static Shader s_BlendShader;
    static LitTerrainBlendShaderGUI s_Gui;

    /// <summary>Twin of an eligible material (created on first request), or null.</summary>
    public static Material GetOrCreateTwin(Material source)
    {
        if (TerrainBlendEligibility.Classify(source) != TerrainBlendEligibility.MaterialVerdict.Eligible) return null;
        if (s_Cache.TryGetValue(source, out Material cached) && cached != null) return cached;

        string sourcePath = AssetDatabase.GetAssetPath(source);
        if (string.IsNullOrEmpty(sourcePath)) return null; // runtime / embedded-only material: leave it
        string sourceGuid = AssetDatabase.AssetPathToGUID(sourcePath);
        // Materials embedded in a model (.fbx) share the model's GUID: key them by name too.
        string sourceKey = AssetDatabase.IsSubAsset(source) || !sourcePath.EndsWith(".mat")
            ? sourceGuid + "/" + source.name
            : sourceGuid;

        string twinPath = FindTwinPath(source, sourceKey);
        Material twin = AssetDatabase.LoadAssetAtPath<Material>(twinPath);
        if (twin == null)
        {
            EnsureFolder(TwinFolder);
            twin = new Material(source) { name = Path.GetFileNameWithoutExtension(twinPath) };
            AssignBlendShader(twin, source);
            ApplyDefaultProfile(twin, source, sourcePath);
            AssetDatabase.CreateAsset(twin, twinPath);
            AssetImporter importer = AssetImporter.GetAtPath(twinPath);
            importer.userData = SourceTag + sourceKey;
            importer.SaveAndReimport();
            twin = AssetDatabase.LoadAssetAtPath<Material>(twinPath);
        }
        else
        {
            SyncFromSource(twin, source);
        }

        s_Cache[source] = twin;
        RecordInMap(source, twin);
        return twin;
    }

    /// <summary>Original of a twin, or null.</summary>
    public static Material FindSource(Material twin)
    {
        string key = SourceKeyOf(AssetDatabase.GetAssetPath(twin));
        if (string.IsNullOrEmpty(key)) return null;
        int slash = key.IndexOf('/');
        string guid = slash >= 0 ? key.Substring(0, slash) : key;
        string path = AssetDatabase.GUIDToAssetPath(guid);
        if (string.IsNullOrEmpty(path)) return null;
        if (slash < 0) return AssetDatabase.LoadAssetAtPath<Material>(path);
        string name = key.Substring(slash + 1);
        foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(path))
            if (o is Material m && m.name == name) return m;
        return null;
    }

    /// <summary>Records every twin of the twin folder in the runtime map.</summary>
    public static void RebuildMap()
    {
        if (!AssetDatabase.IsValidFolder(TwinFolder)) return;
        foreach (string guid in AssetDatabase.FindAssets("t:Material", new[] { TwinFolder }))
        {
            Material twin = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
            Material source = twin != null ? FindSource(twin) : null;
            if (source != null) RecordInMap(source, twin);
        }
        if (s_Map != null) AssetDatabase.SaveAssetIfDirty(s_Map);
    }

    /// <summary>Re-syncs the twins of the given (re)imported material paths.</summary>
    public static void SyncTwinsOfSources(IEnumerable<string> importedPaths)
    {
        HashSet<string> guids = null;
        foreach (string path in importedPaths)
        {
            if (!path.EndsWith(".mat") || path.StartsWith(TwinFolder)) continue;
            (guids ??= new HashSet<string>()).Add(AssetDatabase.AssetPathToGUID(path));
        }
        if (guids == null || !AssetDatabase.IsValidFolder(TwinFolder)) return;

        foreach (string twinGuid in AssetDatabase.FindAssets("t:Material", new[] { TwinFolder }))
        {
            string twinPath = AssetDatabase.GUIDToAssetPath(twinGuid);
            string key = SourceKeyOf(twinPath);
            if (key == null || !guids.Contains(key)) continue;
            Material twin = AssetDatabase.LoadAssetAtPath<Material>(twinPath);
            Material source = FindSource(twin);
            if (twin != null && source != null && TerrainBlendEligibility.Classify(source) == TerrainBlendEligibility.MaterialVerdict.Eligible)
            {
                SyncFromSource(twin, source);
                AssetDatabase.SaveAssetIfDirty(twin);
            }
        }
    }

    // ---------------------------------------------------------------------------------

    static void SyncFromSource(Material twin, Material source)
    {
        var tuning = new float[BlendProperties.Length];
        for (int i = 0; i < BlendProperties.Length; i++)
            tuning[i] = twin.HasProperty(BlendProperties[i]) ? twin.GetFloat(BlendProperties[i]) : float.NaN;

        twin.shader = source.shader;
        twin.CopyPropertiesFromMaterial(source);
        AssignBlendShader(twin, source);
        for (int i = 0; i < BlendProperties.Length; i++)
            if (!float.IsNaN(tuning[i])) twin.SetFloat(BlendProperties[i], tuning[i]);
        EditorUtility.SetDirty(twin);
    }

    // Natural surfaces (rocks, stones, cliffs) take the full blend; anything else (buildings,
    // machines, props) gets a lower band and keeps its floors / steps out of the blend.
    static void ApplyDefaultProfile(Material twin, Material source, string sourcePath)
    {
        string key = (sourcePath + "/" + source.name).ToLowerInvariant();
        bool natural = key.Contains("rock") || key.Contains("stone") || key.Contains("boulder")
                       || key.Contains("cliff") || key.Contains("pebble") || key.Contains("ruin");
        if (natural) return; // shader defaults
        twin.SetFloat("_TerrainBlendHeight", 0.35f);
        twin.SetFloat("_TerrainBlendNormalStrength", 0.6f);
        twin.SetFloat("_TerrainBlendFloorProtect", 1f);
    }

    static void AssignBlendShader(Material twin, Material source)
    {
        if (s_BlendShader == null) s_BlendShader = Shader.Find(TerrainBlendEligibility.BlendShaderName);
        twin.shader = s_BlendShader;
        // Simple Lit → Lit: let URP's Lit inspector rebuild the keywords from the properties.
        if (source.shader.name == TerrainBlendEligibility.SimpleLitShaderName)
        {
            s_Gui ??= new LitTerrainBlendShaderGUI();
            s_Gui.ValidateMaterial(twin);
        }
    }

    static void RecordInMap(Material source, Material twin)
    {
        if (s_Map == null)
        {
            s_Map = AssetDatabase.LoadAssetAtPath<TerrainBlendMaterialMap>(MapPath);
            if (s_Map == null)
            {
                EnsureFolder("Assets/Resources");
                s_Map = ScriptableObject.CreateInstance<TerrainBlendMaterialMap>();
                AssetDatabase.CreateAsset(s_Map, MapPath);
            }
        }
        if (s_Map.TryGetTwin(source, out Material existing) && existing == twin) return;
        s_Map.Set(source, twin);
        s_Map.RemoveMissing();
        EditorUtility.SetDirty(s_Map);
    }

    // <name>_TerrainBlend.mat, or <name>_<guid8>_TerrainBlend.mat if another original took the name.
    static string FindTwinPath(Material source, string sourceKey)
    {
        string safeName = string.Join("_", source.name.Split(Path.GetInvalidFileNameChars()));
        string path = $"{TwinFolder}/{safeName}{TwinSuffix}.mat";
        string owner = SourceKeyOf(path);
        if (owner == null || owner == sourceKey) return path;
        return $"{TwinFolder}/{safeName}_{sourceKey.Substring(0, 8)}{TwinSuffix}.mat";
    }

    static string SourceKeyOf(string twinPath)
    {
        if (string.IsNullOrEmpty(twinPath)) return null;
        AssetImporter importer = AssetImporter.GetAtPath(twinPath);
        if (importer == null || string.IsNullOrEmpty(importer.userData) || !importer.userData.StartsWith(SourceTag))
            return null;
        return importer.userData.Substring(SourceTag.Length);
    }

    static void EnsureFolder(string folder)
    {
        if (AssetDatabase.IsValidFolder(folder)) return;
        string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
    }
}

/// <summary>Keeps twins in sync when an original material is saved or reimported.</summary>
class TerrainBlendTwinSync : AssetPostprocessor
{
    static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
    {
        if (imported.Length == 0) return;
        // Deferred: twins are written outside the import callback.
        var paths = new List<string>(imported);
        TerrainBlendAuto.QueueImportedPrefabs(paths);
        if (paths.Exists(p => p.EndsWith(".mat")))
            EditorApplication.delayCall += () => TerrainBlendTwins.SyncTwinsOfSources(paths);
    }
}
