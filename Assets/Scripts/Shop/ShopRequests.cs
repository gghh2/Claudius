using UnityEngine;

/// <summary>
/// The shop's world requests (ADR 0003, step 0.4; <see cref="RequestFeedback"/>): buying, selling, giving to the hamlet.
/// Each one validates then applies, for the player who acts (<paramref name="who"/>), and answers with the toast to show
/// that player (the success, or why not; null = refused without a word). No UI here: <see cref="ShopUI"/> calls them for
/// the local player and shows the answer. Tomorrow the host calls them for a client (an RPC with the shop and the item id).
///
/// World (host): the shelf (<see cref="ShopStock"/>), the hamlet's stores (<see cref="HamletStores"/>), the hamlet's box
/// (<see cref="HamletPurse"/>), the reputation (through <see cref="ShopStock.Give"/>).
/// Character (the buyer / seller): bag (<see cref="PlayerInventory"/>), purse (<see cref="PlayerWallet"/>),
/// equipment (<see cref="PlayerEquipment"/>).
/// Network client (lot mp_requetes_1, <see cref="WorldRequests"/>): the character half is done here, what the player gives
/// (the price, the item sold or given) is set aside before sending, the host runs the world half (« shop.buy »,
/// « shop.sell », « shop.give »: shelf, stores, cash box, reputation) and answers; the answer brings the item / the credits,
/// or gives back what was set aside. The request then returns at once with <see cref="Answer.pending"/>.
/// </summary>
public static class ShopRequests
{
    public const string BuyKind = "shop.buy", SellKind = "shop.sell", GiveKind = "shop.give";
    /// <summary>A client's shop request is accepted when his avatar stands this close to the shop (m).</summary>
    public const float ShopReach = 15f;

    /// <summary>The answer of a request: done or not, and the toast for the player who asked.</summary>
    public struct Answer
    {
        public bool ok;
        /// <summary>The toast: the success, or the reason of a refusal; null = nothing to say.</summary>
        public string message;
        public NotificationType type;
        /// <summary>A piece of equipment was bought (its toast, the usage hint, is always shown).</summary>
        public bool equipment;
        /// <summary>Network client: sent to the host; its answer shows its own toast and raises <see cref="WorldRequests.WorldChanged"/>.</summary>
        public bool pending;

        internal static Answer Refused(string message, NotificationType type = NotificationType.Warning) =>
            new Answer { ok = false, message = message, type = type };
        internal static Answer Done(string message) => new Answer { ok = true, message = message, type = NotificationType.Success };
        internal static Answer Sent() => new Answer { ok = true, pending = true, type = NotificationType.Info };
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Register()
    {
        WorldRequests.Register(BuyKind, HostBuy);
        WorldRequests.Register(SellKind, HostSell);
        WorldRequests.Register(GiveKind, HostGive);
    }

    /// <summary>The catalogue entry of <paramref name="itemId"/> in <paramref name="shop"/>, or null (the request of a client: an id).</summary>
    public static ShopItem Find(Shop shop, string itemId)
    {
        if (shop == null || shop.catalog == null || string.IsNullOrEmpty(itemId)) return null;
        foreach (ShopItem item in shop.catalog)
            if (item != null && item.itemName == itemId) return item;
        return null;
    }

    /// <summary>Buys one <paramref name="itemId"/> of <paramref name="shop"/>'s catalogue for <paramref name="who"/>.</summary>
    public static Answer TryBuy(PlayerIdentity who, Shop shop, string itemId) => TryBuy(who, shop, Find(shop, itemId));

