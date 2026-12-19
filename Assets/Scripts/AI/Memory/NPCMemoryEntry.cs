// Assets/Scripts/AI/Memory/NPCMemoryEntry.cs
using System.Collections.Generic;

/// <summary>
/// Bounded, persisted memory an NPC keeps of the player across sessions.
/// Never holds the full conversation: older exchanges are folded into
/// <see cref="summary"/> by <see cref="NPCMemorySummarizer"/>.
/// Serialized with JsonUtility inside <see cref="ConversationsSaveData"/>.
/// </summary>
[System.Serializable]
public class NPCMemoryEntry
{
    public string npcName;

    /// <summary>Rolling summary, French, written from the NPC's point of view.</summary>
    public string summary = "";

    /// <summary>Short dated facts written by code (deterministic), FIFO.</summary>
    public List<string> facts = new List<string>();

    /// <summary>
    /// Notable things the NPC lived itself (« Jour 3 : vous avez sauté le souper. »), FIFO, written by
    /// code (NPCDayLogFeeder, NPCFactSeeder). Empty in older saves.
    /// </summary>
    public List<string> selfFacts = new List<string>();

    /// <summary>Player/NPC exchanges not folded into the summary yet (user/assistant only).</summary>
    public List<OpenAIMessage> turns = new List<OpenAIMessage>();

    /// <summary>One-shot facts for the next conversation (quest closed, exploration report...).</summary>
    public List<string> pendingNotes = new List<string>();

    /// <summary>Notes already shown to the NPC, kept until the next summary folds them in.</summary>
    public List<string> seenNotes = new List<string>();

    public int encounters;
    public float lastSeenGameMinutes = -1f;

    /// <summary>Talks of the current game day, one line per interlocutor (NPCGreetingRules). Empty in older saves.</summary>
    public List<NPCDailyTalk> dailyTalks = new List<NPCDailyTalk>();
}
