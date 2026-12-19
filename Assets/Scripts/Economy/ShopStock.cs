using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Quantities on the shelves of each shop (Lot 4 of the NPC plan, SPEC_survie §1.11), keyed by the
/// shop owner's name. The AI catalogues (<see cref="Shop.catalog"/>) keep choosing WHAT is sold;
/// this class says HOW MANY are left and at what price:
///   - restock once per game day, caught up lazily (at most <see cref="MaxCatchUpDays"/> days) when
///     the shop is looked at, so a time skip needs nothing more;
///   - goods made of a hamlet resource (<see cref="ShopGoods"/>) are DRAWN from the shop's hamlet
///     stores: a hamlet without hides sells no leather; never below the hamlet's own needs (food:
///     <see cref="FoodReserveDays"/> days of meals; others: <see cref="ResourceFloorLevel"/>);
///   - tools, ammunition, water and trinkets have a small fixed restock; services never run out;
///   - prices follow the store level (<see cref="ShopPricing"/>);
///   - the player sells meat, hides, wood and herbs (they go into the hamlet stores) and trophies,
///     at the value table of <see cref="ShopGoods.TrySale"/>.
/// A shop's hamlet: the owner's home hamlet, else the hamlet it stands in (a travelling merchant
/// at a halt); none on the road: hamlet goods then restock like trinkets and nothing is bought.
/// </summary>
public static class ShopStock
{
    public const int MaxCatchUpDays = 3;
    public const float FoodReserveDays = 2f;
    public const float MealsPerVillagerPerDay = 3f;
    public const float ResourceFloorLevel = 0.2f;
    /// <summary>Herb articles a shop keeps stocked; more show « Épuisé » (outside an herbalist's hamlet). None in a hamlet without herb trade.</summary>
    public const int MaxHerbArticles = 2;
    const int MinVillagers = 2;
    /// <summary>A shop not tied to a home stands in the hamlet whose gathering point is this close.</summary>
    const float StandingHamletRadius = 120f;
    public const string SellSource = "vente : voyageur";
    const string RestockSourcePrefix = "boutique : ";

    public class Shelf
    {
        public string owner;
        public int day = -1;
        public readonly Dictionary<string, int> quantities = new Dictionary<string, int>();
    }

    static readonly Dictionary<string, Shelf> shelves = new Dictionary<string, Shelf>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { shelves.Clear(); catalogueIds.Clear(); catalogueFrame = -1; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Subscribe()
    {
        // The world goes away: its shelves too (a new game starts full, a load replaces them).
        SceneManager.sceneUnloaded -= OnSceneUnloaded;
        SceneManager.sceneUnloaded += OnSceneUnloaded;
    }

    static void OnSceneUnloaded(Scene scene)
    {
        if (NPCHamlet.All.Count == 0) shelves.Clear();
    }

    public static IEnumerable<Shelf> All => shelves.Values;

    static bool DebugOn => GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC);
    static int Today => GameClock.Instance != null ? GameClock.Instance.Day : 1;

    // ───────────────────────── Shelf ─────────────────────────

    public static string OwnerOf(Shop shop)
    {
        if (shop == null) return null;
        NPC npc = shop.GetComponent<NPC>();
        return npc != null && !string.IsNullOrEmpty(npc.npcName) ? npc.npcName : shop.name;
    }

    /// <summary>The shelf of <paramref name="shop"/>, restocked up to today.</summary>
    public static Shelf ShelfOf(Shop shop)
    {
        string owner = OwnerOf(shop);
        if (owner == null) return null;
        if (!shelves.TryGetValue(owner, out Shelf shelf)) shelves[owner] = shelf = new Shelf { owner = owner };
        CatchUp(shop, shelf);
        return shelf;
    }

    /// <summary>The hamlet stores a shop sells from and buys into, or null (on the road, isolated).</summary>
    public static HamletStores StoreOf(Shop shop)
    {
        if (shop == null) return null;
        HamletStores home = HamletStores.ForNpc(shop.gameObject);
        if (home != null) return home;
        NPCHamlet h = NPCHamlet.Nearest(shop.transform.position);
        return h != null && WorldRouteGraph.FlatDistance(h.GatheringPoint, shop.transform.position) <= StandingHamletRadius
            ? HamletStores.ForHamlet(h) : null;
    }

