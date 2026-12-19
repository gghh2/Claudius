// Assets/Scripts/AI/Core/AIDialogueManager.cs
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

public partial class AIDialogueManager : MonoBehaviour   // network side: Network/NetDialogueHost.cs (lot mp_dialogue)
{
    [Header("AI Settings")]
    public AIConfig aiConfig;
    
    [Header("Prompt Configuration")]
    public AIPromptConfig promptConfig;
    public AIPromptConfig marchandPromptConfig;
    public AIPromptConfig scientifiquePromptConfig;
    public AIPromptConfig gardePromptConfig;
    public AIPromptConfig defaultPromptConfig; // Fallback
    
    [Header("Context")]
    [TextArea(3, 6)]
    public string gameContext = WorldLore.DefaultGameContext; // scene value migrated by Tools/Claudius/Dev/De-sci-fi
    
    [Header("API Status")]
    [SerializeField] private bool apiKeyLoaded = false;
    [SerializeField] private string apiKeySource = "Non chargée";
    
    // Private variables
    private Dictionary<string, ConversationHistory> conversationHistories = new Dictionary<string, ConversationHistory>();
    private List<OpenAIMessage> currentConversation;

    // SESSION cache only (not saved): the message list of the last
    // conversation with each NPC, used to reuse a welcome without an AI call.
    // What persists across sessions is the bounded NPCMemoryStore.
    private Dictionary<string, List<OpenAIMessage>> conversationsByNpc = new Dictionary<string, List<OpenAIMessage>>();

    // Cross-session NPC memory (rolling summary, facts, last exchanges) — bounded.
    private readonly NPCMemoryStore memory = new NPCMemoryStore();

    /// <summary>Cross-session NPC memory (also fed by the NPC life systems: NPCDayLogFeeder, NPCFactSeeder).</summary>
    public NPCMemoryStore Memory => memory;
    // Number of leading context messages (system prompt + injections) of each
    // session list; the turns after it are windowed to SessionWindowMessages.
    private readonly Dictionary<string, int> prefixCountByNpc = new Dictionary<string, int>();
    private readonly Dictionary<string, string> npcRoles = new Dictionary<string, string>();
    private readonly Queue<string> summaryQueue = new Queue<string>();
    private bool summaryRunning;
    private string activeNpcName;
    private bool dialogueWasOpen;
    // NPCs whose pending welcome is a later talk of the same day: no greeting (NPCGreetingRules).
    private readonly HashSet<string> sameDayWelcomeByNpc = new HashSet<string>();

    /// <summary>Max player/NPC messages sent to the chat call (older ones live in the summary).</summary>
    const int SessionWindowMessages = 12;
    /// <summary>Rough French chars-per-token ratio, for the prompt size log only.</summary>
    const float CharsPerToken = 3.5f;

    // Danger line of the current session per NPC: toned down once the NPC has warned.
    private readonly Dictionary<string, OpenAIMessage> dangerMessageByNpc = new Dictionary<string, OpenAIMessage>();
    private readonly Dictionary<string, List<CreatureSpeciesId>> dangerSpeciesByNpc = new Dictionary<string, List<CreatureSpeciesId>>();

    // Quest analysis prompt example (object name). Small models copy examples
    // verbatim: a token naming one of these is rejected unless the
    // conversation really talks about it (RejectUngroundedExampleObjects).
    const string AnalysisExampleWords = "filtres à eau";
    const string AnalysisExampleObject = "filtres_a_eau";
    static readonly string[] AnalysisExampleObjects =
    {
        AnalysisExampleObject,
        // Rustic examples of the lore (de-sci-fi pass)...
        "pieces_de_charrette", "racine_de_braise", "colis_de_vivres", "plante_medicinale",
        "stele_du_gue", "pierre_gravee_des_anciens",
        // ...and former ones, still in the model's habits / old prompts.
        "pieces_de_vaisseau", "cristal_energie"
    };

    const string WelcomeFirstTime = "Le joueur s'approche de vous. Saluez-le de manière naturelle selon votre personnalité.";
    const string WelcomeAgain = "Le joueur revient vous parler. Accueillez-le comme une connaissance, en vous souvenant de vos échanges précédents.";


    public static AIDialogueManager Instance { get; private set; }
    
