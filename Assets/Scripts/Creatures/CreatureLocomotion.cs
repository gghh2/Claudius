using UnityEngine;

/// <summary>
/// Deplacement d'une creature aux animations « en place » : ce composant
/// avance la creature le long de son axe avant, la fait pivoter, cale ses
/// pieds sur le sol par raycast et pilote l'Animator (float <c>Speed</c> =
/// vitesse du clip a l'echelle 1, trigger <c>Attack</c>).
///
/// Les vitesses sont des « vitesses de clip a l'echelle 1 » : le deplacement
/// reel est multiplie par l'echelle du corps pour que les pieds ne glissent pas.
///
/// Pas de NavMesh dans le projet : evitement simple par « antennes »
/// (<see cref="ObstacleFeelers"/>)
/// et detection de blocage (<see cref="IsStuck"/>) que le cerveau exploite.
///
/// Le cerveau (<see cref="CreatureBrain"/>) donne des intentions chaque frame
/// (<see cref="MoveTo"/>, <see cref="Face"/>, <see cref="Stop"/>) ; ce
/// composant les applique dans son Update (le cerveau s'execute avant).
/// </summary>
public class CreatureLocomotion : MonoBehaviour
{
    static readonly int SpeedParam = Animator.StringToHash("Speed");
    static readonly int AttackParam = Animator.StringToHash("Attack");

    [Header("References")]
    [Tooltip("Animator du modele (enfant). Trouve automatiquement si vide.")]
    [SerializeField] Animator animator;

    [Header("Vitesses (echelle 1)")]
    [Tooltip("Vitesse du clip Walk a l'echelle 1 (m/s). Multipliee par l'echelle de la creature pour eviter le glissement des pieds.")]
    [SerializeField] float walkSpeed = 1.1f;
    [Tooltip("Vitesse du clip Run a l'echelle 1 (m/s). Multipliee par l'echelle de la creature.")]
    [SerializeField] float runSpeed = 3.9f;
    [Tooltip("Vitesse de rotation (degres/s).")]
    [SerializeField] float turnSpeed = 180f;
    [Tooltip("Acceleration, en multiples de la vitesse de course par seconde.")]
    [SerializeField] float acceleration = 2f;

    [Header("Sol")]
    [Tooltip("Couches considerees comme le sol (terrain, rochers).")]
    [SerializeField] LayerMask groundMask = ~0;

    [Header("Evitement d'obstacles")]
    [Tooltip("Couches qui bloquent le passage (rochers, batiments, falaises).")]
    [SerializeField] LayerMask obstacleMask = (1 << 0) | (1 << 3) | (1 << 6);
    [Tooltip("Anticipation (s) : distance sondee = vitesse x ce temps (+ le rayon du corps).")]
    [SerializeField] float lookAheadTime = 0.8f;
    [Tooltip("Ecart (degres) entre deux directions de contournement essayees.")]
    [SerializeField] float avoidanceAngleStep = 30f;
    [Tooltip("Nombre de directions essayees de chaque cote (30 x 4 = jusqu'a 120 degres).")]
    [SerializeField] int avoidanceSteps = 4;
    [Tooltip("Une surface dont la normale a un Y superieur est une pente praticable, pas un obstacle.")]
    [Range(0f, 1f)] [SerializeField] float walkableNormalY = 0.6f;

    [Header("Blocage")]
    [Tooltip("Temps (s) sans vraie progression avant de se declarer bloquee.")]
    [SerializeField] float stuckTimeout = 2.5f;

    public Animator Animator => animator;
    public float WalkSpeed => walkSpeed;
    public float RunSpeed => runSpeed;
    public float BodyScale => CreatureRig.BodyScale(transform);
    /// <summary>Vitesse courante, en vitesse de clip (echelle 1).</summary>
    public float CurrentSpeed => currentSpeed;
    /// <summary>Vrai si la creature n'avance plus malgre ses efforts (mur, impasse).</summary>
    public bool IsStuck => stuckTime >= stuckTimeout;
    /// <summary>
    /// Objet que l'evitement ignore (la proie poursuivie : on ne la contourne
    /// pas, on fonce dessus). Null = aucun.
    /// </summary>
    public Transform IgnoredObstacle
    {
        get => feelers != null ? feelers.Ignored : null;
        set { if (feelers != null) feelers.Ignored = value; }
    }
    /// <summary>Duree reelle (s) du clip Attack (1 s si introuvable).</summary>
    public float AttackClipLength { get; private set; } = 1f;

    const float ProgressWindow = 1f;
    const float LargeBodyRadius = 1.2f;

    CapsuleCollider body;
    readonly RaycastHit[] groundHits = new RaycastHit[8];
    ObstacleFeelers feelers;

