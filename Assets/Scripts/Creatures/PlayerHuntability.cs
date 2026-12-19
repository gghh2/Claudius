using UnityEngine;

/// <summary>
/// Regles communes : le joueur peut-il etre vu / chasse / mordu en ce moment ?
/// Non s'il vient d'etre attrape (respawn + invulnerabilite), si le jeu est en pause, si un panel
/// d'UI bloque le gameplay (dialogue, inventaire...) ou si la console dev est
/// ouverte.
/// </summary>
public static class PlayerHuntability
{
    public static bool CanBeHunted(Transform player)
    {
        if (player == null || !player.gameObject.activeInHierarchy) return false;
        if (GamePause.IsPaused) return false;
        if (PlayerRespawn.IsProtectedFor(player)) return false;
        if (DevConsole.Instance != null && DevConsole.Instance.IsOpen) return false;

        UnifiedUIManager ui = UnifiedUIManager.Instance;
        if (ui != null && ui.IsBlockingGameplay()) return false;
        return true;
    }
}
