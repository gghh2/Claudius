using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Editor tools for the runtime ambience (Tools/Claudius/Ambience):
/// - create/update the AmbienceProfile asset, its particle materials, and register it
///   as a Preloaded Asset so builds find it without any scene reference;
/// - assign clips from Assets/Sounds/Ambience by file-name convention:
///     amb_&lt;biome&gt;_&lt;slot&gt;_loop[...]        -> looping bed
///     amb_&lt;biome&gt;_&lt;slot&gt;_&lt;anything&gt;[...]   -> one-shot
///   biome: forest | meadow | water | mountain | village
///   slot : dawn | day | dusk | night | all, or several joined with '-' (e.g. dusk-night)
///   The folder is the source of truth: layers get exactly the clips found.
/// </summary>
public static class AmbienceProfileTools
{
    const string SettingsFolder = "Assets/Settings/Ambience";
    const string FireflyMaterialPath = SettingsFolder + "/Ambience_Fireflies.mat";
    const string MistMaterialPath = SettingsFolder + "/Ambience_Mist.mat";
    static readonly string[] AudioExtensions = { ".wav", ".mp3", ".ogg", ".aif", ".aiff", ".flac" };

    [MenuItem("Tools/Claudius/Ambience/Create Or Update Profile")]
    public static AmbienceProfile CreateOrUpdateProfile()
    {
        EnsureFolder(SettingsFolder);
        var profile = AssetDatabase.LoadAssetAtPath<AmbienceProfile>(AmbienceProfile.AssetPath);
        if (profile == null)
        {
            profile = ScriptableObject.CreateInstance<AmbienceProfile>();
            AssetDatabase.CreateAsset(profile, AmbienceProfile.AssetPath);
        }

        int before = profile.layers.Count;
        profile.EnsureAllLayers();
        for (int i = before; i < profile.layers.Count; i++) ApplyLayerDefaults(profile.layers[i]);

        profile.fireflyMaterial = EnsureMaterial(FireflyMaterialPath, AmbienceParticles.ConfigureFireflyMaterial);
        profile.mistMaterial = EnsureMaterial(MistMaterialPath, AmbienceParticles.ConfigureMistMaterial);

        EditorUtility.SetDirty(profile);
        AssetDatabase.SaveAssets();
        RegisterPreloaded(profile);
        Debug.Log($"[Ambience] Profile ready at {AmbienceProfile.AssetPath} ({profile.layers.Count} layers).");
        return profile;
    }

