using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

/// <summary>
/// Network side of the AI dialogue (lot mp_dialogue, ETUDE_MULTIJOUEUR §3.5 / §4.5 / §7.8 / §7.9). Kept out of
/// AIDialogueManager.cs (crossroads file: only one-line hooks there).
///
/// HOST: a network client's conversation (<see cref="RemoteTalk"/>) is built and run here with the very pipeline of
/// the solo game (B2: chat call, then quest analysis, shop intent, food gift), in a scope that swaps in that talk's
/// message list and the client's own character lines (bag, notes, look, place, goods it could sell). Every output
/// that solo shows on the local DialogueUI is sent to the client instead (<see cref="NetDialogue"/>).
/// The NPC's memory stays here, world side of the save, each player line tagged with its speaker
/// (<see cref="NetDialogueMemory"/>).
/// CLIENT: helpers that build the speaker lines and run, on the client's own NPC, what touches it (shop, gift, actions).
/// SOLO: nothing here runs; <see cref="TalkOf"/> is always null and <see cref="OnConversationBuilt"/> changes nothing.
/// </summary>
public partial class AIDialogueManager
{
    /// <summary>A network client's conversation with one NPC, run by the host.</summary>
    public sealed class RemoteTalk
    {
        public ulong Client;
        public string Name;
        public NPCData Npc;
        public bool Open = true;
        public List<OpenAIMessage> Conversation;
        public string InventoryLine, LoreLine, Look, RecentPlace, ResaleBlock;
        public bool Resume, MetBefore;

        /// <summary>Greeting of the day kept per player (<see cref="NPCGreetingRules"/>).</summary>
        public string SpeakerKey => "joueur:" + NetDialogueMemory.Clean(Name);

        public void Apply(NetDialogueSpeaker ctx, bool start)
        {
            InventoryLine = ctx.InventoryLine;
            Look = ctx.Look ?? "";
            RecentPlace = NetQuestText.OrNull(ctx.RecentPlace);
            ResaleBlock = ctx.ResaleBlock ?? "";
            if (!start) return;
            LoreLine = ctx.LoreLine;
            Resume = ctx.Resume;
            MetBefore = ctx.MetBefore;
        }

        public void SendReply(string formatted, string raw, bool isWelcome)
        {
            if (Open && NetDialogue.Ready) NetDialogue.Instance.SendReply(Client, Npc.name, formatted, raw, isWelcome);
        }

        public void SendActions(string playerMessage, string reply)
        {
            if (Open && NetDialogue.Ready && playerMessage != null) NetDialogue.Instance.SendActions(Client, Npc.name, playerMessage, reply);
        }

        public void SendQuests(List<QuestToken> tokens)
        {
            if (Open && NetDialogue.Ready) NetDialogue.Instance.SendQuests(Client, Npc.name, tokens);
        }

        public void SendShop(bool sell)
        {
            if (Open && NetDialogue.Ready) NetDialogue.Instance.SendShop(Client, Npc.name, sell);
        }

        public void SendFoodGift()
        {
            if (Open && NetDialogue.Ready) NetDialogue.Instance.SendFoodGift(Client, Npc.name);
        }
    }

    // The NPCData of a remote talk is its own instance: the coroutines of the pipeline carry it, so every output
    // (even after a yield) finds its talk. Solo never adds anything here.
    static readonly ConditionalWeakTable<NPCData, RemoteTalk> talksByData = new ConditionalWeakTable<NPCData, RemoteTalk>();
    // Host: the open remote talk of each client.
    readonly Dictionary<ulong, RemoteTalk> remoteTalks = new Dictionary<ulong, RemoteTalk>();
    // The remote talk being built / processed right now (synchronous scope), else null.
    static RemoteTalk activeTalk;

    static RemoteTalk TalkOf(NPCData npcData) =>
        npcData != null && talksByData.TryGetValue(npcData, out RemoteTalk talk) ? talk : null;

    static string SpeakerKeyOf(NPCData npcData)
    {
        RemoteTalk talk = TalkOf(npcData);
        return talk != null ? talk.SpeakerKey : NPCGreetingRules.LocalSpeaker;
    }

    /// <summary>Swaps in a remote talk's conversation and character lines; null (nothing to do) when not remote.</summary>
    TalkScope EnterTalk(RemoteTalk talk) => talk == null ? null : new TalkScope(this, talk);

