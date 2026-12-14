using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Surface knowledge shared by every footstep component: which surface a
/// ground hit is (material name > terrain layer > object name), which clip
/// to play on it and which dust colour to use.
/// Results per collider are cached (material / object names do not change),
/// so a step costs no string allocation once a collider has been seen.
/// Only terrain hits are re-evaluated, because the layer depends on the point.
/// </summary>
public sealed class FootstepSurfaceResolver
{
    public const string DefaultSurface = "default";
    const string FallbackSurface = "dirt"; // what an unrecognised ground sounds like
    const int MaxCachedColliders = 512;

    struct ColliderSurface
    {
        public string fromMaterial;
        public string fromName;
        public bool isTerrain;
    }

    readonly FootstepSystem.SurfaceAudioMapping[] mappings;
    readonly AudioClip[] defaultClips;
    readonly Dictionary<string, AudioClip[]> clipsBySurface = new Dictionary<string, AudioClip[]>();
    readonly Dictionary<string, Color> colorsBySurface = new Dictionary<string, Color>();
    readonly Dictionary<Collider, ColliderSurface> colliderCache = new Dictionary<Collider, ColliderSurface>();

    public FootstepSurfaceResolver(
        FootstepSystem.SurfaceAudioMapping[] surfaceAudio,
        AudioClip[] defaultFootstepSounds,
        FootstepSystem.SurfaceColorMapping[] surfaceColors)
    {
        mappings = surfaceAudio ?? new FootstepSystem.SurfaceAudioMapping[0];
        defaultClips = WithoutNulls(defaultFootstepSounds);

        if (surfaceColors != null)
        {
            foreach (var mapping in surfaceColors)
            {
                if (mapping != null && !string.IsNullOrEmpty(mapping.surfaceName))
                    colorsBySurface[mapping.surfaceName.ToLower()] = mapping.color;
            }
        }
        if (!colorsBySurface.ContainsKey(DefaultSurface))
            colorsBySurface[DefaultSurface] = Color.white;

        foreach (var mapping in mappings)
        {
            if (mapping == null || string.IsNullOrEmpty(mapping.surfaceName)) continue;
            var clips = WithoutNulls(mapping.audioClips);
            if (clips.Length > 0)
                clipsBySurface[mapping.surfaceName.ToLower()] = clips;
        }
    }

    /// <summary>
    /// Loose, dry ground that puffs dust under a foot (dirt, sand, path, ground). Grass, stone,
    /// wood, water and unknown surfaces stay clean.
    /// </summary>
    public static bool RaisesDust(string surface)
    {
        if (string.IsNullOrEmpty(surface)) return false;
        string s = surface.ToLowerInvariant();
        return s == "dirt" || s == "sand" || s == "path" || s == "ground";
    }

    /// <summary>Surface name of a ground hit ("default" when nothing matches).</summary>
    public string Resolve(RaycastHit hit, TerrainLayerDetector terrainDetector)
    {
        Collider collider = hit.collider;
        if (collider == null) return DefaultSurface;

        if (!colliderCache.TryGetValue(collider, out ColliderSurface info))
        {
            info = Describe(collider);
            if (colliderCache.Count >= MaxCachedColliders) colliderCache.Clear();
            colliderCache[collider] = info;
        }

        // Priority 1: material
        if (info.fromMaterial != DefaultSurface) return info.fromMaterial;

        // Priority 2: terrain layer at the hit point
        if (info.isTerrain && terrainDetector != null)
        {
            string terrainSurface = terrainDetector.GetCurrentTerrainSurface(hit.point, collider.GetComponent<Terrain>());
            if (!string.IsNullOrEmpty(terrainSurface)) return terrainSurface;
        }

        // Priority 3: object name
        return info.fromName;
    }

    /// <summary>Surface whose name or alternative keyword appears in <paramref name="name"/>.</summary>
    public string Match(string name)
    {
        if (string.IsNullOrEmpty(name)) return DefaultSurface;
        string lowerName = name.ToLower();

        foreach (var mapping in mappings)
        {
            if (mapping == null || string.IsNullOrEmpty(mapping.surfaceName)) continue;

            if (lowerName.Contains(mapping.surfaceName.ToLower()))
                return mapping.surfaceName;

            if (mapping.alternativeKeywords == null) continue;
            foreach (string keyword in mapping.alternativeKeywords)
            {
                if (!string.IsNullOrEmpty(keyword) && lowerName.Contains(keyword.ToLower()))
                    return mapping.surfaceName;
            }
        }
        return DefaultSurface;
    }

    /// <summary>
    /// Random clip for the surface. Surfaces without clips (unknown ground,
    /// wood, floor...) sound like dirt; the bank's default clips are the last resort.
    /// </summary>
    public AudioClip PickClip(string surface)
    {
        if (clipsBySurface.TryGetValue(surface.ToLower(), out AudioClip[] clips) && clips.Length > 0)
            return clips[Random.Range(0, clips.Length)];

        if (clipsBySurface.TryGetValue(FallbackSurface, out clips) && clips.Length > 0)
            return clips[Random.Range(0, clips.Length)];

        if (defaultClips.Length > 0)
            return defaultClips[Random.Range(0, defaultClips.Length)];

        return null;
    }

    public Color GetColor(string surface)
    {
        return colorsBySurface.TryGetValue(surface.ToLower(), out Color color)
            ? color
            : colorsBySurface[DefaultSurface];
    }

    ColliderSurface Describe(Collider collider)
    {
        var info = new ColliderSurface
        {
            fromMaterial = DefaultSurface,
            fromName = Match(collider.gameObject.name),
            isTerrain = collider is TerrainCollider || collider.GetComponent<Terrain>() != null
        };

        // sharedMaterial: same name without " (Instance)", and does not clone
        // the ground's material like Renderer.material would.
        Renderer renderer = collider.GetComponent<Renderer>();
        if (renderer != null && renderer.sharedMaterial != null)
        {
            string materialName = renderer.sharedMaterial.name.ToLower()
                .Replace(" (instance)", "")
                .Replace("_mat", "")
                .Replace("material", "");
            info.fromMaterial = Match(materialName);
        }
        return info;
    }

    static AudioClip[] WithoutNulls(AudioClip[] clips)
    {
        if (clips == null) return new AudioClip[0];
        var valid = new List<AudioClip>(clips.Length);
        foreach (var clip in clips)
            if (clip != null) valid.Add(clip);
        return valid.ToArray();
    }
}
