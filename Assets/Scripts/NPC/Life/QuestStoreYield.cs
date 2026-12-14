using System.Collections.Generic;

/// <summary>
/// Which hamlet resource a quest object stands for, and how many store units one object is worth
/// (Lot 3: a shortage-driven FETCH or DELIVERY refills a real store). The single table to edit.
/// Matching is by words, like UIIcons: the first rule whose words all appear in the id wins
/// (accents, case and a plural « s » ignored), specific rules first.
/// </summary>
public static class QuestStoreYield
{
    struct Rule
    {
        public string[] words;
        public HamletResource resource;
        public float unitsPerItem;
    }

    static readonly Rule[] Rules =
    {
        R(HamletResource.Food, 6f, "sac", "vivre"),        // a sack of food: one home's share
        R(HamletResource.Food, 2f, "viande"),              // game meat: two portions
        R(HamletResource.Firewood, 1f, "fagot"),
        R(HamletResource.Firewood, 1f, "bois"),
        R(HamletResource.Hides, 1f, "peau"),
        R(HamletResource.Herbs, 1f, "herbe", "medicinale"),
    };

    static Rule R(HamletResource res, float units, params string[] words) =>
        new Rule { words = words, resource = res, unitsPerItem = units };

    /// <summary>The resource and units per object for a quest object id; false when it is not a store good.</summary>
    public static bool TryResolve(string objectId, out HamletResource resource, out float unitsPerItem)
    {
        resource = HamletResource.Food;
        unitsPerItem = 0f;
        if (string.IsNullOrEmpty(objectId)) return false;
        List<string> tokens = ItemWords.Tokens(objectId);   // « bois » stays « bois » (plural rule shared with ShopGoods)
        foreach (Rule rule in Rules)
        {
            if (!ItemWords.ContainsAll(tokens, rule.words)) continue;
            resource = rule.resource;
            unitsPerItem = rule.unitsPerItem;
            return true;
        }
        return false;
    }
}