    sealed class TalkScope : IDisposable
    {
        readonly AIDialogueManager owner;
        readonly RemoteTalk talk, previousTalk;
        readonly List<OpenAIMessage> previousConversation;
        readonly string previousLook;

        public TalkScope(AIDialogueManager owner, RemoteTalk talk)
        {
            this.owner = owner;
            this.talk = talk;
            previousTalk = activeTalk;
            previousConversation = owner.currentConversation;
            previousLook = PlayerAppearance.SpeakerOverride;
            if (talk.Conversation != null) owner.currentConversation = talk.Conversation;
            activeTalk = talk;
            PlayerAppearance.SpeakerOverride = talk.Look ?? "";
        }

        public void Dispose()
        {
            if (owner.currentConversation != null) talk.Conversation = owner.currentConversation;
            owner.currentConversation = previousConversation;
            activeTalk = previousTalk;
            PlayerAppearance.SpeakerOverride = previousLook;
        }
    }

    // ───────────────────────── Host: requests of a client ─────────────────────────

    /// <summary>A client opens the dialogue with an NPC (lock already taken): welcome, as in solo.</summary>
    internal void HostTalkStart(ulong client, string playerName, NetDialogueSpeaker ctx)
    {
        RemoteTalk talk = NewTalk(client, playerName, ctx);
        Debug.Log($"[AI][NET] {playerName} parle à {talk.Npc.name} : prompt et appels IA chez l'hôte.");
        using (EnterTalk(talk)) BuildConversation(talk.Npc);
        if (IsConfigured()) StartCoroutine(RemoteChat(talk, true));
        else SendRemoteFallback(talk, true, "");
    }

    /// <summary>A client says a line to the NPC it holds.</summary>
    internal void HostTalkSay(ulong client, string playerName, NetDialogueSpeaker ctx, string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        remoteTalks.TryGetValue(client, out RemoteTalk talk);
        if (talk == null || !talk.Open || talk.Npc.name != ctx.NpcName)
        {
            // Talk dropped meanwhile (idle lock taken back, host reloaded): rebuilt, without its welcome request.
            talk = NewTalk(client, playerName, ctx);
            using (EnterTalk(talk)) BuildConversation(talk.Npc);
            List<OpenAIMessage> c = talk.Conversation;
            if (c.Count > 0 && c[c.Count - 1].role == "user") c.RemoveAt(c.Count - 1);
        }
        else talk.Apply(ctx, false);

        talk.Conversation.Add(new OpenAIMessage("user", message));
        memory.RecordTurn(talk.Npc.name, "user", NetDialogueMemory.Tag(message, talk.Name));
        NetDialogue.NoteLine(ctx.NpcName, NetTalkBoard.LineKind.Player, message);   // the others may listen (lot mp_dialogue2)
        if (NetDialogue.Verbose) Debug.Log($"[AI][NET] {talk.Name} -> {talk.Npc.name} : « {message} »");
        if (IsConfigured()) StartCoroutine(RemoteChat(talk, false));
        else SendRemoteFallback(talk, false, message);
    }

    /// <summary>The client closed the dialogue, left, or lost the NPC: its talk ends (summary as in solo).</summary>
    internal void HostTalkEnd(ulong client)
    {
        if (!remoteTalks.TryGetValue(client, out RemoteTalk talk)) return;
        remoteTalks.Remove(client);
        CloseTalk(talk);
    }

    internal void HostEndAllTalks()
    {
        foreach (RemoteTalk t in new List<RemoteTalk>(remoteTalks.Values)) CloseTalk(t);
        remoteTalks.Clear();
    }

    /// <summary>A note of the client's side for the NPC's conversation (its actions, its gift, its offer to sell).</summary>
    internal void HostAddClientNote(string npcName, string note) => AddSystemNote(npcName, note);

    /// <summary>A fact from the client's world (seated after « suivez-moi »...): live if it talks to it, else pending.</summary>
    internal void HostInjectClientContext(string npcName, string fact)
    {
        NPCMemoryEntry e = memory.Get(npcName);
        if (e != null && (e.pendingNotes.Contains(fact) || e.seenNotes.Contains(fact))) return;
        InjectContextForNPC(npcName, fact);
    }

    void CloseTalk(RemoteTalk talk)
    {
        if (!talk.Open) return;
        talk.Open = false;
        string npc = talk.Npc.name;
        if (conversationsByNpc.TryGetValue(npc, out var list) && list == talk.Conversation) conversationsByNpc.Remove(npc);
        if (NetDialogue.Verbose) Debug.Log($"[AI][NET] Fin de la conversation de {talk.Name} avec {npc}.");
        OnConversationClosed(npc);
    }

