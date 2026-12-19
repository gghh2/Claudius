using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// Credits pipeline: .claude-docs/reference/CREDITS.md (source of truth, one line per asset or pack) →
/// Assets/Resources/Credits/credits.txt (what the game reads, see <see cref="CreditsText"/>).
/// The menu regenerates the file; before each build, a check warns when credits.txt is out of date.
/// </summary>
public static class CreditsGenerator
{
    const string OutputAsset = "Assets/Resources/Credits/credits.txt";

    static string ProjectRoot => Directory.GetParent(Application.dataPath).FullName;
    static string SourcePath => Path.Combine(ProjectRoot, ".claude-docs", "reference", "CREDITS.md");
    static string OutputPath => Path.Combine(ProjectRoot, OutputAsset);

    [MenuItem("Tools/Claudius/Build/Générer les crédits (CREDITS.md)")]
    public static void Generate()
    {
        if (!File.Exists(SourcePath))
        {
            EditorUtility.DisplayDialog("Crédits", "Source introuvable : " + SourcePath, "OK");
            return;
        }
        string text = Expected();
        Directory.CreateDirectory(Path.GetDirectoryName(OutputPath));
        bool same = File.Exists(OutputPath) && File.ReadAllText(OutputPath, Encoding.UTF8) == text;
        if (!same) File.WriteAllText(OutputPath, text, new UTF8Encoding(false));
        AssetDatabase.ImportAsset(OutputAsset);

        int sections = 0, entries = 0;
        foreach (CreditsText.Section s in CreditsText.Parse(text)) { sections++; entries += s.entries.Count; }
        Debug.Log($"[Build] Credits {(same ? "already up to date" : "generated")}: {sections} sections, {entries} entries → {OutputAsset}");
    }

    static string Expected() => CreditsText.FromMarkdown(File.ReadAllText(SourcePath, Encoding.UTF8));

    /// <summary>True when credits.txt matches CREDITS.md (or when the source is absent: nothing to compare).</summary>
    public static bool IsUpToDate(out string reason)
    {
        reason = null;
        if (!File.Exists(SourcePath)) return true;
        if (!File.Exists(OutputPath)) { reason = OutputAsset + " is missing"; return false; }
        if (File.ReadAllText(OutputPath, Encoding.UTF8) != Expected()) { reason = OutputAsset + " differs from CREDITS.md"; return false; }
        return true;
    }

    /// <summary>Warns before a build whose credits are stale (the build goes on: the warning is in the console).</summary>
    sealed class BuildCheck : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            if (!IsUpToDate(out string reason))
                Debug.LogWarning("[Build] Credits out of date (" + reason + "): run Tools/Claudius/Build/Générer les crédits (CREDITS.md) and rebuild.");
        }
    }
}
