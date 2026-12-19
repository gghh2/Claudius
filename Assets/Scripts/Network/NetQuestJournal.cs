using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Transport of the group quest journal (SPEC_quetes_multi, lot mp_quetes). Carried by the session object
/// (prefab Resources/Network/NetSessionState, next to <see cref="NetRoster"/>), spawned by the host when the session
/// opens and kept across the scene change. No quest rule here: <see cref="QuestNetSync"/> decides, this class only
/// carries.
/// - Client → host: the « request » RPCs (accept, progress, hand in, abandon, snapshot).
/// - Host → clients: entry upserts, full snapshots (late join, journal changed by a save load), notices, refusals,
///   credits of a hand-in.
/// Solo never touches it: no session, no spawned instance, <see cref="Ready"/> is false.
/// </summary>
public class NetQuestJournal : NetworkBehaviour
{
    public static NetQuestJournal Instance { get; private set; }

    /// <summary>Spawned in the running session: the quest requests may go through the network.</summary>
    public static bool Ready => Instance != null && Instance.IsSpawned;

    /// <summary>Seconds in the game scene before the client asks for the journal (managers settled).</summary>
    const float SettleSeconds = 2f;
    /// <summary>Seconds before the client asks again when no snapshot came (host still loading its save).</summary>
    const float RetrySeconds = 5f;
    /// <summary>Seconds between two checks, on the host, that the journal was not changed without being sent.</summary>
    const float HostCheckSeconds = 2f;

    float inGameSince = -1f, nextAsk, nextHostCheck;
    bool snapshotReceived;
    int sentSignature;
    readonly HashSet<string> snapshotIds = new HashSet<string>();

    public ulong LocalId => NetworkManager != null ? NetworkManager.LocalClientId : NetworkManager.ServerClientId;

    public override void OnNetworkSpawn()
    {
        Instance = this;
        snapshotReceived = false;
        inGameSince = -1f;
    }

    public override void OnNetworkDespawn()
    {
        if (Instance == this) Instance = null;
        QuestNetSync.OnSessionEnded();
    }

    public override void OnDestroy()
    {
        if (Instance == this) Instance = null;
        base.OnDestroy();
    }

    void Update()
    {
        if (!IsSpawned) return;
        if (!SceneNames.IsGameActive || QuestJournal.Instance == null)
        {
            inGameSince = -1f;
            snapshotReceived = false;
            return;
        }
        if (inGameSince < 0f) inGameSince = Time.unscaledTime;
        if (IsServer) HostTick();
        else ClientTick();
    }

    void ClientTick()
    {
        if (snapshotReceived || Time.unscaledTime - inGameSince < SettleSeconds || Time.unscaledTime < nextAsk) return;
        nextAsk = Time.unscaledTime + RetrySeconds;
        RequestSnapshotRpc();
    }

    /// <summary>A save load (or any change made outside the journal's methods) is sent again to everyone.</summary>
    void HostTick()
    {
        if (Time.unscaledTime < nextHostCheck) return;
        nextHostCheck = Time.unscaledTime + HostCheckSeconds;
        if (NetworkManager.ConnectedClientsIds.Count < 2) return;
        if (QuestNetSync.Signature() != sentSignature) SendSnapshot(RpcTarget.NotServer);
    }

    // ───────────────────────── Host → clients ─────────────────────────

    internal void PublishUpsert(NetQuestEntry entry, ulong actor, QuestNetChange change)
    {
        UpsertRpc(entry, actor, (byte)change, RpcTarget.NotServer);
        sentSignature = QuestNetSync.Signature();
    }

    internal void PublishNotice(ulong actor, string text) => NoticeRpc(actor, text ?? "", RpcTarget.Everyone);

    internal void SendRefusal(ulong client, string questId, string reason) =>
        RefusedRpc(questId ?? "", reason ?? "", RpcTarget.Single(client, RpcTargetUse.Temp));

    internal void SendCredits(ulong client, int amount) => CreditsRpc(amount, RpcTarget.Single(client, RpcTargetUse.Temp));

