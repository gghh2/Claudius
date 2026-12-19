using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// What a chore produces for the hamlet stores, per game hour actually worked (bouts only, the
/// pauses between bouts produce nothing), plus the dead wood every villager brings home.
/// Balance (measured in Play, 29 NPCs in 10 hamlets, 1 to 6 each, about a third on chores):
///   - a 9 h working day at a ~0.78 bout duty is ~7 h worked;
///   - Field 1.6 food/h ≈ 11 meals, Gather 1.0 food/h ≈ 7 meals (+3.5 herbs) a day; a herb trade's
///     gathering 1.2 herbs/h ≈ 8.4 herbs (+2 food) a day, the shops' herbs come from there;
///   - firewood: Woodcut 1.2/h ≈ 8.4, Woodpile 1.0/h ≈ 7 a day, and <see cref="DeadwoodPerDay"/> per
///     villager; the fire burns <see cref="HamletStoresKeeper.FireBurnPerHour"/> (grows with the
///     hamlet): a hamlet of 4+ breaks even on dead wood alone, a smaller one slowly runs short
///     unless someone splits or cuts wood;
///   - fodder (hay, user decision of 2026-12-16): Hay 0.6/h ≈ 4 bales, Scythe 0.8/h ≈ 5.6 a day; a beast of the
///     pen eats about 0.8 a day (DomesticPen.Feed.cs). Only a hamlet with a pen keeps fodder (capacity 0
///     elsewhere: the hay of a pen-less hamlet is lost, as before).
/// Tuning lives here only.
/// </summary>
public static class ChoreYield
{
    /// <summary>Share of the chore hours spent in bouts (bout 50-120 s, pause 12-35 s): used by the time-skip catch-up.</summary>
    public const float BoutDuty = 0.78f;

    /// <summary>Share of the days an NPC without trade nor workplace takes a chore (NPCRoutine.PickUntypedChore).</summary>
    public const float UntypedChoreChance = 0.7f;

    /// <summary>
    /// Chores drawn by an NPC without trade, weighted (beds 3, racks 2, piles 2, bushes 1; broom, rake,
    /// pitchfork, scythe 1 each, corvees2). The four tool chores keep the hamlet tidy and fed in hay for
    /// the beasts: the broom brings nothing, the rake a little food, the pitchfork and the scythe fodder.
    /// </summary>
    public static readonly KeyValuePair<ChoreKind, int>[] UntypedMix =
    {
        new KeyValuePair<ChoreKind, int>(ChoreKind.Field, 3), new KeyValuePair<ChoreKind, int>(ChoreKind.Hides, 2),
        new KeyValuePair<ChoreKind, int>(ChoreKind.Woodpile, 2), new KeyValuePair<ChoreKind, int>(ChoreKind.Gather, 1),
        new KeyValuePair<ChoreKind, int>(ChoreKind.Sweep, 1), new KeyValuePair<ChoreKind, int>(ChoreKind.Rake, 1),
        new KeyValuePair<ChoreKind, int>(ChoreKind.Hay, 1), new KeyValuePair<ChoreKind, int>(ChoreKind.Scythe, 1),
    };

    /// <summary>A cultivator's day at the beds is a raking day this often (the rake turns the soil, little harvest).</summary>
    public const float FieldRakeDayChance = 0.25f;

    /// <summary>Dead wood each villager brings home a day, whatever its work (an armful on the way back).</summary>
    public const float DeadwoodPerDay = 0.75f;
    public const string DeadwoodSource = "bois mort ramassé";

    /// <summary>Healers and foragers gather herbs until this hour, then go to their workplace (<see cref="NPCWorkplaces.GathersMorningOnly"/>).</summary>
    public const float MorningChoreEndHour = 12f;

    /// <summary>Longest bout credited at once (game minutes): a bout cut by a pause of the game never pays more.</summary>
    public const float MaxBoutMinutes = 180f;

    public struct Output
    {
        public HamletResource resource;
        public float perHour;
        public Output(HamletResource resource, float perHour) { this.resource = resource; this.perHour = perHour; }
    }

    static readonly Output[] None = new Output[0];
    static readonly Output[] Field = { new Output(HamletResource.Food, 1.6f) };
    static readonly Output[] Gather = { new Output(HamletResource.Food, 1.0f), new Output(HamletResource.Herbs, 0.5f) };
    /// <summary>Gather by a herb trade (herboriste, guérisseur, cueilleur, fouilleur: <see cref="NPCWorkplaces.IsHerbGatherer"/>): herbs first.</summary>
    static readonly Output[] HerbGather = { new Output(HamletResource.Herbs, 1.2f), new Output(HamletResource.Food, 0.3f) };
    /// <summary>A herb trade whose hamlet has herbs enough (<see cref="HerbsPlentyLevel"/>) picks berries instead.</summary>
    static readonly Output[] BerryGather = { new Output(HamletResource.Food, 1.0f) };
    /// <summary>Herb level of the stores from which herb gatherers stop picking herbs (demand-driven, no herb pile-up).</summary>
    public const float HerbsPlentyLevel = 0.7f;
    static readonly Output[] Woodcut = { new Output(HamletResource.Firewood, 1.2f) };
    static readonly Output[] Woodpile = { new Output(HamletResource.Firewood, 1.0f) };
    static readonly Output[] Hides = { new Output(HamletResource.Hides, 0.3f) };
    /// <summary>Raking the beds (weeding, loosening): a little of the beds' food.</summary>
    static readonly Output[] Rake = { new Output(HamletResource.Food, 0.5f) };
    /// <summary>Turning and loading the hay at the stack or the pen (pitchfork): bales of fodder.</summary>
    static readonly Output[] Hay = { new Output(HamletResource.Fodder, 0.6f) };
    /// <summary>Mowing the tall grass at the forest edge (scythe): the hay of tomorrow, a little more.</summary>
    static readonly Output[] Scythe = { new Output(HamletResource.Fodder, 0.8f) };
    /// <summary>Fishing (SPEC_peche §5.2): at most this, × min(1, N/K × 1.4) of the water (<see cref="FishStocks"/>).</summary>
    static readonly Output[] Fish = { new Output(HamletResource.Food, FishStocks.NpcFoodPerHour) };

