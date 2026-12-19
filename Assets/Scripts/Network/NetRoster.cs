using System;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>One connected player of the session (waiting room and name labels).</summary>
public struct NetPlayerEntry : INetworkSerializable, IEquatable<NetPlayerEntry>
{
    public ulong ClientId;
    public FixedString64Bytes Name;
    public bool Ready;

    public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
    {
        serializer.SerializeValue(ref ClientId);
        serializer.SerializeValue(ref Name);
        serializer.SerializeValue(ref Ready);
    }

    public bool Equals(NetPlayerEntry other) => ClientId == other.ClientId && Name.Equals(other.Name) && Ready == other.Ready;
    public override bool Equals(object obj) => obj is NetPlayerEntry e && Equals(e);
    public override int GetHashCode() => ClientId.GetHashCode();
}

/// <summary>
/// Session state shared by everyone (prefab Resources/Network/NetSessionState, spawned by the host when the
/// session opens, kept across the scene change): who is connected, their name, ready or not, game started.
/// Written by the host only; clients ask through RPCs.
/// </summary>
public class NetRoster : NetworkBehaviour
{
    public static NetRoster Instance { get; private set; }

    NetworkList<NetPlayerEntry> players;
    readonly NetworkVariable<bool> gameStarted = new NetworkVariable<bool>(false);

    public int Count => players != null ? players.Count : 0;
    public bool GameStarted => gameStarted.Value;

    void Awake()
    {
        players = new NetworkList<NetPlayerEntry>(); // NGO: NetworkList is created in Awake / at declaration
    }

    public override void OnNetworkSpawn()
    {
        Instance = this;
        DontDestroyOnLoad(gameObject); // survives MainMenu -> Game on every peer
        players.OnListChanged += OnListChanged;
        gameStarted.OnValueChanged += OnStartedChanged;
        NetSession.NotifyChanged();
    }

    public override void OnNetworkDespawn()
    {
        players.OnListChanged -= OnListChanged;
        gameStarted.OnValueChanged -= OnStartedChanged;
        if (Instance == this) Instance = null;
        NetSession.NotifyChanged();
    }

    public override void OnDestroy()
    {
        if (Instance == this) Instance = null;
        base.OnDestroy();
    }

    void OnListChanged(NetworkListEvent<NetPlayerEntry> e) => NetSession.NotifyChanged();
    void OnStartedChanged(bool previous, bool current) => NetSession.NotifyChanged();

    public NetPlayerEntry Get(int index) => players[index];

    public string NameOf(ulong clientId)
    {
        int i = IndexOf(clientId);
        return i >= 0 ? players[i].Name.ToString() : null;
    }

    public bool IsReady(ulong clientId)
    {
        int i = IndexOf(clientId);
        return i >= 0 && players[i].Ready;
    }

    /// <summary>Every player other than the host is ready.</summary>
    public bool AllClientsReady
    {
        get
        {
            for (int i = 0; i < players.Count; i++)
                if (players[i].ClientId != NetworkManager.ServerClientId && !players[i].Ready) return false;
            return true;
        }
    }

    int IndexOf(ulong clientId)
    {
        if (players == null) return -1;
        for (int i = 0; i < players.Count; i++) if (players[i].ClientId == clientId) return i;
        return -1;
    }

    // ---------- Host side ----------

    internal void ServerAdd(ulong clientId, string name)
    {
        if (!IsServer) return;
        var entry = new NetPlayerEntry
        {
            ClientId = clientId,
            Name = new FixedString64Bytes(NetSession.CleanName(name)),
            Ready = clientId == NetworkManager.ServerClientId,
        };
        int i = IndexOf(clientId);
        if (i >= 0) players[i] = entry;
        else players.Add(entry);
    }

    internal void ServerRemove(ulong clientId)
    {
        if (!IsServer) return;
        int i = IndexOf(clientId);
        if (i >= 0) players.RemoveAt(i);
    }

    internal void ServerMarkStarted()
    {
        if (IsServer) gameStarted.Value = true;
    }

    // ---------- RPCs ----------

    /// <summary>A player says ready / not ready in the waiting room.</summary>
    [Rpc(SendTo.Server)]
    public void SetReadyRpc(bool ready, RpcParams rpcParams = default)
    {
        ulong sender = rpcParams.Receive.SenderClientId;
        int i = IndexOf(sender);
        if (i < 0 || sender == NetworkManager.ServerClientId) return;
        NetPlayerEntry e = players[i];
        e.Ready = ready;
        players[i] = e;
    }

    /// <summary>The host launches: clients show their loading screen before the scene switch.</summary>
    [Rpc(SendTo.NotServer)]
    public void LaunchingRpc(FixedString64Bytes hostName)
    {
        NetSession.OnLaunchAnnounced(hostName.ToString());
    }
}
