// Assets/Scripts/AI/Memory/NPCMemoryStore.cs
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

/// <summary>
/// Owns every <see cref="NPCMemoryEntry"/> (key = exact NPC name) and turns
/// them into a short French prompt block. All lists are bounded, so the chat
/// prompt never grows with play time (small local models: qwen2.5:7b).
/// </summary>
public class NPCMemoryStore
{
    /// <summary>Most recent exchanges sent verbatim to the chat call.</summary>
    public const int VerbatimTurns = 6;
    /// <summary>Hard cap of raw turns kept when summaries fail (oldest dropped).</summary>
    public const int MaxStoredTurns = 20;
    /// <summary>Stored turns from which a conversation close triggers a summary.</summary>
    public const int SummaryTriggerTurns = 10;
    public const int MaxFacts = 5;
    public const int MaxSelfFacts = 4;
    public const int MaxPendingNotes = 3;
    public const int MaxSeenNotes = 5;
    public const int MaxNoteChars = 400;
    public const int MaxTurnChars = 300;
    public const int MaxSummaryChars = 450;
    /// <summary>Two talks closer than this (game minutes) count as one encounter.</summary>
    const float SameEncounterMinutes = 30f;
    const int MaxQuestLines = 3;

    /// <summary>Opening lines of the scaffolding user messages (not said by the player).</summary>
    static readonly string[] ScaffoldPrefixes =
    {
        "Le joueur s'approche", "Le joueur revient", "Le joueur, qui a votre"
    };
    const string LegacyNotePrefix = "[Information complémentaire";

    readonly Dictionary<string, NPCMemoryEntry> entries = new Dictionary<string, NPCMemoryEntry>();

    public void Clear() => entries.Clear();

    public NPCMemoryEntry Get(string npcName)
    {
        if (string.IsNullOrEmpty(npcName)) return null;
        entries.TryGetValue(npcName, out var entry);
        return entry;
    }

    public NPCMemoryEntry GetOrCreate(string npcName)
    {
        if (!entries.TryGetValue(npcName, out var entry))
        {
            entry = new NPCMemoryEntry { npcName = npcName };
            entries[npcName] = entry;
        }
        return entry;
    }

    public IEnumerable<NPCMemoryEntry> All => entries.Values;

    public static bool IsScaffold(string userContent)
    {
        if (string.IsNullOrEmpty(userContent)) return false;
        foreach (string prefix in ScaffoldPrefixes)
            if (userContent.StartsWith(prefix)) return true;
        return false;
    }

    // ===== Recording =====

    /// <summary>Stores a real exchange line (player message or NPC reply).</summary>
    public void RecordTurn(string npcName, string role, string content)
    {
        if (string.IsNullOrWhiteSpace(npcName) || string.IsNullOrWhiteSpace(content)) return;
        if (role != "user" && role != "assistant") return;
        if (role == "user" && IsScaffold(content)) return;

        var entry = GetOrCreate(npcName);
        entry.turns.Add(new OpenAIMessage(role, content.Trim()));
        if (entry.turns.Count > MaxStoredTurns)
            entry.turns.RemoveRange(0, entry.turns.Count - MaxStoredTurns);
    }

    /// <summary>One-shot fact for the next conversation with this NPC.</summary>
    public void AddPendingNote(string npcName, string note)
    {
        if (string.IsNullOrWhiteSpace(npcName) || string.IsNullOrWhiteSpace(note)) return;
        var entry = GetOrCreate(npcName);
        entry.pendingNotes.Add(Truncate(note.Trim(), MaxNoteChars));
        if (entry.pendingNotes.Count > MaxPendingNotes)
            entry.pendingNotes.RemoveAt(0);
    }

    /// <summary>Note already shown in the live conversation: kept until a summary folds it in.</summary>
    public void AddSeenNote(string npcName, string note)
    {
        if (string.IsNullOrWhiteSpace(npcName) || string.IsNullOrWhiteSpace(note)) return;
        var entry = GetOrCreate(npcName);
        entry.seenNotes.Add(Truncate(note.Trim(), MaxNoteChars));
        if (entry.seenNotes.Count > MaxSeenNotes)
            entry.seenNotes.RemoveAt(0);
    }

    /// <summary>Returns the pending notes and moves them to the seen list.</summary>
    public List<string> ConsumePendingNotes(string npcName)
    {
        var entry = Get(npcName);
        var notes = new List<string>();
        if (entry == null || entry.pendingNotes.Count == 0) return notes;
        notes.AddRange(entry.pendingNotes);
        entry.pendingNotes.Clear();
        foreach (string n in notes) AddSeenNote(npcName, n);
        return notes;
    }

