using System;
using System.Collections.Generic;
using UnityEngine;

public enum AmbienceBiome { Forest, Meadow, Water, Mountain, Village }
public enum AmbienceTimeSlot { Dawn, Day, Dusk, Night }

/// <summary>One cell of the biome x time-of-day grid: a looping bed + sparse one-shots.</summary>
[Serializable]
public class AmbienceLayer
{
    public AmbienceBiome biome;
    public AmbienceTimeSlot slot;

    [Tooltip("Looping bed (2D). Leave empty for silence.")]
    public AudioClip loop;
    [Range(0f, 1f)] public float loopVolume = 0.5f;

    [Tooltip("Random one-shots played in 3D around the player (birds, calls, wind gusts...).")]
    public AudioClip[] oneShots = new AudioClip[0];
    [Range(0f, 1f)] public float oneShotVolume = 0.7f;
    [Tooltip("Seconds between two one-shot attempts (min, max). The attempt succeeds with a probability equal to the layer weight.")]
    public Vector2 oneShotInterval = new Vector2(6f, 18f);

    public bool HasOneShots
    {
        get
        {
            if (oneShots == null) return false;
            foreach (AudioClip c in oneShots) if (c != null) return true;
            return false;
        }
    }
}

/// <summary>
/// Data for the runtime ambience (soundscape, fireflies, morning mist).
/// Lives at Assets/Settings/Ambience/AmbienceProfile.asset and is registered as a
/// Preloaded Asset (Tools/Claudius/Ambience menu) so builds load it without any
/// scene reference. Every clip is optional: missing clips simply mean silence.
/// </summary>
[CreateAssetMenu(fileName = "AmbienceProfile", menuName = "Claudius/Ambience Profile")]
public class AmbienceProfile : ScriptableObject
{
    public const string AssetPath = "Assets/Settings/Ambience/AmbienceProfile.asset";

    static AmbienceProfile active;

    /// <summary>The profile in use (preloaded asset in builds, AssetDatabase in the editor).</summary>
    public static AmbienceProfile Active
    {
        get
        {
#if UNITY_EDITOR
            if (active == null)
                active = UnityEditor.AssetDatabase.LoadAssetAtPath<AmbienceProfile>(AssetPath);
#endif
            if (active == null)
            {
                // Builds: the asset is loaded at startup as a Preloaded Asset.
                // Runtime fallbacks (DontSave defaults) are not candidates.
                foreach (AmbienceProfile p in Resources.FindObjectsOfTypeAll<AmbienceProfile>())
                    if ((p.hideFlags & HideFlags.DontSave) == 0) { active = p; break; }
            }
            return active;
        }
    }

    /// <summary>In-memory profile with default values (no clips) when no asset exists.</summary>
    public static AmbienceProfile CreateDefaults()
    {
        var p = CreateInstance<AmbienceProfile>();
        p.name = "AmbienceProfile (defaults)";
        p.hideFlags = HideFlags.DontSave;
        p.EnsureAllLayers();
        return p;
    }

    [Header("Soundscape")]
    [Tooltip("Folder scanned by Tools/Claudius/Ambience/Assign Clips From Folder.")]
    public string clipFolder = "Assets/Sounds/Ambience";
    [Range(0f, 1f)] public float masterVolume = 0.8f;
    [Tooltip("Seconds for a bed to fade fully in or out when the biome changes.")]
    [Min(0.1f)] public float biomeFadeSeconds = 4f;
    [Tooltip("Hours of overlap between two time slots (dawn -> day...).")]
    [Min(0.1f)] public float slotCrossfadeHours = 1f;
    [Tooltip("Volume factor while the game is paused / in dialogue (timeScale = 0).")]
    [Range(0f, 1f)] public float pausedDuck = 0.4f;
    [Tooltip("Volume factor when the listener is under water.")]
    [Range(0f, 1f)] public float underwaterDuck = 0.15f;

    [Header("One-shots (3D, linear rolloff)")]
    public float oneShotMinDistance = 15f;
    public float oneShotMaxDistance = 55f;
    [Tooltip("AudioSource maxDistance: volume reaches exactly 0 there (linear rolloff).")]
    public float oneShotRolloffMax = 90f;
    [Tooltip("AudioSource minDistance: full volume inside this radius.")]
    public float oneShotRolloffMin = 8f;
    [Min(1)] public int oneShotVoices = 6;

