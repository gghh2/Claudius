using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// A keeper (« palefrenier ») in every hamlet that has a pen (<see cref="DomesticPen"/>), user decision of
/// 2026-12-16: the beasts always have someone to lead them, hay them and sell one (DomesticPen.Trade.cs).
///   - new worlds: the populator asks the AI for a keeper in a zone with a pen (<see cref="PromptLine"/>);
///   - after the population and after every load, the pass of <see cref="HamletFishers"/> runs this one
///     too: a pen hamlet without any resident of a keeper trade (<see cref="DomesticPen.IsKeeperTrade"/>:
///     palefrenier, bouvier, charretier, éleveur, vacher, berger, muletier) turns its least needed resident
///     into « Palefrenier » / « Palefrenière ». Same rules as the fisher (never the mentor, a quest giver, a
///     shopkeeper, a travelling merchant, a metal worker, the hamlet's namesake trade, the only one of its
///     trade), and never a lookout (guetteur, sentinelle, vigie), a fisher, nor an NPC a quest of the journal
///     is about. If every resident is needed, a newcomer keeper settles in the hamlet.
/// Idempotent; the new role is saved like any other (the NPC's role and description). Console:
/// « hameaux enclos palefrenier [applique] ».
/// </summary>
public static class HamletPenKeepers
{
    static readonly string[] LookoutWords = { "guetteu", "sentinelle", "vigie" };