    public bool HasPendingNotes(string npcName)
    {
        var entry = Get(npcName);
        return entry != null && entry.pendingNotes.Count > 0;
    }

    /// <summary>Durable short fact (deduplicated, FIFO).</summary>
    public void AddFact(string npcName, string fact)
    {
        if (string.IsNullOrWhiteSpace(npcName) || string.IsNullOrWhiteSpace(fact)) return;
        var entry = GetOrCreate(npcName);
        fact = Truncate(fact.Trim(), 160);
        if (entry.facts.Contains(fact)) return;
        entry.facts.Add(fact);
        if (entry.facts.Count > MaxFacts)
            entry.facts.RemoveAt(0);
    }

    /// <summary>A notable thing the NPC lived itself (deduplicated, FIFO): its own memory, not of the player.</summary>
    public void AddSelfFact(string npcName, string fact)
    {
        if (string.IsNullOrWhiteSpace(npcName) || string.IsNullOrWhiteSpace(fact)) return;
        var entry = GetOrCreate(npcName);
        if (entry.selfFacts == null) entry.selfFacts = new List<string>();
        fact = Truncate(fact.Trim(), 160);
        if (entry.selfFacts.Contains(fact)) return;
        entry.selfFacts.Add(fact);
        if (entry.selfFacts.Count > MaxSelfFacts)
            entry.selfFacts.RemoveAt(0);
    }

    /// <summary>The <paramref name="max"/> latest self facts of the NPC, newest first (empty if none).</summary>
    public List<string> RecentSelfFacts(string npcName, int max)
    {
        var result = new List<string>();
        var entry = Get(npcName);
        if (entry == null || entry.selfFacts == null) return result;
        for (int i = entry.selfFacts.Count - 1; i >= 0 && result.Count < max; i--)
            result.Add(entry.selfFacts[i]);
        return result;
    }

    /// <summary>
    /// Counts a new encounter unless the previous talk was very recent.
    /// Returns the game minutes of the previous talk (-1 if none).
    /// </summary>
    public float MarkEncounter(string npcName, float nowGameMinutes)
    {
        var entry = GetOrCreate(npcName);
        float previous = entry.lastSeenGameMinutes;
        if (previous < 0f || nowGameMinutes - previous > SameEncounterMinutes)
            entry.encounters++;
        entry.lastSeenGameMinutes = nowGameMinutes;
        return previous;
    }

    // ===== Prompt =====

    /// <summary>Last exchanges, verbatim (content truncated), ready for the chat call.</summary>
    public List<OpenAIMessage> RecentTurns(string npcName)
    {
        var result = new List<OpenAIMessage>();
        var entry = Get(npcName);
        if (entry == null) return result;
        int start = Mathf.Max(0, entry.turns.Count - VerbatimTurns);
        for (int i = start; i < entry.turns.Count; i++)
            result.Add(new OpenAIMessage(entry.turns[i].role, Truncate(entry.turns[i].content, MaxTurnChars)));
        return result;
    }

    /// <summary>
    /// Enough beyond the verbatim window (or a note the NPC already heard) to
    /// be worth one summary call? Hysteresis: short talks cost no extra call.
    /// </summary>
    public bool NeedsSummary(string npcName)
    {
        var entry = Get(npcName);
        return entry != null && (entry.turns.Count >= SummaryTriggerTurns || entry.seenNotes.Count > 0);
    }

    /// <summary>
    /// « VOS SOUVENIRS DU VOYAGEUR » block (French, ~200 tokens max), or null
    /// when the NPC has nothing to remember. Call it BEFORE <see cref="MarkEncounter"/>.
    /// </summary>
    public string BuildMemoryBlock(string npcName, float nowGameMinutes)
    {
        var entry = Get(npcName);
        string quests = BuildQuestLine(npcName);
        bool hasMemory = entry != null && (entry.encounters > 0 || !string.IsNullOrEmpty(entry.summary) || entry.facts.Count > 0);
        if (!hasMemory && quests == null) return null;

        var sb = new StringBuilder();
        sb.Append("VOS SOUVENIRS DU VOYAGEUR (celui qui vous parle)");
        if (entry != null && entry.encounters > 0)
        {
            sb.Append(" — vous l'avez déjà rencontré ").Append(entry.encounters == 1 ? "une fois" : entry.encounters + " fois");
            if (entry.lastSeenGameMinutes >= 0f)
                sb.Append(", la dernière ").Append(FormatAgo(nowGameMinutes - entry.lastSeenGameMinutes));
        }
        sb.AppendLine(" :");
        if (entry != null && !string.IsNullOrWhiteSpace(entry.summary))
            sb.Append("- ").AppendLine(entry.summary.Trim());
        if (entry != null)
            foreach (string fact in entry.facts)
                sb.Append("- ").AppendLine(fact);
        if (quests != null) sb.Append("- ").AppendLine(quests);
        sb.Append("Servez-vous-en naturellement, sans réciter cette liste. Ne prétendez JAMAIS vous " +
                  "souvenir de quelque chose qui n'y figure pas.");
        return sb.ToString();
    }