    /// <summary>
    /// Buys one <paramref name="item"/> (an entry of <paramref name="shop"/>'s catalogue) for <paramref name="who"/>:
    /// equipment not owned yet, room in the bag, on the shelf, credits; then the credits go to the hamlet's box, one
    /// less on the shelf, the item into the bag (or the equipment granted).
    /// </summary>
    public static Answer TryBuy(PlayerIdentity who, Shop shop, ShopItem item)
    {
        if (WorldRequests.Routes(who)) return SendBuy(who, shop, item);
        PlayerWallet wallet = who != null ? who.Wallet : null;
        if (wallet == null || item == null || shop == null || shop.catalog == null || !shop.catalog.Contains(item)) return Answer.Refused(null);
        PlayerInventory inv = who.Inventory;
        PlayerEquipment gear = who.Equipment;
        var equip = EquipmentCatalog.Get(item.itemName);
        if (equip != null)
        {
            if (gear == null) return Answer.Refused(null);
            if (gear.Has(equip.id)) return Answer.Refused("Vous possédez déjà cet équipement", NotificationType.Info);
        }
        else if (inv == null) return Answer.Refused(null);

        if (!InventoryWeight.CanTake(inv, item.itemName)) return Answer.Refused("Trop lourd : votre sac est plein.");
        if (ShopStock.Quantity(shop, item.itemName) <= 0) return Answer.Refused("Épuisé : revenez demain");
        int price = ShopStock.BuyPrice(shop, item);
        if (!wallet.SpendCredits(price)) return Answer.Refused("Crédits insuffisants");
        ShopStock.TryBuy(shop, item.itemName);
        HamletPurse.Receive(ShopStock.StoreOf(shop), price);   // the traveller's credits go to the hamlet's box

        if (equip != null)
        {
            // Equipment is not an inventory item: it changes gameplay (see EquipmentEffects).
            gear.Grant(equip.id);
            Answer a = Answer.Done($"{equip.displayName} : {equip.UsageHint}");
            a.equipment = true;
            return a;
        }
        inv.AddItem(item.itemName, 1, "");
        return Answer.Done($"Achat : {ConsumableCatalog.DisplayName(item.itemName)}");
    }

    /// <summary>
    /// Sells one <paramref name="itemId"/> of <paramref name="who"/>'s bag to <paramref name="shop"/>: out of the bag, into
    /// the hamlet's stores, the price from the hamlet's box to the purse. Refused when the shop does not buy it (the reason).
    /// </summary>
    public static Answer TrySell(PlayerIdentity who, Shop shop, string itemId)
    {
        if (WorldRequests.Routes(who)) return SendSell(who, shop, itemId);
        PlayerWallet wallet = who != null ? who.Wallet : null;
        PlayerInventory inv = who != null ? who.Inventory : null;
        if (wallet == null || inv == null) return Answer.Refused(null);
        if (ShopStock.SellPrice(shop, itemId, out string refusal) < 0) return Answer.Refused(refusal);
        if (!inv.RemoveItem(itemId, 1, "")) return Answer.Refused(null);
        int paid = ShopStock.Sell(shop, itemId, out refusal);
        if (paid < 0)
        {
            inv.AddItem(itemId, 1, "");   // the store refused at the last moment: give it back
            return Answer.Refused(refusal);
        }
        wallet.AddCredits(paid);
        return Answer.Done($"Vente : {ConsumableCatalog.DisplayName(itemId)} (+{paid} cr)");
    }

    /// <summary>
    /// <paramref name="who"/> gives one <paramref name="itemId"/> to <paramref name="shop"/>'s hamlet: out of the bag, into
    /// its stores, no payment (SPEC_reputation: the hamlet remembers it).
    /// </summary>
    public static Answer TryGive(PlayerIdentity who, Shop shop, string itemId)
    {
        if (WorldRequests.Routes(who)) return SendGive(who, shop, itemId);
        PlayerInventory inv = who != null ? who.Inventory : null;
        if (inv == null) return Answer.Refused(null);
        if (!ShopStock.CanGive(shop, itemId, out string refusal)) return Answer.Refused(refusal);
        if (!inv.RemoveItem(itemId, 1, "")) return Answer.Refused(null);
        if (!ShopStock.Give(shop, itemId, out refusal))
        {
            inv.AddItem(itemId, 1, "");   // refused at the last moment: give it back
            return Answer.Refused(refusal);
        }
        HamletStores store = ShopStock.StoreOf(shop);
        return Answer.Done($"Don : {ConsumableCatalog.DisplayName(itemId)} à « {(store != null ? HamletLabel.Of(store.ZoneId) : "ce hameau")} »");
    }
    // ───────────────────────── Network client: character half, then the host ─────────────────────────

