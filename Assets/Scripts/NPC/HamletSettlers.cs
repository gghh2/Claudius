using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// Settlers come to the hamlets that lack hands (BUG-20261218-105807 « pas assez d'habitants » ; user decision of
/// 2026-12-18: 5 to 8 inhabitants per hamlet). A hamlet aims at <see cref="TargetFor"/> residents, from its houses
/// (never more than its beds: every settler has a bed); a village of merged hamlets (8 houses or more) up to
/// <see cref="VillageMaxResidents"/>. Nobody leaves a hamlet that has more (ADR 0001: no NPC removed).
///   - New worlds (the population pass, or the dev cache): the hamlets are filled at once, after the fisher and the
///     pen keeper (HamletFishers runs this pass last).
///   - A loaded save: one newcomer per hamlet now, then one per hamlet each morning (<see cref="ArrivalHour"/>) until
///     the target is reached, with a toast. Arrivals in the open, not saved as such: the newcomer is a saved NPC like
///     any other (name, role, description, house).
/// Trades (ADR 0002: a settler produces something the hamlet needs, through the systems that already exist): first
/// the ones the hamlet has none of, in this order: hunter (meat, hides, night watch), cultivator (food), woodcutter
/// (firewood), gatherer (herbs, food), a second hunter (tracker: the second watch), tanner (hides), haymaker (a hamlet
/// with a pen); then the least represented of cultivator, woodcutter, gatherer, hunter. Never a guard (a guard works at
/// the guard post, too far for most hamlets) nor a shop trade. No AI call: name from <see cref="NPCNames"/>, a written
/// description; the dialogue AI takes them from there. Spawned like the fisher newcomer (<see cref="HamletFishers"/>),
/// at the door of the house with the most free beds. Host side only (world change). Console: « hameaux habitants ».
/// </summary>
public static class HamletSettlers
{
    public const int MinResidents = 5, MaxResidents = 8;
    /// <summary>A hamlet with this many houses is a village (merged hamlets): it aims at more residents.</summary>
    public const int VillageFromHouses = 8;
    public const int VillageMaxResidents = 12;
    /// <summary>Hour of the day the newcomers of an existing world arrive (one per hamlet and per day).</summary>
    public const int ArrivalHour = 8;

    static int lastArrivalDay = -1;
    static GameClock hookedClock;

