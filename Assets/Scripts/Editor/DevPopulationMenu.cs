using UnityEditor;
using UnityEngine;

/// <summary>
/// Menu éditeur de l'option de développement « Réutiliser la dernière
/// population » (<see cref="DevPopulationCache"/>) : évite de régénérer les PNJ
/// et les catalogues par l'IA à chaque Play. Sans effet sur les builds.
/// </summary>
public static class DevPopulationMenu
{
    const string Reuse = "Tools/Claudius/Dev/Réutiliser la dernière population";
    const string Regenerate = "Tools/Claudius/Dev/Régénérer la population au prochain Play";
    const string Reveal = "Tools/Claudius/Dev/Ouvrir le cache de population";

    [MenuItem(Reuse)]
    static void ToggleReuse()
    {
        bool enabled = !DevPopulationCache.IsEnabled;
        EditorPrefs.SetBool(DevPopulationCache.ReusePrefKey, enabled);
        Debug.Log(enabled
            ? "[DevCache] Réutilisation de la dernière population : activée."
            : "[DevCache] Réutilisation de la dernière population : désactivée (génération IA à chaque Play).");
    }

    [MenuItem(Reuse, true)]
    static bool ValidateReuse()
    {
        Menu.SetChecked(Reuse, DevPopulationCache.IsEnabled);
        return true;
    }

    [MenuItem(Regenerate)]
    static void RegenerateNextPlay()
    {
        if (EditorApplication.isPlaying)
        {
            // The running session may still write the cache: drop it at next Play.
            EditorPrefs.SetBool(DevPopulationCache.RegeneratePrefKey, true);
            Debug.Log("[DevCache] La population sera régénérée par l'IA au prochain Play.");
            return;
        }
        EditorPrefs.DeleteKey(DevPopulationCache.RegeneratePrefKey);
        Debug.Log(DevPopulationCache.Clear()
            ? "[DevCache] Cache effacé : la population sera régénérée par l'IA au prochain Play."
            : "[DevCache] Aucun cache à effacer : le prochain Play génère la population par l'IA.");
    }

    [MenuItem(Reveal)]
    static void RevealCache()
    {
        string path = DevPopulationCache.FilePath;
        if (System.IO.File.Exists(path))
            EditorUtility.RevealInFinder(path);
        else
            Debug.Log($"[DevCache] Pas encore de cache : {path}");
    }
}