    static Answer SendBuy(PlayerIdentity who, Shop shop, ShopItem item)
    {
        PlayerWallet wallet = who.Wallet;
        if (wallet == null || item == null || shop == null || shop.catalog == null || !shop.catalog.Contains(item)) return Answer.Refused(null);
        PlayerInventory inv = who.Inventory;
        PlayerEquipment gear = who.Equipment;
        var equip = EquipmentCatalog.Get(item.itemName);
        if (equip != null)
        {
            if (gear == null) return Answer.Refused(null);
            if (gear.Has(equip.id)) return Answer.Refused("Vous possédez déjà cet équipement", NotificationType.Info);
        }
        else if (inv == null) return Answer.Refused(null);
        if (!InventoryWeight.CanTake(inv, item.itemName)) return Answer.Refused("Trop lourd : votre sac est plein.");
        if (ShopStock.Quantity(shop, item.itemName) <= 0) return Answer.Refused("Épuisé : revenez demain");   // the host's shelf as last mirrored
        int price = ShopStock.BuyPrice(shop, item);
        if (!wallet.SpendCredits(price)) return Answer.Refused("Crédits insuffisants");   // set aside until the host answers

        string itemId = item.itemName;
        WorldRequests.Send(BuyKind, new RequestArgs().S(ShopStock.OwnerOf(shop)).S(itemId).I(price), reply =>
        {
            int paid = reply.Ok ? Mathf.Clamp(reply.Result.Int(0, price), 0, price) : 0;
            if (price - paid > 0 && wallet != null) wallet.AddCredits(price - paid);   // refused or lost: all back; else the change
            if (reply.Ok)
            {
                if (equip != null) { if (gear != null) gear.Grant(equip.id); }
                else if (inv != null) inv.AddItem(itemId, 1, "");
            }
            WorldRequests.Show(reply);
        });
        return Answer.Sent();
    }

    static Answer SendSell(PlayerIdentity who, Shop shop, string itemId)
    {
        PlayerWallet wallet = who.Wallet;
        PlayerInventory inv = who.Inventory;
        if (wallet == null || inv == null || shop == null) return Answer.Refused(null);
        if (ShopStock.SellPrice(shop, itemId, out string refusal) < 0) return Answer.Refused(refusal);   // as last mirrored
        if (!inv.RemoveItem(itemId, 1, "")) return Answer.Refused(null);   // set aside until the host answers

        WorldRequests.Send(SellKind, new RequestArgs().S(ShopStock.OwnerOf(shop)).S(itemId), reply =>
        {
            if (reply.Ok) { if (wallet != null) wallet.AddCredits(Mathf.Max(0, reply.Result.Int(0))); }
            else if (inv != null) inv.AddItem(itemId, 1, "");
            WorldRequests.Show(reply);
        });
        return Answer.Sent();
    }

    static Answer SendGive(PlayerIdentity who, Shop shop, string itemId)
    {
        PlayerInventory inv = who.Inventory;
        if (inv == null || shop == null) return Answer.Refused(null);
        if (!ShopStock.CanGive(shop, itemId, out string refusal)) return Answer.Refused(refusal);   // as last mirrored
        if (!inv.RemoveItem(itemId, 1, "")) return Answer.Refused(null);   // set aside until the host answers

        WorldRequests.Send(GiveKind, new RequestArgs().S(ShopStock.OwnerOf(shop)).S(itemId), reply =>
        {
            if (!reply.Ok && inv != null) inv.AddItem(itemId, 1, "");
            WorldRequests.Show(reply);
        });
        return Answer.Sent();
    }

