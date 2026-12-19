using System.Collections.Generic;
using Unity.Netcode;

/// <summary>
/// What a network client sends with each line it says to an NPC (lot mp_dialogue): the NPC it talks to, as its own
/// world knows it (the host prefers its own NPC of the same name), and what only the client knows about its
/// character: its bag, the notes it found, how it looks, the wild place it comes from, what it could sell to this NPC.
/// The host builds the prompt with these lines in place of its own player's (ETUDE_MULTIJOUEUR §3.5).
/// The player's name is never taken from here: the host reads it from the roster.
/// </summary>
public struct NetDialogueSpeaker : INetworkSerializable
{
    public string NpcName, NpcRole, NpcDescription;
    public bool HasShop, BuysGoods;
    /// <summary>System lines built by the client's own AIDialogueManager (empty: none).</summary>
    public string InventoryLine, LoreLine, ResaleBlock;
    /// <summary><see cref="PlayerAppearance.Describe"/> of the client ("" = nothing shows).</summary>
    public string Look;
    /// <summary>Wild place the client just came from ("" = none).</summary>
    public string RecentPlace;
    /// <summary>« Suivez-moi » then seated together on the client: the talk resumes (<see cref="NPCTalkResume"/>).</summary>
    public bool Resume;
    /// <summary>The client already talked to this NPC in this session (its local history).</summary>
    public bool MetBefore;

    public NPCData ToNPCData() => new NPCData
    {
        name = NpcName,
        role = NpcRole ?? "",
        description = NpcDescription ?? "",
        hasShop = HasShop,
        buysGoods = BuysGoods,
    };

    public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
    {
        NetQuestText.Str(s, ref NpcName);
        NetQuestText.Str(s, ref NpcRole);
        NetQuestText.Str(s, ref NpcDescription);
        s.SerializeValue(ref HasShop);
        s.SerializeValue(ref BuysGoods);
        NetQuestText.Str(s, ref InventoryLine);
        NetQuestText.Str(s, ref LoreLine);
        NetQuestText.Str(s, ref ResaleBlock);
        NetQuestText.Str(s, ref Look);
        NetQuestText.Str(s, ref RecentPlace);
        s.SerializeValue(ref Resume);
        s.SerializeValue(ref MetBefore);
    }
}

/// <summary>The missions the host's quest analysis proposes to a client (one message, any count).</summary>
public struct NetQuestTokenList : INetworkSerializable
{
    public List<NetQuestToken> Items;

    public static NetQuestTokenList From(List<QuestToken> tokens)
    {
        var list = new NetQuestTokenList { Items = new List<NetQuestToken>() };
        if (tokens != null) foreach (QuestToken t in tokens) if (t != null) list.Items.Add(NetQuestToken.From(t));
        return list;
    }

    public List<QuestToken> ToTokens()
    {
        var result = new List<QuestToken>();
        if (Items != null) foreach (NetQuestToken t in Items) result.Add(t.ToToken());
        return result;
    }

    public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
    {
        int count = Items != null ? Items.Count : 0;
        s.SerializeValue(ref count);
        if (s.IsReader) Items = new List<NetQuestToken>(count);
        for (int i = 0; i < count; i++)
        {
            NetQuestToken t = s.IsReader ? default : Items[i];
            t.NetworkSerialize(s);
            if (s.IsReader) Items.Add(t);
        }
    }
}

/// <summary>An AI request relayed from a client to the host's provider (<see cref="NetAIRelay"/>).</summary>
public struct NetAIRequest : INetworkSerializable
{
    public string[] Roles, Contents;
    public float Temperature;
    public int MaxTokens;
    public string Model;

    public static NetAIRequest From(AIRequest r)
    {
        int n = r != null && r.messages != null ? r.messages.Count : 0;
        var q = new NetAIRequest
        {
            Roles = new string[n],
            Contents = new string[n],
            Temperature = r != null ? r.temperature : 0.8f,
            MaxTokens = r != null ? r.maxTokens : 150,
            Model = r != null ? r.model : null,
        };
        for (int i = 0; i < n; i++)
        {
            q.Roles[i] = r.messages[i] != null ? r.messages[i].role : "system";
            q.Contents[i] = r.messages[i] != null ? r.messages[i].content : "";
        }
        return q;
    }

    public AIRequest ToRequest()
    {
        var messages = new List<OpenAIMessage>();
        int n = Roles != null ? Roles.Length : 0;
        for (int i = 0; i < n; i++) messages.Add(new OpenAIMessage(Roles[i], Contents[i]));
        return new AIRequest(messages, Temperature, MaxTokens, NetQuestText.OrNull(Model));
    }

    public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
    {
        int count = Roles != null ? Roles.Length : 0;
        s.SerializeValue(ref count);
        if (s.IsReader) { Roles = new string[count]; Contents = new string[count]; }
        for (int i = 0; i < count; i++)
        {
            NetQuestText.Str(s, ref Roles[i]);
            NetQuestText.Str(s, ref Contents[i]);
        }
        s.SerializeValue(ref Temperature);
        s.SerializeValue(ref MaxTokens);
        NetQuestText.Str(s, ref Model);
    }
}
