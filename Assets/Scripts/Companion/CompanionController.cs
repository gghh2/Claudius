using UnityEngine;
using System.Collections;

[System.Serializable]
public class CompanionSounds
{
    [Header("Sound Settings")]
    public AudioClip[] idleSounds;
    public AudioClip[] moveSounds;
    public AudioClip[] happySounds;
    
    [Range(0f, 1f)]
    public float soundVolume = 0.3f;
    
    [Header("Sound Intervals")]
    public float minSoundInterval = 4f;
    public float maxSoundInterval = 8f;
}

[System.Serializable]
public class CompanionAnimations
{
    [Header("Animation Names")]
    public string idleAnimation = "Idle";
    public string moveAnimation = "Jump";
    public string happyAnimation = "Jump"; // Peut être le même que move
    
    [Header("Animation Parameters (if using Animator)")]
    public string isMovingParam = "IsMoving";
    public string speedParam = "Speed";
    public string jumpTrigger = "Jump";
}

public class CompanionController : MonoBehaviour
{
    [Header("== Companion Settings ==")]
    [Tooltip("Le prefab du compagnon à utiliser")]
    public GameObject companionPrefab;
    
    [Tooltip("Offset par rapport au sol")]
    public float groundOffset = 0f;

    [Tooltip("Uniform scale of the spawned model (the chicken prefab is 0.81 m tall; 0.62 puts it about knee high)")]
    [Min(0.05f)] public float modelScale = 0.62f;
    
    [Header("== Following Behavior ==")]
    [Tooltip("Distance minimale avant de commencer à suivre")]
    public float followDistance = 3f;
    
    [Tooltip("Distance à maintenir du joueur")]
    public float stoppingDistance = 1.5f;
    
    [Tooltip("Vitesse de déplacement (même échelle que PlayerController)")]
    public float moveSpeed = 5f; // Même valeur par défaut que le joueur
    
    [Tooltip("Multiplicateur de vitesse par rapport au joueur (1 = même vitesse)")]
    [Range(0.5f, 2f)]
    public float speedMultiplier = 0.9f; // Légèrement plus lent pour rester derrière
    
    [Tooltip("Vitesse de rotation")]
    public float rotationSpeed = 10f;
    
    [Header("== Movement Style ==")]
    [Tooltip("Type de mouvement du compagnon")]
    public MovementType movementType = MovementType.Hopping;
    
    public enum MovementType
    {
        Continuous,      // Marche normale
        Hopping,         // Sautille (par code)
        AnimationDriven  // Mouvement basé sur l'animation
    }
    
    [Header("Hopping Settings (if Hopping)")]
    [Tooltip("Hauteur du saut")]
    public float hopHeight = 0.5f;
    
    [Tooltip("Durée d'un saut")]
    public float hopDuration = 0.5f;
    
    [Tooltip("Temps entre les sauts")]
    public float hopInterval = 0.2f;
    
    [Header("== Idle Behavior ==")]
    [Tooltip("Temps avant de commencer à se promener")]
    public float idleTimeBeforeWander = 3f;
    
    [Tooltip("Rayon de déplacement aléatoire")]
    public float wanderRadius = 2f;
    
    [Tooltip("Comportements idle personnalisés")]
    public bool enableIdleAnimations = true;
    
    [Header("== Sounds ==")]
    public CompanionSounds sounds;
    
    [Header("== Animations ==")]
    public CompanionAnimations animations;

    [Header("== Footsteps ==")]
    [Tooltip("Ajoute un CharacterFootsteps au démarrage (s'il n'y en a pas déjà un)")]
    public bool enableFootsteps = true;
    [Tooltip("Mètres parcourus entre deux pas (petit animal = petits pas)")]
    public float footstepStride = 0.35f;
    [Range(0f, 1f)] public float footstepVolume = 0.15f;
    [Range(0.1f, 3f)] public float footstepPitch = 1.6f;
    
