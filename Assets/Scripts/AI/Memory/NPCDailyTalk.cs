// Assets/Scripts/AI/Memory/NPCDailyTalk.cs

/// <summary>
/// How often an NPC has talked with one interlocutor during one game day
/// (greeting rule: one greeting a day, then a plain « Oui ? »).
/// Kept per speaker so a co-op session never merges two players (ADR 0003).
/// Serialized with JsonUtility inside <see cref="NPCMemoryEntry"/>.
/// </summary>
[System.Serializable]
public class NPCDailyTalk
{
    /// <summary>Who talked (see <see cref="NPCGreetingRules.LocalSpeaker"/>).</summary>
    public string speaker;
    /// <summary>Game day (GameClock.Day, from 1); 0 = never.</summary>
    public int day;
    /// <summary>Conversations opened that day.</summary>
    public int count;
    /// <summary>Game minutes (GameClock.TotalMinutes) of the first and the last opening that day.</summary>
    public float firstMinutes;
    public float lastMinutes;
}
