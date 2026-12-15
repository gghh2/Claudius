using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// What an NPC can really give the traveller from the dialogue (BUG-20261215-144405, ADR 0002: nothing
/// out of nothing). An offer comes from a real stock: a cheap item on its own shop's shelf, a trail
/// ration from its hamlet's food, or a tonic infusion from its hamlet's herbs (herb trades only).
/// At most one gift a day per NPC, shared with <see cref="NPCFoodGift"/>; a hamlet keeps its floor
/// (<see cref="ReputationSources.FoodGiftFloor"/>) and an NPC who distrusts the traveller gives nothing.
/// </summary>
public static class NPCGifts
{
    /// <summary>Shop items above this price (today's price) are sold, never given.</summary>
    public const int MaxGiftPrice = 20;
    /// <summary>At most this many offers in the prompts (cheapest first).</summary>
    public const int MaxOffers = 4;
    public const string Source = "cadeau au voyageur";

    public enum Origin { Shop, HamletFood, HamletHerbs }

    public struct Offer
    {
        public string itemId;
        public string label;
        public Origin origin;
        public int price;
    }

    public enum Outcome { Given, AlreadyGiven, Refused, Failed }

    /// <summary>Display name of an item for the prompts and the toasts.</summary>
    public static string Label(string itemId) => ConsumableCatalog.DisplayName(itemId);

    /// <summary>Gifts <paramref name="npc"/> could make right now (empty: nothing to give today).</summary>
    public static List<Offer> Available(NPC npc)
    {
        var offers = new List<Offer>();
        if (npc == null || NPCFoodGift.GaveToday(npc.npcName) || Distrusts(npc.npcName)) return offers;

        Shop shop = npc.GetComponent<Shop>();
        if (shop != null && shop.catalog != null)
            foreach (ShopItem item in shop.catalog)
            {
                if (item == null || string.IsNullOrEmpty(item.itemName)) continue;
                int qty = ShopStock.Quantity(shop, item.itemName);
                if (qty <= 0 || qty == int.MaxValue) continue;   // sold out, or a service
                int price = ShopStock.BuyPrice(shop, item);
                if (price > MaxGiftPrice) continue;
                Add(offers, item.itemName, Origin.Shop, price);
            }

        HamletStores store = HamletStores.ForNpc(npc.gameObject);
        if (store != null)
        {
            float floor = Floor(npc.npcName);
            if (store.Level01(HamletResource.Food) > floor)
                Add(offers, ConsumableCatalog.TrailRations, Origin.HamletFood, 0);
            if (NPCWorkplaces.IsHerbGatherer(npc.npcRole) && store.Level01(HamletResource.Herbs) > floor)
                Add(offers, ConsumableCatalog.TonicInfusion, Origin.HamletHerbs, 0);
        }

        offers.Sort((a, b) => a.price.CompareTo(b.price));
        if (offers.Count > MaxOffers) offers.RemoveRange(MaxOffers, offers.Count - MaxOffers);
        return offers;
    }

    static void Add(List<Offer> offers, string itemId, Origin origin, int price)
    {
        foreach (Offer o in offers) if (o.itemId == itemId) return;
        offers.Add(new Offer { itemId = itemId, label = Label(itemId), origin = origin, price = price });
    }

    static bool Distrusts(string npcName) =>
        HamletReputation.TierOf(HamletReputation.Perceived(npcName)) == ReputationTier.Wary;

    static float Floor(string npcName) =>
        ReputationSources.FoodGiftFloor(HamletReputation.TierOf(HamletReputation.Perceived(npcName)), NPCFoodGift.MinFoodLevel);

    /// <summary>
    /// Gives <paramref name="itemId"/> (one of <see cref="Available"/>) to the player, taken from its real
    /// stock. <paramref name="npcNote"/> is a French note for the NPC's next reply, <paramref name="toast"/>
    /// the player's notification (null when nothing was given).
    /// </summary>
    public static Outcome TryGive(NPC npc, string itemId, out string npcNote, out string toast)
    {
        npcNote = null;
        toast = null;
        if (npc == null || PlayerInventory.Instance == null) return Outcome.Failed;
        if (NPCFoodGift.GaveToday(npc.npcName))
        {
            npcNote = "Vous avez déjà fait un cadeau au voyageur aujourd'hui : vous ne pouvez rien lui donner de plus" +
                      (npc.GetComponent<Shop>() != null ? ", proposez-lui plutôt de l'acheter." : ".");
            return Outcome.AlreadyGiven;
        }

        Offer offer = default;
        bool found = false;
        foreach (Offer o in Available(npc)) if (o.itemId == itemId) { offer = o; found = true; break; }
        if (!found || !Take(npc, offer))
        {
            npcNote = $"Vous n'avez plus de {Label(itemId)} à donner : dites-le simplement au voyageur.";
            return Outcome.Refused;
        }

        PlayerInventory.Instance.AddItem(offer.itemId, 1);
        NPCFoodGift.NoteGift(npc.npcName);
        npcNote = $"Vous venez de donner {offer.label} au voyageur (un seul cadeau par jour).";
        toast = $"{npc.npcName} vous donne : {offer.label}";
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.AI))
            Debug.Log($"[NPCAction] {npc.npcName} donne {offer.itemId} au voyageur ({offer.origin})");
        return Outcome.Given;
    }

    static bool Take(NPC npc, Offer offer)
    {
        switch (offer.origin)
        {
            case Origin.Shop:
                Shop shop = npc.GetComponent<Shop>();
                return shop != null && ShopStock.TryBuy(shop, offer.itemId);
            case Origin.HamletFood:
            case Origin.HamletHerbs:
                HamletStores store = HamletStores.ForNpc(npc.gameObject);
                HamletResource res = offer.origin == Origin.HamletFood ? HamletResource.Food : HamletResource.Herbs;
                return store != null && store.TryTake(res, 1, Source);
            default:
                return false;
        }
    }
}
