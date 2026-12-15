using System;
using UnityEngine;

/// <summary>The three meals of an NPC's day (SPEC_survie §1.5), plus an off-schedule one when starving.</summary>
public enum MealKind { Breakfast, Lunch, Supper, Extra }

/// <summary>
/// Hunger, thirst and fatigue of an NPC (SPEC_survie §1.5 / §2.5, Lot 2 of the NPC plan): the
/// same <see cref="NeedsModel"/> maths as the player, with the NPC profile (satiety 36 h,
/// hydration 20 h, energy 18 h awake, 8 h of sleep). Added by <see cref="NPC"/>.
///
/// Holds the state and the facts; <see cref="NPCRoutine"/> decides where the NPC goes for them
/// (NPCRoutine.Needs.cs: meals, drinks, naps). Meals come out of the home hamlet's food store
/// (<see cref="HamletStores"/>, one portion each); an NPC finding it empty goes hungry and,
/// once its belly is low, is « weakened » (slower, home in the afternoon). NPCs never die
/// (ADR 0001): an empty gauge does nothing else.
///
/// Time: game minutes only (<see cref="GameClock.SimulationDeltaMinutes"/>, summed each frame,
/// integrated every <see cref="IntegrateEveryMinutes"/>); a time skip is caught up in one block,
/// every NPC hour by hour together (NPCNeeds.TimeSkip.cs, order 180).
/// Notable facts (meal taken or missed, drink, a need interrupting work) are published on
/// <see cref="Noted"/>: the seam of the NPC day log (Lot 3).
/// </summary>
[DisallowMultipleComponent]
public partial class NPCNeeds : MonoBehaviour
{
    public const float MealSatiety = 30f;      // one portion
    public const float MealHydration = 15f;    // the soup, the drink at the table
    const float IntegrateEveryMinutes = 2f;
    const float WeakenedPaceFactor = 0.85f;
    const float DrinkCooldownMinutes = 12f * 60f;   // a « low » thirst walks to the water once per half day
    static readonly Vector2 NewGameRange = new Vector2(60f, 100f);
    const string MealSource = "repas";

    /// <summary>(needs, French fact for the day log: « a soupé au feu du hameau »).</summary>
    public static event Action<NPCNeeds, string> Noted;

    static NeedsProfile profile;
    static readonly System.Collections.Generic.List<NPCNeeds> all = new System.Collections.Generic.List<NPCNeeds>();

