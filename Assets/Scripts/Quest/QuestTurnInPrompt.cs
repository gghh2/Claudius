/// <summary>
/// What the giver's AI (chat call) is told about a quest it gave: its state, the welcome instruction and the
/// reminder of the system prompt (BUG-20261217-215047). Only a FETCH, and the hide step of the guided start,
/// bring something back to the giver. Every other type (TALK, EXPLORE, OBSERVE, INTERACT, ESCORT, TREASURE,
/// DELIVERY seen from the giver, the other GUIDED steps) is told that there is nothing to hand over, and what
/// was actually done, so the AI never asks for an item or material that the quest does not need.
/// </summary>
public static class QuestTurnInPrompt
{
    const string NothingToAsk =
        "Cette mission ne demandait aucun objet : ne lui demandez rien à apporter, à montrer ni à remettre (ni objet, ni matériau).";

    /// <summary>The hand-in takes something from the player and gives it to the giver.</summary>
    public static bool BringsItemsToGiver(JournalQuest q)
    {
        if (q == null) return false;
        if (q.questType == QuestType.FETCH || q.questType == QuestType.HUNT) return true;   // HUNT: the proof of the kill
        if (q.questType == QuestType.GUIDED)
            return GuidedStartSteps.TryParse(q.objectName, out GuidedStep step) && GuidedStartSteps.HandInTakesItem(step);
        return false;
    }

    /// <summary>What the player did, in the giver's words (« il est allé voir le lieu... »).</summary>
    public static string Accomplished(JournalQuest q)
    {
        if (q == null) return "il a fait ce que vous lui avez demandé";
        switch (q.questType)
        {
            case QuestType.FETCH:    return "il a réuni ce que vous lui avez demandé";
            case QuestType.DELIVERY: return "il a livré ce que vous lui avez confié à son destinataire";
            case QuestType.EXPLORE:
                return "il est allé voir le lieu que vous lui avez indiqué"
                       + (string.IsNullOrEmpty(q.zoneName) ? "" : " (" + q.zoneName + ")");
            case QuestType.TALK:     return "il est allé parler à la personne que vous lui avez indiquée";
            case QuestType.INTERACT: return "il a fait ce qu'il fallait sur place";
            case QuestType.ESCORT:   return "il a accompagné la personne jusqu'au bout du chemin";
            case QuestType.TREASURE: return "il a retrouvé et déterré ce qui était caché, qui lui revient";
            case QuestType.OBSERVE:  return "il a observé l'animal que vous lui aviez demandé d'étudier";
            case QuestType.HUNT:     return HuntQuestRules.Accomplished;
            case QuestType.GUIDED:
                if (GuidedStartSteps.TryParse(q.objectName, out GuidedStep step)) return GuidedStartSteps.Accomplished(step);
                return "il a fait ce que vous lui avez demandé";
            default:                 return "il a fait ce que vous lui avez demandé";
        }
    }

    /// <summary>State of the quest for the giver's AI (was JournalQuest.GetStatusForAI).</summary>
    public static string Status(JournalQuest q)
    {
        if (q == null) return string.Empty;
        if (HuntAwaitingProof(q))
            return $"LA BÊTE EST ABATTUE — mais le voyageur n'a pas encore sur lui la preuve demandée ({HuntQuestRules.ProofPhrase(q.objectName)})";
        if (q.AreObjectivesComplete)
            return BringsItemsToGiver(q)
                ? "OBJECTIFS ACCOMPLIS — le voyageur revient avec ce que vous lui avez demandé et s'apprête à vous le remettre"
                : "OBJECTIFS ACCOMPLIS — " + Accomplished(q) + ". Il n'a RIEN à vous remettre : il vient seulement vous en rendre compte";
        if (q.maxProgress > 1) return $"en cours ({q.currentProgress}/{q.maxProgress})";
        return "en cours, pas encore accomplie";
    }

    /// <summary>HUNT: the beast is dead but the player does not carry its trophy yet (nothing to hand over now).</summary>
    static bool HuntAwaitingProof(JournalQuest q) =>
        q != null && q.questType == QuestType.HUNT && q.AreObjectivesComplete && !HuntQuestRules.HasProof(q);

