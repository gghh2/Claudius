using UnityEngine;

/// <summary>What a mood is derived from (all live values, read by <see cref="NPCMoodLabel.Gather"/>).</summary>
public struct NPCMoodInputs
{
    public NeedLevel hunger, thirst, fatigue;
    public bool weakened;     // NPCNeeds.IsWeakened: the store had nothing for its last meal
    public bool wounded;      // NPCNeeds.IsWounded (failed hunt, Lot 5)
    public bool fleeing;      // NPCThreatResponse.IsFleeing
    public bool asleep;       // NPCRoutine.SleepQualityNow != None: fatigue is being slept off
    public float food01;      // home hamlet stores, 0..1; negative = no hamlet
    public float firewood01;
}

/// <summary>A short French mood label, its colour and how bad it is (0 content .. 3 distressed).</summary>
public struct NPCMood
{
    public string label;
    public Color color;
    public int severity;

    public NPCMood(string label, Color color, int severity)
    {
        this.label = label;
        this.color = color;
        this.severity = severity;
    }
}

/// <summary>
/// The NPC's mood, derived: there is no mood system, only needs (<see cref="NPCNeeds"/>), the
/// routine state and the hamlet stores (<see cref="HamletStores"/>). <see cref="Evaluate"/> is a
/// pure function (first match wins, the worst first) so the debug overlay, the dialogue or a
/// later mood system can share it.
/// </summary>
public static class NPCMoodLabel
{
    /// <summary>Store level under which the hamlet worries about it.</summary>
    public const float StoreWorryLevel = 0.15f;

    public static readonly Color ContentColor = new Color(0.55f, 0.85f, 0.55f);
    public static readonly Color MildColor = new Color(0.95f, 0.85f, 0.45f);
    public static readonly Color WorriedColor = new Color(0.98f, 0.66f, 0.28f);
    public static readonly Color DistressColor = new Color(0.95f, 0.38f, 0.35f);

    public static NPCMood Evaluate(NPCMoodInputs i)
    {
        if (i.fleeing) return new NPCMood("effrayé", DistressColor, 3);
        if (i.wounded) return new NPCMood("blessé", DistressColor, 3);
        if (i.weakened) return new NPCMood("affaibli", DistressColor, 3);
        if (i.thirst >= NeedLevel.Critical) return new NPCMood("assoiffé", DistressColor, 3);
        if (i.hunger >= NeedLevel.Critical) return new NPCMood("affamé", DistressColor, 3);
        if (!i.asleep && i.fatigue >= NeedLevel.Critical) return new NPCMood("épuisé", DistressColor, 3);

        bool foodLow = i.food01 >= 0f && i.food01 < StoreWorryLevel;
        bool woodLow = i.firewood01 >= 0f && i.firewood01 < StoreWorryLevel;
        if (foodLow && woodLow) return new NPCMood("inquiet (vivres et bois manquent)", WorriedColor, 2);
        if (foodLow) return new NPCMood("inquiet (vivres manquent)", WorriedColor, 2);
        if (woodLow) return new NPCMood("inquiet (bois manque)", WorriedColor, 2);

        if (i.thirst >= NeedLevel.Low) return new NPCMood("a soif", MildColor, 1);
        if (i.hunger >= NeedLevel.Low) return new NPCMood("a faim", MildColor, 1);
        if (!i.asleep && i.fatigue >= NeedLevel.Low) return new NPCMood("fatigué", MildColor, 1);
        return new NPCMood("content", ContentColor, 0);
    }

    /// <summary>Reads the live inputs of an NPC (missing components count as « fine »).</summary>
    public static NPCMoodInputs Gather(GameObject npc)
    {
        var i = new NPCMoodInputs { food01 = -1f, firewood01 = -1f };
        if (npc == null) return i;

        NPCNeeds needs = npc.GetComponent<NPCNeeds>();
        if (needs != null)
        {
            i.hunger = needs.Hunger;
            i.thirst = needs.Thirst;
            i.fatigue = needs.Fatigue;
            i.weakened = needs.IsWeakened;
            i.wounded = needs.IsWounded;
        }

        NPCThreatResponse threat = npc.GetComponent<NPCThreatResponse>();
        i.fleeing = threat != null && threat.IsFleeing;

        NPCRoutine routine = npc.GetComponent<NPCRoutine>();
        i.asleep = routine != null && routine.SleepQualityNow != SleepQuality.None;

        HamletStores stores = HamletStores.ForNpc(npc);
        if (stores != null)
        {
            if (stores.Capacity(HamletResource.Food) > 0) i.food01 = stores.Level01(HamletResource.Food);
            if (stores.Capacity(HamletResource.Firewood) > 0) i.firewood01 = stores.Level01(HamletResource.Firewood);
        }
        return i;
    }

    /// <summary>Mood of an NPC now.</summary>
    public static NPCMood For(GameObject npc) => Evaluate(Gather(npc));
}
