using UnityEngine;

/// <summary>
/// Version du PlayerController utilisant le Character Controller d'Unity
/// Remplace le Rigidbody par un Character Controller pour un meilleur contrôle
/// </summary>
[RequireComponent(typeof(CharacterController))]
public class PlayerControllerCC : MonoBehaviour, IFootstepMotionSource
{
    [Header("Movement")]
    public float moveSpeed = 3f; // walk pace (walk toggle, stealth, swim base): UAL walk / jog blend by ground speed (feet planted)
    public float runSpeed = 4.5f; // default pace (BUG-20261214-122655): Jog_Fwd_Loop, free of stamina; only the sprint drains it
    public KeyCode walkToggleKey = KeyCode.W; // AZERTY bottom row, next to C (stealth)
    bool walkToggled;

    /// <summary>Walking instead of the default run: walk toggle on, or a gameplay slowdown (stealth) which scales the walk.</summary>
    public bool IsWalking => walkToggled || SpeedMultiplier < 1f;

    /// <summary>Base ground speed without the sprint: walk or run (m/s, before multipliers).</summary>
    public float PaceSpeed => IsWalking ? moveSpeed : runSpeed;

    /// <summary>Walking speed multiplier set by gameplay (e.g. StealthMode). 1 = normal; swimming is not affected.</summary>
    public float SpeedMultiplier { get; set; } = 1f;
    
    [Header("Sprint")]
    public float sprintSpeed = 6.5f; // Sprint_Loop (7.7 m/s) played at 0.84x: no foot sliding
    public KeyCode sprintKey = KeyCode.LeftShift;
    [Range(0.1f, 1f)]
    public float sprintTransitionSpeed = 0.3f;
    public bool canSprintInAir = false;
    
    [Header("Sprint Stamina (Optional)")]
    public bool useStamina = true;
    public float maxStamina = 100f;
    public float staminaDrainRate = 20f; // Par seconde
    public float staminaRegenRate = 15f; // Par seconde
    public float staminaRegenDelay = 1f; // Délai avant régénération
    [HideInInspector]
    public float currentStamina; // Public pour l'UI mais caché dans l'Inspector
    private float staminaRegenTimer = 0f;
    
    [Header("Jump & Gravity")]
    public float jumpHeight = 2f; // Hauteur du saut en mètres
    public float gravity = -20f; // Force de gravité
    public LayerMask groundLayer = -1; // -1 = tous les layers par défaut
    [Tooltip("Distance de détection du sol pour le saut")]
    public float groundCheckDistance = 0.1f;
    
    [Header("Character Controller Step")]
    [Tooltip("Hauteur maximale des marches franchissables automatiquement")]
    [Range(0.0f, 1f)]
    public float stepOffset = 0.3f; // Le Character Controller gère ça nativement !
    [Tooltip("Angle maximum des pentes franchissables")]
    [Range(0f, 90f)]
    public float slopeLimit = 45f;

    [Header("Steep Slopes")]
    [Tooltip("Vitesse de glissade maximale sur une pente plus raide que slopeLimit (m/s)")]
    public float slideSpeed = 9f;
    [Tooltip("Accélération de la glissade (m/s²)")]
    public float slideAcceleration = 25f;
    
    [Header("Jump Effects")]
    public ParticleSystem jumpEffect;
    public AudioClip jumpSound;
    public AudioSource audioSource;
    
    [Header("Sprint Effects")]
    public ParticleSystem sprintEffect;
    public AudioClip sprintStartSound;
    public AudioClip sprintStopSound;
    
    [Header("Animation")]
    public Animator animator;
    
    [Header("Camera Effects (Optional)")]
    public CameraFollow cameraFollow;
    
    // Components
    private CharacterController controller;
    
    // Movement variables
    private Vector3 moveDirection;
    private Vector3 velocity;

    /// <summary>Forgets the fall speed (after a teleport: a long fall would otherwise carry on at once).</summary>
    public void ResetFall() { velocity.y = -2f; }
    private bool isGrounded = false;
    const float FallAnimDelay = 0.25f; // s in the air before the Falling animator flag
    private bool isSprinting = false;
    private bool canSprint = true;
    private float currentMoveSpeed;
    private float targetMoveSpeed;
    private bool isControlEnabled = true;
    private float airborneTime = 0f;
    private const float MinAirTimeForLanding = 0.15f;

