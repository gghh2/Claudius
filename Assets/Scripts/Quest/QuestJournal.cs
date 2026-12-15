using UnityEngine;
using System.Collections.Generic;
using System.Linq;

[System.Serializable]
public enum QuestStatus
{
    InProgress,
    Completed,
    Failed,
    Cancelled
}

[System.Serializable]
public class JournalQuest
{
    public string questId;
    public string questTitle;
    public string description;
    public string giverNPCName;
    public QuestStatus status;
    public QuestType questType;
    public string zoneName;
    /// <summary>
    /// Nom interne (non formate) de l'objet de quete — source de verite
    /// pour le check d'inventaire (HasItemsForQuest). Avant cette
    /// addition, NPC.CheckForFetchQuestCompletion parsait la description
    /// pour retrouver le nom, ce qui cassait des que la description
    /// contenait un mot generique ou un format inattendu.
    /// </summary>
    public string objectName;
    public int currentProgress;
    public int maxProgress;

    public JournalQuest(QuestToken token, string npcName)
    {
        questId = token.questId;
        // NOUVEAU: Formate la description pour le titre
        questTitle = "Mission: " + TextFormatter.FormatDescription(token.description);
        description = TextFormatter.FormatDescription(token.description);
        giverNPCName = npcName; // IMPORTANT: Ne PAS formater ici, garder le nom original
        status = QuestStatus.InProgress;
        questType = token.questType;
        zoneName = QuestZone.DisplayNameFor(token.zoneName);
        objectName = token.objectName; // brut, sert au matching d'inventaire
        currentProgress = 0;
        maxProgress = token.quantity;
    }
    
    public string GetProgressText()
    {
        // Handle special statuses first
        switch (status)
        {
            case QuestStatus.Completed:
                return "Terminé";
            case QuestStatus.Cancelled:
                return "Annulée";
            case QuestStatus.Failed:
                return "Échouée";
            case QuestStatus.InProgress:
                if (maxProgress > 1)
                    return $"{currentProgress}/{maxProgress}";
                else
                    return "En cours";
            default:
                return "Inconnu";
        }
    }
    
    public string GetStatusText()
    {
        switch (status)
        {
            case QuestStatus.InProgress: return "En cours";
            case QuestStatus.Completed: return "Terminée";
            case QuestStatus.Failed: return "Échouée";
            case QuestStatus.Cancelled: return "Annulée";
            default: return "Inconnu";
        }
    }
    
    /// <summary>Every objective done: the player only has to come back to the giver.</summary>
    public bool AreObjectivesComplete =>
        status == QuestStatus.InProgress && maxProgress > 0 && currentProgress >= maxProgress;

    /// <summary>
    /// Quest state as told to the giver's AI (chat call). Unlike
    /// GetProgressText (« En cours » for any 1-item quest), it says when the
    /// player is coming back with what was asked.
    /// </summary>
    public string GetStatusForAI()
    {
        if (AreObjectivesComplete)
            return "OBJECTIFS ACCOMPLIS — le voyageur revient avec ce que vous lui avez demandé et s'apprête à vous le remettre";
        if (maxProgress > 1)
            return $"en cours ({currentProgress}/{maxProgress})";
        return "en cours, pas encore accomplie";
    }

    public Color GetStatusColor()
    {
        switch (status)
        {
            case QuestStatus.InProgress: return Color.yellow;
            case QuestStatus.Completed: return Color.green;
            case QuestStatus.Failed: return Color.red;
            case QuestStatus.Cancelled: return Color.gray;
            default: return Color.white;
        }
    }
}

public class QuestJournal : MonoBehaviour
{
    public static QuestJournal Instance { get; private set; }

    /// <summary>A quest was completed (after reward and memories). Hamlet stores listen (QuestStoreCredit).</summary>
    public static event System.Action<JournalQuest> QuestCompleted;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => QuestCompleted = null;
    
    [Header("Quest Tracking")]
    public List<JournalQuest> allQuests = new List<JournalQuest>();
    
    [Header("Active Tracking")]
    [SerializeField] private string trackedQuestId = null;
    
    [Header("Debug")]
    public bool debugMode = false;
    
