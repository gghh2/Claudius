using UnityEngine;

/// <summary>
/// Footsteps for non-player characters (NPCs, companion, creatures): a step
/// sound + a puff of dust every <see cref="strideLength"/> metres walked.
///
/// - Motion comes from an <see cref="IFootstepMotionSource"/> on the same
///   GameObject if there is one, otherwise it is inferred from the transform's
///   horizontal displacement (works for any way of moving the object).
/// - Step rate derives from speed and stride: a 3 m dinosaur with a 2 m
///   stride steps slower than a human at the same speed.
/// - Cheap for dozens of instances: per frame only a position delta; the
///   ground raycast / surface lookup happen on a step only, and steps farther
///   than <see cref="maxDistance"/> from the AudioListener are skipped.
/// - Plays through its own child AudioSource (3D, LINEAR rolloff: silent
///   beyond maxDistance, unlike Logarithmic which never reaches zero).
///
/// Deliberately NOT a FootstepSystem: several scripts look the player's
/// footsteps up with FindFirstObjectByType&lt;FootstepSystem&gt;().
/// </summary>
[DisallowMultipleComponent]
public class CharacterFootsteps : MonoBehaviour
{
    [Header("Sounds")]
    [Tooltip("Clips per surface. Empty = Resources/" + FootstepSoundBank.DefaultResourcePath + " (same clips as the player)")]
    public FootstepSoundBank soundBank;

    [Header("Gait")]
    [Tooltip("Metres walked between two footfalls. Human ~1.2, small animal ~0.3, big dinosaur ~2-3")]
    [Min(0.05f)] public float strideLength = 1.2f;
    [Tooltip("Never two steps closer than this (s), whatever the speed")]
    [Min(0f)] public float minStepInterval = 0.15f;
    [Tooltip("Horizontal speed (m/s) above which the character counts as walking")]
    [Min(0.01f)] public float movingThreshold = 0.3f;

    [Header("Foot Contact (sync with animation)")]
    [Tooltip("Animated foot bones. If set, a step plays when a foot touches down in the animation. " +
             "strideLength then only serves as a fallback (e.g. off-screen, when the Animator stops updating bones)")]
    public Transform[] feet;
    [Tooltip("A foot is planted when it is within this fraction of its travel above its lowest point")]
    [Range(0.05f, 0.45f)] public float footContactFraction = 0.2f;
    [Tooltip("Minimum foot lift (m) to count as a real step")]
    [Min(0.01f)] public float minFootLift = 0.1f;

    [Header("Volume / Pitch")]
    [Range(0f, 1f)] public float volume = 0.35f;
    [Range(0f, 0.3f)] public float volumeVariation = 0.08f;
    [Range(0.1f, 3f)] public float basePitch = 1f;
    [Range(0f, 0.5f)] public float pitchVariation = 0.15f;

    [Header("Size")]
    [Tooltip("Distances (stride, audio, probe, shake) are given at scale 1 and multiplied by the object's scale. " +
             "On for creatures: a dinosaur scaled x2 in the scene is heard twice as far")]
    public bool scaleWithSize = false;

    [Header("3D Audio")]
    [Tooltip("Full volume within this distance (m)")]
    [Min(0.1f)] public float minDistance = 1.5f;
    [Tooltip("Silent beyond this distance (m, linear rolloff). Steps are skipped entirely past it")]
    [Min(1f)] public float maxDistance = 18f;

    [Header("Ground Probe (on each step only)")]
    [Tooltip("Ray start above the pivot (m). Start inside the body: own colliders are ignored")]
    public float rayStartHeight = 0.5f;
    [Tooltip("Ray length (m). Must reach below the feet")]
    [Min(0.1f)] public float rayLength = 1.5f;
    public LayerMask groundLayers = -1;

    [Header("Dust")]
    public bool enableDust = true;
    [Range(0, 50)] public int particlesPerStep = 4;
    [Tooltip("Dust size / spread multiplier (big creature = 2-3)")]
    [Range(0.2f, 5f)] public float dustScale = 1f;

    [Header("Camera Shake (heavy creatures)")]
    [Tooltip("Shake intensity at point-blank range (0 = off). T-rex ~0.5")]
    [Range(0f, 1f)] public float cameraShakeStrength = 0f;
    [Tooltip("No shake beyond this distance from the player (m)")]
    [Min(1f)] public float cameraShakeRadius = 30f;

    const int RaycastBufferSize = 8;
    static readonly RaycastHit[] raycastBuffer = new RaycastHit[RaycastBufferSize];

    static AudioListener cachedListener;
    static float nextListenerSearchTime;
    static TerrainLayerDetector cachedTerrainDetector;
    static float nextTerrainSearchTime;
    const float SearchRetryDelay = 2f;