    // Steep slopes: contacts reported by the controller during this frame's
    // moves, read on the next frame (CheckGrounded / UpdateMovement).
    private const float SteepSlopeTolerance = 2f;
    private bool onSteepSlope;
    private Vector3 groundNormal = Vector3.up;
    private float currentSlideSpeed;
    private bool contactGroundFound;
    private Vector3 contactGroundNormal = Vector3.up;
    private bool contactGroundNoStand;   // ground contact on a NoStandSurface (roofs): slide off like a steep slope
    private bool contactSteepFound;
    private Vector3 contactSteepNormal;
    private bool steepContactLastFrame;
    private Vector3 steepNormalLastFrame;

    // Input variables
    private float inputX;
    private float inputY;
    private float currentSpeed;
    
    // References
    private FootstepSystem footstepSystem;
    private PlayerSwimming swimming;
    private PlayerWeapon weapon;
    private bool sprintSwimHeld;
    private bool animatorHasSwimStates;
    private PlayerVitals vitals;
    private PlayerLadderClimb ladderClimb;

    /// <summary>On a ladder: <see cref="PlayerLadderClimb"/> moves the body, the controller stands aside.</summary>
    public bool IsClimbing => ladderClimb != null && ladderClimb.IsClimbing;

    /// <summary>Exhaustion slows the walk (PlayerVitals.SpeedFactor), on top of SpeedMultiplier.</summary>
    float VitalsSpeed => vitals != null ? vitals.SpeedFactor : 1f;

    void Awake()
    {
        // Registre des joueurs (ADR 0003) : point d'acces unique, PlayerRegistry.Local / Nearest.
        if (GetComponent<PlayerIdentity>() == null)
            gameObject.AddComponent<PlayerIdentity>();

        // Le joueur est une proie pour les creatures chasseuses (registre HuntTarget).
        if (GetComponent<PlayerHuntTarget>() == null)
            gameObject.AddComponent<PlayerHuntTarget>();

        // Nage dans les lacs et rivieres (etat + effets), installee a l'execution.
        swimming = GetComponent<PlayerSwimming>();
        if (swimming == null) swimming = gameObject.AddComponent<PlayerSwimming>();
        if (GetComponent<PlayerSwimEffects>() == null)
            gameObject.AddComponent<PlayerSwimEffects>();

        // Survie (SPEC_survie P2) : points de vie, faim, soif, fatigue ; boire au bord de l'eau.
        // Le controleur ne fait que lire leurs multiplicateurs (VitalsSpeed, sprint, stamina).
        vitals = GetComponent<PlayerVitals>();
        if (vitals == null) vitals = gameObject.AddComponent<PlayerVitals>();
        if (GetComponent<WaterDrinkInteraction>() == null)
            gameObject.AddComponent<WaterDrinkInteraction>();

        // Chasse (SPEC_survie P3) : arme en main (1-4, clic gauche), ramasser / depecer / griller (E).
        if (GetComponent<PlayerWeapon>() == null)
            gameObject.AddComponent<PlayerWeapon>();
        if (GetComponent<HuntInteraction>() == null)
            gameObject.AddComponent<HuntInteraction>();

        // Echelles (BUG-20261215-231848) : monter / descendre, etat porte par le joueur.
        ladderClimb = GetComponent<PlayerLadderClimb>();
        if (ladderClimb == null) ladderClimb = gameObject.AddComponent<PlayerLadderClimb>();

        // Point de depart = position initiale dans la scene. Releve ici (et pas
        // seulement sur sceneLoaded) : le joueur passe en DontDestroyOnLoad et
        // le releve au chargement de scene ne le trouvait pas toujours.
        PlayerSpawnPoint.CaptureIfUnset(transform);
    }