    /// <summary>Fishing hours (when it bites): the morning and the evening (SPEC_peche §5.1).</summary>
    public const float FishMorningStart = 6f, FishMorningEnd = 11f, FishEveningStart = 17f, FishEveningEnd = 20f;

    /// <summary>A fisher works at this hour of day.</summary>
    public static bool IsFishingHour(float hour) =>
        hour >= FishMorningStart && hour < FishMorningEnd || hour >= FishEveningStart && hour < FishEveningEnd;

    /// <summary>Fishing hours in [fromMin, toMin) (monotonic game minutes), for the time-skip catch-up.</summary>
    public static float FishingHoursIn(float fromMin, float toMin) =>
        HamletStoresKeeper.HoursInWindow(fromMin, toMin, FishMorningStart, FishMorningEnd)
        + HamletStoresKeeper.HoursInWindow(fromMin, toMin, FishEveningStart, FishEveningEnd);

    /// <summary>An NPC without trade may fish (weight 1) when a shore is this close to home (m).</summary>
    public const float UntypedFishShoreDistance = 150f;
    public const int UntypedFishWeight = 1;

    /// <summary>Outputs of <paramref name="kind"/>; a herb trade's gathering (<paramref name="herbFocus"/>) yields mostly herbs.</summary>
    public static Output[] For(ChoreKind kind, bool herbFocus)
    {
        return herbFocus && kind == ChoreKind.Gather ? HerbGather : For(kind);
    }

    public static Output[] For(ChoreKind kind)
    {
        switch (kind)
        {
            case ChoreKind.Field: return Field;
            case ChoreKind.Gather: return Gather;
            case ChoreKind.Woodcut: return Woodcut;
            case ChoreKind.Woodpile: return Woodpile;
            case ChoreKind.Hides: return Hides;
            case ChoreKind.Fish: return Fish;
            case ChoreKind.Rake: return Rake;
            case ChoreKind.Hay: return Hay;
            case ChoreKind.Scythe: return Scythe;
            default: return None;   // Sweep: upkeep, nothing for the stores
        }
    }

    /// <summary>Credits <paramref name="workedHours"/> of <paramref name="kind"/> to <paramref name="store"/> (fractions accumulate there).</summary>
    public static void Credit(HamletStores store, ChoreKind kind, float workedHours, string source, bool herbFocus = false)
    {
        if (store == null || workedHours <= 0f) return;
        // Fishing takes fish out of the hamlet's water, the yield follows the stock (SPEC_peche §5.2).
        if (kind == ChoreKind.Fish) { FishStocks.CreditHamlet(store, workedHours, source); return; }
        Output[] outputs = herbFocus && kind == ChoreKind.Gather && store.Level01(HamletResource.Herbs) >= HerbsPlentyLevel
            ? BerryGather : For(kind, herbFocus);
        foreach (Output o in outputs) store.Add(o.resource, o.perHour * workedHours, source);
    }

    /// <summary>
    /// Expected production of an NPC without trade over <paramref name="hours"/> of its working
    /// window, when its chore of that day is not drawn yet (time-skip catch-up).
    /// </summary>
    public static void CreditUntypedExpectation(HamletStores store, float hours)
    {
        if (store == null || hours <= 0f) return;
        int total = 0;
        foreach (var kv in UntypedMix) total += kv.Value;
        foreach (var kv in UntypedMix)
            Credit(store, kv.Key, hours * UntypedChoreChance * kv.Value / total, SourceOf(kv.Key));
    }

    /// <summary>Source reason of a chore production (day log, fact exchange).</summary>
    public static string SourceOf(ChoreKind kind)
    {
        switch (kind)
        {
            case ChoreKind.Field: return "corvée : potager";
            case ChoreKind.Gather: return "corvée : cueillette";
            case ChoreKind.Woodcut: return "corvée : abattage";
            case ChoreKind.Woodpile: return "corvée : bûches";
            case ChoreKind.Hides: return "corvée : peaux";
            case ChoreKind.Fish: return "corvée : pêche";
            case ChoreKind.Sweep: return "corvée : balayage";
            case ChoreKind.Rake: return "corvée : ratissage";
            case ChoreKind.Hay: return "corvée : foin";
            case ChoreKind.Scythe: return "corvée : fauche";
            default: return "corvée";
        }
    }
}
