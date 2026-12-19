using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Transport of the AI dialogue in a session, and the host's lock « one player per NPC » (lot mp_dialogue,
/// ETUDE_MULTIJOUEUR §4.5 / §7.8). Carried by the session object (Resources/Network/NetSessionState, next to
/// <see cref="NetRoster"/> and <see cref="NetQuestJournal"/>), spawned by the host with the session.
/// - Client → host: open a dialogue, say a line, close it, a note for the NPC, an AI request (<see cref="NetAIRelay"/>).
/// - Host → client: the NPC's reply, « busy », missions to propose, shop to open, food gift, actions, AI answers.
/// Lock: the host holds who talks to which NPC (its own player included). Freed when the dialogue closes, when the
/// player leaves, after <see cref="IdleReleaseSeconds"/> without a line, or when the player opens another NPC.
/// The prompt and the AI calls: <c>AIDialogueManager</c> (Network/NetDialogueHost.cs). The client: <see cref="NetDialogueClient"/>.
/// Solo never touches it: no session, no spawned instance.
/// </summary>
public class NetDialogue : NetworkBehaviour
{
    public static NetDialogue Instance { get; private set; }

    public static bool Ready => Instance != null && Instance.IsSpawned;

    internal static bool Verbose => GlobalDebugManager.IsDebugEnabled(DebugSystem.AI);

    /// <summary>A player who says nothing for this long loses the NPC to whoever asks for it (s, real time).</summary>
    public const float IdleReleaseSeconds = 180f;
    const float SweepSeconds = 10f;

    sealed class Hold
    {
        public ulong Client;
        public float LastActivity;
    }

    // Host: NPC name → who holds it.
    readonly Dictionary<string, Hold> holds = new Dictionary<string, Hold>();
    // Host's own player: the NPC it holds, the NPC it waits for.
    string hostHeld;
    NPCData hostWaiting;
    float hostNextTry, nextSweep;

    ulong ServerId => NetworkManager.ServerClientId;

    public override void OnNetworkSpawn()
    {
        Instance = this;
        if (IsServer) NetworkManager.OnClientDisconnectCallback += OnClientLeft;
        else BoardHelloRpc();   // who talks to whom, arrival included (lot mp_dialogue2)
    }

    public override void OnNetworkDespawn()
    {
        if (IsServer && NetworkManager != null) NetworkManager.OnClientDisconnectCallback -= OnClientLeft;
        if (IsServer && AIDialogueManager.Instance != null) AIDialogueManager.Instance.HostEndAllTalks();
        holds.Clear();
        hostHeld = null;
        hostWaiting = null;
        NetTalkBoard.Clear();
        NetDialogueListen.Stop(false);
        NetDialogueClient.OnSessionEnded();
        NetAIRelay.OnSessionEnded();
        if (Instance == this) Instance = null;
    }

    public override void OnDestroy()
    {
        if (Instance == this) Instance = null;
        base.OnDestroy();
    }

    void Update()
    {
        if (!IsSpawned) return;
        NetDialogueListen.Tick();
        if (!IsServer) { NetDialogueClient.Tick(); return; }
        HostLocalTick();
        if (Time.unscaledTime >= nextSweep)
        {
            nextSweep = Time.unscaledTime + SweepSeconds;
            SweepIdle();
        }
    }

    // ───────────────────────── Entry points (AIDialogueManager hooks) ─────────────────────────

    /// <summary>
    /// StartAIConversation in a session. Client: sent to the host (true). Host: takes the NPC for its own player
    /// (false: the solo path goes on) or shows « busy » (true). Solo: false at once.
    /// </summary>
    public static bool InterceptStart(NPCData npcData)
    {
        if (npcData == null || !NetSession.IsActive) return false;
        if (NetDialogueClient.RoutesToHost) return NetDialogueClient.Start(npcData);
        if (NetSession.IsHost && Ready) return Instance.HostLocalStart(npcData);
        return false;
    }

