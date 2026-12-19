using UnityEngine;

/// <summary>
/// Needs in the daily life of <see cref="NPCRoutine"/> (SPEC_survie §1.5, Lot 2 of the NPC plan):
/// <see cref="NPCNeeds"/> holds the gauges, this part decides what the NPC does about them.
///
/// As in Kingdoms, a need interrupts the current work with a reason (kept on
/// <see cref="NPCNeeds.LastInterruption"/> for the day log), then the work resumes by itself:
/// the next decision finds the agenda again (work, chore). Priorities (Decide):
///   1. critical thirst: walks to the nearest <see cref="WaterSource"/> (Errand.Drink);
///   2. critical hunger: walks to its hamlet's fire and eats a portion from the store (Errand.Meal);
///      store empty: no walk, it goes hungry (weakened);
///   3. critical fatigue (daytime): home, naps sitting on the ground;
///   then the usual business (market, friend, happening, chore, agenda), with, in between:
///   - lunch: a portion eaten where it stands around noon (at work: carried from home);
///   - a « low » thirst: a walk to the water, once per half day;
///   - weakened: slower (×0.85) and home in the afternoon.
/// Breakfast is taken leaving the house, supper sitting at the hamlet fire for the vigil, or at
/// home when there is none (no firewood, no hamlet). Energy comes back asleep (indoors, by the
/// fire) and while napping.
/// A quest giver stays where the player can find it: it eats and drinks on the spot.
/// </summary>
public partial class NPCRoutine
{
    const float WaterSearchRadius = 200f;
    const float AtSourceDistance = 3f;
    const float BreakfastFromHour = 5f, BreakfastToHour = 10f;   // awake without a WakeUp (after a time skip): breakfast still
    const float LunchFromHour = 11.5f, LunchToHour = 14f;
    const float WeakenedHomeFromHour = 12f;
    const float NeedRetryGameMinutes = 120f;   // a failed walk for a need is not retried before this
    static readonly Vector2 MealSeconds = new Vector2(25f, 45f);
    static readonly Vector2 DrinkSeconds = new Vector2(8f, 15f);
    static readonly Vector2 NapSeconds = new Vector2(60f, 90f);

    NPCNeeds needs;
    float needsBusyUntil;         // eating, drinking or napping on the spot (real time)
    float needRetryMinute = float.NegativeInfinity;
    bool napping;
    WaterSource drinkSource;

    NPCNeeds Needs => needs != null ? needs : (needs = GetComponent<NPCNeeds>());

    /// <summary>Runs errands (a settler); false for a travelling merchant.</summary>
    public bool RunsErrands => errandsEnabled;

    /// <summary>Asleep now, and where (needs: energy recovery); None when awake.</summary>
    public SleepQuality SleepQualityNow
    {
        get
        {
            if (Current == State.Sheltered) return SleepQuality.Shelter;
            if (RestingOutsideInMorning) return SleepQuality.Campfire;   // the night watcher's morning rest, homeless (NightWatch.cs)
            if (Current == State.Rest && !inVigil && nightFlag)
                return nightSpot == NightSpot.Tent ? SleepQuality.Camp   // a berth of the passers' tent
                     : nightSpot == NightSpot.Gathering ? SleepQuality.Campfire : SleepQuality.Outdoors;
            return napping ? SleepQuality.Camp : SleepQuality.None;   // a nap at home, sitting by the door
        }
    }

    /// <summary>Walking speed with the needs (weakened: slower).</summary>
    float Pace(float speed) => Needs != null ? speed * Needs.PaceFactor : speed;

    static float GameMinutes => GameClock.Instance != null ? GameClock.Instance.TotalMinutes : 0f;

    // ───────────────────────── Decisions ─────────────────────────

    /// <summary>
    /// Critical needs, before anything else. True if handled (<paramref name="walk"/>: a walk
    /// started); false lets the usual business decide.
    /// </summary>
    bool DecideUrgentNeeds(bool questBound, out bool walk)
    {
        walk = false;
        NPCNeeds n = Needs;
        if (n == null) return false;
        if (Time.time < needsBusyUntil) return true;   // eating, drinking, napping
        if (napping) EndNap();

        if (n.ThirstCritical && GameMinutes >= needRetryMinute)
            return GoDrink(questBound, "a laissé ce qu'il faisait pour aller boire, assoiffé", out walk);
        if (n.HungerCritical && GameMinutes >= needRetryMinute)
        {
            if (n.FoodAvailable) return GoEat(questBound, "a laissé ce qu'il faisait pour aller manger, affamé", out walk);
            n.MarkLackedFood();
        }
        if (n.FatigueCritical && !questBound) return GoNap(out walk);
        return false;
    }

