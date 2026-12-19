using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

/// <summary>
/// NPC name uniqueness. The save (and the dev population cache) identify NPCs
/// by name, so two NPCs sharing a name get merged on load.
///
/// <see cref="MakeUnique"/> keeps the AI's first name and gives a duplicate a
/// different family name ("Zorath" -> "Zorath Delmas"), never a number.
/// With the first names already in use, it also swaps a repeated first name
/// (small models give "Nadia" to every third NPC): "Nadia Orsini" -> "Ayla Orsini".
/// </summary>
public static class NPCNames
{
    // Colonists come from all over Earth: varied but plausible family names.
    static readonly string[] FamilyNames =
    {
        "Delmas", "Ferrand", "Aubry", "Castel", "Morel", "Vidal", "Lemoine", "Garnier",
        "Roussel", "Brunet", "Carrel", "Joubert", "Navarre", "Orsini", "Keller", "Novak",
        "Ibarra", "Lindqvist", "Okafor", "Tanaka", "Marsan", "Duval", "Moreau", "Fontaine",
        "Barros", "Kowalski", "Haddad", "Petrov", "Sandoval", "Mbeki", "Larsen", "Achterberg",
        "Nakamura", "Adeyemi", "Gudmundsson", "Rezaei", "Quispe", "Nguyen", "Szabo", "Mensah",
        "Oyelaran", "Kaur", "Papadakis", "Aguirre", "Kealoha", "Beridze", "Batbayar", "Ferreira",
        "Abboud", "Halvorsen", "Moreno", "Takeda", "Ochieng", "Dvorak", "Yilmaz", "Toivonen",
        "Murphy", "MacLeod", "Bensaid", "Etxeberria", "Ramos", "Park", "Asante", "Reyes"
    };

    /// <summary>A family name worn by this many NPCs already is not given again (BACKLOG 975: Dubois ×4).</summary>
    public const int MaxSameFamily = 2;

    // Replacement first names for a repeated one, from many origins, by gender
    // (guessed from the NPC's role and description, see GuessGender).
    static readonly string[] FemaleFirstNames =
    {
        "Ayla", "Mirela", "Kaori", "Ingrid", "Amara", "Leocadia", "Soraya", "Yuna", "Oona",
        "Tamsin", "Ximena", "Halina", "Nkechi", "Saoirse", "Ilka", "Maelle", "Zeynep", "Thuy",
        "Aino", "Esi", "Maitane", "Priya", "Eleni", "Valentina", "Isla", "Salma", "Dagmar",
        "Rosalind", "Nalani", "Tamar", "Mbali", "Ofelia"
    };

    static readonly string[] MaleFirstNames =
    {
        "Tobiah", "Kenji", "Anselm", "Dario", "Emeka", "Halvard", "Iker", "Joaquim", "Kofi",
        "Lazlo", "Mateus", "Nikolai", "Oren", "Piotr", "Quill", "Rashid", "Soren", "Tadeo",
        "Ulric", "Vasco", "Wendell", "Yusuf", "Zoltan", "Bran", "Cyrus", "Ewan", "Florian",
        "Gideon", "Hamza", "Ilias", "Kai", "Lorcan"
    };

    static readonly string[] NeutralFirstNames =
    {
        "Sasha", "Noa", "Kim", "Eden", "Ariel", "Yuki", "Remy", "Alix", "Morgan", "Shay",
        "Robin", "Jules", "Kiran", "Lumi", "Avery", "Tal", "Rei", "Sky", "Nour", "Ari"
    };

    // Cultural origins drawn for each generation prompt: a small model left free
    // falls back on the same few French / Québécois names (Dubois, Tremblay, Gaston).
    static readonly string[] NameOrigins =
    {
        "japonaise", "nigériane", "islandaise", "brésilienne", "polonaise", "persane",
        "coréenne", "éthiopienne", "irlandaise", "mexicaine", "turque", "vietnamienne",
        "finlandaise", "ghanéenne", "basque", "indienne", "grecque", "chilienne",
        "écossaise", "marocaine", "tchèque", "philippine", "hawaïenne", "géorgienne",
        "italienne", "kenyane", "mongole", "portugaise", "libanaise", "norvégienne"
    };

    /// <summary>
    /// Prompt guidance for colonist names, with <paramref name="originCount"/>
    /// origins drawn at random (varied, readable, slightly exotic, never sci-fi jargon).
    /// </summary>
    public static string ColonistNameGuidance(int originCount)
    {
        var picked = new List<string>();
        while (picked.Count < originCount && picked.Count < NameOrigins.Length)
        {
            string o = NameOrigins[Random.Range(0, NameOrigins.Length)];
            if (!picked.Contains(o)) picked.Add(o);
        }
        return "Noms de colons CREDIBLES : un prenom et un nom de famille humains. Les colons " +
               "descendent de peuples de toute la Terre, melanges depuis le voyage : pour ces " +
               "fiches, inspire-toi d'origines " + string.Join(", ", picked.ToArray()) + " (une " +
               "origine differente par PNJ, prenom et nom peuvent venir de deux origines). Une " +
               "legere variation d'orthographe est bienvenue (noms meles depuis des generations, orthographe simplifiee, " +
               "contraction), mais le nom reste facile a lire et a prononcer. Evite les noms " +
               "francais ou quebecois les plus courants (Dubois, Tremblay, Gagnon, Martin, Bernard, " +
               "Roy, Gaston...). Pas d'apostrophe dans le nom, pas " +
               "d'enchainement de sonorites Z/X/K, pas d'epithete grandiloquente.";
    }

