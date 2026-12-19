using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// « Where and how » of a recipe's station, for the craft details (F7 BUG-20261218-105102: « on me dit d'aller
/// au feu mais pas plus d'info »). Lines in French, for a position (the player who crafts, ADR 0003):
///   - Fire: near a burning fire (<see cref="CampfireCooking.Radius"/>): a hamlet's fire or the traveller's own
///     campfire; the nearest fire, its hamlet, distance and direction, and why it does not count when it is out;
///     the « Feu de camp » recipe as the other way.
///   - Forge: the nearest metal worker (rétameur), his hamlet, distance and direction.
///   - Hide rack: the nearest hamlet hide rack, distance and direction.
/// Empty for a hand recipe.
/// </summary>
public static class CraftStationHints
{
    const float FireCacheSeconds = 2f;
    static readonly List<Campfire> fires = new List<Campfire>();
    static float fireScanUntil = -1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { fires.Clear(); fireScanUntil = -1f; }

    /// <summary>The hint lines for <paramref name="r"/> seen from <paramref name="position"/> (none for a hand recipe).</summary>
    public static List<string> Describe(CraftRecipe r, Vector3 position)
    {
        var lines = new List<string>();
        if (r == null || r.station == CraftStation.Hand) return lines;
        bool near = CraftStations.TryFind(r, position, out CraftStationInfo here);

        switch (r.station)
        {
            case CraftStation.Fire:
                if (near) { lines.Add("À portée : " + here.label + "."); break; }
                lines.Add($"Près d'un feu allumé (à moins de {CampfireCooking.Radius:0} m) : le feu d'un hameau, ou votre propre feu de camp.");
                Campfire fire = NearestFire(position, out float fireDistance);
                if (fire != null) lines.Add("Le plus proche : " + FireName(fire) + ", " + Where(position, fire.transform.position) + FireState(fire) + ".");
                lines.Add("Ou faites le vôtre : recette « Feu de camp », à la main (un fagot de bois, silex et amadou).");
                break;

            case CraftStation.Workbench when r.workbench == CraftWorkbench.Forge:
                if (near) { lines.Add("À portée : " + here.label + "."); break; }
                lines.Add($"À la forge d'un hameau, le rétameur à côté de vous (à moins de {CraftStations.ArtisanRadius:0} m).");
                NPC smith = CraftStations.NearestSmithAnywhere(position);
                if (smith != null)
                    lines.Add("Le plus proche : " + TextFormatter.FormatName(smith.npcName) + " (" + smith.npcRole + ")" +
                              HamletPart(smith.transform.position) + ", " + Where(position, smith.transform.position) + ".");
                else lines.Add("Aucun rétameur connu dans la colonie.");
                break;

            case CraftStation.Workbench:
                if (near) { lines.Add("À portée : " + here.label + "."); break; }
                lines.Add($"Près d'un séchoir à peaux de hameau (à moins de {CraftStations.RackRadius:0} m).");
                if (CraftStations.NearestRackAnywhere(position, out Vector3 rack))
                    lines.Add("Le plus proche" + HamletPart(rack) + ", " + Where(position, rack) + ".");
                break;
        }
        return lines;
    }

    static Campfire NearestFire(Vector3 position, out float distance)
    {
        if (Time.unscaledTime >= fireScanUntil)
        {
            fireScanUntil = Time.unscaledTime + FireCacheSeconds;
            fires.Clear();
            fires.AddRange(Object.FindObjectsByType<Campfire>(FindObjectsSortMode.None));
        }
        Campfire best = null;
        float bestSq = float.MaxValue;
        foreach (Campfire f in fires)
        {
            if (f == null || !f.isActiveAndEnabled) continue;
            Vector3 d = f.transform.position - position;
            d.y = 0f;
            if (d.sqrMagnitude < bestSq) { bestSq = d.sqrMagnitude; best = f; }
        }
        distance = best != null ? Mathf.Sqrt(bestSq) : 0f;
        return best;
    }

    static string FireName(Campfire fire)
    {
        if (PlayerCampfires.IsPlayerFire(fire)) return "votre feu de camp";
        NPCHamlet h = CampfireCooking.HamletOf(fire);
        string hamlet = h != null ? HamletLabel.Of(h.ZoneId) : null;
        return !string.IsNullOrEmpty(hamlet) ? "le feu du hameau « " + hamlet + " »" : "un feu";
    }

    /// <summary>« (éteint faute de bois : un fagot le ranime) » when the fire does not count now, else empty.</summary>
    static string FireState(Campfire fire)
    {
        switch (CampfireCooking.StateOf(fire))
        {
            case CampfireCooking.FireState.OutNoWood: return " (éteint faute de bois : posez-y un fagot pour le ranimer)";
            case CampfireCooking.FireState.OutCovered: return " (couvert pour l'instant par les villageois)";
            case CampfireCooking.FireState.PlayerFireOut: return " (éteint : un fagot le ranime)";
            default: return "";
        }
    }

    /// <summary>« , au hameau « Le Poste de garde » » for a point of a hamlet, else empty.</summary>
    static string HamletPart(Vector3 point)
    {
        NPCHamlet h = NPCHamlet.Nearest(point);
        if (h == null || string.IsNullOrEmpty(h.ZoneId)) return "";
        string name = HamletLabel.Of(h.ZoneId);
        return string.IsNullOrEmpty(name) ? "" : ", au hameau « " + name + " »";
    }

    /// <summary>« à 42 m au nord-est », « à 1,3 km à l'ouest », « ici même ».</summary>
    public static string Where(Vector3 from, Vector3 to)
    {
        Vector3 d = to - from;
        d.y = 0f;
        float m = d.magnitude;
        if (m < 2f) return "ici même";
        string dist = m >= 1000f
            ? (m / 1000f).ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("fr-FR")) + " km"
            : Mathf.RoundToInt(m) + " m";
        return "à " + dist + " " + Direction(d);
    }

    /// <summary>« au nord », « au nord-est »... (+z is north, the compass's).</summary>
    static string Direction(Vector3 d)
    {
        float angle = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;   // 0 = north, 90 = east
        if (angle < 0f) angle += 360f;
        int sector = Mathf.RoundToInt(angle / 45f) % 8;
        switch (sector)
        {
            case 0: return "au nord";
            case 1: return "au nord-est";
            case 2: return "à l'est";
            case 3: return "au sud-est";
            case 4: return "au sud";
            case 5: return "au sud-ouest";
            case 6: return "à l'ouest";
            default: return "au nord-ouest";
        }
    }
}