    IFootstepMotionSource externalMotion;
    TransformMotionSource inferredMotion;
    FootstepSurfaceResolver resolver;
    Transform emitter;
    AudioSource audioSource;
    ParticleSystem dust;

    /// <summary>
    /// Raised on every footfall, before any audio range check (listeners such
    /// as CreatureFootprints apply their own distance rules). Args: the foot
    /// bone that touched down (null for a stride-based fallback step) and the
    /// horizontal position of the step.
    /// </summary>
    public event System.Action<Transform, Vector3> Stepped;

    FootContactDetector footContacts;
    float distanceSinceStep;
    float timeSinceStep;

    // Start, not Awake: a script doing AddComponent<CharacterFootsteps>() can
    // set the public fields before the emitter is built with them.
    void Start()
    {
        if (soundBank == null)
            soundBank = FootstepSoundBank.LoadDefault();
        if (soundBank == null)
        {
            Debug.LogWarning($"[Footstep] {name}: no FootstepSoundBank (Resources/{FootstepSoundBank.DefaultResourcePath} missing) — footsteps disabled.");
            enabled = false;
            return;
        }

        BuildRuntimeState();
        CreateEmitter();
    }

    /// <summary>
    /// Plain C# helpers (motion source, surface resolver, foot detector). Also
    /// rebuilt from LateUpdate if lost: a script recompile during Play mode
    /// ("Recompile And Continue Playing") wipes them without calling Start again.
    /// </summary>
    void BuildRuntimeState()
    {
        externalMotion = GetComponent<IFootstepMotionSource>();
        inferredMotion = externalMotion == null ? new TransformMotionSource(transform, movingThreshold) : null;
        resolver = soundBank.Resolver;
        footContacts = feet != null && feet.Length > 0
            ? new FootContactDetector(transform, feet, footContactFraction, minFootLift)
            : null;
        ResetStepCycle();
    }

    /// <summary>Sets the animated foot bones at runtime (e.g. once a body model is built).</summary>
    public void SetFeet(Transform[] footBones)
    {
        feet = footBones;
        if (resolver != null) // already started: rebuild the foot detector now
            footContacts = feet != null && feet.Length > 0
                ? new FootContactDetector(transform, feet, footContactFraction, minFootLift)
                : null;
    }

    void OnEnable()
    {
        inferredMotion?.Reset();
        ResetStepCycle();
    }

    void CreateEmitter()
    {
        // Own child: other scripts on this object (e.g. CompanionController)
        // grab GetComponent<AudioSource>() and would reconfigure ours.
        var go = new GameObject("Footsteps");
        emitter = go.transform;
        emitter.SetParent(transform, false);

        audioSource = go.AddComponent<AudioSource>();
        audioSource.playOnAwake = false;
        audioSource.loop = false;
        audioSource.spatialBlend = 1f;
        audioSource.rolloffMode = AudioRolloffMode.Linear;
        audioSource.minDistance = minDistance * SizeScale;
        audioSource.maxDistance = maxDistance * SizeScale;
        audioSource.dopplerLevel = 0f;
        audioSource.priority = 200; // below dialogue / music / player SFX

        if (enableDust)
            dust = FootstepDust.Create(emitter, dustScale, looping: false);
    }

    // LateUpdate: foot bones must already be posed by this frame's Animator.
    void LateUpdate()
    {
        float deltaTime = Time.deltaTime;
        if (deltaTime <= 0f) return; // paused
        if (resolver == null) BuildRuntimeState(); // lost to a domain reload

        float travelled;
        IFootstepMotionSource motion;
        if (inferredMotion != null)
        {
            inferredMotion.Tick(deltaTime);
            travelled = inferredMotion.LastStepDistance;
            motion = inferredMotion;
        }
        else
        {
            motion = externalMotion;
            travelled = motion.GetHorizontalSpeed() * deltaTime;
        }

        if (!motion.IsMoving())
        {
            ResetStepCycle();
            footContacts?.Reset();
            return;
        }

        distanceSinceStep += travelled;
        timeSinceStep += deltaTime;

        if (footContacts != null)
        {
            // Pas cale sur l'animation ; la foulee ne sert que de filet de
            // securite (os figes hors champ : 1,5 foulee sans contact).
            Transform foot = footContacts.Tick(deltaTime);
            if (foot != null && timeSinceStep >= minStepInterval)
                TriggerStep(foot, foot.position);
            else if (distanceSinceStep >= strideLength * SizeScale * 1.5f)
                TriggerStep(null, transform.position);
            return;
        }

        if (distanceSinceStep >= strideLength * SizeScale && timeSinceStep >= minStepInterval)
            TriggerStep(null, transform.position);
    }

