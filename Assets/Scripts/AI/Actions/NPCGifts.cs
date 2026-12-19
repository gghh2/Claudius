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

    /// <summary>The NPC distrusts the traveller (reputation tier Wary): no gift, no invitation (NPCActionPrompt).</summary>
    public static bool Distrusts(string npcName) =>
        HamletReputation.TierOf(HamletReputation.Perceived(npcName)) == ReputationTier.Wary;

    static float Floor(string npcName) =>
        ReputationSources.FoodGiftFloor(HamletReputation.TierOf(HamletReputation.Perceived(npcName)), NPCFoodGift.MinFoodLevel);

    /// <summary>Same as <see cref="TryGive(PlayerIdentity, NPC, string, out string, out string)"/> for the local player
    /// (the dialogue of this machine: its interlocutor is the local player).</summary>
    public static Outcome TryGive(NPC npc, string itemId, out string npcNote, out string toast) =>
        TryGive(PlayerRegistry.LocalIdentity, npc, itemId, out npcNote, out toast);

    /// <summary>
    /// Gives <paramref name="itemId"/> (one of <see cref="Available"/>) to the player <paramref name="who"/>, taken from
    /// its real stock. <paramref name="npcNote"/> is a French note for the NPC's next reply, <paramref name="toast"/>
    /// the player's notification (null when nothing was given).
    /// World request (ADR 0003, <see cref="RequestFeedback"/>): world = the shop's shelf or the hamlet's stores, the NPC's
    /// gift of the day; character = the bag of <paramref name="who"/>. The caller shows the toast to <paramref name="who"/>.
    /// </summary>
    public static Outcome TryGive(PlayerIdentity who, NPC npc, string itemId, out string npcNote, out string toast)
    {
        npcNote = null;
        toast = null;
        PlayerInventory inv = who != null ? who.Inventory : null;
        if (npc == null || inv == null) return Outcome.Failed;
        if (WorldRequests.Routes(who)) return SendGive(npc, itemId, inv);   // network client: the host's NPC gives

        Outcome outcome = GiveWorld(npc, itemId, out Offer offer, out npcNote);
        if (outcome != Outcome.Given) return outcome;
        inv.AddItem(offer.itemId, 1);
        toast = $"{npc.npcName} vous donne : {offer.label}";
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.AI))
            Debug.Log($"[NPCAction] {npc.npcName} donne {offer.itemId} au voyageur ({offer.origin})");
        return Outcome.Given;
    }

    /// <summary>
    /// World half of a gift (solo, host; a client's request « npc.gift » on the host): the gift of the day, the offer
    /// still there, taken from its stock. <paramref name="npcNote"/>: the French note for the NPC's next reply.
    /// </summary>
    static Outcome GiveWorld(NPC npc, string itemId, out Offer offer, out string npcNote)
    {
        offer = default;
        npcNote = null;
        if (NPCFoodGift.GaveToday(npc.npcName))
        {
            npcNote = "Vous avez déjà fait un cadeau au voyageur aujourd'hui : vous ne pouvez rien lui donner de plus" +
                      (npc.GetComponent<Shop>() != null ? ", proposez-lui plutôt de l'acheter." : ".");
            return Outcome.AlreadyGiven;
        }

        bool found = false;
        foreach (Offer o in Available(npc)) if (o.itemId == itemId) { offer = o; found = true; break; }
        if (!found || !Take(npc, offer))
        {
            npcNote = $"Vous n'avez plus de {Label(itemId)} à donner : dites-le simplement au voyageur.";
            return Outcome.Refused;
        }
        NPCFoodGift.NoteGift(npc.npcName);
        npcNote = $"Vous venez de donner {offer.label} au voyageur. C'était votre seul cadeau du jour : ne lui proposez plus rien d'autre à donner aujourd'hui.";
        return Outcome.Given;
    }

    // ───────────────────────── Network (lot mp_requetes_1) ─────────────────────────

    public const string GiftKind = "npc.gift";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Register() => WorldRequests.Register(GiftKind, HostGive);

    /// <summary>
    /// Network client: asks the host's NPC for the gift. Returns <see cref="Outcome.Given"/> at once (the dialogue goes
    /// on); the answer brings the item, the toast, and the NPC's note (sent to its conversation, on the host).
    /// </summary>
    static Outcome SendGive(NPC npc, string itemId, PlayerInventory inv)
    {
        string npcName = npc.npcName;
        WorldRequests.Send(GiftKind, new RequestArgs().S(npcName).S(itemId), reply =>
        {
            string given = reply.Result.Str(0), note = reply.Result.Str(1);
            if (reply.Ok && !string.IsNullOrEmpty(given) && inv != null) inv.AddItem(given, 1);
            if (!string.IsNullOrEmpty(note) && AIDialogueManager.Instance != null) AIDialogueManager.Instance.AddSystemNote(npcName, note);
            WorldRequests.Show(reply);
        });
        return Outcome.Given;
    }

    /// <summary>Host: args (NPC name, item id). Result: (item given or "", note for the NPC).</summary>
    static void HostGive(RequestActor actor, RequestArgs args, RequestReply reply)
    {
        NPC npc = WorldRequests.FindNpc(args.Str(0));
        if (npc == null || !actor.Within(npc.transform.position, WorldRequests.NpcReach)) { reply.Refuse(null); return; }
        Outcome outcome = GiveWorld(npc, args.Str(1), out Offer offer, out string note);
        reply.Result.S(outcome == Outcome.Given ? offer.itemId : "").S(note);
        if (outcome == Outcome.Given)
        {
            reply.Done($"{npc.npcName} vous donne : {offer.label}");
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.AI))
                Debug.Log($"[NPCAction] {npc.npcName} donne {offer.itemId} à {actor.Name} ({offer.origin})");
        }
        else reply.Refuse(null);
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
