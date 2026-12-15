using System.Collections.Generic;

/// <summary>How a seat-like prop is sat on.</summary>
public enum SeatShapeKind
{
    /// <summary>One place, any facing: stool, stump.</summary>
    Single,
    /// <summary>One place, facing away from the backrest: chair, armchair.</summary>
    Chair,
    /// <summary>Several places along the long axis: bench, log.</summary>
    Linear
}

/// <summary>
/// Which props are seats (BUG-20261215-144635: « toutes chaises, rondins, banc, fauteuil »), by the words of the
/// prefab name. A name is cut into words (case changes, digits and punctuation split: « SmallHalfLogFirst » =
/// small, half, log, first); the first rule with a word in the name wins, so the order matters (bench before log).
/// To make a new prop a seat: add its word here, then run Tools/Claudius/World/Seats - Bake shapes.
/// </summary>
public static class SeatRules
{
    public struct Rule
    {
        public string word;
        public SeatShapeKind kind;
        public int maxSeats;
        public Rule(string word, SeatShapeKind kind, int maxSeats) { this.word = word; this.kind = kind; this.maxSeats = maxSeats; }
    }

    /// <summary>A name with one of these words is never a seat (a pile of logs, a broken chair, a chair leg...).</summary>
    public static readonly string[] Never =
    {
        "pile", "stack", "firewood", "broken", "leg", "part", "piece", "debris", "collider", "icon", "ui", "fx", "bed", "vegbed"
    };

    public static readonly Rule[] Rules =
    {
        new Rule("armchair", SeatShapeKind.Chair, 1),
        new Rule("fauteuil", SeatShapeKind.Chair, 1),
        new Rule("chair", SeatShapeKind.Chair, 1),
        new Rule("chaise", SeatShapeKind.Chair, 1),
        new Rule("throne", SeatShapeKind.Chair, 1),
        new Rule("stool", SeatShapeKind.Single, 1),
        new Rule("tabouret", SeatShapeKind.Single, 1),
        new Rule("bench", SeatShapeKind.Linear, 3),
        new Rule("banc", SeatShapeKind.Linear, 3),
        new Rule("stump", SeatShapeKind.Single, 1),
        new Rule("souche", SeatShapeKind.Single, 1),
        new Rule("trunk", SeatShapeKind.Single, 1),     // RPG « Trunk » is a tree stump
        new Rule("halflog", SeatShapeKind.Linear, 2),
        new Rule("log", SeatShapeKind.Linear, 3),
        new Rule("rondin", SeatShapeKind.Linear, 3),
    };

    /// <summary>The rule of a prefab name, false when it is not a seat.</summary>
    public static bool Match(string prefabName, out Rule rule)
    {
        rule = default;
        if (string.IsNullOrEmpty(prefabName)) return false;
        List<string> words = Words(prefabName);
        foreach (string never in Never) if (words.Contains(never)) return false;
        foreach (Rule r in Rules)
        {
            if (!words.Contains(r.word)) continue;
            rule = r;
            return true;
        }
        return false;
    }

    /// <summary>Lower-case words of a name; two-word pairs are added too (« half », « log » also gives « halflog »).</summary>
    public static List<string> Words(string name)
    {
        var words = new List<string>();
        var current = new System.Text.StringBuilder();
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            bool letter = char.IsLetter(c);
            bool newWord = letter && char.IsUpper(c) && current.Length > 0 && i > 0 && char.IsLower(name[i - 1]);
            if (!letter || newWord) Flush(words, current);
            if (letter) current.Append(char.ToLowerInvariant(c));
        }
        Flush(words, current);
        int n = words.Count;
        for (int i = 0; i + 1 < n; i++) words.Add(words[i] + words[i + 1]);
        return words;
    }

    static void Flush(List<string> words, System.Text.StringBuilder current)
    {
        if (current.Length > 0) words.Add(current.ToString());
        current.Length = 0;
    }
}