    NeedsState state;
    bool initialized;
    float pendingMinutes;
    int mealDay = -1;
    int mealsTaken;              // bit per MealKind of mealDay
    bool lackedFood;             // the last meal found the store empty
    float rationShare;           // meals eaten on the current store portion (HamletTrade.MealsPerPortion)
    float lastDrinkMinute = float.NegativeInfinity;
    NPCRoutine routine;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Noted = null; profile = null; all.Clear(); }

    /// <summary>The NPC profile (code values, SPEC_survie §2.5; thresholds as the player).</summary>
    public static NeedsProfile Profile
    {
        get
        {
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<NeedsProfile>();
                profile.name = "NPCNeeds (defaults)";
                profile.hideFlags = HideFlags.DontSave;
                profile.satietyHoursToEmpty = 36f;
                profile.hydrationHoursToEmpty = 20f;
                profile.energyAwakeHoursToEmpty = 18f;
                profile.sleepEnergyPerHour = 100f / 8f;
                profile.followsDifficulty = false;   // villagers live at the Normal rates (Détente is for the player)
            }
            return profile;
        }
    }

    // ───────────────────────── State ─────────────────────────

    public NeedsState State => state;
    public NeedLevel Hunger => NeedsModel.Level(state.satiety, Profile);
    public NeedLevel Thirst => NeedsModel.Level(state.hydration, Profile);
    public NeedLevel Fatigue => NeedsModel.Level(state.energy, Profile);

    public bool ThirstCritical => Thirst >= NeedLevel.Critical;
    public bool HungerCritical => Hunger >= NeedLevel.Critical;
    public bool FatigueCritical => Fatigue >= NeedLevel.Critical;

    /// <summary>Thirsty (« low ») and no drink for half a day: worth a walk to the water.</summary>
    public bool WantsDrink => Thirst >= NeedLevel.Low && Now - lastDrinkMinute >= DrinkCooldownMinutes;

    /// <summary>The hamlet had nothing for its last meal and its belly is low: slower, home in the afternoon.</summary>
    public bool IsWeakened => lackedFood && Hunger >= NeedLevel.Low;

    /// <summary>Walking speed factor (×0.85 weakened).</summary>
    public float PaceFactor => IsWounded ? HamletThreatConfig.InjuredPaceFactor : IsWeakened ? WeakenedPaceFactor : 1f;

    /// <summary>Bitten in a night raid (<see cref="NPCInjuries"/>): slower, home all day, no hunt, « blessé ».</summary>
    public bool IsWounded => NPCInjuries.IsInjured(gameObject);

    /// <summary>Last reason a need took the NPC away from what it was doing (day log, Lot 3), or null.</summary>
    public string LastInterruption { get; private set; }

    static float Now => GameClock.Instance != null ? GameClock.Instance.TotalMinutes : 0f;

    NPCRoutine Routine => routine != null ? routine : (routine = GetComponent<NPCRoutine>());

    /// <summary>Lives the hamlet economy (meals from the store, walks for them): a settler, not a travelling merchant.</summary>
    bool RunsOwnMeals => Routine != null && Routine.RunsErrands;

    void Awake()
    {
        if (initialized) return;   // restored by the save before Awake
        state = new NeedsState(UnityEngine.Random.Range(NewGameRange.x, NewGameRange.y),
                               UnityEngine.Random.Range(NewGameRange.x, NewGameRange.y),
                               UnityEngine.Random.Range(NewGameRange.x, NewGameRange.y));
        initialized = true;
    }

    void OnEnable() { if (!all.Contains(this)) all.Add(this); }
    void OnDisable() => all.Remove(this);

    // ───────────────────────── Live ─────────────────────────

    void Update()
    {
        GameClock clock = GameClock.Instance;
        if (clock == null) return;
        pendingMinutes += clock.SimulationDeltaMinutes;
        if (pendingMinutes < IntegrateEveryMinutes) return;
        float hours = pendingMinutes / 60f;
        pendingMinutes = 0f;

        SleepQuality sleep = Routine != null ? Routine.SleepQualityNow : SleepQuality.None;
        if (!RunsOwnMeals && IsNightHour(clock.HourOfDay)) sleep = SleepQuality.Campfire;   // a merchant camps for the night
        Advance(hours, sleep != SleepQuality.None ? NeedsActivity.Sleeping : NeedsActivity.Awake, sleep);
        if (!RunsOwnMeals) FeedOnTheRoad(clock.TotalMinutes);
    }

    void Advance(float hours, NeedsActivity activity, SleepQuality sleep)
    {
        state = NeedsModel.Integrate(state, Profile, hours, activity, sleep, null);
    }

    /// <summary>Merchants and NPCs outside the routine eat at the usual hours and drink when thirsty, from their own bag.</summary>
    void FeedOnTheRoad(float minute)
    {
        if (WantsDrink) Drink(null, minute, false);
        float hour = (minute % 1440f) / 60f;
        for (MealKind k = MealKind.Breakfast; k <= MealKind.Supper; k++)
            if (hour >= MealHour(k) && !Taken(k, minute)) { MarkTaken(k, minute); Eat(1f); }
    }

    // ───────────────────────── Meals and drinks ─────────────────────────

    /// <summary>Usual hour of a meal (time skip catch-up, merchants).</summary>
    public static float MealHour(MealKind kind)
    {
        switch (kind)
        {
            case MealKind.Breakfast: return 7f;
            case MealKind.Lunch: return 12.5f;
            default: return 20f;
        }
    }

    /// <summary>Today's <paramref name="kind"/> already taken (or missed).</summary>
    public bool Taken(MealKind kind) => Taken(kind, Now);

    bool Taken(MealKind kind, float minute)
    {
        if (kind == MealKind.Extra) return false;
        return DayOf(minute) == mealDay && (mealsTaken & (1 << (int)kind)) != 0;
    }

    void MarkTaken(MealKind kind, float minute)
    {
        if (kind == MealKind.Extra) return;
        int day = DayOf(minute);
        if (day != mealDay) { mealDay = day; mealsTaken = 0; }
        mealsTaken |= 1 << (int)kind;
    }

    static int DayOf(float minute) => Mathf.FloorToInt(minute / 1440f);

    /// <summary>
    /// Today's <paramref name="kind"/> (once a day; Extra any time), one portion from the home
    /// hamlet's food store (free without a hamlet). <paramref name="where"/>: French place for the
    /// day log (« assis au feu du hameau »). False if already taken or the store is empty (then
    /// the NPC goes hungry: <see cref="IsWeakened"/> once its belly is low).
    /// </summary>
    public bool TakeMeal(MealKind kind, string where) => TakeMeal(kind, where, Now, true);

    bool TakeMeal(MealKind kind, string where, float minute, bool noteIt)
    {
        if (Taken(kind, minute)) return false;
        MarkTaken(kind, minute);
        HamletStores store = RunsOwnMeals ? HamletStores.ForNpc(gameObject) : null;
        if (store != null && !TakeRation(store))
        {
            lackedFood = true;
            Note($"a sauté {MealLabel(kind)} : plus de vivres au hameau");
            return false;
        }
        lackedFood = false;
        Eat(1f);
        if (noteIt) Note($"{PastMeal(kind)} {where}".TrimEnd());
        return true;
    }

    /// <summary>
    /// A meal's share of a store portion (<see cref="HamletTrade.MealsPerPortion"/>): needs food in the
    /// store, takes a whole portion once the shares add up to one.
    /// </summary>
    bool TakeRation(HamletStores store)
    {
        if (!store.Has(HamletResource.Food)) return false;
        rationShare += 1f / HamletTrade.MealsPerPortion;
        if (rationShare >= 1f && store.TryTake(HamletResource.Food, 1, MealSource)) rationShare -= 1f;
        return true;
    }

    /// <summary>Lunch is eaten only by a belly already low (breakfast and supper fill most of the day).</summary>
    public bool WantsLunch => Hunger >= NeedLevel.Low;

    /// <summary>True if a meal from the hamlet is possible now (food in store, or no hamlet economy).</summary>
    public bool FoodAvailable
    {
        get
        {
            HamletStores store = RunsOwnMeals ? HamletStores.ForNpc(gameObject) : null;
            return store == null || store.Has(HamletResource.Food);
        }
    }

    /// <summary>Found the store empty without trying a meal (a starving NPC that does not walk for nothing).</summary>
    public void MarkLackedFood() => lackedFood = true;

    public void Eat(float portions)
    {
        state.Set(NeedKind.Satiety, state.satiety + MealSatiety * portions);
        state.Set(NeedKind.Hydration, state.hydration + MealHydration * portions);
    }

    /// <summary>Drinks its fill. <paramref name="where"/>: French place for the day log (« au tonneau d'eau du hameau »).</summary>
    public void Drink(string where) => Drink(where, Now, true);

    void Drink(string where, float minute, bool noteIt)
    {
        state.Set(NeedKind.Hydration, 100f);
        lastDrinkMinute = minute;
        if (noteIt) Note($"a bu {where}".TrimEnd());
    }

    /// <summary>A need took the NPC away from what it was doing (« a laissé le travail pour aller boire »).</summary>
    public void NoteInterruption(string reason)
    {
        LastInterruption = reason;
        Note(reason);
    }

    void Note(string fact)
    {
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[Needs] {name} {fact} ({Summary()})");
        Noted?.Invoke(this, fact);
    }

    static string MealLabel(MealKind kind)
    {
        switch (kind)
        {
            case MealKind.Breakfast: return "le petit-déjeuner";
            case MealKind.Lunch: return "le déjeuner";
            case MealKind.Supper: return "le souper";
            default: return "un repas";
        }
    }

    static string PastMeal(MealKind kind)
    {
        switch (kind)
        {
            case MealKind.Breakfast: return "a pris son petit-déjeuner";
            case MealKind.Lunch: return "a déjeuné";
            case MealKind.Supper: return "a soupé";
            default: return "a mangé un morceau";
        }
    }

    // ───────────────────────── Text ─────────────────────────

    /// <summary>Short French note on a notable state for the chat prompt (« Votre état : ... »), or null.</summary>
    public string DescribeForPrompt()
    {
        string hunger = IsWeakened ? "vous êtes affaibli, le hameau n'a plus de vivres et vous avez le ventre vide"
            : Hunger == NeedLevel.Empty ? "vous mourez de faim"
            : Hunger == NeedLevel.Critical ? "vous avez très faim" : null;
        string thirst = Thirst == NeedLevel.Empty ? "vous mourez de soif" : Thirst == NeedLevel.Critical ? "vous avez très soif" : null;
        string fatigue = Fatigue >= NeedLevel.Critical ? "vous êtes épuisé" : null;
        string wound = IsWounded ? NPCInjuries.DescribeForPrompt(NPCInjuries.NameOf(gameObject)) : null;
        string parts = Join(Join(Join(hunger, thirst), fatigue), wound);
        return parts != null ? "Votre état : " + parts + "." : null;
    }

    static string Join(string a, string b) => a == null ? b : b == null ? a : a + ", " + b;

    /// <summary>« S 72 / H 40 / E 55 » (console, logs).</summary>
    public string Summary()
    {
        return $"S {state.satiety:F0} / H {state.hydration:F0} / E {state.energy:F0}" + (IsWeakened ? " affaibli" : "");
    }

    // ───────────────────────── Console and save ─────────────────────────

    /// <summary>Console: sets one need (0..100).</summary>
    public void SetNeed(NeedKind kind, float value)
    {
        state.Set(kind, value);
        if (kind == NeedKind.Satiety && value >= Profile.lowThreshold) lackedFood = false;
    }

    /// <summary>Needs of the NPC for the save; false without the component.</summary>
    public static bool TryCapture(GameObject npc, out NeedsState saved)
    {
        NPCNeeds needs = npc != null ? npc.GetComponent<NPCNeeds>() : null;
        saved = needs != null ? needs.state : default;
        return needs != null;
    }

    /// <summary>Restores the saved needs (load), adding the component if the NPC has none yet.</summary>
    public static void Restore(GameObject npc, NeedsState saved)
    {
        if (npc == null) return;
        NPCNeeds needs = npc.GetComponent<NPCNeeds>();
        if (needs == null) needs = npc.AddComponent<NPCNeeds>();
        needs.state = saved;
        needs.initialized = true;
        needs.pendingMinutes = 0f;
        needs.lackedFood = false;
    }
}