    static bool Debugging => GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC);

    /// <summary>Gives a keeper to every pen hamlet that has none. Returns the hamlets changed.</summary>
    public static int EnsureAll(string origin)
    {
        int changed = 0;
        foreach (NPCHamlet h in PenHamlets())
            if (EnsureKeeper(h, origin)) changed++;
        return changed;
    }

    /// <summary>Hamlets holding at least one pen, each once.</summary>
    public static List<NPCHamlet> PenHamlets()
    {
        var list = new List<NPCHamlet>();
        foreach (DomesticPen pen in DomesticPen.All)
        {
            NPCHamlet h = HamletOf(pen);
            if (h != null && !list.Contains(h)) list.Add(h);
        }
        return list;
    }

    /// <summary>The hamlet that owns <paramref name="pen"/> (its zone id), else the nearest one.</summary>
    public static NPCHamlet HamletOf(DomesticPen pen)
    {
        if (pen == null) return null;
        foreach (NPCHamlet h in NPCHamlet.All)
            if (h != null && HamletStores.KeyOf(h) == pen.HamletZoneId) return h;
        return NPCHamlet.Nearest(pen.Centre);
    }

    /// <summary>True if <paramref name="hamlet"/> holds a pen.</summary>
    public static bool HasPen(NPCHamlet hamlet)
    {
        if (hamlet == null) return false;
        foreach (DomesticPen pen in DomesticPen.All)
            if (HamletOf(pen) == hamlet) return true;
        return false;
    }

    /// <summary><paramref name="npc"/> keeps the beasts of a pen of <paramref name="hamlet"/> (another trade pass leaves it alone).</summary>
    public static bool KeepsPen(NPC npc, NPCHamlet hamlet) =>
        npc != null && DomesticPen.IsKeeperTrade(npc.npcRole) && HasPen(hamlet);

    static bool EnsureKeeper(NPCHamlet hamlet, string origin)
    {
        string zone = HamletStores.KeyOf(hamlet);
        List<NPC> residents = HamletFishers.ResidentsOf(hamlet);
        foreach (NPC n in residents)
        {
            if (!DomesticPen.IsKeeperTrade(n.npcRole)) continue;
            if (Debugging) Debug.Log($"[NPC] Palefrenier de l'enclos ({origin}) : {zone} a déjà {n.npcName} ({n.npcRole}).");
            return false;
        }

        NPC pick = HamletFishers.PickCandidate(hamlet, residents, Protected, out int tier);
        if (pick != null)
        {
            string old = pick.npcRole;
            Convert(pick, tier);
            Debug.Log($"[NPC] Palefrenier de l'enclos ({origin}) : {pick.npcName} ({old}) devient {pick.npcRole} au hameau {zone} " +
                      $"({HamletFishers.TierLabel(tier)}).");
            return true;
        }

        NPC newcomer = HamletFishers.SpawnNewcomer(hamlet, KeeperRole, NewcomerDescription);
        if (newcomer == null)
        {
            Debug.LogWarning($"[NPC] Palefrenier de l'enclos ({origin}) : aucun habitant disponible à {zone} et nouveau venu impossible.");
            return false;
        }
        Debug.Log($"[NPC] Palefrenier de l'enclos ({origin}) : aucun habitant disponible à {zone}, {newcomer.npcName} " +
                  $"({newcomer.npcRole}) s'installe au hameau.");
        return true;
    }

    /// <summary>Never turned into a keeper (beyond the fisher's rules): a lookout, a fisher, an NPC a quest is about.</summary>
    static bool Protected(NPC npc) => Protected(npc, out _);

    static bool Protected(NPC npc, out string why)
    {
        string role = QuestTokenDetector.NormalizeForMatch(npc.npcRole ?? "");
        foreach (string w in LookoutWords)
            if (role.Contains(w)) { why = "guetteur"; return true; }
        if (NPCWorkplaces.IsFisherRole(npc.npcRole)) { why = "pêcheur"; return true; }
        if (IsQuestSubject(npc.npcName)) { why = "lié à une quête"; return true; }
        why = null;
        return false;
    }

    /// <summary>A quest of the journal names this NPC (a TALK or DELIVERY target).</summary>
    static bool IsQuestSubject(string name)
    {
        if (string.IsNullOrEmpty(name) || QuestJournal.Instance == null) return false;
        string key = QuestTokenDetector.NormalizeForMatch(name.Replace('_', ' '));
        foreach (JournalQuest q in QuestJournal.Instance.allQuests)
        {
            if (q == null || string.IsNullOrEmpty(q.objectName)) continue;
            if (QuestTokenDetector.NormalizeForMatch(q.objectName.Replace('_', ' ')) == key) return true;
        }
        return false;
    }

    /// <summary>« Palefrenière » for a woman, else « Palefrenier ».</summary>
    public static string KeeperRole(char gender) => gender == 'f' ? "Palefrenière" : "Palefrenier";

    static string NewcomerDescription(char gender) => gender == 'f'
        ? "Palefrenière arrivée depuis peu au hameau, elle soigne, nourrit et mène les bêtes de bât de l'enclos. Calme et matinale, elle parle à ses bêtes plus volontiers qu'aux gens."
        : "Palefrenier arrivé depuis peu au hameau, il soigne, nourrit et mène les bêtes de bât de l'enclos. Calme et matinal, il parle à ses bêtes plus volontiers qu'aux gens.";

    static void Convert(NPC npc, int tier)
    {
        string old = (npc.npcRole ?? "").Trim();
        char gender = HamletFishers.GenderOf(npc);
        npc.npcRole = KeeperRole(gender);
        string desc = (npc.npcDescription ?? "").Trim();
        if (desc.Length > 0 && ".!?".IndexOf(desc[desc.Length - 1]) < 0) desc += ".";
        desc += gender == 'f' ? " Depuis peu, elle s'occupe des bêtes de bât de l'enclos du hameau"
                              : " Depuis peu, il s'occupe des bêtes de bât de l'enclos du hameau";
        desc += tier > 0 && old.Length > 0 ? " (avant : " + old.ToLowerInvariant() + ")." : ".";
        npc.npcDescription = desc.Trim();
        NPCRoutine routine = npc.GetComponent<NPCRoutine>();
        if (routine != null) routine.RefreshTrade();   // a keeper's chore is the hay (NPCWorkplaces: palefreni -> Hay)
    }

    // ───────────────────────── Populator ─────────────────────────

    /// <summary>Populator prompt line for <paramref name="zone"/>: a keeper is required where a pen stands; "" elsewhere.</summary>
    public static string PromptLine(QuestZone zone)
    {
        if (zone == null) return "";
        foreach (DomesticPen pen in DomesticPen.All)
            if (pen != null && zone.MatchesId(pen.HamletZoneId))
                return "- Le lieu a un enclos de betes de bat : UN des PNJ DOIT etre palefrenier ou palefreniere de metier (role 'Palefrenier' ou 'Palefreniere').\n";
        return "";
    }

    // ───────────────────────── Console ─────────────────────────

    /// <summary>The pen hamlets, their residents and the candidate; <paramref name="apply"/> runs the pass now.</summary>
    public static string Describe(bool apply)
    {
        var sb = new StringBuilder();
        List<NPCHamlet> hamlets = PenHamlets();
        if (hamlets.Count == 0) return "Aucun enclos (DomesticPen) dans la scène.";
        NPC[] everyone = Object.FindObjectsByType<NPC>(FindObjectsSortMode.None);
        foreach (NPCHamlet h in hamlets)
        {
            List<NPC> residents = HamletFishers.ResidentsOf(h);
            sb.Append("Hameau à enclos : ").Append(HamletStores.KeyOf(h)).Append(" (").Append(residents.Count).Append(" habitants)\n");
            foreach (NPC n in residents)
            {
                string state;
                if (DomesticPen.IsKeeperTrade(n.npcRole)) state = "GARDIEN";
                else if (Protected(n, out string pwhy)) state = "protégé (" + pwhy + ")";
                else
                {
                    int t = HamletFishers.Tier(n, h, residents, everyone, out string why);
                    state = t < 0 ? "protégé (" + why + ")" : "candidat " + t + " (" + why + ")";
                }
                sb.Append("  ").Append(n.npcName).Append(" — ").Append(n.npcRole).Append(" : ").Append(state).Append('\n');
            }
            if (residents.Exists(n => DomesticPen.IsKeeperTrade(n.npcRole))) sb.Append("  -> déjà pourvu d'un gardien\n");
            else
            {
                NPC pick = HamletFishers.PickCandidate(h, residents, Protected, out int tier);
                sb.Append("  -> ").Append(pick != null ? "choix : " + pick.npcName + " (" + HamletFishers.TierLabel(tier) + ")"
                                                       : "aucun candidat : un nouveau venu s'installerait").Append('\n');
            }
        }
        if (apply)
        {
            int changed = EnsureAll("console");
            sb.Append(changed > 0 ? changed + " hameau(x) pourvu(s) d'un palefrenier (voir la console Unity)." : "Rien à faire : chaque hameau à enclos a déjà son gardien.");
        }
        return sb.ToString().TrimEnd();
    }
}
