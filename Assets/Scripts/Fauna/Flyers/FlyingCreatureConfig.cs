using System;
using UnityEngine;

/// <summary>How a flyer is drawn.</summary>
public enum FlyerRenderMode
{
    /// <summary>GPU instancing of one static mesh; the wings are flapped by the FlyerFlap shader. Cheapest.</summary>
    InstancedMesh,
    /// <summary>One pooled GameObject per animal (skinned / Animator models, or any prefab).</summary>
    Prefab
}

/// <summary>Where a flock likes to go (wander targets, thermals).</summary>
[Flags]
public enum FlyerHabitat
{
    Forest = 1 << 0,
    Meadow = 1 << 1,
    Lake = 1 << 2,
    Cliff = 1 << 3,
    Mountain = 1 << 4,
    VillageOutskirts = 1 << 5
}

/// <summary>Where a flyer can land.</summary>
[Flags]
public enum FlyerPerch
{
    /// <summary>Top of the tall terrain trees (TerrainData.treeInstances).</summary>
    TreeCanopy = 1 << 0,
    /// <summary>Open, flat, dry ground (meadows).</summary>
    Ground = 1 << 1,
    /// <summary>Top of the Cliff_* props (VegetationRocks) and of tall rocks.</summary>
    CliffTop = 1 << 2,
    /// <summary>Steep, high terrain (ridges, mountain flanks).</summary>
    HighTerrain = 1 << 3
}

/// <summary>
/// One kind of flying creature (small birds, pterosaurs...). Every asset in a
/// Resources/Flyers folder (here Assets/Settings/Fauna/Resources/Flyers/) is
/// spawned in the Game scene by <see cref="FlyerManager"/>: adding a species
/// is adding an asset, no code.
/// </summary>
[CreateAssetMenu(menuName = "Claudius/Fauna/Flying Creature Config", fileName = "FlyingCreatureConfig")]
public class FlyingCreatureConfig : ScriptableObject
{
    public const string ResourceFolder = "Flyers";

    [Tooltip("Spawn this species.")]
    public bool spawnEnabled = true;
    [Tooltip("Stable id (snake_case) used by the population hook and the logs.")]
    public string speciesId = "small_bird";

    // ------------------------------------------------------------------ model
    [Header("Model (swap here, no code change)")]
    [Tooltip(
        "How the animal is drawn.\n\n" +
        "InstancedMesh (default, cheapest): 'mesh' + 'material'. The mesh is static (no rig); the FlyerFlap shader " +
        "bends the wings. Requirements: object space +Z forward (head), +Y up, wings along +/-X, origin on the body " +
        "at the wing roots. If the model is authored differently, fix it with modelEuler / modelOffset. Set " +
        "shoulderHalfWidth (|x| where the wings start bending) and wingHalfSpan (|x| of the tips) to the model. Use " +
        "a material on the 'Claudius/Fauna/FlyerFlap' shader (base map + colour; untick 'Use Vertex Colour' for a " +
        "textured model).\n\n" +
        "Prefab (rigged / skinned real Pteranodon): 'prefab' is instantiated once per animal (pooled). The root " +
        "is moved, banked and pitched by the flight code. If it has an Animator, these optional parameters are " +
        "driven: float 'Flap' (0 glide .. 1 full flapping), float 'FlapSpeed' (flap cycles/s), float 'Speed' " +
        "(m/s), bool 'Perched', trigger 'TakeOff'. Typical controller: a Glide/Flap blend tree on 'Flap' (clip " +
        "speed x 'FlapSpeed'), a Perched state on 'Perched'. Root motion must be off. A static prefab whose " +
        "renderers use FlyerFlap is flapped by the shader like the instanced path.")]
    public FlyerRenderMode renderMode = FlyerRenderMode.InstancedMesh;
    public Mesh mesh;
    public Material material;
    public GameObject prefab;
    [Tooltip("Uniform scale applied to the model. Keep 1 for a model authored at real size (realistic look).")]
    public float modelScale = 1f;
    [Tooltip("Rotation applied to the model to make it face +Z with wings on X (e.g. (0,180,0) if it faces -Z).")]
    public Vector3 modelEuler;
    [Tooltip("Offset (model space, before scale) to put the pivot on the body.")]
    public Vector3 modelOffset;
    [Tooltip("Per-individual size variation (min, max multiplier).")]
    public Vector2 sizeVariation = new Vector2(0.9f, 1.1f);

