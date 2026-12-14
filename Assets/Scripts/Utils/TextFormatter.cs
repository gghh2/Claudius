using UnityEngine;

public static class TextFormatter
{
    /// <summary>
    /// Formate un nom en remplaçant les underscores par des espaces et en appliquant une capitalisation appropriée
    /// </summary>
    public static string FormatName(string rawName)
    {
        if (string.IsNullOrEmpty(rawName))
            return rawName;
        
        // Remplace les underscores par des espaces
        string formatted = rawName.Replace('_', ' ');
        string source = formatted; // original casing, for names such as « M'Korv »
        
        // Applique une capitalisation "Title Case" (première lettre de chaque mot en majuscule)
        formatted = System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(formatted.ToLower());

        // French title case: articles and prepositions stay lower case except as
        // the first word (« Note du cartographe » -> « Note du Cartographe »,
        // « Combe du Rugissement », « Pierre d'Ambre »).
        formatted = LowerFrenchMinorWords(formatted, source);
        
        // Gère les cas spéciaux (optionnel)
        formatted = HandleSpecialCases(formatted);
        
        return formatted;
    }
    
    /// <summary>
    /// Formate spécifiquement pour les descriptions (première lettre en majuscule seulement)
    /// </summary>
    public static string FormatDescription(string rawText)
    {
        if (string.IsNullOrEmpty(rawText))
            return rawText;
        
        // Remplace les underscores par des espaces
        string formatted = rawText.Replace('_', ' ');
        
        // Première lettre en majuscule, le reste en minuscule
        if (formatted.Length > 0)
        {
            formatted = char.ToUpper(formatted[0]) + formatted.Substring(1).ToLower();
        }
        
        return formatted;
    }
    
    static readonly System.Collections.Generic.HashSet<string> FrenchMinorWords =
        new System.Collections.Generic.HashSet<string>
        { "de", "du", "des", "la", "le", "les", "et", "à", "au", "aux", "en", "sur", "sous", "un", "une" };

    /// <summary>
    /// After ToTitleCase: minor words back to lower case (never the first word),
    /// elisions « D'ambre » / « L'oratoire » -> « d'Ambre » / « l'Oratoire »
    /// (« L'Oratoire » when first). Other apostrophes (alien names) : see
    /// <see cref="NameAfterApostrophe"/>. Display only: never compare formatted names.
    /// </summary>
    static string LowerFrenchMinorWords(string titleCased, string source)
    {
        string[] words = titleCased.Split(' ');
        string[] sourceWords = source.Split(' ');
        bool sourceAllLower = source == source.ToLowerInvariant();
        for (int i = 0; i < words.Length; i++)
        {
            string w = words[i];
            if (w.Length == 0) continue;
            string lower = w.ToLowerInvariant();

            if (i > 0 && FrenchMinorWords.Contains(lower)) { words[i] = lower; continue; }

            // Elision: d' / l' / qu' (straight or typographic apostrophe).
            int apo = w.IndexOfAny(new[] { '\'', '\u2019' });
            if (apo > 0 && apo < w.Length - 1)
            {
                string head = lower.Substring(0, apo);
                if (head == "d" || head == "l" || head == "qu")
                {
                    if (i == 0) head = char.ToUpperInvariant(head[0]) + head.Substring(1);
                    string rest = w.Substring(apo + 1);
                    words[i] = head + w[apo] + char.ToUpper(rest[0]) + rest.Substring(1);
                }
                else if (sourceWords.Length == words.Length && sourceWords[i].Length == w.Length)
                {
                    words[i] = NameAfterApostrophe(w, sourceWords[i], apo, sourceAllLower);
                }
            }
        }
        return string.Join(" ", words);
    }

    /// <summary>
    /// Apostrophe inside a name, not a French elision (« M'Korv », « K'thr »):
    /// - the source carries its own casing (not all lower case): keep the
    ///   segment after the apostrophe as written (« M'Korv », « K'thr »);
    /// - snake_case data (all lower case): capitalise the segment when it
    ///   follows a short prefix (1-2 letters) and has more than 2 letters
    ///   (« m'korv » -> « M'Korv »), so « aujourd'hui » stays as is.
    /// </summary>
    static string NameAfterApostrophe(string titled, string original, int apo, bool sourceAllLower)
    {
        string head = titled.Substring(0, apo + 1);
        string rest = titled.Substring(apo + 1);
        if (!sourceAllLower)
            return head + original.Substring(apo + 1);
        if (apo <= 2 && rest.Length > 2)
            return head + char.ToUpperInvariant(rest[0]) + rest.Substring(1);
        return titled;
    }

    /// <summary>
    /// Gère les cas spéciaux de formatage
    /// </summary>
    private static string HandleSpecialCases(string text)
    {
        // Exemples de cas spéciaux que vous pourriez vouloir gérer
        text = text.Replace(" Ia ", " IA "); // IA au lieu de Ia
        text = text.Replace(" Ai ", " AI "); // AI au lieu de Ai
        text = text.Replace(" Npc ", " NPC "); // NPC au lieu de Npc
        text = text.Replace(" Ui ", " UI "); // UI au lieu de Ui
        
        // Ajoutez d'autres cas selon vos besoins
        
        return text;
    }
}
