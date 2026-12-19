using System;
using System.Collections.Generic;
using System.Text;

/// <summary>
/// Who buys the traveller's goods, and what (BUG-20261217-221533: the hunter answered « apportez-les ici »
/// and nothing opened). Every NPC buys what its trade uses (user decision of 2026-12-17, « rachat par métier »,
/// shop keepers included: an herbalist with a shop no longer buys meat): a hunter meat, hides and trophies, a fisher
/// fish, an herbalist or a healer herbs, a woodcutter or a smith wood, a cook food... Only the general merchants, the
/// travelling merchants (<see cref="TravellingMerchant"/>) and the stewards buy everything. The role is the AI's free
/// text: the trade words are matched before the merchant words (« herboriste-marchande » buys herbs); a shop keeper
/// whose trade is not recognised is taken for a general merchant (buys everything), an NPC without a shop of an
/// unknown trade buys nothing. Always into the hamlet stores behind it (<see cref="ShopStock.StoreOf"/>): no hamlet,
/// no purchase. The guided-start lock (<see cref="Shop.IsLocked"/>) closes the mentor's own shelf, not her buying.
/// Stateless: the world state stays in <see cref="ShopStock"/> / <see cref="HamletStores"/>.
/// </summary>
public static class ShopBuyers
{
    [Flags]
    public enum Goods
    {
        None = 0, Meat = 1, Fish = 2, Hides = 4, Trophies = 8, Herbs = 16, Wood = 32, OtherFood = 64,
        Food = Meat | Fish | OtherFood,
        All = Meat | Fish | Hides | Trophies | Herbs | Wood | OtherFood,
    }

    // Normalised role (lower case, no accent, punctuation as spaces): word stems, the first match of a list wins.

    /// <summary>Buy everything whatever else the role says: the stewards, the travelling merchants.</summary>
    static readonly string[] BuyAllWords = { "intendan", "itineran", "ambulan", "colporteu", "magasinier", "econome" };

    /// <summary>Trades, checked after the hunter / fisher / herb trades and before the merchant words.</summary>
    static readonly (string word, Goods goods)[] TradeWords =
    {
        // Food trades.
        ("aubergist", Goods.Food | Goods.Wood), ("tavern", Goods.Food | Goods.Wood), ("cuisini", Goods.Food | Goods.Wood),
        ("cantini", Goods.Food | Goods.Wood), ("boulang", Goods.OtherFood | Goods.Wood), ("brasseu", Goods.OtherFood | Goods.Herbs),
        ("epici", Goods.Food | Goods.Herbs), ("boucher", Goods.Meat | Goods.Hides), ("charcut", Goods.Meat),
        ("gibier", Goods.Meat | Goods.Hides | Goods.Trophies), ("viande", Goods.Meat), ("fumeu", Goods.Meat | Goods.Fish),
        ("salaiso", Goods.Meat | Goods.Fish), ("poisson", Goods.Fish),
        // Hides and leather.
        ("tanneu", Goods.Hides), ("pelleti", Goods.Hides), ("peaussi", Goods.Hides), ("corroyeu", Goods.Hides),
        ("maroquin", Goods.Hides), ("cordonn", Goods.Hides), ("fourreu", Goods.Hides), ("fourrure", Goods.Hides),
        ("peaux", Goods.Hides), ("bourreli", Goods.Hides), ("sellier", Goods.Hides), ("couturi", Goods.Hides),
        ("tisser", Goods.Hides), ("drapi", Goods.Hides),
        // Weapons and curios.
        ("armuri", Goods.Hides | Goods.Wood | Goods.Trophies), ("flechi", Goods.Wood | Goods.Trophies),
        ("sculpt", Goods.Wood | Goods.Trophies),
        ("archeolog", Goods.Trophies), ("fouilleu", Goods.Trophies | Goods.Herbs), ("antiquai", Goods.Trophies),
        ("collection", Goods.Trophies), ("explorat", Goods.Trophies), ("erudit", Goods.Trophies),
        ("historien", Goods.Trophies), ("scientifique", Goods.Trophies | Goods.Herbs), ("chercheu", Goods.Trophies | Goods.Herbs),
        ("savant", Goods.Trophies | Goods.Herbs),
        // Herbs and remedies (besides the herbalist and the healer).
        ("apothicai", Goods.Herbs), ("druide", Goods.Herbs), ("rebouteu", Goods.Herbs), ("sage femme", Goods.Herbs),
        ("soign", Goods.Herbs), ("medecin", Goods.Herbs), ("naturalist", Goods.Herbs), ("botanist", Goods.Herbs),
        ("mystique", Goods.Herbs), ("chaman", Goods.Herbs), ("alchimist", Goods.Herbs),
        // Wood and fire.
        ("bucheron", Goods.Wood), ("taillebois", Goods.Wood), ("fendeu", Goods.Wood), ("charpent", Goods.Wood),
        ("menuisi", Goods.Wood), ("ebenist", Goods.Wood), ("tonneli", Goods.Wood), ("vannier", Goods.Wood),
        ("charron", Goods.Wood), ("forgeron", Goods.Wood), ("forgeu", Goods.Wood), ("retameu", Goods.Wood),
        ("charbonn", Goods.Wood), ("marechal", Goods.Wood), ("potier", Goods.Wood),
        ("mecanicien", Goods.Wood), ("ingenieu", Goods.Wood),
        // Carts and beasts.
        ("charretier", Goods.Wood | Goods.Hides), ("palefreni", Goods.OtherFood), ("bouvi", Goods.OtherFood),
        ("vacher", Goods.OtherFood), ("berger", Goods.OtherFood | Goods.Hides), ("eleveu", Goods.OtherFood | Goods.Hides),
        // Fields.
        ("cultivat", Goods.OtherFood | Goods.Herbs), ("maraich", Goods.OtherFood | Goods.Herbs), ("jardini", Goods.OtherFood | Goods.Herbs),
        ("fermi", Goods.OtherFood), ("paysan", Goods.OtherFood), ("meuni", Goods.OtherFood), ("laboureu", Goods.OtherFood),
        ("moissonn", Goods.OtherFood),
    };

