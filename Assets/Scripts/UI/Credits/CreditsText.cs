using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// The credits shown by <see cref="CreditsScreen"/>, read from <c>Resources/Credits/credits.txt</c>.
/// That file is GENERATED from <c>.claude-docs/reference/CREDITS.md</c> (the source of truth) by the editor menu
/// <c>Tools/Claudius/Build/Générer les crédits (CREDITS.md)</c>: edit CREDITS.md, never credits.txt.
///
/// credits.txt format, one item per line:
/// <code>
/// ## Section title
/// &gt; Note under the section title (optional, several lines allowed)
/// Title\tAuthor\tLicence\tLink\tUse in the game
/// </code>
/// Any other line (blank, comment) is ignored.
/// </summary>
public static class CreditsText
{
    public const string ResourcePath = "Credits/credits";

    public sealed class Entry
    {
        public string title, author, licence, url, use;
    }

    public sealed class Section
    {
        public string title, note;
        public readonly List<Entry> entries = new List<Entry>();
    }

    /// <summary>Sections of the shipped credits, or an empty list when credits.txt is missing.</summary>
    public static List<Section> Load()
    {
        var asset = Resources.Load<TextAsset>(ResourcePath);
        if (asset == null)
        {
            Debug.LogWarning("[Credits] Resources/" + ResourcePath + ".txt is missing: run Tools/Claudius/Build/Générer les crédits (CREDITS.md).");
            return new List<Section>();
        }
        return Parse(asset.text);
    }

    public static List<Section> Parse(string text)
    {
        var sections = new List<Section>();
        if (string.IsNullOrEmpty(text)) return sections;
        Section current = null;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.StartsWith("## "))
            {
                current = new Section { title = line.Substring(3).Trim() };
                sections.Add(current);
            }
            else if (line.StartsWith(">") && current != null)
            {
                string note = line.Substring(1).Trim();
                current.note = string.IsNullOrEmpty(current.note) ? note : current.note + "\n" + note;
            }
            else if (line.IndexOf('\t') >= 0 && current != null)
            {
                string[] c = line.Split('\t');
                current.entries.Add(new Entry
                {
                    title = Cell(c, 0), author = Cell(c, 1), licence = Cell(c, 2), url = Cell(c, 3), use = Cell(c, 4),
                });
            }
        }
        return sections;
    }

    static string Cell(string[] cells, int i)
    {
        if (i >= cells.Length) return "";
        string s = cells[i].Trim();
        return s == "—" || s == "-" ? "" : s;
    }

    /// <summary>
    /// Converts CREDITS.md (Markdown: « ## » sections, « &gt; » notes, tables) into the credits.txt format.
    /// Stops at the line <see cref="EndMarker"/> (internal notes below it are not shipped). Table header and
    /// separator rows are skipped; « \| » inside a cell is a literal « | ». Used by the editor menu.
    /// </summary>
    public const string EndMarker = "<!-- FIN DES CRÉDITS AFFICHÉS -->";

    public static string FromMarkdown(string markdown)
    {
        var sb = new StringBuilder();
        sb.Append("# Généré depuis .claude-docs/reference/CREDITS.md : ne pas éditer à la main.\n");
        bool inSection = false, headerSkipped = false;
        foreach (string raw in markdown.Split('\n'))
        {
            string line = raw.TrimEnd('\r').Trim();
            if (line.StartsWith(EndMarker)) break;
            if (line.StartsWith("## "))
            {
                inSection = true; headerSkipped = false;
                sb.Append('\n').Append(line).Append('\n');
            }
            else if (!inSection) continue;
            else if (line.StartsWith(">")) sb.Append("> ").Append(line.Substring(1).Trim()).Append('\n');
            else if (line.StartsWith("|"))
            {
                List<string> cells = SplitRow(line);
                if (IsSeparator(cells)) continue;
                if (!headerSkipped) { headerSkipped = true; continue; }   // first row of a table = column titles
                sb.Append(string.Join("\t", cells)).Append('\n');
            }
            else if (line.Length == 0) headerSkipped = false;   // a blank line ends the table
        }
        return sb.ToString();
    }

    static List<string> SplitRow(string line)
    {
        var cells = new List<string>();
        var cur = new StringBuilder();
        string body = line.Trim();
        if (body.StartsWith("|")) body = body.Substring(1);
        if (body.EndsWith("|") && !body.EndsWith("\\|")) body = body.Substring(0, body.Length - 1);
        for (int i = 0; i < body.Length; i++)
        {
            char ch = body[i];
            if (ch == '\\' && i + 1 < body.Length && body[i + 1] == '|') { cur.Append('|'); i++; }
            else if (ch == '|') { cells.Add(Clean(cur.ToString())); cur.Length = 0; }
            else cur.Append(ch);
        }
        cells.Add(Clean(cur.ToString()));
        return cells;
    }

    /// <summary>Trims a cell and drops the Markdown emphasis / code marks the game cannot show.</summary>
    static string Clean(string cell) => cell.Trim().Replace("**", "").Replace("`", "").Replace("\t", " ");

    static bool IsSeparator(List<string> cells)
    {
        foreach (string c in cells)
        {
            string t = c.Replace("-", "").Replace(":", "").Trim();
            if (t.Length > 0) return false;
        }
        return true;
    }
}