    RemoteTalk NewTalk(ulong client, string playerName, NetDialogueSpeaker ctx)
    {
        if (remoteTalks.TryGetValue(client, out RemoteTalk old)) CloseTalk(old);
        NPCData data = HostNpcData(ctx);
        var talk = new RemoteTalk { Client = client, Name = playerName, Npc = data };
        talk.Apply(ctx, true);
        talksByData.Add(data, talk);
        remoteTalks[client] = talk;
        npcRoles[data.name] = data.role;
        return talk;
    }

    /// <summary>The host's own NPC of that exact name (authoritative), else the client's description of it.</summary>
    static NPCData HostNpcData(NetDialogueSpeaker ctx)
    {
        foreach (NPC npc in FindObjectsByType<NPC>(FindObjectsSortMode.None))
            if (npc.npcName == ctx.NpcName) return npc.GetNPCData();
        Debug.LogWarning($"[AI][NET] PNJ « {ctx.NpcName} » absent du monde de l'hôte (populations pas encore partagées) : " +
                         "conversation avec la description du client, sans le contexte de son lieu.");
        return ctx.ToNPCData();
    }

    /// <summary>Chat call of a remote talk: GetAIResponse without the local dialogue panel.</summary>
    IEnumerator RemoteChat(RemoteTalk talk, bool isWelcome)
    {
        List<OpenAIMessage> messages;
        using (EnterTalk(talk)) messages = BuildChatRequestMessages(talk.Npc.name);
        var request = new AIRequest(messages, aiConfig.temperature, aiConfig.maxTokens);
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        yield return StartCoroutine(AIService.Provider.Complete(request, response =>
        {
            stopwatch.Stop();
            if (!talk.Open)
            {
                if (NetDialogue.Verbose) Debug.Log($"[AI][NET] Réponse pour {talk.Name} ignorée : conversation fermée.");
                return;
            }
            using (EnterTalk(talk))
            {
                if (response.success) ProcessAIResponse(response.text, talk.Npc, isWelcome, stopwatch.Elapsed.TotalSeconds);
                else
                {
                    Debug.LogError($"Erreur IA : {response.error}");
                    UseFallback(talk.Npc, isWelcome, "");
                }
            }
        }));
    }

    void SendRemoteFallback(RemoteTalk talk, bool isWelcome, string playerMessage)
    {
        string text = isWelcome ? GetFallbackWelcome(talk.Npc) : GetFallbackResponse(talk.Npc, playerMessage ?? "");
        NetDialogue.NoteNpcLine(talk.Npc.name, text);
        talk.SendReply(text, null, isWelcome);
    }

    /// <summary>A fact for an NPC a client is talking to right now: straight into that conversation.</summary>
    bool TryAddToRemoteTalk(string npcName, string line)
    {
        foreach (RemoteTalk t in remoteTalks.Values)
        {
            if (!t.Open || t.Conversation == null || t.Npc.name != npcName) continue;
            t.Conversation.Add(new OpenAIMessage("system", line));
            return true;
        }
        return false;
    }

    /// <summary>
    /// End of BuildConversation. Solo (no session, no tagged turn): returns at once, the prompt is unchanged.
    /// Session: the turns as this speaker sees them, a line naming who talks; a remote talk also gets its own welcome
    /// (first meeting for this player, resumed talk on the client).
    /// </summary>
    void OnConversationBuilt(NPCData npcData, bool handInWelcome)
    {
        if (currentConversation == null || currentConversation.Count == 0) return;
        RemoteTalk talk = TalkOf(npcData);
        string npc = npcData.name;
        int prefix = prefixCountByNpc.TryGetValue(npc, out int p) ? Mathf.Clamp(p, 0, currentConversation.Count - 1) : 0;
        int turnCount = currentConversation.Count - 1 - prefix;   // the last message is the welcome request
        List<OpenAIMessage> turns = currentConversation.GetRange(prefix, turnCount);
        bool tagged = NetDialogueMemory.HasTags(turns);
        if (talk == null && !NetSession.IsActive && !tagged) return;

        string speaker = talk != null ? talk.Name : NetSession.LocalName;
        if (tagged || talk != null)
        {
            currentConversation.RemoveRange(prefix, turnCount);
            currentConversation.InsertRange(prefix, NetDialogueMemory.ForSpeaker(turns, speaker, talk == null, NetSession.LocalName));
        }

        if (NetSession.IsActive && (talk != null || NetSession.PlayerCount > 1))
        {
            string line = NetDialogueMemory.SpeakerLine(speaker, OtherPlayers(speaker));
            if (line != null)
            {
                currentConversation.Insert(prefix, new OpenAIMessage("system", line));
                prefixCountByNpc[npc] = prefix + 1;
            }
        }

        if (talk == null) return;
        OpenAIMessage welcome = currentConversation[currentConversation.Count - 1];
        bool met = talk.MetBefore || NetDialogueMemory.Knows(memory.Get(npc), talk.Name);
        if (welcome.content == WelcomeAgain && !met) welcome.content = WelcomeFirstTime;
        if (talk.Resume && !handInWelcome) welcome.content = NPCTalkResume.WelcomePrompt;
    }

