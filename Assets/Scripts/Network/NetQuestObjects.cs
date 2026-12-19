using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// The quest objects of the group quests, one set for the whole session (lot mp_requetes_3, ETUDE_MULTIJOUEUR step 3,
/// ADR 0008 « suite »): the items to pick up (FETCH), the places to explore (EXPLORE), the dig spots (TREASURE) and the
/// stones to use (INTERACT) exist in the host's world only. A compact mirror by NGO named messages, as for the NPCs
/// (ADR 0011), no NetworkObject:
///   - host → clients « claudius.qobj.state »: every live shared object (quest id, host key, name, type, zone, place),
///     sent when it changes (checked every <see cref="CheckSeconds"/>), on a client's « hello », and every
///     <see cref="RefreshSeconds"/> anyway;
///   - client: its stand-in quests (<see cref="QuestNetSync"/>) keep no object of their own; the host's objects are
///     built at the host's places (same prefabs, same <see cref="QuestManagerHelper.ConfigureQuestObject"/>), tagged with
///     the host's key (<see cref="NetQuestObjectMirror"/>), and go when the host's go;
///   - taking one (E on an item, exploring a place, digging, using a stone) is a world request « quest.take »: the host
///     checks the object is still there and the avatar near it, runs the very solo code on its object as that client
///     (<see cref="QuestNetSync.ActingFor"/>: the progress, the notices and the credits are the group journal's), and
///     the picked item goes into the client's bag at the answer.
/// Quest NPCs (TALK, DELIVERY) are not here: the NPC replication carries them. Solo: nothing here runs.
/// </summary>
public static class NetQuestObjects
{
    const string StateMessage = "claudius.qobj.state";
    const string HelloMessage = "claudius.qobj.hello";
    const string TakeRequest = "quest.take";
    const string LogTag = "[QUEST][NET]";
    /// <summary>Seconds between two checks of the host's objects.</summary>
    const float CheckSeconds = 0.5f;
    /// <summary>Seconds after which the state is sent again even unchanged.</summary>
    const float RefreshSeconds = 30f;
    /// <summary>Seconds in the game scene before the client asks, between two asks, between two client checks.</summary>
    const float SettleSeconds = 2f, RetrySeconds = 5f, ReconcileSeconds = 1f;
    /// <summary>The host accepts a pick-up / a use this far from the object (m, latency included).</summary>
    const float ItemReach = 8f;
    /// <summary>... an exploration or a dig this far (m: an exploration trigger is wide).</summary>
    const float MarkerReach = 20f;
    const int MaxMessageBytes = 64 * 1024;

    struct Entry
    {
        public string QuestId, ObjectName, Zone;
        public int Key;
        public byte Type;
        public Vector3 Position;
        public Quaternion Rotation;
    }

    // Host
    static float nextCheck, lastSent;
    static int sentHash;
    static bool dirty;
    // Client
    static readonly List<Entry> state = new List<Entry>();
    static readonly Dictionary<int, QuestObject> mirrors = new Dictionary<int, QuestObject>();
    static readonly HashSet<int> taken = new HashSet<int>();     // asked to the host: not built again meanwhile
    static readonly HashSet<string> zoned = new HashSet<string>();
    static bool received, reconcileNow;
    static float inGameSince = -1f, nextHello, nextReconcile;
    static CustomMessagingManager registered;
    static GameObject driver;