    void SendSnapshot(BaseRpcTarget target)
    {
        List<NetQuestEntry> entries = QuestNetSync.BuildSnapshot();
        SnapshotBeginRpc(target);
        foreach (NetQuestEntry e in entries) UpsertRpc(e, NetworkManager.ServerClientId, (byte)QuestNetChange.Snapshot, target);
        SnapshotEndRpc(target);
        sentSignature = QuestNetSync.Signature();
        if (QuestNetSync.Verbose) Debug.Log($"[QUEST][NET] Journal envoyé ({entries.Count} entrées).");
    }

    [Rpc(SendTo.SpecifiedInParams)]
    void UpsertRpc(NetQuestEntry entry, ulong actor, byte change, RpcParams rpcParams)
    {
        if (IsServer) return;
        if ((QuestNetChange)change == QuestNetChange.Snapshot) snapshotIds.Add(entry.QuestId);
        QuestNetSync.ClientApply(entry, actor, (QuestNetChange)change);
    }

    [Rpc(SendTo.SpecifiedInParams)]
    void SnapshotBeginRpc(RpcParams rpcParams)
    {
        if (IsServer) return;
        snapshotIds.Clear();
    }

    [Rpc(SendTo.SpecifiedInParams)]
    void SnapshotEndRpc(RpcParams rpcParams)
    {
        if (IsServer) return;
        snapshotReceived = true;
        QuestNetSync.ClientSnapshotDone(snapshotIds);
        snapshotIds.Clear();
    }

    [Rpc(SendTo.SpecifiedInParams)]
    void NoticeRpc(ulong actor, string text, RpcParams rpcParams)
    {
        if (actor == LocalId || string.IsNullOrEmpty(text)) return;   // the actor saw its own action
        if (NotificationManager.Instance != null) NotificationManager.Instance.ShowInfo(text);
    }

    [Rpc(SendTo.SpecifiedInParams)]
    void RefusedRpc(string questId, string reason, RpcParams rpcParams) => QuestNetSync.ClientRefused(questId, reason);

    [Rpc(SendTo.SpecifiedInParams)]
    void CreditsRpc(int amount, RpcParams rpcParams)
    {
        if (amount > 0 && PlayerRegistry.LocalWallet != null) PlayerRegistry.LocalWallet.AddCredits(amount);
    }

    // ───────────────────────── Client → host (requests) ─────────────────────────

    internal void RequestAccept(QuestToken token, string giver) => AcceptRpc(NetQuestToken.From(token), giver ?? "");
    internal void RequestProgress(string questId, int progress) => ProgressRpc(questId ?? "", progress);
    internal void RequestComplete(string questId) => CompleteRpc(questId ?? "");
    internal void RequestCancel(string questId) => CancelRpc(questId ?? "");

    [Rpc(SendTo.Server)]
    void AcceptRpc(NetQuestToken token, string giver, RpcParams rpcParams = default) =>
        QuestNetSync.HostAccept(rpcParams.Receive.SenderClientId, token.ToToken(), NetQuestText.OrNull(giver));

    [Rpc(SendTo.Server)]
    void ProgressRpc(string questId, int progress, RpcParams rpcParams = default) =>
        QuestNetSync.HostProgress(rpcParams.Receive.SenderClientId, questId, progress);

    [Rpc(SendTo.Server)]
    void CompleteRpc(string questId, RpcParams rpcParams = default) =>
        QuestNetSync.HostComplete(rpcParams.Receive.SenderClientId, questId);

    [Rpc(SendTo.Server)]
    void CancelRpc(string questId, RpcParams rpcParams = default) =>
        QuestNetSync.HostCancel(rpcParams.Receive.SenderClientId, questId);

    [Rpc(SendTo.Server)]
    void RequestSnapshotRpc(RpcParams rpcParams = default)
    {
        if (QuestJournal.Instance == null) return;   // host still loading: the client asks again
        SendSnapshot(RpcTarget.Single(rpcParams.Receive.SenderClientId, RpcTargetUse.Temp));
    }
}