    static List<string> OtherPlayers(string speaker)
    {
        var names = new List<string>();
        NetRoster roster = NetRoster.Instance;
        if (roster == null) return names;
        for (int i = 0; i < roster.Count; i++)
        {
            string n = NetDialogueMemory.Clean(roster.Get(i).Name.ToString());
            if (n.Length > 0 && n != NetDialogueMemory.Clean(speaker)) names.Add(n);
        }
        return names;
    }

    // ───────────────────────── Client side ─────────────────────────

    /// <summary>
    /// The lines only the client knows, built by its own injection code on a scratch list (same text as solo).
    /// <paramref name="forStart"/>: the found notes and the resumed talk are read (and used up) once, at the start.
    /// </summary>
    internal NetDialogueSpeaker BuildSpeakerContext(NPCData npcData, bool forStart)
    {
        var ctx = new NetDialogueSpeaker
        {
            NpcName = npcData.name,
            NpcRole = npcData.role,
            NpcDescription = npcData.description,
            HasShop = npcData.hasShop,
            BuysGoods = npcData.buysGoods,
        };
        List<OpenAIMessage> saved = currentConversation;
        try
        {
            currentConversation = new List<OpenAIMessage>();
            if (forStart) InjectLoreContext(npcData.name);
            ctx.LoreLine = Joined(currentConversation);
            currentConversation.Clear();
            InjectInventoryContext();
            ctx.InventoryLine = Joined(currentConversation);
        }
        finally { currentConversation = saved; }

        GameObject npcObject = null;
        foreach (NPC n in FindObjectsByType<NPC>(FindObjectsSortMode.None))
            if (n.npcName == npcData.name) { npcObject = n.gameObject; break; }
        ctx.RecentPlace = RecentPlaceFor(npcObject != null ? npcObject.transform.position : (Vector3?)null) ?? "";
        ctx.ResaleBlock = npcData.buysGoods ? ShopBuyers.PromptBlock(ShopOfNpc(npcData.name), PlayerRegistry.LocalInventory) : "";
        ctx.Look = PlayerAppearance.PackForNetwork();   // name, look, state, gender: as the host's own player (lot mp_requetes_3)
        ctx.Resume = forStart && NPCTalkResume.Consume(npcData.name);
        ctx.MetBefore = HasSpokenToNPC(npcData.name);
        return ctx;
    }

    static string Joined(List<OpenAIMessage> lines)
    {
        if (lines.Count == 0) return "";
        if (lines.Count == 1) return lines[0].content ?? "";
        var parts = new List<string>();
        foreach (OpenAIMessage m in lines) if (!string.IsNullOrWhiteSpace(m.content)) parts.Add(m.content);
        return string.Join("\n", parts);
    }

    /// <summary>The host's shop analysis said « see / buy » or « sell »: the client's own shop opens (its stock, its bag).</summary>
    internal void ClientShop(NPCData npcData, bool sell)
    {
        if (sell) HandleSellOffer(npcData);
        else StartCoroutine(OpenShopForDelayed(npcData.name, 0.8f));
    }

    /// <summary>The host's analysis answered [GIVE]: the client's NPC shares from its hamlet into the client's bag.</summary>
    internal void ClientFoodGift(NPCData npcData) => HandleFoodGift(npcData);

    /// <summary>The NPC's reply may act (follow, sit, give, teach, sell a beast): on the client's own NPC and player.</summary>
    internal void ClientActions(NPCData npcData, string playerMessage, string reply) =>
        StartCoroutine(NPCDialogueActions.Analyze(this, npcData, playerMessage, reply));
}
