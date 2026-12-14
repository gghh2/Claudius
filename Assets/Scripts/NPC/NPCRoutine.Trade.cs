using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Market runs that carry food (<see cref="HamletTrade"/>): a villager of a hamlet short of food
/// plans the market more often (RefreshAgenda), takes a few portions there (Arrive, Errand.Market)
/// and puts them in its hamlet's store when it gets home (Arrive, Errand.Home). Not saved: food
/// carried at a save is lost. During a time skip the run is abstract (<see cref="AbstractMarketRun"/>).
/// </summary>
public partial class NPCRoutine
{
    int carriedFood;
    QuestZone nearestMarket;
    bool nearestMarketKnown;

    HamletStores HomeStores => HamletStores.Get(HamletZoneId);

    /// <summary>Chance to plan the market today: higher when the home hamlet is short of food.</summary>
    float MarketChanceToday => HamletTrade.NeedsFood(HomeStores) ? HamletTrade.LowFoodMarketChance : marketChance;

    /// <summary>At the market: takes portions for home if the hamlet is short of food.</summary>
    void PickUpMarketFood(QuestZone market)
    {
        if (!errandsEnabled || carriedFood > 0) return;
        HamletStores home = HomeStores;
        if (!HamletTrade.NeedsFood(home)) return;
        carriedFood = HamletTrade.TakeForHome(HamletTrade.MarketStore(market), home);
        if (carriedFood > 0 && GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {name} emporte {carriedFood} portions du marché vers {home.DisplayName}");
    }

    /// <summary>Home: the carried portions go into the hamlet's store.</summary>
    public void DeliverCarriedFood()
    {
        DeliverGame();   // a hunter's share (NPCRoutine.Hunt.cs)
        if (carriedFood <= 0) return;
        HamletTrade.Deliver(HomeStores, carriedFood);
        PublishMarketFood(carriedFood); // NPCRoutine.Happenings.cs
        carriedFood = 0;
    }

    /// <summary>Time skip: a villager of a hamlet short of food fetches portions from the nearest market.</summary>
    public void AbstractMarketRun()
    {
        if (!errandsEnabled || !started) return;
        HamletStores home = HomeStores;
        if (!HamletTrade.NeedsFood(home)) return;
        HamletTrade.Deliver(home, HamletTrade.TakeForHome(HamletTrade.MarketStore(NearestMarket()), home));
    }

    /// <summary>
    /// The hamlet's larder below <see cref="HamletTrade.ForageFoodLevel"/> (the market alone cannot
    /// feed the hamlets: measured over a 72 h skip): a villager without a trade goes gathering today.
    /// </summary>
    public bool MustForageForFood()
    {
        if (!errandsEnabled || TradeChore != ChoreKind.None) return false;
        HamletStores home = HomeStores;
        return home != null && home.Level01(HamletResource.Food) < HamletTrade.ForageFoodLevel;
    }

    /// <summary>
    /// Time skip, span [fromMin, toMin) of a day not planned yet: what gathering instead of the usual
    /// day brings in on top of what HamletStoresKeeper already credited (its expected untyped chores).
    /// </summary>
    public void AbstractForage(float fromMin, float toMin)
    {
        int day = 1 + Mathf.FloorToInt(fromMin / 1440f);
        if (ChoreDay == day || !MustForageForFood()) return;
        float start = WorkStartHour, end = WorkEndHour;
        if (end <= start) { start = 7.75f; end = 17.25f; }   // same usual window as the keeper
        float hour = ((fromMin + toMin) * 0.5f % 1440f) / 60f;
        if (hour < start || hour >= end) return;
        float worked = (toMin - fromMin) / 60f * ChoreYield.BoutDuty;
        HamletTrade.CreditForaging(HomeStores, worked, DrawsUntypedChores);
    }

    QuestZone NearestMarket()
    {
        if (!nearestMarketKnown)
        {
            List<QuestZone> markets = NPCWorkplaces.ZonesOfType(QuestZoneType.Market, home, NPCWorkplaces.MaxCommute);
            nearestMarket = markets.Count > 0 ? markets[0] : null;
            nearestMarketKnown = true;
        }
        return nearestMarket;
    }
}
