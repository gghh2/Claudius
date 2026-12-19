using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Moves an NPC on the ground (Rigidbody velocity, gravity kept) and owns the
/// movement priorities: dialogue freeze &gt; flight &gt; destination.
///
/// Destinations come from <see cref="NPCRoutine"/> (life cycle) through
/// <see cref="GoTo"/> (one point) or <see cref="GoAlong"/> (a route of waypoints,
/// e.g. along the paths). Without a routine (<see cref="AutoWander"/> true) the
/// NPC falls back to the old random wander around its centre.
/// <see cref="RoutineSuspended"/> hands the movement over to another component
/// (e.g. <see cref="TravellingMerchant"/> on the paths).
/// </summary>
public class NPCMovement : MonoBehaviour
{
    [Header("Movement Settings")]
    [Tooltip("Walking pace (m/s) used by the fallback wander")]
    public float moveSpeed = 1.3f;
    public float waitTimeMin = 2f;
    public float waitTimeMax = 5f;

    [Header("Movement Area")]
    public float movementRadius = 5f;
    public bool showMovementArea = true; // Pour visualiser la zone dans l'éditeur

    [Header("Debug")]
    [Tooltip("Affiche les gizmos de mouvement dans la scène")]
    public bool showGizmos = true;

    [Header("Obstacles")]
    [Tooltip("Layers that block the way (Default, Water... and other NPCs on Obstacles)")]
    public LayerMask obstacleMask = (1 << 0) | (1 << 3) | (1 << 6);

    const float ArrivalDistance = 0.4f;
    const float TurnRate = 8f;
    const float FacingMinSpeed = 0.3f;   // below this measured pace, face the wanted direction
    const float FeelerRadius = 0.25f;
    const float FeelerHeight = 0.9f;      // probe from the body's middle
    const float FeelerDistance = 1.2f;
    const float FeelerAngleStep = 30f;
    const int FeelerSteps = 4;            // up to 120 degrees each side
    const float StuckSeconds = 2f;        // no progress for this long = give up the destination
    const float MinProgress = 0.3f;
    const float WaypointReachedDistance = 1.5f; // intermediate waypoints of a route
    const int MaxWaypointSkips = 4;             // blocked on a waypoint: try the next ones first
    const float WaterProbeDistance = 1.2f;      // the ground this far ahead must be dry
    const float WaterCheckMargin = 2f;          // standing this high above the water: no check
    const int WalkableMask = (1 << 0) | (1 << 6);
    const float NavCornerReach = 0.6f;          // NavMesh corners: reached closer (no cutting through a doorframe)
    const int MaxNavReplans = 2;                // blocked on a NavMesh leg: new path from here, then give up

    private ObstacleFeelers feelers;
    const float CharacterWaitSeconds = 6f;   // waiting for a still player to step aside
    private float characterWaitStart = -1f;
    private float bestDistance;
    private float lastProgressTime;

    private Vector3 startPosition;
    private Vector3 targetPosition;
    private Vector3 lastFramePosition;
    private Vector3 travelled;          // horizontal ground velocity actually achieved (m/s)
    private readonly List<Vector3> route = new List<Vector3>();
    private int routeIndex;
    // NavMesh pilot (NPCNavPilot): the waypoints asked for (plan), and per route point whether it is a NavMesh
    // corner and which plan waypoint it leads to. Without the pilot, route = plan.
    private readonly List<Vector3> plan = new List<Vector3>();
    private readonly List<bool> navLeg = new List<bool>();
    private readonly List<int> planIndex = new List<int>();
    private int navReplans;
    private bool tripOpen;              // a walk is being measured (NavTripStats)
    private NavTripSystem tripSystem;
    private bool tripInPilotVolume;
    private float tripStartTime;
    private float tripMeters;
    private int waypointSkips;
    private float targetSpeed;
    private bool isMoving = false;
    private bool isStopped = false; // Quand en dialogue
    private bool isFleeing = false; // Fuite devant une creature (NPCThreatResponse)
    private Vector3 fleeDirection;
    private float fleeSpeed;
    private float waitTimer = 0f;
    private Rigidbody rb;
    private bool hasWanderCenter = false; // centre impose par SetWanderCenter avant Start

    /// <summary>
    /// Flanerie suspendue : un autre composant pilote le deplacement (ex.
    /// <see cref="TravellingMerchant"/> sur les sentiers). Le dialogue et la
    /// fuite restent geres ici.
    /// </summary>
    public bool RoutineSuspended { get; set; }