    static void CatchUp(Shop shop, Shelf shelf)
    {
        int today = Today;
        if (shelf.day < 0)
        {
            shelf.day = today;
            Restock(shop, shelf, 1, firstFill: true);
            return;
        }
        int days = Mathf.Min(MaxCatchUpDays, today - shelf.day);
        if (days <= 0) { AddNewItems(shop, shelf); return; }
        shelf.day = today;
        Restock(shop, shelf, days, firstFill: false);
    }

    /// <summary>Restocks <paramref name="days"/> days at once (console, catch-up).</summary>
    public static void ForceRestock(Shop shop, int days)
    {
        Shelf shelf = ShelfOf(shop);
        if (shelf != null) Restock(shop, shelf, Mathf.Max(1, days), firstFill: false);
    }

    /// <summary>An item the catalogue gained since the last restock (AI generation, coverage): stocked now.</summary>
    static void AddNewItems(Shop shop, Shelf shelf)
    {
        if (shop.catalog == null) return;
        foreach (ShopItem item in shop.catalog)
            if (item != null && !shelf.quantities.ContainsKey(item.itemName)) { Restock(shop, shelf, 1, firstFill: true); return; }
    }

    static void Restock(Shop shop, Shelf shelf, int days, bool firstFill)
    {
        if (shop.catalog == null) return;
        HamletStores store = StoreOf(shop);
        HerbSupply(store, out bool herbGatherers, out bool herbalistHamlet);
        int herbArticles = 0;
        foreach (ShopItem item in shop.catalog)
        {
            if (item == null || string.IsNullOrEmpty(item.itemName)) continue;
            bool known = shelf.quantities.TryGetValue(item.itemName, out int qty);
            ShopGoods.Good good = ShopGoods.Classify(item.itemName);
            // Herbs are few: no herb trade at home, no herbs drawn (they would sit the hamlet at its floor);
            // past MaxHerbArticles the extra herb articles stay sold out (the herbalist's hamlet excepted).
            bool herb = good.kind == ShopGoodKind.Hamlet && good.resource == HamletResource.Herbs;
            bool herbCapped = herb && (!herbGatherers || (++herbArticles > MaxHerbArticles && !herbalistHamlet));
            if (firstFill && known) continue;
            if (good.kind == ShopGoodKind.Service) { shelf.quantities[item.itemName] = 0; continue; }

            bool fromStore = good.kind == ShopGoodKind.Hamlet && store != null;
            ShopGoods.Good restockAs = good;
            if (good.kind == ShopGoodKind.Hamlet && store == null) restockAs.kind = ShopGoodKind.Other;
            int max = herbCapped ? 0 : ShopGoods.MaxOnShelf(restockAs);
            int want = Mathf.Min(max - qty, ShopGoods.RestockPerDay(restockAs) * days);
            if (firstFill && !fromStore) want = max - qty;   // a new shop opens with full fixed goods
            // ...but only half a shelf of hamlet goods: opening every shop must not empty the stores.
            if (firstFill && fromStore) want = Mathf.Min(want, Mathf.Max(1, max / 2) - qty);

            int added = 0;
            for (int i = 0; i < want; i++)
            {
                if (fromStore && !Draw(store, good.resource, good.units, RestockSourcePrefix + shelf.owner)) break;
                added++;
            }
            shelf.quantities[item.itemName] = qty + added;
        }
        if (DebugOn) Debug.Log($"[Shop] {shelf.owner} : réassort ({days} j) -> {Describe(shop)}");
    }

    /// <summary>
    /// Who brings herbs to the hamlet of <paramref name="store"/>: a herb trade (<paramref name="gatherers"/>,
    /// else its shops draw no herbs) and an herbalist proper (<paramref name="herbalist"/>: every herb article stocked).
    /// </summary>
    static void HerbSupply(HamletStores store, out bool gatherers, out bool herbalist)
    {
        gatherers = herbalist = false;
        if (store == null) return;
        foreach (NPCRoutine r in NPCRoutine.Active)
        {
            if (r == null || r.HamletZoneId != store.ZoneId || !r.HerbFocus) continue;
            gatherers = true;
            NPC npc = r.GetComponent<NPC>();
            if (npc != null && NPCWorkplaces.IsHerbalist(npc.npcRole)) { herbalist = true; return; }
        }
    }

