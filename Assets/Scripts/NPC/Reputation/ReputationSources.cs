using UnityEngine;

/// <summary>
/// What earns the traveller a hamlet's regard (SPEC_reputation, lot R2), and the effects that read
/// it (lot R3). Tuning lives here. Gains are weighed by the real need (<see cref="HamletReputation.Urgency"/>):
/// filling a shortage pays, flooding a full store does not.
///   - a quest turned in: goods credited to a store (<see cref="QuestStoreCredit"/>) give
///     <see cref="QuestStoreBase"/> × urgency (at least <see cref="QuestMin"/>); any other quest
///     <see cref="QuestOther"/>; the giver's own bias +<see cref="QuestGiverBias"/>;
///   - goods sold to a shop: <see cref="SalePerUnit"/> per store unit × urgency, at most <see cref="SaleDailyCap"/> a day;
///   - goods given to a hamlet (shop, « Donner au hameau »): <see cref="GiftPerUnit"/> per unit × urgency,
///     at most <see cref="GiftDailyCap"/> a day; the shopkeeper's bias +<see cref="GiftBias"/>.
/// Effects: shop prices (<see cref="BuyFactor"/>, <see cref="SellFactor"/>), food gifts
/// (<see cref="FoodGiftFloor"/>), workshop fees (<see cref="CraftFeeFactor"/>). Never a refusal.
/// </summary>
public static class ReputationSources
{
    public const float QuestStoreBase = 6f, QuestMin = 2f, QuestOther = 4f, QuestGiverBias = 3f;
    public const float SalePerUnit = 1f, SaleDailyCap = 5f;
    public const float GiftPerUnit = 2f, GiftDailyCap = 8f, GiftBias = 1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Hook()
    {
        QuestJournal.QuestCompleted -= OnQuestCompleted;
        QuestJournal.QuestCompleted += OnQuestCompleted;
    }

    // ───────────────────────── Sources ─────────────────────────

    /// <summary>Quests other than store goods (those come through <see cref="OnStoreCredited"/>).</summary>
    static void OnQuestCompleted(JournalQuest quest)
    {
        if (quest == null) return;
        string giver = quest.giverNPCName;
        string home = HamletReputation.HomeOf(giver);
        if (string.IsNullOrEmpty(home)) return;   // a merchant on the road: nobody to remember it
        HamletReputation.AddBias(giver, QuestGiverBias);
        bool storeGoods = (quest.questType == QuestType.FETCH || quest.questType == QuestType.DELIVERY)
            && QuestStoreYield.TryResolve(quest.objectName, out _, out _);
        if (storeGoods) return;
        HamletReputation.Add(home, QuestOther, ReputationReason.Quest, $"le voyageur a rendu service à {giver}", giver);
    }

    /// <summary>
    /// A quest put <paramref name="stored"/> units of <paramref name="res"/> into <paramref name="store"/>
    /// (called by <see cref="QuestStoreCredit"/>; <paramref name="levelBefore"/>: the level before).
    /// </summary>
    public static void OnStoreCredited(HamletStores store, HamletResource res, int stored, float levelBefore, string giver)
    {
        if (store == null) return;
        float gain = Mathf.Max(QuestMin, QuestStoreBase * HamletReputation.Urgency(levelBefore));
        string hamlet = HamletLabel.Of(store.ZoneId);
        string fact = levelBefore < 0.2f
            ? $"le voyageur a rapporté {Goods(res)} à « {hamlet} » qui en manquait"
            : $"le voyageur a rapporté {Goods(res)} à « {hamlet} »";
        // The giver remembers it only if it lives there (DELIVERY: the goods went elsewhere).
        string witness = HamletReputation.HomeOf(giver) == store.ZoneId ? giver : null;
        HamletReputation.Add(store.ZoneId, gain, ReputationReason.Quest, fact, witness);
    }

