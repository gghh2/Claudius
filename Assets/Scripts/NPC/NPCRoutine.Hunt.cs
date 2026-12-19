using UnityEngine;

/// <summary>
/// A hunter's outing (Lot 5, <see cref="HamletHunts"/>): at dawn, when its hamlet hunts, the hunter
/// walks out along the way to the game (Errand.Hunt) and vanishes (State.Away, body hidden as
/// indoors); when the party is due back the hunt is resolved, it reappears where it left the path
/// and walks home with its share of the haul, put in the hamlet's stores on arrival
/// (<see cref="DeliverCarriedFood"/>).
/// </summary>
public partial class NPCRoutine
{
    HuntParty hunt;
    float carriedMeat, carriedHides;
    NPCBackGear backGear;   // the spear on the back from the walk out to the return home (also the chores' rod and basket)
    bool walkingBackFromHunt;

    /// <summary>Free to set off with a party now (awake, idle, not needed by the player, fit).</summary>
    public bool AvailableForHunt =>
        errandsEnabled && started && hunt == null && Current != State.Away && IsInterruptible() && !nightFlag
        && lookoutPhase == LookoutPhase.None   // not up a watchtower or on its way (NPCRoutine.Lookout.cs, DayWatch.cs)
        && !IsQuestBound() && (Needs == null || (!Needs.FatigueCritical && !Needs.IsWeakened && !Needs.IsWounded));

    /// <summary>On a hunt (walking out or out of sight).</summary>
    public bool IsHunting => hunt != null;

    /// <summary>Game minute it is due back (when hunting), else -1.</summary>
    public float HuntReturnMinute => hunt != null ? hunt.ReturnMinute : -1f;

    /// <summary>Dawn: a hunter of a hamlet short of food joins (or forms) today's party and sets off.</summary>
    bool DecideHunt(bool questBound, out bool walk)
    {
        walk = false;
        if (Current == State.Away) return false;
        if (hunt != null)
        {
            // Its walk out was cut (the player talked to it, a creature chased it): goes on, or stays if too late.
            if (questBound || hunt.Phase != HuntPhase.Departing) { DropOutOfHunt(); return false; }
            walk = StartTravel(Errand.Hunt, hunt.ExitPoint, null, travelSpeed, State.Travel);
            return true;
        }
        if (questBound) return false;
        float h = GameClock.Instance.HourOfDay;
        if (h < NPCHuntConfig.DepartFromHour || h >= NPCHuntConfig.DepartToHour) return false;
        if (!HunterRoster.IsHunter(this) || !AvailableForHunt) return false;
        HuntParty party = HamletHunts.JoinOrForm(this);
        if (party == null) return false;
        walk = SetOffHunting(party);
        if (!walk) HamletHunts.Leave(party, this);
        return walk;
    }

    /// <summary>Joins <paramref name="party"/> and walks out (console: at once). False if it cannot go.</summary>
    public bool SetOffHunting(HuntParty party)
    {
        if (party == null || !errandsEnabled || !started || hunt != null || nightFlag
            || Current == State.Sheltered || Current == State.Away) return false;
        hunt = party;
        if (StartTravel(Errand.Hunt, party.ExitPoint, null, travelSpeed, State.Travel)) { UpdateHuntGear(); return true; }
        hunt = null;   // no dry way out: stays (GiveUpErrand ran)
        UpdateHuntGear();
        return false;
    }

    /// <summary>Blocked on the way out: stays home today.</summary>
    void DropOutOfHunt()
    {
        HuntParty party = hunt;
        hunt = null;
        HamletHunts.Leave(party, this);
        UpdateHuntGear();
    }

    /// <summary>At the edge of sight: vanishes until the party is due back.</summary>
    void ArriveForHunt()
    {
        if (hunt == null || hunt.Phase != HuntPhase.Departing)
        {
            // Too late: the others are already back.
            HamletHunts.Leave(hunt, this);
            hunt = null;
            walkingBackFromHunt = true;
            if (!StartTravel(Errand.Home, home, homeZone, travelSpeed, State.Travel)) DeliverGame();
            return;
        }
        SetAnchor(transform.position, null, Errand.Hunt);
        HideBody();
        Current = State.Away;
        hunt.Away.Add(this);
    }

    /// <summary>Out of sight: back when the party is due (the hunt is resolved then).</summary>
    void UpdateAway()
    {
        if (hunt == null) { ReturnFromHunt(); return; }
        if (GameClock.Instance == null || GameClock.Instance.TotalMinutes < hunt.ReturnMinute) return;
        HamletHunts.ResolveIfDue(hunt);
        ReturnFromHunt();
    }

    void ReturnFromHunt()
    {
        RestoreFromShelter();
        Current = State.Idle;
        if (hunt != null)
        {
            HamletHunts.TakeShare(hunt, out float food, out float hides);
            carriedMeat += food;
            carriedHides += hides;
            HamletHunts.Leave(hunt, this);
            hunt = null;
        }
        walkingBackFromHunt = true;
        if (!StartTravel(Errand.Home, home, homeZone, travelSpeed, State.Travel)) DeliverGame();
    }

    /// <summary>Puts the carried meat and hides in the hamlet's stores (home reached, or given up on the way).</summary>
    void DeliverGame()
    {
        if (carriedMeat > 0f || carriedHides > 0f) HamletHunts.Deliver(HamletZoneId, carriedMeat, carriedHides);
        carriedMeat = carriedHides = 0f;
        walkingBackFromHunt = false;
        UpdateHuntGear();
    }

    /// <summary>
    /// The spear is on the back while hunting or bringing the game home (NPCBackGear); with the guards' and hunters'
    /// own arms (NPCRoutine.Arms.cs, one place sets the back spear).
    /// </summary>
    void UpdateHuntGear() => ApplyBackArms();

    /// <summary>Hunting, or bringing the game home: the hunt's spear on the back.</summary>
    bool HuntSpearShown => hunt != null || walkingBackFromHunt || carriedMeat > 0f || carriedHides > 0f;

    /// <summary>The back gear of this NPC's body, added when first needed (<paramref name="need"/>); null otherwise.</summary>
    NPCBackGear BackGearRack(bool need)
    {
        if (backGear == null && need) backGear = NPCBackGear.For(GetComponentInChildren<Animator>());
        return backGear;
    }

    /// <summary>Share of a haul carried home (save).</summary>
    public bool CarriesGame(out float food, out float hides)
    {
        food = carriedMeat;
        hides = carriedHides;
        return food > 0f || hides > 0f;
    }

    /// <summary>Load: what this session carried is not the saved world's.</summary>
    public void DropCarriedGame()
    {
        carriedMeat = carriedHides = 0f;
        walkingBackFromHunt = false;
        UpdateHuntGear();
    }

    /// <summary>
    /// Time skip (the party is resolved abstractly) or load: visible again, out of the party, the
    /// routine places it. <paramref name="deliver"/>: the carried share goes into the stores.
    /// </summary>
    public void EndHuntForSkip(bool deliver = true)
    {
        if (Current == State.Away) { RestoreFromShelter(); Current = State.Idle; }
        if (hunt != null) { hunt.Away.Remove(this); hunt.Members.Remove(this); hunt = null; }
        if (deliver) DeliverGame();
        else DropCarriedGame();   // both put the spear away
        if (Current == State.Travel && travelErrand == Errand.Hunt) Enter(State.Idle);
    }

    /// <summary>Day log of the hunt (HamletHunts).</summary>
    public void PublishHunt(string text, int kills)
    {
        Publish(new RoutineHappening { kind = RoutineHappeningKind.Hunted, label = text, quantity = kills });
    }
}
