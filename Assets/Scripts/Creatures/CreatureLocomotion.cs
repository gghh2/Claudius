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
/// Montee (<see cref="Drive"/>, bete de bat) : une direction et une allure ; le clip
/// de l'allure (pas ou trot) est joue plus vite au lieu de passer au clip suivant.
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

    [Header("Troupeau (ecart entre les corps)")]
    [Tooltip("Ecart garde entre deux corps qui se frolent (m, echelle 1), en plus de leurs rayons.")]
    [SerializeField] float separationMargin = 0.3f;
    [Tooltip("Vitesse max (m/s, echelle 1) a laquelle deux corps qui se chevauchent s'ecartent : doux, pas une collision.")]
    [SerializeField] float separationSpeed = 1.2f;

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

    // Separation (BUG-20261218-110446 : les brachiosaures d'un troupeau se rentrent dedans).
    const float SeparationInterval = 0.2f;     // s : un sondage de voisinage tous les 1/5 s, decale par creature
    const float MinSeparationRadius = 0.3f;    // m (monde) : la grande faune ; lapins et petits corps s'en passent
    static readonly Collider[] overlapBuffer = new Collider[32];
    float nextSeparation;
    Vector3 separationVelocity;
    ObstacleFeelers feelers;

    // Intentions de la frame (donnees par le cerveau).
    bool hasHeading;
    Vector3 desiredHeading;
    float targetSpeed;
    float turnMultiplier = 1f;
    /// <summary>Clip speed of the gait shown (<see cref="Drive"/>); &lt;= 0: the blend follows the speed.</summary>
    float gaitCap = -1f;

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
        // The capsule follows the animated body sideways (BUG-20261217-214734).
        if (body != null && GetComponent<CreatureBodyFit>() == null) gameObject.AddComponent<CreatureBodyFit>();
        feelers = new ObstacleFeelers(transform, obstacleMask) { WalkableNormalY = walkableNormalY };
        AttackClipLength = FindClipLength("Attack", 1f);
        windowStart = transform.position;
        lastYaw = transform.eulerAngles.y;
        nextSeparation = Time.time + Random.Range(0f, SeparationInterval);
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
        gaitCap = -1f;
    }

    /// <summary>S'arrete et pivote vers <paramref name="worldPoint"/>.</summary>
    public void Face(Vector3 worldPoint, float turnMult = 1f)
    {
        Vector3 dir = worldPoint - transform.position;
        dir.y = 0f;
        targetSpeed = 0f;
        gaitCap = -1f;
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
        gaitCap = -1f;
        return false;
    }

    /// <summary>
    /// Ridden (DomesticAnimal.Ride.cs): goes along <paramref name="heading"/> (horizontal) at the clip speed
    /// <paramref name="clipSpeed"/>, showing the gait whose clip speed is <paramref name="gaitClipSpeed"/>
    /// (<see cref="WalkSpeed"/> for the walk, <see cref="RunSpeed"/> for the trot), played faster above it.
    /// </summary>
    public void Drive(Vector3 heading, float clipSpeed, float gaitClipSpeed, float turnMult = 1f)
    {
        heading.y = 0f;
        if (heading.sqrMagnitude < 0.0001f || clipSpeed <= 0.01f) { Stop(); return; }
        hasHeading = true;
        desiredHeading = heading.normalized;
        targetSpeed = clipSpeed;
        turnMultiplier = turnMult;
        gaitCap = gaitClipSpeed;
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
        NetAttacks++;
    }

    /// <summary>Attacks played (counter replicated to the network clients: the Attack animation, lot mp_faune).</summary>
    public byte NetAttacks { get; private set; }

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
            // Faster than the Run clip (e.g. a fast chase), or than the gait asked by the rider: play the clip
            // faster rather than let the feet slide.
            float cap = gaitCap > 0f ? gaitCap : runSpeed;
            animator.SetFloat(SpeedParam, gaitCap > 0f ? Mathf.Min(currentSpeed, gaitCap) : currentSpeed);
            animator.speed = currentSpeed > cap ? currentSpeed / cap : 1f;
        }

        UpdateSeparation(dt);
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

    // ===== Separation entre les corps =====

    /// <summary>
    /// Deux creatures qui se chevauchent (un troupeau qui se resserre, un long corps qui pivote contre un autre)
    /// s'ecartent doucement, chacune de sa part : la plus petite cede le plus. Pas de collision physique (les
    /// corps sont cinematiques) : un glissement lateral, a vitesse bornee. La proie poursuivie et son chasseur
    /// ne s'ecartent pas l'un de l'autre (la chasse doit pouvoir aboutir).
    /// </summary>
    void UpdateSeparation(float dt)
    {
        if (Time.time >= nextSeparation)
        {
            nextSeparation = Time.time + SeparationInterval;
            separationVelocity = ComputeSeparation();
        }
        if (separationVelocity == Vector3.zero) return;

        Vector3 step = separationVelocity * dt;
        float distance = step.magnitude;
        if (distance < 0.0001f) return;
        // Ne pas pousser un corps dans un rocher ou un mur.
        float radius = BodyRadius * 0.5f;
        feelers ??= new ObstacleFeelers(transform, obstacleMask);
        Vector3 origin = transform.position + Vector3.up * CastHeight;
        if (!feelers.IsDirectionClear(origin, radius, step / distance, distance + radius)) return;
        transform.position += step;
        SnapToGround();
    }

    Vector3 ComputeSeparation()
    {
        GetBodySegment(this, out Vector3 a, out Vector3 b, out float radius);
        if (radius < MinSeparationRadius) return Vector3.zero;

        float margin = separationMargin * BodyScale;
        int layers = obstacleMask | (1 << gameObject.layer);
        int count = Physics.OverlapCapsuleNonAlloc(a, b, radius + margin, overlapBuffer, layers, QueryTriggerInteraction.Ignore);
        Vector3 push = Vector3.zero;
        for (int i = 0; i < count; i++)
        {
            Collider c = overlapBuffer[i];
            if (c == null || c is TerrainCollider || c.transform.IsChildOf(transform)) continue;
            CreatureLocomotion other = c.GetComponentInParent<CreatureLocomotion>();
            if (other == null || other == this || !other.isActiveAndEnabled) continue;
            Transform ignored = IgnoredObstacle;
            if (ignored != null && other.transform.IsChildOf(ignored)) continue;          // je chasse cette bete
            Transform otherIgnored = other.IgnoredObstacle;
            if (otherIgnored != null && transform.IsChildOf(otherIgnored)) continue;      // elle me chasse

            GetBodySegment(other, out Vector3 oa, out Vector3 ob, out float otherRadius);
            if (otherRadius < MinSeparationRadius) continue;                               // un lapin ne pousse pas un sauropode
            ClosestPointsFlat(a, b, oa, ob, out Vector3 mine, out Vector3 theirs);
            Vector3 away = mine - theirs;
            away.y = 0f;
            float gap = away.magnitude;
            float needed = radius + otherRadius + margin;
            if (gap >= needed) continue;

            if (gap > 0.001f) away /= gap;
            else
            {
                away = transform.position - other.transform.position;
                away.y = 0f;
                away = away.sqrMagnitude > 0.0001f ? away.normalized
                    : transform.right * (GetInstanceID() < other.GetInstanceID() ? 1f : -1f);
            }
            float share = otherRadius / Mathf.Max(0.01f, radius + otherRadius);   // le plus petit cede le plus
            push += away * ((needed - gap) * share);
        }
        if (push == Vector3.zero) return Vector3.zero;

        // Resorber le chevauchement en ~1 s, sans depasser une allure de pas tranquille.
        Vector3 velocity = push;
        float maxSpeed = separationSpeed * BodyScale;
        if (velocity.magnitude > maxSpeed) velocity = velocity.normalized * maxSpeed;
        return velocity;
    }

    /// <summary>Axe du corps (segment de la capsule, en monde) et son rayon ; un point si pas de capsule.</summary>
    static void GetBodySegment(CreatureLocomotion who, out Vector3 a, out Vector3 b, out float radius)
    {
        CapsuleCollider c = who.body;
        if (c == null)
        {
            a = b = who.transform.position;
            radius = who.BodyRadius;
            return;
        }
        Transform t = c.transform;
        Vector3 s = t.lossyScale;
        s = new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
        Vector3 axis;
        float axisScale, radiusScale;
        switch (c.direction)
        {
            case 0: axis = Vector3.right; axisScale = s.x; radiusScale = Mathf.Max(s.y, s.z); break;
            case 1: axis = Vector3.up; axisScale = s.y; radiusScale = Mathf.Max(s.x, s.z); break;
            default: axis = Vector3.forward; axisScale = s.z; radiusScale = Mathf.Max(s.x, s.y); break;
        }
        radius = c.radius * radiusScale;
        float half = Mathf.Max(0f, c.height * axisScale * 0.5f - radius);
        Vector3 center = t.TransformPoint(c.center);
        Vector3 dir = t.TransformDirection(axis);
        a = center + dir * half;
        b = center - dir * half;
    }

    /// <summary>Points les plus proches de deux segments, vus de dessus (plan XZ). Renvoie des points sur les segments.</summary>
    static void ClosestPointsFlat(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2, out Vector3 c1, out Vector3 c2)
    {
        Vector2 P1 = new Vector2(p1.x, p1.z), P2 = new Vector2(p2.x, p2.z);
        Vector2 d1 = new Vector2(q1.x - p1.x, q1.z - p1.z), d2 = new Vector2(q2.x - p2.x, q2.z - p2.z);
        Vector2 r = P1 - P2;
        float a = Vector2.Dot(d1, d1), e = Vector2.Dot(d2, d2), f = Vector2.Dot(d2, r);
        float s, t;
        const float Eps = 1e-6f;
        if (a <= Eps && e <= Eps) { s = t = 0f; }
        else if (a <= Eps) { s = 0f; t = Mathf.Clamp01(f / e); }
        else
        {
            float c = Vector2.Dot(d1, r);
            if (e <= Eps) { t = 0f; s = Mathf.Clamp01(-c / a); }
            else
            {
                float b = Vector2.Dot(d1, d2);
                float denom = a * e - b * b;
                s = denom > Eps ? Mathf.Clamp01((b * f - c * e) / denom) : 0f;
                t = (b * s + f) / e;
                if (t < 0f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                else if (t > 1f) { t = 1f; s = Mathf.Clamp01((b - c) / a); }
            }
        }
        c1 = Vector3.Lerp(p1, q1, s);
        c2 = Vector3.Lerp(p2, q2, t);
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
            // Ni sur le dos d'une autre bete (BUG-20261218-110505), ni sur un PNJ, une fleche, un objet libre.
            if (hit.collider.GetComponentInParent<CreatureLocomotion>() != null || hit.collider.GetComponentInParent<NPC>() != null) continue;
            Rigidbody rb = hit.collider.attachedRigidbody;
            if (rb != null && !rb.isKinematic) continue;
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
