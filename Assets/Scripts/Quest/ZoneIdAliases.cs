using System.Collections.Generic;

/// <summary>
/// Zone ids renamed by the de-sci-fi pass (2026-12-14, PLAN_retrait_scifi.md § 3).
/// Old saves, old scene values and LLM habits still use the old ids: every
/// zone-id comparison goes through <see cref="Canonical"/>, so an old id and
/// its new id designate the same zone, before and after the scene migration.
/// </summary>
public static class ZoneIdAliases
{
    // Keys are NormalizeForMatch forms (lower case, no accents, separators as spaces).
    static readonly Dictionary<string, string> OldToNew = new Dictionary<string, string>
    {
        { "hangar", "grange" },
        { "local ingenieur", "forge" },
        { "security area", "poste_de_garde" },
        { "laboratoire principal", "herboristerie" },
        { "baie medical", "maison_du_guerisseur" },
        { "baie medicale", "maison_du_guerisseur" },
        { "entrepot", "grenier" },
    };

    /// <summary>New id of a renamed zone; any other id is returned unchanged.</summary>
    public static string Resolve(string zoneId)
    {
        if (string.IsNullOrWhiteSpace(zoneId)) return zoneId;
        string mapped;
        return OldToNew.TryGetValue(QuestTokenDetector.NormalizeForMatch(zoneId), out mapped) ? mapped : zoneId;
    }

    /// <summary>Comparison key: alias resolved, then case/accent/separator-insensitive.</summary>
    public static string Canonical(string zoneId)
    {
        return QuestTokenDetector.NormalizeForMatch(Resolve(zoneId));
    }

    /// <summary>True if both ids designate the same zone (old or new id).</summary>
    public static bool Same(string a, string b)
    {
        string ka = Canonical(a);
        return ka.Length > 0 && ka == Canonical(b);
    }

    /// <summary>
    /// Zone type named by a rustic word of the new vocabulary (grange, forge...),
    /// or null. Checked before the generic keywords of ParseZoneType, where
    /// "maison_du_guerisseur" would otherwise read as Residential.
    /// </summary>
    public static QuestZoneType? TypeForRusticWord(string normalized)
    {
        if (string.IsNullOrEmpty(normalized)) return null;
        if (ContainsAny(normalized, "guerisseu", "rebouteu", "sage femme")) return QuestZoneType.MedicalBay;
        if (ContainsAny(normalized, "herboris", "naturalist", "botani")) return QuestZoneType.Laboratory;
        if (ContainsAny(normalized, "poste de garde", "tour de guet", "guetteu")) return QuestZoneType.SecurityArea;
        if (ContainsAny(normalized, "grange", "etable", "ecurie", "palefrenier", "bouvier", "charretier")) return QuestZoneType.Hangar;
        if (ContainsAny(normalized, "forge", "enclume", "charron", "retameu")) return QuestZoneType.Engineering;
        if (ContainsAny(normalized, "grenier", "silo", "meunier", "grain")) return QuestZoneType.Storage;
        return null;
    }

    static bool ContainsAny(string text, params string[] words)
    {
        foreach (string w in words)
            if (text.Contains(w)) return true;
        return false;
    }
}
