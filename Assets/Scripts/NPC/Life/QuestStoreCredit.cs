using System.Linq;
using UnityEngine;

/// <summary>
/// Closes the loop of shortage-driven quests (Lot 3): when a FETCH or DELIVERY quest whose
/// object is a store good (<see cref="QuestStoreYield"/>) is completed, the goods enter a hamlet
/// store. FETCH: the giver's hamlet. DELIVERY: moved from the giver's hamlet (what it still has)
/// to the recipient's hamlet; nothing when both live in the same hamlet or the recipient has none.
/// </summary>
public static class QuestStoreCredit
{
    /// <summary>HamletStores source. The game has no player name: the player is « le voyageur ».</summary>
    public const string Source = "quête : voyageur";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Hook()
    {
        QuestJournal.QuestCompleted -= OnQuestCompleted;
        QuestJournal.QuestCompleted += OnQuestCompleted;
    }

    static void OnQuestCompleted(JournalQuest quest)
    {
        if (quest == null || (quest.questType != QuestType.FETCH && quest.questType != QuestType.DELIVERY)) return;
        if (!QuestStoreYield.TryResolve(quest.objectName, out HamletResource res, out float perItem)) return;

        HamletStores giverStore = StoreOf(quest.giverNPCName);
        if (quest.questType == QuestType.FETCH)
        {
            Credit(giverStore, res, Mathf.Max(1, quest.maxProgress) * perItem, quest.giverNPCName);
            return;
        }

        HamletStores recipientStore = StoreOf(RecipientOf(quest.questId));
        if (recipientStore == null || recipientStore == giverStore) return;
        int units = Mathf.RoundToInt(perItem);
        if (giverStore != null)
        {
            int taken = Mathf.Min(units, giverStore.Amount(res));
            if (taken > 0) giverStore.TryTake(res, taken, Source);
        }
        Credit(recipientStore, res, units, quest.giverNPCName);
    }

    static void Credit(HamletStores store, HamletResource res, float units, string giver)
    {
        if (store == null) return;
        float levelBefore = store.Level01(res);
        int stored = store.Add(res, units, Source);
        // The hamlet's regard (SPEC_reputation), weighed by how much it needed it.
        ReputationSources.OnStoreCredited(store, res, stored, levelBefore, giver);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[Hamlet] {store.DisplayName} : +{stored} {HamletStores.Label(res)} ({Source})");
        if (stored > 0 && NotificationManager.Instance != null)
            NotificationManager.Instance.ShowInfo($"Réserves de « {store.DisplayName} » : +{stored} {HamletStores.Label(res)}.");
    }

    static HamletStores StoreOf(string npcName)
    {
        NPCRoutine routine = string.IsNullOrEmpty(npcName) ? null : NPCRoutine.Find(npcName);
        return routine != null && routine.IsReady ? HamletStores.Get(routine.HamletZoneId) : null;
    }

    /// <summary>DELIVERY recipient: still in QuestManager when the journal completes the quest.</summary>
    static string RecipientOf(string questId)
    {
        if (QuestManager.Instance == null) return null;
        ActiveQuest active = QuestManager.Instance.activeQuests.FirstOrDefault(q => q.questId == questId);
        return active != null && active.questData != null ? active.questData.targetName : null;
    }
}
