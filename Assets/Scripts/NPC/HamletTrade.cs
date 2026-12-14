using UnityEngine;

/// <summary>
/// Food moving between hamlets through the market (Lot 2 of the NPC plan): half the hamlets grow no
/// food (no field, no gatherer) while the market hamlet fills up. A villager of a hamlet short of
/// food who goes to the market (NPCRoutine Errand.Market, planned more often then) takes a few
/// portions from the market's store and adds them to its own hamlet's on coming home
/// (NPCRoutine.Trade.cs); the time skip does the same abstractly at midday (NPCNeeds.TimeSkip.cs).
/// Tuning lives here only.
/// </summary>
public static class HamletTrade
{
    /// <summary>Below this food level a hamlet sends its villagers to the market.</summary>
    public const float LowFoodLevel = 0.5f;
    /// <summary>Food level a market run tops the home hamlet up to (no more).</summary>
    public const float TargetFoodLevel = 0.75f;
    /// <summary>Portions one villager carries home.</summary>
    public const int MaxCarry = 5;
    /// <summary>The market keeps this share of its food for its own people.</summary>
    public const float MarketReserveLevel = 0.25f;
    /// <summary>Chance a villager of a hamlet short of food plans the market today (else NPCRoutine.marketChance).</summary>
    public const float LowFoodMarketChance = 0.9f;
    /// <summary>Hour of the abstract market run during a time skip.</summary>
    public const float MarketHour = 12f;
    public const string Source = "marché";
    /// <summary>Below this food level a hamlet's villagers without a trade go gathering (NPCRoutine.MustForageForFood).</summary>
    public const float ForageFoodLevel = 0.3f;
    /// <summary>
    /// Meals one portion of the hamlet store makes: the store holds the hamlet's staple, each
    /// household eats it with its own garden and pot (balance: ~25 portions a day produced for 27
    /// settlers eating 2 to 3 meals a day, measured over a 72 h skip).
    /// </summary>
    public const float MealsPerPortion = 2.5f;

    /// <summary>
    /// Time skip: food a forager brings in over <paramref name="workedHours"/>, minus what its usual
    /// day already yielded (the expected untyped chores for an NPC drawing them, nothing otherwise).
    /// </summary>
    public static void CreditForaging(HamletStores home, float workedHours, bool drawsUntypedChores)
    {
        if (home == null || workedHours <= 0f) return;
        float perHour = FoodPerHour(ChoreKind.Gather) - (drawsUntypedChores ? ExpectedUntypedFoodPerHour() : 0f);
        if (perHour > 0f) home.Add(HamletResource.Food, perHour * workedHours, ChoreYield.SourceOf(ChoreKind.Gather));
    }

    static float FoodPerHour(ChoreKind kind)
    {
        float food = 0f;
        foreach (ChoreYield.Output o in ChoreYield.For(kind))
            if (o.resource == HamletResource.Food) food += o.perHour;
        return food;
    }

    static float ExpectedUntypedFoodPerHour()
    {
        int total = 0;
        float weighted = 0f;
        foreach (var kv in ChoreYield.UntypedMix) { total += kv.Value; weighted += kv.Value * FoodPerHour(kv.Key); }
        return total > 0 ? ChoreYield.UntypedChoreChance * weighted / total : 0f;
    }

    /// <summary>True if <paramref name="home"/> is short of food (a market run is worth it).</summary>
    public static bool NeedsFood(HamletStores home) => home != null && home.Level01(HamletResource.Food) < LowFoodLevel;

    /// <summary>Stores of the hamlet holding the market zone (same zone id, else the nearest hamlet within 100 m), or null.</summary>
    public static HamletStores MarketStore(QuestZone market)
    {
        if (market == null) return null;
        HamletStores byId = HamletStores.Get(market.zoneName);
        if (byId != null) return byId;
        NPCHamlet best = null;
        float bestSq = 100f * 100f;
        foreach (NPCHamlet h in NPCHamlet.All)
        {
            if (h == null) continue;
            if (ZoneIdAliases.Same(h.ZoneId, market.zoneName)) return HamletStores.ForHamlet(h);
            Vector3 d = h.GatheringPoint - market.transform.position;
            d.y = 0f;
            if (d.sqrMagnitude < bestSq) { bestSq = d.sqrMagnitude; best = h; }
        }
        return HamletStores.ForHamlet(best);
    }

    /// <summary>
    /// Takes from the market what <paramref name="home"/> needs (up to <see cref="MaxCarry"/>, never
    /// below the market's reserve). Returns the portions taken: the caller carries them home.
    /// </summary>
    public static int TakeForHome(HamletStores market, HamletStores home)
    {
        if (market == null || home == null || market == home) return 0;
        int want = Mathf.Min(MaxCarry, Mathf.CeilToInt(home.Capacity(HamletResource.Food) * TargetFoodLevel) - home.Amount(HamletResource.Food));
        int spare = market.Amount(HamletResource.Food) - Mathf.CeilToInt(market.Capacity(HamletResource.Food) * MarketReserveLevel);
        int qty = Mathf.Min(want, spare);
        if (qty <= 0 || !market.TryTake(HamletResource.Food, qty, Source + " : emporté vers " + home.DisplayName)) return 0;
        return qty;
    }

    /// <summary>Puts carried portions into <paramref name="home"/>'s store (the surplus over capacity is lost).</summary>
    public static void Deliver(HamletStores home, int qty)
    {
        if (home != null && qty > 0) home.Add(HamletResource.Food, qty, Source);
    }
}