    [Header("== Water ==")]
    [Tooltip("Le compagnon ne s'avance pas dans une eau plus profonde (m) : il attend sur la rive.")]
    public float maxWaterDepth = 0.35f;

    [Header("== References ==")]
    [Tooltip("Référence au joueur (auto-détecté si vide)")]
    public Transform player;
    
    // Debug est maintenant géré par GlobalDebugManager
    
    // Ground following (kinematic body: no physics impulses, see InitializeCompanion)
    const float MaxStepUp = 0.6f;          // higher ground ahead = a wall, the step is refused
    const float FallSpeed = 6f;            // m/s down to lower ground
    const float BodyRadius = 0.2f;         // obstacle probe
    const float BodyProbeHeight = 0.35f;
    const float CatchUpDistance = 8f;      // farther than this: full catch-up speed
    const float MinFollowSpeed = 2.5f;     // m/s, when the player walks slowly
    const float FollowSpeedMargin = 1.15f; // follows at the player's pace + 15 %
    const int GroundMask = (1 << 0) | (1 << 6); // Default (terrain, floors) + Obstacles
    static readonly RaycastHit[] hitBuffer = new RaycastHit[16];

    // Components
    private Rigidbody rb;
    private CompanionSpeedSync speedSync;
    private Collider[] playerColliders = new Collider[0];
    private bool happyRunning;
    private float currentHop; // height of the hop arc above the ground
    private Animator animator;
    private Animation legacyAnimation;
    private AudioSource audioSource;
    private PlayerControllerCC playerController; // Référence au joueur
    
    // State
    private bool isMoving = false;
    private float lastSoundTime;
    private float nextSoundInterval;
    private float idleTimer = 0f;
    private Vector3 wanderTarget;
    private GameObject spawnedCompanion;
    
    // États
    private enum CompanionState
    {
        Following,
        Idle,
        Wandering,
        Happy
    }
    private CompanionState currentState = CompanionState.Idle;
    
    void Start()
    {
        InitializeCompanion();
    }
    
