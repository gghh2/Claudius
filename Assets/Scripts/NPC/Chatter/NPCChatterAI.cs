using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

/// <summary>
/// Phase B of the NPC chatter (lot 3b): ONE cheap AI call writes the whole exchange (2 to 4 lines,
/// speaker and listener in turn) from both NPCs' role and description, the news they swap and the
/// true facts of their day (<see cref="NPCChatterTopics.Facts"/>): one call per exchange, never per line. Goes through
/// <see cref="AIService.Provider"/> (Ollama or OpenAI). Limits: one call in flight, a global
/// cooldown, a timeout; any failure or odd output returns null and the caller uses the templates.
/// </summary>
public static class NPCChatterAI
{
    public const float CooldownSeconds = 45f;
    public const float TimeoutSeconds = 10f;
    const int MaxTokens = 150;   // up to 4 lines of 14 words
    const float Temperature = 0.85f;
    const int MaxLineLength = 110;
    const int MaxDescriptionLength = 160;

    static bool inFlight;
    static float nextAllowedTime;

    // A line with any of these words is out of the world (no technology for now): template instead.
    // Earth livestock and crops: WorldGrounding.MentionsEarthOnly.
    static readonly string[] OffWorldWords =
    {
        "vaisseau", "laser", "robot", "planète", "planete", "galax", "spatial", "station", "ordinateur",
        "radio", "scanner", "drone", "[", "]",
    };

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { inFlight = false; nextAllowedTime = 0f; }

    /// <summary>A call may start now (provider ready, none in flight, cooldown over).</summary>
    public static bool CanCall =>
        !inFlight && Time.unscaledTime >= nextAllowedTime
        && AIService.Provider != null && AIService.Provider.IsConfigured;

    /// <summary>
    /// Asks the two lines. <paramref name="onDone"/> gets them, or null on timeout, error or a
    /// line that does not fit (the caller then falls back to <see cref="NPCChatterTemplates"/>).
    /// </summary>
    public static IEnumerator Request(NPC speaker, NPC listener, IReadOnlyList<NPCFact> speakerTold,
                                      IReadOnlyList<NPCFact> listenerTold, Action<NPCChatterTemplates.Exchange?> onDone)
        => Request(speaker, listener, speakerTold, listenerTold, null, 2, onDone);

