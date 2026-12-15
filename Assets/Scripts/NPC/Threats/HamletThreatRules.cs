using System;
using System.Collections.Generic;

/// <summary>Predator kinds that raid hamlets (T-rex never, brachiosaur and rabbits never).</summary>
public enum ThreatKind { Raptor, Bear }

/// <summary>One hamlet as the nightly draw sees it (filled by <see cref="HamletThreats"/> or the balance simulation).</summary>
public struct ThreatSite
{
    public string zoneId;
    /// <summary>Distance (m) to the nearest raptor / bear territory with animals (float.MaxValue if none).</summary>
    public float raptorDistance, bearDistance;
    /// <summary>Mean hunger of those territories' animals (model scale, about -0.3..1).</summary>
    public float raptorHunger, bearHunger;
    public int food, foodCapacity, foodFloor;
    public int hides, hidesCapacity, hidesFloor;
    public bool fire, vigil, palisade;
    /// <summary>Hunters living there, home and fit.</summary>
    public int hunters;
    /// <summary>First night (index) the hamlet may be tried again.</summary>
    public int respiteUntilNight;
    /// <summary>Left out tonight (the awake player is there: the live raid is lot M3).</summary>
    public bool excluded;
    /// <summary>The awake player is in the hamlet: a raid there is played live (lot M3).</summary>
    public bool live;
}

/// <summary>What happened tonight, world-wide.</summary>
public struct NightOutcome
{
    public bool attempted;
    public int site;
    public ThreatKind kind;
    /// <summary>Chance the try had of getting into the stores (after the guard).</summary>
    public float chance;
    public bool success;
    public int food, hides;
    public bool injury;
}

/// <summary>
/// The rules of the night raids (SPEC_menace_hameaux §2), without Unity: <see cref="HamletThreats"/>
/// runs them on the live hamlets, the balance simulation on a model of them.
///   tonight:  P(try) = WorldAttemptChance × hunger of the hungriest threat (one try at most, world-wide);
///   where:    weight = (raptor weight + bear weight) × scent, a weight = proximity × hunger factor;
///   success:  guard = fire × hunters × palisade (× vigil);
///   theft:    a few portions, at most MaxFoodShare of the store, never below the floor (ADR 0002);
///   respite:  RespiteNightsAfterRaid / AfterAttempt nights for that hamlet.
/// </summary>
public static class HamletThreatRules
{
    static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;

    public static float Proximity(float distance)
    {
        if (distance >= HamletThreatConfig.ProximityZeroMeters) return 0f;
        return Clamp01((HamletThreatConfig.ProximityZeroMeters - distance)
                       / (HamletThreatConfig.ProximityZeroMeters - HamletThreatConfig.ProximityFullMeters));
    }

    public static float HungerFactor(float hunger)
    {
        return HamletThreatConfig.HungerFloorFactor + (1f - HamletThreatConfig.HungerFloorFactor) * Clamp01(hunger / HamletThreatConfig.HungerFull);
    }

    public static float Scent(in ThreatSite s)
    {
        float food = s.foodCapacity > 0 ? (float)s.food / s.foodCapacity : 0f;
        float hides = s.hidesCapacity > 0 ? (float)s.hides / s.hidesCapacity : 0f;
        return HamletThreatConfig.ScentBase + HamletThreatConfig.ScentFood * food
               + (hides > HamletThreatConfig.HidesScentLevel ? HamletThreatConfig.ScentHides : 0f);
    }

    public static float RaptorWeight(in ThreatSite s) => Proximity(s.raptorDistance) * HungerFactor(s.raptorHunger);
    public static float BearWeight(in ThreatSite s) => HamletThreatConfig.BearWeight * Proximity(s.bearDistance) * HungerFactor(s.bearHunger);

    /// <summary>How much the hamlet draws the predators tonight (0: out of reach).</summary>
    public static float Weight(in ThreatSite s) => (RaptorWeight(s) + BearWeight(s)) * Scent(s);

    /// <summary>Chance a try on the hamlet gets into the stores.</summary>
    public static float Guard(bool fire, bool vigil, int hunters, bool palisade)
    {
        float g = 1f;
        if (fire) g *= HamletThreatConfig.FireGuard;
        if (vigil) g *= HamletThreatConfig.VigilGuard;
        if (hunters > 0) g *= Math.Max(HamletThreatConfig.MinHunterGuard, (float)Math.Pow(HamletThreatConfig.HunterGuard, hunters));
        if (palisade) g *= HamletThreatConfig.PalisadeGuard;
        return g;
    }

