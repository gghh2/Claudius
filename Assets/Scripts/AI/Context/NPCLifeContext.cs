using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// « What I lived today » lines for the chat prompt (Lot 3 of the NPC plan), appended to
/// <see cref="NPCWorldContext.Build"/>. Hard budget of about <see cref="MaxTokens"/> tokens:
/// lines are taken by priority (state, hamlet shortage, the player's look, the day, one piece of
/// news, home and neighbours), each falling back to a shorter variant, and skipped when even
/// that does not fit. Neighbour names go first. Chat call only (architecture B2).
/// </summary>
public static class NPCLifeContext
{
    public const int MaxTokens = 90;
    /// <summary>Same estimate as AIDialogueManager (characters per token).</summary>
    const float CharsPerToken = 3.5f;
    public const int MaxDayFacts = 2;
    public const int MaxNeighbours = 2;

    // Output order (reading order), independent of the priority order.
    const int SlotDay = 0, SlotState = 1, SlotHamlet = 2, SlotNews = 3, SlotPlayer = 4, SlotRep = 5, SlotCount = 6;

    public static int BudgetChars => Mathf.FloorToInt(MaxTokens * CharsPerToken);

    /// <summary>The lines (one per line), or null when there is nothing to say.</summary>
    public static string Build(GameObject npcObject)
    {
        var slots = new string[SlotCount];
        int used = 0;
        string[] playerLook = PlayerAppearance.DescribeVariants(); // longest first (name, look, state)

        if (npcObject != null)
        {
            NPC npc = npcObject.GetComponent<NPC>();
            NPCRoutine routine = npcObject.GetComponent<NPCRoutine>();
            NPCNeeds needs = npcObject.GetComponent<NPCNeeds>();
            string name = npc != null ? npc.npcName : npcObject.name;
            string zoneId = routine != null && routine.IsReady ? routine.HamletZoneId : null;
            HamletStores store = HamletStores.Get(zoneId);
            string shortage = store != null ? store.Describe() : null;
            string hamlet = string.IsNullOrEmpty(zoneId) ? null : HamletLabel.Of(zoneId);

            // Priority order.
            Take(slots, SlotState, ref used, needs != null ? needs.DescribeForPrompt() : null);
            if (shortage != null)
                Take(slots, SlotHamlet, ref used,
                     $"SOUCI DU MOMENT : à « {hamlet} », votre hameau, {shortage}. Si le voyageur demande du travail ou offre son aide, c'est de CELA que vous parlez.",
                     $"À « {hamlet} », votre hameau, {shortage}.");
            // What the hamlet thinks of the traveller (SPEC_reputation): one short line, or nothing.
            HamletReputation.MarkContact(zoneId);
            Take(slots, SlotRep, ref used, ReputationVariants(name));
            Take(slots, SlotPlayer, ref used, playerLook);
            Take(slots, SlotDay, ref used, DayVariants(name));
            Take(slots, SlotNews, ref used, NewsLine(name, zoneId));
            if (hamlet != null)
                Append(slots, SlotHamlet, ref used, HomeVariants(routine, zoneId, hamlet, shortage != null));
        }
        else
        {
            Take(slots, SlotPlayer, ref used, playerLook);
        }

        var sb = new StringBuilder();
        foreach (string line in slots)
            if (!string.IsNullOrEmpty(line)) sb.AppendLine(line);
        return sb.Length > 0 ? sb.ToString().TrimEnd() : null;
    }

    static void Take(string[] slots, int slot, ref int used, params string[] variants)
    {
        foreach (string v in variants)
        {
            if (string.IsNullOrWhiteSpace(v)) continue;
            string line = v.Trim();
            if (used + line.Length + 1 > BudgetChars) continue;
            slots[slot] = line;
            used += line.Length + 1;
            return;
        }
    }

    /// <summary>Adds the first variant that fits to a slot that may already hold a line.</summary>
    static void Append(string[] slots, int slot, ref int used, List<string> variants)
    {
        bool hasLine = !string.IsNullOrEmpty(slots[slot]);
        foreach (string v in variants)
        {
            int cost = v.Length + 1;
            if (used + cost > BudgetChars) continue;
            slots[slot] = hasLine ? slots[slot] + " " + v : v;
            used += cost;
            return;
        }
    }