    [Header("Biome detection")]
    [Tooltip("Plants (terrain trees except rocks) in the 60 m square around the listener where forest starts.")]
    public float forestMinPlants = 5f;
    [Tooltip("Plant count at which the forest weight is 1.")]
    public float forestFullPlants = 30f;
    [Tooltip("Distance to the nearest submerged ground where the water weight is 1.")]
    public float waterNearDistance = 20f;
    [Tooltip("Distance to the nearest submerged ground where the water weight is 0.")]
    public float waterFarDistance = 80f;
    [Tooltip("Altitude above the water level where mountain wind starts / is full.")]
    public float mountainStartAltitude = 120f;
    public float mountainFullAltitude = 180f;
    [Tooltip("Distance to a village centre (QuestZone Zone_Village_*) where the village weight is 1 / 0.")]
    public float villageInnerRadius = 70f;
    public float villageOuterRadius = 180f;

    [Header("Fireflies (dusk to dawn)")]
    public bool firefliesEnabled = true;
    public Material fireflyMaterial;
    [Min(10)] public int fireflyMaxParticles = 150;
    [Tooltip("Particles emitted per second at full density.")]
    public float fireflyRate = 35f;
    public float fireflyRadius = 40f;
    [ColorUsage(false, true)] public Color fireflyColor = new Color(2.4f, 2.6f, 0.9f, 1f);
    public Vector2 fireflySize = new Vector2(0.10f, 0.18f);
    public Vector2 fireflyLifetime = new Vector2(5f, 9f);
    [Tooltip("Spawn probability in open, dry places (forest and shore reach 1).")]
    [Range(0f, 1f)] public float fireflyOpenGroundChance = 0.12f;

    [Header("Morning mist (around sunrise)")]
    public bool mistEnabled = true;
    public Material mistMaterial;
    [Min(4)] public int mistMaxParticles = 90;
    public float mistRadius = 100f;
    [Tooltip("Max alpha of one mist puff at the peak of the morning.")]
    [Range(0f, 1f)] public float mistMaxAlpha = 0.35f;
    [Tooltip("Mist colour = fog colour lightened towards white by this amount (unlit puffs).")]
    [Range(0f, 1f)] public float mistBrightness = 0.4f;
    public Vector2 mistSize = new Vector2(22f, 40f);
    public Vector2 mistLifetime = new Vector2(35f, 55f);
    [Tooltip("Ground below this altitude above water counts as low-lying (shores, river beds).")]
    public float mistLowlandAltitude = 25f;
    [Tooltip("A point this much lower than its surroundings (60 m around) counts as a valley.")]
    public float mistValleyDepth = 8f;
    [Tooltip("Mist window, in hours relative to sunrise: full from (sunrise + start) to (sunrise + end).")]
    public float mistStartOffset = -1f;
    public float mistEndOffset = 1.5f;
    [Tooltip("Fade length (hours) on each side of the mist window.")]
    public float mistFadeHours = 2.5f;

    [Header("Layers (biome x time slot)")]
    public List<AmbienceLayer> layers = new List<AmbienceLayer>();

    Dictionary<int, AmbienceLayer> lookup;

    public AmbienceLayer GetLayer(AmbienceBiome biome, AmbienceTimeSlot slot)
    {
        if (lookup == null || lookup.Count != layers.Count) RebuildLookup();
        lookup.TryGetValue(Key(biome, slot), out AmbienceLayer layer);
        return layer;
    }

    static int Key(AmbienceBiome biome, AmbienceTimeSlot slot) => (int)biome * 16 + (int)slot;

    void RebuildLookup()
    {
        lookup = new Dictionary<int, AmbienceLayer>();
        foreach (AmbienceLayer l in layers)
            if (l != null) lookup[Key(l.biome, l.slot)] = l;
    }

    /// <summary>Adds the missing biome x slot cells (keeps existing ones).</summary>
    public void EnsureAllLayers()
    {
        foreach (AmbienceBiome b in Enum.GetValues(typeof(AmbienceBiome)))
            foreach (AmbienceTimeSlot s in Enum.GetValues(typeof(AmbienceTimeSlot)))
                if (layers.Find(l => l != null && l.biome == b && l.slot == s) == null)
                    layers.Add(new AmbienceLayer { biome = b, slot = s });
        lookup = null;
    }

    void OnValidate() => lookup = null;
}
