using UnityEngine.SceneManagement;

/// <summary>
/// Noms des scenes du build, a un seul endroit. Evite les litteraux "Game" /
/// "MainMenu" eparpilles dans le code (une faute de frappe = un test de scene
/// qui echoue en silence).
/// </summary>
public static class SceneNames
{
    public const string MainMenu = "MainMenu";
    public const string Game = "Game";

    /// <summary>True si la scene active est le menu principal.</summary>
    public static bool IsMainMenuActive => SceneManager.GetActiveScene().name == MainMenu;

    /// <summary>True si la scene active est la scene de jeu.</summary>
    public static bool IsGameActive => SceneManager.GetActiveScene().name == Game;
}