    // ───────────────────────── Host: the world half of a client's request ─────────────────────────

    /// <summary>The shop whose owner is <paramref name="owner"/> (<see cref="ShopStock.OwnerOf"/>: the NPC's name), or null.</summary>
    public static Shop FindShop(string owner)
    {
        if (string.IsNullOrEmpty(owner)) return null;
        NPC npc = WorldRequests.FindNpc(owner);
        Shop shop = npc != null ? npc.GetComponent<Shop>() : null;
        if (shop != null) return shop;
        foreach (Shop s in Object.FindObjectsByType<Shop>(FindObjectsSortMode.None))
            if (s != null && ShopStock.OwnerOf(s) == owner) return s;
        return null;
    }

    static Shop ReachableShop(RequestActor actor, string owner, RequestReply reply)
    {
        Shop shop = FindShop(owner);
        if (shop == null) { reply.Refuse("Ce marchand n'est plus là."); return null; }
        if (!actor.Within(shop.transform.position, ShopReach)) { reply.Refuse("Vous êtes trop loin du marchand."); return null; }
        return shop;
    }

    /// <summary>Host: args (owner, item id; price the client set aside). Result: the price paid.</summary>
    static void HostBuy(RequestActor actor, RequestArgs args, RequestReply reply)
    {
        Shop shop = ReachableShop(actor, args.Str(0), reply);
        if (shop == null) return;
        ShopItem item = Find(shop, args.Str(1));
        if (item == null) { reply.Refuse("Cet article n'est plus en vente."); return; }
        if (ShopStock.Quantity(shop, item.itemName) <= 0) { reply.Refuse("Épuisé : revenez demain"); return; }
        int price = ShopStock.BuyPrice(shop, item);
        if (price > args.Int(0)) { reply.Refuse($"Le prix a changé : {price} cr."); return; }
        if (!ShopStock.TryBuy(shop, item.itemName)) { reply.Refuse("Épuisé : revenez demain"); return; }
        HamletPurse.Receive(ShopStock.StoreOf(shop), price);   // the traveller's credits go to the hamlet's box
        var equip = EquipmentCatalog.Get(item.itemName);
        reply.Result.I(price);
        reply.Done(equip != null ? $"{equip.displayName} : {equip.UsageHint}" : $"Achat : {ConsumableCatalog.DisplayName(item.itemName)}");
    }

    /// <summary>Host: args (owner, item id; the item was taken from the client's bag). Result: the price paid.</summary>
    static void HostSell(RequestActor actor, RequestArgs args, RequestReply reply)
    {
        Shop shop = ReachableShop(actor, args.Str(0), reply);
        if (shop == null) return;
        string itemId = args.Str(1);
        int paid = ShopStock.Sell(shop, itemId, out string refusal);
        if (paid < 0) { reply.Refuse(refusal); return; }
        reply.Result.I(paid);
        reply.Done($"Vente : {ConsumableCatalog.DisplayName(itemId)} (+{paid} cr)");
    }

    /// <summary>Host: args (owner, item id; the item was taken from the client's bag).</summary>
    static void HostGive(RequestActor actor, RequestArgs args, RequestReply reply)
    {
        Shop shop = ReachableShop(actor, args.Str(0), reply);
        if (shop == null) return;
        string itemId = args.Str(1);
        if (!ShopStock.Give(shop, itemId, out string refusal)) { reply.Refuse(refusal); return; }
        HamletStores store = ShopStock.StoreOf(shop);
        reply.Done($"Don : {ConsumableCatalog.DisplayName(itemId)} à « {(store != null ? HamletLabel.Of(store.ZoneId) : "ce hameau")} »");
    }
}
