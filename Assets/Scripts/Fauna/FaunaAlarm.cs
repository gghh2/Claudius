using System;
using UnityEngine;

/// <summary>
/// Loud-event channel for the wild fauna: anything noisy (a T-rex roar, an
/// explosion...) calls <see cref="Raise"/> and the animals
/// that listen react (perched birds scatter, flying flocks panic). The caller
/// knows nothing about the listeners.
/// </summary>
public static class FaunaAlarm
{
    /// <summary>(position, radius in metres). Raised synchronously.</summary>
    public static event Action<Vector3, float> Raised;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Raised = null; }

    /// <summary>A loud event at <paramref name="position"/>, audible to wildlife within <paramref name="radius"/> m.</summary>
    public static void Raise(Vector3 position, float radius)
    {
        if (radius <= 0f) return;
        var handler = Raised;
        if (handler != null) handler(position, radius);
    }
}
