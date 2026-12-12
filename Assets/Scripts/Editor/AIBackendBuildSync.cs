using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// Avant chaque build, embarque le backend IA choisi dans l'éditeur
/// (menu Tools/Claudius/IA) dans Resources/, lu par <see cref="AIService"/>.
/// Les PlayerPrefs de l'éditeur n'existent pas dans le jeu buildé.
/// </summary>
public class AIBackendBuildSync : IPreprocessBuildWithReport
{
    const string AssetPath = "Assets/Resources/" + AIService.BakedBackendResource + ".txt";

    public int callbackOrder => 0;

    public void OnPreprocessBuild(BuildReport report)
    {
        string backend = AIBackendMenu.Current();
        Write(backend);
        Debug.Log($"[IA] Build : backend embarqué = {backend}");
    }

    /// <summary>Écrit la valeur embarquée (seulement si elle change).</summary>
    public static void Write(string backend)
    {
        string fullPath = Path.Combine(Directory.GetCurrentDirectory(), AssetPath);
        if (File.Exists(fullPath) && File.ReadAllText(fullPath).Trim() == backend) return;

        Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
        File.WriteAllText(fullPath, backend);
        AssetDatabase.ImportAsset(AssetPath, ImportAssetOptions.ForceSynchronousImport);
    }
}
