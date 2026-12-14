using UnityEngine;

/// <summary>
/// Player footstep sound and particle system with surface detection.
/// Surface lookup lives in <see cref="FootstepSurfaceResolver"/> and dust in
/// <see cref="FootstepDust"/>, shared with <see cref="CharacterFootsteps"/>
/// (NPCs, companion, creatures). Keep this component on the player only:
/// other scripts find it with FindFirstObjectByType&lt;FootstepSystem&gt;().
/// </summary>
public class FootstepSystem : MonoBehaviour
{
    [Header("Audio Settings")]
    [Tooltip("Default footstep sounds when no surface-specific sound is configured")]
    public AudioClip[] defaultFootstepSounds;
    public AudioSource audioSource;

    [Header("Surface Audio")]
    [Tooltip("Surface-specific sounds with alternative keywords")]
    public SurfaceAudioMapping[] surfaceAudio = new SurfaceAudioMapping[]
    {
        new SurfaceAudioMapping("grass", null) { alternativeKeywords = new string[] { "weed", "herbe", "lawn", "field" } },
        new SurfaceAudioMapping("dirt", null) { alternativeKeywords = new string[] { "soil", "mud", "earth", "ground" } },
        new SurfaceAudioMapping("stone", null) { alternativeKeywords = new string[] { "rock", "pierre", "concrete", "cement", "pavement" } },
        new SurfaceAudioMapping("metal", null) { alternativeKeywords = new string[] { "steel", "iron", "aluminum", "metallic" } },
        new SurfaceAudioMapping("sand", null) { alternativeKeywords = new string[] { "beach", "desert", "dune", "gravel" } },
        new SurfaceAudioMapping("water", null) { alternativeKeywords = new string[] { "eau", "liquid", "pool", "river", "ocean" } },
        new SurfaceAudioMapping("wood", null) { alternativeKeywords = new string[] { "timber", "plank", "oak", "pine", "bois" } }
    };

    [Header("Movement Detection")]
    [Range(0.01f, 1f)]
    public float movementThreshold = 0.1f;

    [Header("Footstep Timing")]
    [Range(0.1f, 1f)]
    public float stepInterval = 0.5f;

    [Header("Volume Settings")]
    [Range(0f, 1f)]
    public float footstepVolume = 0.7f;
    [Range(0f, 0.3f)]
    public float volumeVariation = 0.1f;

    [Header("Pitch Settings")]
    [Range(0.5f, 2f)]
    public float basePitch = 1f;
    [Range(0f, 0.3f)]
    public float pitchVariation = 0.2f;

    [Header("Surface Detection")]
    public bool enableSurfaceDetection = true;
    public float groundCheckDistance = 0.3f;
    public LayerMask groundLayers = -1;

    [Header("Visual Effects")]
    public ParticleSystem footstepParticles;
    public bool autoCreateParticles = true;
    [Range(1, 50)]
    public int particlesPerStep = 10;
    public bool adaptParticleColor = true;

    [Header("Debug")]
    [Tooltip("Show detected surface in console")]
    public bool debugSurfaceDetection = false;

    [Space(5)]
    [Tooltip("Currently detected surface (Read-only)")]
    [SerializeField] private string _currentSurfaceDisplay = "default";

    [Header("Surface Colors")]
    public SurfaceColorMapping[] surfaceColors = new SurfaceColorMapping[]
    {
        new SurfaceColorMapping("grass", new Color(0.2f, 0.8f, 0.2f)),
        new SurfaceColorMapping("dirt", new Color(0.6f, 0.4f, 0.2f)),
        new SurfaceColorMapping("stone", new Color(0.7f, 0.7f, 0.7f)),
        new SurfaceColorMapping("metal", new Color(0.8f, 0.8f, 0.9f)),
        new SurfaceColorMapping("sand", new Color(0.9f, 0.8f, 0.6f)),
        new SurfaceColorMapping("water", new Color(0.3f, 0.6f, 1f)),
        new SurfaceColorMapping("wood", new Color(0.6f, 0.3f, 0.1f)),
        new SurfaceColorMapping("default", new Color(0.8f, 0.8f, 0.8f))
    };

    // Private variables
    private float stepTimer = 0f;
    private bool isMoving = false;
    private string currentSurface = FootstepSurfaceResolver.DefaultSurface;
    private Transform modelTransform;
    private TerrainLayerDetector terrainDetector;
    private IFootstepMotionSource motionSource;
    private Behaviour motionBehaviour;
    private FootstepSurfaceResolver surfaceResolver;

