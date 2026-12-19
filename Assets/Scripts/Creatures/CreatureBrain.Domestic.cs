using UnityEngine;

/// <summary>
/// Hamlet beast (<see cref="DomesticAnimal"/>): while someone leads it (<see cref="FollowLeader"/>), it walks
/// a couple of metres behind them at their pace (the Walk clip plays faster, as for a charge) and waits
/// facing them when they stop. Fear, a blow or a flight take over as usual; the lead is kept and resumes
/// once the animal is calm again. Released, it walks back home (its pen).
/// Ridden (<see cref="SetRider"/>, DomesticAnimal.Ride.cs): it goes where its rider steers it
/// (<see cref="SetRideIntent"/>), at the walk or the trot; a blow or a scare still takes over (it bolts, the rider
/// is thrown off by DomesticAnimal). The rider also leads it: once off the saddle, it follows him.
/// </summary>
public partial class CreatureBrain
{
    /// <summary>Distance (m, at scale 1) kept behind the leader.</summary>
    const float FollowGap = 2.2f;
    /// <summary>Fastest follow pace, in clip speed (the Run clip speeds up beyond its own speed).</summary>
    const float MaxFollowClipSpeed = 2.4f;

    Transform leader;
    Vector3 leaderLastPosition;
    float leaderSpeed;

    Transform rider;
    Vector3 rideHeading;
    float rideClipSpeed;
    float rideGait = -1f;
    float rideTurn = 1f;

    /// <summary>A hamlet beast (bound to a domestic profile).</summary>
    bool IsDomestic => life != null && life.IsDomestic;

    /// <summary>Who leads it now (null: free in its pen).</summary>
    public Transform Leader => leader;

    /// <summary>Who rides it now (null: nobody).</summary>
    public Transform Rider => rider;

    /// <summary>
    /// <paramref name="who"/> sits on it (null: gets off). The rider leads it too: off the saddle, it follows him
    /// (released with <see cref="FollowLeader"/>(null)).
    /// </summary>
    public void SetRider(Transform who)
    {
        if (who == rider) return;
        rider = who;
        rideClipSpeed = 0f;
        rideGait = -1f;
        if (who == null) return;
        leader = who;
        leaderSpeed = 0f;
        leaderLastPosition = who.position;
        StopMeal();
        SetHeadDown(false);
        locomotion.Stop();
        SetState(State.Idle, "montée");
    }

    /// <summary>
    /// The rider's intent: <paramref name="heading"/> (horizontal, zero: halt), at the clip speed
    /// <paramref name="clipSpeed"/>, showing the gait <paramref name="gaitClipSpeed"/> (CreatureLocomotion.Drive).
    /// </summary>
    public void SetRideIntent(Vector3 heading, float clipSpeed, float gaitClipSpeed, float turnMult)
    {
        rideHeading = heading;
        rideClipSpeed = clipSpeed;
        rideGait = gaitClipSpeed;
        rideTurn = turnMult;
    }

    /// <summary>
    /// Follows <paramref name="who"/> (an NPC, a player) until released (<paramref name="who"/> = null):
    /// then it walks back to its home point.
    /// </summary>
    public void FollowLeader(Transform who)
    {
        if (who == leader) return;
        bool released = leader != null && who == null;
        leader = who;
        leaderSpeed = 0f;
        if (who != null) leaderLastPosition = who.position;
        if (released && isActiveAndEnabled && IsCalm()) EnterReturnHome("relachee");
    }

    bool IsCalm() => state == State.Idle || state == State.Roam || state == State.ReturnHome;

    /// <summary>Led: walks behind the leader. True when it handled the frame.</summary>
    bool UpdateLed()
    {
        if (rider != null) return UpdateRidden();
        if (leader == null) return false;
        if (!leader.gameObject.activeInHierarchy) { FollowLeader(null); return false; }
        if (!IsCalm()) return false;   // fleeing a blow: the lead resumes afterwards

        float dt = Time.deltaTime;
        Vector3 lead = leader.position;
        Vector3 moved = lead - leaderLastPosition;
        moved.y = 0f;
        leaderLastPosition = lead;
        leaderSpeed = Mathf.Lerp(leaderSpeed, moved.magnitude / Mathf.Max(dt, 1e-4f), 1f - Mathf.Exp(-3f * dt));

        float gap = FollowGap * Mathf.Max(1f, BodyScale);
        Vector3 to = lead - transform.position;
        to.y = 0f;
        float distance = to.magnitude;
        if (distance <= gap + 0.4f)
        {
            locomotion.Stop();
            locomotion.Face(lead, 0.5f);
            if (state != State.Idle) SetState(State.Idle, "attend son meneur");
            stateTimer = 1f;
            return true;
        }
        // Catches up a little faster when it lags behind.
        float catchUp = distance > gap * 3f ? 1.3f : 1f;
        float clip = Mathf.Clamp(leaderSpeed * catchUp / Mathf.Max(0.01f, BodyScale), locomotion.WalkSpeed, MaxFollowClipSpeed);
        Vector3 behind = lead - to.normalized * gap;
        if (locomotion.IsStuck) locomotion.ResetStuck();
        locomotion.MoveTo(behind, clip, 0.3f * BodyScale);
        if (state != State.Roam) SetState(State.Roam, "suit son meneur");
        return true;
    }

    /// <summary>Ridden: goes where it is steered. False when a blow or a scare drives it (the usual states).</summary>
    bool UpdateRidden()
    {
        if (!rider.gameObject.activeInHierarchy) { rider = null; return false; }
        if (!IsCalm()) return false;   // bolting from a blow: DomesticAnimal throws the rider off
        Vector3 heading = rideHeading;
        heading.y = 0f;
        if (rideClipSpeed > 0.01f && heading.sqrMagnitude > 0.0001f)
        {
            if (locomotion.IsStuck) locomotion.ResetStuck();
            locomotion.Drive(heading, rideClipSpeed, rideGait, rideTurn);
            if (state != State.Roam) SetState(State.Roam, "montée : avance");
        }
        else
        {
            locomotion.Stop();
            if (state != State.Idle) SetState(State.Idle, "montée : halte");
        }
        stateTimer = 1f;
        return true;
    }
}
