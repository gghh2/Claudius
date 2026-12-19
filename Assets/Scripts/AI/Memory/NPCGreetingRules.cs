// Assets/Scripts/AI/Memory/NPCGreetingRules.cs
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

/// <summary>
/// One greeting a day. The first talk of the game day with someone opens with a greeting;
/// the next ones open with a plain « Oui ? » and no repeat of what the NPC already said.
/// Holds the daily talk count (per interlocutor, <see cref="NPCDailyTalk"/>), the prompt lines
/// that say so, the anti-repeat block, and the code safety net that strips a greeting the
/// model wrote anyway (small local models ignore the rule now and then).
/// </summary>
public static class NPCGreetingRules
{
    /// <summary>
    /// The interlocutor of the local game. Co-op (ADR 0003): the speaker will come from the
    /// caller (PlayerRegistry), so each player gets its own greeting of the day.
    /// </summary>
    public const string LocalSpeaker = "local";

    /// <summary>Last NPC lines listed as « do not repeat ».</summary>
    const int AntiRepeatLines = 3;
    const int AntiRepeatChars = 160;

    /// <summary>Welcome of a later talk the same day. Starts with a scaffold prefix (NPCMemoryStore.IsScaffold).</summary>
    public const string ReturnSameDayWelcome =
        "Le joueur revient vous parler : vous vous êtes déjà parlé aujourd'hui. " + NoGreetingRule;

    /// <summary>Appended to the quest welcomes of a later talk the same day.</summary>
    public const string NoGreetingRule =
        "Ne le saluez PAS (ni bonjour, ni bonsoir, ni bienvenue, ni « comment s'est passée votre journée »). " +
        "Reprenez d'un mot, comme « Oui ? », « Encore vous ? » ou « Alors ? », puis une ou deux phrases neuves " +
        "sur ce qui compte maintenant.";

    // Leading greeting: « Bonjour », « Re-bonjour à vous, voyageur ! », « Bienvenue, l'ami. »...
    static readonly Regex LeadingGreeting = new Regex(
        @"^\s*(?:ah\s*,?\s*|oh\s*,?\s*)?(?:re-?bonjour|bonjour|bonsoir|salut|bienvenue)" +
        @"(?:\s+(?:à\s+vous|à\s+toi|de\s+nouveau|à\s+nouveau|encore))?" +
        @"(?:\s*,?\s*(?:cher\s+|chère\s+|mon\s+|ma\s+|jeune\s+)?(?:voyageur|voyageuse|l'ami|l’ami|ami|amie|étranger|étrangère|nouvel\s+arrivant|camarade)" +
        @"(?:\s+(?:de\s+nouveau|à\s+nouveau|encore))?)?" +
        @"\s*[!.,;…]+\s*",
        RegexOptions.IgnoreCase);

    // Small talk that usually follows the greeting: « Comment s'est passée votre journée ? »
    static readonly Regex LeadingSmallTalk = new Regex(
        @"^\s*comment\s+(?:allez-vous|vas-tu|ça\s+va|ca\s+va|se\s+passe\s+(?:votre|ta)\s+journée|s'est\s+passée\s+(?:votre|ta)\s+journée|s’est\s+passée\s+(?:votre|ta)\s+journée)[^?]{0,30}\?\s*",
        RegexOptions.IgnoreCase);

    // ───────────────────────── Daily count ─────────────────────────

    /// <summary>The talks of <paramref name="speaker"/> with this NPC today, or null if none yet.</summary>
    public static NPCDailyTalk Today(NPCMemoryEntry entry, string speaker, int day)
    {
        if (entry == null || entry.dailyTalks == null) return null;
        foreach (NPCDailyTalk t in entry.dailyTalks)
            if (t != null && t.speaker == speaker && t.day == day && t.count > 0) return t;
        return null;
    }

    /// <summary>Counts one more talk today (older days are dropped).</summary>
    public static void MarkTalk(NPCMemoryEntry entry, string speaker, int day, float nowMinutes)
    {
        if (entry == null) return;
        if (entry.dailyTalks == null) entry.dailyTalks = new List<NPCDailyTalk>();
        entry.dailyTalks.RemoveAll(t => t == null || t.day != day);
        NPCDailyTalk today = Today(entry, speaker, day);
        if (today == null)
        {
            today = new NPCDailyTalk { speaker = speaker, day = day, firstMinutes = nowMinutes };
            entry.dailyTalks.Add(today);
        }
        today.count++;
        today.lastMinutes = nowMinutes;
    }

    // ───────────────────────── Prompt ─────────────────────────

    /// <summary>« Vous avez déjà parlé avec lui aujourd'hui : 3 fois, la première à 08:12, la dernière à 10:05 (il y a 15 minutes). »</summary>
    public static string TodayLine(NPCDailyTalk today, float nowMinutes)
    {
        if (today == null || today.count <= 0) return null;
        var sb = new StringBuilder("AUJOURD'HUI : vous avez déjà parlé avec le voyageur qui vous parle ");
        if (today.count == 1) sb.Append("une fois, à ");
        else sb.Append(today.count).Append(" fois, la première à ").Append(ClockLabel(today.firstMinutes)).Append(", la dernière à ");
        sb.Append(ClockLabel(today.lastMinutes))
          .Append(" (").Append(NPCMemoryStore.FormatAgo(nowMinutes - today.lastMinutes)).Append("). ")
          .Append("Vous vous êtes donc déjà salués : ne le saluez plus aujourd'hui.");
        return sb.ToString();
    }

