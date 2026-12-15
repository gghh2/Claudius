using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Opens the project's living documents (.claude-docs) in the default system editor.
/// </summary>
public static class ProjectDocsMenu
{
    private const string MenuRoot = "Tools/Claudius/Docs/";

    [MenuItem(MenuRoot + "Sons à générer (ElevenLabs)", priority = 1)]
    private static void OpenSoundRequests() => OpenDoc("reference/SOUND_REQUESTS.md");

    [MenuItem(MenuRoot + "Images et icônes à générer (ChatGPT)", priority = 2)]
    private static void OpenImageRequests() => OpenDoc("reference/IMAGE_REQUESTS.md");

    [MenuItem(MenuRoot + "Modèles 3D à trouver (Sketchfab)", priority = 3)]
    private static void OpenModelRequests() => OpenDoc("reference/MODEL_REQUESTS.md");

    [MenuItem(MenuRoot + "Bugs (F7)", priority = 20)]
    private static void OpenBugs() => OpenDoc("BUGS.md");

    [MenuItem(MenuRoot + "Backlog", priority = 21)]
    private static void OpenBacklog() => OpenDoc("BACKLOG.md");

    [MenuItem(MenuRoot + "État du projet (STATE)", priority = 22)]
    private static void OpenState() => OpenDoc("STATE.md");

    [MenuItem(MenuRoot + "Ouvrir le dossier .claude-docs", priority = 40)]
    private static void OpenDocsFolder() => EditorUtility.RevealInFinder(Path.Combine(DocsRoot, "STATE.md"));

    private static string DocsRoot =>
        Path.Combine(Directory.GetParent(Application.dataPath).FullName, ".claude-docs");

    private static void OpenDoc(string relativePath)
    {
        string fullPath = Path.Combine(DocsRoot, relativePath);
        if (!File.Exists(fullPath))
        {
            Debug.LogError($"[Docs] Fichier introuvable : {fullPath}");
            return;
        }
        EditorUtility.OpenWithDefaultApp(fullPath);
    }
}