    /// <summary>The scripted lessons of the mentor stay allowed; nothing else.</summary>
    static string NoNewMission(JournalQuest q) =>
        q.questType == QuestType.GUIDED
            ? "N'inventez aucune mission en dehors des leçons prévues."
            : "Ne lui proposez AUCUNE nouvelle mission.";

    /// <summary>Opening user message of the conversation when the player holds a quest of this NPC.</summary>
    public static string Welcome(JournalQuest q, string questDetails)
    {
        if (HuntAwaitingProof(q))
            return $"Le joueur, qui a votre {questDetails}, a abattu la bête et revient vers vous sans la preuve. Félicitez-le " +
                   $"et rappelez-lui de vous rapporter {HuntQuestRules.ProofPhrase(q.objectName)} (en dépeçant la bête). {NoNewMission(q)}";
        if (!q.AreObjectivesComplete)
            return $"Le joueur, qui a votre {questDetails}, s'approche de vous. Demandez-lui où il en est et encouragez-le selon sa progression.";
        if (BringsItemsToGiver(q))
            return $"Le joueur, qui a accompli votre {questDetails}, revient vers vous. Accueillez-le, constatez qu'il rapporte ce que vous attendiez et invitez-le à vous le remettre. {NoNewMission(q)}";
        return $"Le joueur, qui a accompli votre {questDetails}, revient vers vous. Accueillez-le et reconnaissez précisément ce qu'il a fait : " +
               $"{Accomplished(q)}.{ReportLine(q)} {NothingToAsk} {NoNewMission(q)}";
    }

    /// <summary>
    /// Welcome of a hand-in when the model only repeated one of its earlier lines (F7 BUG-20261218-115550: « Alors ?
    /// J'ai vu des traces de raptors... » instead of the report). Plain, in the giver's mouth, never a new request.
    /// </summary>
    public static string FallbackWelcome(JournalQuest q)
    {
        if (q == null) return "Oui ?";
        if (HuntAwaitingProof(q))
            return $"Vous l'avez eue ? Bien. Rapportez-moi {HuntQuestRules.ProofPhrase(q.objectName)}, que je voie ça.";
        if (BringsItemsToGiver(q)) return "Vous revoilà ! Vous avez ce que je vous ai demandé ? Montrez-moi ça.";
        if (q.questType == QuestType.EXPLORE)
        {
            string place = string.IsNullOrEmpty(q.zoneName) ? "là-bas" : $"jusqu'à « {q.zoneName} »";
            return $"Vous revoilà ! Alors, vous êtes allé {place} ? Racontez-moi ce que vous avez vu.";
        }
        return "Vous revoilà ! Alors, c'est fait ? Racontez-moi.";
    }

    /// <summary>Instruction line under « QUÊTE EN COURS » in the system prompt.</summary>
    public static string SystemNote(JournalQuest q)
    {
        if (HuntAwaitingProof(q))
            return $"La bête est abattue, mais il doit encore vous rapporter {HuntQuestRules.ProofPhrase(q.objectName)} en preuve " +
                   "(en dépeçant la carcasse) : rappelez-le-lui. N'en proposez pas de nouvelle mission.";
        if (!q.AreObjectivesComplete)
            return "Demandez-lui où il en est et encouragez-le. Ne proposez pas de nouvelle quête.";
        if (BringsItemsToGiver(q))
            return "Il a fait ce que vous lui avez demandé : réjouissez-vous et invitez-le à vous le remettre. " +
                   "Ne lui reproposez pas cette mission et n'en proposez pas de nouvelle.";
        return $"Il a fait ce que vous lui avez demandé ({Accomplished(q)}) : félicitez-le pour cela.{ReportLine(q)} {NothingToAsk} " +
               "Ne lui reproposez pas cette mission. " + NoNewMission(q);
    }

    /// <summary>
    /// EXPLORE (BUG-20261218-105415): what he saw there (<see cref="ExplorationReport"/>), so that the giver asks about it
    /// and reacts to it. Empty for the other types.
    /// </summary>
    static string ReportLine(JournalQuest q)
    {
        string report = ExplorationReport.Describe(q);
        return string.IsNullOrEmpty(report) ? ""
            : $" Il vient vous rendre compte de ce qu'il a vu. {report} Interrogez-le ou réagissez à ces détails, sans en inventer d'autres.";
    }
}
