using UnityEngine;

/// <summary>
/// Shared footstep data (clips per surface, dust colours) for non-player
/// characters. One asset is shared by every NPC / creature using it, and so
/// is its <see cref="FootstepSurfaceResolver"/> (and its collider cache).
/// The default bank lives in Resources so components added at runtime find it.
/// </summary>
[CreateAssetMenu(fileName = "FootstepSoundBank", menuName = "Claudius/Audio/Footstep Sound Bank")]
public class FootstepSoundBank : ScriptableObject
{
    /// <summary>Path under Resources/ of the bank used when none is assigned.</summary>
    public const string DefaultResourcePath = "Footsteps/DefaultFootstepBank";

    [Tooltip("Played when the surface has no specific clip")]
    public AudioClip[] defaultFootstepSounds;

    [Tooltip("Surface-specific clips, matched on material / terrain layer / object name")]
    public FootstepSystem.SurfaceAudioMapping[] surfaceAudio;

    [Tooltip("Dust colour per surface")]
    public FootstepSystem.SurfaceColorMapping[] surfaceColors;

    [System.NonSerialized] FootstepSurfaceResolver resolver;

    public FootstepSurfaceResolver Resolver
    {
        get
        {
            if (resolver == null)
                resolver = new FootstepSurfaceResolver(surfaceAudio, defaultFootstepSounds, surfaceColors);
            return resolver;
        }
    }

    static FootstepSoundBank defaultBank;

    /// <summary>The bank at Resources/<see cref="DefaultResourcePath"/> (null if missing).</summary>
    public static FootstepSoundBank LoadDefault()
    {
        if (defaultBank == null)
            defaultBank = Resources.Load<FootstepSoundBank>(DefaultResourcePath);
        return defaultBank;
    }

    void OnValidate()
    {
        resolver = null; // rebuilt with the edited data on next use
    }
}