    /// <summary>The NPC's last lines (newest last), to be neither repeated nor paraphrased.</summary>
    public static string AntiRepeatBlock(List<OpenAIMessage> turns)
    {
        if (turns == null) return null;
        var lines = new List<string>();
        for (int i = turns.Count - 1; i >= 0 && lines.Count < AntiRepeatLines; i--)
            if (turns[i] != null && turns[i].role == "assistant" && !string.IsNullOrWhiteSpace(turns[i].content))
                lines.Insert(0, NPCMemoryStore.Truncate(turns[i].content.Trim(), AntiRepeatChars));
        if (lines.Count == 0) return null;
        var sb = new StringBuilder("VOS DERNIÈRES RÉPLIQUES À CE VOYAGEUR (il les a déjà entendues) : ");
        foreach (string l in lines) sb.Append("« ").Append(l).Append(" » ");
        sb.Append("Ne les répétez pas et ne les paraphrasez pas : ni la même salutation, ni les mêmes conseils, ni la même question. Dites autre chose.");
        return sb.ToString();
    }

    /// <summary>
    /// Verbatim turns minus the welcomes the player never answered: they are what a small
    /// model copies when it greets again (an assistant line with no player line on either side).
    /// </summary>
    public static List<OpenAIMessage> WithoutUnansweredWelcomes(List<OpenAIMessage> turns)
    {
        var result = new List<OpenAIMessage>();
        if (turns == null) return result;
        for (int i = 0; i < turns.Count; i++)
        {
            OpenAIMessage m = turns[i];
            if (m == null) continue;
            bool afterPlayer = i > 0 && turns[i - 1] != null && turns[i - 1].role == "user";
            bool answered = i + 1 < turns.Count && turns[i + 1] != null && turns[i + 1].role == "user";
            if (m.role == "assistant" && !afterPlayer && !answered) continue;
            result.Add(m);
        }
        return result;
    }

    // ───────────────────────── Safety net ─────────────────────────

    /// <summary>A welcome that shares this much of the words of an earlier line repeats it.</summary>
    const float RepeatOverlap = 0.7f;
    const int RepeatMinWords = 4;
    const int RepeatLinesChecked = 4;

    /// <summary>
    /// True when <paramref name="reply"/> only says again one of the NPC's last lines (F7 BUG-20261218-115550 / 115637:
    /// « Alors ? J'ai vu des traces de raptors... » at every welcome). Words of 4+ letters, accents and case ignored:
    /// most of the shorter line's words are in the other one.
    /// </summary>
    public static bool RepeatsRecentLine(string reply, List<OpenAIMessage> turns)
    {
        if (string.IsNullOrWhiteSpace(reply) || turns == null) return false;
        HashSet<string> said = Words(reply);
        if (said.Count < RepeatMinWords) return false;
        int checkedLines = 0;
        for (int i = turns.Count - 1; i >= 0 && checkedLines < RepeatLinesChecked; i--)
        {
            OpenAIMessage m = turns[i];
            if (m == null || m.role != "assistant" || string.IsNullOrWhiteSpace(m.content)) continue;
            checkedLines++;
            HashSet<string> before = Words(m.content);
            if (before.Count < RepeatMinWords) continue;
            int common = 0;
            foreach (string w in before) if (said.Contains(w)) common++;
            if (common >= RepeatOverlap * Mathf.Min(said.Count, before.Count)) return true;
        }
        return false;
    }

    static HashSet<string> Words(string text)
    {
        var set = new HashSet<string>();
        foreach (string w in QuestTokenDetector.NormalizeForMatch(text).Split(' '))
            if (w.Length >= 4) set.Add(w);
        return set;
    }

    /// <summary>
    /// Removes a greeting (and the small talk right after it) at the head of a reply.
    /// Returns the reply unchanged when it does not start with a greeting; « Oui ? » if nothing else is left.
    /// </summary>
    public static string StripLeadingGreeting(string reply, out bool stripped)
    {
        stripped = false;
        if (string.IsNullOrWhiteSpace(reply)) return reply;
        Match g = LeadingGreeting.Match(reply);
        if (!g.Success) return reply;
        string rest = reply.Substring(g.Length);
        Match s = LeadingSmallTalk.Match(rest);
        if (s.Success) rest = rest.Substring(s.Length);
        rest = rest.TrimStart();
        stripped = true;
        if (rest.Length == 0) return "Oui ?";
        return char.ToUpperInvariant(rest[0]) + rest.Substring(1);
    }

    static string ClockLabel(float totalMinutes)
    {
        int minuteOfDay = Mathf.FloorToInt(Mathf.Repeat(totalMinutes, 24f * 60f));
        return $"{minuteOfDay / 60:00}:{minuteOfDay % 60:00}";
    }
}
