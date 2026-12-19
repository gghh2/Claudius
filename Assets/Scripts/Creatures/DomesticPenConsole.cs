using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

/// <summary>
/// F11 console « hameaux enclos » (through HamletStoresConsole) on the pens (<see cref="DomesticPen"/>):
///   hameaux enclos                          each pen: hamlet, keeper, fodder, next birth, the beasts (age, health, hunger)
///   hameaux enclos faim &lt;0-1&gt;               sets the hunger of every beast (fodder tests: 0.8 then wait)
///   hameaux enclos palefrenier [applique]   the pen hamlets' residents and the keeper candidate (HamletPenKeepers)
///   hameaux enclos reappro                  the hamlet of every pen gets a beast now if it lacks grown ones
///                                           (DomesticPen.TryRestock, same request as the restock countdown)
///   hameaux enclos acheter                  the player buys a beast from the nearest pen's keeper (DomesticPen.TryBuyBeast,
///                                           same request as the dialogue: credits, regard, beast to spare)
/// </summary>
public static class DomesticPenConsole
{
    const string Usage = "Usage : hameaux enclos | enclos faim <0-1> | enclos palefrenier [applique] | enclos acheter | enclos reappro";

    /// <summary><paramref name="args"/>[0] is « enclos ».</summary>
    public static string Run(string[] args)
    {
        string sub = args.Length > 1 ? args[1].ToLowerInvariant() : "";
        switch (sub)
        {
            case "": return List();
            case "faim":
                if (args.Length < 3 || !float.TryParse(args[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float h)) return Usage;
                int n = 0;
                foreach (DomesticPen p in DomesticPen.All) if (p != null) n += p.SetHunger(h);
                return $"{n} bête(s) à la faim {h:0.##}.\n" + List();
            case "palefrenier":
            case "palefreniers":
                return HamletPenKeepers.Describe(args.Length > 2 && args[2] == "applique");
            case "acheter": return Buy();
            case "reappro": return Restock();
            default: return Usage;
        }
    }

    static string Buy()
    {
        GameObject buyer = PlayerRegistry.LocalVitals != null ? PlayerRegistry.LocalVitals.gameObject : null;
        if (buyer == null) return "Pas de joueur.";
        DomesticPen pen = null;
        float best = float.MaxValue;
        foreach (DomesticPen p in DomesticPen.All)
        {
            if (p == null) continue;
            float d = (p.Centre - buyer.transform.position).sqrMagnitude;
            if (d < best) { best = d; pen = p; }
        }
        if (pen == null) return "Aucun enclos (DomesticPen) dans la scène.";
        if (pen.Keeper == null) return $"Enclos {pen.Id} : pas de gardien (voir « hameaux enclos palefrenier applique »).";
        NPC seller = pen.Keeper.GetComponent<NPC>();
        int price = DomesticPen.BeastPrice(seller);
        bool ok = pen.TryBuyBeast(buyer, seller, out DomesticAnimal beast, out string note, out string toast);
        if (ok && NotificationManager.Instance != null) NotificationManager.Instance.ShowSuccess(toast);
        return ok ? $"Acheté : {beast.name} à {seller.npcName} pour {price} crédits." : $"Refusé ({pen.Id}, prix {price}, à vendre {pen.ForSale}) : {note ?? "?"}";
    }

    static string Restock()
    {
        var sb = new StringBuilder();
        foreach (DomesticPen p in DomesticPen.All)
        {
            if (p == null) continue;
            bool ok = p.TryRestock(out string note);
            sb.Append(p.Id).Append(ok ? " : " : " : rien (").Append(note).Append(ok ? "" : ")").Append('\n');
        }
        return sb.Length > 0 ? sb.Append(List()).ToString() : "Aucun enclos (DomesticPen) dans la scène.";
    }

    static string List()
    {
        var sb = new StringBuilder();
        var beasts = new List<DomesticAnimal>();
        foreach (DomesticPen pen in DomesticPen.All)
        {
            if (pen == null) continue;
            HamletStores store = pen.Stores;
            sb.Append("Enclos ").Append(pen.Id).Append(" — gardien : ").Append(pen.Keeper != null ? pen.Keeper.NpcName : "aucun")
              .Append(", foin ").Append(store != null ? store.Amount(HamletResource.Fodder) + "/" + store.Capacity(HamletResource.Fodder) : "?");
            float next = pen.NextBirthMinute;
            if (next >= 0f && GameClock.Instance != null)
                sb.Append(", naissance dans ").Append(((next - GameClock.Instance.TotalMinutes) / (24f * 60f)).ToString("0.0", CultureInfo.InvariantCulture)).Append(" j");
            else sb.Append(", pas de naissance en vue");
            float restock = pen.NextRestockMinute;
            if (restock >= 0f && GameClock.Instance != null)
                sb.Append(", nouvelle bête dans ").Append(((restock - GameClock.Instance.TotalMinutes) / (24f * 60f)).ToString("0.0", CultureInfo.InvariantCulture)).Append(" j");
            if (pen.DeadCount > 0) sb.Append(", morte(s) ").Append(pen.DeadCount);
            if (pen.Keeper != null) sb.Append(", à vendre ").Append(pen.ForSale).Append(" (").Append(DomesticPen.BeastPrice(pen.Keeper.GetComponent<NPC>())).Append(" cr)");
            sb.Append('\n');
            pen.Collect(beasts);
            foreach (DomesticAnimal a in beasts)
            {
                AnimalRecord r = a.Life.Record;
                sb.Append("  ").Append(a.name).Append(" [").Append(a.Slot).Append("] ")
                  .Append(a.Life.IsJuvenile ? "jeune" : "adulte").Append(", ").Append(r.ageDays.ToString("0", CultureInfo.InvariantCulture)).Append(" j")
                  .Append(", santé ").Append(r.health.ToString("0.00", CultureInfo.InvariantCulture))
                  .Append(", faim ").Append(r.hunger.ToString("0.00", CultureInfo.InvariantCulture))
                  .Append(a.IsLed ? ", menée par " + a.Brain.Leader.name : "")
                  .Append(a.IsOwned ? ", à " + a.OwnerId : "")
                  .Append('\n');
            }
        }
        return sb.Length > 0 ? sb.ToString().TrimEnd() : "Aucun enclos (DomesticPen) dans la scène.";
    }
}
