using UnityEngine;
using System.Linq;
using System.Collections;

public class NPC : MonoBehaviour
{
    [Header("===== NPC Configuration =====")]
    
    [Header("NPC Identity")]
    [Tooltip("NPC name displayed in dialogues")]
    public string npcName = "Alien Trader";
    
    [Tooltip("Role determines personality and dialogue style")]
    public string npcRole = "Trader";
    
    [Header("NPC Description")]
    [Tooltip("Detailed description for AI dialogue generation")]
    [TextArea(2, 4)]
    public string npcDescription = "Un marchand alien qui vend des équipements spatiaux";
    
    [Header("Interaction Settings")]
    [Tooltip("Distance at which player can interact")]
    public float interactionRange = 3f;
    
    [Header("Visual Settings")]
    [Tooltip("NPC color (optional - for visual differentiation)")]
    public Color npcColor = Color.white;
    
    private Transform player;
    private bool playerInRange = false;
    private bool promptShown = false;
    private bool promptFirstPerson; // view the prompt was last shown for
    private bool promptPad;         // device the prompt's keys were named for
    private Renderer npcRenderer;

    void Awake()
    {
        // Tout NPC peut potentiellement avoir une boutique : un composant
        // Shop vide est ajoute par defaut. Le ShopCatalogGenerator le
        // remplira au lancement (en arriere-plan, trie par distance). Tant
        // que le catalogue est vide, [B] n'est pas propose au joueur (cf.
        // ShowInteractionPrompt) et l'IA ne croit pas etre un marchand.
        if (GetComponent<Shop>() == null)
            gameObject.AddComponent<Shop>();

        // Faune : les creatures chasseuses poursuivent les PNJ (sans effet),
        // qui les fuient. Deja sur NPC_Template ; ajoutes ici pour les PNJ
        // poses a la main dans les scenes. Fuir suppose un NPCMovement.
        if (GetComponent<NPCMovement>() != null && GetComponent<NPCThreatResponse>() == null)
            gameObject.AddComponent<NPCThreatResponse>();
        if (GetComponent<NPCHuntTarget>() == null)
            gameObject.AddComponent<NPCHuntTarget>();

        // Humanoid body (replaces the placeholder cube), seeded by npcName.
        if (GetComponent<NPCAppearance>() == null)
            gameObject.AddComponent<NPCAppearance>();

        // Daily life (idle, stroll, visits, chats, night rest).
        if (GetComponent<NPCMovement>() != null && GetComponent<NPCRoutine>() == null)
            gameObject.AddComponent<NPCRoutine>();
        // Hunger, thirst, fatigue (SPEC_survie §1.5), lived through the routine.
        if (GetComponent<NPCNeeds>() == null)
            gameObject.AddComponent<NPCNeeds>();
    }

    void OnDisable()
    {
        NPCInteractionFocus.SetInRange(this, false);
        if (promptShown)
        {
            promptShown = false;
            ShowInteractionPrompt(false);
        }
        playerInRange = false;
    }

    void Start()
    {
        player = PlayerRegistry.Local.transform;
        npcRenderer = GetComponent<Renderer>();
        
        // Applique la couleur du PNJ
        if (npcRenderer != null)
        {
            npcRenderer.material.color = npcColor;
        }
        
        // Validation des données
        if (string.IsNullOrEmpty(npcName))
        {
            npcName = "Unknown NPC";
            Debug.LogWarning($"PNJ {gameObject.name} n'a pas de nom défini !");
        }
    }
    
    void Update()
    {
        CheckPlayerDistance();
    }
    
