using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Daily life of an NPC (inspired by the Kingdoms NPC state machine).
///
/// Local life around its current place (the « anchor »): idles and looks around,
/// strolls, visits the points of the zone and lingers there, chats with a nearby
/// NPC, greets the player passing by.
///
/// Errands move the anchor across the world, at a purposeful pace and along the
/// paths when one is close (<see cref="NPCTravel"/>), driven by the GameClock:
///   - morning: goes to work, at a zone matching its role (<see cref="NPCWorkplaces"/>);
///   - during the day, sometimes: shopping at the Market;
///   - after work, sometimes: visits an NPC it knows, and chats with it;
///   - any time: goes and looks at a happening nearby (<see cref="NPCWorldEvents"/>:
///     predator seen), from a prudent distance;
///   - evening: back home; at night: indoors, by the fire or at its home point (NPCRoutine.Night.cs).
/// An NPC that gave the player a quest (or is its target) stays at home, or goes back.
///
/// Drives <see cref="NPCMovement"/> through GoTo / GoAlong; the dialogue freeze and the
/// flight from creatures stay in NPCMovement and take priority (an interrupted errand
/// is resumed). Paused while a travelling merchant is on the road
/// (<see cref="NPCMovement.RoutineSuspended"/>); merchants run no errands.
/// Not saved: after a load the NPC lives where it stands and replans its day.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NPCMovement))]
public partial class NPCRoutine : MonoBehaviour
{
    public enum State { Idle, Stroll, Visit, Linger, Chat, GoHome, Rest, Greet, Travel, Watch, Sheltered, Away }

    /// <summary>Why the NPC is at its current place, or goes to the next one.</summary>
    public enum Errand { Home, Work, Market, VisitFriend, Watch, Chore, Meal, Drink, Hunt }

    [Header("Pace (m/s)")]
    public Vector2 walkSpeedRange = new Vector2(1.15f, 1.45f);
    [Tooltip("Purposeful pace of an errand (work, market, visit, happening)")]
    public Vector2 travelSpeedRange = new Vector2(1.7f, 1.95f);
    [Tooltip("Pace when heading home at nightfall")]
    public float hurrySpeed = 2.2f;

    [Header("Durations (real seconds)")]
    public Vector2 idleDuration = new Vector2(6f, 18f);
    public Vector2 lingerDuration = new Vector2(12f, 30f);
    public Vector2 chatDuration = new Vector2(10f, 25f);
    public float greetDuration = 2.5f;
    public Vector2 marketStay = new Vector2(45f, 100f);
    public Vector2 watchDuration = new Vector2(20f, 40f);
    [Tooltip("How long a visitor waits for a busy friend")]
    public float friendWaitTime = 25f;

    [Header("Area")]
    [Tooltip("Stroll radius around the current place (m)")]
    public float strollRadius = 9f;
    [Tooltip("Partner search radius for a chat (m)")]
    public float chatRadius = 10f;
    [Range(0f, 1f)] public float chatChance = 0.25f;
    [Range(0f, 1f)] public float visitChance = 0.35f;

    [Header("Day (GameClock hours; night itself follows the DayNightCycle)")]
    public Vector2 workStartHours = new Vector2(7f, 8.5f);
    public Vector2 workEndHours = new Vector2(16.5f, 18f);
    public Vector2 marketHours = new Vector2(10f, 15f);
    [Range(0f, 1f)] public float marketChance = 0.5f;
    [Range(0f, 1f)] public float friendVisitChance = 0.5f;

    [Header("Happenings")]
    [Tooltip("Happenings farther than this are ignored (m)")]
    public float eventReactRadius = 140f;
    [Tooltip("Chance to go and look (guards always go)")]
    [Range(0f, 1f)] public float eventCuriosity = 0.4f;
    [Tooltip("Distance kept from a predator being watched (m)")]
    public float animalWatchDistance = 40f;

    [Header("Player")]
    public float greetDistance = 4f;
    [Tooltip("Seconds the player must be away before being greeted again")]
    public float greetCooldown = 60f;

    const float ChatSpacing = 1.4f;
    const float LookAroundAngle = 50f;
    const float DecisionInterval = 2f;
    const float AnchorLeash = 35f;          // farther than this from its place: walks back
    const float FriendReachDistance = 5f;
    const float FriendFollowDistance = 80f; // a friend who moved less than this is followed
    const int MaxFriendFollows = 3;
    const float SameHomeDistance = 30f;     // a friend living this close is not worth a visit
    const int MaxTravelFailures = 6;
    const float QuestRefreshInterval = 2f;

    static readonly List<NPCRoutine> All = new List<NPCRoutine>();
    static readonly HashSet<string> questGivers = new HashSet<string>();
    static readonly HashSet<GameObject> questTargets = new HashSet<GameObject>();
    static float questRefreshTime = float.NegativeInfinity;

    public State Current { get; private set; } = State.Idle;
    /// <summary>What the current place is for (the errand being run when travelling).</summary>
    public Errand CurrentErrand { get; private set; } = Errand.Home;

    NPC npc;
    NPCMovement movement;
    NPCAnimator animator;
    Transform player;
    bool errandsEnabled;

    Vector3 home;
    QuestZone homeZone;
    Vector3 anchor;
    QuestZone anchorZone;
    bool hasWorkType;
    QuestZoneType workType;
    float walkSpeed;
    float travelSpeed;

