// Assets/Scripts/AI/Conversation/ConversationHistory.cs
using System.Collections.Generic;

[System.Serializable]
public class ConversationHistory
{
    public string npcName;
    public List<string> messages = new List<string>();
    public bool hasSpokenBefore = false;

    public ConversationHistory()
    {
        messages = new List<string>();
    }
}

[System.Serializable]
public class ConversationContextEntry
{
    public string npcName;
    public List<OpenAIMessage> messages = new List<OpenAIMessage>();
}

[System.Serializable]
public class ConversationsSaveData
{
    public List<ConversationHistory> histories = new List<ConversationHistory>();

    /// <summary>
    /// Legacy (pre NPC memory): full AI message list per NPC. Read only, to
    /// migrate old saves into <see cref="memories"/>; new saves write it empty.
    /// </summary>
    public List<ConversationContextEntry> contexts = new List<ConversationContextEntry>();

    /// <summary>Bounded cross-session memory per NPC (summary, facts, last exchanges).</summary>
    public List<NPCMemoryEntry> memories = new List<NPCMemoryEntry>();
}