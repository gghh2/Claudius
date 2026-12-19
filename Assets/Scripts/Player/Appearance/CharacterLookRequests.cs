using UnityEngine;

/// <summary>
/// Request to change a player's look during a game (Options › Personnage, F7 BUG-20261219-140503, lot perso_options).
/// Character side (ADR 0003): the look lives on the player's GameObject (<see cref="PlayerLook"/>); the owner applies it
/// and its network avatar publishes it (<see cref="NetworkAvatar"/>: NetworkVariable « look », owner write, relayed by the
/// host to every client). So no host round trip: a client changes its own character, like its position.
/// Feedback through <see cref="RequestFeedback"/> (no toast of its own).
/// </summary>
public static class CharacterLookRequests
{
    /// <summary>
    /// Dresses <paramref name="who"/> with <paramref name="look"/>, then keeps it as this machine's character for the next
    /// games (<see cref="CharacterStore"/>). <paramref name="renameAllowed"/> false (network game): the current name stays.
    /// The save takes it at the next save (character side, <see cref="PlayerLook.GetSaveData"/>); the NPCs read it live
    /// (<see cref="PlayerAppearance"/>). False when nothing changed (invalid look, body that cannot wear it).
    /// </summary>
    public static bool TryChangeLook(PlayerIdentity who, CharacterAppearance look, bool renameAllowed)
    {
        if (who == null || look == null || !look.IsValid) return false;
        if (!who.IsLocal) return false;   // a remote player's look comes with its avatar, never set here

        PlayerLook player = PlayerLook.Of(who.gameObject);
        if (player == null) return false;

        CharacterAppearance next = look.Clone();
        if (!renameAllowed) next.name = player.CharacterName;
        next.name = CharacterAppearance.CleanName(next.name);
        string before = player.NetCode;
        player.Apply(next);
        if (player.NetCode != next.ToCode())
        {
            Debug.LogWarning($"[Player] Apparence refusée par le modèle du joueur ({next.ToCode()}), gardée : {before}.");
            return false;
        }

        // The next new game starts with it too. The stored name stays when the name could not change here (network game:
        // the roster name must not move mid-session) or when the character has none (older save).
        CharacterAppearance stored = player.GetSaveData();
        CharacterAppearance last = CharacterStore.Last;
        string lastName = last != null ? last.name : "";
        if ((!renameAllowed || string.IsNullOrEmpty(stored.name)) && !string.IsNullOrEmpty(lastName)) stored.name = lastName;
        CharacterStore.Save(stored);

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
            Debug.Log($"[Player] Personnage modifié en jeu : « {player.DisplayName} » ({player.NetCode}).");
        RequestFeedback.Success(who, "Personnage modifié.");
        return true;
    }
}
