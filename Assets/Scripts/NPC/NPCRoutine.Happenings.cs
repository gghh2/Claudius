using System;
using System.Collections.Generic;

/// <summary>What happened to an NPC in its routine (Lot 3 of the NPC plan), see <see cref="NPCRoutine.Happened"/>.</summary>
public enum RoutineHappeningKind { ChoreWorked, MarketFoodBrought, ChatStarted, WentToWatch, GaveUpErrand, Hunted }

/// <summary>One routine happening: only the fields of its kind are set.</summary>
public struct RoutineHappening
{
    public RoutineHappeningKind kind;
    /// <summary>ChoreWorked: the chore and the game hours worked in the bout.</summary>
    public ChoreKind chore;
    public float hours;
    /// <summary>MarketFoodBrought: portions put in the hamlet's store. Hunted: animals killed.</summary>
    public int quantity;
    /// <summary>ChatStarted: the other NPC.</summary>
    public NPCRoutine other;
    /// <summary>WentToWatch: what is watched (« un T-rex ») and where (« dans le secteur « Gué » »). Hunted: the day log line.</summary>
    public string label;
    public string where;
    /// <summary>GaveUpErrand: the errand given up.</summary>
    public NPCRoutine.Errand errand;
}

/// <summary>
/// The routine's seam for the NPC day log and the fact exchange (Lot 3): every notable happening
/// is published on <see cref="Happened"/>; the routine itself knows nothing of who listens.
/// Also exposes the acquaintances (met in a chat) for the prompt and the save.
/// </summary>
public partial class NPCRoutine
{
    /// <summary>(routine, happening). Raised on the main thread, from the routine's own update.</summary>
    public static event Action<NPCRoutine, RoutineHappening> Happened;

    [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetHappenings() { Happened = null; }

    void Publish(RoutineHappening happening)
    {
        Happened?.Invoke(this, happening);
    }

    void PublishChoreWorked(float hours)
    {
        if (hours > 0f) Publish(new RoutineHappening { kind = RoutineHappeningKind.ChoreWorked, chore = choreKind, hours = hours });
    }

    void PublishMarketFood(int portions)
    {
        if (portions > 0) Publish(new RoutineHappening { kind = RoutineHappeningKind.MarketFoodBrought, quantity = portions });
    }

    void PublishChat(NPCRoutine other)
    {
        Publish(new RoutineHappening { kind = RoutineHappeningKind.ChatStarted, other = other });
    }

    void PublishWatch(NPCWorldEvent e)
    {
        if (e == null) return;
        Publish(new RoutineHappening
        {
            kind = RoutineHappeningKind.WentToWatch, label = e.Label, where = FaunaLore.DescribeLocation(e.CurrentPosition)
        });
    }

    void PublishGaveUp(Errand errand)
    {
        Publish(new RoutineHappening { kind = RoutineHappeningKind.GaveUpErrand, errand = errand });
    }

    // ───────────────────────── Acquaintances ─────────────────────────

    /// <summary>
    /// Started (home known): only then is <see cref="HamletZoneId"/> meaningful — asking earlier
    /// would resolve and cache the hamlet nearest to an unset home.
    /// </summary>
    public bool IsReady => started;

    /// <summary>NPC name of a routine ("" if none).</summary>
    public string NpcName => npc != null ? npc.npcName : name;

    /// <summary>Met in a chat, or an old acquaintance (see Knows).</summary>
    public bool IsAcquaintedWith(NPCRoutine other) => other != null && other != this && Knows(other);

    /// <summary>Names of the NPCs met in a chat (save).</summary>
    public List<string> AcquaintanceNames()
    {
        var names = new List<string>();
        foreach (NPCRoutine other in acquaintances)
            if (other != null && !string.IsNullOrEmpty(other.NpcName)) names.Add(other.NpcName);
        return names;
    }

    /// <summary>Restores the acquaintances from their names (load: every NPC must exist already).</summary>
    public void RestoreAcquaintances(IEnumerable<string> names)
    {
        if (names == null) return;
        var wanted = new HashSet<string>(names);
        foreach (NPCRoutine other in All)
        {
            if (other == null || other == this || !wanted.Contains(other.NpcName)) continue;
            acquaintances.Add(other);
            other.acquaintances.Add(this);
        }
    }

    /// <summary>Routine of the NPC named <paramref name="npcName"/>, or null.</summary>
    public static NPCRoutine Find(string npcName)
    {
        if (string.IsNullOrEmpty(npcName)) return null;
        foreach (NPCRoutine r in All)
            if (r != null && r.NpcName == npcName) return r;
        return null;
    }
}