    [Header("Wing flap (FlyerFlap shader / Animator)")]
    [Tooltip("|x| (model space, m) where the wings start bending.")]
    public float shoulderHalfWidth = 0.035f;
    [Tooltip("|x| (model space, m) of the wing tips.")]
    public float wingHalfSpan = 0.35f;
    [Tooltip("Wing stroke amplitude (degrees, each side of the glide pose).")]
    public float flapAngle = 50f;
    [Tooltip("Wing beats per second at full flapping.")]
    public float flapFrequency = 9f;
    [Tooltip("Phase lag of the tips behind the shoulders (radians): a whip-like stroke.")]
    public float tipLag = 0.7f;
    [Tooltip("Body up/down motion against the stroke (m, model space).")]
    public float bodyBob = 0.01f;
    [Tooltip("Glide dihedral (degrees): wings slightly raised (birds) or lowered (pterosaurs, negative).")]
    public float glideDihedral = 4f;

    [Header("Shadows")]
    [Tooltip("Cast real (shadow-map) shadows. Shadow maps only reach the URP shadow distance.")]
    public bool castShadows = false;
    [Tooltip("Real shadows only while this low above the ground (m). 0 = always.")]
    public float shadowMaxHeight = 0f;
    [Tooltip("Soft ground blob under the animal beyond the shadow-map distance (big flyers).")]
    public bool blobShadow = false;
    public Material blobShadowMaterial;
    [Tooltip("Blob visible while the animal is lower than this above the ground (m).")]
    public float blobShadowMaxHeight = 70f;
    [Tooltip("Blob size (across the wings, along the body) in metres, at scale 1.")]
    public Vector2 blobShadowSize = new Vector2(6.5f, 2.6f);
    [Range(0f, 1f)] public float blobShadowOpacity = 0.45f;

    // ------------------------------------------------------------------ population
    [Header("Population")]
    [Tooltip("Number of flocks / groups in the world (the population hook may override it).")]
    public int flockCount = 9;
    [Tooltip("Individuals per flock (min, max).")]
    public Vector2Int flockSize = new Vector2Int(8, 25);
    [Tooltip("Hard cap of individuals of this species alive.")]
    public int maxIndividuals = 150;
    [Tooltip("Where the flocks wander and circle.")]
    public FlyerHabitat habitats = FlyerHabitat.Forest | FlyerHabitat.Meadow | FlyerHabitat.VillageOutskirts;
    [Tooltip("Wander targets are picked within this distance (m) of the flock home.")]
    public float homeRange = 450f;

    // ------------------------------------------------------------------ flight
    [Header("Flight")]
    [Tooltip("Cruise air speed (m/s).")]
    public float cruiseSpeed = 11f;
    [Tooltip("Speed limits (m/s).")]
    public float minSpeed = 6f;
    public float maxSpeed = 17f;
    [Tooltip("Max heading change (deg/s).")]
    public float turnRate = 140f;
    [Tooltip("Max bank angle (deg) in turns.")]
    public float maxBank = 55f;
    [Tooltip("Bank angle per deg/s of turn rate.")]
    public float bankPerTurnRate = 0.6f;
    [Tooltip("Body pitch per degree of flight path angle.")]
    public float pitchResponse = 0.8f;
    [Tooltip("Flight height above the obstacles (terrain, canopy, cliffs): min, max (m).")]
    public Vector2 altitudeBand = new Vector2(8f, 35f);
    [Tooltip("Climb / sink rate limits (m/s).")]
    public float maxClimbRate = 4f;
    public float maxSinkRate = 3f;
    [Tooltip("Terrain look-ahead (seconds of flight).")]
    public float lookAhead = 2.5f;

    [Header("Flapping vs gliding")]
    [Tooltip("Fraction of level cruise spent flapping (1 = always, 0.05 = soaring with rare beats).")]
    [Range(0f, 1f)] public float flapDuty = 0.55f;
    [Tooltip("Duration of one flapping burst (s, min/max).")]
    public Vector2 flapBurst = new Vector2(0.5f, 1.2f);
    [Tooltip("Speed lost per second while gliding without flapping (m/s), regained by flapping.")]
    public float glideSpeedLoss = 1.2f;

    [Header("Flock (boids)")]
    public float neighbourRadius = 8f;
    public float separationDistance = 1.6f;
    public float separationWeight = 2.2f;
    public float alignmentWeight = 1.0f;
    public float cohesionWeight = 0.9f;
    public float goalWeight = 0.8f;
    [Tooltip("Radius (m) of the formation kept by distant (path-following) flocks.")]
    public float formationSpread = 7f;
    [Tooltip("Vertical spread of the individuals inside the altitude band (m).")]
    public float verticalSpread = 4f;

    [Header("Circling / thermals")]
    [Tooltip("Chance to circle (thermal) on reaching a wander target.")]
    [Range(0f, 1f)] public float circleChance = 0.25f;
    public Vector2 circleRadius = new Vector2(12f, 25f);
    public Vector2 circleDuration = new Vector2(10f, 25f);
    [Tooltip("Height gained while circling (m above the band).")]
    public float circleClimb = 10f;

