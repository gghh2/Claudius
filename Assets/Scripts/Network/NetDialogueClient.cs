using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Client side of the network dialogue (lot mp_dialogue). In a session, a client never builds a dialogue prompt nor
/// calls the AI: <see cref="AIDialogueManager.StartAIConversation"/> / <see cref="AIDialogueManager.ContinueAIConversation"/>
/// send the line to the host (<see cref="NetDialogue"/>), the host answers with the NPC's reply and what follows it
/// (missions to propose, shop to open, food given, actions). The dialogue panel is the solo one, fed the same way.
/// Busy NPC (one player at a time, ETUDE §7.8): « X parle déjà avec Y », and the client asks again every few seconds
/// while its panel stays open on that NPC.
/// Solo and host: <see cref="RoutesToHost"/> is false, nothing here runs.
/// </summary>
public static class NetDialogueClient
{
    /// <summary>Seconds between two tries on a busy NPC.</summary>
    public const float RetrySeconds = 4f;
    /// <summary>A context fact about an NPC the client talked to this recently goes to the host's memory (real s).</summary>
    public const float RecentTalkSeconds = 600f;

    static NPCData current;
    static NetDialogueSpeaker startContext;
    static bool waiting;
    static float nextRetry;
    static bool warnedMissing;
    static readonly Dictionary<string, float> recentTalks = new Dictionary<string, float>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        current = null; waiting = false; nextRetry = 0f; warnedMissing = false;
        recentTalks.Clear();
    }

    /// <summary>This machine is a network client: its dialogues are run by the host.</summary>
    public static bool RoutesToHost
    {
        get
        {
            if (!NetSession.IsClientOnly) return false;
            if (NetDialogue.Ready) return true;
            if (!warnedMissing)
            {
                warnedMissing = true;
                Debug.LogWarning("[AI][NET] Transport de dialogue absent (relancer Tools/Claudius/Network/Construire le réseau) : ce client garde son IA locale.");
            }
            return false;
        }
    }

    static DialogueUI UI => DialogueUI.Instance;
    // Ongoing, not only shown: a panel opened over the dialogue (history, F7 report) used to end the talk or the wait
    // for a busy NPC, and the lines that followed never showed (F7 BUG-20261218-205322, lot mp_dialogue3).
    static bool PanelOpen => UI != null && UI.IsDialogueOngoing();

    // ───────────────────────── Requests ─────────────────────────

    internal static bool Start(NPCData npcData)
    {
        if (current != null && current.name != npcData.name) End();
        current = npcData;
        waiting = false;
        recentTalks[npcData.name] = Time.realtimeSinceStartup;
        startContext = AIDialogueManager.Instance != null ? AIDialogueManager.Instance.BuildSpeakerContext(npcData, true) : Bare(npcData);
        if (UI != null) UI.ShowLoadingState(true);
        NetDialogue.Instance.RequestStart(startContext);
        if (NetDialogue.Verbose) Debug.Log($"[AI][NET] Dialogue avec {npcData.name} demandé à l'hôte.");
        return true;
    }

    internal static bool Continue(NPCData npcData, string playerMessage)
    {
        if (current == null || current.name != npcData.name)
        {
            current = npcData;
            waiting = false;
        }
        if (waiting)
        {
            ShowBusy(npcData.name, waitingHolder);
            return true;
        }
        recentTalks[npcData.name] = Time.realtimeSinceStartup;
        NetDialogueSpeaker ctx = AIDialogueManager.Instance != null ? AIDialogueManager.Instance.BuildSpeakerContext(npcData, false) : Bare(npcData);
        if (UI != null) UI.ShowLoadingState(true);
        NetDialogue.Instance.RequestSay(ctx, playerMessage);
        return true;
    }

    static NetDialogueSpeaker Bare(NPCData d) => new NetDialogueSpeaker
    {
        NpcName = d.name, NpcRole = d.role, NpcDescription = d.description, HasShop = d.hasShop, BuysGoods = d.buysGoods,
    };

    static void End()
    {
        if (current == null) return;
        string npc = current.name;
        current = null;
        waiting = false;
        if (NetDialogue.Ready) NetDialogue.Instance.RequestEnd(npc);
    }

    /// <summary>Every frame on a client: panel closed → the host frees the NPC; busy NPC → ask again.</summary>
    internal static void Tick()
    {
        if (current == null) return;
        if (!PanelOpen) { End(); return; }
        if (waiting && Time.realtimeSinceStartup >= nextRetry)
        {
            nextRetry = Time.realtimeSinceStartup + RetrySeconds;
            NetDialogue.Instance.RequestStart(startContext);
        }
    }

    /// <summary>A note for the NPC's conversation (actions, gift, sale): the conversation lives on the host.</summary>
    public static bool ForwardNote(string npcName, string note)
    {
        if (!RoutesToHost) return false;
        NetDialogue.Instance.RequestNote(npcName, note, false);
        return true;
    }

    /// <summary>A fact for an NPC this client talked to lately (seated after « suivez-moi »...): to the host's memory.</summary>
    public static bool ForwardContext(string npcName, string fact)
    {
        if (!RoutesToHost) return false;
        if (!recentTalks.TryGetValue(npcName, out float at) || Time.realtimeSinceStartup - at > RecentTalkSeconds) return false;
        NetDialogue.Instance.RequestNote(npcName, fact, true);
        return true;
    }

    // ───────────────────────── Answers of the host ─────────────────────────

    static bool IsCurrent(string npc) => current != null && current.name == npc && PanelOpen;

    internal static void OnReply(string npc, string formatted, string raw, bool isWelcome)
    {
        if (!IsCurrent(npc))
        {
            if (NetDialogue.Verbose) Debug.Log($"[AI][NET] Réplique de {npc} arrivée après la fermeture : ignorée.");
            return;
        }
        waiting = false;
        NetDialogueListen.Stop(false);   // our own turn: the listen view gives way (lot mp_dialogue2)
        UI.ShowLoadingState(false);
        if (AIDialogueManager.Instance != null) AIDialogueManager.Instance.SaveMessageToHistory(npc, formatted, false);
        if (!string.IsNullOrEmpty(raw)) PlaceTales.NoteReply(npc, raw);   // places named by the NPC go on this player's map
        if (isWelcome) UI.StartAIDialogue(current, formatted);
        else UI.ShowText(formatted);
    }

    static string waitingHolder;

    internal static void OnBusy(string npc, string holder)
    {
        if (!IsCurrent(npc)) return;
        waiting = true;
        waitingHolder = holder;
        nextRetry = Time.realtimeSinceStartup + RetrySeconds;
        ShowBusy(npc, holder);
    }

    /// <summary>« X parle déjà avec Y » in the dialogue panel (also used by the host for its own player).</summary>
    public static void ShowBusy(string npc, string holder)
    {
        if (UI == null) return;
        UI.ShowLoadingState(false);
        if (!string.IsNullOrEmpty(holder) && NetDialogueListen.Show(npc)) return;   // its ongoing talk, read only (lot mp_dialogue2)
        string who = TextFormatter.FormatName(npc);
        UI.ShowText(string.IsNullOrEmpty(holder)
            ? $"<i>{who} ne peut pas vous répondre pour l'instant (l'hôte charge encore la partie).</i>\n\nPatientez un instant."
            : $"<i>{who} parle déjà avec {holder}.</i>\n\nPatientez un instant : {who} sera à vous dès que cette conversation sera finie.");
    }

    /// <summary>The conversation on <paramref name="npc"/> ended (host's board): if we wait for it, ask now.</summary>
    internal static void OnTalkEnded(string npc)
    {
        if (waiting && current != null && current.name == npc) nextRetry = 0f;
    }

    internal static void OnQuests(string npc, List<QuestToken> tokens)
    {
        if (!IsCurrent(npc) || tokens == null || tokens.Count == 0) return;
        if (NetDialogue.Verbose) Debug.Log($"[AI][NET] {tokens.Count} mission(s) proposée(s) par {npc} (analyse de l'hôte).");
        UI.SetPendingQuests(tokens, npc);
    }

    internal static void OnShop(string npc, bool sell)
    {
        if (!IsCurrent(npc) || AIDialogueManager.Instance == null) return;
        AIDialogueManager.Instance.ClientShop(current, sell);
    }

    internal static void OnFoodGift(string npc)
    {
        if (AIDialogueManager.Instance == null) return;
        AIDialogueManager.Instance.ClientFoodGift(current != null && current.name == npc ? current : new NPCData { name = npc });
    }

    internal static void OnActions(string npc, string playerMessage, string reply)
    {
        if (AIDialogueManager.Instance == null) return;
        NPCData data = current != null && current.name == npc ? current : new NPCData { name = npc, role = "", description = "" };
        AIDialogueManager.Instance.ClientActions(data, playerMessage, reply);
    }

    internal static void OnSessionEnded()
    {
        current = null;
        waiting = false;
        warnedMissing = false;
        recentTalks.Clear();
    }
}