    void CheckPlayerDistance()
    {
        if (player == null) return;

        // Horizontal distance: the NPC pivot is at its feet, the player's is not.
        Vector3 delta = player.position - transform.position;
        delta.y = 0f;
        bool inRange = delta.magnitude <= interactionRange;
        if (inRange != playerInRange)
        {
            playerInRange = inRange;
            NPCInteractionFocus.SetInRange(this, inRange);
        }

        // The NPC under the reticle is the target, in both views (BUG-20261217-222842). First person: its line
        // under the reticle; third person: its name label carries the prompt.
        bool firstPerson = InteractionAim.FirstPerson;
        if (playerInRange) InteractionAim.Offer(this, firstPerson ? BuildPromptLine() : null);

        // Only the focused NPC (in range and aimed) shows the prompt and takes E.
        bool focused = playerInRange && NPCInteractionFocus.Current == this;
        if (focused != promptShown || firstPerson != promptFirstPerson || focused && promptPad != GameInput.UsingPad)
        {
            promptShown = focused;
            promptFirstPerson = firstPerson;
            promptPad = GameInput.UsingPad;   // « [E] Parler » / « [B] Parler » (BUG-20261218-151911)
            // The overhead « [E] Parler » would sit in the face in first person: the line under the reticle replaces it.
            ShowInteractionPrompt(focused && !firstPerson);
        }

        // Interaction avec E - SEULEMENT si aucun dialogue n'est ouvert
        // (not the press that just sat the player at a fire: one E, one action)
        if (focused && GameInput.Down(GameAction.Interact, KeyCode.E) && !UIInputUtils.IsTypingInInputField() && PlayerRegistry.LocalFireSeat?.TookInteractThisFrame != true)
        {
            if (DialogueUI.Instance != null && !DialogueUI.Instance.IsDialogueOpen())
            {
                StartDialogue();
            }
        }
    }

    // First-person prompt line, under the reticle.
    string BuildPromptLine()
    {
        var shopComp = GetComponent<Shop>();
        bool hasShop = shopComp != null && shopComp.IsTrading;   // catalogue, and not locked (guided-start mentor)
        bool buys = !hasShop && shopComp != null && shopComp.Buys; // buys its trade's goods (BUG-20261217-221533)
        var qo = GetComponent<QuestObject>();
        string verb = qo != null && qo.isDeliveryTarget ? "Livrer à " : "Parler à ";
        string shopKey = GameInput.Label(GameAction.Shop, "B");
        return verb + TextFormatter.FormatName(npcName) + " (" + GameInput.Label(GameAction.Interact, "E") + ")"
               + (hasShop ? $"   ·   Boutique ({shopKey})" : buys ? $"   ·   Vendre ({shopKey})" : "");
    }

    void ShowInteractionPrompt(bool show)
    {
        NPCNameDisplay nameDisplay = GetComponent<NPCNameDisplay>();

        if (show)
        {
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
                Debug.Log($"[NPC] Appuyez sur E pour parler à {npcName} ({npcRole})");

            // [B] only when the shop has at least one item (an empty Shop
            // component is still waiting for its AI catalogue).
            var shopComp = GetComponent<Shop>();
            bool hasShop = shopComp != null && shopComp.IsTrading;   // catalogue, and not locked (guided-start mentor)
            bool buys = !hasShop && shopComp != null && shopComp.Buys; // buys its trade's goods (BUG-20261217-221533)
            string shopKey = GameInput.Bracket(GameAction.Shop), talkKey = GameInput.Bracket(GameAction.Interact);
            string suffix = hasShop ? $"   {shopKey} Boutique" : buys ? $"   {shopKey} Vendre" : "";

            // Delivery target: merge the tag here to avoid a double prompt
            // with QuestObject. In French: « [E] Livrer à Nom » (was « [DELIVER TO] [E] Parler »).
            var qo = GetComponent<QuestObject>();
            bool isDeliveryTarget = qo != null && qo.isDeliveryTarget;
            string formattedName = TextFormatter.FormatName(npcName);

            if (nameDisplay != null)
            {
                nameDisplay.SetPrompt(isDeliveryTarget ? $"{talkKey} Livrer à {formattedName}{suffix}" : $"{talkKey} Parler{suffix}");
            }
            else
            {
                InteractionPrompt.Show($"Appuyez sur {GameInput.Label(GameAction.Interact, "E")} pour {(isDeliveryTarget ? "livrer à" : "parler à")} {formattedName}{suffix}", transform, new Vector3(0, 2f, 0));
            }
        }
        else
        {
            if (nameDisplay != null)
            {
                nameDisplay.SetPrompt(null);
            }
            else
            {
                InteractionPrompt.HideIfCaller(transform);
            }
        }
    }

    /// <summary>
    /// Opens the dialogue with <paramref name="guest"/> without his E, through the very path of E (<see cref="StartDialogue"/>:
    /// delivery, hand-ins, then <see cref="DialogueUI.StartDialogue"/> and UnifiedUIManager): « suivez-moi » then the
    /// talk picks up once he joins the NPC (NPCRoutine.Host, F7 BUG-20261218-115303). Only for the traveller of this
    /// screen (the dialogue panel is his), never while a dialogue is open. True when it opened.
    /// </summary>
    public bool TryOpenDialogueWith(Transform guest)
    {
        if (guest == null || player == null || guest != player) return false;   // another traveller: not this screen's panel
        if (DialogueUI.Instance == null || DialogueUI.Instance.IsDialogueOpen()) return false;
        StartDialogue();
        return DialogueUI.Instance.IsDialogueOpen();
    }