    void Start()
    {
        // Get Character Controller
        controller = GetComponent<CharacterController>();
        if (controller == null)
        {
            controller = gameObject.AddComponent<CharacterController>();
        }
        
        // Configure Character Controller
        controller.stepOffset = stepOffset;
        controller.slopeLimit = slopeLimit;
        controller.skinWidth = 0.08f;
        
        // Initialize stamina
        currentStamina = maxStamina;
        currentMoveSpeed = PaceSpeed;
        targetMoveSpeed = PaceSpeed;
        
        FixModelPosition();
        
        // Get Animator
        if (animator == null)
        {
            animator = GetComponent<Animator>();
            if (animator == null)
            {
                animator = GetComponentInChildren<Animator>();
                if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
                    Debug.Log("[Player] Animator trouvé dans les enfants: " + (animator != null ? animator.name : "AUCUN"));
            }
        }
        
        animatorHasSwimStates = HasAnimatorParameter("IsSwimming");

        // Verify Player tag
        if (!gameObject.CompareTag("Player"))
        {
            gameObject.tag = "Player";
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
                Debug.Log("[Player] Tag 'Player' assigné automatiquement");
        }
        
        // Configure AudioSource
        if (audioSource == null)
        {
            audioSource = GetComponent<AudioSource>();
            if (audioSource == null)
                audioSource = gameObject.AddComponent<AudioSource>();
        }
        
        // Get footstep system
        footstepSystem = GetComponent<FootstepSystem>();
        if (footstepSystem == null)
        {
            Debug.LogWarning("⚠️ Aucun FootstepSystem trouvé sur le joueur");
        }
        
        // Get camera (the main camera's follow script: the movement basis)
        if (cameraFollow == null && Camera.main != null)
            cameraFollow = Camera.main.GetComponent<CameraFollow>();
        if (cameraFollow == null)
        {
            cameraFollow = FindFirstObjectByType<CameraFollow>();
        }
        
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
            Debug.Log("[Player] PlayerControllerCC (Character Controller) initialisé");
    }
    
    void Update()
    {
        // Console dev ouverte = jeu en pause complète, on ne traite rien.
        if (DevConsole.Instance != null && DevConsole.Instance.IsOpen) return;

        // Always update stamina
        UpdateStamina();

        // On a ladder: PlayerLadderClimb places the body (controller off); no input, no gravity here.
        if (IsClimbing)
        {
            HoldForLadder();
            return;
        }

        // Seated (PlayerFireSeat): the body is placed on the seat, inside the seat's collider. One Move of the
        // controller pushes it out of it (up onto a log: BUG-20261215-223001), and a closed panel or the end of a
        // time skip hands the controls back for a frame. No movement at all while seated.
        if (isControlEnabled && enabled && PlayerIdentity.FireSeatOf(this)?.IsSeated != true)
        {
            // Ground check
            CheckGrounded();
            
            // Handle input
            HandleInput();
            
            // Update movement
            UpdateMovement();
            
            // Update sprint
            UpdateSprint();
            
            // Update animator
            UpdateAnimator();
            
            // Smooth speed transition
            currentMoveSpeed = Mathf.Lerp(currentMoveSpeed, targetMoveSpeed, sprintTransitionSpeed);
        }
    }
    
    /// <summary>While climbing: still, grounded for the animator, no sprint, no stored fall speed.</summary>
    void HoldForLadder()
    {
        velocity = Vector3.zero;
        currentSpeed = 0f;
        inputX = inputY = 0f;
        moveDirection = Vector3.zero;
        if (isSprinting) StopSprint();
        isGrounded = true;
        airborneTime = 0f;
        UpdateAnimator();
    }

    bool typingInput; // this frame's keys belong to a text field

    void HandleInput()
    {
        // Keys typed into a text field (bug report, dialogue...) never move the player.
        typingInput = UIInputUtils.IsTypingInInputField();
        inputX = typingInput ? 0f : Input.GetAxisRaw("Horizontal");
        inputY = typingInput ? 0f : Input.GetAxisRaw("Vertical");
        
        // Keep raw input for other systems
        moveDirection = new Vector3(inputX, 0, inputY).normalized;
        
        currentSpeed = moveDirection.magnitude * currentMoveSpeed * SpeedMultiplier * VitalsSpeed;
        
        // Walk / run toggle (the run is the default pace)
        if (!typingInput && GameInput.Down(GameAction.WalkToggle, walkToggleKey))
            walkToggled = !walkToggled;

        // Sprint management
        bool sprintPressed = !typingInput && GameInput.Held(GameAction.Sprint, sprintKey);
        bool isMoving = moveDirection.magnitude > 0.1f;

        if (swimming != null && swimming.IsSwimming)
        {
            HandleSwimInput(sprintPressed, isMoving);
            return;
        }
        sprintSwimHeld = false;
        
        // Determine if we can sprint
        if (useStamina)
        {
            canSprint = currentStamina > 0f && (isGrounded || canSprintInAir) && isMoving;
        }
        else
        {
            canSprint = (isGrounded || canSprintInAir) && isMoving;
        }
        if (vitals != null && !vitals.CanSprint) canSprint = false; // exhausted
        
        // Toggle sprint
        if (sprintPressed && canSprint)
        {
            if (!isSprinting)
            {
                StartSprint();
            }
        }
        else
        {
            if (isSprinting)
            {
                StopSprint();
            }
        }
        
        // Jump: never from ground too steep to stand on (no climbing by jumping).
        if (!typingInput && GameInput.Down(GameAction.Jump, KeyCode.Space) && isGrounded && !onSteepSlope
            && (vitals == null || vitals.CanJump))   // no jump with a billet on the shoulder (PlayerLumber)
        {
            Jump();
        }
    }
    
