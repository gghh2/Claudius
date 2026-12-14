using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// What a hamlet can sustain beyond its stores (Lot 5 of the NPC plan): hunter slots derived from
/// the game living nearby, so that hunting stays bounded by the fauna and not a free food tap.
///   - game = herbivores of <see cref="EcosystemManager"/> (never an invulnerable species) whose
///     territory lies within <see cref="NPCHuntConfig.GameRadius"/> of the hamlet fire, weighted by
///     <see cref="NPCHuntConfig.Game.gameWeight"/>, smoothed over the days (<see cref="NPCHuntConfig.GameSmoothing"/>);
///   - slots = clamp(floor(game / <see cref="NPCHuntConfig.GamePerHunter"/>), 0, homes / 2);
///   - sampled once per game day, never per frame.
/// Who hunts is <see cref="HunterRoster"/>; the kills go through the ecosystem
/// (<see cref="EcosystemModel.ResolveHumanHunt"/>) and the stores (<see cref="HamletHunts"/>).
/// </summary>
public static class HamletCapacity
{
    static readonly Dictionary<string, float> smoothedGame = new Dictionary<string, float>();
    static readonly Dictionary<string, int> sampledDay = new Dictionary<string, int>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        smoothedGame.Clear();
        sampledDay.Clear();
    }

    /// <summary>Hunter slots of <paramref name="hamlet"/> today (0 without fauna).</summary>
    public static int HunterSlots(NPCHamlet hamlet)
    {
        if (hamlet == null) return 0;
        int byGame = Mathf.FloorToInt(SmoothedGame(hamlet) / NPCHuntConfig.GamePerHunter);
        return Mathf.Clamp(byGame, 0, hamlet.Homes.Count / 2);
    }

    /// <summary>Weighted herbivore game around <paramref name="hamlet"/> now (-1 if the ecosystem is not running).</summary>
    public static float GameNear(NPCHamlet hamlet)
    {
        EcosystemManager m = EcosystemManager.Instance;
        if (hamlet == null || m == null || !m.Initialized || m.Model == null) return -1f;
        float total = 0f;
        Vector3 fire = hamlet.GatheringPoint;
        foreach (EcosystemTerritory t in m.Model.Territories)
        {
            if (!NPCHuntConfig.TryGet(t.species, out NPCHuntConfig.Game game) || game.gameWeight <= 0f) continue;
            EcosystemSpeciesProfile p = m.Config.Profile(t.species);
            if (p == null || p.invulnerable || p.diet != EcosystemDiet.Herbivore) continue;
            if (WorldRouteGraph.FlatDistance(t.center, fire) > NPCHuntConfig.GameRadius) continue;
            total += game.gameWeight * t.members.Count;
        }
        return total;
    }

    /// <summary>Game smoothed over the days (sampled at the first call of a game day).</summary>
    public static float SmoothedGame(NPCHamlet hamlet)
    {
        string key = HamletStores.KeyOf(hamlet);
        int day = GameClock.Instance != null ? GameClock.Instance.Day : 0;
        if (key != null && sampledDay.TryGetValue(key, out int d) && d == day) return smoothedGame[key];
        float now = GameNear(hamlet);
        if (now < 0f) return smoothedGame.TryGetValue(key ?? "", out float last) ? last : 0f;   // fauna not ready: not cached
        float value = key != null && smoothedGame.TryGetValue(key, out float old)
            ? Mathf.Lerp(old, now, NPCHuntConfig.GameSmoothing) : now;
        if (key != null) { smoothedGame[key] = value; sampledDay[key] = day; }
        return value;
    }
}