    public static float Guard(in ThreatSite s) => Guard(s.fire, s.vigil, s.hunters, s.palisade);

    /// <summary>Hamlet may be tried tonight.</summary>
    public static bool Eligible(in ThreatSite s, int night) => !s.excluded && night >= s.respiteUntilNight && Weight(s) > 0f;

    /// <summary>Chance of a try somewhere tonight (the hungriest threat in reach drives it).</summary>
    public static float AttemptChance(IList<ThreatSite> sites, int night)
    {
        float hunger = 0f;
        bool any = false;
        for (int i = 0; i < sites.Count; i++)
        {
            ThreatSite s = sites[i];
            if (!Eligible(s, night)) continue;
            any = true;
            if (Proximity(s.raptorDistance) > 0f) hunger = Math.Max(hunger, HungerFactor(s.raptorHunger));
            if (Proximity(s.bearDistance) > 0f) hunger = Math.Max(hunger, HungerFactor(s.bearHunger));
        }
        return any ? HamletThreatConfig.WorldAttemptChance * hunger : 0f;
    }

    /// <summary>Units a raid takes from a store: the roll, capped by the share and by the floor.</summary>
    public static int Theft(int roll, int amount, int floor, float maxShare)
    {
        int cap = Math.Max(1, (int)Math.Floor(amount * maxShare));
        int spare = Math.Max(0, amount - floor);
        return Math.Max(0, Math.Min(roll, Math.Min(cap, spare)));
    }

    /// <summary>
    /// The whole nightly draw. Pure: reads <paramref name="sites"/>, never changes them (the caller
    /// applies the theft and the respite). <paramref name="night"/> is the night index.
    /// </summary>
    public static NightOutcome ResolveNight(IList<ThreatSite> sites, int night, Random rng)
    {
        var o = new NightOutcome { site = -1 };
        if (rng.NextDouble() >= AttemptChance(sites, night)) return o;

        float total = 0f;
        for (int i = 0; i < sites.Count; i++) if (Eligible(sites[i], night)) total += Weight(sites[i]);
        if (total <= 0f) return o;
        double pick = rng.NextDouble() * total;
        for (int i = 0; i < sites.Count; i++)
        {
            if (!Eligible(sites[i], night)) continue;
            pick -= Weight(sites[i]);
            if (pick <= 0d || o.site < 0) o.site = i;
            if (pick <= 0d) break;
        }
        return ResolveTry(sites[o.site], o.site, rng);
    }

    /// <summary>A try on one hamlet (also the console « menace simule »).</summary>
    public static NightOutcome ResolveTry(in ThreatSite s, int index, Random rng)
    {
        var o = new NightOutcome { attempted = true, site = index };
        float r = RaptorWeight(s), b = BearWeight(s);
        o.kind = r + b > 0f && rng.NextDouble() * (r + b) >= r ? ThreatKind.Bear : ThreatKind.Raptor;
        o.chance = Guard(s);
        o.success = rng.NextDouble() < o.chance;
        if (!o.success) return o;

        if (o.kind == ThreatKind.Bear)
        {
            o.food = Theft(rng.Next(HamletThreatConfig.BearFoodMin, HamletThreatConfig.BearFoodMax + 1), s.food, s.foodFloor, HamletThreatConfig.MaxFoodShare);
            o.hides = Theft(rng.Next(HamletThreatConfig.BearHidesMin, HamletThreatConfig.BearHidesMax + 1), s.hides, s.hidesFloor, HamletThreatConfig.MaxHidesShare);
        }
        else
        {
            o.food = Theft(rng.Next(HamletThreatConfig.RaptorFoodMin, HamletThreatConfig.RaptorFoodMax + 1), s.food, s.foodFloor, HamletThreatConfig.MaxFoodShare);
        }
        o.injury = rng.NextDouble() < HamletThreatConfig.InjuryChance;
        return o;
    }

    /// <summary>Respite after the outcome: first night the hamlet may be tried again.</summary>
    public static int RespiteUntil(in NightOutcome o, int night)
    {
        return night + 1 + (o.success ? HamletThreatConfig.RespiteNightsAfterRaid : HamletThreatConfig.RespiteNightsAfterAttempt);
    }
}
