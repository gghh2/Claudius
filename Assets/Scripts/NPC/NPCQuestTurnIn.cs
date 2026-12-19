using UnityEngine;

/// <summary>
/// Quest hand-in, in the dialogue (BUG-20261215-215040 / 215244): no key of its own and no world text.
/// - Above the NPC: a small « ? » marker (in its name label, constant screen size, see
///   <see cref="NPCNameDisplay.SetQuestMarker"/>) while the player can hand in a quest here:
///   objectives done for a quest this NPC gave, every item of a FETCH, or the parcel of a
///   DELIVERY this NPC is the recipient of.
/// - Talking to it (E) opens the dialogue with a « Rendre la mission » button
///   (<see cref="NPC"/> → <see cref="DialogueUI.ShowQuestTurnInButton"/>); FETCH and DELIVERY keep
///   their own buttons, which take the items / the parcel.
/// The completion itself (journal, reward, sound, scripted line) is <see cref="CompleteInDialogue"/>.
/// </summary>
public class NPCQuestTurnIn : MonoBehaviour
{
    /// <summary>Seconds between two checks of the marker (inventory and journal are polled, not observed).</summary>
    const float RefreshInterval = 0.5f;

    NPC npc;
    NPCNameDisplay label;
    float nextRefresh;
    bool shown;

    void Start()
    {
        npc = GetComponent<NPC>();
        label = GetComponent<NPCNameDisplay>();
        nextRefresh = Random.value * RefreshInterval; // spread the NPCs over the interval
    }

    void Update()
    {
        if (Time.unscaledTime < nextRefresh) return;
        nextRefresh = Time.unscaledTime + RefreshInterval;
        bool ready = npc != null && (FindReadyQuest(npc) != null || HasDeliveryReady(npc));
        if (ready == shown) return;
        shown = ready;
        if (label == null) label = GetComponent<NPCNameDisplay>();
        if (label != null) label.SetQuestMarker(ready);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Quest))
            Debug.Log($"[QUEST] Marqueur de rendu {(ready ? "affiché" : "retiré")} : {npc.npcName}");
    }

    void OnDisable()
    {
        shown = false;
        if (label != null) label.SetQuestMarker(false);
    }

    // ───────────────────────── Rules ─────────────────────────

    /// <summary>
    /// A quest this NPC gave that the player can hand in now, else null. FETCH: every item carried
    /// (hunted meat counts, see <see cref="FetchItems"/>). DELIVERY is handed to its recipient, never
    /// to the giver (<see cref="HasDeliveryReady"/>). Other types: every objective done.
    /// </summary>
    public static JournalQuest FindReadyQuest(NPC giver)
    {
        if (giver == null || QuestJournal.Instance == null) return null;
        foreach (JournalQuest q in QuestJournal.Instance.GetActiveQuests())
        {
            if (q.giverNPCName != giver.npcName) continue;
            switch (q.questType)
            {
                case QuestType.FETCH:
                    if (!string.IsNullOrEmpty(q.objectName) && FetchItems.Has(q.objectName, q.maxProgress, q.questId)) return q;
                    break;
                case QuestType.DELIVERY:
                    break;
                case QuestType.HUNT:   // the beast is dead and the player carries its trophy (HuntQuestRules)
                    if (q.AreObjectivesComplete && HuntQuestRules.HasProof(q)) return q;
                    break;
                default:
                    if (q.AreObjectivesComplete) return q;
                    break;
            }
        }
        return null;
    }

    /// <summary>This NPC is the recipient of a DELIVERY and the player carries the parcel.</summary>
    public static bool HasDeliveryReady(NPC recipient)
    {
        if (recipient == null || PlayerRegistry.LocalInventory == null || QuestManager.Instance == null) return false;
        QuestObject qo = recipient.GetComponent<QuestObject>();
        if (qo == null || !qo.isDeliveryTarget) return false;
        ActiveQuest quest = QuestManager.Instance.activeQuests.Find(q => q.questId == qo.questId);
        return quest != null && quest.questData != null
               && PlayerRegistry.LocalInventory.HasItemsForQuest(quest.questData.objectName, 1, qo.questId);
    }

    // ───────────────────────── Hand-in ─────────────────────────

    /// <summary>
    /// Hands in a quest with nothing to take from the inventory (every type but FETCH and DELIVERY):
    /// journal (reward, giver memory, hamlet stores, guided start next step) and sound; returns the
    /// giver's line for the dialogue. Null when the quest is no longer ready.
    /// </summary>
    public static string CompleteInDialogue(NPC giver, string questId)
    {
        if (giver == null || QuestJournal.Instance == null) return null;
        JournalQuest quest = QuestJournal.Instance.GetQuest(questId);
        if (quest == null || quest.status != QuestStatus.InProgress || quest.giverNPCName != giver.npcName
            || quest.questType == QuestType.FETCH || quest.questType == QuestType.DELIVERY || !quest.AreObjectivesComplete)
            return null;
        // HUNT: the proof (the beast's trophy) is handed over with the report; none carried, nothing handed in.
        if (quest.questType == QuestType.HUNT && !HuntQuestRules.TryTakeProof(quest)) return null;

        string line = CompletionMessage(giver, quest);
        QuestJournal.Instance.CompleteQuest(questId);
        if (QuestManager.Instance != null)
        {
            QuestManager.Instance.PlayQuestCompleteSoundPublic();
            QuestManager.Instance.CleanupCompletedQuest(questId);
        }
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Quest))
            Debug.Log($"[QUEST] Mission rendue dans le dialogue : {quest.questTitle} ({quest.questType}) à {giver.npcName}");
        return line;
    }

    static string CompletionMessage(NPC giver, JournalQuest quest)
    {
        string who = TextFormatter.FormatName(giver.npcName);
        if (quest.questType == QuestType.OBSERVE)
            return ObserveQuestRules.CompletionMessage(who, quest.objectName);
        if (quest.questType == QuestType.GUIDED)
            return GuidedStartDirector.CompletionLine(who, quest);
        if (quest.questType == QuestType.HUNT)
            return HuntQuestRules.CompletionMessage(who, quest.objectName);
        if (quest.questType == QuestType.EXPLORE)   // BUG-20261218-105415: the player reports what he saw
        {
            string place = string.IsNullOrEmpty(quest.zoneName) ? "là-bas" : $"jusqu'à « {QuestZone.DisplayNameFor(quest.zoneName)} »";
            return $"{who}: Merci d'être allé {place} et d'être revenu m'en parler. Voilà qui m'aide, prenez ceci pour la peine.";
        }

        string role = giver.npcRole != null ? giver.npcRole.ToLowerInvariant() : "";
        switch (role)
        {
            case "marchand":
                return $"{who}: Parfait ! C'est exactement ce que je demandais. Voici votre récompense bien méritée.";
            case "scientifique":
                return $"{who}: Excellent travail ! Cela va enrichir mes recherches sur cette planète. Merci, voyageur !";
            case "garde":
            case "garde impérial": // legacy role of older saves
                return $"{who}: Mission accomplie avec brio, voyageur ! La colonie n'oubliera pas votre aide.";
            default:
                return $"{who}: Merci infiniment ! Vous avez accompli exactement ce que je demandais.";
        }
    }
}
