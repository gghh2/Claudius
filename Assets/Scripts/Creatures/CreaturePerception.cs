using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Sens d'une creature : quelle proie (<see cref="HuntTarget"/> : joueur ou
/// PNJ) voit-elle ?
///
/// Une cible est vue si elle est a portee de vue, dans le cone de vision (ou
/// tout pres : odorat / ouie, dans toutes les directions) ET si aucune ligne de
/// vue n'est coupee par le decor (terrain, rochers, batiments). Se cacher
/// derriere un obstacle fait donc perdre la trace.
///
/// Choix de la cible : la plus haute <see cref="HuntTarget.Priority"/> (le
/// joueur passe avant les PNJ), puis la plus proche. La cible courante est
/// conservee tant qu'elle reste visible (pas de va-et-vient entre deux PNJ) ;
/// seule une cible de priorite superieure la remplace.
///
/// Evalue quelques fois par seconde seulement (pas a chaque frame), avec un
/// decalage aleatoire entre creatures ; parcourt le registre
/// <see cref="HuntTarget.Active"/> (pas de recherche dans la scene). Les tests
/// les moins chers (distance, cone) passent avant le rayon de ligne de vue.
/// Memorise la derniere position connue de la cible.
/// </summary>
public class CreaturePerception : MonoBehaviour
{
    [Tooltip("Point de vue (os de la tete). Trouve par nom (\"Head\") si vide.")]
    [SerializeField] Transform eye;
    [Tooltip("Distance de vue (m, monde).")]
    [SerializeField] float viewDistance = 20f;
    [Tooltip("Angle total du cone de vision (degres), centre sur l'avant du corps.")]
    [Range(10f, 360f)] [SerializeField] float fieldOfView = 140f;
    [Tooltip("Rayon (m, monde) dans lequel une cible est sentie meme hors du cone (odorat, ouie). La ligne de vue reste requise.")]
    [SerializeField] float awarenessRadius = 5f;
    [Tooltip("Intervalle (s) entre deux evaluations de la vue.")]
    [SerializeField] float checkInterval = 0.2f;
    [Tooltip("Couches qui coupent la ligne de vue (terrain, rochers, batiments).")]
    [SerializeField] LayerMask obstacleMask = (1 << 0) | (1 << 3) | (1 << 6);

    readonly RaycastHit[] losHits = new RaycastHit[16];
    readonly List<HuntTarget> ignoredTargets = new List<HuntTarget>();
    readonly List<float> ignoredUntil = new List<float>();

    float nextCheckTime;
    float lastSeenTime = float.NegativeInfinity;
    HuntTarget provoker;
    float provokedUntil;
    float provokedRange;

    /// <summary>
    /// Ne percoit que le joueur (creature decorative). Regle par
    /// <see cref="CreatureBrain"/> : seules les chasseuses s'interessent aux PNJ.
    /// </summary>
    public bool PlayerOnly { get; set; }
    /// <summary>
    /// Filtre des cibles interessantes (regle par <see cref="CreatureBrain"/> :
    /// joueur, PNJ si chasseuse, proies de son regime si affamee). Remplace
    /// <see cref="PlayerOnly"/> quand il est defini.
    /// </summary>
    public System.Func<HuntTarget, bool> TargetFilter { get; set; }
    /// <summary>Cible suivie (vue maintenant, ou derniere vue). Null si aucune.</summary>
    public HuntTarget Target { get; private set; }
    /// <summary>La cible est-elle visible (resultat de la derniere evaluation) ?</summary>
    public bool CanSeeTarget { get; private set; }
    public bool HasLastKnownPosition { get; private set; }
    public Vector3 LastKnownPosition { get; private set; }
    public float TimeSinceSeen => Time.time - lastSeenTime;
    public float ViewDistance => viewDistance;
    public Vector3 EyePosition =>
        eye != null ? eye.position : transform.position + Vector3.up * (1.5f * CreatureRig.BodyScale(transform));

    void Awake()
    {
        if (eye == null) eye = CreatureRig.FindBone(transform, "Head");
    }

    void Start()
    {
        // Decalage : toutes les creatures ne lancent pas leurs rayons la meme frame.
        nextCheckTime = Time.time + Random.Range(0f, checkInterval);
    }