    /// <summary>Lunch, a « low » thirst, a weakened afternoon: between two bouts of the day's business.</summary>
    bool DecideDailyNeeds(bool questBound, out bool walk)
    {
        walk = false;
        NPCNeeds n = Needs;
        if (n == null || choreBout) return false;   // never in the middle of a chore bout
        float h = GameClock.Instance.HourOfDay;

        if (h >= BreakfastFromHour && h < BreakfastToHour && !nightFlag && !n.Taken(MealKind.Breakfast))
        {
            EatHere(MealKind.Breakfast, CurrentErrand == Errand.Home ? "chez lui" : "en chemin, une portion emportée");
            return true;
        }
        if (h >= LunchFromHour && h < LunchToHour && !n.Taken(MealKind.Lunch) && n.WantsLunch)
        {
            EatHere(MealKind.Lunch, CurrentErrand == Errand.Work || CurrentErrand == Errand.Chore
                ? "sur son lieu de travail, une portion emportée"
                : CurrentErrand == Errand.Home ? "chez lui" : "en chemin, une portion emportée");
            return true;
        }
        if (n.WantsDrink && GameMinutes >= needRetryMinute)
            return GoDrink(questBound, "a fait une pause pour aller boire", out walk);
        if (n.IsWeakened && h >= WeakenedHomeFromHour && !questBound)
        {
            if (CurrentErrand == Errand.Home) return true;   // stays home: local life only
            n.NoteInterruption("est rentré chez lui, affaibli par la faim");
            walk = StartTravel(Errand.Home, home, homeZone, travelSpeed, State.Travel);
            return true;
        }
        return false;
    }

    bool GoDrink(bool questBound, string reason, out bool walk)
    {
        walk = false;
        WaterSource source = WaterSource.Nearest(transform.position, WaterSearchRadius);
        if (source == null) source = WaterSource.Nearest(home, WaterSearchRadius);
        if (questBound || source == null)
        {
            // Stays put (the player may come): a drink from its own jug.
            DrinkHere(null, "à sa cruche");
            return true;
        }
        drinkSource = source;
        if (WorldRouteGraph.FlatDistance(transform.position, source.DrinkPoint) <= AtSourceDistance)
        {
            DrinkHere(source, source.Label);
            return true;
        }
        Needs.NoteInterruption(reason);
        walk = StartTravel(Errand.Drink, source.DrinkPoint, NPCWorkplaces.NearestSettlement(source.DrinkPoint), travelSpeed, State.Travel);
        return true;
    }

    bool GoEat(bool questBound, string reason, out bool walk)
    {
        walk = false;
        NPCHamlet hamlet = HomeHamlet;
        if (questBound || hamlet == null || WorldRouteGraph.FlatDistance(transform.position, hamlet.GatheringPoint) <= GatheringRingMax + 2f)
        {
            EatHere(MealKind.Extra, hamlet != null ? "au feu du hameau" : "sur le pouce");
            return true;
        }
        Needs.NoteInterruption(reason);
        Vector2 ring = Random.insideUnitCircle.normalized * Random.Range(GatheringRingMin, GatheringRingMax);
        Vector3 spot = NPCTravel.DryPointNear(hamlet.GatheringPoint + new Vector3(ring.x, 0f, ring.y), 0.5f);
        walk = StartTravel(Errand.Meal, spot, NPCWorkplaces.NearestSettlement(spot), travelSpeed, State.Travel);
        return true;
    }

    bool GoNap(out bool walk)
    {
        walk = false;
        if (CurrentErrand != Errand.Home || WorldRouteGraph.FlatDistance(transform.position, home) > AnchorLeash)
        {
            Needs.NoteInterruption("est rentré chez lui, épuisé");
            walk = StartTravel(Errand.Home, home, homeZone, travelSpeed, State.Travel);
            return true;
        }
        Enter(State.Linger);
        FaceFireBeforeSitting();
        SetPose(BodyPose.SitGround);
        napping = true;
        stateEndTime = needsBusyUntil = Time.time + Random.Range(NapSeconds.x, NapSeconds.y);
        return true;
    }