    /// <summary>No step at all while true (set by PlayerSwimEffects while swimming).</summary>
    public bool Muted { get; set; }
    /// <summary>Volume multiplier set by gameplay (e.g. 0.35 in stealth mode). 1 = normal.</summary>
    public float VolumeMultiplier { get; set; } = 1f;
    /// <summary>Surface forced on every step when set, e.g. "water" while wading (null = detected).</summary>
    public string SurfaceOverride { get; set; }
    /// <summary>True while the player walks (steps are being counted).</summary>
    public bool IsWalking => isMoving;
    /// <summary>Raised on every footstep played.</summary>
    public event System.Action Stepped;

    // Cache
    private RaycastHit groundHit;

    void Start()
    {
        SetupAudioSource();
        surfaceResolver = new FootstepSurfaceResolver(surfaceAudio, defaultFootstepSounds, surfaceColors);
        SetupParticleSystem();

        // Find model for foot position
        modelTransform = transform.Find("Model");
        if (modelTransform == null)
            modelTransform = transform.Find("space_man_model");
        if (modelTransform == null)
            modelTransform = transform;

        // Find terrain detector
        terrainDetector = GetComponent<TerrainLayerDetector>();

        // Movement source of truth (PlayerControllerCC on the player)
        motionSource = GetComponent<IFootstepMotionSource>();
        motionBehaviour = motionSource as Behaviour;
    }

    void Update()
    {
        CheckMovement();
        UpdateFootsteps();
    }

    void SetupAudioSource()
    {
        if (audioSource == null)
        {
            audioSource = GetComponent<AudioSource>();
            if (audioSource == null)
                audioSource = gameObject.AddComponent<AudioSource>();
        }

        audioSource.playOnAwake = false;
        audioSource.spatialBlend = 1f;
        audioSource.volume = footstepVolume;
    }

    void SetupParticleSystem()
    {
        if (footstepParticles == null && autoCreateParticles)
        {
            footstepParticles = FootstepDust.Create(transform, 1f, looping: true);
        }
        else if (footstepParticles != null)
        {
            FootstepDust.Configure(footstepParticles, 1f, looping: true);
        }
    }

    /// <summary>
    /// Émet un nombre fixe de particules au pied du joueur, à la couleur de
    /// la surface. Seul point d'émission du système.
    /// </summary>
    void EmitParticles(int count)
    {
        if (surfaceResolver == null) return;
        if (!FootstepSurfaceResolver.RaisesDust(currentSurface)) return;
        Color color = adaptParticleColor ? surfaceResolver.GetColor(currentSurface) : Color.white;
        FootstepDust.Emit(footstepParticles, count, color);
    }

    void CheckMovement()
    {
        bool currentlyMoving;

        if (Time.deltaTime <= 0f || (DevConsole.Instance != null && DevConsole.Instance.IsOpen))
        {
            // Jeu en pause (timeScale 0) ou console dev ouverte : aucun pas.
            currentlyMoving = false;
        }
        else if (motionSource != null)
        {
            // Source de vérité = le contrôleur : il ignore l'input quand les
            // contrôles sont coupés (dialogue, boutique, navette…). Lire les
            // axes ici faisait « marcher » le joueur quand il tapait z/q/s/d
            // dans le champ de saisie du dialogue.
            bool sourceEnabled = motionBehaviour == null || motionBehaviour.enabled;
            currentlyMoving = sourceEnabled && motionSource.IsMoving();
        }
        else
        {
            float horizontal = Input.GetAxis("Horizontal");
            float vertical = Input.GetAxis("Vertical");
            currentlyMoving = Mathf.Abs(horizontal) > movementThreshold || Mathf.Abs(vertical) > movementThreshold;
        }

        // First step immediately when starting to move
        if (!isMoving && currentlyMoving)
        {
            stepTimer = stepInterval;
        }

        isMoving = currentlyMoving;
    }

    void UpdateFootsteps()
    {
        if (!isMoving || Muted)
        {
            stepTimer = 0f;
            return;
        }

        if (enableSurfaceDetection && !IsGrounded())
        {
            stepTimer = 0f;
            return;
        }

        stepTimer += Time.deltaTime;

        if (stepTimer >= stepInterval)
        {
            PlayFootstep();
            stepTimer = 0f;
        }
    }

    void PlayFootstep()
    {
        if (Muted) return;
        Stepped?.Invoke();

        // Get sound
        AudioClip stepSound = GetSurfaceAudioClip(currentSurface);
        if (stepSound == null) return;

        // Calculate volume
        float finalVolume = footstepVolume + Random.Range(-volumeVariation, volumeVariation);
        finalVolume = Mathf.Clamp01(finalVolume) * VolumeMultiplier;

        // Apply camera distance multiplier
        if (AudioDistanceManager.Instance != null)
        {
            finalVolume *= AudioDistanceManager.Instance.GetCurrentMultiplier();
        }

        // Calculate pitch
        float finalPitch = basePitch + Random.Range(-pitchVariation, pitchVariation);
        finalPitch = Mathf.Clamp(finalPitch, 0.1f, 3f);

        // Play sound
        audioSource.volume = finalVolume;
        audioSource.pitch = finalPitch;
        audioSource.PlayOneShot(stepSound);

        // Play particles
        EmitParticles(particlesPerStep);
    }