    void InitializeCompanion()
    {
        // Spawn le compagnon si un prefab est assigné
        if (companionPrefab != null && spawnedCompanion == null)
        {
            // Scaled pivot: the model's own clips animate its root scale, so the
            // size is applied one level up.
            var pivot = new GameObject("ModelScale").transform;
            pivot.SetParent(transform, false);
            pivot.localPosition = Vector3.up * groundOffset;
            pivot.localScale = Vector3.one * modelScale;
            spawnedCompanion = Instantiate(companionPrefab, pivot);
            spawnedCompanion.transform.localPosition = Vector3.zero;
            // The model's clips carry root position curves: with root motion the
            // clone (and its collider) drifts away from the body and sinks into the ground.
            Animator modelAnimator = spawnedCompanion.GetComponentInChildren<Animator>();
            if (modelAnimator != null) modelAnimator.applyRootMotion = false;
            
            // Propage le tag du parent au clone spawné
            string parentTag = gameObject.tag;
            
            if (!string.IsNullOrEmpty(parentTag) && parentTag != "Untagged")
            {
                // Applique le tag au clone principal
                spawnedCompanion.tag = parentTag;
                
                // Applique aussi le tag à tous les enfants qui ont un Renderer
                Renderer[] renderers = spawnedCompanion.GetComponentsInChildren<Renderer>();
                foreach (Renderer renderer in renderers)
                {
                    renderer.gameObject.tag = parentTag;
                }
            }
            
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Companion))
                Debug.Log($"✅ Compagnon spawné: {companionPrefab.name}");
        }
        
        // Configure Rigidbody
        rb = GetComponent<Rigidbody>();
        if (rb == null)
        {
            rb = gameObject.AddComponent<Rigidbody>();
        }
        rb.mass = 1f;
        rb.linearDamping = 5f;
        rb.angularDamping = 10f;
        rb.freezeRotation = true;
        // Kinematic: the body is moved and grounded by code (TryStep / SnapToGround). A dynamic
        // body moved with MovePosition into a slope or into the player's CharacterController was
        // depenetrated by the physics: giant bounces, pushes, slipping under the player.
        rb.isKinematic = true;
        rb.useGravity = false;
        rb.interpolation = RigidbodyInterpolation.None;
        speedSync = GetComponent<CompanionSpeedSync>();
        
        // Configure Audio
        audioSource = GetComponent<AudioSource>();
        if (audioSource == null)
        {
            audioSource = gameObject.AddComponent<AudioSource>();
        }
        audioSource.spatialBlend = 1f; // 3D sound
        audioSource.volume = sounds.soundVolume;

        SetupFootsteps();

        // Trouve les composants d'animation
        animator = GetComponentInChildren<Animator>();
        legacyAnimation = GetComponentInChildren<Animation>();
        
        // Trouve le joueur
        if (player == null)
        {
            playerController = FindFirstObjectByType<PlayerControllerCC>();
            if (playerController != null)
            {
                player = playerController.transform;
                if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Companion))
                    Debug.Log("✅ Joueur trouvé automatiquement");
                
                // Synchronise la vitesse avec le joueur
                SyncSpeedWithPlayer();
            }
            else
            {
                Debug.LogError("❌ Aucun joueur trouvé!");
            }
        }
        else
        {
            // Si le joueur est assigné manuellement, trouve quand même le PlayerController
            playerController = player.GetComponent<PlayerControllerCC>();
            if (playerController != null)
            {
                SyncSpeedWithPlayer();
            }
        }
        
        IgnorePlayerCollisions();

        // Initialise les sons
        nextSoundInterval = Random.Range(sounds.minSoundInterval, sounds.maxSoundInterval);
        lastSoundTime = Time.time;
    }
    
    void Update()
    {
        if (player == null) return;
        
        float distanceToPlayer = FlatDistance(transform.position, player.position);
        if (!isMoving && !happyRunning) SnapToGround();
        
        // Détermine l'état
        UpdateState(distanceToPlayer);
        
        // Comportement selon l'état
        switch (currentState)
        {
            case CompanionState.Following:
                HandleFollowing(distanceToPlayer);
                break;
                
            case CompanionState.Idle:
                HandleIdle();
                break;
                
            case CompanionState.Wandering:
                HandleWandering();
                break;
                
            case CompanionState.Happy:
                HandleHappy();
                break;
        }
        
        // Gestion des sons
        HandleSounds();
        
        // Mise à jour des animations
        UpdateAnimations();
        
        // Debug de l'animator
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Companion) && Input.GetKeyDown(KeyCode.F8))
        {
            DebugAnimatorInfo();
        }
    }
    
    void UpdateState(float distanceToPlayer)
    {
        if (distanceToPlayer > followDistance)
        {
            if (currentState != CompanionState.Following)
            {
                currentState = CompanionState.Following;
                idleTimer = 0f;
            }
        }
        else if (distanceToPlayer <= stoppingDistance)
        {
            if (currentState == CompanionState.Following)
            {
                currentState = CompanionState.Idle;
                idleTimer = 0f;
            }
        }
    }
    
    void HandleFollowing(float distanceToPlayer)
    {
        if (distanceToPlayer > stoppingDistance)
        {
            if (WaterBlocksPath(player.position))
            {
                // Le joueur nage : on l'attend sur la rive.
                if (movementType == MovementType.Continuous) isMoving = false;
                return;
            }

            Vector3 goal = FollowPoint();
            if ((movementType == MovementType.Hopping || movementType == MovementType.AnimationDriven) && !isMoving)
            {
                StartCoroutine(HopTowards(goal));
            }
            else if (movementType == MovementType.Continuous)
            {
                MoveTowards(goal);
            }
        }
    }

    /// <summary>Point at stoppingDistance from the player on the companion's side: it never aims at the player's feet.</summary>
    Vector3 FollowPoint()
    {
        Vector3 away = transform.position - player.position;
        away.y = 0f;
        if (away.sqrMagnitude < 0.0001f) away = -player.forward;
        return player.position + away.normalized * stoppingDistance;
    }
    
    void HandleIdle()
    {
        idleTimer += Time.deltaTime;
        
        if (idleTimer > idleTimeBeforeWander)
        {
            currentState = CompanionState.Wandering;
            SetNewWanderTarget();
            idleTimer = 0f;
        }
        
        // Animations idle aléatoires
        if (enableIdleAnimations && Random.Range(0f, 1f) < 0.005f)
        {
            PlayIdleAnimation();
        }
    }
    
    void HandleWandering()
    {
        float distanceToTarget = Vector3.Distance(transform.position, wanderTarget);
        
        if (distanceToTarget > 0.5f && WaterBlocksPath(wanderTarget))
        {
            currentState = CompanionState.Idle;
            idleTimer = 0f;
        }
        else if (distanceToTarget > 0.5f)
        {
            if ((movementType == MovementType.Hopping || movementType == MovementType.AnimationDriven) && !isMoving)
            {
                StartCoroutine(HopTowards(wanderTarget));
            }
            else if (movementType == MovementType.Continuous)
            {
                MoveTowards(wanderTarget);
            }
        }
        else
        {
            currentState = CompanionState.Idle;
            idleTimer = 0f;
        }
    }
    
    void HandleHappy()
    {
        // État temporaire pour les animations de joie. Once: started every frame, dozens
        // of stacked jump coroutines lifted the companion into giant bounces.
        if (!happyRunning) StartCoroutine(HappyAnimation());
    }
    
    /// <summary>
    /// Vrai si avancer vers la cible ferait entrer le compagnon dans une eau trop
    /// profonde. Deja en eau profonde (pousse, sauvegarde...) : jamais bloque,
    /// il marche au fond comme avant pour ressortir.
    /// </summary>
    bool WaterBlocksPath(Vector3 target)
    {
        if (!WaterLevel.IsAvailable) return false;
        Vector3 direction = target - transform.position;
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.0001f) return false;
        direction.Normalize();

        // Deja en eau profonde (place la, pousse...) : jamais bloque, sinon il
        // resterait coince sur un fond plat ; il ressort en suivant le joueur.
        float depthHere = WaterLevel.DepthAt(transform.position, Physics.DefaultRaycastLayers, transform);
        if (depthHere > maxWaterDepth) return false;

        foreach (float probe in WaterProbeDistances)
        {
            float depthAhead = WaterLevel.DepthAt(transform.position + direction * probe, Physics.DefaultRaycastLayers, transform);
            if (depthAhead > maxWaterDepth) return true;
        }
        return false;
    }

    static readonly float[] WaterProbeDistances = { 0.5f, 1.2f };

    void SetNewWanderTarget()
    {
        Vector2 randomDirection = Random.insideUnitCircle * wanderRadius;
        wanderTarget = transform.position + new Vector3(randomDirection.x, 0, randomDirection.y);
        
        // S'assure de ne pas trop s'éloigner du joueur
        if (Vector3.Distance(wanderTarget, player.position) > followDistance * 1.5f)
        {
            wanderTarget = transform.position;
        }
    }
    
    void MoveTowards(Vector3 targetPosition)
    {
        Vector3 direction = targetPosition - transform.position;
        direction.y = 0; // Reste sur le plan horizontal
        float remaining = direction.magnitude;
        direction = remaining > 0.0001f ? direction / remaining : Vector3.zero;
        
        // Déplacement avec vitesse effective, sans dépasser la cible
        float step = Mathf.Min(FollowSpeed(remaining) * Time.deltaTime, remaining);
        TryStep(direction * step, 0f);
        
        // Rotation
        if (direction != Vector3.zero)
        {
            Quaternion targetRotation = Quaternion.LookRotation(direction);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, rotationSpeed * Time.deltaTime);
        }
        
        isMoving = true;
    }
    
    /// <summary>
    /// Pas du compagnon : même système que les PNJ (mouvement déduit du
    /// déplacement), réglé pour un petit animal léger.
    /// </summary>
    void SetupFootsteps()
    {
        if (!enableFootsteps || GetComponent<CharacterFootsteps>() != null) return;

        var footsteps = gameObject.AddComponent<CharacterFootsteps>();
        footsteps.strideLength = footstepStride;
        footsteps.minStepInterval = 0.1f;
        footsteps.volume = footstepVolume;
        footsteps.volumeVariation = 0.05f;
        footsteps.basePitch = footstepPitch;
        footsteps.pitchVariation = 0.2f;
        footsteps.maxDistance = 12f;
        footsteps.rayStartHeight = 0.3f;
        footsteps.rayLength = 1f;
        footsteps.particlesPerStep = 2;
        footsteps.dustScale = 0.5f;
    }

    IEnumerator HopTowards(Vector3 targetPosition)
    {
        isMoving = true;
        
        Vector3 startPos = transform.position;
        Vector3 direction = targetPosition - startPos;
        direction.y = 0;
        float remaining = direction.magnitude;
        direction = remaining > 0.0001f ? direction / remaining : Vector3.zero;
        
        // Rotation vers la cible
        if (direction != Vector3.zero)
        {
            Quaternion targetRotation = Quaternion.LookRotation(direction);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, rotationSpeed * Time.deltaTime);
        }
        
        // Play jump animation
        PlayAnimation(animations.moveAnimation);
        if (animator != null && !string.IsNullOrEmpty(animations.jumpTrigger))
        {
            animator.SetTrigger(animations.jumpTrigger);
        }
        
        if (movementType == MovementType.AnimationDriven)
        {
            // Laisse l'animation gérer le mouvement
            // Déplace juste horizontalement
            float moveDuration = hopDuration;
            float elapsed = 0f;
            
            while (elapsed < moveDuration && remaining > 0.01f)
            {
                elapsed += Time.deltaTime;
                
                // Horizontal move at the follow pace, never past the target (no overshoot
                // through the player), on the ground (slopes followed, walls refused).
                float step = Mathf.Min(FollowSpeed(remaining) * Time.deltaTime, remaining);
                if (!TryStep(direction * step, 0f)) break;
                remaining -= step;
                
                // Continue la rotation
                if (direction != Vector3.zero)
                {
                    Quaternion targetRotation = Quaternion.LookRotation(direction);
                    transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, rotationSpeed * Time.deltaTime);
                }
                
                yield return null;
            }
        }
        else
        {
            // Ancien système de saut par code (arc au-dessus du sol, pas de la hauteur de départ)
            float hopDistance = Mathf.Min(FollowSpeed(remaining) * hopDuration, remaining);
            float travelled = 0f;
            
            float elapsed = 0f;
            while (elapsed < hopDuration)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / hopDuration);
                
                float wanted = hopDistance * t;
                if (!TryStep(direction * (wanted - travelled), Mathf.Sin(t * Mathf.PI) * hopHeight)) break;
                travelled = wanted;
                
                yield return null;
            }
            SnapToGround();
        }
        
        // Son d'atterrissage
        PlayMoveSound();
        
        // Pause entre les sauts
        yield return new WaitForSeconds(hopInterval);
        
        isMoving = false;
    }
    
    void HandleSounds()
    {
        if (Time.time - lastSoundTime > nextSoundInterval)
        {
            PlayRandomIdleSound();
            lastSoundTime = Time.time;
            nextSoundInterval = Random.Range(sounds.minSoundInterval, sounds.maxSoundInterval);
        }
    }
    
    void PlayRandomIdleSound()
    {
        if (sounds.idleSounds != null && sounds.idleSounds.Length > 0 && Random.Range(0f, 1f) < 0.5f)
        {
            AudioClip randomSound = sounds.idleSounds[Random.Range(0, sounds.idleSounds.Length)];
            if (randomSound != null)
            {
                audioSource.PlayOneShot(randomSound, sounds.soundVolume);
            }
        }
    }
    
    void PlayMoveSound()
    {
        if (sounds.moveSounds != null && sounds.moveSounds.Length > 0)
        {
            AudioClip randomSound = sounds.moveSounds[Random.Range(0, sounds.moveSounds.Length)];
            if (randomSound != null)
            {
                audioSource.PlayOneShot(randomSound, sounds.soundVolume * 0.7f);
            }
        }
    }
    
    void PlayHappySound()
    {
        if (sounds.happySounds != null && sounds.happySounds.Length > 0)
        {
            AudioClip randomSound = sounds.happySounds[Random.Range(0, sounds.happySounds.Length)];
            if (randomSound != null)
            {
                audioSource.PlayOneShot(randomSound, sounds.soundVolume);
            }
        }
    }
    
    void UpdateAnimations()
    {
        // Pour Animator (Mecanim)
        if (animator != null)
        {
            if (!string.IsNullOrEmpty(animations.isMovingParam))
            {
                animator.SetBool(animations.isMovingParam, isMoving);
            }
            
            if (!string.IsNullOrEmpty(animations.speedParam))
            {
                float currentSpeed = GetEffectiveSpeed();
                animator.SetFloat(animations.speedParam, isMoving ? currentSpeed : 0f);
            }
        }
        
        // Pour Legacy Animation
        if (legacyAnimation != null && !isMoving)
        {
            if (!legacyAnimation.isPlaying)
            {
                PlayAnimation(animations.idleAnimation);
            }
        }
    }
    
    void PlayAnimation(string animationName)
    {
        if (string.IsNullOrEmpty(animationName)) return;
        
        if (legacyAnimation != null && legacyAnimation[animationName] != null)
        {
            legacyAnimation.Play(animationName);
        }
    }
    
    void PlayIdleAnimation()
    {
        PlayAnimation(animations.idleAnimation);
    }
    
    IEnumerator HappyAnimation()
    {
        happyRunning = true;
        currentState = CompanionState.Happy;
        
        PlayAnimation(animations.happyAnimation);
        PlayHappySound();
        
        // Petit saut de joie
        if (movementType == MovementType.Hopping)
        {
            Vector3 startPos = transform.position;
            float jumpHeight = hopHeight * 1.5f;
            float jumpDuration = 0.4f;
            
            float elapsed = 0f;
            while (elapsed < jumpDuration)
            {
                elapsed += Time.deltaTime;
                float t = elapsed / jumpDuration;
                
                float height = Mathf.Sin(t * Mathf.PI) * jumpHeight;
                transform.position = new Vector3(startPos.x, startPos.y + height, startPos.z);
                
                // Rotation
                transform.Rotate(Vector3.up, 360f * Time.deltaTime);
                
                yield return null;
            }
            
            transform.position = startPos;
        }
        
        yield return new WaitForSeconds(1f);
        
        currentState = CompanionState.Idle;
        happyRunning = false;
    }
    
    // Méthodes de synchronisation de vitesse
    void SyncSpeedWithPlayer()
    {
        if (playerController != null)
        {
            // Synchronise la vitesse de base avec celle du joueur
            float playerBaseSpeed = playerController.runSpeed; // the player's default pace
            moveSpeed = playerBaseSpeed * speedMultiplier;
            
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Companion))
            {
                Debug.Log($"🏃 Vitesse synchronisée avec le joueur:");
                Debug.Log($"  - Vitesse du joueur: {playerBaseSpeed} m/s");
                Debug.Log($"  - Multiplicateur: {speedMultiplier}x");
                Debug.Log($"  - Vitesse du compagnon: {moveSpeed} m/s");
            }
        }
    }
    
    // Obtient la vitesse effective (utile pour le sprint)
    float GetEffectiveSpeed()
    {
        // CompanionSpeedSync already puts the sprint ratio into moveSpeed: applying it
        // again here doubled it (x2.56 at a sprint: ~25 m/s dashes through the player).
        if (speedSync != null && speedSync.isActiveAndEnabled) return moveSpeed;
        if (playerController != null && playerController.IsSprinting())
        {
            // Si le joueur sprinte, le compagnon accélère aussi
            return moveSpeed * (playerController.sprintSpeed / playerController.runSpeed);
        }
        return moveSpeed;
    }
    
    /// <summary>
    /// Pace toward a target <paramref name="remaining"/> m away: the player's own pace (+15 %)
    /// near it, the full effective speed only to catch up from afar.
    /// </summary>
    float FollowSpeed(float remaining)
    {
        float full = GetEffectiveSpeed();
        if (playerController == null || remaining > CatchUpDistance) return full;
        float pace = Mathf.Max(MinFollowSpeed, playerController.GetHorizontalSpeed() * FollowSpeedMargin);
        return Mathf.Min(full, pace);
    }

    /// <summary>
    /// Moves by <paramref name="horizontal"/> on the ground, <paramref name="hopAbove"/> m above it
    /// (hop arc, 0 = walking). False when blocked: an obstacle ahead, or ground higher than a step.
    /// </summary>
    bool TryStep(Vector3 horizontal, float hopAbove)
    {
        Vector3 pos = transform.position;
        float baseY = pos.y - currentHop; // feet level, without the current hop arc
        Vector3 next = pos + horizontal;
        float dist = horizontal.magnitude;
        if (dist > 0.0001f && BlockedAhead(pos, horizontal / dist, dist)) return false;
        float ground = GroundY(next, baseY);
        if (dist > 0.0001f && ground - baseY > MaxStepUp) return false;

        next.y = hopAbove > 0f ? ground + hopAbove
               : ground >= baseY ? ground : Mathf.Max(ground, baseY - FallSpeed * Time.deltaTime);
        currentHop = Mathf.Max(0f, hopAbove);
        transform.position = next;
        return true;
    }

    /// <summary>Settles on the ground (falls at FallSpeed, climbs small steps at once).</summary>
    void SnapToGround()
    {
        currentHop = 0f;
        Vector3 pos = transform.position;
        float ground = GroundY(pos, pos.y);
        if (Mathf.Abs(ground - pos.y) < 0.001f) return;
        pos.y = ground > pos.y ? ground : Mathf.Max(ground, pos.y - FallSpeed * Time.deltaTime);
        transform.position = pos;
    }

    /// <summary>Walkable surface under (x, z) near <paramref name="aroundY"/>, ignoring the companion and the player.</summary>
    float GroundY(Vector3 at, float aroundY)
    {
        Vector3 origin = new Vector3(at.x, aroundY + MaxStepUp + 0.5f, at.z);
        int n = Physics.RaycastNonAlloc(origin, Vector3.down, hitBuffer, 30f, GroundMask, QueryTriggerInteraction.Ignore);
        float best = float.NegativeInfinity;
        float bestDistance = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            if (IsSelfOrPlayer(hitBuffer[i].collider)) continue;
            if (hitBuffer[i].distance < bestDistance) { bestDistance = hitBuffer[i].distance; best = hitBuffer[i].point.y; }
        }
        return bestDistance < float.MaxValue ? best : WorldRouteGraph.GroundHeight(at, aroundY);
    }

    bool BlockedAhead(Vector3 pos, Vector3 direction, float distance)
    {
        Vector3 origin = pos + Vector3.up * BodyProbeHeight;
        int n = Physics.SphereCastNonAlloc(origin, BodyRadius, direction, hitBuffer, distance + 0.05f, GroundMask,
                                           QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            RaycastHit h = hitBuffer[i];
            if (IsSelfOrPlayer(h.collider) || h.collider is TerrainCollider) continue;
            if (h.normal.y > 0.6f) continue; // walkable slope or floor edge
            return true;
        }
        return false;
    }

    bool IsSelfOrPlayer(Collider c)
    {
        Transform t = c.transform;
        return t.IsChildOf(transform) || (player != null && t.IsChildOf(player));
    }

    /// <summary>The companion and the player never collide: no pushing, no slipping under him.</summary>
    void IgnorePlayerCollisions()
    {
        if (player == null) return;
        playerColliders = player.GetComponentsInChildren<Collider>(true);
        foreach (Collider mine in GetComponentsInChildren<Collider>(true))
            foreach (Collider theirs in playerColliders)
                if (mine != null && theirs != null) Physics.IgnoreCollision(mine, theirs, true);
    }

    static float FlatDistance(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x, dz = a.z - b.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    // Interaction avec le joueur
    public void OnPlayerInteract()
    {
        if (currentState != CompanionState.Happy)
        {
            currentState = CompanionState.Happy;
        }
    }
    
    // Appelé quand le joueur s'approche
    void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag("Player") && Random.Range(0f, 1f) < 0.3f)
        {
            OnPlayerInteract();
        }
    }
    
    void DebugAnimatorInfo()
    {
        Debug.Log("=== ANIMATOR DEBUG ===");
        
        if (animator != null)
        {
            Debug.Log("🎮 Utilise Animator Controller (Mecanim)");
            Debug.Log($"Controller: {(animator.runtimeAnimatorController != null ? animator.runtimeAnimatorController.name : "NONE")}");
            
            // Liste les paramètres
            foreach (AnimatorControllerParameter param in animator.parameters)
            {
                Debug.Log($"  Param: {param.name} ({param.type})");
            }
            
            // État actuel
            AnimatorStateInfo stateInfo = animator.GetCurrentAnimatorStateInfo(0);
            Debug.Log($"Current State: {stateInfo.shortNameHash}");
        }
        else if (legacyAnimation != null)
        {
            Debug.Log("🎮 Utilise Legacy Animation");
            Debug.Log($"Clips disponibles:");
            foreach (AnimationState state in legacyAnimation)
            {
                Debug.Log($"  - {state.name}");
            }
            Debug.Log($"Is Playing: {legacyAnimation.isPlaying}");
        }
        else
        {
            Debug.LogWarning("❌ Aucun système d'animation trouvé!");
        }
    }
    
    // Debug Gizmos
    void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(transform.position, followDistance);
        
        Gizmos.color = Color.green;
        Gizmos.DrawWireSphere(transform.position, stoppingDistance);
        
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(transform.position, wanderRadius);
        
        if (currentState == CompanionState.Wandering)
        {
            Gizmos.color = Color.magenta;
            Gizmos.DrawLine(transform.position, wanderTarget);
            Gizmos.DrawSphere(wanderTarget, 0.2f);
        }
    }
    
    /// <summary>
    /// Force la propagation du tag au compagnon spawné
    /// </summary>
    [ContextMenu("Force Tag Propagation")]
    public void ForceTagPropagation()
    {
        if (spawnedCompanion == null)
        {
            Debug.LogWarning("Pas de compagnon spawné pour propager le tag");
            return;
        }
        
        string parentTag = gameObject.tag;
        
        if (!string.IsNullOrEmpty(parentTag) && parentTag != "Untagged")
        {
            // Applique au spawn principal
            spawnedCompanion.tag = parentTag;
            
            // Applique à tous les enfants avec Renderer
            Renderer[] renderers = spawnedCompanion.GetComponentsInChildren<Renderer>();
            foreach (Renderer renderer in renderers)
            {
                renderer.gameObject.tag = parentTag;
            }
            
            Debug.Log($"✅ Tag '{parentTag}' propagé au compagnon et ses enfants");
        }
        else
        {
            Debug.LogError($"❌ Le parent n'a pas de tag valide. Assignez le tag 'Companion' au GameObject parent!");
        }
    }
}