    void StartDialogue()
    {
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"=== Dialogue avec {npcName} ===");
        
        // Arrête le mouvement du NPC
        NPCMovement movement = GetComponent<NPCMovement>();
        if (movement != null)
        {
            movement.StopMovement();
        }
        
        // Cache le nom pendant le dialogue
        NPCNameDisplay nameDisplay = GetComponent<NPCNameDisplay>();
        if (nameDisplay != null)
        {
            nameDisplay.HideName();
        }
        
        // Vérifie les cas spéciaux de quêtes
        QuestObject questObj = GetComponent<QuestObject>();
        
        // Cas 1: NPC de livraison
        if (questObj != null && questObj.isDeliveryTarget)
        {
            HandleDeliveryDialogue(questObj);
            return;
        }
        
        // Cas 2: Vérifier si le joueur peut rendre une quête FETCH
        bool hasFetchQuestReady = CheckForFetchQuestCompletion();
        if (hasFetchQuestReady)
        {
            // Le dialogue sera géré par CheckForFetchQuestCompletion
            return;
        }

        // Case 3: any other quest of this NPC with every objective done (GUIDED, EXPLORE, TALK, INTERACT,
        // OBSERVE, ESCORT): handed in from the dialogue, « Rendre la mission » button (no key of its own).
        JournalQuest ready = NPCQuestTurnIn.FindReadyQuest(this);
        if (ready != null && ready.questType != QuestType.FETCH && DialogueUI.Instance != null)
        {
            DialogueUI.Instance.StartDialogue(GetNPCData());
            StartCoroutine(ShowTurnInButtonDelayed(ready.questId));
            return;
        }