    /// <summary>ContinueAIConversation in a session (same rules as <see cref="InterceptStart"/>).</summary>
    public static bool InterceptContinue(NPCData npcData, string playerMessage)
    {
        if (npcData == null || !NetSession.IsActive) return false;
        if (NetDialogueClient.RoutesToHost) return NetDialogueClient.Continue(npcData, playerMessage);
        if (NetSession.IsHost && Ready)
        {
            if (Instance.HostLocalContinue(npcData)) return true;
            NoteLine(npcData.name, NetTalkBoard.LineKind.Player, playerMessage);   // the others may listen (lot mp_dialogue2)
            return false;
        }
        return false;
    }

    // ───────────────────────── Host: the lock ─────────────────────────

    /// <summary>Takes <paramref name="npc"/> for <paramref name="client"/>: null when granted, else the holder's name.</summary>
    string TryAcquire(string npc, ulong client)
    {
        if (string.IsNullOrEmpty(npc)) return null;
        if (holds.TryGetValue(npc, out Hold h) && h.Client != client)
        {
            bool idle = Time.unscaledTime - h.LastActivity > IdleReleaseSeconds;
            bool gone = h.Client != ServerId && !NetworkManager.ConnectedClients.ContainsKey(h.Client);
            if (!idle && !gone) return NetSession.NameOf(h.Client);
            Drop(npc, idle ? "inactif" : "parti");
        }
        // One NPC per player: the previous one is free again.
        foreach (string other in new List<string>(holds.Keys))
            if (other != npc && holds[other].Client == client) Drop(other, "autre PNJ");
        if (holds.TryGetValue(npc, out h)) h.LastActivity = Time.unscaledTime;
        else
        {
            holds[npc] = new Hold { Client = client, LastActivity = Time.unscaledTime };
            BoardBegin(npc, client);
            // Stops and faces whoever holds it, the host's own player included: a takeover after another player's
            // talk does not go through NPC.StartDialogue (lot mp_pnj, mp_dialogue3).
            NetNpcSync.HostDialogueHold(npc, client, true);
            if (Verbose) Debug.Log($"[AI][NET] {npc} : conversation réservée par {NetSession.NameOf(client)}.");
        }
        return null;
    }

    void Release(string npc, ulong client)
    {
        if (npc != null && holds.TryGetValue(npc, out Hold h) && h.Client == client) Drop(npc, "fermé");
    }

    void Drop(string npc, string why)
    {
        if (!holds.TryGetValue(npc, out Hold h)) return;
        holds.Remove(npc);
        BoardEnd(npc);
        if (hostWaiting != null && hostWaiting.name == npc) hostNextTry = 0f;   // the host's player waited for it: its turn now
        // The host's player idle with its panel still open keeps the NPC as in solo (its close resumes it).
        bool hostStillTalks = h.Client == ServerId && DialogueUI.Instance != null && DialogueUI.Instance.IsDialogueOngoing();
        if (!hostStillTalks) NetNpcSync.HostDialogueHold(npc, h.Client, false);
        if (Verbose) Debug.Log($"[AI][NET] {npc} libéré ({why}) par {NetSession.NameOf(h.Client)}.");
        if (h.Client == ServerId) { if (hostHeld == npc) hostHeld = null; return; }
        if (AIDialogueManager.Instance != null) AIDialogueManager.Instance.HostTalkEnd(h.Client);
    }

    void SweepIdle()
    {
        foreach (var kv in new List<KeyValuePair<string, Hold>>(holds))
            if (Time.unscaledTime - kv.Value.LastActivity > IdleReleaseSeconds) Drop(kv.Key, "inactif");
    }

    void OnClientLeft(ulong client)
    {
        foreach (var kv in new List<KeyValuePair<string, Hold>>(holds))
            if (kv.Value.Client == client) Drop(kv.Key, "parti");
        if (AIDialogueManager.Instance != null) AIDialogueManager.Instance.HostTalkEnd(client);
    }

    // ───────────────────────── Host: its own player ─────────────────────────

    bool HostLocalStart(NPCData npcData)
    {
        hostWaiting = null;
        string holder = TryAcquire(npcData.name, ServerId);
        if (holder == null) { hostHeld = npcData.name; return false; }
        hostWaiting = npcData;
        hostNextTry = Time.unscaledTime + NetDialogueClient.RetrySeconds;
        Debug.Log($"[AI][NET] {npcData.name} parle déjà avec {holder} : l'hôte attend son tour.");
        NetDialogueClient.ShowBusy(npcData.name, holder);
        return true;
    }

