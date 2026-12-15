using System;
using UnityEngine;

/// <summary>
/// What the player did for a hamlet against the night predators (SPEC_menace_hameaux §2.6), and
/// what a raid cost it. Published by <see cref="HamletThreats"/> and <see cref="NPCInjuries"/>;
/// the reputation (SPEC_reputation) subscribes. Signatures agreed with the reputation lot: do not change.
/// zoneId is the hamlet key (<see cref="HamletStores.KeyOf"/>).
/// </summary>
public static class RaidEvents
{
    /// <summary>The player drove a raid off before anything was stolen (live raid, lot M3).</summary>
    public static event Action<string /*zoneId*/, CreatureSpeciesId> RepelledByPlayer;
    /// <summary>The player killed a raptor or a bear by a hamlet at night.</summary>
    public static event Action<string /*zoneId*/, CreatureSpeciesId> PredatorKilledByPlayer;
    /// <summary>The player dressed the wound of a villager with a bandage.</summary>
    public static event Action<string /*zoneId*/, string /*npcName*/> NPCHealedByPlayer;
    /// <summary>A raid got into the stores (food and hides actually taken, possibly 0).</summary>
    public static event Action<string /*zoneId*/, CreatureSpeciesId, int /*foodTaken*/, int /*hidesTaken*/> RaidSucceeded;
    /// <summary>A live raid begins: the predators appear at the edge of the hamlet (live is always true for now).</summary>
    public static event Action<string /*zoneId*/, CreatureSpeciesId, bool /*live*/> RaidStarted;
    /// <summary>A live raid is over: plundered, repelled (byPlayer: the player drove them off) or kept out by the guard.</summary>
    public static event Action<string /*zoneId*/, CreatureSpeciesId, RaidResult, bool /*byPlayer*/, int /*foodTaken*/> RaidEnded;
    /// <summary>The hamlet's hunters went after the raid's pack (lot M4).</summary>
    public static event Action<string /*zoneId*/, CreatureSpeciesId, int /*kills*/> RiposteDone;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        RepelledByPlayer = null;
        PredatorKilledByPlayer = null;
        NPCHealedByPlayer = null;
        RaidSucceeded = null;
        RaidStarted = null;
        RaidEnded = null;
        RiposteDone = null;
    }

    internal static void RaiseRepelled(string zoneId, CreatureSpeciesId species) => RepelledByPlayer?.Invoke(zoneId, species);
    internal static void RaisePredatorKilled(string zoneId, CreatureSpeciesId species) => PredatorKilledByPlayer?.Invoke(zoneId, species);
    internal static void RaiseHealed(string zoneId, string npcName) => NPCHealedByPlayer?.Invoke(zoneId, npcName);
    internal static void RaiseRaid(string zoneId, CreatureSpeciesId species, int food, int hides) => RaidSucceeded?.Invoke(zoneId, species, food, hides);
    internal static void RaiseRaidStarted(string zoneId, CreatureSpeciesId species, bool live) => RaidStarted?.Invoke(zoneId, species, live);
    internal static void RaiseRaidEnded(string zoneId, CreatureSpeciesId species, RaidResult result, bool byPlayer, int food) =>
        RaidEnded?.Invoke(zoneId, species, result, byPlayer, food);
    internal static void RaiseRiposte(string zoneId, CreatureSpeciesId species, int kills) => RiposteDone?.Invoke(zoneId, species, kills);
}