    /// <summary>General merchants: buy everything (after the trades: « marchand de peaux » buys hides).</summary>
    static readonly string[] MerchantWords = { "marchand", "negocian", "commer", "vendeu", "boutiqu", "troqu", "trader", "merchant" };

    /// <summary>What <paramref name="role"/> buys (None: it buys nothing), whether or not it keeps a shop. Unknown trade: None.</summary>
    public static Goods RoleGoods(string role) => TryRoleGoods(role, out Goods g) ? g : Goods.None;

    /// <summary>
    /// What <paramref name="role"/> buys by its trade; false if no word of the role is recognised (the caller decides:
    /// a shop keeper is then a general merchant, see <see cref="GoodsOf"/>).
    /// </summary>
    public static bool TryRoleGoods(string role, out Goods goods)
    {
        goods = Goods.None;
        if (string.IsNullOrWhiteSpace(role)) return false;
        string key = QuestTokenDetector.NormalizeForMatch(role);
        foreach (string word in BuyAllWords)
            if (key.Contains(word)) { goods = Goods.All; return true; }
        if (NPCWorkplaces.IsHunterRole(role)) goods |= Goods.Meat | Goods.Hides | Goods.Trophies;
        if (NPCWorkplaces.IsFisherRole(role)) goods |= Goods.Fish;
        if (NPCWorkplaces.IsHerbalist(role) || NPCWorkplaces.IsHealer(role)) goods |= Goods.Herbs;
        if (goods != Goods.None) return true;
        foreach (var (word, g) in TradeWords)
            if (key.Contains(word)) { goods = g; return true; }
        foreach (string word in MerchantWords)
            if (key.Contains(word)) { goods = Goods.All; return true; }
        return false;
    }

    /// <summary>What kind of good <paramref name="itemId"/> is, for a buyer (None: no shop buys it).</summary>
    public static Goods Category(string itemId)
    {
        if (!ShopGoods.TrySale(itemId, out ShopGoods.Sale sale)) return Goods.None;
        if (!sale.toStore) return Goods.Trophies;
        switch (sale.resource)
        {
            case HamletResource.Hides: return Goods.Hides;
            case HamletResource.Herbs: return Goods.Herbs;
            case HamletResource.Firewood: return Goods.Wood;
            case HamletResource.Food:
                if (FishCatalog.TrySale(itemId, out _, out _)) return Goods.Fish;
                ConsumableDefinition c = ConsumableCatalog.Get(itemId);
                return c != null && c.isPrefix ? Goods.Meat : Goods.OtherFood;
            default: return Goods.None;
        }
    }

    /// <summary>
    /// What the NPC of <paramref name="shop"/> buys: its trade's goods, shop or no shop; everything for a travelling
    /// merchant, a general merchant or a steward. A shop keeper of an unknown trade: a general merchant (everything).
    /// </summary>
    public static Goods GoodsOf(Shop shop)
    {
        if (shop == null) return Goods.None;
        if (shop.GetComponent<TravellingMerchant>() != null) return Goods.All;
        NPC npc = shop.GetComponent<NPC>();
        if (npc != null && TryRoleGoods(npc.npcRole, out Goods goods)) return goods;
        return shop.HasCatalog ? Goods.All : Goods.None;
    }

    /// <summary>True if the NPC of <paramref name="shop"/> buys from the traveller at all (a trade, and a hamlet behind it).</summary>
    public static bool Buys(Shop shop)
    {
        return shop != null && GoodsOf(shop) != Goods.None && ShopStock.StoreOf(shop) != null;
    }

    /// <summary>False with a French refusal if this NPC does not buy <paramref name="itemId"/> (not its trade).</summary>
    public static bool Wants(Shop shop, string itemId, out string refusal)
    {
        refusal = null;
        Goods mine = GoodsOf(shop);
        if (mine == Goods.All) return true;   // a general merchant: every good ShopGoods.TrySale accepts
        Goods kind = Category(itemId);
        if (kind != Goods.None && (mine & kind) != 0) return true;
        refusal = mine == Goods.None ? "Je n'achète rien." : "Je n'achète pas ça : seulement " + Label(mine) + ".";
        return false;
    }