    bool HostLocalContinue(NPCData npcData)
    {
        if (hostWaiting != null && hostWaiting.name == npcData.name)
        {
            NetDialogueClient.ShowBusy(npcData.name, HolderName(npcData.name));
            return true;
        }
        string holder = TryAcquire(npcData.name, ServerId);
        if (holder == null) { hostHeld = npcData.name; return false; }
        NetDialogueClient.ShowBusy(npcData.name, holder);
        return true;
    }

    string HolderName(string npc) => holds.TryGetValue(npc, out Hold h) ? NetSession.NameOf(h.Client) : null;

    /// <summary>
    /// Host: a network client (not this machine's player) talks to <paramref name="npc"/> right now. Closing the
    /// host's own dialogue must not send that NPC back to its routine (F7 BUG-20261218-204235, lot mp_dialogue3).
    /// False in solo and on a client.
    /// </summary>
    public static bool HeldByRemote(string npc) =>
        NetSession.IsHost && Ready && !string.IsNullOrEmpty(npc)
        && Instance.holds.TryGetValue(npc, out Hold h) && h.Client != Instance.ServerId;

    void HostLocalTick()
    {
        // Ongoing, not only shown: a panel opened over the dialogue (history, F7) ends neither the talk nor the wait.
        bool open = DialogueUI.Instance != null && DialogueUI.Instance.IsDialogueOngoing();
        if (hostHeld != null && !open) Release(hostHeld, ServerId);
        if (hostWaiting == null) return;
        if (!open) { hostWaiting = null; return; }
        if (Time.unscaledTime < hostNextTry) return;
        hostNextTry = Time.unscaledTime + NetDialogueClient.RetrySeconds;
        if (holds.TryGetValue(hostWaiting.name, out Hold h) && h.Client != ServerId
            && Time.unscaledTime - h.LastActivity <= IdleReleaseSeconds && NetworkManager.ConnectedClients.ContainsKey(h.Client)) return;
        NPCData npcData = hostWaiting;
        hostWaiting = null;
        NetDialogueListen.Stop(true);
        if (AIDialogueManager.Instance != null) AIDialogueManager.Instance.StartAIConversation(npcData);   // takes it now
    }

    // ───────────────────────── Host: the board « who talks to whom » (lot mp_dialogue2) ─────────────────────────

    /// <summary>
    /// Host: a line of the conversation held on <paramref name="npc"/> (player line, NPC reply, mission proposed), for
    /// everyone (<see cref="NetTalkBoard"/>). No-op in solo, on a client, or when nobody holds that NPC.
    /// </summary>
    public static void NoteLine(string npc, NetTalkBoard.LineKind kind, string text)
    {
        if (!NetSession.IsHost || !Ready || string.IsNullOrEmpty(npc) || string.IsNullOrWhiteSpace(text)) return;
        if (!Instance.holds.ContainsKey(npc)) return;
        text = NetTalkBoard.Cap(text);
        NetTalkBoard.Add(npc, kind, text);
        Instance.TalkLineRpc(npc, (byte)kind, text, Instance.RpcTarget.NotServer);
    }

    /// <summary>Host: the NPC's reply in its ongoing conversation (one-line hook of AIDialogueManager).</summary>
    public static void NoteNpcLine(string npc, string reply) => NoteLine(npc, NetTalkBoard.LineKind.Npc, reply);

    /// <summary>Host: missions proposed in the conversation, shown as text to the listeners.</summary>
    public static void NoteQuests(string npc, List<QuestToken> tokens)
    {
        if (tokens == null || !NetSession.IsHost) return;
        foreach (QuestToken t in tokens)
            if (t != null) NoteLine(npc, NetTalkBoard.LineKind.Mission, t.description);
    }

    void BoardBegin(string npc, ulong client)
    {
        string player = NetSession.NameOf(client);
        NetTalkBoard.Begin(npc, client, player);
        TalkBeginRpc(npc, client, player, RpcTarget.NotServer);
    }