    void EndNap()
    {
        napping = false;
        if (Current == State.Linger) SetPose(BodyPose.Stand);
    }

    // ───────────────────────── On the spot ─────────────────────────

    /// <summary>Eats where it stands, sitting on the ground (stays a while: the work resumes after).</summary>
    void EatHere(MealKind kind, string where)
    {
        bool ate = Needs.TakeMeal(kind, where);
        Enter(State.Linger);
        if (!ate) return;
        FaceFireBeforeSitting();
        SetPose(BodyPose.SitGround);
        stateEndTime = needsBusyUntil = Time.time + Random.Range(MealSeconds.x, MealSeconds.y);
    }

    /// <summary>About to sit on the ground near its hamlet's fire: turns to it (seated, the body keeps that way).</summary>
    void FaceFireBeforeSitting()
    {
        NPCHamlet hamlet = HomeHamlet;
        if (hamlet == null) return;
        Vector3 fire = hamlet.Campfire != null ? hamlet.Campfire.transform.position : hamlet.GatheringPoint;
        if (WorldRouteGraph.FlatDistance(transform.position, fire) <= GatheringRingMax + 4f) SnapFacing(fire);
    }

    void DrinkHere(WaterSource source, string where)
    {
        Needs.Drink(where);
        Enter(State.Linger);
        if (source != null) FaceTowards(source.Focus);
        stateEndTime = needsBusyUntil = Time.time + Random.Range(DrinkSeconds.x, DrinkSeconds.y);
    }

    // ───────────────────────── Errand hooks (NPCRoutine.cs) ─────────────────────────

    void ArriveForDrink()
    {
        SetAnchor(transform.position, NPCWorkplaces.NearestSettlement(transform.position), Errand.Drink);
        WaterSource source = drinkSource != null ? drinkSource : WaterSource.Nearest(transform.position, AtSourceDistance * 2f);
        DrinkHere(source, source != null ? source.Label : "en chemin");
        drinkSource = null;
    }

    void ArriveForMeal()
    {
        SetAnchor(transform.position, NPCWorkplaces.NearestSettlement(transform.position), Errand.Meal);
        EatHere(MealKind.Extra, "au feu du hameau");
    }

    /// <summary>
    /// Could not reach the water or the fire (a bank too steep, a blocked way): makes do where it
    /// stands (its jug, a portion from its bag) and does not walk for that need again before a while.
    /// </summary>
    void NeedErrandFailed(Errand errand)
    {
        needRetryMinute = GameMinutes + NeedRetryGameMinutes;
        if (Needs == null) return;
        if (errand == Errand.Drink) Needs.Drink("à sa cruche, faute d'atteindre l'eau");
        else Needs.TakeMeal(MealKind.Extra, "sur le pouce, faute d'atteindre le feu");
    }

    // ───────────────────────── Night hooks (NPCRoutine.Night.cs) ─────────────────────────

    /// <summary>Morning: breakfast leaving the house (from the hamlet's store).</summary>
    void TakeBreakfast()
    {
        if (errandsEnabled && Needs != null) Needs.TakeMeal(MealKind.Breakfast, "au réveil, chez lui");
    }

    /// <summary>Supper at the vigil, sitting at the fire; drinks there too if the hamlet's water is near.</summary>
    void TakeSupperAtFire()
    {
        if (!errandsEnabled || Needs == null) return;
        Needs.TakeMeal(MealKind.Supper, "assis au feu du hameau, avec les voisins");
        WaterSource water = WaterSource.Nearest(nightFocus, SeatSearchRadius * 2f);
        if (water != null && Needs.Thirst >= NeedLevel.Low) Needs.Drink(water.Label);
    }

    /// <summary>No vigil tonight (no firewood, no hamlet): supper where it spends the night.</summary>
    void TakeSupperForNight()
    {
        if (!errandsEnabled || Needs == null) return;
        Needs.TakeMeal(MealKind.Supper, nightSpot == NightSpot.Home ? "chez lui" : "près du feu éteint");
    }

    // ───────────────────────── AI context ─────────────────────────

    string DescribeNeedErrand(Errand errand, bool onTheWay)
    {
        if (errand == Errand.Drink) return onTheWay ? "vous alliez boire" : "vous buvez un peu d'eau";
        return onTheWay ? "vous alliez manger un morceau au feu du hameau" : "vous mangez un morceau";
    }
}
