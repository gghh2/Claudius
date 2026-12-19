// Assets/Scripts/AI/Core/ChatReplyCleaner.cs
using System.Text.RegularExpressions;

/// <summary>
/// Deterministic clean-up of a chat reply: small local models sometimes wrap
/// the NPC's line in a stage direction and quotes
/// (« Je le regarde avec méfiance. "Certes, …" »). Only clear-cut patterns
/// are touched; anything ambiguous is returned unchanged.
/// </summary>
public static class ChatReplyCleaner
{
    const int MinSpokenChars = 15;

    // Leading action between asterisks or parentheses: « *hoche la tête* Bonjour. »
    static readonly Regex LeadingAction = new Regex(@"^(?:\*[^*\n]{1,120}\*|\([^()\n]{1,80}\))\s+(?=\S)");

    // Narration (no quote, ends a sentence) then ONE quoted block up to the end.
    static readonly Regex NarrationThenQuote = new Regex(
        "^(?<pre>[^\"«»“”\n]{3,160}?[.…!])\\s*" +
        "(?:\"(?<body>[^\"]+)\"|«\\s*(?<body>[^«»]+?)\\s*»|“(?<body>[^“”]+)”)\\s*$");

    // The whole reply is one quoted block.
    static readonly Regex WholeQuoted = new Regex(
        "^\\s*(?:\"(?<body>[^\"]+)\"|«\\s*(?<body>[^«»]+?)\\s*»|“(?<body>[^“”]+)”)\\s*$");

    // The narration must look like an action by the NPC (1st or 3rd person).
    static readonly Regex NarrationStart = new Regex(@"^(?:je|j['’]|il|elle)\b", RegexOptions.IgnoreCase);

    // Speaker label the model wrote itself: « Joueur : … », « **Ewan :** … » (qwen2.5:7b, banc du 19 déc.).
    static readonly Regex GenericSpeaker = new Regex(@"^\**\s*(?:Le joueur|Joueur|Player|PNJ|NPC)\s*\**\s*:\s*\**\s*", RegexOptions.IgnoreCase);

    /// <summary>Returns the spoken line only; the input unchanged when the pattern is unclear.</summary>
    public static string Clean(string reply) => Clean(reply, null);

    /// <summary>Same, also removing a leading « name : » label for <paramref name="speakerName"/>.</summary>
    public static string Clean(string reply, string speakerName)
    {
        if (string.IsNullOrWhiteSpace(reply)) return reply;
        string s = StripSpeakerLabel(reply.Trim(), speakerName);

        Match action = LeadingAction.Match(s);
        if (action.Success && s.Length - action.Length >= MinSpokenChars)
            s = s.Substring(action.Length).TrimStart();

        Match narrated = NarrationThenQuote.Match(s);
        if (narrated.Success && NarrationStart.IsMatch(narrated.Groups["pre"].Value.Trim())
            && narrated.Groups["body"].Value.Trim().Length >= MinSpokenChars)
            return narrated.Groups["body"].Value.Trim();

        Match quoted = WholeQuoted.Match(s);
        if (quoted.Success && quoted.Groups["body"].Value.Trim().Length >= MinSpokenChars)
            return quoted.Groups["body"].Value.Trim();

        return s;
    }

    static string StripSpeakerLabel(string s, string speakerName)
    {
        Match m = GenericSpeaker.Match(s);
        if (!m.Success && !string.IsNullOrWhiteSpace(speakerName))
        {
            string full = Regex.Escape(speakerName.Trim());
            string first = Regex.Escape(speakerName.Trim().Split(' ')[0]);
            m = Regex.Match(s, @"^\**\s*(?:" + full + "|" + first + @")\s*\**\s*:\s*\**\s*", RegexOptions.IgnoreCase);
        }
        if (m.Success && s.Length - m.Length >= MinSpokenChars) return s.Substring(m.Length).TrimStart();
        return s;
    }
}