    /// <summary>Takes <paramref name="units"/> from the store unless that would eat into the hamlet's own needs.</summary>
    static bool Draw(HamletStores store, HamletResource res, int units, string source)
    {
        if (store.Amount(res) - units < Floor(store, res)) return false;
        return store.TryTake(res, units, source);
    }

    /// <summary>What a hamlet keeps for itself: 2 days of meals for its villagers (food), a fifth of the capacity otherwise.</summary>
    public static int Floor(HamletStores store, HamletResource res)
    {
        if (res == HamletResource.Food)
        {
            // Live residents (the keeper's count lags at scene start); never fewer than a couple.
            int villagers = Mathf.Max(MinVillagers, Mathf.Max(HamletStoresKeeper.Villagers(store.ZoneId), HamletLabel.Residents(store.ZoneId).Count));
            return Mathf.CeilToInt(villagers * MealsPerVillagerPerDay * FoodReserveDays / HamletTrade.MealsPerPortion);
        }
        return Mathf.CeilToInt(store.Capacity(res) * ResourceFloorLevel);
    }

    // ───────────────────────── Buying (the player buys) ─────────────────────────

    /// <summary>Items left (int.MaxValue for a service).</summary>
    public static int Quantity(Shop shop, string itemId)
    {
        if (ShopGoods.Classify(itemId).kind == ShopGoodKind.Service) return int.MaxValue;
        Shelf shelf = ShelfOf(shop);
        return shelf != null && shelf.quantities.TryGetValue(itemId, out int q) ? q : 0;
    }

    /// <summary>
    /// Price of <paramref name="item"/> today. Hamlet goods: the catalogue price clamped to the range of
    /// its resource (<see cref="ShopPricing.ClampCatalogue"/>), × the scarcity at the shop's hamlet.
    /// Tools, relics, ammunition, trinkets: the catalogue price.
    /// </summary>
    public static int BuyPrice(Shop shop, ShopItem item)
    {
        HamletStores store = StoreOf(shop);
        int price = item.price;
        ShopGoods.Good good = ShopGoods.Classify(item.itemName);
        if (good.kind == ShopGoodKind.Hamlet)
        {
            price = ShopPricing.ClampCatalogue(item.price, good.resource, good.units);
            if (store != null) price = ShopPricing.BuyPrice(price, store.Level01(good.resource));
        }
        // The traveller's standing in the shop's hamlet (SPEC_reputation): a little dearer or cheaper.
        if (store == null || price <= 0) return price;
        return ShopPricing.WithStanding(price, ReputationSources.BuyFactor(ReputationSources.TierAt(store)));
    }

    /// <summary>One item leaves the shelf (false: sold out). Services always succeed.</summary>
    public static bool TryBuy(Shop shop, string itemId)
    {
        if (ShopGoods.Classify(itemId).kind == ShopGoodKind.Service) return true;
        Shelf shelf = ShelfOf(shop);
        if (shelf == null || !shelf.quantities.TryGetValue(itemId, out int q) || q <= 0) return false;
        shelf.quantities[itemId] = q - 1;
        return true;
    }

    // ───────────────────────── Selling (the player sells) ─────────────────────────

