using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// The keeper sells a grown beast of the pen to the traveller (user decision of 2026-12-16: a purchase besides the
/// births). One world request, <see cref="TryBuyBeast"/>: it checks (the seller keeps this pen, his regard, a
/// grown and sound beast the hamlet can spare, the buyer's credits) then applies (credits paid, the beast is the
/// buyer's, it follows him). The host will call it for a client (ADR 0003).
/// What owning a beast means (DomesticAnimal.OwnerId, saved on the world side with its pen — the beast lives in
/// the world, the owner is a character id):
///   - it follows its owner when he leads it (E held by it, <see cref="PlayerBeasts"/>), carries for him in its own
///     baskets (<see cref="DomesticAnimal.PackCapacityKg"/>, DomesticAnimal.Pack.cs) and can be ridden;
///   - sent back (E held again), it goes home to its pen and lives there « en pension »: hay of the hamlet, the
///     keeper never takes it on his walks; what is left in its baskets stays there;
///   - it is no longer the hamlet's: not counted in the herd (births, capacity), never sold again, and its
///     owner hurting or killing it costs no regard.
/// Price: <see cref="BeastBasePrice"/> × the keeper's buy factor (<see cref="ReputationSources.BuyFactor"/>,
/// his own perceived regard); a keeper who distrusts the traveller (Méfiant) does not sell. The hamlet keeps
/// <see cref="MinAdultsForBirth"/> grown beasts of its own (its births): only the others are for sale.
/// Channel: the keeper's dialogue (NPCDialogueActions, VENDRE) and the console « hameaux enclos acheter ».
/// </summary>
public partial class DomesticPen
{
    /// <summary>A beast of burden with its pack gear (saddle, baskets): a little under the carrying belt (300).</summary>
    public const int BeastBasePrice = 250;
    /// <summary>A beast for sale is this sound at least (1 = unhurt).</summary>
    const float SaleMinHealth = 0.6f;
    const float OwnerCheckSeconds = 3f;

    float nextOwnerCheck;

    /// <summary>
    /// Id of <paramref name="player"/> as an owner. One player today: the same id as the world's other player jobs
    /// (<see cref="LumberConfig.PlayerOwner"/>); one id per character in co-op.
    /// </summary>
    public static string OwnerIdOf(GameObject player) => player != null ? LumberConfig.PlayerOwner : null;

    /// <summary>The pen <paramref name="npc"/> keeps (a keeper trade living in the pen's hamlet), or null.</summary>
    public static DomesticPen OfKeeper(NPC npc)
    {
        if (npc == null || !IsKeeperTrade(npc.npcRole)) return null;
        NPCRoutine routine = npc.GetComponent<NPCRoutine>();
        foreach (DomesticPen pen in pens)
        {
            if (pen == null) continue;
            if (pen.keeper != null && pen.keeper.gameObject == npc.gameObject) return pen;
            if (routine != null && routine.IsReady && routine.HamletZoneId == pen.hamletZoneId) return pen;
        }
        return null;
    }

    /// <summary>Beasts of every pen owned by <paramref name="ownerId"/>.</summary>
    public static List<DomesticAnimal> OwnedBy(string ownerId)
    {
        var list = new List<DomesticAnimal>();
        if (string.IsNullOrEmpty(ownerId)) return list;
        IReadOnlyList<DomesticAnimal> all = DomesticAnimal.All;
        for (int i = 0; i < all.Count; i++)
        {
            DomesticAnimal a = all[i];
            if (a != null && a.OwnedBy(ownerId) && a.Life != null && a.Life.IsBound && !a.Life.IsDead) list.Add(a);
        }
        return list;
    }

    /// <summary>What <paramref name="seller"/> asks for a beast (credits); -1 if he does not sell to the traveller (distrust).</summary>
    public static int BeastPrice(NPC seller)
    {
        if (seller == null) return -1;
        ReputationTier tier = HamletReputation.TierOf(HamletReputation.Perceived(seller.npcName));
        if (tier == ReputationTier.Wary) return -1;
        return ShopPricing.WithStanding(BeastBasePrice, ReputationSources.BuyFactor(tier));
    }

    /// <summary>Grown beasts the hamlet can spare (it keeps <see cref="MinAdultsForBirth"/> of its own).</summary>
    public int ForSale
    {
        get
        {
            Collect(beasts);
            int adults = 0;
            foreach (DomesticAnimal a in beasts)
                if (!a.IsOwned && !a.Life.IsJuvenile) adults++;
            return PickForSale() != null ? Mathf.Max(0, adults - MinAdultsForBirth) : 0;
        }
    }