    /// <summary>« la viande, les peaux et les trophées de chasse ».</summary>
    public static string Label(Goods goods)
    {
        if (goods == Goods.All) return "la viande, le poisson, les peaux, les trophées, les herbes, le bois et les vivres";
        var parts = new List<string>();
        if ((goods & Goods.Meat) != 0) parts.Add("la viande");
        if ((goods & Goods.Fish) != 0) parts.Add("le poisson");
        if ((goods & Goods.Hides) != 0) parts.Add("les peaux");
        if ((goods & Goods.Trophies) != 0) parts.Add("les trophées de chasse (griffes, dents, cornes)");
        if ((goods & Goods.Herbs) != 0) parts.Add("les herbes");
        if ((goods & Goods.Wood) != 0) parts.Add("le bois");
        if ((goods & Goods.OtherFood) != 0) parts.Add("les vivres");
        if (parts.Count == 0) return "rien";
        if (parts.Count == 1) return parts[0];
        return string.Join(", ", parts.GetRange(0, parts.Count - 1)) + " et " + parts[parts.Count - 1];
    }

    /// <summary>One line of what the traveller could sell here now.</summary>
    public struct Offer
    {
        public string itemId;
        public int held;
        public int price;
    }

    /// <summary>What <paramref name="inventory"/> holds that <paramref name="shop"/> buys today (price ≥ 0; quest items excluded).</summary>
    public static List<Offer> Offers(Shop shop, PlayerInventory inventory)
    {
        var held = new Dictionary<string, int>();
        if (shop != null && inventory != null)
            foreach (InventoryItem it in inventory.GetAllItems())
            {
                if (it == null || it.quantity <= 0 || !string.IsNullOrEmpty(it.questId)) continue;
                held.TryGetValue(it.itemName, out int q);
                held[it.itemName] = q + it.quantity;
            }
        var offers = new List<Offer>();
        foreach (KeyValuePair<string, int> kv in held)
        {
            if (!ShopGoods.IsSellable(kv.Key)) continue;
            int price = ShopStock.SellPrice(shop, kv.Key, out _);
            if (price >= 0) offers.Add(new Offer { itemId = kv.Key, held = kv.Value, price = price });
        }
        return offers;
    }

    /// <summary>
    /// Chat-prompt block of a buyer (empty if this NPC buys nothing): what it buys, what the traveller carries
    /// that it would buy today (snapshot at the start of the talk), and how to answer an offer to sell: say yes
    /// and let the game open the sale panel, or say honestly that there is nothing it buys. Never « apportez-les ».
    /// </summary>
    public static string PromptBlock(Shop shop, PlayerInventory inventory)
    {
        if (!Buys(shop)) return string.Empty;
        List<Offer> offers = Offers(shop, inventory);
        Goods mine = GoodsOf(shop);
        var sb = new StringBuilder("\n\nRACHAT AU VOYAGEUR — vous rachetez, pour le hameau : ")
            .Append(Label(mine)).Append(". Rien d'autre.\n");
        if (mine == Goods.All)
            sb.Append("Vous rachetez toutes les marchandises du hameau, comme un marchand ou un intendant.\n");
        else
            sb.Append("Vous ne rachetez que ce qui sert à votre métier, même si vous tenez boutique : le reste, refusez-le " +
                      "poliment avec vos mots et, s'il insiste, renvoyez-le vers un marchand, l'intendant ou le métier qui " +
                      "en a l'usage (le chasseur pour la viande, l'herboriste pour les herbes...).\n");
        if (offers.Count == 0)
            sb.Append("Le voyageur ne porte RIEN que vous rachetiez aujourd'hui. S'il propose de vous vendre quelque chose, " +
                      "dites-le-lui franchement avec vos mots (ce que vous rachetez, et qu'il n'en a pas sur lui).\n");
        else
        {
            sb.Append("Ce que le voyageur porte et que vous lui rachèteriez aujourd'hui (prix pour une pièce) : ");
            int shown = Math.Min(offers.Count, 8);
            for (int i = 0; i < shown; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(ConsumableCatalog.DisplayName(offers[i].itemId)).Append(" ×").Append(offers[i].held)
                  .Append(" (").Append(offers[i].price).Append(" cr)");
            }
            sb.Append(".\nS'il propose de vous vendre ses marchandises : acceptez et invitez-le à vous les montrer ; le panneau " +
                      "de vente s'ouvre de lui-même après votre réplique. Il est DÉJÀ devant vous : ne lui dites JAMAIS de " +
                      "revenir plus tard ni de « les apporter ici ». Prix : seulement ceux écrits ici, en chiffres, ou aucun.\n");
        }
        sb.Append("Ne parlez pas de rachat de vous-même dans votre salutation.");
        return sb.ToString();
    }
}
