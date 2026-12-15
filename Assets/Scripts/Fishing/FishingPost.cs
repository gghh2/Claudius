using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A place where an NPC fisher stands to fish (SPEC_peche §5.1, user decision 5): the end of the
/// fishing pontoon (placed by Tools/Claudius/World/Fishing pontoon - Place). Faces the water along
/// its forward axis. One fisher at a time. Static registry of the enabled ones; a fisher prefers a post
/// within <see cref="NPCWorkplaces.MaxCommute"/> of home to the bare bank.
/// </summary>
public class FishingPost : MonoBehaviour
{
    static readonly List<FishingPost> all = new List<FishingPost>();
    public static IReadOnlyList<FishingPost> All => all;

    Object owner;

    public Vector3 StandPoint => transform.position;
    /// <summary>A point of the water in front of the post (what the fisher faces).</summary>
    public Vector3 Facing => transform.position + transform.forward * 4f;

    void OnEnable() { if (!all.Contains(this)) all.Add(this); }
    void OnDisable() { all.Remove(this); owner = null; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => all.Clear();

    /// <summary>The nearest free post within <paramref name="maxDistance"/> (flat), claimed by <paramref name="claimer"/>; null if none.</summary>
    public static FishingPost Claim(Vector3 from, float maxDistance, Object claimer)
    {
        FishingPost best = null;
        float bestSq = maxDistance * maxDistance;
        foreach (FishingPost p in all)
        {
            if (p == null || p.owner != null && p.owner != claimer) continue;
            Vector3 d = p.StandPoint - from;
            d.y = 0f;
            if (d.sqrMagnitude < bestSq) { bestSq = d.sqrMagnitude; best = p; }
        }
        if (best != null) best.owner = claimer;
        return best;
    }

    /// <summary>Frees every post held by <paramref name="claimer"/>.</summary>
    public static void Release(Object claimer)
    {
        if (claimer == null) return;
        foreach (FishingPost p in all) if (p != null && p.owner == claimer) p.owner = null;
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.3f, 0.7f, 1f);
        Gizmos.DrawWireSphere(StandPoint, 0.35f);
        Gizmos.DrawLine(StandPoint, Facing);
    }
}
