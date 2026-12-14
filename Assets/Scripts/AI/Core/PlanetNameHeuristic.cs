using System.Text.RegularExpressions;

/// <summary>
/// Safety net for the [PLANET:Name] token: small models often name the planet
/// in plain text and forget the token (« La planète... On la nomme souvent la
/// Terre-Nouvelle »), so the name was lost and the next NPC invented another.
/// <see cref="Find"/> extracts a name given right after a naming verb, close to
/// the word « planète » / « monde ». Prudent: returns null when unsure.
/// </summary>
public static class PlanetNameHeuristic
{
    // Text window after « planète » / « monde » in which the name is looked for.
    const int Window = 160;

    static readonly Regex PlanetWord = new Regex(
        @"\b(plan[eè]te|monde)\b", RegexOptions.IgnoreCase);

    // Naming verb, optional adverb and article, then a capitalised name
    // (one word, or hyphenated words: « Terre-Nouvelle », « Etoiles-Rouge »).
    static readonly Regex NamedAs = new Regex(
        @"\b(?:appel(?:le|lent|ons|ée|e)|nomm(?:e|ent|ons|ée)|surnomm(?:e|ent|ons|ée)|baptis(?:e|ent|ons|ée)|dit|disent)" +
        @"\s+(?:souvent\s+|parfois\s+|ici\s+|aussi\s+|encore\s+|simplement\s+)?" +
        @"(?:la\s+|le\s+|les\s+|l['’]\s*)?[«""'’]?\s*" +
        @"(?<name>\p{Lu}[\p{L}]{2,}(?:[-\s]\p{Lu}[\p{L}]+)?)",
        RegexOptions.None);

    // Words that may follow a naming verb with a capital but are no planet name:
    // pronouns, common nouns a colonist may use as a nickname (« la Maison »,
    // « l'Enfer »), months (Gregorian and French Republican: « Brumaire »),
    // days and seasons. Compared with NPCNames.Key (lower case, no accents).
    // A hyphenated compound with every part capitalised is a settler's name
    // (« Terre-Nouvelle », « Nouvelle-Aube ») and is accepted.
    static readonly string[] NotNames =
    {
        "terre", "la", "le", "les", "elle", "il", "ils", "nous", "vous", "on", "ici",
        "monde", "planete", "maison", "foyer", "chez", "dieu", "dieux", "ciel", "etoile", "etoiles",
        "paradis", "enfer", "patrie", "mere", "pere", "refuge", "caillou", "rocher", "colonie",
        "nouveau", "nouvelle", "epave", "vaisseau", "berceau",
        "janvier", "fevrier", "mars", "avril", "mai", "juin", "juillet", "aout", "septembre",
        "octobre", "novembre", "decembre",
        "vendemiaire", "brumaire", "frimaire", "nivose", "pluviose", "ventose", "germinal",
        "floreal", "prairial", "messidor", "thermidor", "fructidor",
        "lundi", "mardi", "mercredi", "jeudi", "vendredi", "samedi", "dimanche",
        "printemps", "ete", "automne", "hiver", "soleil", "lune", "aube", "nuit"
    };

    static bool IsCommonWord(string name)
    {
        if (IsCapitalisedHyphenCompound(name)) return false;
        if (System.Array.IndexOf(NotNames, NPCNames.Key(name)) >= 0) return true;
        // Two words without a hyphen (« Nouvelle Terre »): refused only if both are common words.
        string[] parts = name.Split(' ');
        if (parts.Length < 2) return false;
        foreach (string p in parts)
            if (System.Array.IndexOf(NotNames, NPCNames.Key(p)) < 0) return false;
        return true;
    }

    static bool IsCapitalisedHyphenCompound(string name)
    {
        if (name.IndexOf(' ') >= 0) return false;
        string[] parts = name.Split('-');
        if (parts.Length < 2) return false;
        foreach (string p in parts)
            if (p.Length == 0 || !char.IsUpper(p[0])) return false;
        return true;
    }

    /// <summary>The planet name found in <paramref name="reply"/>, or null.</summary>
    public static string Find(string reply)
    {
        if (string.IsNullOrEmpty(reply)) return null;
        foreach (Match p in PlanetWord.Matches(reply))
        {
            int start = p.Index + p.Length;
            string window = reply.Substring(start, System.Math.Min(Window, reply.Length - start));
            Match m = NamedAs.Match(window);
            if (!m.Success) continue;
            string name = m.Groups["name"].Value.Trim();
            // Second word captured through a space only if it is capitalised too
            // (« Terre Promise »); never keep a trailing sentence start.
            if (name.Length < 3 || name.Length > 30) continue;
            if (IsCommonWord(name)) continue;
            return name;
        }
        return null;
    }
}