    // Intentions de la frame (donnees par le cerveau).
    bool hasHeading;
    Vector3 desiredHeading;
    float targetSpeed;
    float turnMultiplier = 1f;

    float currentSpeed;
    bool blockedThisFrame;

    // Detection de blocage.
    float stuckTime;
    float windowTimer;
    float windowRotation;
    Vector3 windowStart;
    float lastYaw;

    void Awake()
    {
        if (animator == null) animator = GetComponentInChildren<Animator>();
        body = GetComponent<CapsuleCollider>();
        feelers = new ObstacleFeelers(transform, obstacleMask) { WalkableNormalY = walkableNormalY };
        AttackClipLength = FindClipLength("Attack", 1f);
        windowStart = transform.position;
        lastYaw = transform.eulerAngles.y;
    }

    void Start()
    {
        SnapToGround();
    }

    // ===== Intentions =====

    /// <summary>S'arrete sur place (garde l'orientation).</summary>
    public void Stop()
    {
        hasHeading = false;
        targetSpeed = 0f;
    }

    /// <summary>S'arrete et pivote vers <paramref name="worldPoint"/>.</summary>
    public void Face(Vector3 worldPoint, float turnMult = 1f)
    {
        Vector3 dir = worldPoint - transform.position;
        dir.y = 0f;
        targetSpeed = 0f;
        turnMultiplier = turnMult;
        hasHeading = dir.sqrMagnitude > 0.0001f;
        if (hasHeading) desiredHeading = dir.normalized;
    }

    /// <summary>
    /// Se dirige vers <paramref name="destination"/> a la vitesse de clip
    /// <paramref name="clipSpeed"/>. Renvoie vrai (et s'arrete) une fois a moins
    /// de <paramref name="arriveDistance"/> metres (distance horizontale).
    /// </summary>
    public bool MoveTo(Vector3 destination, float clipSpeed, float arriveDistance, float turnMult = 1f)
    {
        Vector3 toTarget = destination - transform.position;
        toTarget.y = 0f;
        if (toTarget.magnitude <= arriveDistance)
        {
            Stop();
            return true;
        }
        hasHeading = true;
        desiredHeading = toTarget.normalized;
        targetSpeed = clipSpeed;
        turnMultiplier = turnMult;
        return false;
    }

    /// <summary>Oublie le blocage (a appeler en changeant d'objectif).</summary>
    public void ResetStuck()
    {
        stuckTime = 0f;
        windowTimer = 0f;
        windowRotation = 0f;
        windowStart = transform.position;
    }

    /// <summary>Declenche l'animation Attack (morsure).</summary>
    public void PlayAttack()
    {
        if (animator != null) animator.SetTrigger(AttackParam);
    }

    // ===== Simulation =====

    void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        // Time-lapse (« Passer le temps »): the animal stands still, idle clip; the catch-up moves it afterwards.
        if (TimeSkipDirector.IsLapsing)
        {
            currentSpeed = 0f;
            if (animator != null) { animator.SetFloat(SpeedParam, 0f); animator.speed = 1f; }
            return;
        }

        float effectiveSpeed = targetSpeed;
        blockedThisFrame = false;

        if (hasHeading)
        {
            Vector3 heading = desiredHeading;
            if (targetSpeed > 0.01f)
            {
                heading = Avoid(desiredHeading);
                if (heading == Vector3.zero)
                {
                    // Aucune direction libre : on ne fonce pas dans le mur.
                    blockedThisFrame = true;
                    effectiveSpeed = 0f;
                    heading = desiredHeading;
                }
            }
            TurnTowards(heading, dt);

            // Ne pas courir de travers : on ralentit tant qu'on n'est pas aligne.
            float alignment = Mathf.Clamp01(Vector3.Dot(transform.forward, heading));
            effectiveSpeed *= alignment * alignment;
        }

        currentSpeed = Mathf.MoveTowards(currentSpeed, effectiveSpeed, runSpeed * acceleration * dt);
        if (currentSpeed > 0.01f)
        {
            transform.position += transform.forward * currentSpeed * BodyScale * dt;
            SnapToGround();
        }
        if (animator != null)
        {
            animator.SetFloat(SpeedParam, currentSpeed);
            // Faster than the Run clip (e.g. a fast chase): play the clip faster rather than let the feet slide.
            animator.speed = currentSpeed > runSpeed ? currentSpeed / runSpeed : 1f;
        }

