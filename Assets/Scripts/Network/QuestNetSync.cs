using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Netcode;
using UnityEngine;

/// <summary>What happened to a journal entry (notices, client mirror).</summary>
public enum QuestNetChange : byte { Accepted, Progress, Completed, Cancelled, Snapshot }

/// <summary>
/// Group quest journal in a network session (SPEC_quetes_multi, lot mp_quetes; ETUDE_MULTIJOUEUR §3.6 / §7.5).
///
/// The host's <see cref="QuestJournal"/> is the only truth. Its four mutations (accept, objective progress, hand in,
/// abandon) are « request » methods: in solo and on the host they apply as today; on a client, the journal hands
/// them to <see cref="NetQuestJournal"/> (RPC), the host validates, applies with the client as the actor, and sends
/// the entry back to everyone. The client's journal is a mirror (<see cref="ClientApply"/>); its quest tracking stays
/// local.
///
/// Solo: every hook returns at its first test (<see cref="NetSession.IsActive"/> is false), nothing else runs.
///
/// Each client rebuilds the group quests in its own QuestManager (« local stand-ins », <see cref="ClientLocalStandIns"/>);
/// their objects to pick up, explore, dig or use are the host's, mirrored at the host's places and taken through the
/// host (<see cref="NetQuestObjects"/>, lot mp_requetes_3): one set of objects for the group.
/// </summary>
public static class QuestNetSync
{
    /// <summary>Clients rebuild the group quests' objects in their own world while the world is not synchronized.</summary>
    public const bool ClientLocalStandIns = true;

    /// <summary>Host side: who accepted each group quest (player name), sent with the entries. Session only.</summary>
    static readonly Dictionary<string, string> acceptedBy = new Dictionary<string, string>();

