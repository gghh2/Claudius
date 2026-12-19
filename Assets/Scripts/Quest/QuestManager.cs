using UnityEngine;
using System.Collections.Generic;
using System.Linq;

[System.Serializable]
public class ActiveQuest
{
    public string questId;
    public QuestToken questData;
    public bool isCompleted = false;
    public int currentProgress = 0;
    public List<GameObject> spawnedObjects = new List<GameObject>();
    // PNJ existants en scène réutilisés comme cible de quête (TALK/DELIVERY).
    // On les détache du nettoyage Destroy : à la complétion, on retire juste
    // leur QuestObject pour qu'ils reprennent leur rôle initial.
    public List<GameObject> reusedObjects = new List<GameObject>();
    public string giverNPCName;
    public QuestZone targetZone; // Store the exact zone reference
    
    public ActiveQuest(QuestToken token, string npcName)
    {
        questId = token.questId;
        questData = token;
        giverNPCName = npcName;
    }
    
    public void SetTargetZone(QuestZone zone)
    {
        targetZone = zone;
        // Also update the token with the exact zone name
        if (zone != null && !string.IsNullOrEmpty(zone.zoneName))
        {
            questData.zoneName = zone.zoneName;
        }
    }
    
    public QuestZone GetTargetZone()
    {
        return targetZone;
    }
}

/// <summary>
/// Gestionnaire principal du système de quêtes
/// Version factorisée et optimisée
/// </summary>
public class QuestManager : MonoBehaviour
{
    public static QuestManager Instance { get; private set; }
    
    [Header("===== AI CONFIGURATION - Used by AI System =====")]
    
    [Header("Quest Object Prefabs (AI)")]
    [Tooltip("AI SYSTEM - Prefab for collectible items")]
    public GameObject itemPrefab;
    
    [Tooltip("AI SYSTEM - Prefab for temporary NPCs")]
    public GameObject npcPrefab;
    
    [Tooltip("AI SYSTEM - Prefab for interactive terminals")]
    public GameObject terminalPrefab;
    
    [Tooltip("AI SYSTEM - Prefab for exploration markers")]
    public GameObject markerPrefab;
    
    [Space(20)]
    [Header("===== TECHNICAL CONFIGURATION - Not used by AI =====")]
    
    [Header("Quest Sounds")]
    [Tooltip("Sound played when a quest starts")]
    public AudioClip questStartSound;
    
    [Tooltip("Sound played when a quest is completed")]
    public AudioClip questCompleteSound;
    
    [Tooltip("Sound played when collecting a quest item")]
    public AudioClip questItemCollectSound;
    
    [Tooltip("Sound played when cancelling a quest")]
    public AudioClip questCancelSound;
    
    [Header("Sound Volume Settings")]
    [Tooltip("Volume for quest start sound")]
    [Range(0f, 1f)]
    public float questStartVolume = QuestSystemConfig.DefaultQuestStartVolume;
    
    [Tooltip("Volume for quest complete sound")]
    [Range(0f, 1f)]
    public float questCompleteVolume = QuestSystemConfig.DefaultQuestCompleteVolume;
    
    [Tooltip("Volume for quest item collect sound")]
    [Range(0f, 1f)]
    public float questItemCollectVolume = QuestSystemConfig.DefaultQuestItemCollectVolume;
    
    [Tooltip("Volume for quest cancel sound")]
    [Range(0f, 1f)]
    public float questCancelVolume = QuestSystemConfig.DefaultQuestCancelVolume;
    
    [Header("Quest Management")]
    [Tooltip("Technical - Active quest list")]
    public List<ActiveQuest> activeQuests = new List<ActiveQuest>();
    
    [Tooltip("Technical - Maximum concurrent quests")]
    public int maxActiveQuests = QuestSystemConfig.DefaultMaxActiveQuests;
    
    [Header("Debug")]
    [Tooltip("Debug - Show detailed logs")]
    public bool debugMode = true;
    
    // Audio source for playing sounds
    private AudioSource audioSource;
    
    #region Unity Lifecycle
    
