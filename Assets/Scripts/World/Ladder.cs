using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A climbable ladder (BUG-20261215-231848), marker placed on the prefabs that carry one by
/// Tools/Claudius/World/Ladders - Place markers. Geometry only, in this object's local space:
/// the rail axis from <see cref="bottom"/> to <see cref="top"/>, the side the climber stands on
/// (<see cref="outward"/>, horizontal) and the deck point where one steps off at the top
/// (<see cref="exitPoint"/>). The climbing itself is the player's (<see cref="PlayerLadderClimb"/>):
/// the ladder never holds a player, any climber asks it for points.
/// </summary>
public class Ladder : MonoBehaviour, IAimShape
{
    [Tooltip("Foot of the rails (local).")]
    public Vector3 bottom;
    [Tooltip("Top of the rails (local).")]
    public Vector3 top;
    [Tooltip("Standing point on the deck, where one steps off at the top (local).")]
    public Vector3 exitPoint;
    [Tooltip("Horizontal side the climber stands on (local), away from the structure.")]
    public Vector3 outward = Vector3.forward;
    [Tooltip("Width between the rails (m).")]
    public float width = 0.5f;

    /// <summary>Climber's feet off the rail axis (m).</summary>
    public const float StandOff = 0.32f;

    static readonly List<Ladder> all = new List<Ladder>();
    /// <summary>Every active ladder (world objects; a handful).</summary>
    public static IReadOnlyList<Ladder> All => all;

    void OnEnable() { if (!all.Contains(this)) all.Add(this); }
    void OnDisable() { all.Remove(this); }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { all.Clear(); }

    public Vector3 BottomWorld => transform.TransformPoint(bottom);
    public Vector3 TopWorld => transform.TransformPoint(top);
    public Vector3 ExitWorld => transform.TransformPoint(exitPoint);

    /// <summary>Horizontal unit direction from the ladder to the climber (world).</summary>
    public Vector3 OutwardWorld
    {
        get
        {
            Vector3 o = transform.TransformDirection(outward);
            o.y = 0f;
            return o.sqrMagnitude > 1e-6f ? o.normalized : Vector3.forward;
        }
    }

    /// <summary>The climber faces the rungs.</summary>
    public Quaternion FacingRotation => Quaternion.LookRotation(-OutwardWorld, Vector3.up);

    /// <summary>Highest climb parameter: the rung level with the deck (feet at the exit height).</summary>
    public float ExitT
    {
        get
        {
            float b = BottomWorld.y, t = TopWorld.y;
            return Mathf.Clamp01(Mathf.Abs(t - b) < 0.01f ? 1f : (ExitWorld.y - b) / (t - b));
        }
    }

    /// <summary>Climber's root (feet) at <paramref name="t"/> along the rails (0 foot, 1 top).</summary>
    public Vector3 ClimbPoint(float t)
    {
        return Vector3.Lerp(BottomWorld, TopWorld, Mathf.Clamp01(t)) + OutwardWorld * StandOff;
    }

    /// <summary>Length of the rails (m), for the climb speed.</summary>
    public float Length => Vector3.Distance(BottomWorld, TopWorld);

    /// <summary>Climb parameter nearest <paramref name="point"/> (by height).</summary>
    public float TAt(Vector3 point)
    {
        float b = BottomWorld.y, t = TopWorld.y;
        return Mathf.Abs(t - b) < 0.01f ? 0f : Mathf.Clamp01((point.y - b) / (t - b));
    }

    /// <summary>The rails as a box, for the first-person reticle (<see cref="InteractionAim"/>).</summary>
    public bool TryGetAimShape(out Bounds shape)
    {
        Vector3 a = BottomWorld, b = TopWorld;
        shape = new Bounds((a + b) * 0.5f, Vector3.zero);
        shape.Encapsulate(a);
        shape.Encapsulate(b);
        shape.Expand(new Vector3(width, 0.1f, width));
        return true;
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.yellow;
        Gizmos.DrawLine(BottomWorld, TopWorld);
        Gizmos.color = Color.green;
        Gizmos.DrawWireSphere(ExitWorld, 0.2f);
        Gizmos.DrawLine(ClimbPoint(0f), ClimbPoint(0f) + OutwardWorld * 0.5f);
    }
}