    // Nage : Shift = nage rapide (stamina), Espace = coup de pied a la surface.
    void HandleSwimInput(bool sprintPressed, bool isMoving)
    {
        if (isSprinting) StopSprint();
        bool hasStamina = !useStamina || currentStamina > 0f;
        sprintSwimHeld = sprintPressed && isMoving && hasStamina;

        if (!typingInput && GameInput.Down(GameAction.Jump, KeyCode.Space)
            && (!useStamina || currentStamina >= swimming.kickStaminaCost)
            && swimming.Kick() && useStamina)
        {
            currentStamina = Mathf.Max(0f, currentStamina - swimming.kickStaminaCost);
        }
    }

    void UpdateMovement()
    {
        if (controller == null || !controller.enabled || !controller.gameObject.activeInHierarchy) return;

        // Movement basis = this frame's view heading. CameraFollow runs its
        // Update first (execution order), so mouse look and movement agree on
        // the same frame: reading the camera transform here would use last
        // frame's orientation and make strafing while orbiting stutter.
        Quaternion heading = GetViewHeading();
        Vector3 forward = heading * Vector3.forward;
        Vector3 right = heading * Vector3.right;

        // Calculate movement direction
        Vector3 wishDirection = Vector3.ClampMagnitude(right * inputX + forward * inputY, 1f);
        Vector3 move = wishDirection * currentMoveSpeed * SpeedMultiplier * VitalsSpeed;

        // First person: the body always faces the view.
        bool firstPerson = cameraFollow != null && cameraFollow.IsFirstPerson;
        if (firstPerson) transform.rotation = heading;

        if (swimming != null)
        {
            swimming.UpdateWaterState(velocity.y, move);
            if (swimming.IsSwimming)
            {
                UpdateSwimMovement(wishDirection);
                return;
            }
            move *= swimming.WadeSpeedFactor; // pataugeage : ralenti selon la profondeur
        }

        Vector3 facingMove = move;
        move = ApplySteepSlopeRules(move);

        // Apply horizontal movement
        if (!controller.enabled) return;
        controller.Move(move * Time.deltaTime);

        // Apply gravity
        if (isGrounded && velocity.y < 0)
        {
            velocity.y = -2f; // Small downward force to keep grounded
        }

        velocity.y += gravity * Time.deltaTime;
        if (!controller.enabled) return;
        controller.Move(velocity * Time.deltaTime);
        
        // Rotation (third person): the body turns toward where it walks, in
        // the camera's frame; the free camera never drags the body around.
        // Exception: while a weapon is charged (bow drawn, spear raised) the
        // body faces the view, so the shot leaves toward the screen centre.
        if (!firstPerson)
        {
            if (weapon == null) weapon = GetComponent<PlayerWeapon>();
            bool aiming = weapon != null && weapon.Charge > 0f;
            if (aiming)
                transform.rotation = Quaternion.Slerp(transform.rotation, heading, Time.deltaTime * 15f);
            else if (facingMove.magnitude > 0.1f)
            {
                Quaternion targetRotation = Quaternion.LookRotation(facingMove);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, Time.deltaTime * 15f);
            }
        }
    }

    Quaternion GetViewHeading()
    {
        if (cameraFollow == null || !cameraFollow.isActiveAndEnabled)
        {
            Camera mainCamera = Camera.main;
            if (mainCamera != null && cameraFollow == null) cameraFollow = mainCamera.GetComponent<CameraFollow>();
            if (cameraFollow == null || !cameraFollow.isActiveAndEnabled)
            {
                Vector3 f = mainCamera != null ? mainCamera.transform.forward : transform.forward;
                f.y = 0f;
                return f.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(f.normalized, Vector3.up) : transform.rotation;
            }
        }
        return Quaternion.Euler(0f, cameraFollow.ViewYaw, 0f);
    }

    // Slopes steeper than slopeLimit: no walking up them (on the ground or in
    // the air), and standing on one slides the player down.
    Vector3 ApplySteepSlopeRules(Vector3 move)
    {
        // In the air or already sliding, pushing into a steep surface touched
        // last frame: drop that component so a jump cannot creep up it. On
        // walkable ground the step offset still climbs small ledges (stones).
        if (steepContactLastFrame && (!isGrounded || onSteepSlope))
        {
            Vector3 into = -new Vector3(steepNormalLastFrame.x, 0f, steepNormalLastFrame.z).normalized;
            float push = Vector3.Dot(move, into);
            if (push > 0f) move -= into * push;
        }

        if (!onSteepSlope)
        {
            currentSlideSpeed = 0f;
            return move;
        }

        Vector3 downhill = Vector3.ProjectOnPlane(Vector3.down, groundNormal);
        if (downhill.sqrMagnitude < 0.01f) downhill = new Vector3(transform.forward.x, -0.2f, transform.forward.z); // flat roof: off the front
        downhill.Normalize();
        Vector3 uphillFlat = -new Vector3(downhill.x, 0f, downhill.z).normalized;
        float up = Vector3.Dot(move, uphillFlat);
        if (up > 0f) move -= uphillFlat * up;

        currentSlideSpeed = Mathf.MoveTowards(currentSlideSpeed, slideSpeed, slideAcceleration * Time.deltaTime);
        return move + downhill * currentSlideSpeed;
    }

    // Records what the controller touched during this frame's moves.
    void OnControllerColliderHit(ControllerColliderHit hit)
    {
        if (controller == null) return;
        Vector3 n = hit.normal;
        if (n.y <= 0.01f) return; // walls, ceilings: the controller already blocks them

        bool noStand = hit.collider.GetComponent<NoStandSurface>() != null;
        bool steep = noStand || Vector3.Angle(n, Vector3.up) > slopeLimit + SteepSlopeTolerance;
        if (steep)
        {
            contactSteepFound = true;
            contactSteepNormal = n;
        }

        // Ground = contact on the lower hemisphere of the capsule.
        float bottomSphereY = controller.bounds.min.y + controller.radius;
        if (hit.point.y > bottomSphereY + 0.02f) return;
        if (!contactGroundFound || n.y > contactGroundNormal.y)
        {
            contactGroundNormal = n;
            contactGroundFound = true;
            contactGroundNoStand = noStand;
        }
    }
    
    void UpdateSwimMovement(Vector3 wishDirection)
    {
        bool exhausted = useStamina && currentStamina <= 0f;
        Vector3 displacement = swimming.ComputeSwimDisplacement(wishDirection, sprintSwimHeld, exhausted, moveSpeed, Time.deltaTime);
        if (!controller.enabled) return;
        controller.Move(displacement);

        // Pas de gravite dans l'eau ; valeur "au sol" pour la sortie de l'eau.
        velocity.y = -2f;
        currentSpeed = swimming.HorizontalSpeed;

        Vector3 facing = wishDirection.sqrMagnitude > 0.01f ? wishDirection : Vector3.zero;
        if (facing != Vector3.zero && !(cameraFollow != null && cameraFollow.IsFirstPerson))
        {
            Quaternion targetRotation = Quaternion.LookRotation(facing);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, Time.deltaTime * 6f);
        }
    }

    void CheckGrounded()
    {
        // Dans l'eau profonde : ni sol, ni atterrissage a la sortie.
        if (swimming != null && swimming.IsSwimming)
        {
            isGrounded = false;
            onSteepSlope = false;
            steepContactLastFrame = false;
            contactGroundFound = false;
            contactSteepFound = false;
            airborneTime = 0f;
            return;
        }

        // Character Controller has built-in ground detection
        bool wasGrounded = isGrounded;
        isGrounded = controller.isGrounded;
        bool hasNormal = contactGroundFound;
        Vector3 normal = contactGroundFound ? contactGroundNormal : Vector3.up;
        bool noStandGround = contactGroundFound && contactGroundNoStand;

        // Additional ground check for more reliability
        if (!isGrounded || !hasNormal)
        {
            RaycastHit hit;
            Vector3 rayStart = transform.position + Vector3.up * 0.1f;
            bool probe = Physics.SphereCast(rayStart, controller.radius * 0.9f, Vector3.down,
                out hit, groundCheckDistance + 0.1f, groundLayer, QueryTriggerInteraction.Ignore);
            if (probe && !hit.collider.transform.IsChildOf(transform))
            {
                isGrounded = true;
                if (!hasNormal) { normal = hit.normal; hasNormal = true; noStandGround = hit.collider.GetComponent<NoStandSurface>() != null; }
            }
        }

        // Ground too steep to stand on: no jump, slide down (ApplySteepSlopeRules).
        groundNormal = normal;
        onSteepSlope = isGrounded && hasNormal && (noStandGround || Vector3.Angle(normal, Vector3.up) > slopeLimit + SteepSlopeTolerance);
        steepContactLastFrame = contactSteepFound;
        steepNormalLastFrame = contactSteepNormal;
        contactGroundFound = false;
        contactGroundNoStand = false;
        contactSteepFound = false;
        
        // Landing detection. Un « atterrissage » exige un vrai temps en l'air :
        // sur pente / bord de collider, isGrounded peut clignoter une frame à
        // l'arrêt, ce qui jouait un pas + des particules joueur immobile.
        if (!isGrounded) airborneTime += Time.deltaTime;
        bool landed = !wasGrounded && isGrounded && airborneTime >= MinAirTimeForLanding;
        if (isGrounded) airborneTime = 0f;

        if (landed)
        {
            if (footstepSystem != null)
            {
                footstepSystem.ForceFootstep();
                footstepSystem.PlayLandingParticles();
            }
            
            // Reset vertical velocity on landing
            if (velocity.y < 0)
            {
                velocity.y = -2f;
            }
        }
        
        // Debug visualization
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
        {
            Vector3 rayStart = transform.position + Vector3.up * 0.1f;
            Debug.DrawRay(rayStart, Vector3.down * (groundCheckDistance + 0.1f), 
                isGrounded ? Color.green : Color.red);
        }
    }
    
    void Jump()
    {
        // Calculate jump velocity from desired height
        velocity.y = Mathf.Sqrt(jumpHeight * -2f * gravity);
        
        if (animator != null)
        {
            SetAnimatorTriggerSafe("Jump");
        }
        
        if (footstepSystem != null)
        {
            footstepSystem.SetFootstepsEnabled(false);
            footstepSystem.PlayJumpParticles();
            Invoke(nameof(ReenableFootsteps), 0.3f);
        }
        
        if (jumpEffect != null)
            jumpEffect.Play();
        
        if (jumpSound != null && audioSource != null)
            audioSource.PlayOneShot(jumpSound);
    }
    
    void UpdateSprint()
    {
        if (isSprinting)
        {
            targetMoveSpeed = sprintSpeed;
            
            if (footstepSystem != null)
            {
                footstepSystem.stepInterval = Mathf.Lerp(footstepSystem.stepInterval, 0.3f, Time.deltaTime * 5f);
            }
            
            if (sprintEffect != null && !sprintEffect.isPlaying)
            {
                sprintEffect.Play();
            }
        }
        else
        {
            targetMoveSpeed = PaceSpeed;
            
            if (footstepSystem != null)
            {
                footstepSystem.stepInterval = Mathf.Lerp(footstepSystem.stepInterval, 0.5f, Time.deltaTime * 5f);
            }
            
            if (sprintEffect != null && sprintEffect.isPlaying)
            {
                sprintEffect.Stop();
            }
        }
    }
    
    void UpdateStamina()
    {
        if (!useStamina) return;
        
        float deltaTime = Time.unscaledDeltaTime;

        // Nage : la stamina s'use (vite en nage rapide) et ne se regenere qu'a terre.
        if (swimming != null && swimming.IsSwimming)
        {
            if (isControlEnabled && !GamePause.IsPaused)
            {
                currentStamina = Mathf.Clamp(currentStamina - swimming.StaminaDrainPerSecond * Time.deltaTime, 0f, maxStamina);
            }
            staminaRegenTimer = staminaRegenDelay;
            return;
        }
        
        if (isSprinting && isControlEnabled)
        {
            if (!GamePause.IsPaused)
            {
                currentStamina -= staminaDrainRate * Time.deltaTime;
                currentStamina = Mathf.Clamp(currentStamina, 0f, maxStamina);
                staminaRegenTimer = staminaRegenDelay;
            }
            
            if (currentStamina <= 0f)
            {
                StopSprint();
            }
        }
        else
        {
            if (staminaRegenTimer > 0f)
            {
                staminaRegenTimer -= deltaTime;
            }
            else
            {
                float regenFactor = vitals != null ? vitals.StaminaRegenFactor : 1f;
                currentStamina += staminaRegenRate * regenFactor * deltaTime;
                currentStamina = Mathf.Clamp(currentStamina, 0f, maxStamina);
            }
        }

        // A critical need caps the stamina (-25 %).
        if (vitals != null) currentStamina = Mathf.Min(currentStamina, maxStamina * vitals.MaxStaminaFactor);
    }
    
    void StartSprint()
    {
        isSprinting = true;
        
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player)) Debug.Log("[Player] Sprint activé");
        
        if (sprintStartSound != null && audioSource != null)
        {
            audioSource.PlayOneShot(sprintStartSound, 0.5f);
        }
        
        if (animator != null)
        {
            SetAnimatorBoolSafe("IsSprinting", true);
        }
    }
    
    void StopSprint()
    {
        isSprinting = false;
        
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player)) Debug.Log("[Player] Sprint désactivé");
        
        if (sprintStopSound != null && audioSource != null)
        {
            audioSource.PlayOneShot(sprintStopSound, 0.3f);
        }
        
        if (animator != null)
        {
            SetAnimatorBoolSafe("IsSprinting", false);
        }
    }
    
    void UpdateAnimator()
    {
        if (animator == null) return;
        
        // Use safe parameter setting with HasParameter check
        SetAnimatorFloatSafe("Speed", currentSpeed);
        // UAL locomotion (walk / jog blend tree, sprint): speeds without the body scale,
        // clips sped up beyond their own pace (the 7 m/s walk plays the jog at ~1.4x).
        float locoSpeed = currentSpeed / Mathf.Max(0.01f, animator.transform.lossyScale.y);
        SetAnimatorFloatSafe(UALLocomotion.LocoSpeedParam, locoSpeed);
        SetAnimatorFloatSafe(UALLocomotion.MoveRateParam, UALLocomotion.RateAbove(locoSpeed, UALLocomotion.JogSpeed));
        SetAnimatorFloatSafe(UALLocomotion.SprintRateParam, UALLocomotion.RateNear(locoSpeed, UALLocomotion.SprintSpeed));
        SetAnimatorBoolSafe("IsGrounded", isGrounded);
        // Airborne for real (not a one-frame ground flicker on a slope): the fall loop plays.
        SetAnimatorBoolSafe("Falling", !isGrounded && airborneTime >= FallAnimDelay);
        
        bool isMoving = currentSpeed > 0.1f;
        SetAnimatorBoolSafe("IsMoving", isMoving);
        
        SetAnimatorBoolSafe("IsSprinting", isSprinting);
        SetAnimatorFloatSafe("SprintSpeed", isSprinting ? 1f : 0f);

        UpdateSwimAnimator();
        
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player) && Input.GetKeyDown(KeyCode.F1))
        {
            ListAnimatorParameters();
        }
    }
    
    // Etats Swim / SwimIdle (Tools/Claudius/Player/Setup Swim Animator States).
    // Sans eux : repli sur la course ralentie (Speed pilote deja Idle/Run).
    void UpdateSwimAnimator()
    {
        bool swim = swimming != null && swimming.IsSwimming;
        float swimSpeed = swim ? swimming.SwimSpeedNormalized : 0f;
        if (animatorHasSwimStates)
        {
            SetAnimatorBoolSafe("IsSwimming", swim);
            SetAnimatorFloatSafe("SwimSpeed", swimSpeed);
        }
        else
        {
            animator.speed = swim ? Mathf.Lerp(0.5f, 0.8f, Mathf.Clamp01(swimSpeed - 0.5f)) : 1f;
        }
    }

    bool HasAnimatorParameter(string paramName)
    {
        if (animator == null || animator.runtimeAnimatorController == null) return false;
        foreach (AnimatorControllerParameter param in animator.parameters)
            if (param.name == paramName) return true;
        return false;
    }

    // Safe methods to set animator parameters
    void SetAnimatorBoolSafe(string paramName, bool value)
    {
        if (animator == null) return;
        
        // Check if parameter exists before setting it
        foreach (AnimatorControllerParameter param in animator.parameters)
        {
            if (param.name == paramName && param.type == AnimatorControllerParameterType.Bool)
            {
                animator.SetBool(paramName, value);
                return;
            }
        }
    }
    
    void SetAnimatorFloatSafe(string paramName, float value)
    {
        if (animator == null) return;
        
        // Check if parameter exists before setting it
        foreach (AnimatorControllerParameter param in animator.parameters)
        {
            if (param.name == paramName && param.type == AnimatorControllerParameterType.Float)
            {
                animator.SetFloat(paramName, value);
                return;
            }
        }
    }
    
    void SetAnimatorTriggerSafe(string paramName)
    {
        if (animator == null) return;
        
        // Check if parameter exists before setting it
        foreach (AnimatorControllerParameter param in animator.parameters)
        {
            if (param.name == paramName && param.type == AnimatorControllerParameterType.Trigger)
            {
                animator.SetTrigger(paramName);
                return;
            }
        }
    }
    
    void ListAnimatorParameters()
    {
        if (animator == null) return;
        
        Debug.Log("=== Animator Parameters ===");
        foreach (AnimatorControllerParameter param in animator.parameters)
        {
            Debug.Log($"- {param.name} ({param.type})");
        }
        Debug.Log("==========================");
    }
    
    void ReenableFootsteps()
    {
        if (footstepSystem != null)
        {
            footstepSystem.SetFootstepsEnabled(true);
        }
    }
    
    public void EnableControls(bool enable)
    {
        isControlEnabled = enable;
        
        if (!enable)
        {
            inputX = 0f;
            inputY = 0f;
            moveDirection = Vector3.zero;
            currentSpeed = 0f;
            
            if (isSprinting)
            {
                StopSprint();
            }
            
            UpdateAnimator();
        }
    }
    
    void FixModelPosition()
    {
        Transform modelTransform = transform.Find("Model");
        if (modelTransform == null)
        {
            modelTransform = transform.Find("Visuals");
        }
        if (modelTransform == null)
        {
            modelTransform = GetComponentInChildren<SkinnedMeshRenderer>()?.transform;
        }
        
        if (modelTransform != null)
        {
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
            {
                Debug.Log($"🔧 Modèle trouvé: {modelTransform.name} à la position locale {modelTransform.localPosition}");
            }
            
            // Force correct alignment
            modelTransform.localPosition = new Vector3(0, 0, 0);
            modelTransform.localRotation = Quaternion.identity;
        }
        else
        {
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
            {
                Debug.LogWarning("⚠️ Aucun modèle trouvé sous 'Model', 'Visuals' ou avec SkinnedMeshRenderer");
            }
        }
    }
    
    public bool IsMoving()
    {
        return currentSpeed > 0.1f;
    }

    /// <summary>IFootstepMotionSource : vitesse horizontale courante (m/s).</summary>
    public float GetHorizontalSpeed()
    {
        return currentSpeed;
    }
    
    // For UI and systems
    public float GetCurrentStaminaPercentage()
    {
        return currentStamina / maxStamina;
    }
    
    /// <summary>False while the controls are held off (UI, seated at a fire...).</summary>
    public bool ControlsEnabled => isControlEnabled;

    public bool IsSprinting()
    {
        return isSprinting;
    }

    /// <summary>True while the player floats in deep water.</summary>
    public bool IsSwimming()
    {
        return swimming != null && swimming.IsSwimming;
    }

    /// <summary>On the ground this frame (steep or not).</summary>
    public bool IsGrounded => isGrounded;

    /// <summary>On ground too steep to stand on (sliding, no jump).</summary>
    public bool OnSteepSlope => onSteepSlope;

    /// <summary>The player pushes a move key this frame (controls on).</summary>
    public bool HasMoveInput => isControlEnabled && (Mathf.Abs(inputX) > 0.1f || Mathf.Abs(inputY) > 0.1f);
    
    void OnDrawGizmos()
    {
        Vector3 pos = transform.position;
        
        // Ground check sphere
        Gizmos.color = isGrounded ? Color.green : Color.red;
        Gizmos.DrawWireSphere(pos + Vector3.down * groundCheckDistance, 0.2f);
        
        // Movement direction
        if (Application.isPlaying && moveDirection.magnitude > 0.1f)
        {
            Gizmos.color = Color.blue;
            Gizmos.DrawRay(pos, moveDirection * 2f);
        }
    }
}