    /// <summary>
    /// What the shop pays for one <paramref name="itemId"/>, or -1 with a French reason
    /// (not something it buys, no hamlet behind it, stores full).
    /// </summary>
    public static int SellPrice(Shop shop, string itemId, out string refusal)
    {
        refusal = null;
        if (!ShopGoods.TrySale(itemId, out ShopGoods.Sale sale)) { refusal = "Je n'achète pas ça."; return -1; }
        if (!ShopBuyers.Wants(shop, itemId, out refusal)) return -1;   // an NPC without a shop buys its trade's goods only
        HamletStores store = StoreOf(shop);
        if (store == null) { refusal = "Je n'achète rien sur la route."; return -1; }
        float standing = ReputationSources.SellFactor(ReputationSources.TierAt(store));
        if (!sale.toStore) return Affordable(store, ShopPricing.WithStanding(ShopPricing.SellPrice(sale.value, 0.5f), standing), out refusal);   // a trophy: no store, no scarcity
        HamletResource res = sale.resource;
        if (store.Amount(res) + sale.units > store.Capacity(res)) { refusal = $"Nos réserves de {HamletStores.Label(res)} sont pleines."; return -1; }
        int price = ShopPricing.WithStanding(ShopPricing.SellPrice(sale.value, store.Level01(res)), standing);
        // No buy-and-sell-back loop in one hamlet (BACKLOG: le fagot à 5 cr): what a shop of this hamlet pays for
        // goods stays below the lowest price any shop of it could ask for them, at the same store level and standing.
        ShopGoods.Good good = ShopGoods.Classify(itemId);
        if (good.kind == ShopGoodKind.Hamlet && good.resource == res)
        {
            int lowestAsk = ShopPricing.WithStanding(
                ShopPricing.BuyPrice(ShopPricing.UnitBuyMin(res) * Mathf.Max(1, good.units), store.Level01(res)),
                ReputationSources.BuyFactor(ReputationSources.TierAt(store)));
            price = Mathf.Max(1, Mathf.Min(price, lowestAsk - 1));
        }
        return Affordable(store, price, out refusal);
    }

    /// <summary><paramref name="price"/> if the hamlet's cash box can pay it (<see cref="HamletPurse"/>), else -1 with the reason.</summary>
    static int Affordable(HamletStores store, int price, out string refusal)
    {
        refusal = null;
        if (HamletPurse.CanPay(store, price)) return price;
        refusal = $"Plus assez en caisse : il reste {HamletPurse.Credits(store)} cr au hameau. Revenez demain.";
        return -1;
    }

    /// <summary>The player sells one <paramref name="itemId"/>: the goods go into the hamlet stores. Returns the price paid, or -1.</summary>
    public static int Sell(Shop shop, string itemId, out string refusal)
    {
        int price = SellPrice(shop, itemId, out refusal);
        if (price < 0) return -1;
        ShopGoods.TrySale(itemId, out ShopGoods.Sale sale);
        HamletStores store = StoreOf(shop);
        if (!sale.toStore)
        {
            if (!HamletPurse.TryPay(store, price)) { refusal = "Plus assez en caisse."; return -1; }
            if (DebugOn) Debug.Log($"[Shop] {OwnerOf(shop)} achète {itemId} au voyageur : {price} cr (trophée)");
            return price;
        }
        HamletResource res = sale.resource;
        float levelBefore = store.Level01(res);
        // A fraction of a unit (a branch) may add no whole unit yet: it waits in the store's pending part.
        if (store.Add(res, sale.units, SellSource) <= 0 && sale.units >= 1f) { refusal = $"Nos réserves de {HamletStores.Label(res)} sont pleines."; return -1; }
        HamletPurse.TryPay(store, price);   // checked by SellPrice
        if (DebugOn) Debug.Log($"[Shop] {OwnerOf(shop)} achète {itemId} au voyageur : {price} cr ({store.DisplayName} +{sale.units} {HamletStores.Label(res)})");
        ReputationSources.OnSold(store, res, sale.units, levelBefore, OwnerOf(shop));
        return price;
    }

    // ───────────────────────── Giving (SPEC_reputation) ─────────────────────────

    public const string GiftSource = "don du voyageur";

    /// <summary>
    /// Can <paramref name="itemId"/> be given to the shop's hamlet? Only goods that go into a store
    /// (not trophies), with room left. False with a French reason.
    /// </summary>
    public static bool CanGive(Shop shop, string itemId, out string refusal)
    {
        refusal = null;
        if (!ShopGoods.TrySale(itemId, out ShopGoods.Sale sale) || !sale.toStore) { refusal = "Le hameau n'en a pas l'usage."; return false; }
        HamletStores store = StoreOf(shop);
        if (store == null) { refusal = "Il n'y a pas de hameau ici à qui le donner."; return false; }
        if (store.Amount(sale.resource) + sale.units > store.Capacity(sale.resource))
        { refusal = $"Les réserves de {HamletStores.Label(sale.resource)} sont pleines."; return false; }
        return true;
    }