    static bool Debugging => GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        lastArrivalDay = -1;
        hookedClock = null;
    }

    // ───────────────────────── Target ─────────────────────────

    /// <summary>Residents <paramref name="hamlet"/> aims at: houses + 3 in [5, 8]; a village houses + 2 in [8, 12]; never above its beds.</summary>
    public static int TargetFor(NPCHamlet hamlet)
    {
        if (hamlet == null) return 0;
        int houses = 0, beds = 0;
        foreach (NPCHome home in hamlet.Homes)
            if (home != null) { houses++; beds += home.Capacity; }
        if (houses == 0) return 0;
        int target = houses >= VillageFromHouses
            ? Mathf.Clamp(houses + 2, MaxResidents, VillageMaxResidents)
            : Mathf.Clamp(houses + 3, MinResidents, MaxResidents);
        return Mathf.Min(target, beds);
    }

    /// <summary>Settled residents of <paramref name="hamlet"/> (started, home known), travelling merchants excluded.</summary>
    public static List<NPC> ResidentsOf(NPCHamlet hamlet)
    {
        List<NPC> list = HamletFishers.ResidentsOf(hamlet);
        list.RemoveAll(n => n == null || n.GetComponent<TravellingMerchant>() != null);
        return list;
    }

    // ───────────────────────── Passes ─────────────────────────

    /// <summary>
    /// Brings every hamlet toward its target: all the missing settlers at once (<paramref name="fillAll"/>: a new world),
    /// else one per hamlet (a loaded save), then one per hamlet each morning. Returns the settlers added.
    /// </summary>
    public static int EnsureAll(string origin, bool fillAll)
    {
        var arrived = new List<string>();
        foreach (NPCHamlet h in new List<NPCHamlet>(NPCHamlet.All))
            Settle(h, fillAll ? int.MaxValue : 1, origin, arrived);
        HookDaily();
        if (!fillAll) Announce(arrived);
        return arrived.Count;
    }

    static void HookDaily()
    {
        GameClock clock = GameClock.Instance;
        if (clock == null) return;
        if (lastArrivalDay < clock.Day) lastArrivalDay = clock.Day;   // the pass just ran: the next arrivals tomorrow
        if (hookedClock == clock) return;
        if (hookedClock != null) hookedClock.OnMinuteChanged -= OnMinute;
        hookedClock = clock;
        clock.OnMinuteChanged += OnMinute;
    }

    static void OnMinute(int day, int hour, int minute)
    {
        if (day <= lastArrivalDay || hour < ArrivalHour || NPCHamlet.All.Count == 0) return;
        if (TimeSkipDirector.IsLapsing || !WorldNPCPopulator.HasFinished) return;   // retried next minute
        lastArrivalDay = day;
        var arrived = new List<string>();
        foreach (NPCHamlet h in new List<NPCHamlet>(NPCHamlet.All))
            Settle(h, 1, "arrivée du jour", arrived);
        Announce(arrived);
    }

    static void Announce(List<string> arrived)
    {
        if (arrived.Count == 0 || NotificationManager.Instance == null) return;
        NotificationManager.Instance.ShowInfo(arrived.Count == 1
            ? "Un nouveau colon s'installe : " + arrived[0]
            : arrived.Count + " nouveaux colons s'installent : " + string.Join(" ; ", arrived.ToArray()));
    }

    /// <summary>Up to <paramref name="max"/> newcomers in <paramref name="hamlet"/>, never above its target nor its free beds.</summary>
    static void Settle(NPCHamlet hamlet, int max, string origin, List<string> arrived)
    {
        if (hamlet == null || !hamlet.isActiveAndEnabled) return;
        List<NPC> residents = ResidentsOf(hamlet);
        int missing = TargetFor(hamlet) - residents.Count;
        if (missing <= 0) return;
        var roles = new List<string>();
        foreach (NPC n in residents) roles.Add(n.npcRole);
        var pending = new Dictionary<NPCHome, int>();
        bool village = IsVillage(hamlet);
        string label = HamletLabel.Of(HamletStores.KeyOf(hamlet)) ?? hamlet.name;
        for (int i = 0; i < Mathf.Min(missing, max); i++)
        {
            NPCHome house = FreeHouse(hamlet, pending);
            if (house == null)
            {
                Debug.LogWarning($"[NPC] Nouveaux colons ({origin}) : plus de lit libre à {label}.");
                break;
            }
            Trade trade = NextTrade(hamlet, roles);
            NPC npc = HamletFishers.SpawnNewcomer(hamlet, house, g => trade.Role(g), g => trade.Describe(g, village));
            if (npc == null) break;
            pending[house] = pending.TryGetValue(house, out int p) ? p + 1 : 1;
            roles.Add(npc.npcRole);
            arrived.Add($"{npc.npcName} ({npc.npcRole}, {label})");
            Debug.Log($"[NPC] Nouveau colon ({origin}) : {npc.npcName} ({npc.npcRole}) s'installe à {label} " +
                      $"({residents.Count + i + 1}/{TargetFor(hamlet)} habitants).");
        }
    }

    static bool IsVillage(NPCHamlet hamlet)
    {
        int houses = 0;
        foreach (NPCHome home in hamlet.Homes) if (home != null) houses++;
        return houses >= VillageFromHouses;
    }

    /// <summary>The house with the most free beds (beds promised this pass counted) and a dry door; null if none.</summary>
    static NPCHome FreeHouse(NPCHamlet hamlet, Dictionary<NPCHome, int> pending)
    {
        NPCHome best = null;
        int bestFree = 0;
        foreach (NPCHome home in hamlet.Homes)
        {
            if (home == null || !NPCMovement.IsDryPoint(home.Door)) continue;
            int free = home.FreeBeds - (pending.TryGetValue(home, out int p) ? p : 0);
            if (free > bestFree) { best = home; bestFree = free; }
        }
        return best;
    }

    // ───────────────────────── Trades ─────────────────────────

    sealed class Trade
    {
        public string id, male, female;
        public System.Func<string, bool> has;
        public string[] lines;   // « {e} » -> e for a woman, « {m|f} » -> m or f, « {il} » -> il / elle, « {lieu} » -> village / hameau

        public string Role(char g) => g == 'f' ? female : male;

        public string Describe(char g, bool village)
        {
            string text = lines[Random.Range(0, lines.Length)];
            text = System.Text.RegularExpressions.Regex.Replace(text, @"\{([^{}|]*)\|([^{}|]*)\}", m => m.Groups[g == 'f' ? 2 : 1].Value);
            return text.Replace("{e}", g == 'f' ? "e" : "")
                       .Replace("{il}", g == 'f' ? "elle" : "il")
                       .Replace("{Il}", g == 'f' ? "Elle" : "Il")
                       .Replace("{lieu}", village ? "village" : "hameau")
                       .Replace("{Role}", Role(g));
        }
    }

    static bool HasChore(string role, ChoreKind kind) => NPCWorkplaces.TryGetChoreKind(role, out ChoreKind k) && k == kind;

    static readonly Trade Hunter = new Trade
    {
        id = "chasseur", male = "Chasseur", female = "Chasseuse", has = NPCWorkplaces.IsHunterRole,
        lines = new[]
        {
            "{Role} arrivé{e} depuis peu au {lieu}, {il} part à l'aube sur les pistes et rapporte viande et peaux. {Taiseux|Taiseuse}, l'œil toujours sur la lisière.",
            "{Role} venu{e} d'un autre coin de la colonie, {il} connaît les bêtes du pays et prend la veille quand il le faut. Rude mais fiable.",
        },
    };

    static readonly Trade Cultivator = new Trade
    {
        id = "cultivateur", male = "Cultivateur", female = "Cultivatrice", has = r => HasChore(r, ChoreKind.Field),
        lines = new[]
        {
            "{Role} installé{e} depuis peu au {lieu}, {il} retourne les planches de légumes du matin au soir. Patient{e}, les mains toujours dans la terre.",
            "{Role} arrivé{e} avec un sac de graines et beaucoup d'espoir, {il} fait pousser de quoi nourrir le {lieu}. Bavard{e} sur le temps qu'il fera.",
        },
    };

    static readonly Trade Woodcutter = new Trade
    {
        id = "bucheron", male = "Bûcheron", female = "Bûcheronne", has = r => HasChore(r, ChoreKind.Woodcut),
        lines = new[]
        {
            "{Role} arrivé{e} depuis peu au {lieu}, {il} abat et débite le bois qui chauffe les foyers. Solide, peu de mots, la hache sur l'épaule.",
            "{Role} venu{e} des forêts de l'est, {il} sait quel arbre tombera où. Au {lieu}, {il} veille à ce que le bois ne manque jamais.",
        },
    };

    static readonly Trade Gatherer = new Trade
    {
        id = "cueilleur", male = "Cueilleur", female = "Cueilleuse", has = r => HasChore(r, ChoreKind.Gather),
        lines = new[]
        {
            "{Role} installé{e} depuis peu au {lieu}, {il} parcourt les sous-bois pour les herbes, les baies et les racines. {Curieux|Curieuse} de chaque plante.",
            "{Role} arrivé{e} au {lieu} il y a peu, {il} rentre chaque soir le panier plein d'herbes. {Rêveur|Rêveuse} et un peu distrait{e}.",
        },
    };

    static readonly Trade Tracker = new Trade
    {
        id = "pisteur", male = "Pisteur", female = "Pisteuse", has = r => false,   // « present » = two hunters (NextTrade)
        lines = new[]
        {
            "{Role} arrivé{e} depuis peu au {lieu}, {il} lit les traces comme d'autres lisent un livre et seconde les chasseurs. Veille souvent tard.",
            "{Role} venu{e} des collines, {il} suit les bêtes sur des lieues et tient la seconde veille quand le {lieu} dort.",
        },
    };

    static readonly Trade Tanner = new Trade
    {
        id = "tanneur", male = "Tanneur", female = "Tanneuse", has = r => HasChore(r, ChoreKind.Hides),
        lines = new[]
        {
            "{Role} installé{e} depuis peu au {lieu}, {il} gratte et tend les peaux au séchoir. {Il} ne sent plus l'odeur depuis longtemps.",
            "{Role} arrivé{e} au {lieu} avec ses grattoirs, {il} fait des peaux de la chasse du cuir pour tous. {Méticuleux|Méticuleuse}.",
        },
    };

    static readonly Trade Haymaker = new Trade
    {
        id = "faneur", male = "Faneur", female = "Faneuse", has = r => HasChore(r, ChoreKind.Hay),
        lines = new[]
        {
            "{Role} arrivé{e} depuis peu au {lieu}, {il} fauche et retourne le foin pour les bêtes de l'enclos. Toujours de la paille dans les cheveux.",
        },
    };

    /// <summary>The trade the hamlet needs most, given the roles of its residents (and of the newcomers of this pass).</summary>
    static Trade NextTrade(NPCHamlet hamlet, List<string> roles)
    {
        int hunters = Count(roles, Hunter.has);
        if (hunters == 0) return Hunter;
        if (Count(roles, Cultivator.has) == 0) return Cultivator;
        if (Count(roles, Woodcutter.has) == 0) return Woodcutter;
        if (Count(roles, Gatherer.has) == 0) return Gatherer;
        if (hunters < 2) return Tracker;
        if (Count(roles, Tanner.has) == 0) return Tanner;
        if (HamletPenKeepers.HasPen(hamlet) && Count(roles, Haymaker.has) == 0) return Haymaker;
        Trade best = null;
        int bestCount = int.MaxValue;
        foreach (Trade t in new[] { Cultivator, Woodcutter, Gatherer, Hunter })
        {
            int c = Count(roles, t.has);
            if (c < bestCount) { best = t; bestCount = c; }
        }
        return best;
    }

    static int Count(List<string> roles, System.Func<string, bool> has)
    {
        int n = 0;
        foreach (string r in roles) if (!string.IsNullOrEmpty(r) && has(r)) n++;
        return n;
    }

    // ───────────────────────── Console ─────────────────────────

    /// <summary>« hameaux habitants [applique] »: residents / target per hamlet, the next trade; « applique » fills them now.</summary>
    public static string Describe(bool apply)
    {
        if (NPCHamlet.All.Count == 0) return "Aucun hameau dans la scène.";
        var sb = new StringBuilder();
        int total = 0;
        foreach (NPCHamlet h in NPCHamlet.All)
        {
            if (h == null) continue;
            List<NPC> residents = ResidentsOf(h);
            total += residents.Count;
            int beds = 0, houses = 0;
            foreach (NPCHome home in h.Homes) if (home != null) { houses++; beds += home.Capacity; }
            var roles = new List<string>();
            foreach (NPC n in residents) roles.Add(n.npcRole);
            int target = TargetFor(h);
            sb.Append(HamletLabel.Of(HamletStores.KeyOf(h)) ?? h.name).Append(" (").Append(HamletStores.KeyOf(h)).Append(") : ")
              .Append(residents.Count).Append('/').Append(target).Append(" habitants, ").Append(houses).Append(" maisons, ")
              .Append(beds).Append(" lits");
            if (residents.Count < target) sb.Append(" — prochain : ").Append(NextTrade(h, roles).id);
            sb.Append('\n');
            foreach (NPC n in residents) sb.Append("   ").Append(n.npcName).Append(" — ").Append(n.npcRole).Append('\n');
        }
        sb.Append("Total : ").Append(total).Append(" habitants dans ").Append(NPCHamlet.All.Count).Append(" hameaux.");
        if (apply)
        {
            int added = EnsureAll("console", true);
            sb.Append('\n').Append(added > 0 ? added + " nouveau(x) colon(s) installé(s) (voir la console Unity)." : "Rien à faire : chaque hameau a son compte.");
        }
        return sb.ToString();
    }
}