    /// <summary>Missions this NPC gave, from the (already saved) quest journal.</summary>
    static string BuildQuestLine(string npcName)
    {
        if (QuestJournal.Instance == null) return null;
        var mine = QuestJournal.Instance.allQuests
            .Where(q => q != null && q.giverNPCName == npcName
                        && (q.status == QuestStatus.Completed || q.status == QuestStatus.InProgress))
            .ToList();
        if (mine.Count == 0) return null;

        var parts = new List<string>();
        for (int i = mine.Count - 1; i >= 0 && parts.Count < MaxQuestLines; i--)
        {
            var q = mine[i];
            parts.Add($"« {q.description} » ({(q.status == QuestStatus.Completed ? "accomplie" : "en cours")})");
        }
        return "Missions que vous lui avez confiées : " + string.Join(" ; ", parts) + ".";
    }

    // ===== Save / load =====

    public List<NPCMemoryEntry> GetSaveData() => entries.Values.ToList();

    public void LoadSaveData(List<NPCMemoryEntry> memories)
    {
        entries.Clear();
        if (memories == null) return;
        foreach (var m in memories)
        {
            if (m == null || string.IsNullOrEmpty(m.npcName)) continue;
            if (m.facts == null) m.facts = new List<string>();
            if (m.turns == null) m.turns = new List<OpenAIMessage>();
            if (m.pendingNotes == null) m.pendingNotes = new List<string>();
            if (m.seenNotes == null) m.seenNotes = new List<string>();
            entries[m.npcName] = m;
        }
    }

    /// <summary>
    /// Converts a pre-memory save (full message list per NPC) into a bounded
    /// entry. No-op if the NPC already has a memory entry.
    /// </summary>
    public void MigrateLegacy(ConversationContextEntry legacy)
    {
        if (legacy == null || string.IsNullOrEmpty(legacy.npcName) || legacy.messages == null) return;
        if (entries.ContainsKey(legacy.npcName)) return;

        var entry = new NPCMemoryEntry { npcName = legacy.npcName };
        var notesBeforeLastReply = new List<string>();
        var notesAfterLastReply = new List<string>();

        foreach (var m in legacy.messages)
        {
            if (m == null || string.IsNullOrWhiteSpace(m.content)) continue;
            switch (m.role)
            {
                case "user":
                    if (IsScaffold(m.content)) entry.encounters++;
                    else entry.turns.Add(new OpenAIMessage("user", m.content));
                    break;
                case "assistant":
                    entry.turns.Add(new OpenAIMessage("assistant", m.content));
                    notesBeforeLastReply.AddRange(notesAfterLastReply);
                    notesAfterLastReply.Clear();
                    break;
                case "system":
                    if (m.content.StartsWith(LegacyNotePrefix))
                        notesAfterLastReply.Add(StripLegacyNotePrefix(m.content));
                    break; // other system messages are rebuilt at each conversation
            }
        }

        if (entry.turns.Count > MaxStoredTurns)
            entry.turns.RemoveRange(0, entry.turns.Count - MaxStoredTurns);
        entries[entry.npcName] = entry;

        // Notes the NPC already heard -> folded at the next summary; unheard ones -> next talk.
        foreach (string n in notesBeforeLastReply) AddSeenNote(entry.npcName, n);
        foreach (string n in notesAfterLastReply) AddPendingNote(entry.npcName, n);
    }

    static string StripLegacyNotePrefix(string content)
    {
        int end = content.IndexOf(']');
        return end >= 0 ? content.Substring(end + 1).Trim() : content;
    }

    // ===== Helpers =====

    public static string Truncate(string text, int maxChars)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= maxChars) return text;
        return text.Substring(0, maxChars - 1).TrimEnd() + "…";
    }

    /// <summary>« il y a 20 minutes » / « il y a 3 heures » / « il y a 2 jours » (game time).</summary>
    public static string FormatAgo(float minutes)
    {
        if (minutes < 2f) return "à l'instant";
        if (minutes < 60f) return $"il y a {Mathf.FloorToInt(minutes)} minutes";
        if (minutes < 24f * 60f)
        {
            int hours = Mathf.FloorToInt(minutes / 60f);
            return hours <= 1 ? "il y a une heure" : $"il y a {hours} heures";
        }
        int days = Mathf.FloorToInt(minutes / (24f * 60f));
        return days <= 1 ? "hier" : $"il y a {days} jours";
    }
}
