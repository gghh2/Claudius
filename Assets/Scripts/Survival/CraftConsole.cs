using System.Collections.Generic;
using System.Text;

/// <summary>
/// Console « craft » (Lot C2):
///   craft list        recipes, station, what is missing, and whether the station is near
///   craft &lt;id&gt;        makes the recipe at once, the station ignored (inputs still taken; « give » for them)
///   craft stations    stations near the player
///   craft gather      gather nodes loaded / emptied (Lot C1)
///   craft feux        the player's fires: hours left, or since they went out (removed after a day)
/// </summary>
public static class CraftConsole
{
    public static string Run(string[] a)
    {
        string sub = a.Length > 0 ? a[0].ToLowerInvariant() : "list";
        if (sub == "list") return List();
        if (sub == "stations") return Stations();
        if (sub == "feux") return PlayerCampfires.Describe();
        if (sub == "gather")
        {
            GatherNodes n = GatherNodes.Instance;
            return n == null ? "Aucun point de collecte chargé (Resources/World/GatherNodes absent ou vide)."
                             : $"{n.Count} points de collecte, {GatherNodes.EmptiedCount} vidés en attente de repousse ; herbes lumineuses {(MaterialCatalog.IsNight ? "visibles (nuit)" : "cachées (jour, 19 h - 6 h)")}.";
        }

        CraftRecipe r = CraftingCatalog.Get(sub);
        if (r == null) return $"Recette inconnue : {sub}. Recettes : {Ids()}";
        return CraftService.CraftNow(r, true, out string reason)
            ? $"Fabriqué : {r.displayName}."
            : $"<color=#ff6060>Impossible : {reason}</color>";
    }

    static string Ids()
    {
        var ids = new List<string>();
        foreach (CraftRecipe r in CraftService.Recipes) ids.Add(r.id);
        return string.Join(", ", ids);
    }

    static string List()
    {
        var sb = new StringBuilder();
        foreach (CraftRecipe r in CraftService.Recipes)
        {
            bool ok = CraftService.CanCraft(r, out string reason);
            sb.Append(ok ? "<color=#80ff80>OK</color> " : "-- ").Append(r.id).Append(" (").Append(CraftingCatalog.StationLabel(r)).Append(") : ");
            var parts = new List<string>();
            foreach (CraftNeed n in CraftService.Needs(r)) parts.Add($"{n.label} {n.have}/{n.need}");
            sb.Append(string.Join(", ", parts));
            if (!ok) sb.Append("  [").Append(reason).Append(']');
            sb.AppendLine();
        }
        return sb.ToString().TrimEnd();
    }

    static string Stations()
    {
        var parts = new List<string>();
        foreach (CraftStationInfo s in CraftService.NearbyStations()) parts.Add(s.label);
        return "Postes proches : " + string.Join(", ", parts);
    }
}
