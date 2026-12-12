using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

/// <summary>
/// Decoupe une reponse IA au format "une fiche par ligne, champs separes
/// par '|'" (PNJ generes, catalogues de boutique...). Tolere les puces et
/// numerotations que les petits modeles ajoutent malgre la consigne.
/// </summary>
public static class AILineParser
{
    static readonly Regex LeadingBullet = new Regex(@"^[-*•\d]+[\.\)]?\s*", RegexOptions.Compiled);
    static readonly char[] LineBreaks = { '\n', '\r' };

    /// <summary>
    /// Retourne, pour chaque ligne exploitable, ses champs bruts (non trimmes).
    /// Les lignes ayant moins de <paramref name="minFields"/> champs sont ignorees.
    /// </summary>
    public static IEnumerable<string[]> ParseFields(string raw, int minFields)
    {
        if (string.IsNullOrWhiteSpace(raw)) yield break;

        foreach (var rawLine in raw.Split(LineBreaks, StringSplitOptions.RemoveEmptyEntries))
        {
            string line = LeadingBullet.Replace(rawLine.Trim(), "").Trim();
            if (line.Length == 0) continue;

            var parts = line.Split('|');
            if (parts.Length < minFields) continue;

            yield return parts;
        }
    }
}