    void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            if (transform.parent != null) transform.SetParent(null);
            DontDestroyOnLoad(gameObject);
        }
        else
        {
            Destroy(gameObject);
        }
    }
    
    void Start()
    {
        // Initialisation
    }
    
    public void AddQuest(QuestToken token, string npcName)
    {
        JournalQuest newQuest = new JournalQuest(token, npcName);
        allQuests.Add(newQuest);
        
        // NOUVEAU : Toujours suivre automatiquement la nouvelle quête
        SetTrackedQuest(newQuest.questId);
        
        // Force le rafraîchissement de l'UI si elle est ouverte
        if (QuestJournalUI.Instance != null && QuestJournalUI.Instance.IsJournalOpen())
        {
            QuestJournalUI.Instance.RefreshCurrentTab();
        }
        
        if (debugMode)
        {
            Debug.Log($"📔 Quête ajoutée au journal: {newQuest.questTitle} (de {npcName})");
            Debug.Log($"📍 Nouvelle quête automatiquement suivie: {newQuest.questTitle}");
        }
    }


    public void UpdateQuestProgress(string questId, int newProgress)
    {
        JournalQuest quest = allQuests.FirstOrDefault(q => q.questId == questId);
        if (quest != null)
        {
            quest.currentProgress = newProgress;
            
            if (debugMode)
                Debug.Log($"📊 Progression mise à jour: {quest.questTitle} ({newProgress}/{quest.maxProgress})");
            
            // Notification visuelle si objectifs accomplis — message au joueur.
            if (newProgress >= quest.maxProgress && quest.status == QuestStatus.InProgress)
            {
                if (NotificationManager.Instance != null)
                    NotificationManager.Instance.ShowSuccess(
                        $"Objectifs accomplis — retournez voir {TextFormatter.FormatName(quest.giverNPCName)}");
                if (debugMode) Debug.Log($"[Quest] Objectifs accomplis pour: {quest.questTitle}");
            }
        }
        else
        {
            if (debugMode)
                Debug.LogWarning($"⚠️ Quête introuvable pour mise à jour: {questId}");
        }
    }


    
    public void CompleteQuest(string questId)
    {
        JournalQuest quest = allQuests.FirstOrDefault(q => q.questId == questId);
        if (quest == null) return;
        bool firstCompletion = quest.status != QuestStatus.Completed;

        quest.status = QuestStatus.Completed;
        quest.currentProgress = quest.maxProgress;

        if (debugMode)
            Debug.Log($"✅ Quête terminée: {quest.questTitle}");

        AdventureJournalExtensions.LogQuestCompleted(quest.description);

        if (PlayerWallet.Instance != null)
        {
            int reward = QuestRewardScale.GetReward(quest.questType, quest.maxProgress);
            if (reward > 0) PlayerWallet.Instance.AddCredits(reward);
        }

        // Memoire de transaction pour le PNJ donneur : il doit se souvenir
        // a la prochaine conversation que cette mission est ACCOMPLIE (pas
        // au conditionnel). Different de la rumeur (qui circule entre PNJ
        // tiers). Different du report EXPLORE (qui est un long narratif
        // injecte plus tot via OnMarkerExplored).
        InjectGiverCompletionMemory(quest);

        // Rumeur : les PNJ alentours apprennent que le voyageur a accompli
        // une mission. À la prochaine convo, l'un d'eux peut le mentionner.
        if (RumorPool.Instance != null && quest.questType != QuestType.GUIDED) // a lesson is no news
        {
            string giver = TextFormatter.FormatName(quest.giverNPCName ?? "un mystérieux contact");
            RumorPool.Instance.AddRumor("quest_" + quest.questId,
                $"Le voyageur a terminé une mission pour {giver} : {quest.description}.");
        }

        if (firstCompletion) QuestCompleted?.Invoke(quest);
    }

    /// <summary>
    /// Injecte un fait court dans le contexte IA du PNJ donneur pour qu'il
    /// se souvienne, a la prochaine conversation, que la mission est
    /// terminee (et pas au conditionnel comme « si tu avais... »).
    /// </summary>
    void InjectGiverCompletionMemory(JournalQuest quest)
    {
        if (AIDialogueManager.Instance == null) return;
        if (string.IsNullOrEmpty(quest.giverNPCName)) return; // TREASURE / pas de giver

        string desc = quest.description; // deja formate au constructeur de JournalQuest
        string fact = null;

        switch (quest.questType)
        {
            case QuestType.FETCH:
                // Le joueur a apporte les items demandes. Cas le plus visible
                // du bug observe avec Arcan/cristaux d'energie (2026-05-27).
                fact = $"Le voyageur vient de vous remettre ce que vous lui aviez demande : {desc}. " +
                       "Vous l'avez accepte avec gratitude. La mission est CLOSE — n'en reparlez plus " +
                       "comme d'une chose a faire ou au conditionnel, c'est ACCOMPLI.";
                break;
            case QuestType.DELIVERY:
                fact = $"Le voyageur a accompli la livraison que vous lui aviez confiee : {desc}. " +
                       "Vous savez que c'est fait. Mission CLOSE.";
                break;
            case QuestType.TALK:
                fact = $"Le voyageur a transmis votre message dans le cadre de : {desc}. Mission CLOSE.";
                break;
            case QuestType.EXPLORE:
                // EXPLORE recoit deja un report flavor via QuestManager.
                // OnMarkerExplored ; ici on confirme juste le statut clos.
                fact = $"L'exploration que vous aviez confiee au voyageur ({desc}) est TERMINEE.";
                break;
            case QuestType.INTERACT:
                fact = $"Le voyageur a realise l'action que vous lui aviez demandee : {desc}. Mission CLOSE.";
                break;
            case QuestType.ESCORT:
                fact = $"L'escorte demandee est terminee : {desc}. Mission CLOSE.";
                break;
            case QuestType.OBSERVE:
                fact = ObserveQuestRules.GiverMemoryFact(desc);
                break;
            default:
                fact = $"Le voyageur a accompli la mission : {desc}. Elle est CLOSE.";
                break;
        }

        AIDialogueManager.Instance.InjectContextForNPC(quest.giverNPCName, fact);
    }
    
    public List<JournalQuest> GetActiveQuests()
    {
        return allQuests.Where(q => q.status == QuestStatus.InProgress).ToList();
    }
    
    /// <summary>Ongoing quest given by this NPC (exact name), else null.</summary>
    public JournalQuest GetActiveQuestFrom(string npcName)
    {
        if (string.IsNullOrEmpty(npcName)) return null;
        return allQuests.FirstOrDefault(q => q.status == QuestStatus.InProgress && q.giverNPCName == npcName);
    }

    public List<JournalQuest> GetCompletedQuests()
    {
        return allQuests.Where(q => q.status == QuestStatus.Completed).ToList();
    }
    
    public List<JournalQuest> GetCancelledQuests()
    {
        return allQuests.Where(q => q.status == QuestStatus.Cancelled).ToList();
    }
    
    public JournalQuest GetQuest(string questId)
    {
        return allQuests.FirstOrDefault(q => q.questId == questId);
    }
    
    public void CancelQuest(string questId)
    {
        JournalQuest quest = allQuests.FirstOrDefault(q => q.questId == questId);
        if (quest != null && quest.status == QuestStatus.InProgress)
        {
            quest.status = QuestStatus.Cancelled;
            
            if (debugMode)
                Debug.Log($"❌ Quête annulée: {quest.questTitle}");
            
            // Nettoie la quête active dans le QuestManager
            if (QuestManager.Instance != null)
            {
                QuestManager.Instance.CancelQuest(questId);
            }
            
            // Met à jour la quête suivie si c'était celle-ci
            if (trackedQuestId == questId)
            {
                UpdateTrackedQuestAfterCompletion(questId);
            }
            
            // Force le rafraîchissement de l'UI si elle est ouverte
            if (QuestJournalUI.Instance != null && QuestJournalUI.Instance.IsJournalOpen())
            {
                QuestJournalUI.Instance.RefreshCurrentTab();
            }
        }
    }
    
    [ContextMenu("Show All Quests")]
    public void ShowAllQuests()
    {
        Debug.Log($"=== JOURNAL DE QUÊTES ({allQuests.Count} total) ===");
        foreach (JournalQuest quest in allQuests)
        {
            string tracked = quest.questId == trackedQuestId ? " [SUIVIE]" : "";
            Debug.Log($"{quest.questTitle} - {quest.GetStatusText()} - {quest.GetProgressText()} (de {quest.giverNPCName}){tracked}");
        }
    }
    
    /// <summary>
    /// Clear all quests from the journal
    /// </summary>
    public void ClearAllQuests()
    {
        allQuests.Clear();
        trackedQuestId = null;
        
        if (debugMode)
            Debug.Log("📔 Journal de quêtes vidé");
    }
    
    // Nouvelle méthode pour définir la quête suivie
    public void SetTrackedQuest(string questId)
    {
        JournalQuest quest = allQuests.FirstOrDefault(q => q.questId == questId && q.status == QuestStatus.InProgress);
        if (quest != null)
        {
            trackedQuestId = questId;
            if (debugMode)
                Debug.Log($"Quête suivie: {quest.questTitle}");
            
            // Rafraîchir les marqueurs
            if (QuestMarkerSystem.Instance != null)
                QuestMarkerSystem.Instance.RefreshMarkers();
        }
    }
    
    // Récupérer la quête actuellement suivie
    public JournalQuest GetTrackedQuest()
    {
        if (string.IsNullOrEmpty(trackedQuestId))
            return null;
            
        return allQuests.FirstOrDefault(q => q.questId == trackedQuestId && q.status == QuestStatus.InProgress);
    }
    
    // Vérifier si une quête est suivie
    public bool IsQuestTracked(string questId)
    {
        return trackedQuestId == questId;
    }
    
    /// <summary>
    /// Met à jour automatiquement la quête suivie après qu'une quête soit terminée
    /// </summary>
    public void UpdateTrackedQuestAfterCompletion(string completedQuestId)
    {
        // Si la quête terminée était celle suivie
        if (trackedQuestId == completedQuestId)
        {
            // Trouve la première quête active pour la suivre automatiquement
            JournalQuest nextQuest = allQuests.FirstOrDefault(q => 
                q.status == QuestStatus.InProgress && 
                q.questId != completedQuestId);
            
            if (nextQuest != null)
            {
                SetTrackedQuest(nextQuest.questId);
                
                if (debugMode)
                    Debug.Log($"📍 Quête suivante automatiquement suivie: {nextQuest.questTitle}");
            }
            else
            {
                // Plus aucune quête active
                trackedQuestId = null;
                
                if (debugMode)
                    Debug.Log("📍 Plus aucune quête active à suivre");
            }
            
            // Rafraîchir les marqueurs
            if (QuestMarkerSystem.Instance != null)
                QuestMarkerSystem.Instance.RefreshMarkers();
        }
    }


}