using System.Collections.Generic;

/// <summary>French names and residents of a hamlet, for the prompts and the news (Lot 3).</summary>
public static class HamletLabel
{
    /// <summary>Display name of a hamlet zone (« La Grange »): its QuestZone's, else the formatted id.</summary>
    public static string Of(string zoneId)
    {
        if (string.IsNullOrEmpty(zoneId)) return null;
        QuestZone zone = QuestZone.FindById(zoneId);
        return zone != null ? zone.DisplayName : TextFormatter.FormatName(zoneId);
    }

    /// <summary>Routines of the NPCs whose home hamlet is <paramref name="zoneId"/>.</summary>
    public static List<NPCRoutine> Residents(string zoneId)
    {
        var result = new List<NPCRoutine>();
        if (string.IsNullOrEmpty(zoneId)) return result;
        foreach (NPCRoutine r in NPCRoutine.Active)
            if (r != null && r.IsReady && r.HamletZoneId == zoneId) result.Add(r);
        return result;
    }
}