    static ulong actor = NetworkManager.ServerClientId;
    static bool remoteActor, mirrorApplying;
    static bool warnedMissing;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        acceptedBy.Clear();
        actor = NetworkManager.ServerClientId;
        remoteActor = mirrorApplying = warnedMissing = false;
    }

    internal static bool Verbose => GlobalDebugManager.IsDebugEnabled(DebugSystem.Quest);

    /// <summary>
    /// The host applies a client's request, or a client applies the host's mirror: no local side effect meant for
    /// the player of this machine (« Nouvelle mission » toast, shovel lent for a treasure).
    /// </summary>
    public static bool QuietApply => remoteActor || mirrorApplying;

    /// <summary>The host applies a request of another player (not its own action).</summary>
    public static bool IsRemoteActor => remoteActor;

    /// <summary>This machine is a client of a session whose quest journal is the host's.</summary>
    static bool ClientRouting
    {
        get
        {
            if (!NetSession.IsClientOnly) return false;
            if (NetQuestJournal.Ready) return true;
            if (!warnedMissing)
            {
                warnedMissing = true;
                Debug.LogWarning("[QUEST][NET] Journal réseau absent (relancer Tools/Claudius/Network/Construire le réseau) : quêtes locales.");
            }
            return false;
        }
    }

    static bool HostPublishing => NetSession.IsHost && NetQuestJournal.Ready;

    // ───────────────────────── Journal hooks (QuestJournal) ─────────────────────────

    /// <summary>QuestJournal.AddQuest: true = handled here (client: sent to the host, or mirror already has it).</summary>
    public static bool InterceptAccept(QuestToken token, string giver)
    {
        if (!NetSession.IsActive || !ClientRouting) return false;
        if (!mirrorApplying && token != null)
        {
            NetQuestJournal.Instance.RequestAccept(token, giver);
            if (Verbose) Debug.Log($"[QUEST][NET] Demande d'acceptation envoyée à l'hôte : {token.description}");
        }
        return true;
    }

    /// <summary>
    /// QuestJournal.UpdateQuestProgress: true = sent to the host (client). On the host in a session, progress never
    /// goes back (two worlds may report it: the best one is kept).
    /// </summary>
    public static bool InterceptProgress(string questId, ref int newProgress)
    {
        if (!NetSession.IsActive) return false;
        if (ClientRouting)
        {
            if (!mirrorApplying) NetQuestJournal.Instance.RequestProgress(questId, newProgress);
            return true;
        }
        JournalQuest q = QuestJournal.Instance != null ? QuestJournal.Instance.GetQuest(questId) : null;
        if (q != null && q.currentProgress > newProgress) newProgress = q.currentProgress;
        return false;
    }

    /// <summary>QuestJournal.CompleteQuest: true = sent to the host (client).</summary>
    public static bool InterceptComplete(string questId)
    {
        if (!NetSession.IsActive || !ClientRouting) return false;
        if (!mirrorApplying) NetQuestJournal.Instance.RequestComplete(questId);
        return true;
    }

    /// <summary>QuestJournal.CancelQuest: true = sent to the host (client).</summary>
    public static bool InterceptCancel(string questId)
    {
        if (!NetSession.IsActive || !ClientRouting) return false;
        if (!mirrorApplying) NetQuestJournal.Instance.RequestCancel(questId);
        return true;
    }

    /// <summary>
    /// QuestJournal.CompleteQuest, host: the credits go to the player who hands the quest in. True = sent to a
    /// client (the host's wallet is not credited).
    /// </summary>
    public static bool GrantToRemoteActor(int amount)
    {
        if (!NetSession.IsActive || !remoteActor || !HostPublishing) return false;
        NetQuestJournal.Instance.SendCredits(actor, amount);
        return true;
    }

    /// <summary>A journal entry changed on the host: sent to the clients (and a notice for the others).</summary>
    public static void Changed(JournalQuest quest, QuestNetChange change)
    {
        if (!NetSession.IsActive || quest == null || !HostPublishing) return;
        if (quest.questType == QuestType.GUIDED) return;   // the host's own guided start, never shared
        string who = NetSession.NameOf(actor);
        if (change == QuestNetChange.Accepted) acceptedBy[quest.questId] = who;
        NetQuestJournal.Instance.PublishUpsert(EntryOf(quest), actor, change);
        string notice = NoticeText(quest, change, who);
        if (notice != null) NetQuestJournal.Instance.PublishNotice(actor, notice);
    }

    static string NoticeText(JournalQuest q, QuestNetChange change, string who)
    {
        string desc = string.IsNullOrEmpty(q.description) ? q.questTitle : q.description;
        switch (change)
        {
            case QuestNetChange.Accepted: return $"{who} a accepté une mission : {desc}";
            case QuestNetChange.Completed:
                return string.IsNullOrEmpty(q.giverNPCName)
                    ? $"{who} a terminé la mission : {desc}"
                    : $"{who} a rendu la mission à {TextFormatter.FormatName(q.giverNPCName)} : {desc}";
            case QuestNetChange.Cancelled:
                return remoteActor ? $"{who} a abandonné la mission : {desc}" : $"Mission annulée : {desc}";
            default: return null;
        }
    }

    static NetQuestEntry EntryOf(JournalQuest q)
    {
        acceptedBy.TryGetValue(q.questId, out string by);
        QuestToken token = null;
        if (q.status == QuestStatus.InProgress && QuestManager.Instance != null)
        {
            ActiveQuest aq = QuestManager.Instance.GetActiveQuestPublic(q.questId);
            if (aq != null) token = aq.questData;
        }
        return NetQuestEntry.From(q, by, token);
    }

    /// <summary>Every shared entry of the host's journal (guided start excluded).</summary>
    internal static List<NetQuestEntry> BuildSnapshot()
    {
        var list = new List<NetQuestEntry>();
        if (QuestJournal.Instance == null) return list;
        foreach (JournalQuest q in QuestJournal.Instance.allQuests)
            if (q != null && q.questType != QuestType.GUIDED) list.Add(EntryOf(q));
        return list;
    }

    /// <summary>Cheap fingerprint of the shared journal: the host sends it again when it changed unseen (save load).</summary>
    internal static int Signature()
    {
        if (QuestJournal.Instance == null) return 0;
        unchecked
        {
            int h = 17;
            foreach (JournalQuest q in QuestJournal.Instance.allQuests)
            {
                if (q == null || q.questType == QuestType.GUIDED) continue;
                h = h * 31 + (q.questId != null ? q.questId.GetHashCode() : 0);
                h = h * 31 + (int)q.status;
                h = h * 31 + q.currentProgress;
                h = h * 31 + q.maxProgress;
                h = h * 31 + (q.zoneName != null ? q.zoneName.GetHashCode() : 0);
            }
            return h;
        }
    }

    // ───────────────────────── Host: requests of the clients ─────────────────────────

    /// <summary>
    /// Host: runs what follows as <paramref name="client"/>'s action (notices name him, credits go to him, no toast meant
    /// for the host's player). For the world requests that touch the journal (<see cref="NetQuestObjects"/>).
    /// </summary>
    internal static IDisposable ActingFor(ulong client) => new ActorScope(client);

    struct ActorScope : IDisposable
    {
        readonly ulong previous;
        readonly bool previousRemote;
        public ActorScope(ulong client)
        {
            previous = actor; previousRemote = remoteActor;
            actor = client;
            remoteActor = client != NetworkManager.ServerClientId;
        }
        public void Dispose() { actor = previous; remoteActor = previousRemote; }
    }

    static bool HostReady(ulong sender, string questId)
    {
        if (!NetSession.IsHost) return false;
        if (QuestJournal.Instance != null && QuestManager.Instance != null) return true;
        Refuse(sender, questId, "Le monde de l'hôte n'est pas encore prêt : réessaie dans un instant.");
        return false;
    }

    static void Refuse(ulong client, string questId, string reason)
    {
        if (Verbose) Debug.Log($"[QUEST][NET] Requête de {NetSession.NameOf(client)} refusée : {reason}");
        if (NetQuestJournal.Ready) NetQuestJournal.Instance.SendRefusal(client, questId, reason);
    }

    internal static void HostAccept(ulong sender, QuestToken token, string giver)
    {
        if (token == null || string.IsNullOrEmpty(token.questId) || !HostReady(sender, token?.questId)) return;
        if (QuestJournal.Instance.GetQuest(token.questId) != null) return;   // already accepted (request sent twice)
        bool ok;
        using (new ActorScope(sender)) ok = QuestManager.Instance.CreateQuestFromToken(token, giver);
        if (!ok)
        {
            Refuse(sender, token.questId, "L'hôte n'a pas pu ouvrir cette mission (déjà en cours ou trop de missions).");
            return;
        }
        // A DELIVERY parcel is carried by the player who accepted it, not by the host.
        RemoveQuestItems(token.objectName, token.questId);
        Debug.Log($"[QUEST][NET] {NetSession.NameOf(sender)} a accepté : {token.description}");
    }

    internal static void HostProgress(ulong sender, string questId, int progress)
    {
        if (!HostReady(sender, questId)) return;
        JournalQuest q = QuestJournal.Instance.GetQuest(questId);
        if (q == null || q.status != QuestStatus.InProgress) return;
        progress = Mathf.Clamp(progress, 0, Mathf.Max(q.maxProgress, 1));
        if (progress <= q.currentProgress) return;
        using (new ActorScope(sender)) QuestJournal.Instance.UpdateQuestProgress(questId, progress);
        if (QuestMarkerSystem.Instance != null) QuestMarkerSystem.Instance.RefreshMarkers();
    }

    internal static void HostComplete(ulong sender, string questId)
    {
        if (!HostReady(sender, questId)) return;
        JournalQuest q = QuestJournal.Instance.GetQuest(questId);
        if (q == null || q.status != QuestStatus.InProgress)
        {
            Refuse(sender, questId, "Cette mission est déjà rendue ou abandonnée.");
            return;
        }
        using (new ActorScope(sender)) QuestJournal.Instance.CompleteQuest(questId);
        // The host's own copies of the quest objects go: the quest is done for the group.
        RemoveQuestItems(q.objectName, questId);
        QuestManager.Instance.CleanupCompletedQuest(questId);
        QuestJournal.Instance.UpdateTrackedQuestAfterCompletion(questId);
        if (QuestMarkerSystem.Instance != null) QuestMarkerSystem.Instance.RefreshMarkers();
        Debug.Log($"[QUEST][NET] {NetSession.NameOf(sender)} a rendu : {q.description}");
    }

    internal static void HostCancel(ulong sender, string questId)
    {
        if (!HostReady(sender, questId)) return;
        JournalQuest q = QuestJournal.Instance.GetQuest(questId);
        if (q == null || q.status != QuestStatus.InProgress) return;
        using (new ActorScope(sender)) QuestJournal.Instance.CancelQuest(questId);   // also QuestManager.CancelQuest
        Debug.Log($"[QUEST][NET] {NetSession.NameOf(sender)} a abandonné : {q.description}");
    }

    static void RemoveQuestItems(string objectName, string questId)
    {
        if (!string.IsNullOrEmpty(objectName) && PlayerRegistry.LocalInventory != null)
            PlayerRegistry.LocalInventory.RemoveQuestItem(objectName, questId);
    }

    // ───────────────────────── Client: mirror of the host's journal ─────────────────────────

    static ulong LocalId => NetQuestJournal.Instance != null ? NetQuestJournal.Instance.LocalId : NetworkManager.ServerClientId;

    /// <summary>An entry from the host: added or updated in the local journal, local quest objects kept in step.</summary>
    internal static void ClientApply(NetQuestEntry e, ulong from, QuestNetChange change)
    {
        QuestJournal journal = QuestJournal.Instance;
        if (journal == null || string.IsNullOrEmpty(e.QuestId)) return;
        bool snapshot = change == QuestNetChange.Snapshot;
        bool mine = from == LocalId && !snapshot;

        JournalQuest q = journal.GetQuest(e.QuestId);
        bool isNew = q == null;
        QuestStatus previousStatus = isNew ? QuestStatus.InProgress : q.status;
        int previousProgress = isNew ? 0 : q.currentProgress;
        if (isNew)
        {
            var seed = new QuestToken((QuestType)e.Type, e.QuestId) { description = e.Description ?? "", quantity = Mathf.Max(e.Max, 1) };
            q = new JournalQuest(seed, NetQuestText.OrNull(e.Giver));
            journal.allQuests.Add(q);
        }
        e.ApplyTo(q);

        if (q.status == QuestStatus.InProgress)
        {
            EnsureLocalStandIn(e);
            // The host counts the progress (shared objects, lot mp_requetes_3): the local quest follows it.
            ActiveQuest standIn = QuestManager.Instance != null ? QuestManager.Instance.GetActiveQuestPublic(q.questId) : null;
            if (standIn != null) standIn.currentProgress = q.currentProgress;
            NetQuestObjects.ClientQuestsChanged();
            if (isNew && (mine || journal.GetTrackedQuest() == null)) journal.SetTrackedQuest(q.questId);
            if (!snapshot && !isNew && q.maxProgress > 0 && previousProgress < q.maxProgress && q.currentProgress >= q.maxProgress
                && NotificationManager.Instance != null)
                NotificationManager.Instance.ShowSuccess(string.IsNullOrEmpty(q.giverNPCName)
                    ? $"Objectifs accomplis : {q.description}"
                    : $"Objectifs accomplis — retournez voir {TextFormatter.FormatName(q.giverNPCName)}");
        }
        else if (isNew || previousStatus == QuestStatus.InProgress)
        {
            ClearLocalQuest(q);
            if (mine && q.status == QuestStatus.Completed) AdventureJournalExtensions.LogQuestCompleted(q.description);
        }

        RefreshViews();
        if (Verbose) Debug.Log($"[QUEST][NET] Journal ← hôte ({change}) : {q.questTitle} [{q.GetProgressText()}]");
    }

    /// <summary>End of a full snapshot: entries the host no longer has leave the local journal.</summary>
    internal static void ClientSnapshotDone(HashSet<string> received)
    {
        QuestJournal journal = QuestJournal.Instance;
        if (journal == null) return;
        foreach (JournalQuest q in journal.allQuests.ToList())
        {
            if (q == null || received.Contains(q.questId)) continue;
            journal.allQuests.Remove(q);
            ClearLocalQuest(q);
        }
        if (journal.GetTrackedQuest() == null)
        {
            JournalQuest first = journal.GetActiveQuests().FirstOrDefault();
            if (first != null) journal.SetTrackedQuest(first.questId);
        }
        RefreshViews();
        if (Verbose) Debug.Log($"[QUEST][NET] Journal de groupe reçu : {received.Count} entrée(s).");
    }

    /// <summary>The host turned a request down: the local copy of an accepted mission goes, the player is told.</summary>
    internal static void ClientRefused(string questId, string reason)
    {
        QuestJournal journal = QuestJournal.Instance;
        bool known = journal != null && !string.IsNullOrEmpty(questId) && journal.GetQuest(questId) != null;
        if (!known && QuestManager.Instance != null && !string.IsNullOrEmpty(questId)
            && QuestManager.Instance.GetActiveQuestPublic(questId) != null)
        {
            mirrorApplying = true;
            try { QuestManager.Instance.CancelQuest(questId); }
            finally { mirrorApplying = false; }
        }
        if (!string.IsNullOrEmpty(reason) && NotificationManager.Instance != null) NotificationManager.Instance.ShowWarning(reason);
        RefreshViews();
    }

    /// <summary>Local quest objects of a running group quest (world not shared yet): built once, from the host's token.</summary>
    static void EnsureLocalStandIn(NetQuestEntry e)
    {
        QuestManager qm = QuestManager.Instance;
        if (qm == null) return;
        var type = (QuestType)e.Type;
        ActiveQuest local = qm.GetActiveQuestPublic(e.QuestId);
        if (type == QuestType.HUNT || type == QuestType.GUIDED)
        {
            // The beast lives in the host's world only (fauna not shared): no local HUNT, which the local
            // ecosystem would otherwise cancel for the whole group.
            if (local != null) qm.activeQuests.Remove(local);
            return;
        }
        if (!ClientLocalStandIns || local != null || !e.HasToken) return;
        mirrorApplying = true;
        try
        {
            QuestToken token = e.Token.ToToken();
            if (qm.CreateQuestFromToken(token, NetQuestText.OrNull(e.Giver), 0))
                RemoveQuestItems(token.objectName, token.questId);   // a parcel stays with the player who accepted
            else if (type == QuestType.FETCH || type == QuestType.EXPLORE || type == QuestType.INTERACT || type == QuestType.TREASURE)
                qm.activeQuests.Add(new ActiveQuest(token, NetQuestText.OrNull(e.Giver)));   // bare: the host's objects come (NetQuestObjects)
        }
        finally { mirrorApplying = false; }
    }

    /// <summary>A group quest ended: this machine's copies of its objects and quest items go.</summary>
    static void ClearLocalQuest(JournalQuest q)
    {
        QuestManager qm = QuestManager.Instance;
        if (qm != null && qm.GetActiveQuestPublic(q.questId) != null)
        {
            mirrorApplying = true;
            try
            {
                if (q.status == QuestStatus.Cancelled) qm.CancelQuest(q.questId);
                else qm.CleanupCompletedQuest(q.questId);
            }
            finally { mirrorApplying = false; }
        }
        RemoveQuestItems(q.objectName, q.questId);
        if (QuestJournal.Instance != null) QuestJournal.Instance.UpdateTrackedQuestAfterCompletion(q.questId);
    }

    static void RefreshViews()
    {
        if (QuestJournalUI.Instance != null && QuestJournalUI.Instance.IsJournalOpen()) QuestJournalUI.Instance.RefreshCurrentTab();
        if (QuestMarkerSystem.Instance != null) QuestMarkerSystem.Instance.RefreshMarkers();
    }

    /// <summary>The session ended: back to solo rules.</summary>
    internal static void OnSessionEnded()
    {
        acceptedBy.Clear();
        actor = NetworkManager.ServerClientId;
        remoteActor = mirrorApplying = warnedMissing = false;
    }
}