    void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            if (transform.parent != null) transform.SetParent(null);
            DontDestroyOnLoad(gameObject);
            InitializeAudioSource();
            FaunaNotebook.Observed += OnFaunaObserved;
            CreatureLife.KilledByHuman += OnCreatureKilledByHuman;
        }
        else
        {
            Destroy(gameObject);
        }
    }
    
    void InitializeAudioSource()
    {
        audioSource = GetComponent<AudioSource>();
        if (audioSource == null)
        {
            audioSource = gameObject.AddComponent<AudioSource>();
        }
    }
    
    #endregion
    
    #region Quest Creation
    
    /// <summary>
    /// Crée une nouvelle quête à partir d'un token
    /// </summary>
    public bool CreateQuestFromToken(QuestToken token, string giverNPCName)
    {
        // Guided start: the mentor gives only her scripted missions while the thread runs (SPEC_debut_de_partie §7).
        if (GuidedStartDirector.BlocksQuestFrom(giverNPCName, token))
        {
            Debug.LogWarning($"[QUEST] Quête refusée : {giverNPCName} est le mentor du début guidé (missions scriptées seulement).");
            return false;
        }

        // Deduplication guard for NEW quests only (the 3-argument overload is
        // the save reload path: it restores what was saved, as is).
        ActiveQuest duplicate = FindEquivalentActiveQuest(token, giverNPCName);
        if (duplicate != null)
        {
            Debug.LogWarning($"[QUEST] Quête refusée (doublon) : « {token.description} » de {giverNPCName} " +
                             $"≡ « {duplicate.questData.description} » de {duplicate.giverNPCName}");
            if (NotificationManager.Instance != null)
                NotificationManager.Instance.ShowInfo(
                    $"Mission déjà en cours : {TextFormatter.FormatDescription(duplicate.questData.description)}");
            return false;
        }
        return CreateQuestFromToken(token, giverNPCName, 0);
    }

    /// <summary>
    /// Active quest equivalent to this token (see <see cref="QuestEquivalence"/>), else null.
    /// </summary>
    public ActiveQuest FindEquivalentActiveQuest(QuestToken token, string giverNPCName)
    {
        return QuestEquivalence.FindEquivalent(activeQuests, token, giverNPCName);
    }
    
    /// <summary>
    /// Crée une nouvelle quête à partir d'un token avec une progression initiale (pour le système de sauvegarde)
    /// </summary>
    public bool CreateQuestFromToken(QuestToken token, string giverNPCName, int initialProgress)
    {
        if (!CanCreateNewQuest())
            return false;
        
        debugMode.LogQuest("[QUEST] Création de quête: {0} (Progress: {1})", token.description, initialProgress);
        
        ActiveQuest newQuest = new ActiveQuest(token, giverNPCName);
        newQuest.currentProgress = initialProgress; // Set initial progress BEFORE creating objects
        
        bool success = CreateQuestByType(newQuest);

        if (success)
        {
            FinalizeQuestCreation(newQuest, token, giverNPCName);

            // Toast uniquement pour les nouvelles quêtes (pas les reload save).
            if (initialProgress == 0 && NotificationManager.Instance != null && !QuestNetSync.QuietApply)   // network: notice « X a accepté » instead
            {
                string title = TextFormatter.FormatDescription(token.description);
                NotificationManager.Instance.ShowSuccess($"Nouvelle mission : {title}");
            }

            if (initialProgress == 0 && !QuestNetSync.QuietApply)   // the shovel goes to the player who accepted
                LendShovelForTreasure(newQuest);
        }

        return success;
    }

    // A TREASURE dig needs the shovel (QuestObject): a player without one gets it from
    // the quest-giver, for good, so a broke player is never stuck. Shops still sell it.
    void LendShovelForTreasure(ActiveQuest quest)
    {
        if (quest.questData.questType != QuestType.TREASURE) return;
        PlayerEquipment equipment = PlayerRegistry.LocalEquipment;
        if (equipment == null || !equipment.Grant(EquipmentCatalog.DiggingShovel)) return;

        if (NotificationManager.Instance != null)
        {
            string giver = string.IsNullOrEmpty(quest.giverNPCName)
                ? "Le donneur de quête" : TextFormatter.FormatName(quest.giverNPCName);
            NotificationManager.Instance.ShowInfo($"{giver} vous prête une pelle de fouille");
        }
    }
    
    bool CanCreateNewQuest()
    {
        if (activeQuests.Count >= maxActiveQuests)
        {
            Debug.LogWarning("Nombre maximum de quêtes actives atteint !");
            return false;
        }
        return true;
    }
    
    bool CreateQuestByType(ActiveQuest quest)
    {
        switch (quest.questData.questType)
        {
            case QuestType.FETCH:
                return CreateFetchQuest(quest);
            case QuestType.DELIVERY:
                return CreateDeliveryQuest(quest);
            case QuestType.EXPLORE:
                return CreateExploreQuest(quest);
            case QuestType.TALK:
                return CreateTalkQuest(quest);
            case QuestType.INTERACT:
                return CreateInteractQuest(quest);
            case QuestType.ESCORT:
                return CreateEscortQuest(quest);
            case QuestType.TREASURE:
                return CreateTreasureQuest(quest);
            case QuestType.OBSERVE:
                return CreateObserveQuest(quest);
            case QuestType.GUIDED:
                return true; // scripted mission: nothing to spawn, progress set by GuidedStartDirector
            case QuestType.HUNT:
                return CreateHuntQuest(quest);
            default:
                Debug.LogError($"Type de quête non supporté: {quest.questData.questType}");
                return false;
        }
    }
    
    void FinalizeQuestCreation(ActiveQuest quest, QuestToken token, string giverNPCName)
    {
        activeQuests.Add(quest);
        
        if (QuestJournal.Instance != null)
        {
            QuestJournal.Instance.AddQuest(token, giverNPCName);
            
            // If the quest is EXPLORE and we have an exact zone name, update the journal
            if (quest.questData.questType == QuestType.EXPLORE && !string.IsNullOrEmpty(quest.questData.zoneName))
            {
                var journalQuest = QuestJournal.Instance.GetQuest(quest.questId);
                if (journalQuest != null)
                {
                    // Keep the exact zone name without formatting
                    journalQuest.zoneName = quest.questData.zoneName;
                    Debug.Log($"[QUEST] Updated journal zone name to exact: {journalQuest.zoneName}");
                }
            }
        }
        else
        {
            Debug.LogError("[QUEST] QuestJournal.Instance est NULL !");
        }
        
        debugMode.LogQuest(QuestSystemConfig.QuestCreatedMessage, token.questId);
        PlaySound(questStartSound, questStartVolume);
    }
    
    #endregion
    
    #region Quest Type Creation Methods - Factorisées
    
    bool CreateFetchQuest(ActiveQuest quest)
    {
        QuestToken token = quest.questData;
        
        // Validation de la quantité
        QuestManagerHelper.ValidateQuantity(token, debugMode);
        
        // Trouve la zone
        QuestZone targetZone = QuestManagerHelper.GetQuestZone(token, QuestObjectType.Item, debugMode);
        if (targetZone == null) return false;
        
        quest.SetTargetZone(targetZone);
        
        // Détermine combien d'objets spawner (tenir compte de la progression existante)
        int objectsToSpawn = token.quantity - quest.currentProgress;
        
        // Si tous les objets ont déjà été collectés, ne rien spawner
        if (objectsToSpawn <= 0)
        {
            debugMode.LogQuest("[FETCH] All items already collected ({0}/{1}), skipping spawn", 
                quest.currentProgress, token.quantity);
            return true; // Return true because the quest is valid, just already progressed
        }
        
        // Spawn les objets
        debugMode.LogQuest("[FETCH] Spawning {0} items of type {1} (Progress: {2}/{3})", 
            objectsToSpawn, token.objectName, quest.currentProgress, token.quantity);
        
        for (int i = 0; i < objectsToSpawn; i++)
        {
            GameObject spawnedItem = targetZone.SpawnQuestObject(itemPrefab, QuestObjectType.Item);
            if (spawnedItem != null)
            {
                QuestManagerHelper.ConfigureQuestObject(spawnedItem, quest, token.objectName, QuestObjectType.Item);
                debugMode.LogQuest("[FETCH] Item {0}/{1} spawned successfully", i + 1, objectsToSpawn);
            }
        }
        
        return quest.spawnedObjects.Count > 0;
    }
    
    bool CreateDeliveryQuest(ActiveQuest quest)
    {
        QuestToken token = quest.questData;

        debugMode.LogQuest("[DELIVERY] Création quête livraison: {0} à {1}", token.objectName, token.targetName);

        // Ajoute l'objet à l'inventaire
        if (!AddItemToInventory(token.objectName, 1, quest.questId))
            return false;

        // Si un PNJ porte déjà ce nom, on le réutilise comme destinataire.
        GameObject existing = QuestManagerHelper.FindExistingNPCByName(token.targetName);
        if (existing != null)
        {
            debugMode.LogQuest("[DELIVERY] PNJ existant réutilisé comme destinataire: {0}", existing.name);
            QuestZone existingZone = QuestManagerHelper.FindClosestZoneTo(existing.transform.position);
            if (existingZone != null) quest.SetTargetZone(existingZone);

            QuestObject qo = existing.GetComponent<QuestObject>() ?? existing.AddComponent<QuestObject>();
            qo.questId = quest.questId;
            qo.objectName = token.targetName;
            qo.objectType = QuestObjectType.NPC;
            qo.isDeliveryTarget = true;
            quest.reusedObjects.Add(existing);
            return true;
        }

        // Trouve la zone
        QuestZone targetZone = QuestManagerHelper.GetQuestZone(token, QuestObjectType.NPC, debugMode);
        if (targetZone == null) return false;

        quest.SetTargetZone(targetZone);

        // Spawn le NPC destinataire
        GameObject deliveryNPC = targetZone.SpawnQuestObject(npcPrefab, QuestObjectType.NPC);
        if (deliveryNPC != null)
        {
            QuestManagerHelper.ConfigureQuestObject(deliveryNPC, quest, token.targetName, QuestObjectType.NPC, true);

            string description = $"Attend la livraison de {token.objectName} de la part de {quest.giverNPCName}";
            QuestManagerHelper.ConfigureNPCComponent(deliveryNPC, token.targetName,
                QuestSystemConfig.DeliveryNPCRole, description, debugMode);

            // Ajoute un indicateur visuel
            NPCNameDisplay nameDisplay = deliveryNPC.GetComponent<NPCNameDisplay>();
            if (nameDisplay != null)
            {
                nameDisplay.SetDisplayName($"{token.targetName} (Destinataire)");
            }

            return true;
        }

        return false;
    }
    
    bool CreateExploreQuest(ActiveQuest quest)
    {
        QuestToken token = quest.questData;
        
        debugMode.LogQuest("[EXPLORE] Création quête exploration: {0}", token.zoneName);
        
        if (markerPrefab == null)
        {
            Debug.LogError("[EXPLORE] markerPrefab est NULL !");
            return false;
        }
        
        if (token.quantity < 1) token.quantity = 1;
        bool explored = quest.currentProgress >= token.quantity;   // reloaded, to report to the giver

        QuestZone targetZone = QuestManagerHelper.GetQuestZone(token, QuestObjectType.Marker, debugMode);
        if (targetZone == null) return explored;   // explored: the quest only waits for the hand-in, no zone needed
        
        // IMPORTANT: Update the token with the exact zone name
        string exactZoneName = targetZone.zoneName;
        if (!string.IsNullOrEmpty(exactZoneName) && exactZoneName != token.zoneName)
        {
            Debug.Log($"[EXPLORE] Updating zone name from '{token.zoneName}' to exact zone '{exactZoneName}'");
            token.zoneName = exactZoneName;
            quest.questData.zoneName = exactZoneName;
        }
        
        quest.SetTargetZone(targetZone);

        // Already explored, to report to the giver (a reloaded save, BUG-20261218-105415): no marker again.
        if (explored)
        {
            debugMode.LogQuest("[EXPLORE] Lieu déjà exploré, à rendre à {0} : pas de marqueur", quest.giverNPCName);
            return true;
        }

        GameObject marker = targetZone.SpawnQuestObject(markerPrefab, QuestObjectType.Marker);
        if (marker != null)
        {
            // Use the exact zone name for the marker
            QuestManagerHelper.ConfigureQuestObject(marker, quest, exactZoneName, QuestObjectType.Marker);
            return true;
        }
        
        return false;
    }
    
    bool CreateTalkQuest(ActiveQuest quest)
    {
        QuestToken token = quest.questData;

        debugMode.LogQuest("[TALK] Création quête dialogue: parler à {0}", token.targetName);

        // Si un PNJ porte déjà ce nom en scène, on le réutilise comme cible
        // (au lieu de rejeter le token ou de spawner un doublon fantôme).
        GameObject existing = QuestManagerHelper.FindExistingNPCByName(token.targetName);
        if (existing != null)
        {
            debugMode.LogQuest("[TALK] PNJ existant réutilisé comme cible: {0}", existing.name);
            QuestZone existingZone = QuestManagerHelper.FindClosestZoneTo(existing.transform.position);
            if (existingZone != null) quest.SetTargetZone(existingZone);

            QuestObject qo = existing.GetComponent<QuestObject>() ?? existing.AddComponent<QuestObject>();
            qo.questId = quest.questId;
            qo.objectName = token.targetName;
            qo.objectType = QuestObjectType.NPC;
            qo.isDeliveryTarget = false;
            quest.reusedObjects.Add(existing);
            return true;
        }

        QuestZone targetZone = QuestManagerHelper.GetQuestZone(token, QuestObjectType.NPC, debugMode);
        if (targetZone == null) return false;

        quest.SetTargetZone(targetZone);

        GameObject npc = targetZone.SpawnQuestObject(npcPrefab, QuestObjectType.NPC);
        if (npc != null)
        {
            QuestManagerHelper.ConfigureQuestObject(npc, quest, token.targetName, QuestObjectType.NPC);

            string description = $"Une personne importante pour votre quête. {quest.giverNPCName} vous a demandé de lui parler.";
            QuestManagerHelper.ConfigureNPCComponent(npc, token.targetName,
                QuestSystemConfig.TalkNPCRole, description, debugMode);

            return true;
        }

        return false;
    }
    
    bool CreateInteractQuest(ActiveQuest quest)
    {
        QuestToken token = quest.questData;
        
        debugMode.LogQuest("[INTERACT] Création quête interaction: {0}", token.objectName);
        
        QuestZone targetZone = QuestManagerHelper.GetQuestZone(token, QuestObjectType.InteractableObject, debugMode);
        if (targetZone == null) return false;
        
        quest.SetTargetZone(targetZone);
        
        GameObject terminal = targetZone.SpawnQuestObject(terminalPrefab, QuestObjectType.InteractableObject);
        if (terminal != null)
        {
            QuestManagerHelper.ConfigureQuestObject(terminal, quest, token.objectName, QuestObjectType.InteractableObject);
            
            // Si c'est un NPC interactif
            if (terminal.GetComponent<NPC>() != null)
            {
                string description = "Un objet à examiner pour votre quête.";
                QuestManagerHelper.ConfigureNPCComponent(terminal, token.objectName, 
                    QuestSystemConfig.InteractNPCRole, description, debugMode);
            }
            
            return true;
        }
        
        return false;
    }
    
    bool CreateEscortQuest(ActiveQuest quest)
    {
        // TODO: Implémentation spécifique pour l'escorte
        return CreateTalkQuest(quest);
    }

    /// <summary>
    /// OBSERVE : rien a faire apparaitre. La zone (facultative) sert au
    /// marqueur ; la completion vient du carnet de faune (OnFaunaObserved).
    /// </summary>
    bool CreateObserveQuest(ActiveQuest quest)
    {
        if (!string.IsNullOrEmpty(quest.questData.zoneName))
        {
            QuestZone zone = QuestZone.FindById(quest.questData.zoneName);
            if (zone != null) quest.SetTargetZone(zone);
        }
        debugMode.LogQuest("[QUEST] Quête OBSERVE : {0}", quest.questData.description);
        return true;
    }

    bool CreateTreasureQuest(ActiveQuest quest)
    {
        QuestToken token = quest.questData;

        debugMode.LogQuest("[TREASURE] Création quête trésor: {0}", token.objectName);

        if (markerPrefab == null)
        {
            Debug.LogError("[TREASURE] markerPrefab est NULL !");
            return false;
        }

        // Reloaded quest: keep its saved zone (a fresh random zone would point the
        // HUD away from the restored dig spot). New quest: a random zone that
        // supports markers is the envelope for the spawn point.
        QuestZone hostZone = !string.IsNullOrEmpty(token.zoneName) ? QuestZone.FindById(token.zoneName) : null;
        if (hostZone != null && !hostZone.supportedObjects.Contains(QuestObjectType.Marker)) hostZone = null;
        if (hostZone == null && QuestZoneManager.Instance != null)
            hostZone = QuestZoneManager.Instance.GetRandomTreasureZone(); // wild ruins first

        if (hostZone == null)
        {
            Debug.LogError("[TREASURE] Aucune zone supportant Marker — impossible de placer le trésor");
            return false;
        }

        GameObject marker = hostZone.SpawnQuestObject(markerPrefab, QuestObjectType.Marker);
        if (marker == null && QuestZoneManager.Instance != null)
        {
            // The saved zone has no usable spawn point (e.g. all in water): any marker
            // zone will do — a reload moves the spot back and re-anchors the zone.
            hostZone = QuestZoneManager.Instance.GetRandomZoneForObject(QuestObjectType.Marker);
            if (hostZone != null) marker = hostZone.SpawnQuestObject(markerPrefab, QuestObjectType.Marker);
        }
        if (hostZone != null) quest.SetTargetZone(hostZone);

        if (marker != null)
        {
            QuestManagerHelper.ConfigureQuestObject(marker, quest, token.objectName, QuestObjectType.Marker);
            return true;
        }

        return false;
    }
    
    /// <summary>
    /// Save restore: the dig spot was moved back to its saved position — the
    /// quest's target zone becomes the zone holding it (heals saves where the two
    /// had drifted apart). No-op for other quest types.
    /// </summary>
    public void AnchorTreasureZoneOnDigSpot(ActiveQuest quest)
    {
        if (quest == null || quest.questData.questType != QuestType.TREASURE) return;
        GameObject spot = quest.spawnedObjects.FirstOrDefault(o => o != null);
        if (spot == null) return;

        QuestZone best = null;
        float bestScore = float.MaxValue;
        foreach (QuestZone zone in FindObjectsByType<QuestZone>(FindObjectsSortMode.None))
        {
            if (!zone.supportedObjects.Contains(QuestObjectType.Marker)) continue;
            // Distance to the zone's edge: a spot inside a zone scores <= 0.
            float score = Vector3.Distance(zone.transform.position, spot.transform.position) - zone.spawnRadius;
            if (score < bestScore) { bestScore = score; best = zone; }
        }
        if (best == null || best == quest.GetTargetZone()) return;

        quest.SetTargetZone(best);
        if (QuestJournal.Instance != null)
        {
            JournalQuest journalQuest = QuestJournal.Instance.GetQuest(quest.questId);
            if (journalQuest != null) journalQuest.zoneName = QuestZone.DisplayNameFor(best.zoneName);
        }
        debugMode.LogQuest("[TREASURE] Zone recalée sur le lieu de fouille : {0}", best.zoneName);
    }

    #endregion
    
    #region Quest Events

    /// <summary>GUIDED missions: progress computed by GuidedStartDirector (journal and marker follow).</summary>
    public void SetGuidedProgress(string questId, int progress)
    {
        ActiveQuest quest = GetActiveQuest(questId);
        if (quest == null || quest.questData.questType != QuestType.GUIDED) return;
        quest.currentProgress = Mathf.Clamp(progress, 0, quest.questData.quantity);
        if (QuestJournal.Instance != null) QuestJournal.Instance.UpdateQuestProgress(questId, quest.currentProgress);
    }
    
    /// <summary>
    /// Appelé quand un objet de quête est collecté
    /// </summary>
    public void OnObjectCollected(string questId, string objectName)
    {
        ActiveQuest quest = GetActiveQuest(questId);
        if (quest == null) return;
        
        quest.currentProgress++;
        debugMode.LogQuest(QuestSystemConfig.QuestProgressMessage, questId, quest.currentProgress, quest.questData.quantity);
        
        UpdateQuestProgress(quest);
        
        if (IsQuestObjectivesComplete(quest))
        {
            HandleQuestObjectivesComplete(quest);
        }
    }
    
    /// <summary>
    /// Appelé quand un objet de quête est interagi
    /// </summary>
    public void OnObjectInteracted(string questId, string objectName)
    {
        ActiveQuest quest = GetActiveQuest(questId);
        if (quest == null) return;
        
        switch (quest.questData.questType)
        {
            case QuestType.DELIVERY:
                Debug.Log("[QUEST] Quête DELIVERY - En attente de livraison via UI");
                break;
            case QuestType.TALK:
                // Chaîne de quête : on signale au PNJ cible que le voyageur
                // vient de la part du donneur, ce qui pousse l'IA d'analyse à
                // lui proposer une mission de prolongement (selon contexte).
                if (AIDialogueManager.Instance != null
                    && !string.IsNullOrEmpty(quest.questData.targetName)
                    && !string.IsNullOrEmpty(quest.giverNPCName))
                {
                    string giverFormatted = TextFormatter.FormatName(quest.giverNPCName);
                    AIDialogueManager.Instance.InjectContextForNPC(
                        quest.questData.targetName,
                        $"Le voyageur vient vous voir de la part de {giverFormatted}. " +
                        "Si vous avez vous-même un besoin ou un service à demander, " +
                        "c'est l'occasion de lui proposer une mission.");
                }
                CompleteQuestWithoutDestruction(quest);
                break;
            case QuestType.FETCH:
                OnObjectCollected(questId, objectName);
                break;
            default:
                CompleteQuest(quest);
                break;
        }
    }
    
    /// <summary>
    /// Appelé quand un marqueur est exploré
    /// </summary>
    public void OnMarkerExplored(string questId, string objectName)
    {
        ActiveQuest quest = GetActiveQuest(questId);
        if (quest != null)
        {
            // EXPLORE (BUG-20261218-105415): the place is seen, the quest is not over. The player goes back to the
            // giver to report (« ? » over it, « Rendre la mission » in the dialogue, NPCQuestTurnIn), the reward
            // comes then; what he saw is told to the giver's AI then (ExplorationReport via QuestTurnInPrompt).
            // A quest without a giver has nobody to report to: done on the spot.
            if (quest.questData.questType == QuestType.EXPLORE && !string.IsNullOrEmpty(quest.giverNPCName))
            {
                MarkExplored(quest);
                return;
            }
            if (quest.questData.questType == QuestType.TREASURE
                && NotificationManager.Instance != null && !QuestNetSync.QuietApply)   // a client's dig: his toast (lot mp_requetes_3)
            {
                NotificationManager.Instance.ShowSuccess($"Trésor déterré : {TextFormatter.FormatName(quest.questData.objectName)}");
            }

            CompleteQuest(quest);
        }
    }

    /// <summary>EXPLORE: every objective done, the quest waits for the report to the giver (journal, HUD marker to the giver).</summary>
    void MarkExplored(ActiveQuest quest)
    {
        if (quest.questData.quantity < 1) quest.questData.quantity = 1;
        quest.currentProgress = quest.questData.quantity;
        if (QuestJournal.Instance != null)
        {
            JournalQuest journalQuest = QuestJournal.Instance.GetQuest(quest.questId);
            if (journalQuest != null && journalQuest.maxProgress < 1) journalQuest.maxProgress = 1;   // older quests
        }
        debugMode.LogQuest("[EXPLORE] Lieu exploré, à rendre à {0} : {1}", quest.giverNPCName, quest.questData.description);
        UpdateQuestProgress(quest);   // journal (« À rendre », toast « retournez voir... »), sound, markers
    }

    void OnDestroy()
    {
        if (Instance == this)
        {
            FaunaNotebook.Observed -= OnFaunaObserved;
            CreatureLife.KilledByHuman -= OnCreatureKilledByHuman;
        }
    }

    // ───────────────────────── HUNT (HuntQuestRules) ─────────────────────────

    /// <summary>Real seconds between two checks that the beasts of the HUNT quests still live.</summary>
    const float HuntCheckSeconds = 5f;
    /// <summary>Checks in a row that must find the beast gone before the quest is cancelled (a load settling).</summary>
    const int HuntGoneChecks = 3;
    float nextHuntCheck;
    readonly Dictionary<string, int> huntGoneCount = new Dictionary<string, int>();

    /// <summary>
    /// HUNT: nothing to spawn. The beast lives in the ecosystem (territory in targetName); the marker points to
    /// its territory, the kill comes from <see cref="OnCreatureKilledByHuman"/>.
    /// </summary>
    bool CreateHuntQuest(ActiveQuest quest)
    {
        quest.questData.quantity = 1;
        if (quest.currentProgress > 1) quest.currentProgress = 1;
        debugMode.LogQuest("[QUEST] Quête HUNT : {0} (territoire #{1})", quest.questData.description, quest.questData.targetName);
        return true;
    }

    /// <summary>
    /// An animal killed by a human blow (the player or a hamlet hunter): the HUNT quests whose beast it is are
    /// done but for the hand-in (the proof, its trophy, comes from butchering the carcass).
    /// </summary>
    void OnCreatureKilledByHuman(CreatureLife victim, DamageInfo hit)
    {
        foreach (ActiveQuest quest in activeQuests.ToList())
        {
            if (quest.isCompleted || quest.questData == null || quest.questData.questType != QuestType.HUNT) continue;
            if (quest.currentProgress >= quest.questData.quantity || !HuntQuestRules.IsTarget(quest.questData, victim)) continue;
            quest.currentProgress = quest.questData.quantity;
            huntGoneCount.Remove(quest.questId);
            debugMode.LogQuest("[QUEST] Bête de la quête HUNT abattue ({0}) : {1}", hit.source, quest.questData.description);
            UpdateQuestProgress(quest);   // journal (toast « Bête abattue — dépecez-la... »), sound, markers -> the giver
        }
    }

    void Update()
    {
        if (Time.unscaledTime < nextHuntCheck) return;
        nextHuntCheck = Time.unscaledTime + HuntCheckSeconds;
        CheckHuntTargets();
    }

    /// <summary>
    /// A HUNT quest whose beast can no longer be killed (eaten, old age, killed far away by an abstract hunt,
    /// territory empty) is cancelled cleanly, with a toast: never an impossible quest left in the journal.
    /// </summary>
    void CheckHuntTargets()
    {
        foreach (ActiveQuest quest in activeQuests.ToList())
        {
            if (quest.isCompleted || quest.questData == null || quest.questData.questType != QuestType.HUNT) continue;
            if (quest.currentProgress >= quest.questData.quantity || !HuntQuestRules.TargetGone(quest.questData))
            {
                huntGoneCount.Remove(quest.questId);
                continue;
            }
            huntGoneCount.TryGetValue(quest.questId, out int n);
            if (++n < HuntGoneChecks) { huntGoneCount[quest.questId] = n; continue; }
            huntGoneCount.Remove(quest.questId);
            Debug.Log($"[QUEST] Quête HUNT sans objet (bête disparue) : {quest.questData.description}");
            if (NotificationManager.Instance != null) NotificationManager.Instance.ShowWarning(HuntQuestRules.GoneNotice(quest));
            if (QuestJournal.Instance != null) QuestJournal.Instance.CancelQuest(quest.questId);   // also QuestManager.CancelQuest
            else CancelQuest(quest.questId);
        }
    }

    /// <summary>
    /// Observation enregistree dans le carnet de faune : remplit les quetes
    /// OBSERVE correspondantes. Le joueur va ensuite les rendre au donneur (F).
    /// </summary>
    void OnFaunaObserved(FaunaObservation observation)
    {
        foreach (ActiveQuest quest in activeQuests.ToList())
        {
            if (quest.isCompleted || quest.questData.questType != QuestType.OBSERVE) continue;
            if (quest.currentProgress >= quest.questData.quantity) continue;
            if (!ObserveQuestRules.Matches(quest.questData, observation)) continue;

            quest.currentProgress = quest.questData.quantity;
            debugMode.LogQuest("[QUEST] Observation accomplie : {0}", quest.questData.description);
            UpdateQuestProgress(quest);
        }
    }
    
    #endregion
    
    #region Quest Completion
    
    /// <summary>
    /// Complète une quête et nettoie les ressources
    /// </summary>
    void CompleteQuest(ActiveQuest quest)
    {
        quest.isCompleted = true;
        Debug.Log($"[QUEST] Quête terminée: {quest.questData.description}");
        
        UpdateJournalAndUI(quest.questId);
        PlaySound(questCompleteSound, questCompleteVolume);
        CleanupCompletedQuest(quest.questId);
    }
    
    /// <summary>
    /// Complète une quête sans détruire les objets (pour TALK)
    /// </summary>
    void CompleteQuestWithoutDestruction(ActiveQuest quest)
    {
        quest.isCompleted = true;
        Debug.Log($"[QUEST] Quête terminée (sans destruction): {quest.questData.description}");
        
        UpdateJournalAndUI(quest.questId);
        PlaySound(questCompleteSound, questCompleteVolume);
        
        // Retire de la liste sans détruire
        activeQuests.Remove(quest);
        
        // Met à jour le suivi
        if (QuestJournal.Instance != null)
        {
            QuestJournal.Instance.UpdateTrackedQuestAfterCompletion(quest.questId);
        }
    }
    
    /// <summary>
    /// Nettoie une quête complétée
    /// </summary>
    public void CleanupCompletedQuest(string questId)
    {
        ActiveQuest quest = GetActiveQuest(questId);
        if (quest == null) return;

        // Détruit les objets fraîchement spawnés pour la quête.
        foreach (GameObject obj in quest.spawnedObjects)
        {
            if (obj != null) Destroy(obj);
        }

        // Pour les PNJ existants réutilisés : ne pas détruire, juste retirer
        // le composant QuestObject pour qu'ils reprennent leur rôle initial.
        foreach (GameObject obj in quest.reusedObjects)
        {
            QuestManagerHelper.DetachReusedNPC(obj);
        }

        // Nettoie le mapping
        ActiveQuestExtensions.ClearZoneMapping(questId);
        
        // Retire de la liste
        activeQuests.Remove(quest);
        
        // Met à jour le suivi
        if (QuestJournal.Instance != null)
        {
            QuestJournal.Instance.UpdateTrackedQuestAfterCompletion(questId);
        }
        
        debugMode.LogQuest(QuestSystemConfig.QuestCleanedMessage, questId);
    }
    
    #endregion
    
    #region Quest Management
    
    /// <summary>
    /// Annule une quête active
    /// </summary>
    public void CancelQuest(string questId)
    {
        ActiveQuest quest = GetActiveQuest(questId);
        if (quest == null) return;

        // Nettoie les objets
        foreach (GameObject obj in quest.spawnedObjects)
        {
            if (obj != null) Destroy(obj);
        }
        foreach (GameObject obj in quest.reusedObjects)
        {
            QuestManagerHelper.DetachReusedNPC(obj);
        }

        // Nettoie le mapping
        ActiveQuestExtensions.ClearZoneMapping(questId);
        
        // Retire les objets de l'inventaire si nécessaire
        if (quest.questData.questType == QuestType.DELIVERY && PlayerRegistry.LocalInventory != null)
        {
            PlayerRegistry.LocalInventory.RemoveQuestItem(quest.questData.objectName, questId);
        }
        
        activeQuests.Remove(quest);
        debugMode.LogQuest("[QUEST] Quête annulée: {0}", questId);
        PlaySound(questCancelSound, questCancelVolume);
    }
    
    /// <summary>
    /// Nettoie toutes les quêtes actives
    /// </summary>
    public void ClearAllQuests()
    {
        foreach (ActiveQuest quest in activeQuests)
        {
            foreach (GameObject obj in quest.spawnedObjects)
            {
                if (obj != null) Destroy(obj);
            }
            foreach (GameObject obj in quest.reusedObjects)
            {
                QuestManagerHelper.DetachReusedNPC(obj);
            }
        }

        activeQuests.Clear();
        Debug.Log("Toutes les quêtes ont été nettoyées");
    }
    
    #endregion
    
    #region Helper Methods
    
    ActiveQuest GetActiveQuest(string questId)
    {
        return activeQuests.FirstOrDefault(q => q.questId == questId);
    }
    
    /// <summary>
    /// Public method to get active quest (for SaveSystem)
    /// </summary>
    public ActiveQuest GetActiveQuestPublic(string questId)
    {
        return GetActiveQuest(questId);
    }
    
    bool AddItemToInventory(string itemName, int quantity, string questId)
    {
        if (PlayerRegistry.LocalInventory != null)
        {
            PlayerRegistry.LocalInventory.AddItem(itemName, quantity, questId);
            debugMode.LogQuest("[INVENTORY] Objet '{0}' ajouté", itemName);
            return true;
        }
        
        Debug.LogError("[INVENTORY] PlayerRegistry.LocalInventory non trouvé !");
        return false;
    }
    
    void UpdateQuestProgress(ActiveQuest quest)
    {
        if (QuestJournal.Instance != null)
        {
            QuestJournal.Instance.UpdateQuestProgress(quest.questId, quest.currentProgress);
        }
        
        PlaySound(questItemCollectSound, questItemCollectVolume);
        
        if (QuestMarkerSystem.Instance != null)
        {
            QuestMarkerSystem.Instance.RefreshMarkers();
        }
    }
    
    bool IsQuestObjectivesComplete(ActiveQuest quest)
    {
        return quest.currentProgress >= quest.questData.quantity;
    }
    
    void HandleQuestObjectivesComplete(ActiveQuest quest)
    {
        Debug.Log(string.Format(QuestSystemConfig.QuestCompletedMessage, quest.giverNPCName));
    }
    
    void UpdateJournalAndUI(string questId)
    {
        if (QuestJournal.Instance != null)
        {
            QuestJournal.Instance.CompleteQuest(questId);
        }
        
        if (QuestMarkerSystem.Instance != null)
        {
            QuestMarkerSystem.Instance.RefreshMarkers();
        }
    }
    
    void PlaySound(AudioClip clip, float volume)
    {
        // Quests rebuilt from a save are not new: no sound (one per quest otherwise).
        if (clip != null && audioSource != null && !RestoreScope.Active)
        {
            audioSource.PlayOneShot(clip, volume);
        }
    }
    
    #endregion
    
    #region Public Sound Methods
    
    public void PlayQuestCompleteSoundPublic()
    {
        PlaySound(questCompleteSound, questCompleteVolume);
    }
    
    #endregion
    
    #region Debug
    
    [ContextMenu("Debug AI Fields")]
    public void DebugAIFields()
    {
        Debug.Log("=== AI PREFABS for QuestManager ===");
        Debug.Log($"Item Prefab: {(itemPrefab != null ? itemPrefab.name : "NOT SET")}");
        Debug.Log($"NPC Prefab: {(npcPrefab != null ? npcPrefab.name : "NOT SET")}");
        Debug.Log($"Terminal Prefab: {(terminalPrefab != null ? terminalPrefab.name : "NOT SET")}");
        Debug.Log($"Marker Prefab: {(markerPrefab != null ? markerPrefab.name : "NOT SET")}");
        Debug.Log("====================================");
    }
    
    #endregion
}
