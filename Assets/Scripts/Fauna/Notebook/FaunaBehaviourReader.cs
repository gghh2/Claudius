using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Reads what a creature is doing (from <see cref="CreatureBrain"/> and
/// <see cref="CreatureLife"/>) as notebook behaviour keys, and gives their
/// French labels. Keys are data (snake_case), labels are display only.
/// </summary>
public static class FaunaBehaviourReader
{
    public const string Roams = "roams";
    public const string Rests = "rests";
    public const string Sleeps = "sleeps";
    public const string Eats = "eats";
    public const string Hunts = "hunts";
    public const string Flees = "flees";
    public const string Alert = "alert";
    public const string Defends = "defends";
    public const string Drinks = "drinks";
    public const string Herd = "herd";
    public const string Pack = "pack";
    public const string WithYoung = "with_young";
    /// <summary>Killed by the player (SPEC_survie §1.4): noted by the hunt, never read from a live creature.</summary>
    public const string Killed = "killed";

    /// <summary>Display order in the notebook.</summary>
    public static readonly string[] Ordered = { Hunts, Eats, Drinks, Roams, Rests, Sleeps, Alert, Defends, Flees, Pack, Herd, WithYoung, Killed };

    /// <summary>Distance (m) to a territory's water point under which the creature is drinking.</summary>
    const float DrinkRadius = 6f;
    /// <summary>Radius (m) of a group of the same species.</summary>
    const float GroupRadius = 20f;
    /// <summary>Group size (including the observed creature) to note a herd / pack.</summary>
    const int GroupMinSize = 3;

    public static string Label(string key)
    {
        switch (key)
        {
            case Roams:     return "rôde";
            case Rests:     return "se repose";
            case Sleeps:    return "dort";
            case Eats:      return "se nourrit";
            case Hunts:     return "chasse";
            case Flees:     return "fuit";
            case Alert:     return "aux aguets";
            case Defends:   return "fait front";
            case Drinks:    return "boit";
            case Herd:      return "en troupeau";
            case Pack:      return "en meute";
            case WithYoung: return "avec des petits";
            case Killed:    return "abattu";
            default:        return key;
        }
    }

    /// <summary>Adds the behaviours shown right now by <paramref name="creature"/>.</summary>
    public static void Read(CreatureBrain creature, ICollection<string> into)
    {
        if (creature == null) return;
        CreatureLife life = creature.Life;

        switch (creature.CurrentState)
        {
            case CreatureBrain.State.Roam:
            case CreatureBrain.State.ReturnHome:
                AddUnique(into, IsAtWater(creature, life) ? Drinks : Roams);
                break;
            case CreatureBrain.State.Idle:
                // Pause at the end of a motivated trip (CreatureTrips): head down at the water / in the grass.
                if (creature.CurrentMotive == TripMotive.Drink || IsAtWater(creature, life)) AddUnique(into, Drinks);
                else if (creature.CurrentMotive == TripMotive.Graze && life != null && life.IsActivePhase) AddUnique(into, Eats);
                else if (life != null && life.IsBound && !life.IsActivePhase) AddUnique(into, Sleeps);
                else AddUnique(into, Rests);
                break;
            case CreatureBrain.State.Eat:
                AddUnique(into, Eats);
                break;
            case CreatureBrain.State.Flee:
                AddUnique(into, Flees);
                break;
            case CreatureBrain.State.Defend:
                AddUnique(into, Defends);
                break;
            case CreatureBrain.State.Chase:
            case CreatureBrain.State.Attack:
            case CreatureBrain.State.Alert:
            case CreatureBrain.State.Search:
                if (creature.IsHunting && creature.Prey != null && !creature.Prey.IsPlayer) AddUnique(into, Hunts);
                else AddUnique(into, Alert);
                break;
        }

        ReadGroup(creature, life, into);
    }

    /// <summary>True if the creature has noticed the player (looks at, hunts or flees them).</summary>
    public static bool HasNoticedPlayer(CreatureBrain creature, CreaturePerception perception)
    {
        if (creature == null) return false;
        if (creature.Prey != null && creature.Prey.IsPlayer) return true;
        if (perception != null && perception.Target != null && perception.Target.IsPlayer && perception.CanSeeTarget) return true;
        // A non-hunting alert or a flight near the player is a reaction to the player.
        CreatureBrain.State s = creature.CurrentState;
        if (s == CreatureBrain.State.Defend) return creature.DefendTarget != null && creature.DefendTarget.IsPlayer;
        return (s == CreatureBrain.State.Alert && !creature.IsHunting) || s == CreatureBrain.State.Flee;
    }

    /// <summary>True if the creature is chasing or about to bite the player.</summary>
    public static bool IsHuntingPlayer(CreatureBrain creature)
    {
        return creature != null && creature.Prey != null && creature.Prey.IsPlayer && creature.IsHunting;
    }

    static bool IsAtWater(CreatureBrain creature, CreatureLife life)
    {
        if (life == null || life.Territory == null || !life.Territory.hasWater) return false;
        Vector3 d = creature.transform.position - life.Territory.waterPoint;
        d.y = 0f;
        return d.sqrMagnitude < DrinkRadius * DrinkRadius;
    }

    static void ReadGroup(CreatureBrain creature, CreatureLife life, ICollection<string> into)
    {
        CreatureSpeciesId species = FaunaNotebook.SpeciesOf(creature);
        if (species == CreatureSpeciesId.Unknown) return;

        int groupSize = 1;
        bool anyJuvenile = life != null && life.IsJuvenile;
        bool anyAdult = !anyJuvenile;
        Vector3 here = creature.transform.position;
        IReadOnlyList<CreatureBrain> all = CreatureBrain.Active;
        for (int i = 0; i < all.Count; i++)
        {
            CreatureBrain other = all[i];
            if (other == null || other == creature) continue;
            if ((other.transform.position - here).sqrMagnitude > GroupRadius * GroupRadius) continue;
            if (FaunaNotebook.SpeciesOf(other) != species) continue;
            groupSize++;
            bool juvenile = other.Life != null && other.Life.IsJuvenile;
            anyJuvenile |= juvenile;
            anyAdult |= !juvenile;
        }

        if (groupSize >= GroupMinSize) AddUnique(into, IsPredator(species, life) ? Pack : Herd);
        if (anyJuvenile && anyAdult) AddUnique(into, WithYoung);
    }

    static bool IsPredator(CreatureSpeciesId species, CreatureLife life)
    {
        if (life != null && life.IsBound) return life.Profile.IsPredator;
        return FaunaSpeciesRegistry.IsPredator(species);
    }

    static void AddUnique(ICollection<string> into, string key)
    {
        if (!into.Contains(key)) into.Add(key);
    }
}