    void Update()
    {
        if (TimeSkipDirector.IsLapsing) return; // time-lapse: nothing is noticed
        if (Time.time < nextCheckTime) return;
        nextCheckTime = Time.time + checkInterval;

        PurgeExpiredIgnores();
        Evaluate();
    }

    // ===== API =====

    /// <summary>Oublie la cible et sa derniere position connue (abandon de la traque).</summary>
    public void Forget()
    {
        Target = null;
        CanSeeTarget = false;
        HasLastKnownPosition = false;
    }

    /// <summary>
    /// Ignore <paramref name="target"/> pendant <paramref name="seconds"/> s
    /// (la creature vient d'abandonner cette proie : pas de poursuite en boucle).
    /// </summary>
    public void IgnoreTarget(HuntTarget target, float seconds)
    {
        if (target == null || seconds <= 0f) return;
        float until = Time.time + seconds;
        int index = ignoredTargets.IndexOf(target);
        if (index >= 0) { ignoredUntil[index] = until; return; }
        ignoredTargets.Add(target);
        ignoredUntil.Add(until);
    }

    /// <summary>
    /// Hurt by <paramref name="attacker"/> (shot, arrow, blade): for <paramref name="seconds"/> s
    /// the animal knows where it is, whatever its cone of vision and the obstacles, up to
    /// <paramref name="range"/> m. It becomes the current target at once.
    /// </summary>
    public void Provoke(HuntTarget attacker, float seconds, float range)
    {
        if (attacker == null) return;
        int index = ignoredTargets.IndexOf(attacker);
        if (index >= 0) { ignoredTargets.RemoveAt(index); ignoredUntil.RemoveAt(index); }
        provoker = attacker;
        provokedUntil = Time.time + seconds;
        provokedRange = range;
        Target = attacker;
        CanSeeTarget = true;
        lastSeenTime = Time.time;
        LastKnownPosition = attacker.Position;
        HasLastKnownPosition = true;
    }

    bool IsProvokedBy(HuntTarget t) => t != null && t == provoker && Time.time < provokedUntil;

    // ===== Evaluation =====

    void Evaluate()
    {
        Vector3 eyePos = EyePosition;
        HuntTarget best = null;
        int bestPriority = int.MinValue;
        float bestDistSq = float.MaxValue;

        // La cible courante d'abord : a priorite egale, elle reste prioritaire.
        HuntTarget current = Target;
        if (IsCandidate(current))
        {
            float d = SqrDistance(eyePos, current);
            if (CanSee(eyePos, current, d))
            {
                best = current;
                bestPriority = current.Priority;
                bestDistSq = d;
            }
        }

        IReadOnlyList<HuntTarget> targets = HuntTarget.Active;
        for (int i = 0; i < targets.Count; i++)
        {
            HuntTarget t = targets[i];
            if (t == current || !IsCandidate(t)) continue;

            int priority = t.Priority;
            if (priority < bestPriority) continue;
            float d = SqrDistance(eyePos, t);
            // A priorite egale : la plus proche, sauf si c'est la cible courante qui tient.
            if (priority == bestPriority && (best == current || d >= bestDistSq)) continue;
            if (!CanSee(eyePos, t, d)) continue;

            best = t;
            bestPriority = priority;
            bestDistSq = d;
        }

        if (best != null)
        {
            Target = best;
            CanSeeTarget = true;
            lastSeenTime = Time.time;
            LastKnownPosition = best.Position;
            HasLastKnownPosition = true;
            return;
        }

        CanSeeTarget = false;
        // Cible devenue inaccessible (navette, respawn, ignoree, detruite) : oubliee.
        // Sinon on la garde, avec sa derniere position connue (recherche).
        if (current != null && !IsCandidate(current)) Forget();
    }

    bool IsCandidate(HuntTarget t)
    {
        return t != null && t.isActiveAndEnabled
            && t.transform != transform
            && (TargetFilter != null ? TargetFilter(t) : (!PlayerOnly || t.IsPlayer))
            && t.IsHuntable
            && !IsIgnored(t);
    }

