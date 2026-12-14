using UnityEngine;

/// <summary>
/// The NPC's home hamlet, for the hamlet stores (<see cref="HamletStores.ForNpc"/>): the hamlet of
/// its claimed house, else the nearest hamlet within <see cref="HamletSearchRadius"/> of its home.
/// Resolved lazily and kept once found (homes do not move).
/// </summary>
public partial class NPCRoutine
{
    NPCHamlet homeHamlet;

    /// <summary>Home hamlet, or null (an NPC living away from any hamlet).</summary>
    public NPCHamlet HomeHamlet
    {
        get
        {
            if (homeHamlet != null) return homeHamlet;
            if (myHome != null && myHome.Hamlet != null) return homeHamlet = myHome.Hamlet;
            NPCHamlet nearest = NPCHamlet.Nearest(home);
            if (nearest != null && WorldRouteGraph.FlatDistance(nearest.GatheringPoint, home) <= HamletSearchRadius)
                homeHamlet = nearest;
            return homeHamlet;
        }
    }

    /// <summary>Zone id of the home hamlet (key of its stores), or null.</summary>
    public string HamletZoneId => HamletStores.KeyOf(HomeHamlet);

    /// <summary>Today's chore (None when the NPC has none or has not planned its day yet).</summary>
    public ChoreKind TodaysChore => choreKind;

    /// <summary>Chore of a day not yet planned: its trade's chore, else None (untyped NPCs draw theirs day by day).</summary>
    public ChoreKind TradeChore
    {
        get
        {
            return npc != null && NPCWorkplaces.TryGetChoreKind(npc.npcRole, out ChoreKind trade) ? trade : ChoreKind.None;
        }
    }

    /// <summary>A herb trade: its gathering yields mostly herbs (<see cref="ChoreYield.For(ChoreKind, bool)"/>).</summary>
    public bool HerbFocus => npc != null && NPCWorkplaces.IsHerbGatherer(npc.npcRole);

    /// <summary>Gathers in the morning only (healer, forager): its chore stops at <see cref="ChoreYield.MorningChoreEndHour"/>.</summary>
    public bool MorningChoreOnly => npc != null && NPCWorkplaces.GathersMorningOnly(npc.npcRole);

    /// <summary>Hour the chore of the day stops: the end of work, or noon for a morning gatherer.</summary>
    public float ChoreEndHour => MorningChoreOnly ? Mathf.Min(workEnd, ChoreYield.MorningChoreEndHour) : workEnd;

    /// <summary>Game day whose chore is <see cref="TodaysChore"/> (-1: none planned yet).</summary>
    public int ChoreDay => choreDay;

    /// <summary>No trade chore and no workplace: draws a chore most days (<see cref="ChoreYield.UntypedMix"/>).</summary>
    public bool DrawsUntypedChores => !hasWorkType && TradeChore == ChoreKind.None;

    /// <summary>Today's working hours (hours of day).</summary>
    public float WorkStartHour => workStart;
    public float WorkEndHour => workEnd;
}