    /// <summary>Random wander when idle (off when an <see cref="NPCRoutine"/> drives the NPC).</summary>
    public bool AutoWander { get; set; } = true;

    /// <summary>Centre of the wander area (spawn point, or village of a halted merchant).</summary>
    public Vector3 WanderCenter => startPosition;

    /// <summary>A destination is being walked to (<see cref="GoTo"/> or fallback wander).</summary>
    public bool HasDestination => isMoving;

    /// <summary>The last destination was given up (blocked); reset by the next <see cref="GoTo"/>.</summary>
    public bool LastDestinationBlocked { get; private set; }

    /// <summary>Deplace le centre de la zone de flanerie (ex. le village ou le PNJ fait halte).</summary>
    public void SetWanderCenter(Vector3 center)
    {
        startPosition = center;
        hasWanderCenter = true;
        isMoving = false;
        waitTimer = Random.Range(waitTimeMin, waitTimeMax);
    }

    /// <summary>Final point of the current walk (the last waypoint of a route).</summary>
    public Vector3 Destination => plan.Count > 0 ? plan[plan.Count - 1] : targetPosition;

    /// <summary>Walks to <paramref name="target"/> at <paramref name="speed"/> m/s (horizontal arrival test).</summary>
    public void GoTo(Vector3 target, float speed)
    {
        plan.Clear();
        plan.Add(target);
        StartRoute(speed);
    }

    /// <summary>
    /// Walks through <paramref name="waypoints"/> in order at <paramref name="speed"/> m/s.
    /// A waypoint blocked for a while is skipped (up to <see cref="MaxWaypointSkips"/> in a row);
    /// only the last one must be reached exactly.
    /// </summary>
    public void GoAlong(IList<Vector3> waypoints, float speed)
    {
        plan.Clear();
        if (waypoints != null) plan.AddRange(waypoints);
        if (plan.Count == 0) { ClearDestination(); return; }
        StartRoute(speed);
    }

    void StartRoute(float speed)
    {
        EndTrip(NavTripOutcome.Interrupted);   // a new order cuts the walk under way
        NavTripSystem system = NPCNavPilot.Refine(transform.position, plan, route, navLeg, planIndex);
        routeIndex = 0;
        waypointSkips = 0;
        navReplans = 0;
        targetPosition = route[0];
        targetSpeed = speed;
        isMoving = true;
        LastDestinationBlocked = false;
        bestDistance = float.MaxValue;
        lastProgressTime = Time.time;
        BeginTrip(system);
    }

    /// <summary>
    /// New way from where the NPC stands through the plan waypoints from <paramref name="fromPlan"/> on (the walk
    /// and its measure go on).
    /// </summary>
    void Replan(int fromPlan)
    {
        if (fromPlan > 0) plan.RemoveRange(0, Mathf.Min(fromPlan, plan.Count - 1));
        NPCNavPilot.Refine(transform.position, plan, route, navLeg, planIndex);
        routeIndex = 0;
        targetPosition = route[0];
        bestDistance = float.MaxValue;
        lastProgressTime = Time.time;
    }

    bool OnNavLeg => routeIndex < navLeg.Count && navLeg[routeIndex];

    void BeginTrip(NavTripSystem system)
    {
        tripOpen = true;
        tripSystem = system;
        tripStartTime = Time.time;
        Vector3 end = Destination;
        tripMeters = WorldRouteGraph.FlatDistance(transform.position, end);
        tripInPilotVolume = NPCNavPilot.InPilotVolume(transform.position) && NPCNavPilot.InPilotVolume(end);
        if (system != NavTripSystem.Legacy && GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NAV] {name} : trajet {system} de {tripMeters:F0} m ({plan.Count} points demandés -> {route.Count} points).");
    }

    void EndTrip(NavTripOutcome outcome)
    {
        if (!tripOpen) return;
        tripOpen = false;
        NavTripStats.Record(tripSystem, tripInPilotVolume, outcome, Time.time - tripStartTime, tripMeters);
        if (tripSystem != NavTripSystem.Legacy && outcome == NavTripOutcome.Blocked
            && GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NAV] {name} : trajet {tripSystem} abandonné (bloqué) à {transform.position}.");
    }

    /// <summary>Next waypoint of the route; false on the last one.</summary>
    bool NextWaypoint()
    {
        if (routeIndex >= route.Count - 1) return false;
        routeIndex++;
        targetPosition = route[routeIndex];
        bestDistance = float.MaxValue;
        lastProgressTime = Time.time;
        return true;
    }