    static float SqrDistance(Vector3 eyePos, HuntTarget t) => (t.AimPoint - eyePos).sqrMagnitude;

    bool CanSee(Vector3 eyePos, HuntTarget t, float sqrDistance)
    {
        // Just hurt by it: knows where it is (wound, noise), within a long range.
        if (IsProvokedBy(t)) return sqrDistance <= provokedRange * provokedRange;
        // Une cible discrete (joueur en mode furtif) n'est reperee que de plus pres.
        float scale = t.DetectionScale;
        float view = viewDistance * scale;
        float awareness = awarenessRadius * scale;
        if (sqrDistance > view * view || sqrDistance < 0.000001f) return false;

        Vector3 toTarget = t.AimPoint - eyePos;
        if (sqrDistance > awareness * awareness && !IsInsideCone(toTarget)) return false;

        float distance = Mathf.Sqrt(sqrDistance);
        return HasLineOfSight(eyePos, toTarget / distance, distance, t.transform);
    }

    bool IsInsideCone(Vector3 toTarget)
    {
        Vector3 flat = toTarget;
        flat.y = 0f;
        if (flat.sqrMagnitude < 0.0001f) return true; // juste au-dessus / en dessous
        return Vector3.Angle(transform.forward, flat) <= fieldOfView * 0.5f;
    }

    bool HasLineOfSight(Vector3 origin, Vector3 direction, float distance, Transform target)
    {
        int count = Physics.RaycastNonAlloc(origin, direction, losHits, distance, obstacleMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Collider col = losHits[i].collider;
            if (col.transform.IsChildOf(transform)) continue;                 // son propre corps
            if (col.transform.IsChildOf(target)) continue;                    // la cible
            if (col.GetComponentInParent<CreatureBrain>() != null) continue;  // un congenere ne cache pas
            return false;
        }
        return true;
    }

    bool IsIgnored(HuntTarget t)
    {
        int index = ignoredTargets.IndexOf(t);
        return index >= 0 && Time.time < ignoredUntil[index];
    }

    void PurgeExpiredIgnores()
    {
        for (int i = ignoredTargets.Count - 1; i >= 0; i--)
        {
            if (ignoredTargets[i] != null && Time.time < ignoredUntil[i]) continue;
            ignoredTargets.RemoveAt(i);
            ignoredUntil.RemoveAt(i);
        }
    }

    // ===== Gizmos =====

    void OnDrawGizmosSelected()
    {
        Vector3 eyePos = EyePosition;

        // Cone de vision.
        Gizmos.color = new Color(1f, 0.85f, 0.2f, 0.7f);
        Vector3 forward = transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
        forward.Normalize();
        float half = Mathf.Min(fieldOfView, 359f) * 0.5f;
        const int segments = 16;
        Vector3 previous = eyePos + Quaternion.AngleAxis(-half, Vector3.up) * forward * viewDistance;
        Gizmos.DrawLine(eyePos, previous);
        for (int i = 1; i <= segments; i++)
        {
            float angle = Mathf.Lerp(-half, half, i / (float)segments);
            Vector3 point = eyePos + Quaternion.AngleAxis(angle, Vector3.up) * forward * viewDistance;
            Gizmos.DrawLine(previous, point);
            previous = point;
        }
        Gizmos.DrawLine(eyePos, previous);

        // Rayon d'odorat / ouie (360 degres).
        Gizmos.color = new Color(1f, 0.5f, 0.1f, 0.6f);
        Gizmos.DrawWireSphere(eyePos, awarenessRadius);

        if (!Application.isPlaying) return;

        // Ligne de vue vers la cible : verte = vue, rouge = perdue de vue.
        if (Target != null)
        {
            Gizmos.color = CanSeeTarget ? Color.green : Color.red;
            Gizmos.DrawLine(eyePos, Target.AimPoint);
        }

        // Derniere position connue.
        if (HasLastKnownPosition)
        {
            Gizmos.color = Color.magenta;
            Gizmos.DrawWireSphere(LastKnownPosition, 0.6f);
            Gizmos.DrawLine(LastKnownPosition, LastKnownPosition + Vector3.up * 3f);
        }
    }
}