    void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            if (transform.parent != null) transform.SetParent(null);
            DontDestroyOnLoad(gameObject);
            // Reset explicite des dictionnaires : si 'Enter Play Mode > Reload
            // Domain' est désactivé dans Project Settings, l'Instance et ses
            // dicts peuvent survivre à une Play stop -> conversations fuiteraient
            // d'une partie à la suivante (PNJ qui mentionne un ancien nom de
            // planète). On force la table rase ici.
            conversationHistories.Clear();
            conversationsByNpc.Clear();
            memory.Clear();
        }
        else
        {
            Destroy(gameObject);
        }
    }

    void Update()
    {
        // ESC closes the panel without DialogueUI.CloseDialogue: watch the
        // panel itself to know when a conversation ends (summary trigger).
        bool open = DialogueUI.Instance != null && DialogueUI.Instance.IsDialogueOngoing();
        if (dialogueWasOpen && !open && activeNpcName != null)
        {
            OnConversationClosed(activeNpcName);
            activeNpcName = null;
        }
        dialogueWasOpen = open;
    }
    
    void Start()
    {
        LoadAPIKey();
    }
    
    void LoadAPIKey()
    {
        // Key typed by the player (Options), else the developer's in the editor only: ApiKeyStore (lot cle_hote).
        // Never copied into the serialized aiConfig; IsConfigured() asks the active provider.
        aiConfig.apiKey = "";
        apiKeyLoaded = ApiKeyStore.Has(ApiKeyStore.Service.OpenAI, out apiKeySource);

        if (!IsConfigured())
            Debug.LogWarning("⚠️ IA non configurée (pas de clé OpenAI) : les PNJ répondront par des phrases simples. Options › Intelligence artificielle.");
        else if (aiConfig.showApiStatus)
            Debug.Log($"✅ IA prête : {AIService.Provider.DisplayName} (clé : {apiKeySource})");
    }
    
    public void StartAIConversation(NPCData npcData)
    {
        if (NetDialogue.InterceptStart(npcData)) return;   // session: a client asks the host; one player per NPC (lot mp_dialogue)
        // Talking to someone else without the panel closing in between: the
        // previous conversation is over (summary trigger).
        if (activeNpcName != null && activeNpcName != npcData.name)
            OnConversationClosed(activeNpcName);
        activeNpcName = npcData.name;
        npcRoles[npcData.name] = npcData.role;

        // Économie de tokens : si le joueur a quitté SANS répondre (dernier
        // message = assistant) dans CETTE session, on réutilise tel quel ce
        // message au lieu de re-générer. Exceptions :
        //   1. Le message faisait référence au moment de la journée et
        //      ce moment a changé (« bonsoir » à 14h serait bizarre).
        //   2. Un fait nouveau attend le PNJ (note en attente, ex. turn-in
        //      de quête, ou injection en direct) — la cache est STALE.
        //   3. Le PNJ vient de vivre un incident avec une créature.
        //   4. Le joueur a une quête en cours avec ce PNJ : le message en cache
        //      date souvent d'AVANT (proposition de la mission) et ignore la
        //      progression — il faut un accueil qui en tienne compte.
        if (conversationsByNpc.TryGetValue(npcData.name, out var existing) && existing.Count > 0)
        {
            var last = existing[existing.Count - 1];
            bool canReuse = last.role == "assistant"
                && !TimeOfDayChangedSinceCachedWelcome(npcData.name, last.content)
                && !HasInjectionsSinceLastAssistant(existing)
                && !memory.HasPendingNotes(npcData.name)
                && !NPCCreatureMemory.HasFreshFor(npcData.name)
                && (QuestJournal.Instance == null || QuestJournal.Instance.GetActiveQuestFrom(npcData.name) == null);
            if (canReuse)
            {
                // Same-day reopening: the reused welcome must not greet again either (NPCGreetingRules).
                int reuseDay = GameClock.Instance != null ? GameClock.Instance.Day : 1;
                var reuseEntry = memory.Get(npcData.name);
                if (NPCGreetingRules.Today(reuseEntry, NPCGreetingRules.LocalSpeaker, reuseDay) != null)
                {
                    string unGreeted = NPCGreetingRules.StripLeadingGreeting(last.content, out bool stripped);
                    if (stripped)
                    {
                        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.AI))
                            Debug.Log($"[AI] Salutation retirée de l'accueil réutilisé ({npcData.name}) : « {last.content} » -> « {unGreeted} »");
                        last.content = unGreeted;
                    }
                }
                NPCGreetingRules.MarkTalk(memory.GetOrCreate(npcData.name), NPCGreetingRules.LocalSpeaker, reuseDay, NowGameMinutes);
                currentConversation = existing;
                if (DialogueUI.Instance != null)
                    DialogueUI.Instance.StartAIDialogue(npcData, $"{npcData.name}: {last.content}");
                return; // Pas d'appel IA, pas de nouvelles injections.
            }
        }

        BuildConversation(npcData);

        if (IsConfigured())
        {
            StartCoroutine(GetAIResponse(npcData, true));
        }
        else
        {
            UseFallback(npcData, true, "");
        }
    }
    
    /// <summary>
    /// Assembles a FRESH, bounded message list for this conversation:
    /// system prompt, world + memory blocks, one-shot injections, then the
    /// last stored exchanges. Never replays the full history (small local
    /// models: bounded context, prefix kept stable for Ollama's KV cache).
    /// </summary>
    void BuildConversation(NPCData npcData)
    {
        string npc = npcData.name;
        float now = NowGameMinutes;
        var entry = memory.Get(npc);
        bool metBefore = (entry != null && (entry.encounters > 0 || entry.turns.Count > 0)) || HasSpokenToNPC(npc);
        // One greeting a day: a later talk the same day opens with « Oui ? » (NPCGreetingRules).
        int day = GameClock.Instance != null ? GameClock.Instance.Day : 1;
        NPCDailyTalk today = NPCGreetingRules.Today(entry, SpeakerKeyOf(npcData), day);
        bool talkedToday = today != null;
        if (talkedToday) sameDayWelcomeByNpc.Add(npc); else sameDayWelcomeByNpc.Remove(npc);

        currentConversation = new List<OpenAIMessage>();
        conversationsByNpc[npc] = currentConversation;
        currentConversation.Add(new OpenAIMessage("system", BuildSystemPrompt(npcData)));

        // Monde (heure, brume, danger proche, d'où vient le voyageur).
        GameObject npcObject = QuestManagerHelper.FindExistingNPCByName(npc);
        Vector3? npcPosition = npcObject != null ? npcObject.transform.position : (Vector3?)null;
        string recentPlace = TalkOf(npcData) != null ? TalkOf(npcData).RecentPlace : RecentPlaceFor(npcPosition);
        AddSystemMessage(NPCWorldContext.Build(npcPosition, recentPlace, npcObject)); // + its day, hamlet, news (Lot 3)
        AddDangerMessage(npc, npcPosition);
        AddSystemMessage(NPCRoutine.DescribeActivity(npcObject)); // ou il va, ce qu'il fait

        // Souvenirs (à construire AVANT de compter cette rencontre).
        AddSystemMessage(memory.BuildMemoryBlock(npc, now));
        AddSystemMessage(NPCGreetingRules.TodayLine(today, now));
        memory.MarkEncounter(npc, now);
        NPCGreetingRules.MarkTalk(memory.GetOrCreate(npc), SpeakerKeyOf(npcData), day, now);
        if (!string.IsNullOrEmpty(recentPlace) && GameClock.Instance != null)
            memory.AddFact(npc, $"Jour {GameClock.Instance.Day} : le voyageur revenait de {recentPlace}.");

        foreach (string note in memory.ConsumePendingNotes(npc))
            AddSystemMessage($"Information complémentaire (nouveau depuis votre dernière rencontre) : {note}");

        InjectLoreContext(npc);
        InjectRumorContext(npc);
        InjectWorldLoreContext();
        InjectInventoryContext();
        InjectShopCatalogContext(npcData);
        InjectCreatureMemoryContext(npc);
        InjectNPCComponentContext(npc);

        string initialUserMessage = talkedToday ? NPCGreetingRules.ReturnSameDayWelcome
                                  : metBefore ? WelcomeAgain : WelcomeFirstTime;
        bool handInWelcome = false;
        if (QuestJournal.Instance != null)
        {
            var npcActiveQuest = QuestJournal.Instance.GetActiveQuestFrom(npc);
            if (npcActiveQuest != null)
            {
                handInWelcome = npcActiveQuest.AreObjectivesComplete;
                string questDetails = $"quête '{npcActiveQuest.description}' (état : {npcActiveQuest.GetStatusForAI()})";
                // FETCH brings items back; TALK, EXPLORE, GUIDED... only report (BUG-20261217-215047).
                initialUserMessage = QuestTurnInPrompt.Welcome(npcActiveQuest, questDetails);
                if (talkedToday) initialUserMessage += " " + NPCGreetingRules.NoGreetingRule;
                AddSystemMessage($"RAPPEL : le joueur a une quête active avec vous : {questDetails}. Parlez-en en premier. Ne la reproposez pas comme si elle était nouvelle.");
            }
        }

        // « Suivez-moi » then seated together (F7 BUG-20261218-115303): the talk picks up where it stopped, the NPC
        // says at last what it had to say (NPCTalkResume). A mission to hand in keeps its own welcome.
        if (NPCTalkResume.Consume(npc) && !handInWelcome) initialUserMessage = NPCTalkResume.WelcomePrompt;

        // Its own last lines, not to be said again (small models copy their previous welcomes).
        AddSystemMessage(NPCGreetingRules.AntiRepeatBlock(entry != null ? entry.turns : null));

        prefixCountByNpc[npc] = currentConversation.Count;
        // The player comes to hand a mission in (F7 BUG-20261218-115550): the verbatim lines of the talk that gave it are
        // what a small model copies instead of the welcome asked for; its memory block and the quest status remain.
        if (!handInWelcome)
            currentConversation.AddRange(NPCGreetingRules.WithoutUnansweredWelcomes(memory.RecentTurns(npc)));
        currentConversation.Add(new OpenAIMessage("user", initialUserMessage));
        OnConversationBuilt(npcData, handInWelcome);   // session: who talks, others' turns (lot mp_dialogue); solo: no-op
    }

    void AddSystemMessage(string content)
    {
        if (!string.IsNullOrWhiteSpace(content))
            currentConversation.Add(new OpenAIMessage("system", content));
    }

    static float NowGameMinutes => GameClock.Instance != null ? GameClock.Instance.TotalMinutes : Time.time / 60f;

    /// <summary>Wild place the player just came from, unless the NPC stands in it.</summary>
    static string RecentPlaceFor(Vector3? npcPosition)
    {
        string place = PlayerWhereabouts.RecentWildPlace(NPCWorldContext.WhereaboutsMaxAgeMinutes, out string placeId);
        if (place == null) return null;
        if (npcPosition.HasValue)
        {
            QuestZone npcZone = QuestManagerHelper.FindClosestZoneTo(npcPosition.Value);
            if (npcZone != null && npcZone.zoneName == placeId) return null;
        }
        return place;
    }

    /// <summary>
    /// Messages actually sent to the chat call: the context prefix, then only
    /// the last <see cref="SessionWindowMessages"/> messages of the session.
    /// </summary>
    List<OpenAIMessage> BuildChatRequestMessages(string npcName)
    {
        int prefix = prefixCountByNpc.TryGetValue(npcName, out int p) ? Mathf.Min(p, currentConversation.Count) : 0;
        int tailStart = Mathf.Max(prefix, currentConversation.Count - SessionWindowMessages);
        var messages = new List<OpenAIMessage>(currentConversation.GetRange(0, prefix));
        messages.AddRange(currentConversation.GetRange(tailStart, currentConversation.Count - tailStart));

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.AI))
        {
            int chars = messages.Sum(m => m.content != null ? m.content.Length : 0);
            Debug.Log($"[AI] Prompt de chat ({npcName}) : {messages.Count} messages, {chars} caractères " +
                      $"(~{Mathf.RoundToInt(chars / CharsPerToken)} tokens)");
        }
        return messages;
    }

    /// <summary>End of a conversation: fold old exchanges into the NPC's summary (background).</summary>
    void OnConversationClosed(string npcName)
    {
        if (string.IsNullOrEmpty(npcName) || !memory.NeedsSummary(npcName)) return;
        if (!summaryQueue.Contains(npcName)) summaryQueue.Enqueue(npcName);
        if (!summaryRunning) StartCoroutine(ProcessSummaryQueue());
    }

    /// <summary>One summary in flight at a time (Ollama serves requests one by one).</summary>
    IEnumerator ProcessSummaryQueue()
    {
        summaryRunning = true;
        while (summaryQueue.Count > 0)
        {
            string npc = summaryQueue.Dequeue();
            var entry = memory.Get(npc);
            if (entry == null) continue;
            npcRoles.TryGetValue(npc, out string role);
            yield return StartCoroutine(NPCMemorySummarizer.Summarize(entry, role, null));
        }
        summaryRunning = false;
    }

    /// <summary>Predators near the NPC, as a separate message that can be toned down later.</summary>
    void AddDangerMessage(string npc, Vector3? npcPosition)
    {
        dangerMessageByNpc.Remove(npc);
        dangerSpeciesByNpc.Remove(npc);
        if (!npcPosition.HasValue) return;
        var species = new List<CreatureSpeciesId>();
        string line = NPCWorldContext.BuildDangerLine(npcPosition.Value, species);
        if (string.IsNullOrEmpty(line)) return;
        var message = new OpenAIMessage("system", line);
        currentConversation.Add(message);
        dangerMessageByNpc[npc] = message;
        dangerSpeciesByNpc[npc] = species;
    }

    /// <summary>
    /// Once the NPC has named the nearby predator, its danger line becomes
    /// « already warned, don't repeat » (small models otherwise repeat it in
    /// every reply). Session only: a new conversation warns again, once.
    /// </summary>
    void ToneDownDangerIfTold(string npc, string reply)
    {
        if (!dangerMessageByNpc.TryGetValue(npc, out var message)) return;
        dangerSpeciesByNpc.TryGetValue(npc, out var species);
        if (!NPCWorldContext.MentionsAny(reply, species)) return;
        message.content = NPCWorldContext.DangerAlreadyToldLine;
        dangerMessageByNpc.Remove(npc);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.AI))
            Debug.Log($"[AI] {npc} a mis en garde contre le danger : consigne atténuée pour la suite.");
    }

    /// <summary>
    /// The analysis sometimes copies the object of the prompt example. Such a
    /// token is turned into NONE unless the conversation really mentions it.
    /// </summary>
    string RejectUngroundedExampleObjects(string raw, string chatReply, string playerMessage)
    {
        var token = System.Text.RegularExpressions.Regex.Match(raw ?? string.Empty, @"\[QUEST:[A-Z]+:([^:\]]+)");
        if (!token.Success) return raw;
        string objectName = token.Groups[1].Value.Trim().ToLowerInvariant();
        if (System.Array.IndexOf(AnalysisExampleObjects, objectName) < 0) return raw;

        var transcript = new StringBuilder(chatReply).Append('\n').Append(playerMessage);
        if (currentConversation != null)
            foreach (var m in currentConversation)
                if (m.role == "user" || m.role == "assistant") transcript.Append('\n').Append(m.content);
        if (NormalizeForMatch(transcript.ToString()).Contains(NormalizeForMatch(objectName))) return raw;

        Debug.Log($"[QuestAnalysis] Token rejeté : « {objectName} » recopié de l'exemple du prompt, absent de la conversation.");
        return "NONE";
    }

    /// <summary>Lowercase, no accents, '_' and punctuation as spaces, single spaces.</summary>
    static string NormalizeForMatch(string text)
    {
        string decomposed = text.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        bool space = false;
        foreach (char c in decomposed)
        {
            var category = System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c);
            if (category == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c)) { sb.Append(c); space = false; }
            else if (!space) { sb.Append(' '); space = true; }
        }
        return sb.ToString().Trim();
    }

    public void ContinueAIConversation(NPCData npcData, string playerMessage)
    {
        if (NetDialogue.InterceptContinue(npcData, playerMessage)) return;   // session (lot mp_dialogue)
        if (currentConversation == null)
        {
            Debug.LogError("Conversation non initialisée !");
            return;
        }
        
        currentConversation.Add(new OpenAIMessage("user", playerMessage));
        memory.RecordTurn(npcData.name, "user", NetDialogueMemory.TagLocal(playerMessage));

        if (IsConfigured())
        {
            StartCoroutine(GetAIResponse(npcData, false));
        }
        else
        {
            UseFallback(npcData, false, playerMessage);
        }
    }
    
    AIPromptConfig GetConfigForRole(string role)
    {
        switch (role.ToLower())
        {
            case "marchand":
            case "trader":
                return marchandPromptConfig;
                
            case "scientifique":
            case "scientist":
            case "chercheur":
                return scientifiquePromptConfig;
                
            case "garde":
            case "garde impérial": // legacy role of older saves
            case "guard":
            case "security":
                return gardePromptConfig;
                
            default:
                return defaultPromptConfig;
        }
    }

    string BuildSystemPrompt(NPCData npcData)
    {
        AIPromptConfig configToUse = GetConfigForRole(npcData.role);
        
        // Check for active quest FIRST
        string activeQuestInfo = "";
        
        if (QuestJournal.Instance != null)
        {
            var npcActiveQuest = QuestJournal.Instance.GetActiveQuestFrom(npcData.name);
            
            if (npcActiveQuest != null)
            {
                if (GlobalDebugManager.IsDebugEnabled(DebugSystem.AI)) Debug.Log($"[AI] 🎯 QUÊTE ACTIVE DÉTECTÉE: {npcActiveQuest.description} - État: {npcActiveQuest.GetStatusForAI()}");
                activeQuestInfo = $@"
QUÊTE EN COURS avec ce voyageur : {npcActiveQuest.description}
État : {npcActiveQuest.GetStatusForAI()}
{QuestTurnInPrompt.SystemNote(npcActiveQuest)}
";
            }
        }
        
        if (configToUse == null)
        {
            Debug.LogError($"❌ Aucune config trouvée pour le rôle: {npcData.role}");
            
            // Fallback avec l'ancien système
            return $@"REGLE LANGUE — ABSOLUE : tu reponds EXCLUSIVEMENT en francais.
JAMAIS un mot, une phrase, un caractere ou un commentaire dans une autre
langue (pas de chinois, anglais, espagnol). JAMAIS de meta-commentaire sur
ce que tu fais. Tu ECRIS DIRECTEMENT la replique du personnage, point.

Vous incarnez un personnage d'un jeu d'aventure. Restez dans votre rôle, répondez en français, en 1 à 3 phrases.
{CharacterBreakGuard.PromptLine}
{WorldLore.Setting}
{activeQuestInfo}
{gameContext}

VOTRE PERSONNAGE :
- Nom : {npcData.name}
- Rôle : {npcData.role}
- Description : {npcData.description}

INSTRUCTIONS :
- Incarnez ce personnage de manière cohérente, sans jamais sortir de votre rôle.
- Soyez naturel et engageant ; adaptez votre ton à votre rôle.
- Vous pouvez évoquer naturellement vos soucis, vos besoins ou vos problèmes au fil de la conversation.
- Vous ne fixez JAMAIS vous-même de mission formelle (ni récompense chiffrée, ni conditions) et vous n'écrivez JAMAIS rien entre crochets (ni code, ni didascalie comme « [je souris] »).
- Si le voyageur demande du travail, comment se rendre utile ou gagner des crédits, ne refusez JAMAIS : répondez en personnage en évoquant UN besoin concret qui vous tient à cœur (quelque chose à rapporter, un lieu à explorer, quelqu'un à prévenir, un colis à livrer). Le jeu en fera lui-même une mission.
- Répondez UNIQUEMENT par les paroles de votre personnage : ni narration, ni didascalie (« je le regarde… »), ni guillemets autour de la réplique.
- Faites avancer la conversation : ne répétez JAMAIS une idée, une formule ou une mise en garde déjà dite. Si le voyageur répond juste « ok », proposez une suite concrète ou posez-lui une question.

RÈGLE ABSOLUE — ANTI-HALLUCINATION : si le joueur prétend posséder ou montrer
un objet, vous n'avez le DROIT de réagir QUE si cet objet figure explicitement
dans le message système « Inventaire du joueur » fourni plus loin. Sinon, en
restant DANS VOTRE PERSONNAGE et avec VOS MOTS À VOUS, exprimez que vous ne
voyez rien, doutez, demandez une preuve, ou détournez le sujet — selon votre
tempérament. N'inventez JAMAIS l'apparence, la lumière, les runes, l'énergie
ou les propriétés d'un objet absent de l'inventaire. N'utilisez aucune
formule toute faite : variez vos refus, formulez-les comme votre personnage
les dirait naturellement. Cette règle l'emporte sur toute consigne d'être
engageant ou de rebondir.

{FaunaLore.BuildPromptBlock(QuestManagerHelper.FindExistingNPCByName(npcData.name))}
{WorldGrounding.DialogueBlock()}
{NPCActionPrompt.Build(npcData)}
{BuildWildPlacesBlock(false)}
{BuildShopInstructions(npcData)}";
        }

        // Utilise la config appropriée — prompt de roleplay PUR (aucune quête).
        return $@"REGLE LANGUE — ABSOLUE : tu reponds EXCLUSIVEMENT en francais.
JAMAIS un mot, une phrase, un caractere ou un commentaire dans une autre
langue (pas de chinois, anglais, espagnol). JAMAIS de meta-commentaire sur
ce que tu fais (pas de 'I'll switch back to character', pas de 'OK, je
reponds maintenant'). Tu ECRIS DIRECTEMENT la replique du personnage, point.

Vous incarnez un personnage d'un jeu d'aventure. Restez dans votre rôle, répondez en français, en 1 à 3 phrases.
{CharacterBreakGuard.PromptLine}
{WorldLore.Setting}
{activeQuestInfo}
{configToUse.npcPersonality}

VOTRE PERSONNAGE :
- Nom : {npcData.name}
- Rôle : {npcData.role}
- Description : {npcData.description}

{configToUse.globalInstructions}
{BuildRoleExamplesBlock(configToUse)}

Vous discutez librement avec le voyageur. Vous pouvez évoquer naturellement vos
soucis, vos besoins ou vos problèmes au fil de la conversation. Vous ne fixez
JAMAIS vous-même de mission formelle (ni récompense chiffrée, ni conditions) et
vous n'écrivez JAMAIS rien entre crochets (ni code, ni didascalie comme
« [je souris] »).
Si le voyageur demande du travail, comment se rendre utile ou gagner des
crédits, ne refusez JAMAIS : répondez en personnage en évoquant UN besoin
concret qui vous tient à cœur (quelque chose à rapporter, un lieu à explorer,
quelqu'un à prévenir, un colis à livrer). Le jeu en fera lui-même une mission.
Répondez UNIQUEMENT par les paroles de votre personnage : ni narration, ni
didascalie (« je le regarde… »), ni guillemets autour de la réplique.
Faites avancer la conversation : ne répétez JAMAIS une idée, une formule ou une
mise en garde déjà dite. Si le voyageur répond juste « ok », proposez une suite
concrète ou posez-lui une question.

RÈGLE ABSOLUE — ANTI-HALLUCINATION : si le joueur prétend posséder ou montrer
un objet, vous n'avez le DROIT de réagir QUE si cet objet figure explicitement
dans le message système « Inventaire du joueur » fourni plus loin. Sinon, en
restant DANS VOTRE PERSONNAGE et avec VOS MOTS À VOUS, exprimez que vous ne
voyez rien, doutez, demandez une preuve, ou détournez le sujet — selon votre
tempérament. N'inventez JAMAIS l'apparence, la lumière, les runes, l'énergie
ou les propriétés d'un objet absent de l'inventaire. N'utilisez aucune
formule toute faite : variez vos refus, formulez-les comme votre personnage
les dirait naturellement. Cette règle l'emporte sur toute consigne d'être
engageant ou de rebondir.

{FaunaLore.BuildPromptBlock(QuestManagerHelper.FindExistingNPCByName(npcData.name))}
{WorldGrounding.DialogueBlock()}
{NPCActionPrompt.Build(npcData)}
{BuildWildPlacesBlock(false)}
{BuildShopInstructions(npcData)}";
    }

    /// <summary>
    /// Tone examples of the role (AIPromptConfig.roleSpecificExamples), for
    /// the chat prompt. Skipped if empty or if it still holds a quest token
    /// (architecture B2: the chat never writes [QUEST:...]).
    /// </summary>
    static string BuildRoleExamplesBlock(AIPromptConfig config)
    {
        string examples = config != null ? config.roleSpecificExamples : null;
        if (string.IsNullOrWhiteSpace(examples)) return string.Empty;
        if (examples.IndexOf("[QUEST", System.StringComparison.OrdinalIgnoreCase) >= 0)
        {
            Debug.LogWarning($"[AI] {config.name}.roleSpecificExamples contient un token [QUEST:...] : exemples ignorés (architecture B2).");
            return string.Empty;
        }
        return "\n" + examples.Trim() + "\n";
    }

    /// <summary>
    /// Natural landmarks (wild QuestZones) for the prompts. Chat: display names
    /// and descriptions, so NPCs can cite them. Quest analysis: the exact
    /// snake_case identifiers usable as a token zone. Empty if there is none.
    /// </summary>
    static string BuildWildPlacesBlock(bool forQuestAnalysis)
    {
        if (QuestZoneManager.Instance == null) return string.Empty;
        List<QuestZone> wild = QuestZoneManager.Instance.GetWildZones();
        if (wild.Count == 0) return string.Empty;

        var sb = new StringBuilder();
        if (forQuestAnalysis)
        {
            sb.Append("\nLIEUX NATURELS — identifiants EXACTS utilisables comme zone pour EXPLORE, FETCH ou INTERACT ")
              .Append("(jamais pour TALK ou DELIVERY : personne n'y vit) : ")
              .Append(string.Join(", ", wild.Select(z => z.zoneName)))
              .Append(". Si le PNJ a cité l'un de ces lieux, utilise son identifiant exact.");
            return sb.ToString();
        }

        sb.AppendLine("LIEUX NATURELS DE LA PLANÈTE (inhabités ; vous les connaissez de réputation) :");
        foreach (QuestZone z in wild)
        {
            sb.Append("- ").Append(z.DisplayName);
            if (!string.IsNullOrWhiteSpace(z.description)) sb.Append(" : ").Append(z.description.Trim());
            sb.AppendLine();
        }
        sb.Append("Vous pouvez les évoquer naturellement (conseil, rumeur, souvenir, danger) — sans en parler à chaque réplique.");
        return sb.ToString();
    }

    /// <summary>
    /// Cherche le Shop du PNJ par nom dans la scene et l'ouvre. Differe
    /// pour laisser le temps au joueur de lire la phrase d'invite avant que
    /// le panneau de boutique se superpose au dialogue.
    /// </summary>
    IEnumerator OpenShopForDelayed(string npcName, float delay, bool sell = false)
    {
        Debug.Log($"[ShopOpen] Scheduled in {delay}s for '{npcName}'");
        // Realtime obligatoire : pendant un dialogue, Time.timeScale=0
        // (UnifiedUIManager pause le jeu) — un WaitForSeconds normal
        // ne s'ecoule jamais et la coroutine reste bloquee.
        yield return new WaitForSecondsRealtime(delay);
        foreach (var npc in FindObjectsByType<NPC>(FindObjectsSortMode.None))
        {
            if (npc.npcName != npcName) continue;
            var shop = npc.GetComponent<Shop>();
            if (shop == null) { Debug.LogWarning($"[ShopOpen] NPC '{npcName}' trouve mais pas de Shop component"); yield break; }
            if (ShopUI.Instance == null)
            {
                var go = new GameObject("ShopUI");
                go.AddComponent<ShopUI>();
            }
            Debug.Log($"[ShopOpen] Opening shop for '{npcName}'");
            ShopUI.Instance.OpenFor(shop, sell);
            yield break;
        }
        Debug.LogWarning($"[ShopOpen] NPC '{npcName}' introuvable en scene");
    }

    /// <summary>
    /// Instructions specifiques pour les marchands. L'OUVERTURE de la
    /// boutique est decidee par un appel d'analyse separe
    /// (AnalyzeForShopIntent), pas par un token dans le chat. Le chat
    /// doit juste preparer l'invite si le joueur demande a voir.
    /// </summary>
    string BuildShopInstructions(NPCData npcData)
    {
        // What it buys from the traveller (BUG-20261217-221533), shop keeper or not.
        string resale = !npcData.buysGoods ? string.Empty
                      : TalkOf(npcData) != null ? TalkOf(npcData).ResaleBlock   // a client's talk: its own goods (lot mp_dialogue)
                      : ShopBuyers.PromptBlock(ShopOfNpc(npcData.name), PlayerRegistry.LocalInventory);
        if (!npcData.hasShop) return resale;
        return @"

ROLE MARCHAND — distingue 3 cas d'usage selon ce que le joueur demande :

1. Le joueur veut VOIR / ACHETER tes articles (« qu'as-tu », « montre-moi ta
   boutique », « je veux acheter »...) : invite-le verbalement (« Approche,
   regarde mon etalage »). Le panneau de boutique s'ouvre automatiquement
   apres ta reponse, tu n'as RIEN a faire de plus. N'INVENTE JAMAIS un
   article absent de ton catalogue 'Catalogue de TA boutique' fourni plus
   loin.

2. Le joueur cherche DU TRAVAIL ou DES CREDITS (« tu as du boulot »,
   « je n'ai pas de credit »...) : ne le sales-pitch PAS. Propose-lui un
   service ou un travail naturel pour un marchand (ramener une marchandise
   rare, livrer un colis, retrouver un fournisseur disparu) — c'est plus
   coherent : il pourra revenir acheter ensuite avec les credits gagnes.
   Ne liste PAS tes articles dans ce cas.

3. Bavardage / autre : roleplay normal, sans pousser ni la vente ni la
   quete.

JAMAIS de cumul des cas 1 et 2 dans la meme reponse — c'est confus pour le
joueur. Si tu hesites entre les deux, prends le cas 2 (proposer du travail
plutot que de vendre a un joueur sans credit)." + resale;
    }

    static Shop ShopOfNpc(string npcName)
    {
        foreach (var npc in FindObjectsByType<NPC>(FindObjectsSortMode.None))
            if (npc.npcName == npcName) return npc.GetComponent<Shop>();
        return null;
    }

    /// <summary>
    /// Injecte le CATALOGUE REEL du marchand dans le contexte IA. Sans
    /// cela le PNJ marchand hallucine ses propres produits (ex. invente
    /// 'reliques antiques, gemmes du Createur, armes legendaires' alors
    /// qu'il a juste 1 fusil et 1 gourde). Vide si pas de Shop.
    /// </summary>
    void InjectShopCatalogContext(NPCData npcData)
    {
        if (!npcData.hasShop) return;

        // Cherche le Shop component dans la scene par nom.
        Shop shop = null;
        foreach (var npc in FindObjectsByType<NPC>(FindObjectsSortMode.None))
        {
            if (npc.npcName != npcData.name) continue;
            shop = npc.GetComponent<Shop>();
            break;
        }
        if (shop == null || shop.catalog == null) return;

        if (shop.catalog.Count == 0)
        {
            currentConversation.Add(new OpenAIMessage("system",
                "Catalogue de TA boutique (LISTE EXHAUSTIVE) : VIDE. Tu n'as " +
                "RIEN a vendre actuellement. Si le joueur demande, dis-le " +
                "honnetement (rupture de stock, en attente de cargaison, etc) " +
                "et n'invente AUCUN produit."));
            return;
        }

        var sb = new System.Text.StringBuilder();
        sb.Append("Catalogue de TA boutique (LISTE EXHAUSTIVE — tu n'as RIEN d'AUTRE) : ");
        for (int i = 0; i < shop.catalog.Count; i++)
        {
            var it = shop.catalog[i];
            if (i > 0) sb.Append(", ");
            // Today's price and stock (BACKLOG 1130: the NPC invented « cinq cents crédits » for a 50).
            int qty = ShopStock.Quantity(shop, it.itemName);
            sb.Append(it.itemName).Append(" (").Append(ShopStock.BuyPrice(shop, it)).Append(" credits");
            if (qty <= 0) sb.Append(", epuise");
            if (!string.IsNullOrWhiteSpace(it.description))
                sb.Append(" — ").Append(it.description);
            sb.Append(")");
        }
        sb.Append(". REGLE STRICTE : si on te demande ce que tu vends, ");
        sb.Append("enumere UNIQUEMENT ces produits. N'invente JAMAIS d'autres ");
        sb.Append("articles (pas de 'reliques antiques', 'armes legendaires', ");
        sb.Append("'cristaux mystiques' improvises). Tu peux les decrire avec ");
        sb.Append("ton ton de marchand, mais le contenu doit etre exactement ");
        sb.Append("cette liste. PRIX : cite un prix UNIQUEMENT tel qu'il est ");
        sb.Append("ecrit ici, en chiffres ; sinon ne cite aucun prix et invite a ");
        sb.Append("regarder ton etalage. Un article epuise ne se vend pas.");

        currentConversation.Add(new OpenAIMessage("system", sb.ToString()));
    }
    
    IEnumerator GetAIResponse(NPCData npcData, bool isWelcome)
    {
        if (DialogueUI.Instance != null)
        {
            DialogueUI.Instance.ShowLoadingState(true);
        }

        // Passe par l'abstraction IA (AIService) au lieu d'appeler OpenAI en dur.
        // Le modèle n'est pas imposé : le provider actif applique le sien.
        var request = new AIRequest(
            BuildChatRequestMessages(npcData.name),
            aiConfig.temperature, aiConfig.maxTokens);

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.AI)) Debug.Log($"[AI] Envoi requête IA pour {npcData.name}");

        // Chronomètre la latence réelle de l'appel IA (diagnostic des délais).
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        yield return StartCoroutine(AIService.Provider.Complete(request, response =>
        {
            stopwatch.Stop();

            if (DialogueUI.Instance != null)
            {
                DialogueUI.Instance.ShowLoadingState(false);
            }

            if (response.success)
            {
                ProcessAIResponse(response.text, npcData, isWelcome, stopwatch.Elapsed.TotalSeconds);
            }
            else
            {
                Debug.LogError($"Erreur IA : {response.error}");
                UseFallback(npcData, isWelcome, "");
            }
        }));
    }

    // Appel 1 — traite la réponse de CHAT (roleplay pur). Ne détecte aucune
    // quête : la détection se fait dans l'appel d'analyse séparé (AnalyzeForQuest).
    void ProcessAIResponse(string aiContent, NPCData npcData, bool isWelcome, double responseSeconds)
    {
        if (string.IsNullOrEmpty(aiContent))
        {
            Debug.LogError("Réponse IA vide");
            UseFallback(npcData, isWelcome, "");
            return;
        }

        try
        {
            string aiResponse = aiContent.Trim();

            // Strip de tout token [SHOP] eventuel : le chat ne devrait pas
            // l'emettre, l'analyse separee (AnalyzeForShopIntent) decide.
            // Si Ollama le laisse fuir on ne veut pas l'afficher au joueur.
            if (npcData.hasShop)
            {
                aiResponse = System.Text.RegularExpressions.Regex.Replace(
                    aiResponse, @"\[SHOP\]", "",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
            }

            // Sécurité : le chat ne doit pas produire de token QUEST. Si le
            // modèle en glisse un malgré tout, on le retire de l'affichage —
            // il ne crée aucune quête (la détection est faite par l'appel
            // d'analyse séparé).
            if (QuestTokenDetector.Instance != null)
                aiResponse = QuestTokenDetector.Instance.CleanMessageFromTokens(aiResponse);

            // Token [PLANET:Nom] : si le PNJ a invente un nom de planete,
            // il l'inclut via ce token. On le capture et on le retire avant
            // affichage. La regex tolere tout token mal forme.
            aiResponse = ExtractAndStripPlanetToken(aiResponse);
            LockPlanetNameWithoutToken(aiResponse, npcData.name);

            // Petits modeles : didascalie (« Je le regarde... ») + guillemets autour
            // de la replique. Nettoyage deterministe, prudent (ChatReplyCleaner).
            string cleaned = ChatReplyCleaner.Clean(aiResponse, npcData.name);
            if (cleaned != aiResponse && GlobalDebugManager.IsDebugEnabled(DebugSystem.AI))
                Debug.Log($"[AI] Réplique nettoyée ({npcData.name}) : « {aiResponse} » -> « {cleaned} »");
            aiResponse = cleaned;

            // The model spoke as an AI or recited its prompt: an in-character line instead.
            if (CharacterBreakGuard.BreaksCharacter(aiResponse))
            {
                string deflection = CharacterBreakGuard.Deflection(npcData.name, aiResponse);
                if (GlobalDebugManager.IsDebugEnabled(DebugSystem.AI))
                    Debug.Log($"[AI] Réplique hors personnage remplacée ({npcData.name}) : « {aiResponse} » -> « {deflection} »");
                aiResponse = deflection;
            }

            // Later talk the same day: the model was told not to greet; strip it if it did anyway.
            bool sameDayWelcome = isWelcome && sameDayWelcomeByNpc.Remove(npcData.name);
            if (sameDayWelcome)
            {
                string unGreeted = NPCGreetingRules.StripLeadingGreeting(aiResponse, out bool stripped);
                if (stripped && GlobalDebugManager.IsDebugEnabled(DebugSystem.AI))
                    Debug.Log($"[AI] Salutation retirée ({npcData.name}, déjà salué aujourd'hui) : « {aiResponse} » -> « {unGreeted} »");
                aiResponse = unGreeted;
            }

            if (isWelcome) aiResponse = ReplaceRepeatedWelcome(npcData.name, aiResponse, sameDayWelcome);

            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.AI)) Debug.Log($"[AI] 🤖 Réponse de chat ({npcData.name}) en {responseSeconds:N1} s : {aiResponse}");

            currentConversation.Add(new OpenAIMessage("assistant", aiResponse));
            memory.RecordTurn(npcData.name, "assistant", aiResponse);
            NetDialogue.NoteNpcLine(npcData.name, aiResponse);   // session host: the other players may listen (lot mp_dialogue2)
            ToneDownDangerIfTold(npcData.name, aiResponse);
            RemoteTalk remote = TalkOf(npcData);   // a network client's talk, run here by the host (lot mp_dialogue)
            if (remote == null) PlaceTales.NoteReply(npcData.name, aiResponse);   // places named by the NPC go on the map (exploration)

            string formattedResponse = $"{npcData.name}: {aiResponse}";
            if (remote == null) SaveMessageToHistory(npcData.name, formattedResponse, false);

            if (remote != null) remote.SendReply(formattedResponse, aiResponse, isWelcome);
            else if (isWelcome)
                DialogueUI.Instance.StartAIDialogue(npcData, formattedResponse);
            else
                DialogueUI.Instance.ShowText(formattedResponse);

            // Appel 4 — actions annoncées par la réplique (suivre, s'asseoir, donner) :
            // appel séparé, ne tourne que si la réplique contient un mot d'action (NPCDialogueActions).
            string lastPlayerMessage = isWelcome ? null : currentConversation.LastOrDefault(m => m.role == "user")?.content;
            if (remote != null) remote.SendActions(lastPlayerMessage, aiResponse);   // its local NPC acts on the client
            else StartCoroutine(NPCDialogueActions.Analyze(this, npcData, lastPlayerMessage, aiResponse));

            // Appel 2 — analyse de quête séparée. Jamais sur le simple accueil :
            // le joueur n'a encore rien demandé.
            if (!isWelcome)
            {
                string playerMessage = currentConversation.LastOrDefault(m => m.role == "user")?.content ?? "(inconnu)";
                StartCoroutine(AnalyzeForQuest(npcData, playerMessage, aiResponse));

                // Appel 3 — analyse d'intention SHOP, parallele a l'analyse
                // de quete. Plus fiable que de compter sur Ollama pour
                // emettre [SHOP] dans le chat.
                Debug.Log($"[ShopIntent] dispatch check — npc={npcData.name} hasShop={npcData.hasShop} buysGoods={npcData.buysGoods}");
                if (npcData.hasShop || npcData.buysGoods)
                    StartCoroutine(AnalyzeForShopIntent(npcData, playerMessage));
            }
            else
            {
                // L'accueil ne déclenche pas d'analyse de quête, mais on le
                // journalise quand même : c'est ici qu'on voit si un PNJ se
                // souvient du joueur (sa façon de le resaluer).
                MissionProposalLogger.Log(npcData.name, npcData.role, "(accueil du PNJ)",
                                          aiResponse, "(accueil — pas d'analyse de quête)",
                                          null, responseSeconds);
            }
        }
        catch (System.Exception e)
        {
            Debug.LogError($"Erreur traitement réponse de chat : {e.Message}");
            UseFallback(npcData, isWelcome, "");
        }
    }
    
    /// <summary>
    /// A welcome that only says again one of the NPC's last lines (F7 BUG-20261218-115550 / 115637: the same request about
    /// the raptors at every welcome, hand-in included) is replaced by a plain one: the hand-in welcome of the quest that
    /// is ready (<see cref="QuestTurnInPrompt.FallbackWelcome"/>), else « Oui ? » the same day, else a short greeting.
    /// </summary>
    string ReplaceRepeatedWelcome(string npcName, string reply, bool sameDay)
    {
        var entry = memory.Get(npcName);
        if (!NPCGreetingRules.RepeatsRecentLine(reply, entry != null ? entry.turns : null)) return reply;
        JournalQuest handIn = QuestJournal.Instance != null ? QuestJournal.Instance.GetActiveQuestFrom(npcName) : null;
        string replacement = handIn != null && handIn.AreObjectivesComplete ? QuestTurnInPrompt.FallbackWelcome(handIn)
                           : sameDay ? "Oui ?"
                           : "Bonjour, voyageur. Que puis-je pour vous ?";
        Debug.Log($"[AI] Accueil qui répète une réplique précédente ({npcName}) : « {reply} » -> « {replacement} »");
        return replacement;
    }

    // Prompt de l'appel 2 : analyse de quête. Mono-tâche — décider si le joueur
    // cherche une mission et, le cas échéant, produire UN token. Aucun roleplay.
    string BuildQuestAnalysisPrompt(NPCData npcData)
    {
        return $@"Tu es un analyseur de quêtes pour un jeu d'aventure ({WorldLore.ShortSetting}). On te donne la conversation entre un voyageur (le joueur) et un PNJ.

LE PNJ :
- Nom : {npcData.name}
- Rôle : {npcData.role}

TA TÂCHE : déterminer si, dans son DERNIER message, le joueur cherche une mission — soit en demandant explicitement du travail, soit en acceptant de s'occuper d'un problème que le PNJ vient d'évoquer.

- Si OUI : génère UNE quête cohérente avec la conversation, sous la forme d'UN SEUL token.
- Si NON : réponds exactement NONE.
- Exception, DON DE NOURRITURE : si le joueur demande simplement à manger à {npcData.name} (« tu as à manger ? », « j'ai faim »), sans chercher de mission, réponds [GIVE:provisions_de_route:1]. Le jeu décide s'il peut donner.
- Dans le doute : NONE. Un simple bavardage, une question, une politesse, une remarque ne sont PAS une demande de mission.
- Ta réponse entière doit être SOIT un token, SOIT le mot NONE. Aucun autre texte.

FORMATS DE TOKEN (les mots en MAJUSCULES sont à REMPLACER) :
[QUEST:FETCH:NOM_OBJET:ZONE:QUANTITÉ]        — rapporter des objets ordinaires
[QUEST:DELIVERY:NOM_OBJET:DESTINATAIRE:ZONE] — livrer quelque chose à quelqu'un
[QUEST:EXPLORE:ZONE]                         — explorer une zone
[QUEST:TALK:PERSONNAGE:ZONE]                 — aller parler à quelqu'un
[QUEST:INTERACT:NOM_OBJET:ZONE]              — aller examiner une INSCRIPTION gravée dans la pierre (stèle, pierre gravée, linteau, borne) ; NOM_OBJET la nomme (« stele_du_gue », « pierre_gravee_des_anciens »). Pas un objet à rapporter (FETCH), pas une machine.
[QUEST:TREASURE:NOM_DU_TRESOR]               — DÉTERRER un trésor à un endroit aléatoire de la carte (PAS DE ZONE — le jeu place le trésor)
[GIVE:provisions_de_route:1]                  — le PNJ donne à manger (voir DON DE NOURRITURE ; ce n'est pas une quête)
Forme complète : [QUEST:FETCH:<objet_en_snake_case>:<zone>:<quantité>] — chaque <…> est remplacé par une valeur tirée de la conversation.
NOM_OBJET = le nom CONCRET, en snake_case, de la chose DONT LE PNJ A PARLÉ : reprends ses mots (« des {AnalysisExampleWords} » → {AnalysisExampleObject}). JAMAIS « objet », « chose », « truc », « item » : un tel token est REJETÉ et le joueur n'aura pas de mission. FETCH a TOUJOURS 4 champs après QUEST (la quantité est obligatoire).

ZONES VALIDES pour les types AVEC zone (utilise UNIQUEMENT celles-ci) : grange, forge, poste_de_garde, herboristerie, guerisseur, grenier, market, residential, ruins, wilderness (lieu naturel) — ou un identifiant EXACT de zone donné plus bas dans ces instructions, s'il y en a.{BuildWildPlacesBlock(true)}
(TREASURE n'a pas de zone — son emplacement est tiré au hasard sur la carte.){ObserveQuestRules.BuildAnalysisPromptBlock()}

CHOIX DU TYPE :
- TRIGGER TREASURE : UNIQUEMENT si le joueur, dans son DERNIER message, demande
  du travail ou accepte de chercher / déterrer quelque chose, ET que la
  conversation parle d'un trésor, d'une relique, d'un objet enfoui ou perdu
  (« trésor », « enfoui », « déterrer », « creuser », « relique », « fouille »...).
  Alors réponds [QUEST:TREASURE:nom_du_tresor] : un seul identifiant
  snake_case, sans zone et sans deux-points.
- Le joueur qui regarde un étalage, demande à voir la boutique, ou un marchand
  qui énumère ses marchandises (même des « reliques ») → NONE.
- Si le sujet est un objet quelconque qu'on récupère dans une zone connue
  (outils, échantillons, marchandises, paquets) → FETCH.
- En cas d'hésitation entre FETCH 'trésor' et TREASURE : choisis TREASURE.
  En cas d'hésitation entre une mission et NONE : choisis NONE.{HamletNeedsAnalysis.BuildPromptBlock(npcData.name)}

RÈGLES :
- La quête doit découler d'un sujet CONCRET de la conversation : un objet, un lieu, un problème ou un besoin réellement évoqué. Si le joueur exprime de l'intérêt mais qu'aucun sujet concret n'a été abordé, réponds NONE.
- FETCH : si le joueur parle d'UN seul objet, la quantité est 1.
- Le destinataire d'une DELIVERY et la cible d'un TALK sont des personnages avec un nom propre inventé. RÈGLE STRICTE : invente un prénom (et éventuellement un nom/épithète). EXEMPLES VALIDES : « Maître Orin », « Dame Sevra », « Korvyn », « Yliss l'Errante », « Capitaine Brann ». INTERDIT : « le garde », « l'apothicaire », « un marchand », « le frère », « le destinataire », « contact », « informateur » — tout terme générique est REFUSÉ. INTERDIT : un nom de zone (grange, market, etc.) en position destinataire/cible.
- INTERDIT : une quête TALK ou DELIVERY ne doit JAMAIS cibler {npcData.name} (le PNJ courant). On n'envoie pas le joueur parler à la personne avec qui il discute déjà — la cible est forcément un AUTRE personnage.{BuildActiveQuestsAnalysisContext()}{BuildNPCQuestAnalysisContext(npcData.name)}{QuestProposalGuard.AnalysisBlock(npcData.name)}";
    }

    /// <summary>
    /// Composants <see cref="INPCDialogueContext"/> du PNJ (ex. marchand
    /// itinerant), retrouve par son nom exact. Vide si aucun.
    /// </summary>
    static INPCDialogueContext[] FindNPCContextSources(string npcName)
    {
        if (string.IsNullOrEmpty(npcName)) return new INPCDialogueContext[0];
        foreach (var npc in FindObjectsByType<NPC>(FindObjectsSortMode.None))
            if (npc.npcName == npcName)
                return npc.GetComponents<INPCDialogueContext>();
        return new INPCDialogueContext[0];
    }

    /// <summary>Appel de chat : faits propres au PNJ (route, nouvelles...).</summary>
    void InjectNPCComponentContext(string npcName)
    {
        foreach (var source in FindNPCContextSources(npcName))
        {
            string block = source.BuildChatContext();
            if (!string.IsNullOrWhiteSpace(block))
                currentConversation.Add(new OpenAIMessage("system", block));
        }
    }

    /// <summary>
    /// Appel d'analyse de quete : missions deja en cours du joueur (tous PNJ
    /// confondus), pour que l'IA ne repropose pas une quete equivalente.
    /// </summary>
    static string BuildActiveQuestsAnalysisContext()
    {
        return QuestManager.Instance != null
            ? QuestEquivalence.BuildAnalysisPromptBlock(QuestManager.Instance.activeQuests)
            : "";
    }

    /// <summary>Appel d'analyse de quete : consignes propres au PNJ (zones de son circuit...).</summary>
    static string BuildNPCQuestAnalysisContext(string npcName)
    {
        var sb = new StringBuilder();
        foreach (var source in FindNPCContextSources(npcName))
        {
            string block = source.BuildQuestAnalysisContext();
            if (!string.IsNullOrWhiteSpace(block))
                sb.Append("\n\n").Append(block);
        }
        return sb.ToString();
    }

    // Appel 2 — lancé après la réponse de chat. Analyse la conversation et
    // décide si une quête doit être proposée. Le chat lui-même n'émet aucun token.
    IEnumerator AnalyzeForQuest(NPCData npcData, string playerMessage, string chatReply)
    {
        // Pas de seconde quête tant qu'une quête est déjà active avec ce PNJ.
        if (QuestJournal.Instance != null)
        {
            var active = QuestJournal.Instance.GetActiveQuests()
                                     .FirstOrDefault(q => q.giverNPCName == npcData.name);
            if (active != null)
                yield break;
        }

        // Transcript de la conversation (dernières répliques seulement, borné),
        // fourni comme un seul bloc à analyser.
        var sb = new StringBuilder();
        var exchanges = currentConversation.Where(m => m.role == "user" || m.role == "assistant").ToList();
        foreach (var m in exchanges.Skip(Mathf.Max(0, exchanges.Count - SessionWindowMessages)))
        {
            if (m.role == "user")
                sb.AppendLine($"Joueur : {m.content}");
            else if (m.role == "assistant")
                sb.AppendLine($"{npcData.name} : {m.content}");
        }

        var messages = new List<OpenAIMessage>
        {
            new OpenAIMessage("system", BuildQuestAnalysisPrompt(npcData)),
            new OpenAIMessage("user",
                $"Voici la conversation :\n\n{sb}\n" +
                "D'après le DERNIER message du joueur, cherche-t-il une mission ? " +
                "Réponds uniquement par un token [QUEST:...] ou par NONE.")
        };

        // Température basse : l'analyse doit être stable, pas créative.
        var request = new AIRequest(messages, 0.3f, 60);
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        yield return StartCoroutine(AIService.Provider.Complete(request, response =>
        {
            stopwatch.Stop();
            if (response.success)
                ProcessQuestAnalysis(response.text, npcData, playerMessage, chatReply, stopwatch.Elapsed.TotalSeconds);
            else
                Debug.LogWarning($"[QuestAnalysis] Échec de l'appel : {response.error}");
        }));
    }

    // Appel 3 — analyse SHOP : decide si le joueur demande explicitement a
    // voir la boutique du marchand. Plus fiable que d'attendre que le chat
    // emette [SHOP] (qwen2.5 / Ollama suivent mal cette instruction).
    IEnumerator AnalyzeForShopIntent(NPCData npcData, string playerMessage)
    {
        Debug.Log($"[ShopIntent] START — npc={npcData.name} message='{playerMessage}'");
        if (string.IsNullOrWhiteSpace(playerMessage)) { Debug.Log("[ShopIntent] message vide, skip"); yield break; }
        if (TalkOf(npcData) == null && ShopUI.Instance != null && ShopUI.Instance.IsOpen) { Debug.Log("[ShopIntent] deja ouverte, skip"); yield break; }

        // Three answers (BUG-20261217-221533): ACHAT (see / buy the NPC's goods), VENTE (the traveller offers
        // to sell HIS goods), NON. The NPC's previous line is context only: the request must be the player's.
        string previousNpcLine = PreviousNpcLine(npcData.name);
        var messages = new List<OpenAIMessage>
        {
            new OpenAIMessage("system",
                "Tu es un analyseur d'intention pour un jeu d'aventure. Le joueur parle a un PNJ" +
                (npcData.hasShop ? " qui tient une boutique" : "") + (npcData.buysGoods ? " et qui rachete certaines marchandises" : "") +
                ". Classe le DERNIER message du joueur :\n" +
                "ACHAT : il demande EXPLICITEMENT a voir / consulter / ouvrir la boutique, le catalogue, le stock, " +
                "les marchandises du PNJ, ou il veut acheter.\n" +
                "VENTE : il propose EXPLICITEMENT de VENDRE ses propres objets au PNJ (« je veux vous vendre... », " +
                "« vous rachetez la viande ? », « je vous vends mes peaux »), ou il montre ses objets a vendre en reponse " +
                "directe au PNJ qui vient de lui demander ce qu'il a a vendre.\n" +
                "NON : tout le reste. Bavardage = NON. Mention en passant = NON. Question vague = NON. " +
                "Don ou cadeau = NON. Demande de travail = NON. Le PNJ qui parle de commerce sans demande du joueur = NON.\n" +
                "Reponds STRICTEMENT par ACHAT, VENTE ou NON. Aucun autre texte."),
            new OpenAIMessage("user",
                (string.IsNullOrWhiteSpace(previousNpcLine) ? "" : $"Replique precedente du PNJ (contexte) : « {previousNpcLine} »\n") +
                $"Message du joueur : « {playerMessage} »\nReponse : ACHAT, VENTE ou NON ?")
        };
        var request = new AIRequest(messages, 0.1f, 5);
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        yield return StartCoroutine(AIService.Provider.Complete(request, response =>
        {
            stopwatch.Stop();
            if (!response.success)
            {
                Debug.LogWarning($"[ShopIntent] Echec : {response.error}");
                return;
            }
            string raw = (response.text ?? string.Empty).Trim().ToUpperInvariant();
            bool sell = raw.StartsWith("VENTE") || raw.StartsWith("SELL");
            bool buy = !sell && (raw.StartsWith("ACHAT") || raw.StartsWith("OUI") || raw.StartsWith("YES") || raw.StartsWith("BUY"));
            // Log inconditionnel : critique pour diagnostiquer pourquoi
            // la boutique ne s'ouvre pas malgre une demande claire.
            Debug.Log($"[ShopIntent] ({stopwatch.Elapsed.TotalSeconds:N1}s) raw='{raw}' -> buy={buy} sell={sell}");
            if (buy && npcData.hasShop && TalkOf(npcData) != null)
                TalkOf(npcData).SendShop(false);   // the client opens its own shop (lot mp_dialogue)
            else if (buy && npcData.hasShop)
                StartCoroutine(OpenShopForDelayed(npcData.name, 0.8f));
            else if (sell && npcData.buysGoods)
                HandleSellOffer(npcData);
        }));
    }

    /// <summary>The traveller offered to sell (BUG-20261217-221533): the « Vendre » tab if he carries something this
    /// NPC buys today; else a toast and a note for the NPC's next reply. Never opens for nothing.</summary>
    void HandleSellOffer(NPCData npcData)
    {
        if (TalkOf(npcData) != null) { TalkOf(npcData).SendShop(true); return; }   // its goods are on the client (lot mp_dialogue)
        Shop shop = ShopOfNpc(npcData.name);
        if (shop == null || !shop.Buys) return;
        if (ShopBuyers.Offers(shop, PlayerRegistry.LocalInventory).Count > 0)
        {
            StartCoroutine(OpenShopForDelayed(npcData.name, 0.8f, sell: true));
            return;
        }
        string goods = ShopBuyers.Label(ShopBuyers.GoodsOf(shop));
        Debug.Log($"[ShopIntent] {npcData.name} : rien a racheter au voyageur ({goods}).");
        AddSystemNote(npcData.name, $"Le voyageur ne porte rien que vous rachetiez aujourd'hui (vous rachetez : {goods}). " +
                                    "S'il insiste, dites-le-lui franchement.");
        if (NotificationManager.Instance != null)
            NotificationManager.Instance.ShowInfo($"{npcData.name} rachète {goods} : vous n'en avez pas sur vous.");
    }

    /// <summary>The NPC's line just before the player's last message (context of the shop analysis), else null.</summary>
    string PreviousNpcLine(string npcName)
    {
        if (!conversationsByNpc.TryGetValue(npcName, out var conversation)) return null;
        int lastUser = conversation.FindLastIndex(m => m.role == "user");
        for (int i = lastUser - 1; i >= 0; i--)
            if (conversation[i].role == "assistant") return conversation[i].content;
        return null;
    }

    // Traite la sortie de l'appel 2 : extrait un éventuel token (validé par
    // QuestTokenDetector), le journalise, et le transmet à l'UI si une quête en sort.
    void ProcessQuestAnalysis(string analysisOutput, NPCData npcData, string playerMessage, string chatReply, double seconds)
    {
        using var talkScope = EnterTalk(TalkOf(npcData));   // a client's talk: its conversation (lot mp_dialogue); solo: null
        string raw = (analysisOutput ?? string.Empty).Trim();
        raw = RejectUngroundedExampleObjects(raw, chatReply, playerMessage);
        // Log inconditionnel : sortie d'analyse visible en build pour le diagnostic
        // (sans ça, impossible de savoir pourquoi un type de quête n'est jamais
        // émis — NONE silencieux versus token réel mais rejeté par validation).
        Debug.Log($"[QuestAnalysis] Sortie ({seconds:N1} s) : {raw}");

        // « Tu as à manger ? » : a gift, never a quest (NPCFoodGift, SPEC_survie §1.7).
        if (NPCFoodGift.IsGiveToken(raw))
        {
            HandleFoodGift(npcData);
            MissionProposalLogger.Log(npcData.name, npcData.role, playerMessage, chatReply, raw, null, seconds);
            return;
        }

        List<QuestToken> detectedQuests = null;
        if (QuestTokenDetector.Instance != null)
        {
            // Position du donneur + dernier échange : permettent de résoudre
            // la zone canonique émise par l'IA (« ruins ») vers la zone RÉELLE
            // que le PNJ vient de citer, ou la plus proche de lui.
            GameObject giver = QuestManagerHelper.FindExistingNPCByName(npcData.name);
            Vector3? giverPos = giver != null ? giver.transform.position : (Vector3?)null;
            detectedQuests = QuestTokenDetector.Instance.DetectQuestTokens(
                raw, giverPos, chatReply + "\n" + playerMessage);
            // A beast that prowls is hunted, not explored; a mission just handed in is not proposed again (F7 BUG-20261218-115637).
            detectedQuests = QuestProposalGuard.Filter(detectedQuests, npcData.name, giverPos, chatReply, playerMessage);
        }

        // Garde-fou deterministe : une quete equivalente a une quete deja en
        // cours (meme si un AUTRE PNJ l'a donnee) n'est jamais proposee — le
        // prompt le demande deja, mais un petit modele peut l'ignorer.
        if (detectedQuests != null && QuestManager.Instance != null)
        {
            detectedQuests = detectedQuests.Where(token =>
            {
                ActiveQuest duplicate = QuestManager.Instance.FindEquivalentActiveQuest(token, npcData.name);
                if (duplicate == null) return true;
                Debug.Log($"[QuestAnalysis] Proposition écartée (doublon) : « {token.description} » " +
                          $"≡ quête en cours « {duplicate.questData.description} » de {duplicate.giverNPCName}");
                return false;
            }).ToList();
        }

        MissionProposalLogger.Log(npcData.name, npcData.role, playerMessage,
                                  chatReply, raw, detectedQuests, seconds);

        if (detectedQuests != null && detectedQuests.Count > 0)
        {
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.AI)) Debug.Log($"[AI] 🎯 {detectedQuests.Count} quête(s) issue(s) de l'analyse");
            NetDialogue.NoteQuests(npcData.name, detectedQuests);   // session host: shown as text to listeners (lot mp_dialogue2)
            if (TalkOf(npcData) != null)
                TalkOf(npcData).SendQuests(detectedQuests);   // proposed on the client, accepted into the group journal
            else if (DialogueUI.Instance != null)
                DialogueUI.Instance.SetPendingQuests(detectedQuests, npcData.name);
        }
    }

    /// <summary>
    /// Adds a system note to <paramref name="npcName"/>'s conversation, read with its next reply
    /// (« vous venez de donner… »). No-op without a conversation with that NPC.
    /// </summary>
    public void AddSystemNote(string npcName, string note)
    {
        if (string.IsNullOrEmpty(npcName) || string.IsNullOrEmpty(note)) return;
        if (NetDialogueClient.ForwardNote(npcName, note)) return;   // network client: the conversation lives on the host
        if (conversationsByNpc.TryGetValue(npcName, out var conversation))
            conversation.Add(new OpenAIMessage("system", note));
    }

    /// <summary>
    /// Applies a [GIVE:...] answer: one portion a day from the hamlet's food, else the shop. The NPC
    /// is told what happened (system note for its next reply), the player gets a toast.
    /// </summary>
    void HandleFoodGift(NPCData npcData)
    {
        if (TalkOf(npcData) != null) { TalkOf(npcData).SendFoodGift(); return; }   // given on the client (lot mp_dialogue)
        NPCFoodGift.Outcome outcome = NPCFoodGift.TryGive(npcData.name, out string npcNote, out string toast);
        Debug.Log($"[QuestAnalysis] Don de nourriture ({npcData.name}) : {outcome}");
        if (!string.IsNullOrEmpty(npcNote)) AddSystemNote(npcData.name, npcNote);   // same as before; a client forwards it
        if (NotificationManager.Instance != null)
        {
            if (!string.IsNullOrEmpty(toast)) NotificationManager.Instance.ShowSuccess(toast);
            else if (outcome == NPCFoodGift.Outcome.StoreLow)
                NotificationManager.Instance.ShowInfo($"{npcData.name} n'a rien à partager : le hameau manque de vivres.");
        }
        if (outcome == NPCFoodGift.Outcome.StoreLow && npcData.hasShop)
            StartCoroutine(OpenShopForDelayed(npcData.name, 0.8f));
    }

    void UseFallback(NPCData npcData, bool isWelcome, string playerMessage)
    {
        if (TalkOf(npcData) != null) { SendRemoteFallback(TalkOf(npcData), isWelcome, playerMessage); return; }   // lot mp_dialogue
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.AI)) Debug.Log("[AI] Utilisation du mode fallback");
        
        string fallbackResponse;
        
        if (isWelcome)
        {
            fallbackResponse = GetFallbackWelcome(npcData);
            DialogueUI.Instance.StartAIDialogue(npcData, fallbackResponse);
        }
        else
        {
            fallbackResponse = GetFallbackResponse(npcData, playerMessage);
            DialogueUI.Instance.ShowAIResponse(fallbackResponse);
        }
    }
    
    // Short neutral lines when the AI cannot answer (no key, network error): no loop, no error panel (lot cle_hote).
    string GetFallbackWelcome(NPCData npcData)
    {
        string hint = IsConfigured() ? ""
            : NetSession.IsActive ? "\n<size=80%><i>(IA non configurée chez l'hôte de la partie : Options › Intelligence artificielle)</i></size>"
            : "\n<size=80%><i>(IA non configurée : Options › Intelligence artificielle)</i></size>";
        return $"{TextFormatter.FormatName(npcData.name)} vous salue d'un signe de tête, l'air occupé.{hint}";
    }
    
    string GetFallbackResponse(NPCData npcData, string playerMessage)
    {
        return $"{TextFormatter.FormatName(npcData.name)} hausse les épaules sans répondre.";
    }
    
    public void SaveMessageToHistory(string npcName, string message, bool isPlayer = false)
    {
        if (!conversationHistories.ContainsKey(npcName))
        {
            conversationHistories[npcName] = new ConversationHistory { npcName = npcName };
        }
        
        string formattedMessage = isPlayer ? $"Vous: {message}" : message;
        conversationHistories[npcName].messages.Add(formattedMessage);
        conversationHistories[npcName].hasSpokenBefore = true;
        
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.AI)) Debug.Log($"[AI] Message sauvé pour {npcName}: {formattedMessage}");
    }
    
    public ConversationHistory GetConversationHistory(string npcName)
    {
        if (conversationHistories.ContainsKey(npcName))
        {
            return conversationHistories[npcName];
        }
        return null;
    }
    
    public bool HasSpokenToNPC(string npcName)
    {
        return conversationHistories.ContainsKey(npcName) && conversationHistories[npcName].hasSpokenBefore;
    }

    /// <summary>
    /// Noms de tous les PNJ avec qui le joueur a deja parle. Lu par
    /// l'autocompletion de dialogue.
    /// </summary>
    public IEnumerable<string> GetSpokenNpcNames()
    {
        foreach (var kvp in conversationHistories)
        {
            if (kvp.Value != null && kvp.Value.hasSpokenBefore)
                yield return kvp.Key;
        }
    }

    /// <summary>
    /// Cohérence du monde : si un nom de planète a déjà été établi par un PNJ
    /// précédent, on l'injecte. Sinon on demande au PNJ d'en inventer un et
    /// de le mentionner naturellement — le post-traitement de la réponse
    /// extraira le nom (premier mot capitalisé proche du mot "planète").
    /// </summary>
    /// <summary>
    /// Detecte le token [PLANET:Nom] dans la reponse IA et fixe le nom dans
    /// WorldLore. Retourne la reponse SANS le token (a afficher au joueur).
    /// No-op si le nom est deja fixe (le token est tout de meme strippe).
    /// </summary>
    string ExtractAndStripPlanetToken(string aiResponse)
    {
        if (string.IsNullOrEmpty(aiResponse)) return aiResponse;

        var rx = new System.Text.RegularExpressions.Regex(
            @"\[PLANET:([^\]]+)\]",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var m = rx.Match(aiResponse);
        string candidate = m.Success ? m.Groups[1].Value.Trim() : null;
        bool validName = !string.IsNullOrEmpty(candidate) && candidate.Length >= 3 && candidate.Length <= 30;
        if (validName && WorldLore.Instance != null && !WorldLore.Instance.HasPlanetName)
        {
            WorldLore.Instance.SetPlanetName(candidate);
        }

        // Les petits modeles ecrivent souvent le token A LA PLACE du nom
        // (« Bienvenue sur [PLANET:Zorathis]. ») : le retirer laissait
        // « Bienvenue sur . ». Si le nom n'apparait pas ailleurs dans la
        // phrase, on remplace donc le token par le nom ; sinon on le retire.
        if (validName && aiResponse.IndexOf(candidate, System.StringComparison.OrdinalIgnoreCase) == m.Groups[1].Index)
        {
            string inlined = aiResponse.Substring(0, m.Index) + candidate + aiResponse.Substring(m.Index + m.Length);
            return rx.Replace(inlined, "").Trim();
        }
        // Strip (token mal forme ou nom deja present dans la phrase).
        return rx.Replace(aiResponse, "").Trim();
    }

    /// <summary>
    /// The first NPC may name the planet in plain text and forget the token:
    /// the name is then found by <see cref="PlanetNameHeuristic"/> and locked,
    /// so the next NPCs do not invent another one. No-op once a name is set.
    /// </summary>
    void LockPlanetNameWithoutToken(string reply, string npcName)
    {
        if (WorldLore.Instance == null || WorldLore.Instance.HasPlanetName) return;
        string guess = PlanetNameHeuristic.Find(reply);
        if (string.IsNullOrEmpty(guess)) return;
        WorldLore.Instance.SetPlanetName(guess);
        Debug.Log($"[AI] Nom de planete sans token, repere dans la replique de {npcName} : {guess}");
    }

    /// <summary>
    /// Détermine si le message en cache est devenu obsolète à cause du temps.
    /// Logique : on regarde si le message mentionne un libellé temporel
    /// DIFFÉRENT du libellé actuel. Si la cache dit "matin" et on est toujours
    /// le matin → reuse OK. Si la cache dit "soir" et on est le matin → re-gen.
    /// Si la cache ne mentionne aucun libellé temporel → reuse OK.
    /// </summary>
    bool TimeOfDayChangedSinceCachedWelcome(string npcName, string cachedMessage)
    {
        if (GameClock.Instance == null) return false;
        string current = GameClock.Instance.TimeOfDayLabel().ToLowerInvariant();
        if (string.IsNullOrEmpty(cachedMessage)) return false;
        string m = cachedMessage.ToLowerInvariant();

        // Tous les libellés temporels possibles (alignés sur GameClock.TimeOfDayLabel).
        string[] labels = { "matin", "midi", "après-midi", "apres-midi", "soir", "nuit", "aube", "aurore", "crépuscule", "crepuscule" };

        bool mentionsCurrent = m.Contains(current);
        bool mentionsAnyOther = false;
        foreach (var l in labels)
        {
            if (l == current) continue;
            // 'midi' est inclus dans 'après-midi' : on s'assure de matcher le mot entier.
            if (System.Text.RegularExpressions.Regex.IsMatch(m, $@"\b{System.Text.RegularExpressions.Regex.Escape(l)}\b"))
            {
                mentionsAnyOther = true;
                break;
            }
        }

        // Obsolète si le message évoque un autre moment de la journée que celui en cours.
        return mentionsAnyOther && !mentionsCurrent;
    }

    /// <summary>
    /// True si une injection (system message) a ete ajoutee dans la cache
    /// APRES le dernier message assistant. Sert a invalider la reprise sans
    /// IA quand un fait nouveau a ete injecte (typiquement
    /// InjectGiverCompletionMemory au turn-in de quete) — sinon le PNJ
    /// redirait verbatim sa demande de quete alors qu'elle est accomplie.
    /// </summary>
    bool HasInjectionsSinceLastAssistant(List<OpenAIMessage> conversation)
    {
        // On scanne depuis la fin et on note s'il y a au moins un system
        // AVANT de rencontrer le dernier assistant.
        bool sawSystem = false;
        for (int i = conversation.Count - 1; i >= 0; i--)
        {
            var msg = conversation[i];
            if (msg.role == "assistant") return sawSystem;
            if (msg.role == "system") sawSystem = true;
        }
        return sawSystem;
    }

    void InjectWorldLoreContext()
    {
        if (WorldLore.Instance == null) return;

        if (WorldLore.Instance.HasPlanetName)
        {
            currentConversation.Add(new OpenAIMessage("system",
                $"Lore monde : les colons appellent cette planète {WorldLore.Instance.PlanetName}, un nom " +
                "jamais bien fixé : vous pouvez hésiter, employer un surnom ou plaisanter sur ce nom, mais " +
                "c'est celui-là qu'on entend le plus ; n'en inventez pas un tout autre. " +
                "N'utilisez PAS le token [PLANET:...] : le nom est deja fixe."));
        }
        else
        {
            currentConversation.Add(new OpenAIMessage("system",
                "Lore monde : la planète sur laquelle vous vivez n'a pas encore été " +
                "nommée. Quand vous l'evoquez pour la PREMIERE fois (entree en matiere, " +
                "remarque naturelle), inventez un nom court (1-3 syllabes, sonorite " +
                "exotique) et collez UN SEUL token [PLANET:NomChoisi] a la fin de votre " +
                "phrase — le token est SILENCIEUX pour le joueur (retire avant affichage) " +
                "mais verrouille le nom pour TOUS les futurs dialogues. Sans ce token, le " +
                "nom inventé sera perdu et un autre PNJ en proposera un different. " +
                "EVITE les exemples de jeux video connus (Krynn, Tatooine, Arrakis...) — " +
                "invente VRAIMENT."));
        }
    }

    /// <summary>
    /// Si le joueur a récemment trouvé une note que ce PNJ ne connaît pas
    /// encore, on injecte le contenu dans son contexte — il peut s'en
    /// servir comme entrée en matière ("Vous portez là un parchemin
    /// curieux...") ou réagir si le joueur en parle.
    /// </summary>
    void InjectLoreContext(string npcName)
    {
        if (activeTalk != null) { AddSystemMessage(activeTalk.LoreLine); return; }   // a client's notes (lot mp_dialogue)
        if (LoreLibrary.Instance == null) return;
        var note = LoreLibrary.Instance.GetUninjectedNoteFor(npcName);
        if (note == null) return;
        currentConversation.Add(new OpenAIMessage("system",
            $"Information complémentaire : le voyageur a trouvé une note intitulée " +
            $"« {note.title} » qui dit : « {note.content} ». Vous pouvez y faire référence " +
            "si la conversation s'y prête (par curiosité, par lecture mentale...) mais " +
            "ne pas l'imposer."));
    }

    /// <summary>
    /// Glisse une rumeur fraîche dans le contexte. Sert à propager les
    /// exploits du joueur entre PNJ — chacun en apprend une au max par
    /// dialogue, marquée comme déjà entendue (RumorPool gère le suivi).
    /// </summary>
    void InjectRumorContext(string npcName)
    {
        if (RumorPool.Instance == null) return;
        var rumor = RumorPool.Instance.GetFreshRumorFor(npcName);
        if (rumor == null) return;
        currentConversation.Add(new OpenAIMessage("system",
            $"Rumeur entendue récemment : « {rumor.text} » Vous pouvez l'évoquer " +
            "naturellement si la conversation s'y prête, comme un on-dit, sans en " +
            "faire toute une affaire."));
    }

    /// <summary>
    /// Souvenirs de creatures pas encore racontes (fuite, poursuite, morsure
    /// ratee, joueur croque sous ses yeux) : voir <see cref="NPCCreatureMemory"/>.
    /// Appel de chat uniquement — l'analyse de quete ne les voit pas.
    /// </summary>
    void InjectCreatureMemoryContext(string npcName)
    {
        string block = NPCCreatureMemory.ConsumeFreshPromptBlock(npcName);
        if (block != null)
            currentConversation.Add(new OpenAIMessage("system", block));
    }

    /// <summary>
    /// Liste ce que le joueur porte pour que le PNJ puisse rebondir s'il y
    /// fait reference. Les items "remarquables" (notes, items de quete,
    /// tresors) peuvent etre evoques spontanement par le PNJ ; les autres,
    /// uniquement si le joueur les mentionne. Si le joueur evoque un objet
    /// ABSENT de cette liste, le PNJ doit douter au lieu de jouer le jeu.
    /// </summary>
    void InjectInventoryContext()
    {
        if (activeTalk != null) { AddSystemMessage(activeTalk.InventoryLine); return; }   // a client's bag (lot mp_dialogue)
        if (PlayerRegistry.LocalInventory == null) return;
        var items = PlayerRegistry.LocalInventory.GetAllItems();
        if (items == null || items.Count == 0) return;

        // Format compact, separe les remarquables des banals pour guider le
        // niveau de reactivite du PNJ.
        var remarkable = new System.Text.StringBuilder();
        var ordinary = new System.Text.StringBuilder();
        foreach (var it in items)
        {
            bool isReadable = !string.IsNullOrEmpty(it.readableContent);
            bool isQuest = !string.IsNullOrEmpty(it.questId);
            string label = $"{it.itemName}{(it.quantity > 1 ? $" x{it.quantity}" : "")}";
            if (isReadable) label += " (note)";
            else if (isQuest) label += " (objet de quete)";

            var sb = (isReadable || isQuest) ? remarkable : ordinary;
            if (sb.Length > 0) sb.Append(", ");
            sb.Append(label);
        }

        var msg = new System.Text.StringBuilder("Inventaire du joueur (LISTE EXHAUSTIVE — il ne possede RIEN d'autre) : ");
        if (remarkable.Length > 0) msg.Append("[remarquables] ").Append(remarkable);
        if (remarkable.Length > 0 && ordinary.Length > 0) msg.Append(" ; ");
        if (ordinary.Length > 0) msg.Append("[divers] ").Append(ordinary);
        msg.Append(". REGLE STRICTE : tout objet ABSENT de cette liste n'existe PAS dans les mains du joueur. ");
        msg.Append("Cela couvre AUSSI les references vagues : si le joueur dit \"regardez\", \"tenez\", \"voici\", \"je vous montre\", \"il est la\", sans nommer un objet PRESENT dans la liste, c'est du vide — tu ne vois RIEN. ");
        msg.Append("Tu n'inventes JAMAIS la description, la lumiere, les runes, l'energie, les proprietes ou meme la forme d'un objet hors-liste. ");
        msg.Append("Tu refuses avec TES PROPRES MOTS, dans ton personnage, en variant la formulation (jamais deux fois la meme phrase). Pas de yes-and, jamais. ");
        msg.Append("Pour les objets DE la liste : tu peux rebondir naturellement, avec mesure. Les [remarquables] peuvent meme amorcer le sujet si la conversation s'y prete ; ");
        msg.Append("les [divers], seulement si le joueur les mentionne. Sois nuance, pas omniscient — interesse-toi a l'objet sans pretendre tout en savoir.");

        currentConversation.Add(new OpenAIMessage("system", msg.ToString()));
    }

    /// <summary>
    /// Injecte un fait dans le contexte IA d'un PNJ (sans l'afficher dans
    /// l'historique visible du joueur). Utilisé p.ex. au retour d'une quête
    /// EXPLORE : le PNJ qui a donné la mission "sait" ce que le joueur a vu.
    /// </summary>
    public void InjectContextForNPC(string npcName, string fact)
    {
        if (string.IsNullOrWhiteSpace(npcName) || string.IsNullOrWhiteSpace(fact)) return;
        if (NetDialogueClient.ForwardContext(npcName, fact)) return;   // network client: the NPC's memory lives on the host

        // Conversation open with this very NPC (e.g. FETCH turn-in from the
        // dialogue): the NPC learns it right away. Otherwise it waits (saved)
        // for the next conversation. Either way the summary folds it in later.
        bool live = npcName == activeNpcName && currentConversation != null
                    && DialogueUI.Instance != null && DialogueUI.Instance.IsDialogueOngoing();
        if (live)
        {
            currentConversation.Add(new OpenAIMessage("system", $"Information complémentaire : {fact}"));
            memory.AddSeenNote(npcName, fact);
        }
        else if (TryAddToRemoteTalk(npcName, $"Information complémentaire : {fact}"))   // a client talks to it now (lot mp_dialogue)
        {
            memory.AddSeenNote(npcName, fact);
        }
        else
        {
            memory.AddPendingNote(npcName, fact);
        }

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.AI))
            Debug.Log($"[AI] Contexte injecté pour {npcName} : {fact}");
    }
    
    public bool IsConfigured()
    {
        return NetDialogueClient.RoutesToHost   // client: the host's AI
            || (AIService.Provider != null && AIService.Provider.IsConfigured);   // OpenAI with a key, or Ollama (lot cle_hote)
    }
    
    public void ResetConversation()
    {
        currentConversation?.Clear();
    }
    
    public void ClearAllHistory()
    {
        conversationHistories.Clear();
        conversationsByNpc.Clear();
        prefixCountByNpc.Clear();
        dangerMessageByNpc.Clear();
        dangerSpeciesByNpc.Clear();
        memory.Clear();
        summaryQueue.Clear();
        activeNpcName = null;
        NPCCreatureMemory.Clear();
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.AI)) Debug.Log("[AI] Historique des conversations effacé");
    }

    /// <summary>Snapshot des conversations pour le save/load.</summary>
    public ConversationsSaveData GetSaveData()
    {
        var data = new ConversationsSaveData();
        foreach (var kvp in conversationHistories)
        {
            data.histories.Add(kvp.Value);
        }
        // Bounded NPC memory only; the session message lists (contexts) are
        // rebuilt at each conversation and are no longer saved.
        data.memories = memory.GetSaveData();
        return data;
    }

    /// <summary>Restaure les conversations depuis une sauvegarde.</summary>
    public void LoadSaveData(ConversationsSaveData data)
    {
        conversationHistories.Clear();
        conversationsByNpc.Clear();
        prefixCountByNpc.Clear();
        summaryQueue.Clear();
        activeNpcName = null;
        memory.Clear();
        NPCCreatureMemory.Clear(); // souvenirs de session : ceux deja racontes vivent dans le resume / les repliques
        if (data == null) return;

        memory.LoadSaveData(data.memories);

        if (data.histories != null)
        {
            foreach (var h in data.histories)
            {
                if (h != null && !string.IsNullOrEmpty(h.npcName))
                    conversationHistories[h.npcName] = h;
            }
        }
        // Old saves: full message lists -> bounded memory (skipped when the
        // NPC already has a memory entry).
        if (data.contexts != null)
        {
            foreach (var c in data.contexts)
                memory.MigrateLegacy(c);
        }
    }

    /// <summary>Debug / tests: the NPC's memory entry (null if none).</summary>
    public NPCMemoryEntry GetMemoryFor(string npcName) => memory.Get(npcName);
    
    [ContextMenu("Reload API Key")]
    public void ReloadAPIKey()
    {
        LoadAPIKey();
    }
    
    [ContextMenu("Show API Status")]
    public void ShowAPIStatus()
    {
        Debug.Log($"=== API STATUS ===");
        string key = ApiKeyStore.Get(ApiKeyStore.Service.OpenAI, null, out string source);
        Debug.Log($"Moteur: {AIService.Provider?.DisplayName} — prêt: {(IsConfigured() ? "✅" : "❌")}");
        Debug.Log($"Clé OpenAI: {(key.Length > 0 ? ApiKeyStore.Masked(key) : "aucune")} (source: {source})");
    }
}