    /// <summary>
    /// Adds a point to pass through first, before the rest of the walk under way (the doorway out of a building:
    /// walks are straight lines). Nothing without a walk.
    /// </summary>
    public void PassThroughFirst(Vector3 point)
    {
        if (!isMoving || route.Count == 0) return;
        int k = planIndex[routeIndex];
        plan.Insert(k, point);
        Replan(k);
    }

    /// <summary>Stops where it stands.</summary>
    public void ClearDestination()
    {
        EndTrip(NavTripOutcome.Interrupted);
        isMoving = false;
        if (rb != null && !rb.isKinematic) rb.linearVelocity = new Vector3(0f, rb.linearVelocity.y, 0f);   // seated / lying poses freeze the body
    }

    /// <summary>True when <paramref name="point"/> is not under the water surface.</summary>
    public static bool IsDryPoint(Vector3 point)
    {
        const float MaxWaterDepth = 0.1f;
        return !WaterLevel.IsAvailable || !WaterLevel.Covers(point) || WaterLevel.Height - point.y < MaxWaterDepth;
    }

    void Start()
    {
        if (!hasWanderCenter) startPosition = transform.position;
        targetPosition = startPosition;

        rb = GetComponent<Rigidbody>();
        if (rb == null) rb = gameObject.AddComponent<Rigidbody>();

        rb.freezeRotation = true;
        rb.constraints = RigidbodyConstraints.FreezeRotation;
        rb.useGravity = true;
        // Low damping: the velocity set each frame is the speed actually travelled.
        rb.linearDamping = 0.5f;
        rb.interpolation = RigidbodyInterpolation.Interpolate;

        feelers = new ObstacleFeelers(transform, obstacleMask) { StillCharactersBlock = true };

        waitTimer = Random.Range(waitTimeMin, waitTimeMax);

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"{gameObject.name} - Position de départ : {startPosition}");
    }

    void Update()
    {
        if (rb == null) return;

        // Time-lapse (« Passer le temps »): nobody walks, the catch-up places everyone afterwards.
        if (TimeSkipDirector.IsLapsing)
        {
            EndTrip(NavTripOutcome.Discarded); // its time is the lapse's, not the walk's
            if (!rb.isKinematic) SetHorizontalVelocity(Vector3.zero); // sheltered NPCs are kinematic
            return;
        }
        MeasureTravel();

        // Ne bouge pas si en dialogue
        if (isStopped)
        {
            SetHorizontalVelocity(Vector3.zero);
            return;
        }

        // Fuite (pilotee par NPCThreatResponse) : prioritaire sur la routine.
        if (isFleeing)
        {
            Step(fleeDirection, fleeSpeed);
            return;
        }

        if (RoutineSuspended) return;

        if (isMoving)
        {
            MoveToTarget();
            return;
        }

        SetHorizontalVelocity(Vector3.zero);
        if (!AutoWander) return;

        waitTimer -= Time.deltaTime;
        if (waitTimer <= 0f) ChooseNewTarget();
    }

    void ChooseNewTarget()
    {
        Vector2 randomCircle = Random.insideUnitCircle * movementRadius;
        Vector3 randomPosition = startPosition + new Vector3(randomCircle.x, 0, randomCircle.y);

        if (IsDryPoint(randomPosition))
        {
            GoTo(randomPosition, moveSpeed);
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
                Debug.Log($"{gameObject.name} - Nouvelle cible : {targetPosition}");
        }
        else
        {
            waitTimer = 0.5f; // reessaie bientot
        }
    }

    void MoveToTarget()
    {
        // Horizontal only: the target's height (spawn point, terrain slope) is
        // never reached exactly, a 3D distance left NPCs "moving" in place.
        Vector3 toTarget = targetPosition - transform.position;
        toTarget.y = 0f;
        float distanceToTarget = toTarget.magnitude;

        bool lastWaypoint = routeIndex >= route.Count - 1;
        bool onNav = OnNavLeg;
        if (!lastWaypoint && distanceToTarget <= (onNav ? NavCornerReach : WaypointReachedDistance))
        {
            waypointSkips = 0;
            NextWaypoint();
            return;
        }

        if (distanceToTarget > ArrivalDistance)
        {
            // Progress watchdog: blocked for StuckSeconds = skip the waypoint (route), else
            // give up, the routine picks another goal.
            if (distanceToTarget < bestDistance - MinProgress)
            {
                bestDistance = distanceToTarget;
                lastProgressTime = Time.time;
            }
            else if (Time.time - lastProgressTime > StuckSeconds)
            {
                // NavMesh leg: a new path from here (around what blocks), never a skipped corner (through a wall).
                if (onNav && navReplans < MaxNavReplans)
                {
                    navReplans++;
                    NavTripStats.CountReplan();
                    if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
                        Debug.Log($"[NAV] {name} : bloqué sur le NavMesh à {transform.position}, nouveau chemin ({navReplans}/{MaxNavReplans}).");
                    Replan(planIndex[routeIndex]);
                    return;
                }
                if (!lastWaypoint && !onNav && waypointSkips < MaxWaypointSkips)
                {
                    waypointSkips++;
                    NextWaypoint();
                    return;
                }
                GiveUpDestination();
                return;
            }

            Vector3 desired = toTarget / distanceToTarget;
            Vector3 clear = feelers != null
                ? feelers.FindClearDirection(transform.position + Vector3.up * FeelerHeight, FeelerRadius, desired,
                                             FeelerDistance, FeelerAngleStep, FeelerSteps)
                : desired;
            if (clear == Vector3.zero && feelers != null && feelers.BlockedByStillCharacter)
            {
                // Un joueur ou un PNJ arrêté sur un passage étroit (gué, rampe, pont) : attendre qu'il s'écarte plutôt que
                // de renoncer ou de sauter des points. Passé le délai, on passe comme avant (le joueur n'est pas un mur).
                if (characterWaitStart < 0f) characterWaitStart = Time.time;
                if (Time.time - characterWaitStart < CharacterWaitSeconds)
                {
                    SetHorizontalVelocity(Vector3.zero);
                    lastProgressTime = Time.time;   // pas de « bloqué » pour le chien de garde
                    return;
                }
                clear = onNav ? desired : AvoidWater(desired);
            }
            else if (clear != Vector3.zero) characterWaitStart = -1f;
            if (onNav)
            {
                // The NavMesh already keeps clear of walls, water and edges: the feelers only steer around
                // what moves (an NPC), and never off the mesh. Nothing clear: push on, the watchdog decides.
                if (clear == Vector3.zero || (clear != desired && !NPCNavPilot.IsStepOnMesh(transform.position, clear)))
                    clear = desired;
            }
            else
            {
                if (clear != Vector3.zero) clear = AvoidWater(clear);
                if (clear == Vector3.zero)
                {
                    GiveUpDestination();
                    return;
                }
            }
            Step(clear, targetSpeed);
            return;
        }

        isMoving = false;
        EndTrip(NavTripOutcome.Arrived);
        SetHorizontalVelocity(Vector3.zero);
        waitTimer = Random.Range(waitTimeMin, waitTimeMax);

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"{gameObject.name} - Arrivé à destination, attente de {waitTimer:F1}s");
    }

    /// <summary>
    /// Keeps a dry NPC out of the water: the feelers only see colliders, so a detour could
    /// lead into a lake. Turns up to 90 degrees each side toward dry ground; zero if none.
    /// Only near the water, and never blocks an NPC already wet (it must get out).
    /// </summary>
    Vector3 AvoidWater(Vector3 direction)
    {
        if (!WaterLevel.IsAvailable) return direction;
        Vector3 pos = transform.position;
        if (pos.y > WaterLevel.Height + WaterCheckMargin || !IsDryPoint(pos)) return direction;
        if (IsDryAhead(pos, direction)) return direction;
        for (int i = 1; i <= 3; i++)
        {
            foreach (float sign in new[] { 1f, -1f })
            {
                Vector3 d = Quaternion.Euler(0f, sign * i * 30f, 0f) * direction;
                if (IsDryAhead(pos, d) && (feelers == null || feelers.IsDirectionClear(pos + Vector3.up * FeelerHeight,
                                                                   FeelerRadius, d, FeelerDistance)))
                    return d;
            }
        }
        return Vector3.zero;
    }

    static bool IsDryAhead(Vector3 pos, Vector3 direction)
    {
        Vector3 p = pos + direction * WaterProbeDistance;
        RaycastHit hit;
        p.y = Physics.Raycast(new Vector3(p.x, pos.y + 2f, p.z), Vector3.down, out hit, 10f, WalkableMask,
                              QueryTriggerInteraction.Ignore)
            ? hit.point.y
            : WorldRouteGraph.GroundHeight(p, pos.y);
        return IsDryPoint(p);
    }

    void GiveUpDestination()
    {
        EndTrip(NavTripOutcome.Blocked);
        isMoving = false;
        LastDestinationBlocked = true;
        SetHorizontalVelocity(Vector3.zero);
        waitTimer = Random.Range(0.5f, 1.5f);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {gameObject.name} : destination bloquee, abandon.");
    }

    /// <summary>Avance dans <paramref name="direction"/> (horizontale) et s'oriente progressivement.</summary>
    void Step(Vector3 direction, float speed)
    {
        // Velocity only (MovePosition on top of it doubled the pace). The
        // vertical component is kept so gravity keeps the NPC on slopes.
        SetHorizontalVelocity(direction * speed);

        // Face where the body actually goes: sliding along a low wall or a rock (below the
        // feelers) used to move it sideways while it faced the wanted direction (crab walk).
        Vector3 facing = travelled.magnitude >= Mathf.Max(FacingMinSpeed, speed * 0.5f) ? travelled : direction;
        facing.y = 0f;
        if (facing.sqrMagnitude > 0.0001f)
        {
            // Through the body: a transform rotation written on an interpolated Rigidbody is
            // overwritten by the interpolation, the turn lagged behind the walk.
            Quaternion target = Quaternion.LookRotation(facing.normalized);
            rb.MoveRotation(Quaternion.Slerp(rb.rotation, target, 1f - Mathf.Exp(-TurnRate * Time.deltaTime)));
        }
    }

    /// <summary>Horizontal velocity actually travelled since the last frame.</summary>
    void MeasureTravel()
    {
        Vector3 pos = transform.position;
        float dt = Time.deltaTime;
        if (dt > 0f)
        {
            Vector3 delta = pos - lastFramePosition;
            delta.y = 0f;
            // A teleport (load, merchant skip) is not a walk.
            travelled = delta.sqrMagnitude < 25f ? delta / dt : Vector3.zero;
        }
        lastFramePosition = pos;
    }

    void SetHorizontalVelocity(Vector3 horizontal)
    {
        if (rb.isKinematic) return; // sheltered or posed (seated / lying at the vigil): held by the routine
        rb.linearVelocity = new Vector3(horizontal.x, rb.linearVelocity.y, horizontal.z);
    }

    // Méthodes publiques pour contrôler le mouvement

    /// <summary>En dialogue (mouvement fige par <see cref="StopMovement"/>) ?</summary>
    public bool IsInDialogue => isStopped;
    /// <summary>En train de fuir (voir <see cref="Flee"/>) ?</summary>
    public bool IsFleeing => isFleeing;

    /// <summary>
    /// Court dans <paramref name="direction"/> a <paramref name="speed"/> m/s
    /// jusqu'a <see cref="StopFleeing"/> (la direction peut etre mise a jour a
    /// chaque appel). Sans effet pendant un dialogue.
    /// </summary>
    public void Flee(Vector3 direction, float speed)
    {
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.0001f) return;
        EndTrip(NavTripOutcome.Interrupted);
        isFleeing = true;
        fleeDirection = direction.normalized;
        fleeSpeed = speed;
    }

    /// <summary>Fin de la fuite : reprend la routine (retour vers sa zone) apres une courte pause.</summary>
    public void StopFleeing()
    {
        if (!isFleeing) return;
        isFleeing = false;
        isMoving = false;
        waitTimer = Random.Range(0.5f, 1.5f);
        if (rb != null) SetHorizontalVelocity(Vector3.zero);
    }

    public void StopMovement()
    {
        isStopped = true;
        EndTrip(NavTripOutcome.Interrupted);
        if (rb != null) SetHorizontalVelocity(Vector3.zero);

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"{gameObject.name} - Mouvement arrêté (dialogue)");
    }

    public void ResumeMovement()
    {
        isStopped = false;
        isFleeing = false;
        isMoving = false;
        waitTimer = Random.Range(0.5f, 2f); // Reprend bientôt

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"{gameObject.name} - Mouvement repris");
    }

    // Pour visualiser la zone de mouvement dans l'éditeur
    void OnDrawGizmosSelected()
    {
        if (!showGizmos || !showMovementArea) return;

        Vector3 center = Application.isPlaying ? startPosition : transform.position;
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(center, movementRadius);
        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(center, 0.2f);

        if (Application.isPlaying && isMoving)
        {
            Gizmos.color = Color.green;
            Gizmos.DrawWireSphere(targetPosition, 0.3f);
            for (int i = routeIndex; i < route.Count - 1; i++) Gizmos.DrawLine(route[i], route[i + 1]);
        }
    }
}
