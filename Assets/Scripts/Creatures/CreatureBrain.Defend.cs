using UnityEngine;

/// <summary>
/// Defence of the big herbivores (<see cref="EcosystemSpeciesProfile.defence"/>): the adults stand their
/// ground instead of fleeing. Juveniles still flee (the normal Flee state).
///   - HerdStance (protoceratops): too slow to outrun a raptor, the herd faces the threat together,
///     displays, and bites what comes within reach of the beak.
///   - Charge (triceratops): threat display first (time for the intruder to back off), then a short
///     charge, horns first; back to the display after a blow or a run of <c>chargeDistance</c>.
///   - TailSwing (ankylosaurus): watches the threat; when it comes close, turns its back to it and
///     swings the tail club.
/// A blow is the creature bite path (<see cref="HuntTarget.OnBitten"/>): an animal takes the defender's
/// <c>biteDamage</c>, the player <see cref="PlayerVitals.BiteDamage"/> of the species.
/// </summary>
public partial class CreatureBrain
{
    [Header("Defence (big herbivores)")]
    [Tooltip("Seconds without any threat in range before the animal calms down.")]
    [SerializeField] float defendCalmDelay = 4f;
    [Tooltip("Seconds between two blows.")]
    [SerializeField] float defendBlowCooldown = 2.5f;
    [Tooltip("Charge speed, in multiples of the Run clip speed (the clip plays faster: no foot sliding).")]
    [SerializeField] float chargeSpeedMultiplier = 2f;

    HuntTarget defendTarget;
    Vector3 defendFrom;
    float defendLastSeen;
    float defendProvokedUntil;
    float defendDisplayTimer;
    float defendNextBlow;
    bool defendCharging;
    Vector3 defendChargeStart;
    bool defendBlowActive;
    bool defendBlowResolved;
    float defendBlowTimer;
    CapsuleCollider defendBody;

    /// <summary>Adult of a species that stands its ground (the young still flee).</summary>
    bool Defends => life != null && life.Defends;

    /// <summary>What the animal is standing up to (player or predator); null when only a direction is known.</summary>
    public HuntTarget DefendTarget => state == State.Defend ? defendTarget : null;

    EcosystemDefence DefenceStyle => life != null && life.IsBound ? life.Profile.defence : EcosystemDefence.None;

    /// <summary>A predator or the player within the defence radius: face it.</summary>
    bool TryDefend()
    {
        HuntTarget target;
        if (!Defends || !life.TryGetDefendTarget(out target)) return false;
        EnterDefend(target, target.Position, false);
        return true;
    }

    /// <summary>Stands up to <paramref name="target"/> (or only the direction of <paramref name="from"/>).</summary>
    void EnterDefend(HuntTarget target, Vector3 from, bool provoked)
    {
        bool fresh = state != State.Defend;
        if (target != null) defendTarget = target;
        defendFrom = target != null ? target.Position : from;
        defendLastSeen = Time.time;
        if (provoked) defendProvokedUntil = Time.time + ProvokeSeconds;
        if (!fresh) return;

        StopMeal();
        prey = null;
        if (target == null) defendTarget = null;
        SetState(State.Defend, provoked ? "blessee : fait front" : "fait front");
        float display = life.Profile.defendDisplaySeconds;
        defendDisplayTimer = provoked ? display * 0.5f : display;
        defendCharging = false;
        defendBlowActive = false;
        locomotion.Stop();
        life.SetDisplay(true);
        voice.Roar();
        life.AlertHerd(defendFrom); // the mates face it too (the young flee)
    }

    void UpdateDefend()
    {
        HuntTarget seen;
        if (life.TryGetDefendTarget(out seen))
        {
            if (defendTarget == null || !defendTarget.IsHuntable || seen == defendTarget
                || (seen.Position - transform.position).sqrMagnitude < (defendTarget.Position - transform.position).sqrMagnitude)
                defendTarget = seen;
            defendLastSeen = Time.time;
        }
        else if (Time.time < defendProvokedUntil && defendTarget != null && defendTarget.IsHuntable
                 && (defendTarget.Position - transform.position).sqrMagnitude < ProvokeRange * ProvokeRange)
        {
            defendLastSeen = Time.time; // wounded: keeps facing its shooter for a while
        }
        if (defendTarget != null && !defendTarget.IsHuntable) defendTarget = null;
        if (defendTarget != null) defendFrom = defendTarget.Position;

        if (defendBlowActive) { UpdateDefendBlow(); return; }
        if (Time.time - defendLastSeen > defendCalmDelay) { EndDefend(); return; }

        switch (DefenceStyle)
        {
            case EcosystemDefence.Charge: UpdateDefendCharge(); break;
            case EcosystemDefence.TailSwing: UpdateDefendTail(); break;
            default: UpdateDefendStance(); break;
        }
    }

    /// <summary>Herd stance: faces the threat, bites what comes within reach.</summary>
    void UpdateDefendStance()
    {
        locomotion.Face(defendFrom);
        if (defendTarget != null && Time.time >= defendNextBlow && DefendBlowReaches(defendTarget))
            StartDefendBlow();
    }