    [MenuItem("Tools/Claudius/Ambience/Assign Clips From Folder")]
    public static void AssignClipsFromFolder()
    {
        AmbienceProfile profile = CreateOrUpdateProfile();
        string folder = profile.clipFolder.TrimEnd('/');
        if (!AssetDatabase.IsValidFolder(folder))
        {
            EnsureFolder(folder);
            foreach (string biome in Enum.GetNames(typeof(AmbienceBiome))) EnsureFolder(folder + "/" + biome);
            Debug.Log($"[Ambience] Created {folder}/<Biome>/ — drop the generated clips there and run this menu again.");
            return;
        }

        var loops = new Dictionary<AmbienceLayer, AudioClip>();
        var oneShots = new Dictionary<AmbienceLayer, List<AudioClip>>();
        int ignored = 0;

        foreach (string guid in AssetDatabase.FindAssets("t:AudioClip", new[] { folder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (!AudioExtensions.Contains(Path.GetExtension(path).ToLowerInvariant())) continue;
            if (!TryParse(Path.GetFileNameWithoutExtension(path), out AmbienceBiome biome, out List<AmbienceTimeSlot> slots, out bool isLoop))
            {
                ignored++;
                Debug.LogWarning($"[Ambience] Ignored (name does not follow amb_<biome>_<slot>_...): {path}");
                continue;
            }

            ConfigureImport(path, isLoop);
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            foreach (AmbienceTimeSlot slot in slots)
            {
                AmbienceLayer layer = profile.GetLayer(biome, slot);
                if (layer == null) continue;
                if (isLoop)
                {
                    if (loops.ContainsKey(layer))
                        Debug.LogWarning($"[Ambience] Several loops for {biome}/{slot}: keeping {loops[layer].name}, ignoring {clip.name}.");
                    else loops[layer] = clip;
                }
                else
                {
                    if (!oneShots.TryGetValue(layer, out List<AudioClip> list)) oneShots[layer] = list = new List<AudioClip>();
                    list.Add(clip);
                }
            }
        }

        int loopCount = 0, shotCount = 0;
        foreach (AmbienceLayer layer in profile.layers)
        {
            layer.loop = loops.TryGetValue(layer, out AudioClip l) ? l : null;
            layer.oneShots = oneShots.TryGetValue(layer, out List<AudioClip> s) ? s.OrderBy(c => c.name).ToArray() : new AudioClip[0];
            if (layer.loop != null) loopCount++;
            shotCount += layer.oneShots.Length;
        }

        EditorUtility.SetDirty(profile);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Ambience] Clips assigned from {folder}: {loopCount} loops, {shotCount} one-shot slots, {ignored} ignored files.");
    }

    // ===== Naming convention =====

    static bool TryParse(string fileName, out AmbienceBiome biome, out List<AmbienceTimeSlot> slots, out bool isLoop)
    {
        biome = default;
        slots = new List<AmbienceTimeSlot>();
        isLoop = false;

        string[] parts = fileName.ToLowerInvariant().Split('_');
        if (parts.Length < 4 || parts[0] != "amb") return false;
        if (!Enum.TryParse(parts[1], true, out biome)) return false;

        foreach (string token in parts[2].Split('-'))
        {
            if (token == "all")
            {
                slots.AddRange((AmbienceTimeSlot[])Enum.GetValues(typeof(AmbienceTimeSlot)));
                continue;
            }
            if (!Enum.TryParse(token, true, out AmbienceTimeSlot slot)) return false;
            if (!slots.Contains(slot)) slots.Add(slot);
        }
        isLoop = parts[3] == "loop";
        return slots.Count > 0;
    }

    /// <summary>Loops: streamed Vorbis (low memory). One-shots: mono (3D), compressed in memory.</summary>
    static void ConfigureImport(string path, bool isLoop)
    {
        if (!(AssetImporter.GetAtPath(path) is AudioImporter importer)) return;
        AudioImporterSampleSettings settings = importer.defaultSampleSettings;
        settings.compressionFormat = AudioCompressionFormat.Vorbis;
        settings.quality = isLoop ? 0.6f : 0.7f;
        settings.loadType = isLoop ? AudioClipLoadType.Streaming : AudioClipLoadType.CompressedInMemory;

        bool changed = importer.forceToMono != !isLoop
                    || importer.loadInBackground != isLoop
                    || importer.defaultSampleSettings.loadType != settings.loadType
                    || importer.defaultSampleSettings.compressionFormat != settings.compressionFormat;
        if (!changed) return;

        importer.forceToMono = !isLoop;
        importer.loadInBackground = isLoop;
        importer.defaultSampleSettings = settings;
        importer.SaveAndReimport();
    }

    // ===== Defaults =====

    static void ApplyLayerDefaults(AmbienceLayer layer)
    {
        // Beds: forest/meadow are the base, water/village/mountain add on top.
        switch (layer.biome)
        {
            case AmbienceBiome.Forest: layer.loopVolume = 0.55f; layer.oneShotVolume = 0.7f; layer.oneShotInterval = new Vector2(5f, 14f); break;
            case AmbienceBiome.Meadow: layer.loopVolume = 0.45f; layer.oneShotVolume = 0.6f; layer.oneShotInterval = new Vector2(8f, 20f); break;
            case AmbienceBiome.Water: layer.loopVolume = 0.5f; layer.oneShotVolume = 0.6f; layer.oneShotInterval = new Vector2(6f, 16f); break;
            case AmbienceBiome.Mountain: layer.loopVolume = 0.6f; layer.oneShotVolume = 0.55f; layer.oneShotInterval = new Vector2(10f, 25f); break;
            case AmbienceBiome.Village: layer.loopVolume = 0.35f; layer.oneShotVolume = 0.5f; layer.oneShotInterval = new Vector2(7f, 18f); break;
        }
        if (layer.slot == AmbienceTimeSlot.Night)
            layer.oneShotInterval = new Vector2(layer.oneShotInterval.x * 1.5f, layer.oneShotInterval.y * 2f); // rarer, more striking
    }

    // ===== Assets =====

    static Material EnsureMaterial(string path, Action<Material> configure)
    {
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            Shader shader = Shader.Find(AmbienceParticles.ParticleShaderName);
            if (shader == null)
            {
                Debug.LogError($"[Ambience] Shader '{AmbienceParticles.ParticleShaderName}' not found: cannot create {path}.");
                return null;
            }
            material = new Material(shader);
            configure(material);
            AssetDatabase.CreateAsset(material, path);
        }
        return material;
    }

    static void RegisterPreloaded(AmbienceProfile profile)
    {
        List<UnityEngine.Object> preloaded = PlayerSettings.GetPreloadedAssets().ToList();
        preloaded.RemoveAll(o => o == null);
        if (preloaded.Contains(profile)) return;
        preloaded.Add(profile);
        PlayerSettings.SetPreloadedAssets(preloaded.ToArray());
        AssetDatabase.SaveAssets();
        Debug.Log("[Ambience] AmbienceProfile registered in Player Settings > Preloaded Assets (needed for builds).");
    }

    static void EnsureFolder(string folder)
    {
        if (AssetDatabase.IsValidFolder(folder)) return;
        string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
    }
}