    void TriggerStep(Transform foot, Vector3 at)
    {
        distanceSinceStep = 0f;
        timeSinceStep = 0f;
        Stepped?.Invoke(foot, at);
        PlayStep(at);
    }

    /// <summary>First step comes after half a stride once the character starts moving.</summary>
    void ResetStepCycle()
    {
        distanceSinceStep = strideLength * 0.5f;
        timeSinceStep = minStepInterval;
    }

    void PlayStep(Vector3 at)
    {
        if (!IsWithinEarshot()) return;
        if (!FindGround(at, out RaycastHit ground)) return; // airborne / hopping

        string surface = resolver.Resolve(ground, GetTerrainDetector());
        emitter.position = ground.point;

        AudioClip clip = resolver.PickClip(surface);
        if (clip != null)
        {
            float finalVolume = Mathf.Clamp01(volume + Random.Range(-volumeVariation, volumeVariation));
            if (AudioDistanceManager.Instance != null)
                finalVolume *= AudioDistanceManager.Instance.GetCurrentMultiplier();

            audioSource.pitch = Mathf.Clamp(basePitch + Random.Range(-pitchVariation, pitchVariation), 0.1f, 3f);
            audioSource.PlayOneShot(clip, finalVolume);
        }

        if (enableDust && FootstepSurfaceResolver.RaisesDust(surface))
            FootstepDust.Emit(dust, particlesPerStep, resolver.GetColor(surface));

        if (cameraShakeStrength > 0f)
            CameraShake.GroundImpulse(ground.point, cameraShakeStrength, cameraShakeRadius * SizeScale);

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Footstep))
            Debug.Log($"[Footstep] {name}: step on '{surface}'");
    }

    bool IsWithinEarshot()
    {
        AudioListener listener = GetListener();
        if (listener == null) return false;
        float range = maxDistance * SizeScale;
        return (listener.transform.position - transform.position).sqrMagnitude <= range * range;
    }

    float SizeScale => scaleWithSize ? Mathf.Max(0.01f, transform.lossyScale.y) : 1f;

    /// <summary>Ground under <paramref name="at"/> (horizontal position), probed from the body's height.</summary>
    bool FindGround(Vector3 at, out RaycastHit ground)
    {
        Vector3 origin = new Vector3(at.x, transform.position.y + rayStartHeight * SizeScale, at.z);
        int count = Physics.RaycastNonAlloc(origin, Vector3.down, raycastBuffer, rayLength * SizeScale, groundLayers, QueryTriggerInteraction.Ignore);

        ground = default(RaycastHit);
        float closest = float.MaxValue;
        bool found = false;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = raycastBuffer[i];
            if (hit.collider.transform.IsChildOf(transform)) continue; // own body
            if (hit.distance < closest)
            {
                closest = hit.distance;
                ground = hit;
                found = true;
            }
        }
        return found;
    }

    static AudioListener GetListener()
    {
        if ((cachedListener == null || !cachedListener.isActiveAndEnabled) && Time.unscaledTime >= nextListenerSearchTime)
        {
            nextListenerSearchTime = Time.unscaledTime + SearchRetryDelay;
            cachedListener = null;
            var listeners = FindObjectsByType<AudioListener>(FindObjectsSortMode.None);
            foreach (var candidate in listeners)
            {
                if (candidate.isActiveAndEnabled) { cachedListener = candidate; break; }
            }
        }
        return cachedListener;
    }

    /// <summary>Terrain layer lookup is borrowed from the player's TerrainLayerDetector (world-space query).</summary>
    static TerrainLayerDetector GetTerrainDetector()
    {
        if (cachedTerrainDetector == null && Time.unscaledTime >= nextTerrainSearchTime)
        {
            nextTerrainSearchTime = Time.unscaledTime + SearchRetryDelay;
            cachedTerrainDetector = FindFirstObjectByType<TerrainLayerDetector>();
        }
        return cachedTerrainDetector;
    }

    void OnValidate()
    {
        if (audioSource != null)
        {
            audioSource.minDistance = minDistance * SizeScale;
            audioSource.maxDistance = maxDistance * SizeScale;
        }
    }

    void OnDrawGizmosSelected()
    {
        Vector3 origin = transform.position + Vector3.up * rayStartHeight;
        Gizmos.color = Color.cyan;
        Gizmos.DrawLine(origin, origin + Vector3.down * rayLength);
        Gizmos.color = new Color(0f, 1f, 1f, 0.15f);
        Gizmos.DrawWireSphere(transform.position, maxDistance);
    }
}
