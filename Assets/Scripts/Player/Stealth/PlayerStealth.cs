using UnityEngine;

/// <summary>
/// Sneaking state of a player (ADR 0003, step 0.3b): lives on the player's GameObject. Written by the
/// machine's <see cref="StealthMode"/> (key C, look, highlight) for its own player; read by the systems acting
/// on that player (crouch, creature perception through <see cref="PlayerHuntTarget"/>, tent, fire seat).
/// Access: <see cref="PlayerIdentity.StealthOf"/> (the player who acts), <see cref="PlayerRegistry.LocalStealth"/>.
/// </summary>
[DisallowMultipleComponent]
public class PlayerStealth : MonoBehaviour
{
    /// <summary>Is this player sneaking?</summary>
    public bool IsActive { get; private set; }

    /// <summary>Multiplier applied to the creatures' detection distances of this player (1 = normal).</summary>
    public float DetectionScale => IsActive ? detectionScale : 1f;

    float detectionScale = 1f;

    /// <summary>Set by <see cref="StealthMode"/>: sneaking or not, and the detection multiplier while sneaking.</summary>
    public void Set(bool active, float scale)
    {
        IsActive = active;
        detectionScale = scale;
    }

    /// <summary>The sneaking state of <paramref name="player"/>, added on first use.</summary>
    public static PlayerStealth On(Component player)
    {
        if (player == null) return null;
        PlayerStealth s = player.GetComponent<PlayerStealth>();
        return s != null ? s : player.gameObject.AddComponent<PlayerStealth>();
    }
}
