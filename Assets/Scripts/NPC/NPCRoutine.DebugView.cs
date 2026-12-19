using UnityEngine;

/// <summary>
/// Read-only view of the routine for the NPC debug overlay (<see cref="NPCDebugOverlay"/>):
/// a short French label of what the NPC is doing (« Corvée : abattage », « Va au marché »,
/// « Veillée au feu », « Part chasser »...). A state added later falls back to its name, so
/// this file never needs to follow every new state.
/// </summary>
public partial class NPCRoutine
{
    /// <summary>The NPC component (name, role).</summary>
    public NPC DebugNpc => npc;

    /// <summary>The current activity comes from a need (eating, drinking, napping): the interruption reason applies.</summary>
    public bool DebugNeedDriven
    {
        get
        {
            bool onTheWay = Current == State.Travel || Current == State.GoHome;
            Errand errand = onTheWay ? travelErrand : CurrentErrand;
            return napping || errand == Errand.Meal || errand == Errand.Drink;
        }
    }

    /// <summary>Short French label of the current activity (debug overlay).</summary>
    public string DebugActionLabel()
    {
        bool onTheWay = Current == State.Travel || Current == State.GoHome;
        Errand errand = onTheWay ? travelErrand : CurrentErrand;

        string watch = NightWatchLabel(); // NPCRoutine.NightWatch.cs
        if (watch != null) return watch;
        if (napping) return "Sieste";
        if (Time.time < needsBusyUntil) return errand == Errand.Drink ? "Boit" : "Mange";

        switch (Current)
        {
            case State.Sheltered: return "Dort chez soi";
            case State.Away: return "Chasse (absent" + ReturnTime() + ")";
            case State.Rest:
                if (inVigil) return "Veillée au feu";
                if (nightFlag)
                    return nightSpot == NightSpot.Gathering ? "Dort près du feu"
                         : nightSpot == NightSpot.Tent ? "Dort sous la tente des passants"
                         : nightSpot == NightSpot.Home ? "Chez soi (nuit)" : "Dort dehors";
                return "Se repose";
            case State.Chat: return "Discute" + Suffix(DoingLabel(errand));
            case State.Greet: return "Salue" + Suffix(DoingLabel(errand));
            case State.Travel:
            case State.GoHome:
                return walkingBackFromHunt && errand == Errand.Home ? "Rentre de la chasse" : GoingLabel(errand);
            case State.Idle:
            case State.Stroll:
            case State.Visit:
            case State.Linger:
            case State.Watch:
                return DoingLabel(errand);
            default:
                return Current.ToString() + Suffix(DoingLabel(errand));
        }
    }

    string GoingLabel(Errand errand)
    {
        switch (errand)
        {
            case Errand.Work: return "Va au travail" + Suffix(ZoneLabel(travelZone));
            case Errand.Market: return "Va au marché";
            case Errand.VisitFriend: return "Va voir " + NameOf(friend);
            case Errand.Chore: return "Va à sa corvée : " + ChoreName(choreKind) + ToolTabSuffix();
            case Errand.Meal: return "Va manger au feu";
            case Errand.Drink: return "Va boire";
            case Errand.Hunt: return "Part chasser";
            case Errand.Watch: return "Va voir : " + (watchedEvent != null ? watchedEvent.Label : "un événement");
            default: return Current == State.GoHome ? "Rentre pour la nuit" : "Rentre chez soi";
        }
    }

    string DoingLabel(Errand errand)
    {
        switch (errand)
        {
            case Errand.Work: return "Au travail" + Suffix(ZoneLabel(anchorZone));
            case Errand.Market: return "Au marché";
            case Errand.VisitFriend: return "Chez " + NameOf(friend);
            case Errand.Chore:
                return "Corvée : " + ChoreName(choreKind) + (choreKind == ChoreKind.Fish ? FishStocks.TabSuffix(NpcName) : "")
                       + (choreBout ? "" : " (pause)") + ToolTabSuffix();
            case Errand.Meal: return "Repas au feu";
            case Errand.Drink: return "À l'eau";
            case Errand.Hunt: return "Chasse";
            case Errand.Watch: return "Observe : " + (watchedEvent != null ? watchedEvent.Label : "un événement");
        }
        switch (Current)
        {
            case State.Stroll: return "Flâne";
            case State.Visit: return "Se promène";
            case State.Linger: return "Traîne";
            case State.Watch: return "Observe";
            default: return errandsEnabled ? "À la maison" : "Marchand";
        }
    }

    static string ChoreName(ChoreKind kind)
    {
        switch (kind)
        {
            case ChoreKind.Field: return "potager";
            case ChoreKind.Hides: return "peaux";
            case ChoreKind.Woodpile: return "fendre le bois";
            case ChoreKind.Woodcut: return "abattage";
            case ChoreKind.Gather: return "cueillette";
            case ChoreKind.Fish: return "pêche";
            case ChoreKind.Sweep: return "balayage";
            case ChoreKind.Rake: return "ratissage";
            case ChoreKind.Hay: return "foin (fourche)";
            case ChoreKind.Scythe: return "fauche";
            case ChoreKind.Smith: return "forge (enclume)";
            case ChoreKind.Wheelwright: return "charronnage (roue)";
            default: return "travaux";
        }
    }

    /// <summary>« , retour 15h30 » while away hunting, else empty.</summary>
    string ReturnTime()
    {
        float minute = HuntReturnMinute;
        if (minute < 0f) return "";
        int m = Mathf.FloorToInt(Mathf.Repeat(minute, 1440f));
        return ", retour " + (m / 60) + "h" + (m % 60).ToString("00");
    }

    static string Suffix(string detail) => string.IsNullOrEmpty(detail) ? "" : " (" + detail + ")";
}
