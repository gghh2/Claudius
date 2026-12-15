using UnityEngine;

/// <summary>
/// The UAL clips an NPC plays while doing its chore (<see cref="ChoreKind"/>, NPCRoutine.Chores.cs).
/// Asset in Resources (built by Tools/Claudius/Characters/NPC - Chore Clips), loaded on first use;
/// without it the NPCs still go to their chores, standing.
/// </summary>
public class NPCChoreLibrary : ScriptableObject
{
    public const string ResourcePath = "NPC/NPCChoreLibrary";

    public AnimationClip field;      // Farm_Harvest: vegetable beds
    public AnimationClip hides;      // Fixing_Kneeling: hide rack
    public AnimationClip chopWood;   // TreeChopping_Loop: woodpile, forest edge
    public AnimationClip gather;     // Farm_PickingTree: bushes
    public AnimationClip fish;       // Fish_Cast_Idle_Loop: fishers at the water (SPEC_peche)

    static NPCChoreLibrary instance;
    static bool loadAttempted;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { instance = null; loadAttempted = false; }

    public static AnimationClip ClipFor(ChoreKind kind)
    {
        if (!loadAttempted)
        {
            loadAttempted = true;
            instance = Resources.Load<NPCChoreLibrary>(ResourcePath);
            if (instance == null) Debug.LogWarning("[NPC] NPCChoreLibrary missing (Resources/" + ResourcePath + "): chores without animation.");
        }
        if (instance == null) return null;
        switch (kind)
        {
            case ChoreKind.Field: return instance.field;
            case ChoreKind.Hides: return instance.hides;
            case ChoreKind.Woodpile:
            case ChoreKind.Woodcut: return instance.chopWood;
            case ChoreKind.Gather: return instance.gather;
            case ChoreKind.Fish: return instance.fish;
            default: return null;
        }
    }
}