    /// <summary>
    /// Asks <paramref name="lines"/> lines (2 to 4) about the news, else about <paramref name="facts"/>
    /// (true facts of the day, see <see cref="NPCChatterTopics.Facts"/>).
    /// </summary>
    public static IEnumerator Request(NPC speaker, NPC listener, IReadOnlyList<NPCFact> speakerTold,
                                      IReadOnlyList<NPCFact> listenerTold, string facts, int lines,
                                      Action<NPCChatterTemplates.Exchange?> onDone)
    {
        lines = Mathf.Clamp(lines, 2, 4);
        inFlight = true;
        nextAllowedTime = Time.unscaledTime + CooldownSeconds;
        var messages = new List<OpenAIMessage>
        {
            new OpenAIMessage("system", SystemPrompt(speaker.npcName, listener.npcName, lines)),
            new OpenAIMessage("user", UserPrompt(speaker, listener, speakerTold, listenerTold, facts)),
        };
        AIResponse response = null;
        bool done = false;
        float started = Time.unscaledTime;
        IEnumerator call = AIService.Provider.Complete(new AIRequest(messages, Temperature, MaxTokens),
                                                       r => { response = r; done = true; });
        // Driven here (not a separate coroutine) so the timeout simply stops it.
        while (!done && Time.unscaledTime - started < TimeoutSeconds)
        {
            if (!call.MoveNext()) break;
            yield return call.Current;
        }
        inFlight = false;

        NPCChatterTemplates.Exchange? result = null;
        if (done && response != null && response.success) result = Parse(response.text, speaker.npcName, listener.npcName);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.AI))
            Debug.Log($"[Chatter] IA {speaker.npcName} -> {listener.npcName} ({Time.unscaledTime - started:F1} s) : " +
                      (result.HasValue ? $"« {result.Value.first} » / « {result.Value.reply} »" + (result.Value.third != null ? $" / « {result.Value.third} »" : "") + (result.Value.fourth != null ? $" / « {result.Value.fourth} »" : "")
                                       : $"repli sur les phrases simples ({(done ? response?.error ?? "sortie invalide" : "délai dépassé")})"));
        onDone(result);
    }

    static string SystemPrompt(string a, string b, int lines)
    {
        var sb = new StringBuilder();
        sb.Append($"Tu écris une courte conversation de {lines} répliques entre deux colons qui se croisent, dans un monde rustique ")
          .Append("(feux de bois, outils simples, aucune technologie). Ils parlent chacun leur tour, A puis B. Réponds EXACTEMENT sur ")
          .Append(lines).Append(" lignes, sans rien d'autre :\n");
        for (int i = 0; i < lines; i++)
            sb.Append(i % 2 == 0 ? "A: réplique de " + a : "B: réponse de " + b).Append('\n');
        sb.Append("Chaque réplique : 14 mots au plus, en français familier (tutoiement), sans grossièreté, sans guillemets, sans nom de planète. ")
          .Append("Chaque réplique répond à la précédente : une question, une réaction, un conseil, un projet pour demain. ")
          .Append("La première annonce le sujet en clair : on doit comprendre de quoi et d'où il parle sans autre contexte. ")
          .Append("Ne parle QUE des faits donnés dans le message ; n'invente aucune autre nouvelle, aucun nom de personne, aucun lieu.\n")
          .Append(WorldGrounding.ChatterBlock());
        return sb.ToString();
    }

    static string UserPrompt(NPC speaker, NPC listener, IReadOnlyList<NPCFact> speakerTold, IReadOnlyList<NPCFact> listenerTold, string facts)
    {
        var sb = new StringBuilder();
        sb.Append("A = ").Append(Describe(speaker)).Append('\n');
        sb.Append("B = ").Append(Describe(listener)).Append('\n');
        if (GameClock.Instance != null) sb.Append("Moment : ").Append(GameClock.Instance.TimeOfDayLabel()).Append('\n');
        if (speakerTold != null && speakerTold.Count > 0)
            sb.Append("A apprend à B : ").Append(speakerTold[0].text).Append('\n');
        if (listenerTold != null && listenerTold.Count > 0)
            sb.Append("B apprend à A : ").Append(listenerTold[0].text).Append('\n');
        if ((speakerTold == null || speakerTold.Count == 0) && (listenerTold == null || listenerTold.Count == 0))
        {
            if (!string.IsNullOrEmpty(facts)) sb.Append("Pas de nouvelle ; faits vrais du jour : ").Append(facts).Append('\n');
            else
            {
                string day = DayHighlight(listener.npcName);
                sb.Append("Pas de nouvelle : simple bavardage");
                if (day != null) sb.Append(" (aujourd'hui, B ").Append(day).Append(')');
                sb.Append('\n');
            }
        }
        return sb.ToString();
    }

    static string Describe(NPC npc)
    {
        string d = npc.npcDescription ?? "";
        if (d.Length > MaxDescriptionLength) d = d.Substring(0, MaxDescriptionLength) + "…";
        string who = $"{npc.npcName} ({(NPCGender.IsFemale(npc) ? "femme" : "homme")})";
        return string.IsNullOrEmpty(d) ? $"{who}, {npc.npcRole}" : $"{who}, {npc.npcRole} : {d}";
    }

    /// <summary>The freshest day-log line of <paramref name="npcName"/>, or null.</summary>
    public static string DayHighlight(string npcName)
    {
        NPCDayLog log = NPCDayLogs.Get(npcName);
        if (log == null) return null;
        List<string> h = log.Highlights(NPCDayLogs.Now, 1);
        return h.Count > 0 ? h[0] : null;
    }

    static readonly Regex LinePrefix = new Regex(@"^\s*(?:[-*]\s*)?([^:：]{1,40}?)\s*[:：]\s*(.+)$");

    /// <summary>
    /// « A: … » / « B: … » (or the NPCs' names as prefixes, which small models often use) → up to four
    /// lines, A and B in turn; failing that, the first non-empty lines. Null when fewer than two lines fit.
    /// A line that does not fit ends the exchange there (the lines before it are kept).
    /// </summary>
    public static NPCChatterTemplates.Exchange? Parse(string raw, string speakerName, string listenerName)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var tagged = new List<string>();
        var plain = new List<string>();
        bool anyTag = false;
        foreach (string l in raw.Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(l)) continue;
            Match m = LinePrefix.Match(l);
            string who = m.Success ? m.Groups[1].Value.Trim() : null;
            bool isA = who != null && IsSpeaker(who, "A", speakerName);
            bool isB = !isA && who != null && IsSpeaker(who, "B", listenerName);
            if (isA || isB)
            {
                anyTag = true;
                // Turns must alternate: A, B, A, B. A second line of the same speaker ends it.
                if ((tagged.Count % 2 == 0) != isA) break;
                tagged.Add(StripSpeaker(Clean(m.Groups[2].Value), isA ? speakerName : listenerName));
            }
            else plain.Add(Clean(l));
            if (tagged.Count == 4) break;
        }
        // Untagged output: only a clean 2 to 4 lines (a preamble « Voici… » would shift the turns).
        if (!anyTag && (plain.Count < 2 || plain.Count > 4)) return null;
        List<string> lines = anyTag ? tagged : plain;
        int kept = 0;
        while (kept < lines.Count && kept < 4 && Fits(lines[kept])) kept++;
        if (kept < 2) return null;
        return new NPCChatterTemplates.Exchange
        {
            first = lines[0], reply = lines[1],
            third = kept > 2 ? lines[2] : null, fourth = kept > 3 ? lines[3] : null,
        };
    }

    // « A = Zara » / « B - Mehdi » (the letter echoed with the name, a 7B habit).
    static readonly Regex LetterAndName = new Regex(@"^([AB])\s*[=\-–]\s*(.+)$");

    /// <summary>« A », the full name, its first word (« Zara » for « Zara Sari »), or « A = Zara ».</summary>
    static bool IsSpeaker(string prefix, string letter, string name)
    {
        if (string.Equals(prefix, letter, StringComparison.OrdinalIgnoreCase)) return true;
        Match both = LetterAndName.Match(prefix);
        if (both.Success)
            return (letter != null && string.Equals(both.Groups[1].Value, letter, StringComparison.OrdinalIgnoreCase))
                   || IsSpeaker(both.Groups[2].Value.Trim(), null, name);
        if (string.IsNullOrEmpty(name)) return false;
        if (string.Equals(prefix, name, StringComparison.OrdinalIgnoreCase)) return true;
        string firstName = name.Split(' ')[0];
        return string.Equals(prefix, firstName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>« A: Mariano : Le Perche… » (letter AND name, a 7B habit) → « Le Perche… ».</summary>
    static string StripSpeaker(string line, string name)
    {
        Match m = LinePrefix.Match(line);
        return m.Success && IsSpeaker(m.Groups[1].Value.Trim(), null, name) ? Clean(m.Groups[2].Value) : line;
    }

    static string Clean(string s) => s.Trim().Trim('"', '«', '»', '“', '”', ' ').Trim();

    static bool Fits(string line)
    {
        if (string.IsNullOrEmpty(line) || line.Length > MaxLineLength) return false;
        string lower = line.ToLowerInvariant();
        foreach (string w in OffWorldWords) if (lower.Contains(w)) return false;
        return !WorldGrounding.MentionsEarthOnly(line);   // horses, dogs, maize... are not of this world
    }
}
