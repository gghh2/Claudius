using UnityEngine;

/// <summary>
/// Writes the NPC day logs (<see cref="NPCDayLogs"/>) from the routine and the needs: chore bouts
/// (hours and yield), market runs, chats, happenings watched, errands given up
/// (<see cref="NPCRoutine.Happened"/>), meals, drinks and interruptions (<see cref="NPCNeeds.Noted"/>).
/// Notable lines also go into the NPC's long memory (<see cref="NPCMemoryStore.AddSelfFact"/>).
/// No component to place: subscribes at launch.
/// </summary>
public static class NPCDayLogFeeder
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Subscribe()
    {
        NPCRoutine.Happened -= OnHappened;
        NPCRoutine.Happened += OnHappened;
        NPCNeeds.Noted -= OnNeedNoted;
        NPCNeeds.Noted += OnNeedNoted;
    }

    static void OnHappened(NPCRoutine routine, RoutineHappening h)
    {
        if (routine == null) return;
        string who = routine.NpcName;
        switch (h.kind)
        {
            case RoutineHappeningKind.ChoreWorked: LogChore(who, h.chore, h.hours, routine != null && routine.HerbFocus, routine != null && routine.MorningChoreOnly); break;
            case RoutineHappeningKind.MarketFoodBrought:
                Log(who, "market", $"est allé au marché et a rapporté {h.quantity} portions au hameau", false);
                break;
            case RoutineHappeningKind.ChatStarted:
                if (h.other == null) break;
                Log(who, "chat:" + h.other.NpcName, "a bavardé avec " + h.other.NpcName, false);
                Log(h.other.NpcName, "chat:" + who, "a bavardé avec " + who, false);
                break;
            case RoutineHappeningKind.WentToWatch:
                Log(who, "watch:" + h.label, $"est allé voir de loin {h.label} {h.where}".TrimEnd(), true);
                break;
            case RoutineHappeningKind.Hunted:
                Log(who, "hunt", h.label, h.quantity > 0);   // a kill is notable (long memory)
                break;
            case RoutineHappeningKind.GaveUpErrand:
                string verb = GaveUpVerb(h.errand);
                if (verb != null) Log(who, "gaveup:" + h.errand, $"n'a pas pu {verb} : le chemin était bloqué", false);
                break;
        }
    }

    static void OnNeedNoted(NPCNeeds needs, string fact)
    {
        if (needs == null || string.IsNullOrEmpty(fact)) return;
        NPC npc = needs.GetComponent<NPC>();
        string who = npc != null ? npc.npcName : needs.name;
        bool skipped = fact.Contains("sauté") || fact.Contains("affaibli");
        // Drinks (and the breaks taken to drink) merge into one line; each meal is its own line.
        bool drink = fact.StartsWith("a bu") || fact.Contains("boire");
        string key = drink ? "drink" : fact.StartsWith("a laissé") ? "interrupt" : "need:" + fact;
        Log(who, key, fact, skipped);
    }

    static void LogChore(string who, ChoreKind kind, float hours, bool herbFocus, bool morning)
    {
        NPCDayLog log = NPCDayLogs.For(who);
        if (log == null) return;
        string key = "chore:" + kind;
        NPCDayLogEntry e = log.Find(key);
        float total = (e != null && NPCDayLog.DayOf(NPCDayLogs.Now) == log.day ? e.hours : 0f) + hours;
        // A fisher tells its catch (« a pêché 4 écailles-cuivre à … »); a grand dos-vert is notable (SPEC_peche §5.3).
        string fishing = kind == ChoreKind.Fish ? FishStocks.DayLogLine(who, total) : null;
        bool trophy = fishing != null && FishStocks.CaughtTrophyToday(who);
        e = log.Add(NPCDayLogs.Now, key, fishing ?? ChoreText(kind, total, herbFocus, morning), trophy);
        e.hours = total;
        if (trophy && FishStocks.TakeTrophyNews(who) && AIDialogueManager.Instance != null && GameClock.Instance != null)
            AIDialogueManager.Instance.Memory.AddSelfFact(who, $"Jour {GameClock.Instance.Day} : vous avez sorti un grand dos-vert de l'eau.");
    }

    static void Log(string who, string key, string text, bool notable)
    {
        NPCDayLog log = NPCDayLogs.For(who);
        if (log == null) return;
        log.Add(NPCDayLogs.Now, key, text, notable);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[DayLog] {who} {text}");
        if (notable && AIDialogueManager.Instance != null && GameClock.Instance != null)
            AIDialogueManager.Instance.Memory.AddSelfFact(who, $"Jour {GameClock.Instance.Day} : vous {NPCDayLog.ToSecondPerson(text)}.");
    }

    /// <summary>« a travaillé au potager (environ 3 h, de quoi faire 5 repas) ».</summary>
    static string ChoreText(ChoreKind kind, float hours, bool herbFocus, bool morning)
    {
        float rounded = Mathf.Max(0.5f, Mathf.Round(hours * 2f) / 2f);
        string label = herbFocus && kind == ChoreKind.Gather ? "à la cueillette des herbes" : ChoreLabel(kind);
        string text = $"a travaillé {label}{(morning ? " ce matin" : "")} (environ {rounded:0.#} h";
        foreach (ChoreYield.Output o in ChoreYield.For(kind, herbFocus))
        {
            int units = Mathf.FloorToInt(o.perHour * hours);
            if (units > 0) { text += ", " + YieldText(o.resource, units); break; } // the main product only
        }
        return text + ")";
    }

    static string ChoreLabel(ChoreKind kind)
    {
        switch (kind)
        {
            case ChoreKind.Field: return "au potager";
            case ChoreKind.Gather: return "à la cueillette";
            case ChoreKind.Woodcut: return "à abattre du bois";
            case ChoreKind.Woodpile: return "à fendre des bûches";
            case ChoreKind.Hides: return "au tannage des peaux";
            case ChoreKind.Fish: return "à la pêche";
            case ChoreKind.Sweep: return "à balayer";
            case ChoreKind.Rake: return "à ratisser le potager";
            case ChoreKind.Hay: return "à la fourche, au foin";
            case ChoreKind.Scythe: return "à faucher les hautes herbes";
            case ChoreKind.Smith: return "à la forge, au marteau";
            case ChoreKind.Wheelwright: return "à réparer une roue de charrette";
            default: return "à sa corvée";
        }
    }

    static string YieldText(HamletResource res, int units)
    {
        switch (res)
        {
            case HamletResource.Food: return $"de quoi faire {units} repas";
            case HamletResource.Firewood: return $"{units} brassées de bois";
            case HamletResource.Hides: return units == 1 ? "une peau" : $"{units} peaux";
            case HamletResource.Fodder: return units == 1 ? "une botte de foin" : $"{units} bottes de foin";
            default: return $"{units} bottes d'herbes";
        }
    }

    static string GaveUpVerb(NPCRoutine.Errand errand)
    {
        switch (errand)
        {
            case NPCRoutine.Errand.Home: return "rentrer chez soi";
            case NPCRoutine.Errand.Work: return "aller au travail";
            case NPCRoutine.Errand.Market: return "aller au marché";
            case NPCRoutine.Errand.VisitFriend: return "rendre visite à un ami";
            case NPCRoutine.Errand.Chore: return "rejoindre sa corvée";
            case NPCRoutine.Errand.Meal: return "aller manger";
            case NPCRoutine.Errand.Drink: return "aller boire";
            default: return null; // Watch: not worth a line
        }
    }
}
