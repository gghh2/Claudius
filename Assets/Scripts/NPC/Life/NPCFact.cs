using System;

/// <summary>Kind of a piece of news NPCs pass on (Lot 3b of the NPC plan). Deed: something the traveller did for a hamlet (SPEC_reputation).</summary>
public enum NPCFactKind { Shortage, Surplus, Sighting, Event, Deed }

/// <summary>
/// A piece of news an NPC knows and may pass on in a chat (<see cref="NPCFactExchange"/>).
/// <see cref="text"/> is a short neutral French clause (« le bois manque à « La Grange » »);
/// (<see cref="kind"/>, <see cref="zoneId"/>, <see cref="subject"/>) identify the news.
/// </summary>
[Serializable]
public class NPCFact
{
    public NPCFactKind kind;
    /// <summary>Zone the news is about (hamlet zone id, nearest zone of a sighting); may be empty.</summary>
    public string zoneId;
    /// <summary>What it is about: a resource (« Firewood »), a species (« Velociraptor »), a label.</summary>
    public string subject;
    public string text;
    /// <summary>Game minute the news was first seen (GameClock.TotalMinutes): its age, unchanged when passed on.</summary>
    public float gameMinute;
    /// <summary>Who this NPC heard it from (its own name when it saw it itself).</summary>
    public string origin;
    /// <summary>0 = seen by this NPC, +1 at each telling.</summary>
    public int hops;

    /// <summary>Same news (kind, zone, subject), whatever its age or teller.</summary>
    public bool SameNewsAs(NPCFact other)
    {
        return other != null && kind == other.kind && zoneId == other.zoneId && subject == other.subject;
    }

    /// <summary>Copy as told to another NPC by <paramref name="teller"/>.</summary>
    public NPCFact ToldBy(string teller)
    {
        return new NPCFact
        {
            kind = kind, zoneId = zoneId, subject = subject, text = text,
            gameMinute = gameMinute, origin = teller, hops = hops + 1
        };
    }
}
