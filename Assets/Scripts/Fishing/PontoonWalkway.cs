using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The way onto a pontoon for the NPCs (no NavMesh). The deck is a raised platform over the water: the only way
/// up is its ramp, and its edges are walls from below and drops from above. Written by
/// Tools/Claudius/World/Fishing pontoon - Place, in world space, on the pontoon's axis:
///   <see cref="bankEntry"/>, dry ground in front of the ramp;
///   <see cref="rampFoot"/>, where the ramp starts;
///   <see cref="rampTop"/>, a step onto the deck.
/// <see cref="NPCTravel.Plan"/> routes every trip that starts or ends on the walkway through these points, so
/// nobody climbs a deck edge or steps off one. A stroll from a point on the deck stays on the deck
/// (<see cref="ClampToDeck"/>).
/// </summary>
public class PontoonWalkway : MonoBehaviour
{
    static readonly List<PontoonWalkway> all = new List<PontoonWalkway>();

    [Tooltip("Dry ground in front of the ramp, on its axis.")]
    public Vector3 bankEntry;
    [Tooltip("Where the ramp leaves the ground, on its axis.")]
    public Vector3 rampFoot;
    [Tooltip("On the deck, just past the top of the ramp.")]
    public Vector3 rampTop;
    [Tooltip("Half width of the ramp (m).")]
    public float rampHalfWidth = 1f;

    [Header("Deck (flat rectangle)")]
    [Tooltip("Centre of the deck, on its walking surface.")]
    public Vector3 deckCenter;
    [Tooltip("Horizontal unit axis from the ramp toward the water.")]
    public Vector3 deckAxis = Vector3.right;
    public float deckHalfLength;
    public float deckHalfWidth;

    const float BelowDeckMax = 0.6f;    // feet this far below the walking surface: under the deck, not on it
    const float AboveDeckMax = 2f;
    const float RampLateralSlack = -0.1f; // narrower than the ramp: beside it is the ground, not the ramp
    const float RampBelowMax = 0.25f;
    const float DeckEdgeKeep = 0.7f;    // strolls stay this far from the deck edges

    void OnEnable() { if (!all.Contains(this)) all.Add(this); }
    void OnDisable() => all.Remove(this);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => all.Clear();

    Vector3 Side => Vector3.Cross(Vector3.up, deckAxis);

    /// <summary>True when <paramref name="p"/> (feet) stands on the deck: not under it, not beside it.</summary>
    public bool OnDeck(Vector3 p)
    {
        float dy = p.y - deckCenter.y;
        if (dy < -BelowDeckMax || dy > AboveDeckMax) return false;
        Vector3 d = p - deckCenter;
        d.y = 0f;
        return Mathf.Abs(Vector3.Dot(d, deckAxis)) <= deckHalfLength && Mathf.Abs(Vector3.Dot(d, Side)) <= deckHalfWidth;
    }

    /// <summary>True when <paramref name="p"/> (feet) stands on the ramp itself (not on the ground beside it).</summary>
    public bool OnRamp(Vector3 p)
    {
        Vector3 along = rampTop - rampFoot;
        along.y = 0f;
        float length = along.magnitude;
        if (length < 0.01f) return false;
        along /= length;
        Vector3 d = p - rampFoot;
        d.y = 0f;
        float t = Vector3.Dot(d, along) / length;
        if (t < 0f || t > 1f) return false;
        if (Mathf.Abs(Vector3.Dot(d, Side)) > rampHalfWidth + RampLateralSlack) return false;
        return p.y >= Mathf.Lerp(rampFoot.y, rampTop.y, t) - RampBelowMax;
    }

    /// <summary>The walkway <paramref name="p"/> stands on (deck or ramp), or null.</summary>
    public static PontoonWalkway At(Vector3 p, out bool onRamp)
    {
        onRamp = false;
        foreach (PontoonWalkway w in all)
        {
            if (w == null) continue;
            if (w.OnDeck(p)) return w;
            if (w.OnRamp(p)) { onRamp = true; return w; }
        }
        return null;
    }

    /// <summary>The walkway whose deck <paramref name="p"/> stands on, or null.</summary>
    public static PontoonWalkway DeckAt(Vector3 p)
    {
        foreach (PontoonWalkway w in all)
            if (w != null && w.OnDeck(p)) return w;
        return null;
    }

    /// <summary><paramref name="p"/> brought onto the deck surface, away from its edges.</summary>
    public Vector3 ClampToDeck(Vector3 p)
    {
        Vector3 d = p - deckCenter;
        d.y = 0f;
        float a = Mathf.Clamp(Vector3.Dot(d, deckAxis), -deckHalfLength + DeckEdgeKeep, deckHalfLength - DeckEdgeKeep);
        float s = Mathf.Clamp(Vector3.Dot(d, Side), -deckHalfWidth + DeckEdgeKeep, deckHalfWidth - DeckEdgeKeep);
        return deckCenter + deckAxis * a + Side * s;
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(1f, 0.8f, 0.2f);
        Gizmos.DrawLine(bankEntry, rampFoot);
        Gizmos.DrawLine(rampFoot, rampTop);
        Gizmos.DrawWireSphere(bankEntry, 0.3f);
        Gizmos.DrawWireSphere(rampFoot, 0.3f);
        Gizmos.DrawWireSphere(rampTop, 0.3f);
        Vector3 a = deckAxis * deckHalfLength, s = Side * deckHalfWidth;
        Gizmos.DrawLine(deckCenter - a - s, deckCenter + a - s);
        Gizmos.DrawLine(deckCenter + a - s, deckCenter + a + s);
        Gizmos.DrawLine(deckCenter + a + s, deckCenter - a + s);
        Gizmos.DrawLine(deckCenter - a + s, deckCenter - a - s);
    }
}