    void BoardEnd(string npc)
    {
        NetTalkBoard.End(npc);
        TalkEndRpc(npc, RpcTarget.NotServer);
    }

    [Rpc(SendTo.Server)]
    void BoardHelloRpc(RpcParams rpcParams = default)
    {
        ulong sender = rpcParams.Receive.SenderClientId;
        foreach (NetTalkBoard.Talk t in new List<NetTalkBoard.Talk>(NetTalkBoard.All))
        {
            TalkBeginRpc(t.Npc, t.Client, t.Player, RpcTarget.Single(sender, RpcTargetUse.Temp));
            foreach (NetTalkBoard.Line l in t.Lines)
                TalkLineRpc(t.Npc, (byte)l.Kind, l.Text, RpcTarget.Single(sender, RpcTargetUse.Temp));
        }
    }

    [Rpc(SendTo.SpecifiedInParams)]
    void TalkBeginRpc(string npc, ulong client, string player, RpcParams rpcParams) => NetTalkBoard.Begin(npc, client, player);

    [Rpc(SendTo.SpecifiedInParams)]
    void TalkEndRpc(string npc, RpcParams rpcParams) => NetTalkBoard.End(npc);

    [Rpc(SendTo.SpecifiedInParams)]
    void TalkLineRpc(string npc, byte kind, string text, RpcParams rpcParams) => NetTalkBoard.Add(npc, (NetTalkBoard.LineKind)kind, text);

    // ───────────────────────── Client → host ─────────────────────────

    internal void RequestStart(NetDialogueSpeaker ctx) => StartRpc(ctx);
    internal void RequestSay(NetDialogueSpeaker ctx, string message) => SayRpc(ctx, message ?? "");
    internal void RequestEnd(string npc) => EndRpc(npc ?? "");
    internal void RequestNote(string npc, string note, bool context) => NoteRpc(npc ?? "", note ?? "", context);
    internal void RequestCompletion(int id, NetAIRequest request) => CompleteRpc(id, request);

    [Rpc(SendTo.Server)]
    void StartRpc(NetDialogueSpeaker ctx, RpcParams rpcParams = default)
    {
        ulong sender = rpcParams.Receive.SenderClientId;
        if (string.IsNullOrEmpty(ctx.NpcName)) return;
        if (AIDialogueManager.Instance == null) { BusyRpc(ctx.NpcName, "", RpcTarget.Single(sender, RpcTargetUse.Temp)); return; }
        string holder = TryAcquire(ctx.NpcName, sender);
        if (holder != null)
        {
            Debug.Log($"[AI][NET] {NetSession.NameOf(sender)} veut parler à {ctx.NpcName}, qui parle déjà avec {holder}.");
            BusyRpc(ctx.NpcName, holder, RpcTarget.Single(sender, RpcTargetUse.Temp));
            return;
        }
        AIDialogueManager.Instance.HostTalkStart(sender, NetSession.NameOf(sender), ctx);
    }

    [Rpc(SendTo.Server)]
    void SayRpc(NetDialogueSpeaker ctx, string message, RpcParams rpcParams = default)
    {
        ulong sender = rpcParams.Receive.SenderClientId;
        if (string.IsNullOrEmpty(ctx.NpcName)) return;
        if (AIDialogueManager.Instance == null) { BusyRpc(ctx.NpcName, "", RpcTarget.Single(sender, RpcTargetUse.Temp)); return; }
        string holder = TryAcquire(ctx.NpcName, sender);
        if (holder != null) { BusyRpc(ctx.NpcName, holder, RpcTarget.Single(sender, RpcTargetUse.Temp)); return; }
        AIDialogueManager.Instance.HostTalkSay(sender, NetSession.NameOf(sender), ctx, message);
    }

    [Rpc(SendTo.Server)]
    void EndRpc(string npc, RpcParams rpcParams = default)
    {
        ulong sender = rpcParams.Receive.SenderClientId;
        Release(npc, sender);
        if (AIDialogueManager.Instance != null) AIDialogueManager.Instance.HostTalkEnd(sender);
    }