    static bool Verbose => QuestNetSync.Verbose;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        nextCheck = lastSent = nextHello = nextReconcile = 0f;
        inGameSince = -1f;
        sentHash = 0;
        dirty = received = reconcileNow = false;
        state.Clear(); mirrors.Clear(); taken.Clear(); zoned.Clear();
        registered = null;
        driver = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Install()
    {
        WorldRequests.Register(TakeRequest, HostTake);
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        if (driver != null) return;
        driver = new GameObject("NetQuestObjects");
        driver.hideFlags = HideFlags.HideInHierarchy;
        Object.DontDestroyOnLoad(driver);
        driver.AddComponent<NetQuestObjectsDriver>();
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode != LoadSceneMode.Single) return;
        ClearClient();
        inGameSince = -1f;
        sentHash = 0;
    }

    static void ClearClient()
    {
        received = false;
        state.Clear(); mirrors.Clear(); taken.Clear(); zoned.Clear();
    }

    /// <summary>An object the group shares: an item, a place, a dig spot or a stone of a quest (not a quest NPC).</summary>
    static bool IsShared(QuestObject qo) =>
        qo != null && !qo.isDeliveryTarget && qo.GetComponent<NPC>() == null
        && (qo.objectType == QuestObjectType.Item || qo.objectType == QuestObjectType.Marker
            || qo.objectType == QuestObjectType.InteractableObject);

    static bool SharedQuest(ActiveQuest aq) =>
        aq != null && aq.questData != null && aq.questData.questType != QuestType.GUIDED && aq.questData.questType != QuestType.HUNT;

    /// <summary>Client: the local journal changed (a group quest added or rebuilt): its objects are placed at once.</summary>
    public static void ClientQuestsChanged() => reconcileNow = true;

    /// <summary>Called every frame by <see cref="NetQuestObjectsDriver"/>.</summary>
    internal static void Tick()
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null)
        {
            if (registered != null || received) ClearClient();
            registered = null;
            return;
        }
        if (registered != nm.CustomMessagingManager)
        {
            registered = nm.CustomMessagingManager;
            registered.RegisterNamedMessageHandler(StateMessage, OnState);
            registered.RegisterNamedMessageHandler(HelloMessage, OnHello);
        }
        if (!SceneNames.IsGameActive || QuestManager.Instance == null) { inGameSince = -1f; return; }
        if (inGameSince < 0f) inGameSince = Time.unscaledTime;
        if (nm.IsServer) HostTick(nm);
        else ClientTick(nm);
    }

    // ───────────────────────── Host ─────────────────────────

    static void HostTick(NetworkManager nm)
    {
        if (Time.unscaledTime < nextCheck) return;
        nextCheck = Time.unscaledTime + CheckSeconds;
        if (nm.ConnectedClientsIds.Count < 2) return;
        List<Entry> entries = Capture();
        int hash = Signature(entries);
        if (!dirty && hash == sentHash && Time.unscaledTime - lastSent < RefreshSeconds) return;
        dirty = false;
        Send(nm, entries, null);
        sentHash = hash;
        lastSent = Time.unscaledTime;
    }

    static List<Entry> Capture()
    {
        var list = new List<Entry>();
        QuestManager qm = QuestManager.Instance;
        if (qm == null) return list;
        foreach (ActiveQuest aq in qm.activeQuests)
        {
            if (!SharedQuest(aq)) continue;
            QuestZone zone = aq.GetTargetZone();
            foreach (GameObject go in aq.spawnedObjects)
            {
                if (go == null || !go.activeInHierarchy) continue;
                QuestObject qo = go.GetComponent<QuestObject>();
                if (!IsShared(qo) || qo.isCollected) continue;
                list.Add(new Entry
                {
                    QuestId = aq.questId ?? "",
                    ObjectName = qo.objectName ?? "",
                    Zone = zone != null ? zone.zoneName ?? "" : "",
                    Key = go.GetInstanceID(),
                    Type = (byte)qo.objectType,
                    Position = go.transform.position,
                    Rotation = go.transform.rotation,
                });
            }
        }
        return list;
    }

    static int Signature(List<Entry> entries)
    {
        unchecked
        {
            int h = 17;
            foreach (Entry e in entries)
            {
                h = h * 31 + e.Key;
                h = h * 31 + e.QuestId.GetHashCode();
                h = h * 31 + Mathf.RoundToInt(e.Position.x * 4f);
                h = h * 31 + Mathf.RoundToInt(e.Position.y * 4f);
                h = h * 31 + Mathf.RoundToInt(e.Position.z * 4f);
            }
            return h;
        }
    }

    static void Send(NetworkManager nm, List<Entry> entries, ulong? target)
    {
        using (var w = new FastBufferWriter(1024, Allocator.Temp, MaxMessageBytes))
        {
            w.WriteValueSafe((ushort)entries.Count);
            foreach (Entry e in entries)
            {
                w.WriteValueSafe(e.QuestId);
                w.WriteValueSafe(e.Key);
                w.WriteValueSafe(e.ObjectName);
                w.WriteValueSafe(e.Zone);
                w.WriteValueSafe(e.Type);
                w.WriteValueSafe(e.Position.x); w.WriteValueSafe(e.Position.y); w.WriteValueSafe(e.Position.z);
                w.WriteValueSafe(e.Rotation.x); w.WriteValueSafe(e.Rotation.y); w.WriteValueSafe(e.Rotation.z); w.WriteValueSafe(e.Rotation.w);
            }
            CustomMessagingManager cmm = nm.CustomMessagingManager;
            if (target.HasValue)
            {
                if (target.Value != NetworkManager.ServerClientId)
                    cmm.SendNamedMessage(StateMessage, target.Value, w, NetworkDelivery.ReliableFragmentedSequenced);
            }
            else
                foreach (ulong id in nm.ConnectedClientsIds)
                    if (id != NetworkManager.ServerClientId)
                        cmm.SendNamedMessage(StateMessage, id, w, NetworkDelivery.ReliableFragmentedSequenced);
        }
        if (Verbose) Debug.Log($"{LogTag} Objets de quête envoyés : {entries.Count}{(target.HasValue ? " à " + NetSession.NameOf(target.Value) : "")}.");
    }

    static void OnHello(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || !nm.IsServer || !SceneNames.IsGameActive || QuestManager.Instance == null) return;   // the client asks again
        Send(nm, Capture(), sender);
    }

    /// <summary>Host: the live shared object <paramref name="key"/> of quest <paramref name="questId"/>, or null.</summary>
    static QuestObject FindLive(string questId, int key)
    {
        ActiveQuest aq = QuestManager.Instance != null ? QuestManager.Instance.GetActiveQuestPublic(questId) : null;
        if (!SharedQuest(aq)) return null;
        foreach (GameObject go in aq.spawnedObjects)
        {
            if (go == null || go.GetInstanceID() != key) continue;
            QuestObject qo = go.GetComponent<QuestObject>();
            return IsShared(qo) && !qo.isCollected ? qo : null;
        }
        return null;
    }

    /// <summary>
    /// Host: « quest.take » (quest id, host key): a client picks up, explores, digs or uses the host's object. Runs the
    /// solo code of the object as that client; the client puts a picked item in its own bag at the answer.
    /// </summary>
    static void HostTake(RequestActor actor, RequestArgs args, RequestReply reply)
    {
        if (QuestManager.Instance == null) { reply.Refuse("Le monde de l'hôte n'est pas encore prêt : réessaie dans un instant."); return; }
        QuestObject qo = FindLive(args.Str(0), args.Int(0));
        if (qo == null) { reply.Refuse("Quelqu'un d'autre s'en est déjà chargé.", NotificationType.Info); return; }
        float reach = qo.objectType == QuestObjectType.Marker ? MarkerReach : ItemReach;
        if (!actor.Within(qo.transform.position, reach)) { reply.Refuse("Vous êtes trop loin."); return; }
        // Progress reported by a client before this lot (journal only): the host's count catches up first.
        ActiveQuest aq = QuestManager.Instance.GetActiveQuestPublic(qo.questId);
        JournalQuest jq = QuestJournal.Instance != null ? QuestJournal.Instance.GetQuest(qo.questId) : null;
        if (aq != null && jq != null && jq.currentProgress > aq.currentProgress) aq.currentProgress = jq.currentProgress;
        using (QuestNetSync.ActingFor(actor.ClientId)) qo.NetInteractOnHost();
        dirty = true;
        reply.Done();
        if (Verbose) Debug.Log($"{LogTag} {actor.Name} : {qo.objectType} « {qo.objectName} » ({qo.questId}) pris chez l'hôte.");
    }

    // ───────────────────────── Client ─────────────────────────

    static void ClientTick(NetworkManager nm)
    {
        if (!received)
        {
            if (Time.unscaledTime - inGameSince < SettleSeconds || Time.unscaledTime < nextHello) return;
            nextHello = Time.unscaledTime + RetrySeconds;
            using (var w = new FastBufferWriter(8, Allocator.Temp))
            {
                w.WriteValueSafe((byte)1);
                nm.CustomMessagingManager.SendNamedMessage(HelloMessage, NetworkManager.ServerClientId, w);
            }
            return;
        }
        if (!reconcileNow && Time.unscaledTime < nextReconcile) return;
        reconcileNow = false;
        nextReconcile = Time.unscaledTime + ReconcileSeconds;
        Reconcile();
    }

    static void OnState(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || nm.IsServer) return;
        reader.ReadValueSafe(out ushort count);
        var entries = new List<Entry>(count);
        for (int i = 0; i < count; i++)
        {
            var e = new Entry();
            reader.ReadValueSafe(out e.QuestId);
            reader.ReadValueSafe(out e.Key);
            reader.ReadValueSafe(out e.ObjectName);
            reader.ReadValueSafe(out e.Zone);
            reader.ReadValueSafe(out e.Type);
            reader.ReadValueSafe(out float px); reader.ReadValueSafe(out float py); reader.ReadValueSafe(out float pz);
            reader.ReadValueSafe(out float rx); reader.ReadValueSafe(out float ry); reader.ReadValueSafe(out float rz); reader.ReadValueSafe(out float rw);
            e.Position = new Vector3(px, py, pz);
            e.Rotation = new Quaternion(rx, ry, rz, rw);
            entries.Add(e);
        }
        if (!SceneNames.IsGameActive || QuestManager.Instance == null) return;   // too early: the hello asks again
        state.Clear();
        state.AddRange(entries);
        received = true;
        reconcileNow = true;
        if (Verbose) Debug.Log($"{LogTag} Objets de quête de l'hôte reçus : {count}.");
    }

    /// <summary>Client: the local quests get exactly the host's objects (stand-ins removed, missing ones built, gone ones removed).</summary>
    static void Reconcile()
    {
        QuestManager qm = QuestManager.Instance;
        if (qm == null) return;
        var keys = new HashSet<int>();
        foreach (Entry e in state) keys.Add(e.Key);
        taken.RemoveWhere(k => !keys.Contains(k));
        bool changed = false;

        // Gone from the host's world (picked up, explored, quest over): gone here too. A copy gone here while the host
        // still has it (an exploration it refused) is built again below.
        foreach (int key in new List<int>(mirrors.Keys))
        {
            QuestObject m = mirrors[key];
            if (m != null && keys.Contains(key)) continue;
            if (m != null) { Remove(qm, m); changed = true; }
            mirrors.Remove(key);
        }

        // The local stand-ins' own objects (placed at random by this machine): never used, the host's replace them.
        foreach (ActiveQuest aq in qm.activeQuests)
        {
            if (!SharedQuest(aq)) continue;
            for (int i = aq.spawnedObjects.Count - 1; i >= 0; i--)
            {
                GameObject go = aq.spawnedObjects[i];
                if (go == null) { aq.spawnedObjects.RemoveAt(i); continue; }
                if (go.GetComponent<NetQuestObjectMirror>() != null || !IsShared(go.GetComponent<QuestObject>())) continue;
                aq.spawnedObjects.RemoveAt(i);
                Object.Destroy(go);
                changed = true;
            }
        }

        // The host's objects not built here yet.
        foreach (Entry e in state)
        {
            if (taken.Contains(e.Key)) continue;
            if (mirrors.TryGetValue(e.Key, out QuestObject m) && m != null)
            {
                if ((m.transform.position - e.Position).sqrMagnitude > 0.25f) m.transform.position = e.Position;
                continue;
            }
            ActiveQuest aq = qm.GetActiveQuestPublic(e.QuestId);
            GameObject prefab = PrefabFor(qm, (QuestObjectType)e.Type);
            if (!SharedQuest(aq) || prefab == null) continue;   // the quest is not rebuilt here yet: next check
            GameObject go = Object.Instantiate(prefab, e.Position, e.Rotation);
            go.AddComponent<NetQuestObjectMirror>().HostKey = e.Key;
            QuestManagerHelper.ConfigureQuestObject(go, aq, e.ObjectName, (QuestObjectType)e.Type);
            mirrors[e.Key] = go.GetComponent<QuestObject>();
            if (zoned.Add(e.QuestId))
            {
                QuestZone zone = !string.IsNullOrEmpty(e.Zone) ? QuestZone.FindById(e.Zone) : null;
                if (zone == null) zone = QuestManagerHelper.FindClosestZoneTo(e.Position);
                if (zone != null) aq.SetTargetZone(zone);
            }
            changed = true;
        }
        if (changed && QuestMarkerSystem.Instance != null) QuestMarkerSystem.Instance.RefreshMarkers();
    }

    static GameObject PrefabFor(QuestManager qm, QuestObjectType type)
    {
        switch (type)
        {
            case QuestObjectType.Item: return qm.itemPrefab;
            case QuestObjectType.Marker: return qm.markerPrefab;
            case QuestObjectType.InteractableObject: return qm.terminalPrefab;
            default: return null;
        }
    }

    static void Remove(QuestManager qm, QuestObject m)
    {
        ActiveQuest aq = qm.GetActiveQuestPublic(m.questId);
        if (aq != null) aq.spawnedObjects.Remove(m.gameObject);
        Object.Destroy(m.gameObject);
    }

    /// <summary>
    /// Client, first line of the object's pick-up / use / exploration (QuestObject): true when it is the host's object
    /// and the request went to the host (the caller stops; an exploration still plays its local effect). Solo, host, a
    /// quest NPC, an object not mirrored: false, the solo code runs.
    /// </summary>
    public static bool ClientTake(QuestObject qo)
    {
        if (qo == null || !NetSession.IsClientOnly || !IsShared(qo)) return false;
        NetQuestObjectMirror tag = qo.GetComponent<NetQuestObjectMirror>();
        if (tag == null || !WorldRequests.Routes(PlayerRegistry.LocalIdentity)) return false;
        int key = tag.HostKey;
        if (taken.Contains(key)) return true;   // already asked
        taken.Add(key);
        QuestObjectType type = qo.objectType;
        bool treasure = qo.isTreasure;
        string questId = qo.questId, objectName = qo.objectName;
        if (type != QuestObjectType.Marker) qo.isCollected = true;   // no second E while the host answers
        WorldRequests.Send(TakeRequest, new RequestArgs().S(questId).I(key), reply =>
        {
            reconcileNow = true;
            if (!reply.Ok)
            {
                taken.Remove(key);   // still the host's: shown again at the next check if this one went
                if (qo != null && type != QuestObjectType.Marker) qo.isCollected = false;
                WorldRequests.Show(reply);
                return;
            }
            if (type == QuestObjectType.Item)
            {
                PlayerInventory inventory = PlayerRegistry.LocalInventory;
                if (inventory != null) inventory.AddItem(objectName, 1, questId);
                AdventureJournalExtensions.LogItemCollected(objectName);
                if (qo != null) Object.Destroy(qo.gameObject);
            }
            if (treasure && NotificationManager.Instance != null)
                NotificationManager.Instance.ShowSuccess($"Trésor déterré : {TextFormatter.FormatName(objectName)}");
            WorldRequests.Show(reply);
        });
        if (Verbose) Debug.Log($"{LogTag} {type} « {objectName} » demandé à l'hôte ({questId}).");
        return true;
    }
}

/// <summary>A client's copy of a host's quest object (<see cref="NetQuestObjects"/>): the host's key.</summary>
public class NetQuestObjectMirror : MonoBehaviour
{
    public int HostKey;
}

/// <summary>Per-frame driver of <see cref="NetQuestObjects"/> and <see cref="NetNpcHosting"/> (persistent, hidden).</summary>
public class NetQuestObjectsDriver : MonoBehaviour
{
    void Update()
    {
        NetQuestObjects.Tick();
        NetNpcHosting.Tick();
    }
}