    /// <summary>« Votre journée : vous avez travaillé au potager (environ 3 h) ; vous avez soupé au feu. », then shorter.</summary>
    static string[] DayVariants(string npcName)
    {
        float now = NPCDayLogs.Now;
        NPCDayLog log = NPCDayLogs.Get(npcName);
        var parts = new List<string>();
        if (log != null)
            foreach (string text in log.Highlights(now, MaxDayFacts))
                parts.Add("vous " + NPCDayLog.ToSecondPerson(text));
        if (parts.Count > 0)
        {
            string all = "Votre journée : " + string.Join(" ; ", parts) + ".";
            return parts.Count > 1 ? new[] { all, "Votre journée : " + parts[0] + "." } : new[] { all };
        }
        string yesterday = log != null ? log.Yesterday(now) : "";
        if (!string.IsNullOrEmpty(yesterday)) return new[] { yesterday };
        // Nothing logged (just loaded, merchant): the last thing it remembers living.
        if (AIDialogueManager.Instance == null) return new string[0];
        List<string> self = AIDialogueManager.Instance.Memory.RecentSelfFacts(npcName, 1);
        return self.Count > 0 ? new[] { "Souvenir récent : " + self[0] } : new string[0];
    }

    /// <summary>
    /// Home line, richest first: « Vous vivez à « H » (voisins : A, B ; ami ailleurs : C). », then
    /// without neighbours, then the name alone. When the shortage line already names the hamlet,
    /// only the people are left to say.
    /// </summary>
    static List<string> HomeVariants(NPCRoutine routine, string zoneId, string hamlet, bool hamletNamed)
    {
        var neighbours = new List<string>();
        foreach (NPCRoutine r in HamletLabel.Residents(zoneId))
            if (r != routine && neighbours.Count < MaxNeighbours) neighbours.Add(r.NpcName);
        string friend = null;
        foreach (string n in routine.AcquaintanceNames())
        {
            NPCRoutine other = NPCRoutine.Find(n);
            if (other != null && other.IsReady && other.HamletZoneId != zoneId) { friend = n; break; }
        }

        string withNeighbours = neighbours.Count > 0 ? "voisins : " + string.Join(", ", neighbours) : null;
        string withFriend = friend != null ? "ami ailleurs : " + friend : null;
        var variants = new List<string>();
        if (hamletNamed)
        {
            if (withNeighbours != null) variants.Add(Capitalize(Join(withNeighbours, withFriend)) + ".");
            if (withFriend != null) variants.Add(Capitalize(withFriend) + ".");
        }
        else
        {
            string head = $"Vous vivez à « {hamlet} »";
            if (withNeighbours != null) variants.Add($"{head} ({Join(withNeighbours, withFriend)}).");
            if (withFriend != null) variants.Add($"{head} ({withFriend}).");
            variants.Add(head + ".");
        }
        return variants;
    }

    /// <summary>
    /// The welcome, from what this NPC feels (hamlet + its own bias), with the freshest deed it heard of:
    /// « Le voyageur a aidé votre hameau : accueil amical. On raconte que le voyageur a rapporté du bois
    /// à « La Grange ». », then the tier alone, then the deed alone. Neutral and no deed: nothing.
    /// </summary>
    static string[] ReputationVariants(string npcName)
    {
        string tier;
        switch (HamletReputation.TierOf(HamletReputation.Perceived(npcName)))
        {
            case ReputationTier.Wary: tier = "Le voyageur a mauvaise réputation chez vous : accueil froid, réponses brèves."; break;
            case ReputationTier.Cold: tier = "On se méfie un peu du voyageur ici : restez poli mais réservé."; break;
            case ReputationTier.Liked: tier = "Le voyageur a aidé votre hameau : accueil amical."; break;
            case ReputationTier.OneOfUs: tier = "Le voyageur est presque des vôtres : accueil chaleureux et familier."; break;
            default: tier = null; break;
        }
        NPCFact deed = HamletReputation.FreshestDeed(npcName);
        string heard = deed != null ? "On raconte que " + deed.text + "." : null;
        if (tier != null && heard != null) return new[] { tier + " " + heard, tier, heard };
        return new[] { tier ?? heard };
    }

    static string Join(string a, string b) => b == null ? a : a + " ; " + b;
    static string Capitalize(string s) => char.ToUpperInvariant(s[0]) + s.Substring(1);

    /// <summary>« Nouvelle que vous connaissez : des vélociraptors rôdent… (d'après Rei Kim). »</summary>
    static string NewsLine(string npcName, string homeZoneId)
    {
        // The NPC's own hamlet stores are already in the shortage line.
        List<NPCFact> news = NPCFactBook.Freshest(npcName, 1,
            f => f.kind == NPCFactKind.Deed   // in the reputation line
                 || ((f.kind == NPCFactKind.Shortage || f.kind == NPCFactKind.Surplus) && f.zoneId == homeZoneId));
        if (news.Count == 0) return null;
        NPCFact fact = news[0];
        string text = fact.hops == 0 || string.IsNullOrEmpty(fact.origin) ? fact.text : $"{fact.text} (d'après {fact.origin})";
        return "Nouvelle que vous connaissez : " + text + ".";
    }
}
