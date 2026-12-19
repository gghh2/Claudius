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
    // corvees2 (no sweeping / raking clip in the whole UAL set: the closest ones)
    public AnimationClip sweep;      // Bandage_Loop: fists together at the waist, the broom head swings under them
    public AnimationClip rake;       // Bandage_Loop: same strokes, the rake at the beds
    public AnimationClip hay;        // Mining_Loop: two-handed downward stab, the pitchfork into the hay
    public AnimationClip scythe;     // TreeChopping_Loop: the waist-high swing
    public AnimationClip spearThrust; // Sword_Attack: a defender's spear thrust (NPCDefender, one shot)
    // guetteur_monte: the guard post's lookout (NPCRoutine.Lookout.cs), played through NPCClipOverlay
    public AnimationClip climbUp;    // Climb_Up_Loop: up the rungs (~0.47 m per second at speed 1)
    public AnimationClip climbDown;  // Climb_Down_Loop: down the rungs
    public AnimationClip climbIdle;  // Climb_Idle_Loop: holding on, the climb paused (a talk)
    public AnimationClip lookout;    // Idle_LookAround_Loop: on the deck, a hand over the eyes, scanning around

    static NPCChoreLibrary instance;
    static bool loadAttempted;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { instance = null; loadAttempted = false; }

    /// <summary>The spear thrust of a defender (null: the blow lands without a gesture).</summary>
    public static AnimationClip SpearThrust => Load() != null ? instance.spearThrust : null;

    public static AnimationClip ClimbUp => Load() != null ? instance.climbUp : null;
    public static AnimationClip ClimbDown => Load() != null ? instance.climbDown : null;
    public static AnimationClip ClimbIdle => Load() != null ? instance.climbIdle : null;
    public static AnimationClip Lookout => Load() != null ? instance.lookout : null;

    static NPCChoreLibrary Load()
    {
        if (!loadAttempted)
        {
            loadAttempted = true;
            instance = Resources.Load<NPCChoreLibrary>(ResourcePath);
            if (instance == null) Debug.LogWarning("[NPC] NPCChoreLibrary missing (Resources/" + ResourcePath + "): chores without animation.");
        }
        return instance;
    }

    public static AnimationClip ClipFor(ChoreKind kind)
    {
        if (Load() == null) return null;
        switch (kind)
        {
            case ChoreKind.Field: return instance.field;
            case ChoreKind.Hides: return instance.hides;
            case ChoreKind.Woodpile:
            case ChoreKind.Woodcut: return instance.chopWood;
            case ChoreKind.Gather: return instance.gather;
            case ChoreKind.Fish: return instance.fish;
            case ChoreKind.Sweep: return instance.sweep;
            case ChoreKind.Rake: return instance.rake;
            case ChoreKind.Hay: return instance.hay;
            case ChoreKind.Scythe: return instance.scythe;
            default: return null;
        }
    }
}
