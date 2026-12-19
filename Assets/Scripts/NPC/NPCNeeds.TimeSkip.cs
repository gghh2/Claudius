using UnityEngine;

/// <summary>
/// Time skip catch-up of the NPC needs (SPEC_survie §1.1, order 180: after the hamlet stores have
/// been fed by the skipped chores (150), before the routines place the NPCs (200)).
/// Every NPC lives the skipped span together, hour by hour, so that they share the hamlet stores
/// as they would have: asleep at night (in its house, else by the fire), awake by day; at midday a
/// villager of a hamlet short of food brings portions back from the market (<see cref="HamletTrade"/>);
/// the meals whose hour falls in the span come out of the store (missed if it is empty); a thirsty
/// NPC drinks mid-morning and mid-afternoon. Food carried home when the skip began is delivered first.
/// </summary>
public partial class NPCNeeds
{
    const float SleepFromHour = 22f, SleepToHour = 6f;
    static readonly float[] DrinkCheckHours = { 10f, 16f };

    sealed class CatchUp : ITimeSkipListener
    {
        public int SkipOrder => 180;
        public void OnTimeSkipped(TimeSkip skip) => CatchUpAll(skip);
    }

    static readonly CatchUp catchUp = new CatchUp();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void RegisterCatchUp() => TimeSkipBus.Register(catchUp);   // the bus is cleared at SubsystemRegistration

    static void CatchUpAll(TimeSkip skip)
    {
        if (all.Count == 0) return;
        foreach (NPCNeeds n in all)
        {
            n.pendingMinutes = 0f;
            if (n.Routine != null) n.Routine.DeliverCarriedFood();
        }
        HamletHunts.CatchUpLive();   // parties out come back with their haul

        float t = skip.FromMinutes;
        while (t < skip.ToMinutes)
        {
            float next = Mathf.Min(skip.ToMinutes, (Mathf.Floor(t / 60f) + 1f) * 60f);
            float midHour = (((t + next) * 0.5f) % 1440f) / 60f;
            bool asleep = IsNightHour(midHour);
            float hours = (next - t) / 60f;
            float midMinute = (t + next) * 0.5f;
            foreach (NPCNeeds n in all)
            {
                // The night watchers sleep other hours: up in their shift, the morning rest after the second (HamletNightWatch).
                n.LiveHour(hours, n.Routine != null ? HamletNightWatch.SkipAsleep(n.Routine, midMinute, asleep) : asleep);
                if (n.RunsOwnMeals) n.Routine.AbstractForage(t, next);
            }
            HamletHunts.AbstractStep(t, next);   // a skipped dawn: the hamlets short of food hunt

            if (Crosses(t, next, HamletTrade.MarketHour))
                foreach (NPCNeeds n in all)
                    if (n.RunsOwnMeals) n.Routine.AbstractMarketRun();
            for (MealKind k = MealKind.Breakfast; k <= MealKind.Supper; k++)
            {
                if (!Crosses(t, next, MealHour(k))) continue;
                foreach (NPCNeeds n in all) n.SkippedMeal(k, next);
            }
            foreach (float h in DrinkCheckHours)
            {
                if (!Crosses(t, next, h)) continue;
                foreach (NPCNeeds n in all)
                    if (n.Thirst >= NeedLevel.Low) n.Drink(null, next, false);
            }
            t = next;
        }
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[Needs] {all.Count} PNJ après le saut de {skip.Hours:F1} h");
    }

    void LiveHour(float hours, bool asleep)
    {
        SleepQuality bed = Routine != null && Routine.HasHouse ? SleepQuality.Shelter : SleepQuality.Campfire;
        Advance(hours, asleep ? NeedsActivity.Sleeping : NeedsActivity.Awake, asleep ? bed : SleepQuality.None);
    }

    static bool IsNightHour(float hour) => hour >= SleepFromHour || hour < SleepToHour;

    void SkippedMeal(MealKind kind, float minute)
    {
        if (kind == MealKind.Lunch && !WantsLunch) return;
        if (RunsOwnMeals) TakeMeal(kind, null, minute, false);
        else if (!Taken(kind, minute)) { MarkTaken(kind, minute); Eat(1f); }
    }

    /// <summary>True if the hour of day <paramref name="hour"/> falls in (fromMin, toMin] (monotonic minutes).</summary>
    static bool Crosses(float fromMin, float toMin, float hour)
    {
        float day = Mathf.Floor(fromMin / 1440f) * 1440f;
        for (float at = day + hour * 60f; at <= toMin; at += 1440f)
            if (at > fromMin) return true;
        return false;
    }
}
