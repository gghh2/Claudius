using UnityEditor;
using UnityEngine;

/// <summary>
/// Lot cle_hote: play in the editor as a player without any key. When checked, <see cref="ApiKeyStore"/> ignores
/// the developer keys (APIConfig.cs, EditorPrefs): only a key typed in Options counts. To test the « pas de clé »
/// notice, the fallback lines and the Options section. Applies at the next AI call (the provider is rebuilt).
/// </summary>
public static class ApiKeyDevMenu
{
    const string Path = "Tools/Claudius/IA/Simuler un joueur sans clé (ignorer APIConfig)";

    [MenuItem(Path)]
    static void Toggle()
    {
        bool on = !EditorPrefs.GetBool(ApiKeyStore.IgnoreDevKeysEditorPref, false);
        EditorPrefs.SetBool(ApiKeyStore.IgnoreDevKeysEditorPref, on);
        AIService.Refresh();
        Debug.Log(on
            ? "[IA] Clés de développement IGNORÉES : le jeu se comporte comme chez un joueur sans clé (seule la clé saisie dans Options compte)."
            : "[IA] Clés de développement réactivées (APIConfig.cs / EditorPrefs).");
    }

    [MenuItem(Path, true)]
    static bool ToggleValidate()
    {
        Menu.SetChecked(Path, EditorPrefs.GetBool(ApiKeyStore.IgnoreDevKeysEditorPref, false));
        return true;
    }
}
