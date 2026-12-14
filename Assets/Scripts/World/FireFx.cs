using UnityEngine;

/// <summary>
/// Runtime helpers shared by every fire (village <see cref="Campfire"/>, player
/// <see cref="HandTorch"/>): emission rates scaled by a strength level and a
/// Perlin flicker for the fire light. The particle systems themselves are built
/// in the editor by FireVfxFactory.
/// </summary>
public static class FireFx
{
    /// <summary>Authored constant emission rate of a particle system (0 if none).</summary>
    public static float Rate(ParticleSystem ps) => ps != null ? ps.emission.rateOverTime.constant : 0f;

    public static void SetRate(ParticleSystem ps, float rate)
    {
        if (ps == null) return;
        ParticleSystem.EmissionModule e = ps.emission;
        e.rateOverTime = rate;
    }

    /// <summary>Multiplier around 1 (± amount) that wobbles like a flame.</summary>
    public static float Flicker(float seed, float speed, float amount)
        => 1f + (Mathf.PerlinNoise(seed, Time.time * speed) - 0.5f) * 2f * amount;

    /// <summary>True if the main camera is within <paramref name="maxDistance"/> (or there is no camera).</summary>
    public static bool NearCamera(Vector3 position, float maxDistance)
    {
        Camera cam = Camera.main;
        return cam == null || (cam.transform.position - position).sqrMagnitude < maxDistance * maxDistance;
    }
}
