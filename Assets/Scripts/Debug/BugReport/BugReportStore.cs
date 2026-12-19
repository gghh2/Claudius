using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// Writes bug reports to disk: one PNG + one Markdown file per report, and
/// one line in the BUGS.md index under "## À corriger".
/// Editor: &lt;project&gt;/.claude-docs/ (read by Claude).
/// Build: persistentDataPath (the project folder does not exist there).
/// </summary>
public static class BugReportStore
{
    const string TodoHeading = "## À corriger";
    const string DoneHeading = "## Corrigés";
    static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

    public static string DocsRoot
    {
        get
        {
#if UNITY_EDITOR
            return Path.Combine(ProjectRoot(), ".claude-docs");
#else
            // A build launched from inside the project folder (Build/, Builds/...) writes
            // into the project's .claude-docs, like the editor; otherwise persistentDataPath.
            DirectoryInfo dir = Directory.GetParent(Application.dataPath);
            for (int depth = 0; dir != null && depth < 4; depth++, dir = dir.Parent)
            {
                string candidate = Path.Combine(dir.FullName, ".claude-docs");
                if (Directory.Exists(candidate)) return candidate;
            }
            return Application.persistentDataPath;
#endif
        }
    }

#if UNITY_EDITOR
    /// <summary>
    /// Project folder. A Multiplayer Play Mode virtual player runs from &lt;project&gt;/Library/VP/&lt;id&gt;/ (Assets is a
    /// link to the real one): its reports go to the real project's .claude-docs, not to the clone's.
    /// </summary>
    static string ProjectRoot()
    {
        string root = Directory.GetParent(Application.dataPath).FullName;
        string normalized = root.Replace('\\', '/');
        int vp = normalized.IndexOf("/Library/VP/", System.StringComparison.OrdinalIgnoreCase);
        return vp > 0 ? normalized.Substring(0, vp) : root;
    }
#endif

    public static string BugsDirectory { get { return Path.Combine(DocsRoot, "bugs"); } }
    public static string IndexPath { get { return Path.Combine(DocsRoot, "BUGS.md"); } }

    /// <summary>Saves the report and returns the path of its Markdown file.</summary>
    public static string Save(BugReportSnapshot snap, string description)
    {
        Directory.CreateDirectory(BugsDirectory);

        string id = UniqueId(snap.Id);
        string mdPath = Path.Combine(BugsDirectory, id + ".md");
        string pngPath = Path.Combine(BugsDirectory, id + ".png");

        bool hasPng = false;
        if (snap.Screenshot != null)
        {
            File.WriteAllBytes(pngPath, snap.Screenshot.EncodeToPNG());
            hasPng = true;
        }

        string descText = string.IsNullOrEmpty(description) ? "(sans description)" : description;

        var md = new StringBuilder();
        md.AppendLine("# " + id);
        md.AppendLine();
        md.AppendLine("**Description :** " + descText);
        md.AppendLine();
        md.AppendLine(hasPng ? "![capture](" + id + ".png)" : "_(pas de capture d'écran)_");
        md.AppendLine();
        md.Append(snap.ContextMarkdown);
        File.WriteAllText(mdPath, md.ToString(), Utf8NoBom);

        string line = "- [ ] " + id + " — " + descText + " — " + snap.ZoneLabel + " " +
                      BugReportContextCollector.V(snap.ReferencePosition, "F1") + " → bugs/" + id + ".md";
        AppendToIndex(line);

        return mdPath;
    }

    /// <summary>Two reports in the same second get a suffix.</summary>
    static string UniqueId(string baseId)
    {
        string id = baseId;
        int n = 2;
        while (File.Exists(Path.Combine(BugsDirectory, id + ".md")))
        {
            id = baseId + "-" + n;
            n++;
        }
        return id;
    }

    static void AppendToIndex(string entry)
    {
        string text = File.Exists(IndexPath) ? File.ReadAllText(IndexPath) : DefaultIndex();
        var lines = new List<string>(text.Replace("\r\n", "\n").Split('\n'));

        int todo = lines.FindIndex(l => l.Trim() == TodoHeading);
        if (todo < 0)
        {
            int done = lines.FindIndex(l => l.Trim() == DoneHeading);
            var block = new List<string> { TodoHeading, "", entry, "" };
            if (done < 0)
            {
                lines.Add("");
                lines.AddRange(block);
            }
            else
            {
                lines.InsertRange(done, block);
            }
        }
        else
        {
            int end = lines.FindIndex(todo + 1, l => l.StartsWith("## "));
            if (end < 0) end = lines.Count;

            // Insert right after the last non-blank line of the section.
            int insertAt = end;
            while (insertAt > todo + 1 && string.IsNullOrWhiteSpace(lines[insertAt - 1])) insertAt--;

            if (insertAt == todo + 1)
            {
                lines.Insert(insertAt, "");
                insertAt++;
            }
            lines.Insert(insertAt, entry);

            // Keep a blank line before the next heading.
            int next = insertAt + 1;
            if (next < lines.Count && lines[next].StartsWith("## ")) lines.Insert(next, "");
        }

        File.WriteAllText(IndexPath, string.Join("\n", lines.ToArray()), Utf8NoBom);
    }

    static string DefaultIndex()
    {
        return
            "# BUGS — Claudius\n" +
            "\n" +
            "> Bugs signalés en jeu. **F7** en Play (éditeur ou build) : capture d'écran +\n" +
            "> contexte technique (position, zone, objets visés et proches, arbres du terrain,\n" +
            "> console) écrits dans `bugs/BUG-AAAAMMJJ-HHMMSS.{png,md}`, et une ligne ajoutée\n" +
            "> sous « À corriger ».\n" +
            ">\n" +
            "> Workflow : l'utilisateur dit « corrige les bugs » ; Claude traite chaque entrée\n" +
            "> de « À corriger » (lire le .md et la capture), corrige, puis déplace l'entrée\n" +
            "> dans « Corrigés » en cochant `[x]`, avec la date et une note sur le correctif.\n" +
            "> Les captures PNG ne sont pas versionnées (`.gitignore`), les .md le sont.\n" +
            "\n" +
            TodoHeading + "\n" +
            "\n" +
            DoneHeading + "\n";
    }
}
