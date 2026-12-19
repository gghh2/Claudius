using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Where the players stand, for the world systems this machine runs (ADR 0003, ETUDE_MULTIJOUEUR step 0.6).
/// The registered players (<see cref="PlayerRegistry.All"/>: on each machine, its own player) plus, on a network
/// host only, the other players' avatars (<see cref="NetworkAvatar.All"/>, their position carried by the network):
/// the host runs the world (fauna, NPCs, colliders the creatures meet) around every player. A client runs its
/// world-side pools (tree and prop colliders) around its own player only. Solo: the player alone, as before.
/// No allocation: the callers pass their own lists.
/// </summary>
public static class PlayerAnchors
{
    /// <summary>The other players' avatars count on a network host only.</summary>
    static bool UsesRemote => NetSession.IsHost;

    /// <summary>An avatar standing for another machine's player, its position known.</summary>
    static bool IsRemote(NetworkAvatar a) => a != null && a.IsSpawned && !a.IsOwner && a.HasState;

    /// <summary>Fills <paramref name="into"/> (cleared first) with the position of every player.</summary>
    public static void Fill(List<Vector3> into)
    {
        into.Clear();
        IReadOnlyList<PlayerControllerCC> all = PlayerRegistry.All;
        for (int i = 0; i < all.Count; i++)
            if (all[i] != null && all[i].gameObject.activeInHierarchy) into.Add(all[i].transform.position);
        AddRemote(into);
    }

    /// <summary>Adds the other players' avatar positions (network host only; solo and client: nothing).</summary>
    public static void AddRemote(List<Vector3> into)
    {
        if (!UsesRemote) return;
        List<NetworkAvatar> avatars = NetworkAvatar.All;
        for (int i = 0; i < avatars.Count; i++)
            if (IsRemote(avatars[i])) into.Add(avatars[i].transform.position);
    }

    /// <summary>Adds the other players' avatar transforms (network host only; solo and client: nothing).</summary>
    public static void AddRemote(List<Transform> into)
    {
        if (!UsesRemote) return;
        List<NetworkAvatar> avatars = NetworkAvatar.All;
        for (int i = 0; i < avatars.Count; i++)
            if (IsRemote(avatars[i])) into.Add(avatars[i].transform);
    }

    /// <summary>
    /// Transform of the player closest to <paramref name="position"/> (a registered player, or on a host another
    /// player's avatar), or null. An avatar carries no PlayerControllerCC: use it for its position and heading.
    /// </summary>
    public static Transform NearestTransform(Vector3 position)
    {
        PlayerControllerCC local = PlayerRegistry.Nearest(position, out float best);
        Transform nearest = local != null ? local.transform : null;
        if (!UsesRemote) return nearest;
        List<NetworkAvatar> avatars = NetworkAvatar.All;
        for (int i = 0; i < avatars.Count; i++)
        {
            if (!IsRemote(avatars[i])) continue;
            float d = (avatars[i].transform.position - position).sqrMagnitude;
            if (d < best) { best = d; nearest = avatars[i].transform; }
        }
        return nearest;
    }

    /// <summary>True when a player (or, on a host, another player's avatar) stands within <paramref name="radius"/>.</summary>
    public static bool AnyWithin(Vector3 position, float radius)
    {
        Transform t = NearestTransform(position);
        return t != null && (t.position - position).sqrMagnitude <= radius * radius;
    }
}