    /// <summary>The traveller sold <paramref name="units"/> store units to <paramref name="shopkeeper"/>'s hamlet.</summary>
    public static void OnSold(HamletStores store, HamletResource res, float units, float levelBefore, string shopkeeper)
    {
        if (store == null || units <= 0f) return;
        float gain = SalePerUnit * units * HamletReputation.Urgency(levelBefore);
        if (gain <= 0f) return;
        string fact = $"le voyageur a vendu {Goods(res)} à « {HamletLabel.Of(store.ZoneId)} » quand on en manquait";
        HamletReputation.AddCapped(store.ZoneId, gain, ReputationReason.SoldShortage, SaleDailyCap, fact, shopkeeper);
    }

    /// <summary>The traveller gave <paramref name="units"/> store units to the hamlet, through <paramref name="shopkeeper"/>.</summary>
    public static void OnGiven(HamletStores store, HamletResource res, float units, float levelBefore, string shopkeeper)
    {
        if (store == null || units <= 0f) return;
        float gain = GiftPerUnit * units * HamletReputation.Urgency(levelBefore);
        if (gain <= 0f) return;
        string fact = $"le voyageur a donné {Goods(res)} à « {HamletLabel.Of(store.ZoneId)} » sans rien demander";
        // The shopkeeper warms up only while the gift still counts (same daily cap: no grinding the bias).
        if (HamletReputation.AddCapped(store.ZoneId, gain, ReputationReason.Gift, GiftDailyCap, fact, shopkeeper) > 0f)
            HamletReputation.AddBias(shopkeeper, GiftBias);
    }

    // ───────────────────────── Effects (R3) ─────────────────────────

    /// <summary>Price factor of what a shop sells, by the standing in its hamlet.</summary>
    public static float BuyFactor(ReputationTier t)
    {
        switch (t)
        {
            case ReputationTier.Wary: return 1.15f;
            case ReputationTier.Cold: return 1.05f;
            case ReputationTier.Liked: return 0.95f;
            case ReputationTier.OneOfUs: return 0.9f;
            default: return 1f;
        }
    }

    /// <summary>Factor of what a shop pays the traveller, by the standing in its hamlet.</summary>
    public static float SellFactor(ReputationTier t)
    {
        switch (t)
        {
            case ReputationTier.Wary: return 0.85f;
            case ReputationTier.Cold: return 0.95f;
            case ReputationTier.Liked: return 1.05f;
            case ReputationTier.OneOfUs: return 1.1f;
            default: return 1f;
        }
    }

    /// <summary>Workshop credits (the smith) by the standing in its hamlet: dearer when disliked, never refused.</summary>
    public static float CraftFeeFactor(ReputationTier t)
    {
        switch (t)
        {
            case ReputationTier.Wary: return 1.5f;
            case ReputationTier.Cold: return 1.25f;
            case ReputationTier.OneOfUs: return 0.5f;
            default: return 1f;
        }
    }

    /// <summary>Credits a free hamlet workbench (hide rack) asks of a disliked traveller: 2 wary, 1 cold, else 0.</summary>
    public static int StrangerWorkshopFee(ReputationTier t) => t == ReputationTier.Wary ? 2 : t == ReputationTier.Cold ? 1 : 0;

    /// <summary>
    /// Food level a hamlet keeps for itself before an NPC gives the traveller a portion, by how this NPC
    /// feels about him (hamlet + bias). Above 1: never (a hamlet that distrusts him gives nothing).
    /// </summary>
    public static float FoodGiftFloor(ReputationTier perceived, float baseFloor)
    {
        switch (perceived)
        {
            case ReputationTier.Wary: return 2f;
            case ReputationTier.Liked: return Mathf.Min(baseFloor, 0.2f);
            case ReputationTier.OneOfUs: return Mathf.Min(baseFloor, 0.1f);
            default: return baseFloor;
        }
    }

    /// <summary>Tier of a hamlet's store, Neutral without one.</summary>
    public static ReputationTier TierAt(HamletStores store) =>
        store != null ? HamletReputation.TierOf(store.ZoneId) : ReputationTier.Neutral;

    static string Goods(HamletResource r)
    {
        switch (r)
        {
            case HamletResource.Food: return "des vivres";
            case HamletResource.Firewood: return "du bois";
            case HamletResource.Hides: return "des peaux";
            default: return "des herbes";
        }
    }
}
