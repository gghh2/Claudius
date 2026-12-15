using System;
using UnityEngine;

/// <summary>
/// Sounds of the fishing (SOUND_REQUESTS S24 to S30). Asset in Resources/Survival/FishingAssets (built by
/// Tools/Claudius/Survival/Fishing assets - Build, with provisional dry clips until the real ones exist).
/// Without it the fishing works, silent.
/// </summary>
public class FishingAssets : ScriptableObject
{
    public const string ResourcePath = "Survival/FishingAssets";

    public AudioClip cast;       // S24
    public AudioClip bite;       // S25 (also the nibble, quieter)
    public AudioClip reel;       // S26
    public AudioClip flap;       // S27
    public AudioClip spear;      // S28
    public AudioClip snap;       // S29
    public AudioClip jump;       // S30 (ambience, P5)

    static FishingAssets instance;
    static bool loadAttempted;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { instance = null; loadAttempted = false; }

    public static FishingAssets Instance
    {
        get
        {
            if (!loadAttempted)
            {
                loadAttempted = true;
                instance = Resources.Load<FishingAssets>(ResourcePath);
                if (instance == null) Debug.LogWarning("[Fish] FishingAssets absent (Resources/" + ResourcePath + ") : pêche sans son.");
            }
            return instance;
        }
    }

    public static void Play(Func<FishingAssets, AudioClip> pick, Vector3 at, float volume = 0.8f, float maxDistance = 20f)
    {
        FishingAssets a = Instance;
        AudioClip clip = a != null ? pick(a) : null;
        if (clip != null) WeaponFx.Play(clip, at, volume, maxDistance);
    }
}
