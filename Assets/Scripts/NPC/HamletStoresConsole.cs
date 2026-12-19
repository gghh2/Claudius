using System;
using System.Collections.Generic;
using System.Text;

/// <summary>
/// F11 console command « hameaux » (DevConsole) on the hamlet stores:
///   hameaux                                   lists every store (amount / capacity, shortages)
///   hameaux set &lt;hameau|tous&gt; &lt;ressource&gt; &lt;pct&gt;  sets a level (0-100)
///   hameaux fill|empty &lt;hameau|tous&gt; [ressource]   fills / empties one resource or all
///   hameaux enclos [...]                      the pens: beasts, owners, hunger, fodder; purchase, keeper (DomesticPenConsole)
///   hameaux habitants [applique]              residents / target per hamlet, next trade; « applique » settles the missing now (HamletSettlers)
/// Hamlet: zone id or part of its name. Resource: vivres/food, bois/firewood, peaux/hides, herbes/herbs,
/// fourrage/foin/fodder (only in a hamlet with a pen).
/// </summary>
public static class HamletStoresConsole
{
    const string Source = "console";
    const string Usage = "Usage : hameaux | hameaux set <hameau|tous> <ressource> <pct> | hameaux fill|empty <hameau|tous> [ressource] | hameaux enclos [...] | hameaux habitants [applique]";

    public static string Run(string[] args)
    {
        if (HamletStoresKeeper.Instance == null) return "Pas de réserves de hameau dans cette scène";
        if (args.Length == 0) return List();
        if (args[0].Equals("enclos", StringComparison.OrdinalIgnoreCase)) return DomesticPenConsole.Run(args);
        if (args[0].Equals("habitants", StringComparison.OrdinalIgnoreCase))
            return HamletSettlers.Describe(args.Length > 1 && args[1].Equals("applique", StringComparison.OrdinalIgnoreCase));

        string verb = args[0].ToLowerInvariant();
        if (args.Length < 2) return Usage;
        List<HamletStores> stores = Find(args[1]);
        if (stores.Count == 0) return $"Hameau inconnu : {args[1]}";

        HamletResource? res = null;
        if (args.Length >= 3)
        {
            if (!TryParseResource(args[2], out HamletResource r)) return $"Ressource inconnue : {args[2]} (vivres, bois, peaux, herbes, fourrage)";
            res = r;
        }

        switch (verb)
        {
            case "set":
                if (res == null || args.Length < 4 || !float.TryParse(args[3], out float pct)) return Usage;
                foreach (HamletStores s in stores) s.SetLevel01(res.Value, pct / 100f, Source);
                break;
            case "fill":
            case "empty":
                float level = verb == "fill" ? 1f : 0f;
                foreach (HamletStores s in stores)
                    foreach (HamletResource r in HamletStores.Resources)
                        if (res == null || res.Value == r) s.SetLevel01(r, level, Source);
                break;
            default:
                return Usage;
        }
        return List(stores);
    }

    static string List() => List(new List<HamletStores>(HamletStores.All));

    static string List(List<HamletStores> stores)
    {
        if (stores.Count == 0) return "(aucune réserve)";
        stores.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.Ordinal));
        var sb = new StringBuilder();
        foreach (HamletStores s in stores)
        {
            sb.Append(s.DisplayName).Append(" :");
            foreach (HamletResource r in HamletStores.Resources)
                if (s.Capacity(r) > 0)   // fodder only where there is a pen
                    sb.Append(' ').Append(HamletStores.Label(r)).Append(' ').Append(s.Amount(r)).Append('/').Append(s.Capacity(r));
            string note = s.Describe();
            if (note != null) sb.Append(" (").Append(note).Append(')');
            sb.Append('\n');
        }
        return sb.ToString().TrimEnd('\n');
    }

    static List<HamletStores> Find(string key)
    {
        var found = new List<HamletStores>();
        bool all = key.Equals("tous", StringComparison.OrdinalIgnoreCase) || key.Equals("all", StringComparison.OrdinalIgnoreCase);
        foreach (HamletStores s in HamletStores.All)
            if (all || s.ZoneId.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0
                    || s.DisplayName.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0)
                found.Add(s);
        return found;
    }

    static bool TryParseResource(string word, out HamletResource res)
    {
        switch (word.ToLowerInvariant())
        {
            case "vivres": case "food": case "nourriture": res = HamletResource.Food; return true;
            case "bois": case "firewood": case "wood": res = HamletResource.Firewood; return true;
            case "peaux": case "hides": res = HamletResource.Hides; return true;
            case "herbes": case "herbs": res = HamletResource.Herbs; return true;
            case "fourrage": case "foin": case "fodder": case "hay": res = HamletResource.Fodder; return true;
            default: res = HamletResource.Food; return false;
        }
    }
}