    /// <summary>
    /// Comparison key: lower case, no accents, letters and digits only
    /// ("Zoé  Marsan" and "zoe marsan" are the same name).
    /// </summary>
    public static string Key(string name)
    {
        if (string.IsNullOrEmpty(name)) return "";
        string decomposed = name.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (char c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    /// <summary>Keys of the names of every NPC currently in the scene.</summary>
    public static HashSet<string> CollectTaken()
    {
        var taken = new HashSet<string>();
        foreach (NPC npc in Object.FindObjectsByType<NPC>(FindObjectsSortMode.None))
            if (!string.IsNullOrEmpty(npc.npcName)) taken.Add(Key(npc.npcName));
        return taken;
    }

    /// <summary>
    /// Removes the quotes and stray punctuation the AI sometimes leaves in a name
    /// (e.g. <c>Jérome "Léger-Espace</c>) and collapses spaces.
    /// </summary>
    public static string Clean(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        string s = raw.Replace("\"", " ").Replace("«", " ").Replace("»", " ")
                      .Replace("“", " ").Replace("”", " ").Replace("*", " ");
        s = Regex.Replace(s, @"\s+", " ").Trim(' ', '.', ',', ';', ':', '-');
        return s;
    }

    /// <summary>Comparison key of the first name ("Zoé Marsan" -> "zoe").</summary>
    public static string FirstNameKey(string name)
    {
        if (string.IsNullOrEmpty(name)) return "";
        return Key(name.Trim().Split(' ')[0]);
    }

    /// <summary>First-name keys of every NPC currently in the scene.</summary>
    public static HashSet<string> CollectTakenFirstNames()
    {
        var taken = new HashSet<string>();
        foreach (NPC npc in Object.FindObjectsByType<NPC>(FindObjectsSortMode.None))
            if (!string.IsNullOrEmpty(npc.npcName)) taken.Add(FirstNameKey(npc.npcName));
        return taken;
    }

    /// <summary>
    /// Like <see cref="MakeUnique(string, HashSet{string})"/>, and also gives a new
    /// first name (same family name) when the first name is already worn by
    /// another NPC. <paramref name="genderHint"/> (role + description) picks a
    /// female, male or neutral replacement. Adds the result to both sets.
    /// </summary>
    public static string MakeUnique(string name, HashSet<string> taken, HashSet<string> takenFirstNames, string genderHint)
    {
        if (string.IsNullOrEmpty(name)) return name;
        if (takenFirstNames != null && takenFirstNames.Contains(FirstNameKey(name)))
        {
            string[] parts = name.Trim().Split(new[] { ' ' }, 2);
            string family = parts.Length > 1 ? parts[1] : "";
            string[] pool = PoolFor(GuessGender(genderHint));
            int start = Random.Range(0, pool.Length);
            for (int i = 0; i < pool.Length; i++)
            {
                string first = pool[(start + i) % pool.Length];
                if (takenFirstNames.Contains(Key(first))) continue;
                name = family.Length > 0 ? first + " " + family : first;
                break;
            }
            // Every replacement is taken (40+ NPCs): keep the repeated first name.
        }
        name = SpreadFamilyName(name, taken);
        string unique = MakeUnique(name, taken);
        if (takenFirstNames != null) takenFirstNames.Add(FirstNameKey(unique));
        return unique;
    }

    /// <summary>
    /// A family name already worn by <see cref="MaxSameFamily"/> NPCs of the scene is swapped for one nobody
    /// wears (small models repeat the same few: Dubois ×4, Tremblay ×3). The first name is kept.
    /// </summary>
    static string SpreadFamilyName(string name, HashSet<string> taken)
    {
        string[] parts = name.Trim().Split(new[] { ' ' }, 2);
        if (parts.Length < 2) return name;
        Dictionary<string, int> counts = FamilyCounts();
        if (!counts.TryGetValue(Key(parts[1]), out int n) || n < MaxSameFamily) return name;
        int start = Random.Range(0, FamilyNames.Length);
        for (int i = 0; i < FamilyNames.Length; i++)
        {
            string family = FamilyNames[(start + i) % FamilyNames.Length];
            if (counts.ContainsKey(Key(family))) continue;
            string candidate = parts[0] + " " + family;
            if (taken == null || !taken.Contains(Key(candidate))) return candidate;
        }
        return name;
    }

    /// <summary>How many NPCs of the scene wear each family name (key of everything after the first name).</summary>
    static Dictionary<string, int> FamilyCounts()
    {
        var counts = new Dictionary<string, int>();
        foreach (NPC npc in Object.FindObjectsByType<NPC>(FindObjectsSortMode.None))
        {
            if (string.IsNullOrEmpty(npc.npcName)) continue;
            string[] parts = npc.npcName.Trim().Split(new[] { ' ' }, 2);
            if (parts.Length < 2) continue;
            string k = Key(parts[1]);
            counts[k] = counts.TryGetValue(k, out int c) ? c + 1 : 1;
        }
        return counts;
    }

    /// <summary>'f' (female), 'm' (male) or 'n' (unknown), from French role/description words.</summary>
    public static char GuessGender(string text)
    {
        if (string.IsNullOrEmpty(text)) return 'n';
        string t = " " + Regex.Replace(RemoveAccents(text).ToLowerInvariant(), @"[^a-z]+", " ") + " ";
        int f = 0, m = 0;
        // Pronouns weigh more than a role word (« éleveur » for a woman: « elle élève... »).
        foreach (string w in FemaleMarkers) if (t.Contains(" " + w + " ")) f += w == "elle" ? 2 : 1;
        foreach (string w in MaleMarkers) if (t.Contains(" " + w + " ")) m += w == "il" ? 2 : 1;
        if (f > m) return 'f';
        if (m > f) return 'm';
        return 'n';
    }

    static readonly string[] FemaleMarkers =
    {
        "elle", "une", "herboriste", "guerisseuse", "marchande", "fermiere", "cultivatrice",
        "eleveuse", "fouilleuse", "gardienne", "tisserande", "boulangere", "meuniere",
        "veuve", "mere", "fille", "soeur", "vieille", "femme", "chasseuse", "forgeronne",
        "pecheuse", "conteuse", "voyageuse", "negociante", "intendante", "palefreniere",
        "charpentiere", "sage femme", "pretresse", "matrone", "couturiere", "potiere"
    };

    static readonly string[] MaleMarkers =
    {
        "il", "un", "homme", "fermier", "cultivateur", "eleveur", "fouilleur", "gardien", "tisserand",
        "boulanger", "meunier", "veuf", "pere", "fils", "frere", "vieil", "vieux", "chasseur",
        "forgeron", "pecheur", "conteur", "voyageur", "negociant", "intendant", "palefrenier",
        "charpentier", "pretre", "moine", "charretier", "charron", "potier", "marchand", "guerisseur"
    };

    /// <summary>'f' or 'm' if the first name of <paramref name="name"/> is in a gendered pool, else 'n'.</summary>
    public static char GenderOfFirstName(string name)
    {
        string first = FirstNameKey(name);
        if (first.Length == 0) return 'n';
        foreach (string f in FemaleFirstNames) if (Key(f) == first) return 'f';
        foreach (string m in MaleFirstNames) if (Key(m) == first) return 'm';
        return 'n';
    }

    /// <summary>A new colonist name ('f' or 'm' first name, a family name), unique among the NPCs of the scene.</summary>
    public static string NewColonistName(char gender)
    {
        string[] pool = PoolFor(gender);
        string name = pool[Random.Range(0, pool.Length)] + " " + FamilyNames[Random.Range(0, FamilyNames.Length)];
        return MakeUnique(name, CollectTaken(), CollectTakenFirstNames(), gender == 'f' ? "elle" : gender == 'm' ? "il" : "");
    }

    static string[] PoolFor(char gender)
    {
        if (gender == 'f') return FemaleFirstNames;
        if (gender == 'm') return MaleFirstNames;
        return NeutralFirstNames;
    }

    static string RemoveAccents(string s)
    {
        string decomposed = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (char c in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString();
    }

    /// <summary>
    /// Returns <paramref name="name"/> if no NPC uses it yet, otherwise the same
    /// first name with a free family name. Adds the result to <paramref name="taken"/>.
    /// </summary>
    public static string MakeUnique(string name, HashSet<string> taken)
    {
        if (!taken.Contains(Key(name)))
        {
            taken.Add(Key(name));
            return name;
        }

        string firstName = name.Split(' ')[0];
        int start = Random.Range(0, FamilyNames.Length);
        for (int i = 0; i < FamilyNames.Length; i++)
        {
            string candidate = firstName + " " + FamilyNames[(start + i) % FamilyNames.Length];
            if (taken.Add(Key(candidate))) return candidate;
        }
        // Every simple combination is taken (very unlikely): double-barrelled name.
        for (int i = 0; i < FamilyNames.Length; i++)
        {
            for (int j = 0; j < FamilyNames.Length; j++)
            {
                if (i == j) continue;
                string candidate = firstName + " " + FamilyNames[i] + "-" + FamilyNames[j];
                if (taken.Add(Key(candidate))) return candidate;
            }
        }
        return name; // unreachable in practice
    }
}
