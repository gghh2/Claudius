using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

/// <summary>
/// Words of an item id for word-based tables (<see cref="QuestStoreYield"/>, <see cref="ShopGoods"/>):
/// lower case, accents removed, split on anything but letters and digits, a plural « s » / « x »
/// dropped except on words that end that way in the singular (« bois », « ours »...).
/// </summary>
public static class ItemWords
{
    static readonly HashSet<string> NotPlurals = new HashSet<string> { "bois", "ours", "noix", "pois", "riz", "poids", "mais", "silex" };

    /// <summary>« Fagots_de_Bois » -> { "fagot", "de", "bois" }.</summary>
    public static List<string> Tokens(string id)
    {
        var list = new List<string>();
        if (string.IsNullOrEmpty(id)) return list;
        string d = id.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (char ch in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : ' ');
        }
        foreach (string p in sb.ToString().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            list.Add(p.Length > 3 && !NotPlurals.Contains(p) && (p.EndsWith("s") || p.EndsWith("x")) ? p.Substring(0, p.Length - 1) : p);
        return list;
    }

    /// <summary>True if every word of <paramref name="words"/> is in <paramref name="tokens"/>.</summary>
    public static bool ContainsAll(List<string> tokens, string[] words)
    {
        foreach (string w in words)
            if (!tokens.Contains(w)) return false;
        return true;
    }
}