    /// <summary>The soundest grown beast of the hamlet, one not out with the keeper first; null if none is sound.</summary>
    DomesticAnimal PickForSale()
    {
        Collect(beasts);
        DomesticAnimal best = null;
        float bestScore = float.MinValue;
        foreach (DomesticAnimal a in beasts)
        {
            if (a.IsOwned || a.Life.IsJuvenile || a.Life.Record.health < SaleMinHealth) continue;
            float score = a.Life.Record.health - (a.IsLed ? 1f : 0f);
            if (score > bestScore) { bestScore = score; best = a; }
        }
        return best;
    }

    /// <summary>
    /// Request: <paramref name="buyer"/> (a player) buys a beast of this pen from <paramref name="seller"/>. Checks then
    /// applies (credits, owner, the beast follows the buyer). <paramref name="npcNote"/>: French note for the seller's next
    /// reply; <paramref name="toast"/>: the buyer's notification (null when nothing was sold).
    /// </summary>
    public bool TryBuyBeast(GameObject buyer, NPC seller, out DomesticAnimal beast, out string npcNote, out string toast)
    {
        beast = null;
        npcNote = toast = null;
        string ownerId = OwnerIdOf(buyer);
        if (ownerId == null || seller == null || OfKeeper(seller) != this) return false;
        int price = BeastPrice(seller);
        if (price < 0)
        {
            npcNote = "Vous vous méfiez de ce voyageur : vous ne lui vendez aucune bête. Dites-le-lui simplement.";
            return false;
        }
        if (ForSale <= 0)
        {
            npcNote = "Vous n'avez finalement aucune bête de bât à vendre (le hameau garde ses bêtes adultes pour les petits, " +
                      "ou elles sont blessées) : dites-le au voyageur, la vente ne se fait pas.";
            return false;
        }
        PlayerWallet wallet = buyer.GetComponent<PlayerWallet>();
        if (wallet == null) wallet = PlayerRegistry.LocalWallet;
        if (wallet == null || wallet.Credits < price)
        {
            npcNote = $"Le voyageur n'a pas les {price} crédits que vous demandez pour une bête de bât : la vente ne se fait pas, dites-le-lui simplement.";
            return false;
        }
        beast = PickForSale();
        if (beast == null || !wallet.SpendCredits(price)) { beast = null; return false; }

        if (led == beast) Release();
        beast.SetOwner(ownerId);
        HamletReputation.MarkContact(hamletZoneId);
        PlayerBeasts owner = PlayerBeasts.Of(buyer);
        if (owner != null) owner.Lead(beast);
        npcNote = $"Vous venez de vendre au voyageur une bête de bât de l'enclos, bât compris, pour {price} crédits : elle est à lui et le suit. " +
                  "Quand il la renverra, elle vivra en pension à l'enclos, nourrie au foin du hameau. Ne lui proposez plus de bête aujourd'hui.";
        toast = $"Bête de bât achetée ({price} crédits) : elle vous suit. Ses paniers portent {DomesticAnimal.PackCapacityKg:0} kg : {GameInput.Label(GameAction.Inventory, "I")} près d'elle pour les charger. Maintenir {GameInput.Label(GameAction.Interact, "E")} : la renvoyer à l'enclos.";
        if (Log) Debug.Log($"[Domestic] {seller.npcName} vend {beast.name} ({Id}) à {ownerId} pour {price} crédits.");
        return true;
    }

    /// <summary>Chat-prompt line of the keeper (NPCActionPrompt): what he can sell, at what price, or why not.</summary>
    public string SaleLine(NPC seller, string buyerId)
    {
        var sb = new StringBuilder();
        int owned = OwnedBy(buyerId).Count;
        int price = BeastPrice(seller);
        if (price < 0) sb.Append("- vous vous méfiez de ce voyageur : vous ne lui vendez aucune bête de l'enclos ;\n");
        else if (ForSale <= 0)
            sb.Append("- vous n'avez aucune bête de bât à vendre en ce moment (le hameau garde ses bêtes adultes pour les petits) ;\n");
        else
            sb.Append("- vendre au voyageur, s'il le demande, une bête de bât adulte de l'enclos (").Append(ForSale)
              .Append(" à vendre), bât compris, pour ").Append(price).Append(" crédits : concluez clairement (« marché conclu, elle est à vous ») ; ")
              .Append("le jeu prend les crédits et la bête le suit ; renvoyée, elle vit en pension à l'enclos. Seulement à ce prix ;\n");
        if (owned > 0)
            sb.Append("- le voyageur possède déjà ").Append(owned == 1 ? "une bête" : owned + " bêtes").Append(" de bât de l'enclos, que vous soignez pour lui ;\n");
        return sb.ToString();
    }

    /// <summary>A player who owns a beast here has its leading component (after a load, before any purchase).</summary>
    void UpdateOwners()
    {
        if (Time.time < nextOwnerCheck) return;
        nextOwnerCheck = Time.time + OwnerCheckSeconds;
        Collect(beasts);
        foreach (DomesticAnimal a in beasts)
            if (a.IsOwned) { PlayerBeasts.EnsureLocal(); return; }
    }
}
