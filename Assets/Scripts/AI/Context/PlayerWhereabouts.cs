// Assets/Scripts/AI/Context/PlayerWhereabouts.cs
using UnityEngine;

/// <summary>
/// Remembers the last natural place (wild <see cref="QuestZone"/>) the player
/// entered, with the game time, so NPCs can say « vous revenez de la cascade ».
/// Session only: what matters long-term is stored as an NPC memory fact.
/// </summary>
public static class PlayerWhereabouts
{
    static string zoneId;
    static string displayName;
    static float enteredAtGameMinutes = -1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        zoneId = null;
        displayName = null;
        enteredAtGameMinutes = -1f;
    }

    static float NowGameMinutes => GameClock.Instance != null ? GameClock.Instance.TotalMinutes : Time.time / 60f;

    /// <summary>Called by <see cref="QuestZone"/> when the player walks in.</summary>
    public static void NoteZoneEntered(QuestZone zone)
    {
        if (zone == null || !zone.IsWild) return;
        zoneId = zone.zoneName;
        displayName = zone.DisplayName;
        enteredAtGameMinutes = NowGameMinutes;
    }

    /// <summary>Display name of the wild place visited within <paramref name="maxAgeMinutes"/> (game time), else null.</summary>
    public static string RecentWildPlace(float maxAgeMinutes, out string placeId)
    {
        placeId = zoneId;
        if (string.IsNullOrEmpty(zoneId) || enteredAtGameMinutes < 0f) return null;
        if (NowGameMinutes - enteredAtGameMinutes > maxAgeMinutes) return null;
        return displayName;
    }
}
