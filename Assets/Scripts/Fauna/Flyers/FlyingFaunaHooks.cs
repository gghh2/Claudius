using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Optional population provider for the flying fauna (e.g. the ecosystem).
/// Without one, flyers run standalone from their <see cref="FlyingCreatureConfig"/>.
/// </summary>
public interface IFlyingFaunaPopulation
{
    /// <summary>How many flocks of <paramref name="speciesId"/> to spawn (return the default to keep the config value).</summary>
    int ResolveFlockCount(string speciesId, int defaultFlockCount);

    /// <summary>Saved flock homes (persistence); fill <paramref name="homes"/> and return true, or return false to place them fresh.</summary>
    bool TryGetSavedHomes(string speciesId, List<Vector3> homes);

    /// <summary>Current flock homes, reported after spawning and after flocks relocate (throttled).</summary>
    void ReportHomes(string speciesId, IReadOnlyList<Vector3> homes);
}

/// <summary>
/// Loose coupling between the flyers and the rest of the game: an optional
/// population provider and a scatter event. Nothing here depends on the
/// ecosystem code.
/// </summary>
public static class FlyingFaunaHooks
{
    /// <summary>Set by the ecosystem (or anything else) before the Game scene loads; null = standalone.</summary>
    public static IFlyingFaunaPopulation Population { get; set; }

    /// <summary>A perched / landing flock took off in panic: (speciesId, position).</summary>
    public static event Action<string, Vector3> FlockScattered;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Population = null;
        FlockScattered = null;
    }

    internal static void RaiseScattered(string speciesId, Vector3 position)
    {
        var handler = FlockScattered;
        if (handler != null) handler(speciesId, position);
    }
}
