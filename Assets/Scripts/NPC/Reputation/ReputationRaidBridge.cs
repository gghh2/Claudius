using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Night threats (SPEC_menace_hameaux) feed the hamlet reputation (SPEC_reputation): the threat lot
/// publishes <see cref="RaidEvents"/>, this bridge turns them into regard. Posed only with that lot.
///   - a raid driven off: +<see cref="Repelled"/>;
///   - a raid predator killed by the hamlet: +<see cref="PredatorKilled"/>, once per hamlet and game hour;
///   - a wounded villager bandaged: +<see cref="Healed"/> to the hamlet, +<see cref="HealedBias"/> to that villager;
///   - a successful raid costs nothing (user decision: doing nothing costs nothing).
/// </summary>
public static class ReputationRaidBridge
{
    public const float Repelled = 6f, PredatorKilled = 3f, Healed = 4f, HealedBias = 8f;

    // zoneId -> game hour of the last predator credited.
    static readonly Dictionary<string, int> lastKillHour = new Dictionary<string, int>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => lastKillHour.Clear();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Subscribe()
    {
        RaidEvents.RepelledByPlayer -= OnRepelled;
        RaidEvents.RepelledByPlayer += OnRepelled;
        RaidEvents.PredatorKilledByPlayer -= OnPredatorKilled;
        RaidEvents.PredatorKilledByPlayer += OnPredatorKilled;
        RaidEvents.NPCHealedByPlayer -= OnHealed;
        RaidEvents.NPCHealedByPlayer += OnHealed;
    }

    static void OnRepelled(string zoneId, CreatureSpeciesId species)
    {
        HamletReputation.Add(zoneId, Repelled, ReputationReason.RaidDefence,
            $"le voyageur a chassé {CreatureSpecies.WithArticle(species)} qui rôdait à « {HamletLabel.Of(zoneId)} »");
    }

    static void OnPredatorKilled(string zoneId, CreatureSpeciesId species)
    {
        if (string.IsNullOrEmpty(zoneId)) return;
        int hour = GameClock.Instance != null ? Mathf.FloorToInt(GameClock.Instance.TotalMinutes / 60f) : 0;
        if (lastKillHour.TryGetValue(zoneId, out int last) && last == hour) return;
        lastKillHour[zoneId] = hour;
        HamletReputation.Add(zoneId, PredatorKilled, ReputationReason.RaidDefence,
            $"le voyageur a abattu {CreatureSpecies.WithArticle(species)} près de « {HamletLabel.Of(zoneId)} »");
    }

    static void OnHealed(string zoneId, string npcName)
    {
        HamletReputation.AddBias(npcName, HealedBias);
        HamletReputation.Add(zoneId, Healed, ReputationReason.WoundedHealed,
            $"le voyageur a pansé la blessure de {npcName}", npcName);
    }
}