    /// <summary>The traveller gives one <paramref name="itemId"/> to the hamlet (no payment). False with a reason.</summary>
    public static bool Give(Shop shop, string itemId, out string refusal)
    {
        if (!CanGive(shop, itemId, out refusal)) return false;
        ShopGoods.TrySale(itemId, out ShopGoods.Sale sale);
        HamletStores store = StoreOf(shop);
        HamletResource res = sale.resource;
        float levelBefore = store.Level01(res);
        if (store.Add(res, sale.units, GiftSource) <= 0 && sale.units >= 1f)
        { refusal = $"Les réserves de {HamletStores.Label(res)} sont pleines."; return false; }
        if (DebugOn) Debug.Log($"[Shop] Le voyageur donne {itemId} à {store.DisplayName} (+{sale.units} {HamletStores.Label(res)})");
        ReputationSources.OnGiven(store, res, sale.units, levelBefore, OwnerOf(shop));
        return true;
    }

    static readonly HashSet<string> catalogueIds = new HashSet<string>();
    static int catalogueFrame = -1;

    /// <summary>True if some shop has <paramref name="itemId"/> on its catalogue (cached for the frame).</summary>
    public static bool SoldByAnyShop(string itemId)
    {
        if (catalogueFrame != Time.frameCount)
        {
            catalogueFrame = Time.frameCount;
            catalogueIds.Clear();
            foreach (Shop s in Object.FindObjectsByType<Shop>(FindObjectsSortMode.None))
                if (s.catalog != null)
                    foreach (ShopItem item in s.catalog)
                        if (item != null && !string.IsNullOrEmpty(item.itemName)) catalogueIds.Add(item.itemName);
        }
        return catalogueIds.Contains(itemId);
    }

    // ───────────────────────── Text, save ─────────────────────────

    /// <summary>« provisions_de_route 4 (13 cr), fleche 30 (2 cr)... ».</summary>
    public static string Describe(Shop shop)
    {
        Shelf shelf = shelves.TryGetValue(OwnerOf(shop) ?? "", out Shelf s) ? s : null;
        if (shelf == null || shop.catalog == null) return "(vide)";
        var parts = new List<string>();
        foreach (ShopItem item in shop.catalog)
        {
            if (item == null) continue;
            bool service = ShopGoods.Classify(item.itemName).kind == ShopGoodKind.Service;
            int q = shelf.quantities.TryGetValue(item.itemName, out int v) ? v : 0;
            parts.Add($"{item.itemName} {(service ? "∞" : q.ToString())} ({BuyPrice(shop, item)} cr)");
        }
        return string.Join(", ", parts);
    }

    /// <summary>Replaces every shelf (load).</summary>
    public static void Restore(IEnumerable<Shelf> saved)
    {
        shelves.Clear();
        if (saved == null) return;
        foreach (Shelf s in saved)
        {
            if (s == null || string.IsNullOrEmpty(s.owner)) continue;
            MigrateIds(s);
            shelves[s.owner] = s;
        }
    }

    /// <summary>Renamed item ids on a saved shelf take their new id; retired ones (the rifle, cartridges) leave it (<see cref="ItemIdMigration"/>).</summary>
    static void MigrateIds(Shelf s)
    {
        List<string> old = null;
        foreach (string id in s.quantities.Keys)
            if (ItemIdMigration.Resolve(id) != id || ItemIdMigration.IsRetired(id)) (old ?? (old = new List<string>())).Add(id);
        if (old == null) return;
        foreach (string id in old)
        {
            int q = s.quantities[id];
            s.quantities.Remove(id);
            if (ItemIdMigration.IsRetired(id)) continue;
            string now = ItemIdMigration.Resolve(id);
            s.quantities[now] = (s.quantities.TryGetValue(now, out int had) ? had : 0) + q;
        }
    }
}