    // ------------------------------------------------------------------ perching
    [Header("Landing and perching")]
    public FlyerPerch perches = FlyerPerch.TreeCanopy | FlyerPerch.Ground;
    [Tooltip("Chance to land on reaching a wander target.")]
    [Range(0f, 1f)] public float perchChance = 0.35f;
    [Tooltip("Rest duration on a perch (s).")]
    public Vector2 restDuration = new Vector2(20f, 70f);
    [Tooltip("Perches are searched within this radius (m) of the flock.")]
    public float perchSearchRadius = 90f;
    [Tooltip("Ground landings: individuals spread over this radius (m).")]
    public float groundSpread = 6f;
    [Tooltip("Approach speed near the perch (m/s).")]
    public float landingSpeed = 4f;

    // ------------------------------------------------------------------ fishing
    [Header("Fishing (skim the water surface)")]
    [Tooltip("Chance per check that one individual dives to skim the water (needs water ahead).")]
    [Range(0f, 1f)] public float fishingChance = 0f;
    public float fishingCheckInterval = 6f;
    public float skimDuration = 1.8f;
    [Tooltip("Height of the skim above the water (m).")]
    public float skimHeight = 0.5f;
    [Tooltip("Splash particles (URP particle material). Empty = default URP particle shader.")]
    public Material splashMaterial;

    // ------------------------------------------------------------------ reactions
    [Header("Reactions")]
    [Tooltip("A perched / grounded flock takes off when the player comes this close (m).")]
    public float playerScatterRadius = 18f;
    [Tooltip("Same for predators (raptors, T-rex, bear).")]
    public float predatorScatterRadius = 30f;
    [Tooltip("Multiplier of the FaunaAlarm radius for this species (more skittish > 1).")]
    public float alarmSensitivity = 1f;
    [Tooltip("Panic flight after a scare (s) and its speed multiplier.")]
    public float panicDuration = 6f;
    public float panicSpeedMultiplier = 1.4f;

    // ------------------------------------------------------------------ day / night
    [Header("Day / night")]
    [Tooltip("Roosts at night (perched, silent).")]
    public bool diurnal = true;
    [Tooltip("Daylight (0 night .. 1 day) under which the flocks go to roost.")]
    [Range(0f, 1f)] public float roostBelowDaylight = 0.25f;
    [Tooltip("Chance that a flock keeps flying a given night anyway.")]
    [Range(0f, 1f)] public float nightFlightChance = 0f;

    // ------------------------------------------------------------------ audio
    [Header("Audio (3D one-shots, empty = silent)")]
    public AudioClip[] callClips;
    [Tooltip("Ambient call interval per flock (s).")]
    public Vector2 callInterval = new Vector2(4f, 12f);
    [Range(0f, 1f)] public float callVolume = 0.7f;
    [Tooltip("Call rolloff (min, max distance, m).")]
    public Vector2 callDistance = new Vector2(8f, 140f);
    public AudioClip[] alarmClips;
    public AudioClip[] flapClips;
    [Range(0f, 1f)] public float flapVolume = 0.5f;
    [Tooltip("Chance that a wing beat near the listener makes a sound (avoid machine-gun flocks).")]
    [Range(0f, 1f)] public float flapSoundChance = 0.15f;
    public Vector2 flapDistance = new Vector2(3f, 35f);
    public AudioClip[] takeoffClips;
    [Range(0f, 1f)] public float takeoffVolume = 0.8f;
    public AudioClip[] splashClips;
    [Range(0f, 1f)] public float splashVolume = 0.7f;

    // ------------------------------------------------------------------ LOD
    [Header("Simulation LOD")]
    [Tooltip("Full boids within this distance (m) of the camera; beyond, cheap path following.")]
    public float simulationRadius = 600f;
    [Tooltip("Not drawn beyond this distance (m).")]
    public float renderDistance = 900f;

    /// <summary>All configs found in Resources/Flyers.</summary>
    public static FlyingCreatureConfig[] LoadAll() => Resources.LoadAll<FlyingCreatureConfig>(ResourceFolder);

    void OnValidate()
    {
        minSpeed = Mathf.Max(0.5f, minSpeed);
        maxSpeed = Mathf.Max(minSpeed, maxSpeed);
        cruiseSpeed = Mathf.Clamp(cruiseSpeed, minSpeed, maxSpeed);
        flockSize.x = Mathf.Max(1, flockSize.x);
        flockSize.y = Mathf.Max(flockSize.x, flockSize.y);
        maxIndividuals = Mathf.Clamp(maxIndividuals, 1, 1023);
        altitudeBand.y = Mathf.Max(altitudeBand.x, altitudeBand.y);
    }
}