    [Rpc(SendTo.Server)]
    void NoteRpc(string npc, string note, bool context, RpcParams rpcParams = default)
    {
        if (AIDialogueManager.Instance == null || string.IsNullOrEmpty(npc) || string.IsNullOrEmpty(note)) return;
        if (context) AIDialogueManager.Instance.HostInjectClientContext(npc, note);
        else AIDialogueManager.Instance.HostAddClientNote(npc, note);
    }

    [Rpc(SendTo.Server)]
    void CompleteRpc(int id, NetAIRequest request, RpcParams rpcParams = default) =>
        StartCoroutine(HostComplete(rpcParams.Receive.SenderClientId, id, request));

    IEnumerator HostComplete(ulong client, int id, NetAIRequest request)
    {
        IAIProvider provider = AIService.Provider;
        AIResponse result = null;
        if (provider == null || !provider.IsConfigured) result = AIResponse.Fail("IA non configurée chez l'hôte.");
        else
        {
            if (Verbose) Debug.Log($"[AI][NET] Relais IA pour {NetSession.NameOf(client)} (requête {id}).");
            yield return StartCoroutine(provider.Complete(request.ToRequest(), r => result = r));
        }
        if (!IsSpawned || !NetworkManager.ConnectedClients.ContainsKey(client)) yield break;
        bool ok = result != null && result.success;
        CompleteResultRpc(id, ok, (ok ? result.text : result?.error) ?? "", RpcTarget.Single(client, RpcTargetUse.Temp));
    }

    // ───────────────────────── Host → client ─────────────────────────

    internal void SendReply(ulong client, string npc, string formatted, string raw, bool isWelcome)
    {
        if (holds.TryGetValue(npc, out Hold h) && h.Client == client) h.LastActivity = Time.unscaledTime;
        ReplyRpc(npc, formatted ?? "", raw ?? "", isWelcome, RpcTarget.Single(client, RpcTargetUse.Temp));
    }

    internal void SendActions(ulong client, string npc, string playerMessage, string reply) =>
        ActionsRpc(npc, playerMessage ?? "", reply ?? "", RpcTarget.Single(client, RpcTargetUse.Temp));

    internal void SendQuests(ulong client, string npc, List<QuestToken> tokens) =>
        QuestsRpc(npc, NetQuestTokenList.From(tokens), RpcTarget.Single(client, RpcTargetUse.Temp));

    internal void SendShop(ulong client, string npc, bool sell) => ShopRpc(npc, sell, RpcTarget.Single(client, RpcTargetUse.Temp));

    internal void SendFoodGift(ulong client, string npc) => FoodGiftRpc(npc, RpcTarget.Single(client, RpcTargetUse.Temp));

    [Rpc(SendTo.SpecifiedInParams)]
    void ReplyRpc(string npc, string formatted, string raw, bool isWelcome, RpcParams rpcParams) =>
        NetDialogueClient.OnReply(npc, formatted, raw, isWelcome);

    [Rpc(SendTo.SpecifiedInParams)]
    void BusyRpc(string npc, string holder, RpcParams rpcParams) => NetDialogueClient.OnBusy(npc, holder);

    [Rpc(SendTo.SpecifiedInParams)]
    void QuestsRpc(string npc, NetQuestTokenList tokens, RpcParams rpcParams) => NetDialogueClient.OnQuests(npc, tokens.ToTokens());

    [Rpc(SendTo.SpecifiedInParams)]
    void ShopRpc(string npc, bool sell, RpcParams rpcParams) => NetDialogueClient.OnShop(npc, sell);

    [Rpc(SendTo.SpecifiedInParams)]
    void FoodGiftRpc(string npc, RpcParams rpcParams) => NetDialogueClient.OnFoodGift(npc);

    [Rpc(SendTo.SpecifiedInParams)]
    void ActionsRpc(string npc, string playerMessage, string reply, RpcParams rpcParams) =>
        NetDialogueClient.OnActions(npc, playerMessage, reply);

    [Rpc(SendTo.SpecifiedInParams)]
    void CompleteResultRpc(int id, bool success, string text, RpcParams rpcParams) => NetAIRelay.Receive(id, success, text);
}