    bool IsGrounded()
    {
        Vector3 rayStart = modelTransform.position + Vector3.up * 0.1f;

        if (Physics.Raycast(rayStart, Vector3.down, out groundHit, groundCheckDistance + 0.1f, groundLayers))
        {
            DetectSurface(groundHit);
            return true;
        }

        return false;
    }

    void DetectSurface(RaycastHit hit)
    {
        string detectedSurface = string.IsNullOrEmpty(SurfaceOverride)
            ? surfaceResolver.Resolve(hit, terrainDetector)
            : SurfaceOverride;

        // Only update if surface changed
        if (currentSurface != detectedSurface)
        {
            currentSurface = detectedSurface;
            _currentSurfaceDisplay = currentSurface; // Update display in Inspector

            if (debugSurfaceDetection)
            {
                Debug.Log($"[Footstep] Surface changed to: {currentSurface}");
            }
        }
    }

    AudioClip GetSurfaceAudioClip(string surface)
    {
        if (audioSource == null || surfaceResolver == null) return null;
        return surfaceResolver.PickClip(surface);
    }

    // Public methods
    public void SetFootstepsEnabled(bool enabled)
    {
        this.enabled = enabled;
        if (!enabled)
        {
            stepTimer = 0f;
            isMoving = false;
        }
    }

    public void SetFootstepVolume(float volume)
    {
        footstepVolume = Mathf.Clamp01(volume);
        if (audioSource != null)
        {
            float finalVolume = footstepVolume;
            if (AudioDistanceManager.Instance != null)
            {
                finalVolume *= AudioDistanceManager.Instance.GetCurrentMultiplier();
            }
            audioSource.volume = finalVolume;
        }
    }

    public void ForceFootstep()
    {
        PlayFootstep();
    }

    public void PlayJumpParticles()
    {
        EmitParticles(particlesPerStep * 2);
    }

    public void PlayLandingParticles()
    {
        EmitParticles(particlesPerStep * 3);
    }

    // Context menu methods for easier setup
    [ContextMenu("Add Common Keywords to All Surfaces")]
    void AddCommonKeywords()
    {
        foreach (var mapping in surfaceAudio)
        {
            switch (mapping.surfaceName.ToLower())
            {
                case "grass":
                    AddKeywordsIfMissing(mapping, "weed", "herbe", "lawn", "field", "meadow", "turf");
                    break;
                case "dirt":
                    AddKeywordsIfMissing(mapping, "soil", "mud", "earth", "ground", "clay", "dust");
                    break;
                case "stone":
                    AddKeywordsIfMissing(mapping, "rock", "pierre", "concrete", "cement", "pavement", "brick", "cobble");
                    break;
                case "metal":
                    AddKeywordsIfMissing(mapping, "steel", "iron", "aluminum", "metallic", "copper", "tin");
                    break;
                case "sand":
                    AddKeywordsIfMissing(mapping, "beach", "desert", "dune", "gravel", "pebble");
                    break;
                case "water":
                    AddKeywordsIfMissing(mapping, "eau", "liquid", "pool", "river", "ocean", "lake", "puddle");
                    break;
                case "wood":
                    AddKeywordsIfMissing(mapping, "timber", "plank", "oak", "pine", "bois", "log", "bark");
                    break;
            }
        }

        Debug.Log("[Footstep] Common keywords added to all surfaces");
    }

    void AddKeywordsIfMissing(SurfaceAudioMapping mapping, params string[] keywords)
    {
        var keywordsList = new System.Collections.Generic.List<string>(mapping.alternativeKeywords ?? new string[0]);

        foreach (string keyword in keywords)
        {
            if (!keywordsList.Contains(keyword))
            {
                keywordsList.Add(keyword);
            }
        }

        mapping.alternativeKeywords = keywordsList.ToArray();
    }

    // Serializable classes (also used by FootstepSoundBank)
    [System.Serializable]
    public class SurfaceColorMapping
    {
        public string surfaceName;
        public Color color;

        public SurfaceColorMapping(string name, Color col)
        {
            surfaceName = name;
            color = col;
        }
    }

    [System.Serializable]
    public class SurfaceAudioMapping
    {
        [Tooltip("Main surface name")]
        public string surfaceName;

        [Tooltip("Alternative keywords that also match this surface")]
        public string[] alternativeKeywords;

        [Tooltip("Audio clips for this surface")]
        public AudioClip[] audioClips;

        public SurfaceAudioMapping(string name, AudioClip[] clips)
        {
            surfaceName = name;
            audioClips = clips;
            alternativeKeywords = new string[0];
        }
    }
}