        // Cas normal: Dialogue IA standard
        if (DialogueUI.Instance != null)
        {
            DialogueUI.Instance.StartDialogue(GetNPCData());
        }
        else
        {
            Debug.LogError("DialogueUI non trouvé !");
        }
    }
    
    void HandleDeliveryDialogue(QuestObject questObj)
    {
        // Récupère les infos de la quête
        var activeQuest = QuestManager.Instance?.activeQuests.FirstOrDefault(q => q.questId == questObj.questId);
        if (activeQuest == null) return;
        
        string packageName = activeQuest.questData.objectName;
        string giverName = activeQuest.giverNPCName;
        
        // Vérifie si le joueur a le colis
        bool hasPackage = PlayerRegistry.LocalInventory != null && 
                         PlayerRegistry.LocalInventory.HasItemsForQuest(packageName, 1, questObj.questId);
        
        if (DialogueUI.Instance != null)
        {
            // Démarre le dialogue avec l'IA
            DialogueUI.Instance.StartDialogue(GetNPCData());
            
            // L'IA devrait gérer le dialogue de livraison
            // Mais on configure quand même le bouton si le joueur a le paquet
            if (hasPackage)
            {
                DialogueUI.Instance.ShowDeliveryButton(questObj.questId, packageName);
            }
        }
    }
    
    bool CheckForFetchQuestCompletion()
    {
        if (QuestJournal.Instance == null || PlayerRegistry.LocalInventory == null) return false;
        
        var activeQuests = QuestJournal.Instance.GetActiveQuests();
        
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
        {
            Debug.Log($"[FETCH] Recherche quête pour NPC: '{npcName}'");
            Debug.Log($"[FETCH] Quêtes actives: {activeQuests.Count}");
        }
        
        var fetchQuest = activeQuests.FirstOrDefault(q => 
            q.giverNPCName == npcName && 
            q.questType == QuestType.FETCH);
        
        if (fetchQuest != null)
        {
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
                Debug.Log($"[FETCH] Quête FETCH trouvée: {fetchQuest.questTitle}");

            // Source de verite : objectName est conserve sur la quete depuis
            // sa creation. Le fallback parse la description pour les saves
            // anterieures (champ vide).
            string objectName = !string.IsNullOrEmpty(fetchQuest.objectName)
                ? fetchQuest.objectName
                : ExtractObjectNameFromDescription(fetchQuest.description);
            
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
                Debug.Log($"[FETCH] Objet recherché: {objectName} x{fetchQuest.maxProgress}");
            
            // Vérifie si le joueur a tous les objets nécessaires (une quête de viande prend aussi la viande chassée)
            bool hasAllItems = FetchItems.Has(objectName, fetchQuest.maxProgress, fetchQuest.questId);
            
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
                Debug.Log($"[FETCH] Joueur a tous les objets: {hasAllItems}");
            
            if (hasAllItems)
            {
                if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
                    Debug.Log($"✅ Le joueur a tous les objets pour la quête FETCH: {fetchQuest.questTitle}");
                
                if (DialogueUI.Instance != null)
                {
                    // Démarre le dialogue d'abord
                    DialogueUI.Instance.StartDialogue(GetNPCData());
                    
                    // Configure le bouton de rendu après un frame
                    StartCoroutine(ShowFetchQuestDialogueDelayed(fetchQuest.questId, objectName, fetchQuest.maxProgress));
                }
                
                return true;
            }
        }
        else
        {
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
                Debug.Log($"[FETCH] Aucune quête FETCH trouvée pour '{npcName}'");
        }
        
        return false;
    }
    
    IEnumerator ShowFetchQuestDialogueDelayed(string questId, string objectName, int quantity)
    {
        // Attend un frame pour que le dialogue soit bien initialisé
        yield return null;
        
        // Configure le bouton de rendu
        DialogueUI.Instance.ShowFetchQuestButton(questId, objectName, quantity);
    }

    IEnumerator ShowTurnInButtonDelayed(string questId)
    {
        yield return null; // same as FETCH: the dialogue panel is set up first
        if (DialogueUI.Instance != null) DialogueUI.Instance.ShowQuestTurnInButton(this, questId);
    }
    
    string ExtractObjectNameFromDescription(string description)
    {
        // La description est formatée, on doit extraire le nom de l'objet
        string[] words = description.Split(' ');
        
        for (int i = 0; i < words.Length - 2; i++)
        {
            if (words[i].ToLower() == "trouvez" && int.TryParse(words[i + 1], out _))
            {
                // Reconstitue le nom de l'objet
                string objectName = "";
                for (int j = i + 2; j < words.Length; j++)
                {
                    if (words[j].ToLower() == "dans")
                        break;
                    
                    if (!string.IsNullOrEmpty(objectName))
                        objectName += " ";
                    objectName += words[j];
                }
                
                // Convertit en format avec underscores pour le système interne
                string internalName = objectName.Replace(" ", "_").ToLower();
                
                if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
                    Debug.Log($"[EXTRACT] Description: '{description}' -> Objet interne: '{internalName}'");
                return internalName;
            }
        }
        
        Debug.LogWarning($"[EXTRACT] Format de description non reconnu: {description}");
        return "objet_inconnu";
    }
    
    public NPCData GetNPCData()
    {
        var shopComp = GetComponent<Shop>();
        return new NPCData
        {
            name = npcName,
            role = npcRole,
            description = NPCGender.DescribeForPrompt(this), // « Une femme. … » / « Un homme. … »: right French agreements (lot perso_femme)
            // hasShop = true uniquement si le catalogue est NON VIDE.
            // Sinon le prompt IA et l'analyse d'intention SHOP n'ont pas
            // de sens (rien a vendre).
            hasShop = shopComp != null && shopComp.IsTrading,  // + not locked: no shop prompt, catalogue or [SHOP] intent
            buysGoods = shopComp != null && shopComp.Buys       // buys the traveller's goods (even a locked mentor)
        };
    }
    
    [ContextMenu("Debug NPC Info")]
    public void DebugNPCInfo()
    {
        Debug.Log($"=== NPC Info for {gameObject.name} ===");
        Debug.Log($"Name: {npcName}");
        Debug.Log($"Role: {npcRole}");
        Debug.Log($"Description: {npcDescription}");
        Debug.Log($"Interaction Range: {interactionRange}");
        Debug.Log($"Color: {npcColor}");
        Debug.Log("=====================================");
    }
}

// Structure pour organiser les données du PNJ
[System.Serializable]
public class NPCData
{
    public string name;
    public string role;
    public string description;
    /// <summary>
    /// True si ce PNJ possede aussi un composant Shop. Permet au prompt
    /// systeme d'autoriser l'emission du token [SHOP] (ouverture de la
    /// boutique sur demande explicite du joueur).
    /// </summary>
    public bool hasShop;
    /// <summary>True if this NPC buys the traveller's goods (<see cref="ShopBuyers"/>): the chat knows what it
    /// buys, and an offer to sell opens the « Vendre » tab (BUG-20261217-221533).</summary>
    public bool buysGoods;
}
