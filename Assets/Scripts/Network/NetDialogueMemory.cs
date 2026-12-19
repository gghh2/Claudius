using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>
/// « Who said what » in an NPC's memory when several players talk to it (lot mp_dialogue, ETUDE_MULTIJOUEUR §4.5).
/// In a session, a player's line is stored with its name in front (« [[Léa]] Bonjour »), in the NPC's memory only
/// (<see cref="NPCMemoryStore.RecordTurn"/>): the NPC's own lines are stored as before and belong to the player they
/// answer. When a conversation is built, the current speaker's turns stay plain player / NPC messages; another
/// player's turns become one context line (« Plus tôt, vous avez parlé avec un autre voyageur, Léa... »).
/// Solo never tags anything: a solo game builds the very same prompt. Untagged turns (solo, or before the session)
/// belong to the owner of the save, the host.
/// </summary>
public static class NetDialogueMemory
{
    static readonly Regex TagRx = new Regex(@"^\[\[([^\[\]]{1,40})\]\] ?");

    /// <summary>A name as it sits in a tag (no brackets).</summary>
    public static string Clean(string name) =>
        string.IsNullOrWhiteSpace(name) ? "" : name.Replace('[', '(').Replace(']', ')').Trim();

    public static string Tag(string message, string speaker)
    {
        string who = Clean(speaker);
        if (string.IsNullOrEmpty(message) || who.Length == 0) return message;
        return $"[[{who}]] {message}";
    }

    /// <summary>The local player's line: tagged with its name in a session, unchanged in solo.</summary>
    public static string TagLocal(string message) => NetSession.IsActive ? Tag(message, NetSession.LocalName) : message;

    /// <summary>The speaker of a tagged player line, else null; <paramref name="text"/> is the line without its tag.</summary>
    public static string SpeakerOf(OpenAIMessage m, out string text)
    {
        text = m != null ? m.content : null;
        if (m == null || m.role != "user" || string.IsNullOrEmpty(m.content)) return null;
        Match match = TagRx.Match(m.content);
        if (!match.Success) return null;
        text = m.content.Substring(match.Length);
        return match.Groups[1].Value;
    }

    public static bool HasTags(List<OpenAIMessage> turns)
    {
        if (turns == null) return false;
        foreach (OpenAIMessage m in turns) if (SpeakerOf(m, out _) != null) return true;
        return false;
    }

    /// <summary>The NPC knows <paramref name="speaker"/>: one of his lines is in its memory, or its summary names him.</summary>
    public static bool Knows(NPCMemoryEntry entry, string speaker)
    {
        string who = Clean(speaker);
        if (entry == null || who.Length == 0) return false;
        foreach (OpenAIMessage m in entry.turns)
            if (SpeakerOf(m, out _) == who) return true;
        return !string.IsNullOrEmpty(entry.summary) && entry.summary.Contains(who);
    }

    /// <summary>
    /// The turns as <paramref name="speaker"/> must see them: his own as messages (tag removed), each run of another
    /// player's turns as one system line. <paramref name="speakerOwnsUntagged"/>: the speaker is the save owner (host,
    /// solo), whose lines are untagged or tagged <paramref name="ownerName"/>.
    /// </summary>
    public static List<OpenAIMessage> ForSpeaker(List<OpenAIMessage> turns, string speaker, bool speakerOwnsUntagged, string ownerName)
    {
        var result = new List<OpenAIMessage>();
        if (turns == null || turns.Count == 0) return result;
        string me = Clean(speaker), owner = Clean(ownerName);
        int n = turns.Count;

        // Owner of each turn: a player line its tag ("" = untagged); an NPC line the player of the next player line
        // (the one it greets or answers before), else of the previous one.
        var owners = new string[n];
        for (int i = 0; i < n; i++)
            if (turns[i] != null && turns[i].role == "user") owners[i] = SpeakerOf(turns[i], out _) ?? "";
        string previous = null;
        for (int i = 0; i < n; i++)
        {
            if (owners[i] != null) { previous = owners[i]; continue; }
            bool nextIsPlayer = i + 1 < n && owners[i + 1] != null;
            owners[i] = nextIsPlayer ? owners[i + 1] : previous ?? "";
        }

        bool Own(string o) => o.Length == 0 ? speakerOwnsUntagged : o == me || (speakerOwnsUntagged && o == owner);

        int k = 0;
        while (k < n)
        {
            OpenAIMessage m = turns[k];
            if (m == null) { k++; continue; }
            if (Own(owners[k]))
            {
                string speakerTag = SpeakerOf(m, out string text);
                result.Add(speakerTag == null ? m : new OpenAIMessage(m.role, text));
                k++;
                continue;
            }
            string other = owners[k];
            string who = other.Length == 0 ? (owner.Length > 0 ? owner : "un autre voyageur") : other;
            var sb = new StringBuilder($"Plus tôt, vous avez parlé avec un autre voyageur, {who} (ce n'est pas votre interlocuteur actuel) :");
            while (k < n && turns[k] != null && !Own(owners[k]) && owners[k] == other)
            {
                SpeakerOf(turns[k], out string line);
                sb.Append('\n').Append(turns[k].role == "user" ? who : "Vous").Append(" : ").Append(line);
                k++;
            }
            result.Add(new OpenAIMessage("system", sb.ToString()));
        }
        return result;
    }

    /// <summary>The line telling the NPC who talks to it (session only), and who else is on the planet.</summary>
    public static string SpeakerLine(string speaker, List<string> others)
    {
        string who = Clean(speaker);
        if (who.Length == 0) return null;
        var sb = new StringBuilder($"INTERLOCUTEUR : le voyageur qui vous parle maintenant s'appelle {who} ; vous pouvez l'appeler par son nom.");
        if (others != null && others.Count > 0)
            sb.Append($" D'autres voyageurs de son groupe sont sur la planète ({string.Join(", ", others)}) ; ils ne prennent pas part à cette conversation.");
        return sb.ToString();
    }
}