    /// <summary>Display, then a short charge horns first; display again after it.</summary>
    void UpdateDefendCharge()
    {
        if (!defendCharging)
        {
            locomotion.Face(defendFrom, chaseTurnMultiplier);
            defendDisplayTimer -= Time.deltaTime;
            if (defendDisplayTimer > 0f || defendTarget == null || Time.time < defendNextBlow) return;
            defendCharging = true;
            defendChargeStart = transform.position;
            locomotion.IgnoredObstacle = defendTarget.transform;
            voice.Roar();
            if (defendTarget.IsPlayer)
                CreatureEvents.Raise(this, defendTarget.transform, true, CreatureIncidentKind.Chased);
            return;
        }

        if (defendTarget == null || locomotion.IsStuck
            || (transform.position - defendChargeStart).magnitude > life.Profile.chargeDistance)
        {
            StopCharge();
            return;
        }
        if (DefendBlowReaches(defendTarget)) { StartDefendBlow(); return; }
        locomotion.MoveTo(defendTarget.Position, locomotion.RunSpeed * chargeSpeedMultiplier, 0.1f, chaseTurnMultiplier);
    }

    void StopCharge()
    {
        defendCharging = false;
        defendDisplayTimer = life.Profile.defendDisplaySeconds;
        locomotion.IgnoredObstacle = null;
        locomotion.ResetStuck();
        locomotion.Stop();
    }

    /// <summary>Watches the threat; close enough, turns its back to it and swings the club.</summary>
    void UpdateDefendTail()
    {
        Vector3 to = defendFrom - transform.position;
        to.y = 0f;
        bool close = defendTarget != null && to.magnitude <= TailReach + defendTarget.BodyRadius + 2f * BodyScale;
        if (!close)
        {
            locomotion.Face(defendFrom);
            return;
        }
        locomotion.Face(transform.position - to, chaseTurnMultiplier); // rear towards the threat
        if (Time.time >= defendNextBlow && DefendBlowReaches(defendTarget)) StartDefendBlow();
    }

    void StartDefendBlow()
    {
        defendBlowActive = true;
        defendBlowResolved = false;
        defendBlowTimer = 0f;
        locomotion.Stop();
        locomotion.PlayAttack();
        voice.PlayAttack();
    }

    void UpdateDefendBlow()
    {
        defendBlowTimer += Time.deltaTime;
        float clip = locomotion.AttackClipLength;
        if (!defendBlowResolved)
        {
            if (DefenceStyle != EcosystemDefence.TailSwing && defendTarget != null)
                locomotion.Face(defendTarget.Position, chaseTurnMultiplier);
            else
                locomotion.Stop();
            if (defendBlowTimer < clip * biteMoment) return;
            defendBlowResolved = true;
            CameraShake.GroundImpulse(transform.position, biteShakeStrength, 6f * BodyScale);
            if (defendTarget != null && defendTarget.IsHuntable && DefendBlowReaches(defendTarget))
            {
                bool hurt = defendTarget.OnBitten(this);
                if (hurt && defendTarget.IsPlayer)
                    CreatureEvents.Raise(this, defendTarget.transform, true, CreatureIncidentKind.Bitten);
                if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Creature))
                    Debug.Log($"[Creature] {name} frappe {(defendTarget.IsPlayer ? "le joueur" : defendTarget.name)}" + (hurt ? "" : " (sans effet)"));
            }
            return;
        }
        locomotion.Stop();
        if (defendBlowTimer < clip) return;
        defendBlowActive = false;
        defendNextBlow = Time.time + defendBlowCooldown;
        if (defendCharging) StopCharge();
    }

    /// <summary>Horns / beak: the bite zone ahead of the head. Tail club: behind or beside the hips.</summary>
    bool DefendBlowReaches(HuntTarget target)
    {
        if (target == null) return false;
        if (DefenceStyle != EcosystemDefence.TailSwing) return IsInBiteZone(target, life.Profile.defendReach);
        Vector3 to = target.Position - transform.position;
        to.y = 0f;
        if (to.magnitude > TailReach + target.BodyRadius) return false;
        Vector3 fwd = transform.forward;
        fwd.y = 0f;
        return Vector3.Dot(fwd.normalized, to.normalized) < 0.2f;
    }

    /// <summary>Distance from the body center to the end of the tail club (m, world).</summary>
    float TailReach
    {
        get
        {
            if (defendBody == null) defendBody = GetComponent<CapsuleCollider>();
            float half = defendBody != null ? defendBody.height * 0.5f * BodyScale : BodyScale;
            return half + life.Profile.defendReach * BodyScale;
        }
    }

    void EndDefend()
    {
        defendTarget = null;
        defendCharging = false;
        locomotion.IgnoredObstacle = null;
        EnterIdle(Random.Range(idleDuration.x, idleDuration.y) * 0.5f);
    }
}
