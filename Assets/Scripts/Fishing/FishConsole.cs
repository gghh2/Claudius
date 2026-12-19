using System.Collections.Generic;
using System.Globalization;

/// <summary>
/// Console « peche » (SPEC_peche §7):
///   peche                         the waters: id, kind, area, depth, N / K per species, today's fishers
///   peche set &lt;eau|tous&gt; &lt;pct&gt;    sets the stocks (overfishing or plenty tests; the floor stays)
///   peche donne &lt;espece&gt; [n]      gives raw fish to the player (« tout »: one of each)
///   peche ici                     the water at the player, its quality now for the line and the spear
///   peche carte                   draws the waters (gizmos) in Play
///   peche hamecon                 the player's line: hook lost or not; « peche hamecon perdu » to test
///   peche pecheurs [applique]     the pontoon hamlets, their residents and the fisher candidate (HamletFishers);
///                                 « applique » gives each pontoon hamlet its fisher now
/// </summary>
public static class FishConsole
{
    public static string Run(string[] a)
    {
        string sub = a.Length > 0 ? a[0].ToLowerInvariant() : "";
        switch (sub)
        {
            case "":
            case "list": return FishStocks.Describe();
            case "carte": return FishStocks.ToggleMap() ? "Plans d'eau dessinés (gizmos : activez-les dans la vue Game)." : "Carte des plans d'eau masquée.";
            case "set": return Set(a);
            case "donne": return Give(a);
            case "ici": return Here();
            case "pecheurs":
            case "pecheur": return HamletFishers.Describe(a.Length > 1 && a[1] == "applique");
            case "hamecon":
                PlayerEquipment line = PlayerRegistry.LocalEquipment;
                if (line == null) return "Aucun joueur.";
                if (a.Length > 1 && a[1] == "perdu") line.HookLost = true;
                return line.HookLost ? "La ligne a perdu son hameçon (le prochain lancer en monte un, s'il y en a)." : "La ligne a son hameçon.";
            default:
                return "Usage : peche [list] | set <eau|tous> <pct> | donne <espece|tout> [n] | ici | carte | hamecon [perdu] | pecheurs [applique]";
        }
    }

    static string Set(string[] a)
    {
        if (a.Length < 3 || !float.TryParse(a[2].TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out float pct))
            return "Usage : peche set <eau|tous> <pct>";
        int n = FishStocks.SetShare(a[1], pct / 100f);
        return n > 0 ? $"{n} stocks mis à {pct:0} % (plancher {FishCatalog.FloorShare * 100f:0} %)." : $"Aucun plan d'eau « {a[1]} » (voir « peche »).";
    }

    static string Give(string[] a)
    {
        if (a.Length < 2) return "Usage : peche donne <espece|tout> [n]. Espèces : " + Ids();
        int count = a.Length > 2 && int.TryParse(a[2], out int c) ? System.Math.Max(1, c) : 1;
        PlayerInventory inv = PlayerRegistry.LocalInventory;
        if (inv == null) return "Pas d'inventaire.";
        var given = new List<string>();
        foreach (FishSpecies s in FishCatalog.Species)
        {
            if (a[1] != "tout" && a[1] != s.id) continue;
            inv.AddItem(s.RawId, count, "");
            given.Add($"{count} × {s.displayName}");
        }
        return given.Count > 0 ? "Donné : " + string.Join(", ", given) + "." : $"Espèce inconnue : {a[1]}. Espèces : {Ids()}";
    }

    static string Here()
    {
        PlayerControllerCC p = PlayerRegistry.Local;
        if (p == null) return "Pas de joueur.";
        FishWater w = FishWaters.Nearest(p.transform.position, 60f, out float d);
        if (w == null) return "Aucun plan d'eau à moins de 60 m.";
        float hour = GameClock.Instance != null ? GameClock.Instance.HourOfDay : 12f;
        return $"{w.id} ({w.label}) à {d:0} m : stock {FishStocks.WaterRatio(w) * 100f:0} %, qualité ligne {FishStocks.Quality(w, false, hour) * 100f:0} %, "
             + $"foëne {FishStocks.Quality(w, true, -1f) * 100f:0} % ; matériel : ligne {(Fishing.HasRod() ? "oui" : "non")}, "
             + $"foëne {(Fishing.HasFishSpear() ? "oui" : "non")} ; offre E : {(PlayerFishingAction.Offered ? "oui" : "non")}.";
    }

    static string Ids()
    {
        var ids = new List<string>();
        foreach (FishSpecies s in FishCatalog.Species) ids.Add(s.id);
        return string.Join(", ", ids) + ", tout";
    }
}