        UpdateStuck(dt);
    }

    void TurnTowards(Vector3 direction, float dt)
    {
        if (direction.sqrMagnitude < 0.0001f) return;
        Quaternion target = Quaternion.LookRotation(direction, Vector3.up);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, target, turnSpeed * turnMultiplier * dt);
    }

    /// <summary>
    /// Direction libre la plus proche de <paramref name="desired"/> (voir
    /// <see cref="ObstacleFeelers"/>). Vector3.zero si tout est bouche.
    /// </summary>
    Vector3 Avoid(Vector3 desired)
    {
        float radius = BodyRadius;
        float probe = Mathf.Max(currentSpeed * BodyScale * lookAheadTime, radius * 2f) + radius;
        // Non serialise : perdu si les scripts recompilent en Play.
        feelers ??= new ObstacleFeelers(transform, obstacleMask);
        feelers.ObstacleMask = obstacleMask;
        feelers.WalkableNormalY = walkableNormalY;
        // Sauropod-sized bodies brush past the trees instead of being boxed in by the forest.
        feelers.IgnoreTerrainTrees = radius >= LargeBodyRadius;
        Vector3 origin = transform.position + Vector3.up * CastHeight;
        return feelers.FindClearDirection(origin, radius, desired, probe, avoidanceAngleStep, avoidanceSteps);
    }

    float BodyRadius => body != null ? body.radius * BodyScale * 0.9f : 0.4f * BodyScale;

    // Assez bas pour voir les rochers, assez haut pour ne pas raper le sol.
    float CastHeight => body != null
        ? Mathf.Max(BodyRadius, body.center.y * BodyScale * 0.6f)
        : 0.6f * BodyScale;

    /// <summary>
    /// Bloquee = aucune direction libre, ou trop peu de deplacement net par
    /// rapport a la vitesse demandee alors qu'elle ne fait pas que pivoter.
    /// </summary>
    void UpdateStuck(float dt)
    {
        if (targetSpeed <= 0.01f)
        {
            ResetStuck();
            return;
        }

        if (blockedThisFrame) stuckTime += dt;

        float yaw = transform.eulerAngles.y;
        windowRotation += Mathf.Abs(Mathf.DeltaAngle(lastYaw, yaw));
        lastYaw = yaw;

        windowTimer += dt;
        if (windowTimer < ProgressWindow) return;

        Vector3 moved = transform.position - windowStart;
        moved.y = 0f;
        float expected = targetSpeed * BodyScale * windowTimer;
        // Turning on the spot is not being stuck. A slow-turning body (sauropod, 20 deg/s) never
        // reaches 120 deg in a window: the threshold follows its own turn rate.
        float turnThreshold = Mathf.Min(120f, turnSpeed * turnMultiplier * ProgressWindow * 0.5f);
        bool turningInPlace = windowRotation > turnThreshold;
        if (!blockedThisFrame && !turningInPlace)
        {
            if (moved.magnitude < expected * 0.25f) stuckTime += windowTimer;
            else stuckTime = 0f;
        }

        windowTimer = 0f;
        windowRotation = 0f;
        windowStart = transform.position;
    }

    /// <summary>Cale la creature sur le sol sous elle (terrain ou decor).</summary>
    public void SnapToGround()
    {
        float probeHeight = 5f * BodyScale;
        Vector3 origin = transform.position + Vector3.up * probeHeight;
        int count = Physics.RaycastNonAlloc(origin, Vector3.down, groundHits, probeHeight + 50f, groundMask, QueryTriggerInteraction.Ignore);

        // Le rayon part au-dessus de la creature : ignorer son propre collider.
        float bestDistance = float.MaxValue;
        float groundY = 0f;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = groundHits[i];
            if (hit.collider.transform.IsChildOf(transform) || hit.distance >= bestDistance) continue;
            if (hit.collider is CharacterController) continue; // ne pas monter sur le joueur
            bestDistance = hit.distance;
            groundY = hit.point.y;
        }
        if (bestDistance == float.MaxValue) return;

        Vector3 p = transform.position;
        p.y = groundY;
        transform.position = p;
    }

    float FindClipLength(string keyword, float fallback)
    {
        if (animator == null || animator.runtimeAnimatorController == null) return fallback;
        foreach (AnimationClip clip in animator.runtimeAnimatorController.animationClips)
            if (clip != null && clip.name.IndexOf(keyword, System.StringComparison.OrdinalIgnoreCase) >= 0)
                return clip.length;
        return fallback;
    }

    void OnDrawGizmosSelected()
    {
        if (!Application.isPlaying || !hasHeading) return;
        Gizmos.color = blockedThisFrame ? Color.red : Color.cyan;
        Vector3 origin = transform.position + Vector3.up * CastHeight;
        Gizmos.DrawLine(origin, origin + desiredHeading * (BodyRadius * 3f));
    }
}
