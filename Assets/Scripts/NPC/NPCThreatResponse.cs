using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Un PNJ qui voit une creature chasseuse (ou la sent tout pres, ou se fait
/// poursuivre) detale dans la direction opposee, plus vite qu'il ne marche, en
/// contournant les obstacles (<see cref="ObstacleFeelers"/>). Une fois a
/// l'abri depuis <see cref="calmDownTime"/> s, il reprend sa routine
/// (<see cref="NPCMovement"/> le ramene vers sa zone).
///
/// Les chasseuses sont lues dans le registre <see cref="CreatureBrain.Active"/>
/// (pas de recherche dans la scene). Evalue quelques fois par seconde, decale
/// entre PNJ ; un rayon de ligne de vue seulement pour les creatures proches.
/// Rien pendant un dialogue (le PNJ est fige, le jeu en pause).
///
/// Present sur NPC_Template ; ajoute par <see cref="NPC"/> s'il manque.
/// </summary>
[RequireComponent(typeof(NPCMovement))]
public class NPCThreatResponse : MonoBehaviour
{
    [Header("Detection")]
    [Tooltip("Distance (m) a laquelle le PNJ remarque une creature chasseuse (ligne de vue requise).")]
    [SerializeField] float detectionRadius = 14f;
    [Tooltip("Distance (m) a laquelle le PNJ panique meme sans la voir (bruit, odeur).")]
    [SerializeField] float panicRadius = 5f;
    [Tooltip("Intervalle (s) entre deux evaluations.")]
    [SerializeField] float checkInterval = 0.25f;
    [Tooltip("Couches qui coupent la vue et bloquent la fuite (terrain, rochers, batiments).")]
    [SerializeField] LayerMask obstacleMask = (1 << 0) | (1 << 3) | (1 << 6);

    [Header("Fuite")]
    [Tooltip("Vitesse de fuite = vitesse de marche (NPCMovement.moveSpeed) x ce facteur.")]
    [SerializeField] float fleeSpeedMultiplier = 2f;
    [Tooltip("Temps (s) sans menace avant de reprendre la routine.")]
    [SerializeField] float calmDownTime = 3f;
    [Tooltip("Distance (m) sondee devant le PNJ pour contourner les obstacles.")]
    [SerializeField] float lookAhead = 2.5f;
    [Tooltip("Ecart (degres) entre deux directions de contournement essayees.")]
    [SerializeField] float avoidanceAngleStep = 30f;
    [Tooltip("Nombre de directions essayees de chaque cote (30 x 5 = jusqu'a 150 degres).")]
    [SerializeField] int avoidanceSteps = 5;

    readonly RaycastHit[] losHits = new RaycastHit[8];

    NPCMovement movement;
    HuntTarget selfTarget;
    Collider body;
    ObstacleFeelers feelers;

    float nextCheckTime;
    float lastThreatTime = float.NegativeInfinity;
    Vector3 threatPosition;

    public bool IsFleeing => movement != null && movement.IsFleeing && !Defending;

    /// <summary>
    /// Fighting a beast for the hamlet (<see cref="NPCDefender"/> drives the body): no flight from it,
    /// and a bite makes it step back instead of running away.
    /// </summary>
    public bool Defending { get; set; }

    Vector3 Center => body != null ? body.bounds.center : transform.position + Vector3.up * 0.5f;

    void Awake()
    {
        movement = GetComponent<NPCMovement>();
        body = NPCHuntTarget.FindSolidCollider(transform);
        feelers = new ObstacleFeelers(transform, obstacleMask);
    }

    void Start()
    {
        // Dans Start : NPC.Awake peut ajouter NPCHuntTarget apres ce composant.
        selfTarget = GetComponent<HuntTarget>();
        // Decalage : les PNJ n'evaluent pas tous la meme frame.
        nextCheckTime = Time.time + Random.Range(0f, checkInterval);
    }

    void Update()
    {
        if (TimeSkipDirector.IsLapsing) return; // time-lapse: no flight starts
        if (Time.time < nextCheckTime) return;
        nextCheckTime = Time.time + checkInterval;
        if (movement.IsInDialogue) return;
        if (Defending) { lastThreatTime = float.NegativeInfinity; return; }

        if (FindThreat(out Vector3 threat, out CreatureBrain threatCreature))
        {
            threatPosition = threat;
            lastThreatTime = Time.time;
            // Debut de fuite : un incident (la memoire du PNJ fusionne les repetitions).
            if (!movement.IsFleeing)
                CreatureEvents.Raise(threatCreature, transform, false, CreatureIncidentKind.Spotted);
        }

        if (Time.time - lastThreatTime <= calmDownTime) Flee();
        else if (movement.IsFleeing) CalmDown();
    }

    /// <summary>Fuite immediate loin de <paramref name="from"/> (ex. mordu par une creature).</summary>
    public void Scare(Vector3 from)
    {
        if (Defending)
        {
            NPCDefender defender = GetComponent<NPCDefender>();
            if (defender != null && defender.enabled) { defender.OnBitten(from); return; }
            Defending = false;
        }
        threatPosition = from;
        lastThreatTime = Time.time;
        if (!movement.IsInDialogue) Flee();
    }

    /// <summary>Creature chasseuse la plus proche qui menace ce PNJ (vue, tout pres, ou qui le poursuit).</summary>
    bool FindThreat(out Vector3 position, out CreatureBrain threatCreature)
    {
        position = Vector3.zero;
        threatCreature = null;
        Vector3 center = Center;
        float bestSq = float.MaxValue;
        float detectSq = detectionRadius * detectionRadius;
        float panicSq = panicRadius * panicRadius;

        IReadOnlyList<CreatureBrain> creatures = CreatureBrain.Active;
        for (int i = 0; i < creatures.Count; i++)
        {
            CreatureBrain creature = creatures[i];
            if (creature == null || !creature.IsThreat) continue;

            Vector3 creaturePos = creature.transform.position;
            float sq = (creaturePos - center).sqrMagnitude;
            if (sq >= bestSq) continue;

            bool threatening =
                sq <= panicSq
                || (creature.IsPursuing(selfTarget) && sq <= detectSq * 4f) // elle me fonce dessus
                || (sq <= detectSq && CanSee(center, creature));
            if (!threatening) continue;

            bestSq = sq;
            position = creaturePos;
            threatCreature = creature;
        }
        return bestSq < float.MaxValue;
    }

    bool CanSee(Vector3 origin, CreatureBrain creature)
    {
        Vector3 toEye = creature.EyePosition - origin;
        float distance = toEye.magnitude;
        if (distance < 0.001f) return true;

        int count = Physics.RaycastNonAlloc(origin, toEye / distance, losHits, distance, obstacleMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Transform t = losHits[i].collider.transform;
            if (t.IsChildOf(transform) || t.IsChildOf(creature.transform)) continue;
            if (t.GetComponentInParent<HuntTarget>() != null) continue; // un autre PNJ / le joueur ne cache pas
            return false;
        }
        return true;
    }

    void Flee()
    {
        Vector3 away = Center - threatPosition;
        away.y = 0f;
        away = away.sqrMagnitude > 0.0001f ? away.normalized : transform.forward;

        // Recree a la demande : ObstacleFeelers n'est pas serialisable, donc une recompilation
        // en Play (« Recompile And Continue Playing ») le remet a null sans rappeler Awake.
        feelers ??= new ObstacleFeelers(transform, obstacleMask);
        feelers.ObstacleMask = obstacleMask;
        float radius = BodyRadius;
        Vector3 direction = feelers.FindClearDirection(Center, radius, away, lookAhead + radius,
            avoidanceAngleStep, avoidanceSteps);
        if (direction == Vector3.zero) direction = away; // tout bouche : tant pis, on pousse

        if (!movement.IsFleeing && GlobalDebugManager.IsDebugEnabled(DebugSystem.Creature))
            Debug.Log($"[Creature] PNJ {name} fuit une creature !");
        movement.Flee(direction, movement.moveSpeed * fleeSpeedMultiplier);
    }

    void CalmDown()
    {
        movement.StopFleeing();
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Creature))
            Debug.Log($"[Creature] PNJ {name} se calme et reprend sa routine.");
    }

    float BodyRadius
    {
        get
        {
            if (body == null) return 0.4f;
            Vector3 e = body.bounds.extents;
            return Mathf.Max(0.1f, Mathf.Min(e.x, e.z) * 0.8f);
        }
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.2f, 0.6f, 1f, 0.5f);
        Gizmos.DrawWireSphere(transform.position, detectionRadius);
        Gizmos.color = new Color(1f, 0.3f, 0.3f, 0.5f);
        Gizmos.DrawWireSphere(transform.position, panicRadius);
        if (Application.isPlaying && IsFleeing)
        {
            Gizmos.color = Color.cyan;
            Gizmos.DrawLine(Center, threatPosition);
        }
    }
}