    // Errand being travelled to.
    Errand travelErrand;
    Vector3 travelTarget;
    QuestZone travelZone;
    float travelPace;
    int travelFailures;
    float errandEndTime;
    NPCRoutine friend;
    int friendFollows;
    NPCWorldEvent watchedEvent;
    bool countedAsWatcher;

    // Agenda of the day.
    int agendaDay = -1;
    float workStart, workEnd, marketHour;
    QuestZone workZone, marketZone;
    bool marketPlanned, marketDone, visitPlanned, visitDone;
    readonly HashSet<NPCRoutine> acquaintances = new HashSet<NPCRoutine>();
    readonly HashSet<int> seenEvents = new HashSet<int>();
    float nextDecisionTime;

    bool started;
    bool hasRestoredHome;
    Vector3 restoredHome;

    float stateEndTime;
    float nextLookTime;
    Quaternion lookRotation;
    NPCRoutine chatPartner;
    float lastPlayerNearTime = float.NegativeInfinity;
    bool playerWasNear;

    void OnEnable() { All.Add(this); TimeSkipBus.Register(this); }
    void OnDisable() { All.Remove(this); TimeSkipBus.Unregister(this); EndHosting(); LeaveChat(); ReleaseWatch(); RestoreFromShelter(); }
    void OnDestroy() { ReleaseHome(); }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        All.Clear();
        questGivers.Clear();
        questTargets.Clear();
        questRefreshTime = float.NegativeInfinity;
    }

    void Start()
    {
        npc = GetComponent<NPC>();
        movement = GetComponent<NPCMovement>();
        movement.AutoWander = false;
        errandsEnabled = GetComponent<TravellingMerchant>() == null;
        PlayerControllerCC pc = PlayerRegistry.Local;
        if (pc != null) player = pc.transform;

        walkSpeed = Random.Range(walkSpeedRange.x, walkSpeedRange.y);
        travelSpeed = Random.Range(travelSpeedRange.x, travelSpeedRange.y);
        home = hasRestoredHome ? restoredHome : transform.position;
        homeZone = NPCWorkplaces.NearestSettlement(home);
        started = true;
        SetAnchor(home, homeZone, Errand.Home);
        AssignHouse(); // NPCRoutine.House.cs
        hasWorkType = npc != null && NPCWorkplaces.TryGetWorkType(npc.npcRole, out workType);
        lookRotation = transform.rotation;
        nextDecisionTime = Time.time + Random.Range(0.5f, DecisionInterval * 2f); // not all NPCs on the same frame
        NPCLanterns.Ensure();
        Enter(State.Idle); // at night, Update sends it to its night spot
    }

    void Update()
    {
        if (animator == null) animator = GetComponentInChildren<NPCAnimator>();
        // Time-lapse: no decision (the hours are caught up in one block, NPCRoutine.TimeSkip.cs);
        // movement itself is frozen in NPCMovement.
        if (TimeSkipDirector.IsLapsing) return;
        CheckDaySeat(); // NPCRoutine.Seats.cs
        CheckSeatedWalk();
        NPCWorldEvents.Poll();
        HamletHunts.Poll();

        // Indoors for the night: nothing else runs (movement paused, body hidden).
        if (Current == State.Sheltered)
        {
            if (UpdateShelteredWatch()) return; // the night watch: out at midnight, or in for the morning rest (NPCRoutine.NightWatch.cs)
            if (!IsNight()) LeaveShelter();
            return;
        }
        // Out hunting, out of sight (NPCRoutine.Hunt.cs).
        if (Current == State.Away)
        {
            UpdateAway();
            return;
        }
        // The guard post's lookout on its tower, or on its way up / down (NPCRoutine.Lookout.cs).
        if (UpdateLookout()) return;

        // A merchant on the road, the player talking to us, or a creature chasing us: hands off.
        if (movement.RoutineSuspended) return;
        // Walking the traveller to a seat or sitting with him (dialogue actions, NPCRoutine.Host.cs).
        if (UpdateHosting()) return;
        if (movement.IsInDialogue || movement.IsFleeing)
        {
            // Seated at the vigil or for a meal: stays seated through a talk with the player,
            // only the head and chest turn to them (NPCAnimator look-at) (BUG-20261214-194722).
            if (movement.IsInDialogue && SeatedForTalk()) return;
            if (Current != State.Idle) { LeaveChat(); Enter(State.Idle); }
            return;
        }

        // A halted merchant wanders around its village.
        if (!errandsEnabled) { home = movement.WanderCenter; anchor = home; }

        if (UpdateAlarm()) return; // woken by an attack on the hamlet: stands watch (NPCRoutine.Alarm.cs)
        if (UpdateNightWatch()) return; // the hamlet's night watch and its morning rest (NPCRoutine.NightWatch.cs)
        if (CheckGreeting()) return;
        if (UpdateLightingRound()) return; // the evening round of the hamlet lights (NPCRoutine.Lighting.cs)
        if (IsNight())
        {
            if (Current != State.GoHome && Current != State.Rest)
            {
                StartNight();
                return;
            }
        }
        else if (errandsEnabled && Time.time >= nextDecisionTime)
        {
            nextDecisionTime = Time.time + DecisionInterval;
            if (IsInterruptible())
            {
                if (Decide()) return;
            }
            else if (Current == State.Travel && travelErrand != Errand.Home && IsQuestBound())
            {
                // The player has business with us: turn back home.
                if (StartTravel(Errand.Home, home, homeZone, travelSpeed, State.Travel)) return;
            }
        }

        if (UpdateStormCover()) return; // taking cover from a storm, or waiting under it (NPCRoutine.Weather.cs)

        switch (Current)
        {
            case State.Idle: UpdateIdle(); break;
            case State.Stroll:
            case State.Visit:
                // A blocked walk ends in a plain idle (pick another goal), a reached visit in a linger.
                if (!movement.HasDestination)
                {
                    if (Current == State.Visit && daySeat != null) { ArriveAtDaySeat(); break; } // NPCRoutine.Seats.cs
                    Enter(Current == State.Visit && !movement.LastDestinationBlocked ? State.Linger : State.Idle);
                }
                break;
            case State.Linger: if (Time.time >= stateEndTime) Enter(State.Idle); else if (!daySeated) LookAround(); break;
            case State.Chat: UpdateChat(); break;
            case State.Travel:
            case State.GoHome:
                if (Current == State.GoHome && inVigil && UpdateVigilApproach()) break;
                if (!movement.HasDestination)
                {
                    if (movement.LastDestinationBlocked) RetryTravel();
                    else Arrive();
                }
                break;
            case State.Rest: UpdateRest(); break;
            case State.Greet: if (Time.time >= stateEndTime) { SetAttention(null, false); Enter(State.Idle); } break;
            case State.Watch: UpdateWatch(); break;
        }
    }

    // ───────────────────────── Local life ─────────────────────────

    void Enter(State state)
    {
        if (state != State.Rest) ClearNightPose();
        if (!daySeatEntering) LeaveDaySeat(); // NPCRoutine.Seats.cs
        Current = state;
        switch (state)
        {
            case State.Idle:
                movement.ClearDestination();
                stateEndTime = Time.time + Random.Range(idleDuration.x, idleDuration.y);
                break;
            case State.Stroll:
                movement.GoTo(PickDryPoint(anchor, strollRadius), Pace(walkSpeed));
                break;
            case State.Visit:
                if (!TryVisitSeat()) movement.GoTo(PickPointOfInterest(), Pace(walkSpeed));
                break;
            case State.Linger:
                movement.ClearDestination();
                stateEndTime = Time.time + Random.Range(lingerDuration.x, lingerDuration.y);
                break;
            case State.Rest:
            case State.Watch:
                movement.ClearDestination();
                break;
            case State.Greet:
                movement.ClearDestination();
                stateEndTime = Time.time + greetDuration;
                SetAttention(player, false);
                break;
        }
    }

    bool IsInterruptible()
    {
        return Current == State.Idle || Current == State.Stroll || Current == State.Visit || Current == State.Linger;
    }

    void UpdateIdle()
    {
        LookAround();
        if (Time.time < stateEndTime) return;

        float roll = Random.value;
        if (roll < chatChance && TryStartChat()) return;
        if (roll < chatChance + visitChance) Enter(State.Visit);
        else Enter(State.Stroll);
    }

    /// <summary>Sitting or lying (on a seat, on the ground): the body keeps the way it faces.</summary>
    bool Posed => animator != null && animator.Pose != BodyPose.Stand;

    /// <summary>
    /// A walk asked of a seated body (BUG-20261215-215130): a trip, a chat or a rescue that changes the state
    /// without <see cref="Enter"/> left the pose on. The body is frozen while seated: it did not move, and the walk
    /// turned it on the spot towards each direction it tried. It stands up first.
    /// </summary>
    void CheckSeatedWalk()
    {
        if (sheltered || !Posed || !movement.HasDestination) return;
        napping = false;
        SetPose(BodyPose.Stand);
    }

    /// <summary>Turns at once towards <paramref name="point"/> (before sitting down: a seated body does not turn).</summary>
    void SnapFacing(Vector3 point)
    {
        Vector3 to = point - transform.position;
        to.y = 0f;
        if (to.sqrMagnitude < 0.01f) return;
        Quaternion rotation = Quaternion.LookRotation(to);
        Rigidbody rb = GetComponent<Rigidbody>();
        if (rb != null) rb.rotation = rotation;
        transform.rotation = rotation;
    }

    /// <summary>Small turns on the spot from time to time (standing only).</summary>
    void LookAround()
    {
        if (Posed) return;
        if (Time.time >= nextLookTime)
        {
            nextLookTime = Time.time + Random.Range(3f, 7f);
            lookRotation = Quaternion.Euler(0f, transform.eulerAngles.y + Random.Range(-LookAroundAngle, LookAroundAngle), 0f);
        }
        transform.rotation = Quaternion.Slerp(transform.rotation, lookRotation, 1f - Mathf.Exp(-2f * Time.deltaTime));
    }

    // ───────────────────────── Errands ─────────────────────────

    /// <summary>Picks where the NPC should be now and sets off if needed. True if a walk started.</summary>
    bool Decide()
    {
        if (GameClock.Instance == null) return false;
        RefreshAgenda();
        bool questBound = IsQuestBound();
        if (DecideUrgentNeeds(questBound, out bool needWalk)) return needWalk; // NPCRoutine.Needs.cs
        if (DecideWeatherShelter(questBound, out bool rainWalk)) return rainWalk; // storm, downpour (NPCRoutine.Weather.cs)
        if (DecideHunt(questBound, out bool huntWalk)) return huntWalk;        // NPCRoutine.Hunt.cs

        // Still busy at the current place?
        if (CurrentErrand == Errand.Market && Time.time < errandEndTime) return false;
        if (CurrentErrand == Errand.VisitFriend && !visitDone)
        {
            if (TryMeetFriend()) return true;
            if (Time.time < errandEndTime) return false;
            visitDone = true;
        }

        if (DecideDailyNeeds(questBound, out needWalk)) return needWalk;
        if (!questBound && TryWatchEvent()) return true;
        if (DecideChore(questBound, out bool choreWalk)) return choreWalk; // NPCRoutine.Chores.cs

        Errand want = Wanted(questBound);
        if (want == CurrentErrand && (want != Errand.Work || anchorZone == workZone))
        {
            // Pushed away (flight, long stroll): walk back to the place.
            return WorldRouteGraph.FlatDistance(transform.position, anchor) > AnchorLeash
                   && StartTravel(want, anchor, anchorZone, travelSpeed, State.Travel);
        }

        switch (want)
        {
            case Errand.Work: return StartTravel(Errand.Work, NPCWorkplaces.SpotIn(workZone), workZone, travelSpeed, State.Travel);
            case Errand.Market: return StartTravel(Errand.Market, NPCWorkplaces.SpotIn(marketZone), marketZone, travelSpeed, State.Travel);
            case Errand.VisitFriend:
                friendFollows = 0;
                return StartTravel(Errand.VisitFriend, friend.transform.position, null, travelSpeed, State.Travel);
            default: return StartTravel(Errand.Home, home, homeZone, travelSpeed, State.Travel);
        }
    }

    /// <summary>Errand the agenda asks for at this hour.</summary>
    Errand Wanted(bool questBound)
    {
        if (questBound) return Errand.Home;
        float h = GameClock.Instance.HourOfDay;
        // Needs (NPCRoutine.Needs.cs): exhausted, or weakened in the afternoon, it stays home.
        if (Needs != null && (Needs.IsWounded || Needs.FatigueCritical || (Needs.IsWeakened && h >= WeakenedHomeFromHour))) return Errand.Home;
        if (h >= workStart && h < workEnd)
        {
            if (marketPlanned && !marketDone && h >= marketHour && marketZone != null) return Errand.Market;
            return workZone != null ? Errand.Work : Errand.Home;
        }
        if (h >= workEnd && visitPlanned && !visitDone && friend != null && friend.isActiveAndEnabled) return Errand.VisitFriend;
        return Errand.Home;
    }

    /// <summary>New day: draws the hours, today's workplace, the market and the friend to visit.</summary>
    void RefreshAgenda()
    {
        int day = GameClock.Instance.Day;
        if (day == agendaDay) return;
        agendaDay = day;

        workStart = Random.Range(workStartHours.x, workStartHours.y);
        workEnd = Random.Range(workEndHours.x, workEndHours.y);
        marketHour = Random.Range(marketHours.x, marketHours.y);
        workZone = PickWorkZone();

        List<QuestZone> markets = NPCWorkplaces.ZonesOfType(QuestZoneType.Market, home, NPCWorkplaces.MaxCommute);
        marketZone = markets.Count > 0 ? markets[0] : null;
        marketPlanned = marketZone != null && marketZone != workZone && marketZone != homeZone && Random.value < MarketChanceToday; // NPCRoutine.Trade.cs
        // The guard post's lookout keeps its tower all day (BUG-20261218-104902): the market trip (180 m away, drawn
        // again at each load as nothing of the agenda is saved) took it off the tower most afternoons. Others shop.
        if (IsLookoutRole()) marketPlanned = false;
        marketDone = false;

        friend = Random.value < friendVisitChance ? PickFriend() : null;
        visitPlanned = friend != null;
        visitDone = false;

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {name} jour {day} : travail {ZoneLabel(workZone)} {workStart:F1}h-{workEnd:F1}h" +
                      (marketPlanned ? $", marche a {marketHour:F1}h" : "") +
                      (visitPlanned ? $", visite a {NameOf(friend)}" : ""));
    }

    /// <summary>A zone of the role's type near home (its own zone half of the time when it qualifies).</summary>
    QuestZone PickWorkZone()
    {
        if (!hasWorkType) return homeZone;
        List<QuestZone> zones = NPCWorkplaces.ZonesOfType(workType, home, NPCWorkplaces.MaxCommute);
        if (zones.Count == 0) return homeZone;
        if (zones.Contains(homeZone) && Random.value < 0.5f) return homeZone;
        return zones[Random.Range(0, zones.Count)];
    }

    /// <summary>Walks to <paramref name="target"/> for <paramref name="errand"/>; false if no dry way exists.</summary>
    bool StartTravel(Errand errand, Vector3 target, QuestZone zone, float pace, State state)
    {
        travelFailures = 0;
        pace = Pace(pace); // weakened: slower
        List<Vector3> route = NPCTravel.Plan(transform.position, target);
        if (route == null)
        {
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
                Debug.Log($"[NPC] {name} : aucun chemin au sec vers {errand} ({ZoneLabel(zone)}), abandon.");
            if (RescueStrandedHome(errand, target, zone, pace, state)) return true; // night: never stranded (NPCRoutine.Stranded.cs)
            GiveUpErrand(errand);
            return false;
        }
        strandRetryUsed = false;

        LeaveChat();
        SetAttention(null, false);
        if (errand != Errand.Watch) ReleaseWatch();
        if (Posed && !sheltered) { napping = false; SetPose(BodyPose.Stand); } // seated for a meal or a nap: up before the walk
        travelErrand = errand;
        travelTarget = target;
        travelZone = zone;
        travelPace = pace;
        Current = state; // CurrentErrand changes on arrival: an interrupted trip is resumed

        movement.GoAlong(route, pace);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {name} part : {errand} -> {ZoneLabel(zone)} ({route.Count} points, " +
                      $"{WorldRouteGraph.FlatDistance(transform.position, target):F0} m a vol d'oiseau)");
        return true;
    }

    /// <summary>Blocked on the way: a step aside and a new plan, a few times, then gives up.</summary>
    void RetryTravel()
    {
        travelFailures++;
        if (travelErrand == Errand.VisitFriend && friend != null) travelTarget = friend.transform.position;
        Vector3 aside = NPCTravel.DryPointNear(transform.position, 3f + 2f * travelFailures); // wider each time
        List<Vector3> route = travelFailures < MaxTravelFailures ? NPCTravel.Plan(aside, travelTarget, true) : null;
        if (route == null)
        {
            if (RescueStrandedHome(travelErrand, travelTarget, travelZone, travelPace, Current)) return; // NPCRoutine.Stranded.cs
            GiveUpErrand(travelErrand);
            return;
        }
        route.Insert(0, aside);
        movement.GoAlong(route, travelPace);
    }

    /// <summary>Cannot get there: the errand is over, the NPC lives where it stands for now.</summary>
    void GiveUpErrand(Errand errand)
    {
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {name} abandonne : {errand} (bloque, {travelFailures} essais)");
        if (errand == Errand.Market) marketDone = true;
        if (errand == Errand.VisitFriend) visitDone = true;
        if (errand == Errand.Watch) ReleaseWatch();
        if (errand == Errand.Meal || errand == Errand.Drink) NeedErrandFailed(errand);
        if (errand == Errand.Hunt) DropOutOfHunt();             // NPCRoutine.Hunt.cs
        if (errand == Errand.Chore) LumberUnreachable();        // NPCRoutine.Lumber.cs: that tree is given up
        if (errand == Errand.Home) DeliverCarriedFood();        // what it carried is not lost on the way
        PublishGaveUp(errand); // NPCRoutine.Happenings.cs
        QuestZone here = NPCWorkplaces.NearestSettlement(transform.position);
        if (errand == Errand.Work) workZone = here; // works where it is today (no retry loop)
        SetAnchor(transform.position, here, errand);
        AbandonVigil(); // stuck far from the fire: no seat held, no vigil out here
        Enter(IsNight() ? State.Rest : State.Idle);
        SitStranded(); // waiting for the way home, seated (NPCRoutine.Stranded.cs)
    }

    void Arrive()
    {
        travelFailures = 0;
        ClearStrand();
        if (travelErrand == Errand.Home) DeliverCarriedFood(); // NPCRoutine.Trade.cs
        switch (travelErrand)
        {
            case Errand.Home:
                if (Current == State.GoHome) ArriveForNight();
                else
                {
                    SetAnchor(home, homeZone, Errand.Home);
                    Enter(State.Linger);
                }
                break;
            case Errand.Work:
                SetAnchor(travelTarget, travelZone, Errand.Work);
                if (travelZone != null && travelZone.zoneType == QuestZoneType.Market) PickUpMarketFood(travelZone); // works at the market
                Enter(State.Linger);
                break;
            case Errand.Market:
                SetAnchor(travelTarget, travelZone, Errand.Market);
                marketDone = true;
                PickUpMarketFood(travelZone); // NPCRoutine.Trade.cs
                errandEndTime = Time.time + Random.Range(marketStay.x, marketStay.y);
                Enter(State.Linger);
                break;
            case Errand.VisitFriend:
                SetAnchor(transform.position, NPCWorkplaces.NearestSettlement(transform.position), Errand.VisitFriend);
                errandEndTime = Time.time + friendWaitTime;
                if (!TryMeetFriend() && Current == State.Travel) Enter(State.Linger);
                break;
            case Errand.Chore: ArriveAtChore(); break; // NPCRoutine.Chores.cs
            case Errand.Meal: ArriveForMeal(); break;  // NPCRoutine.Needs.cs
            case Errand.Drink: ArriveForDrink(); break;
            case Errand.Hunt: ArriveForHunt(); break;  // NPCRoutine.Hunt.cs
            case Errand.Watch:
                SetAnchor(transform.position, NPCWorkplaces.NearestSettlement(transform.position), Errand.Watch);
                errandEndTime = Time.time + Random.Range(watchDuration.x, watchDuration.y);
                Enter(State.Watch);
                break;
        }
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {name} arrive : {travelErrand} ({ZoneLabel(anchorZone)})");
    }

    void SetAnchor(Vector3 position, QuestZone zone, Errand errand)
    {
        anchor = position;
        anchorZone = zone;
        CurrentErrand = errand;
    }

    // ───────────────────────── Friends ─────────────────────────

    /// <summary>A known NPC living elsewhere, or null.</summary>
    NPCRoutine PickFriend()
    {
        var candidates = new List<NPCRoutine>();
        foreach (NPCRoutine other in All)
        {
            if (other == this || !other.errandsEnabled) continue;
            if (WorldRouteGraph.FlatDistance(other.home, home) < SameHomeDistance) continue;
            if (Knows(other)) candidates.Add(other);
        }
        return candidates.Count > 0 ? candidates[Random.Range(0, candidates.Count)] : null;
    }

    /// <summary>Met in a chat, or an old acquaintance (stable pseudo-random pairing by names).</summary>
    bool Knows(NPCRoutine other)
    {
        if (acquaintances.Contains(other)) return true;
        string a = NameOf(this), b = NameOf(other);
        string pair = string.CompareOrdinal(a, b) < 0 ? a + "|" + b : b + "|" + a;
        uint hash = 2166136261;
        foreach (char c in pair) hash = (hash ^ c) * 16777619;
        return hash % 3 == 0;
    }

    /// <summary>Chats with the friend if it is here and free, follows it if it moved. True if something started.</summary>
    bool TryMeetFriend()
    {
        if (friend == null || !friend.isActiveAndEnabled) { visitDone = true; return false; }
        float distance = WorldRouteGraph.FlatDistance(transform.position, friend.transform.position);
        if (distance > FriendReachDistance)
        {
            if (distance > FriendFollowDistance || friendFollows >= MaxFriendFollows) { visitDone = true; return false; }
            friendFollows++;
            return StartTravel(Errand.VisitFriend, friend.transform.position, null, travelSpeed, State.Travel);
        }
        if (!friend.IsFreeToChat()) return false;
        visitDone = true;
        StartChat(friend, 1.5f * Random.Range(chatDuration.x, chatDuration.y));
        return true;
    }

    bool IsFreeToChat()
    {
        return IsInterruptible() && chatPartner == null && movement != null
               && !movement.RoutineSuspended && !movement.IsInDialogue && !movement.IsFleeing;
    }

    // ───────────────────────── Happenings ─────────────────────────

    /// <summary>Goes to look at a fresh happening nearby (guards always, others by curiosity).</summary>
    bool TryWatchEvent()
    {
        IReadOnlyList<NPCWorldEvent> events = NPCWorldEvents.Recent;
        for (int i = 0; i < events.Count; i++)
        {
            NPCWorldEvent e = events[i];
            if (!seenEvents.Add(e.Id) || e.Watchers >= NPCWorldEvents.MaxWatchers) continue;
            Vector3 at = e.CurrentPosition;
            float distance = WorldRouteGraph.FlatDistance(transform.position, at);
            if (distance > eventReactRadius) continue;
            bool guard = hasWorkType && workType == QuestZoneType.SecurityArea;
            if (!guard && Random.value > eventCuriosity) continue;

            ReleaseWatch();
            watchedEvent = e;
            e.Watchers++;
            countedAsWatcher = true;
            PublishWatch(e); // NPCRoutine.Happenings.cs
            float keep = animalWatchDistance;
            if (distance <= keep + 3f)
            {
                // Close enough already: watch from here.
                travelErrand = Errand.Watch;
                Arrive();
                return true;
            }
            Vector3 away = transform.position - at;
            away.y = 0f;
            Vector3 spot = NPCTravel.DryPointNear(at + away.normalized * keep, 3f);
            if (StartTravel(Errand.Watch, spot, null, travelSpeed, State.Travel)) return true;
        }
        return false;
    }

    void UpdateWatch()
    {
        Transform subject = watchedEvent != null ? watchedEvent.Subject : null;
        if (subject != null) SetAttention(subject, false);
        else if (watchedEvent != null) FaceTowards(watchedEvent.Position);
        if (Time.time < errandEndTime) return;
        SetAttention(null, false);
        ReleaseWatch();
        Enter(State.Idle);
        nextDecisionTime = Time.time; // head back now
    }

    /// <summary>Frees the watcher slot (the event stays known for the AI description).</summary>
    void ReleaseWatch()
    {
        if (countedAsWatcher && watchedEvent != null) watchedEvent.Watchers = Mathf.Max(0, watchedEvent.Watchers - 1);
        countedAsWatcher = false;
    }

    /// <summary>Turns little by little towards <paramref name="point"/> (standing only: see <see cref="Posed"/>).</summary>
    void FaceTowards(Vector3 point)
    {
        if (Posed) return;
        Vector3 to = point - transform.position;
        to.y = 0f;
        if (to.sqrMagnitude < 0.01f) return;
        transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(to), 1f - Mathf.Exp(-3f * Time.deltaTime));
    }

    // ───────────────────────── Chat ─────────────────────────

    bool TryStartChat()
    {
        NPCRoutine best = null;
        float bestDistance = chatRadius * chatRadius;
        foreach (NPCRoutine other in All)
        {
            if (other == this || other.Current != State.Idle || other.chatPartner != null) continue;
            if (other.movement == null || other.movement.RoutineSuspended || other.movement.IsInDialogue) continue;
            float d = (other.transform.position - transform.position).sqrMagnitude;
            if (d < bestDistance) { bestDistance = d; best = other; }
        }
        if (best == null) return false;
        StartChat(best, Random.Range(chatDuration.x, chatDuration.y));
        return true;
    }

    void StartChat(NPCRoutine other, float duration)
    {
        Vector3 middle = (transform.position + other.transform.position) * 0.5f;
        Vector3 axis = other.transform.position - transform.position;
        axis.y = 0f;
        axis = axis.sqrMagnitude > 0.01f ? axis.normalized : transform.forward;

        acquaintances.Add(other);
        other.acquaintances.Add(this);
        BeginChat(other, middle - axis * ChatSpacing * 0.5f, duration);
        other.BeginChat(this, middle + axis * ChatSpacing * 0.5f, duration);
        PublishChat(other); // NPCRoutine.Happenings.cs: day log of both, fact exchange
    }

    void BeginChat(NPCRoutine partner, Vector3 spot, float duration)
    {
        LeaveChat();
        chatPartner = partner;
        Current = State.Chat;
        stateEndTime = Time.time + duration;
        movement.GoTo(spot, walkSpeed);
    }

    void UpdateChat()
    {
        if (chatPartner == null || chatPartner.chatPartner != this || Time.time >= stateEndTime)
        {
            LeaveChat();
            Enter(State.Idle);
            return;
        }
        // Talk once both stand in place.
        bool settled = !movement.HasDestination && !chatPartner.movement.HasDestination;
        SetAttention(settled ? chatPartner.transform : null, settled);
    }

    void LeaveChat()
    {
        if (chatPartner != null && chatPartner.chatPartner == this) chatPartner.chatPartner = null;
        chatPartner = null;
        SetAttention(null, false);
    }

    // ───────────────────────── Player ─────────────────────────

    /// <summary>Stops and turns to a player coming close after a while away. True while greeting.</summary>
    bool CheckGreeting()
    {
        player = PlayerRegistry.NearestTransform(transform.position);   // world: greets the nearest player (ADR 0003)
        if (player == null) return false;
        bool near = (player.position - transform.position).sqrMagnitude < greetDistance * greetDistance;
        bool busy = Current == State.Chat || Current == State.GoHome || Current == State.Travel || Current == State.Watch
                    || daySeated  // seated on a chair or a log: a nod is enough, it stays seated
                    || Posed;     // seated on the ground or lying (vigil, meal, nap): the same, the head glances
        bool greet = near && !playerWasNear && Time.time - lastPlayerNearTime > greetCooldown && !busy;
        if (near) lastPlayerNearTime = Time.time;
        playerWasNear = near;
        if (greet) Enter(State.Greet);
        return Current == State.Greet && Time.time < stateEndTime;
    }

    // ───────────────────────── Quests ─────────────────────────

    /// <summary>Gave the player a quest still running, or is its target: stays where the player can find it.</summary>
    bool IsQuestBound()
    {
        RefreshQuestBindings();
        return questTargets.Contains(gameObject)
               || (npc != null && questGivers.Contains(QuestTokenDetector.NormalizeForMatch(npc.npcName)));
    }

    static void RefreshQuestBindings()
    {
        if (Time.time < questRefreshTime) return;
        questRefreshTime = Time.time + QuestRefreshInterval;
        questGivers.Clear();
        questTargets.Clear();
        QuestManager quests = QuestManager.Instance;
        if (quests == null || quests.activeQuests == null) return;
        foreach (ActiveQuest q in quests.activeQuests)
        {
            if (q == null) continue;
            if (!string.IsNullOrEmpty(q.giverNPCName)) questGivers.Add(QuestTokenDetector.NormalizeForMatch(q.giverNPCName));
            if (q.reusedObjects == null) continue;
            foreach (GameObject go in q.reusedObjects)
                if (go != null) questTargets.Add(go);
        }
    }

    // ───────────────────────── Save ─────────────────────────

    /// <summary>Home of the NPC's routine (saved with the NPC); false without a routine.</summary>
    public static bool TryGetHome(GameObject npcObject, out Vector3 homePosition)
    {
        NPCRoutine routine = npcObject != null ? npcObject.GetComponent<NPCRoutine>() : null;
        homePosition = routine == null ? Vector3.zero : routine.started ? routine.home
                     : routine.hasRestoredHome ? routine.restoredHome : routine.transform.position;
        return routine != null;
    }

    /// <summary>
    /// Restores the saved home (load). Adds the routine if the NPC has none yet (NPC.Start
    /// then keeps it); an NPC already living goes on with its day from where it stands.
    /// </summary>
    public static void RestoreHome(GameObject npcObject, Vector3 homePosition)
    {
        if (npcObject == null || npcObject.GetComponent<NPCMovement>() == null) return;
        NPCRoutine routine = npcObject.GetComponent<NPCRoutine>();
        if (routine == null) routine = npcObject.AddComponent<NPCRoutine>();
        routine.hasRestoredHome = true;
        routine.restoredHome = homePosition;
        if (!routine.started) return;
        routine.home = homePosition;
        routine.homeZone = NPCWorkplaces.NearestSettlement(homePosition);
        if (routine.CurrentErrand == Errand.Home) routine.SetAnchor(homePosition, routine.homeZone, Errand.Home);
    }

    // ───────────────────────── AI context ─────────────────────────

    /// <summary>« Votre activité du moment : ... » for the chat prompt of this NPC, or null.</summary>
    public static string DescribeActivity(GameObject npcObject)
    {
        NPCRoutine routine = npcObject != null ? npcObject.GetComponent<NPCRoutine>() : null;
        return routine != null ? routine.DescribeActivity() : null;
    }

    /// <summary>French sentence for the chat AI: what the NPC is doing and where it goes. Null for merchants.</summary>
    public string DescribeActivity()
    {
        if (!errandsEnabled || movement == null) return null;
        string cover = DescribeStormCover(); // NPCRoutine.Weather.cs
        if (cover != null) return cover;
        string dayWatch = DescribeDayWatch(); // NPCRoutine.DayWatch.cs
        if (dayWatch != null) return dayWatch;
        bool onTheWay = Current == State.Travel || Current == State.GoHome;
        string place = ZoneLabel(onTheWay ? travelZone : anchorZone);
        string doing;
        switch (onTheWay ? travelErrand : CurrentErrand)
        {
            case Errand.Work:
                doing = (onTheWay ? "vous étiez en route pour votre travail" : "vous êtes à votre travail")
                        + (place != null ? $" ({place})" : "");
                break;
            case Errand.Market:
                doing = (onTheWay ? "vous alliez au marché" : "vous êtes venu au marché") + " acheter et vendre quelques affaires";
                break;
            case Errand.VisitFriend:
                doing = (onTheWay ? "vous alliez rendre visite à " : "vous êtes venu rendre visite à ") + NameOf(friend);
                break;
            case Errand.Chore: doing = DescribeChore(onTheWay); break; // NPCRoutine.Chores.cs
            case Errand.Meal:
            case Errand.Drink: doing = DescribeNeedErrand(onTheWay ? travelErrand : CurrentErrand, onTheWay); break;
            case Errand.Hunt: doing = "vous partiez à la chasse avec les chasseurs du hameau"; break;
            case Errand.Watch:
                string what = watchedEvent == null ? "ce qui se passait"
                    : watchedEvent.Kind == NPCWorldEventKind.DangerousAnimal ? $"de loin {watchedEvent.Label} signalé dans les parages"
                    : watchedEvent.Label;
                doing = (onTheWay ? "vous alliez voir " : "vous êtes venu voir ") + what;
                break;
            default:
                doing = onTheWay ? (Current == State.GoHome ? "vous rentriez chez vous pour la nuit"
                                    : CarriesGame(out _, out _) ? "vous rentriez de la chasse avec votre part du gibier" : "vous rentriez chez vous")
                    : OnNightWatch ? (WatchesFromTower ? "vous montez la garde de nuit en haut de la tour de guet du hameau" : "vous montez la garde de nuit au feu du hameau pendant que les autres dorment")
                    : Current == State.Rest && inVigil ? "vous veillez au coin du feu du hameau avec les voisins"
                    : Current == State.Rest && nightSpot == NightSpot.Gathering ? "vous dormez près du feu du hameau"
                    : Current == State.Rest && nightSpot == NightSpot.Tent ? "vous dormez dans la tente des passants du hameau, sur un couchage prêté pour la nuit"
                    : Current == State.Rest ? "vous êtes chez vous pour la nuit" : "vous êtes chez vous";
                break;
        }
        string sentence = "Votre activité du moment : " + doing + (onTheWay ? ", quand le voyageur vous a abordé" : "");
        if (homeZone != null && (onTheWay ? travelErrand : CurrentErrand) != Errand.Home)
            sentence += $". Votre domicile : {homeZone.DisplayName}";
        return sentence + ". Vous pouvez en parler naturellement si c'est pertinent.";
    }

    // ───────────────────────── Helpers ─────────────────────────

    void SetAttention(Transform target, bool talking)
    {
        if (animator != null) animator.SetAttention(target, talking);
    }

    Vector3 PickPointOfInterest()
    {
        if (anchorZone != null && anchorZone.SpawnPoints.Count > 0
            && WorldRouteGraph.FlatDistance(anchorZone.transform.position, anchor) < AnchorLeash)
        {
            for (int i = 0; i < 6; i++)
            {
                Vector3 p = anchorZone.SpawnPoints[Random.Range(0, anchorZone.SpawnPoints.Count)];
                if (NPCMovement.IsDryPoint(p) && (p - transform.position).sqrMagnitude > 4f) return p;
            }
        }
        return PickDryPoint(anchor, strollRadius);
    }

    Vector3 PickDryPoint(Vector3 center, float radius)
    {
        PontoonWalkway deck = PontoonWalkway.DeckAt(center);   // a stroll from a pontoon deck stays on it
        for (int i = 0; i < 8; i++)
        {
            Vector2 c = Random.insideUnitCircle * radius;
            Vector3 p = center + new Vector3(c.x, 0f, c.y);
            if (deck != null) return deck.ClampToDeck(p);
            if (NPCMovement.IsDryPoint(p)) return p;
        }
        return center;
    }

    static string ZoneLabel(QuestZone zone) => zone != null ? zone.DisplayName : null;

    static string NameOf(NPCRoutine routine)
    {
        if (routine == null) return "quelqu'un";
        return routine.npc != null && !string.IsNullOrEmpty(routine.npc.npcName) ? routine.npc.npcName : routine.name;
    }
}
