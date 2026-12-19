using System;
using System.Collections.Generic;

/// <summary>
/// What <see cref="NPCErrandBoard"/> keeps in a save, on the world side (ADR 0003: shared by every player):
/// the delays before an NPC (or a hamlet, for a hunt) may want a word again, in game minutes
/// (<see cref="GameClock.TotalMinutes"/>), the lost tool someone is still looking for, and the game day each
/// hamlet's lost-tool chance was last drawn. Null in older saves: no delay, nothing lost.
/// </summary>
[Serializable]
public class NPCErrandSaveData
{
    public List<NPCErrandCooldown> cooldowns = new List<NPCErrandCooldown>();
    public List<NPCErrandLostItem> lostItems = new List<NPCErrandLostItem>();
    public List<NPCErrandLostRoll> lostRolls = new List<NPCErrandLostRoll>();
}

[Serializable]
public class NPCErrandCooldown
{
    /// <summary>NPC name, or « hunt: » + hamlet zone id.</summary>
    public string key;
    /// <summary>Game minute (GameClock.TotalMinutes) until which it does not ask.</summary>
    public float untilMinute;
}

[Serializable]
public class NPCErrandLostItem
{
    public string npcName;
    public string zoneId;
    /// <summary>The FETCH object (snake_case).</summary>
    public string itemId;
}

[Serializable]
public class NPCErrandLostRoll
{
    public string zoneId;
    public int day;
}
