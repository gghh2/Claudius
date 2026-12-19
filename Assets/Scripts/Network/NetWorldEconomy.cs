using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// What the hamlets have and think, the same on every machine (lot mp_requetes_1): the host's hamlet stores
/// (<see cref="HamletStores"/>), shop shelves, merchants' cargo and hamlet cash boxes (<see cref="ShopStockSaveData"/>),
/// reputation (<see cref="ReputationSaveData"/>) and wounded villagers (<see cref="NPCInjuries"/>), mirrored to the
/// clients. One state, the save's own capture classes, JSON + gzip, NGO named messages:
///   - host: checks every <see cref="CheckSeconds"/> whether the state changed (or <see cref="MarkDirty"/>: a request
///     was applied), and sends it to every client when it did, and every <see cref="RefreshSeconds"/> anyway;
///   - client: asks once in the game scene (« hello », again until a state came), then replaces its own copy with each
///     state received (<see cref="Applying"/> meanwhile: no request is sent back for it). The reputation's tier changes
///     are announced like on the host.
/// The client's own changes of these states go to the host as requests (<see cref="WorldRequests"/>); local drift (its
/// keeper's fire, a shelf restocked on sight) is overwritten by the next state. Solo: nothing here runs.
/// </summary>
public static class NetWorldEconomy
{
    const string StateMessage = "claudius.econ.state";
    const string HelloMessage = "claudius.econ.hello";
    const string LogTag = "[NET][ECO]";
    /// <summary>Seconds between two checks of the host's state.</summary>
    const float CheckSeconds = 1f;
    /// <summary>Seconds after which the state is sent again even unchanged (a client's local drift is undone).</summary>
    const float RefreshSeconds = 20f;
    /// <summary>Seconds in the game scene before the client asks (managers settled), and between two asks.</summary>
    const float SettleSeconds = 2f, RetrySeconds = 5f;

    [Serializable]
    public class State
    {
        public HamletStoresSaveData stores;
        public ShopStockSaveData shops;
        public ReputationSaveData reputation;
        public List<NPCInjury> injuries = new List<NPCInjury>();
    }

    static float nextCheck, lastSent, inGameSince = -1f, nextHello;
    static int sentHash;
    static bool dirty, received;
    static CustomMessagingManager registered;

    /// <summary>The client is replacing its copy with the host's: changes made meanwhile are the host's, not requests.</summary>
    public static bool Applying { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        nextCheck = lastSent = nextHello = 0f;
        inGameSince = -1f;
        sentHash = 0;
        dirty = received = Applying = false;
        registered = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Subscribe()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode != LoadSceneMode.Single) return;
        received = false;   // each game scene asks again
        inGameSince = -1f;
        sentHash = 0;
    }

    /// <summary>Host: a request changed the world, send the state at the next check.</summary>
    public static void MarkDirty() => dirty = true;

    static bool Verbose => NetWorldRequests.Verbose;

    /// <summary>Called every frame by <see cref="NetWorldRequestsDriver"/>.</summary>
    internal static void Tick()
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null) { registered = null; return; }
        if (registered != nm.CustomMessagingManager)
        {
            registered = nm.CustomMessagingManager;
            registered.RegisterNamedMessageHandler(StateMessage, OnState);
            registered.RegisterNamedMessageHandler(HelloMessage, OnHello);
        }
        if (!SceneNames.IsGameActive || HamletStoresKeeper.Instance == null) { inGameSince = -1f; return; }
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
        string json = Capture();
        int hash = json.GetHashCode();
        if (!dirty && hash == sentHash && Time.unscaledTime - lastSent < RefreshSeconds) return;
        dirty = false;
        Send(nm, json, null);
        sentHash = hash;
        lastSent = Time.unscaledTime;
    }

    static string Capture()
    {
        var state = new State
        {
            stores = HamletStoresSaveData.Capture() ?? new HamletStoresSaveData(),
            shops = ShopStockSaveData.Capture(),
            reputation = ReputationSaveData.Capture(),
            injuries = NPCInjuries.Capture()
        };
        return JsonUtility.ToJson(state);
    }

    static void Send(NetworkManager nm, string json, ulong? target)
    {
        byte[] bytes = Zip(json);
        using (var w = new FastBufferWriter(bytes.Length + 16, Allocator.Temp))
        {
            w.WriteValueSafe(bytes);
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
        if (Verbose) Debug.Log($"{LogTag} Réserves, boutiques, réputation envoyées ({bytes.Length} o){(target.HasValue ? " à " + NetSession.NameOf(target.Value) : "")}.");
    }

    static void OnHello(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || !nm.IsServer || !SceneNames.IsGameActive || HamletStoresKeeper.Instance == null) return;   // the client asks again
        Send(nm, Capture(), sender);
    }

    // ───────────────────────── Client ─────────────────────────

    static void ClientTick(NetworkManager nm)
    {
        if (received || Time.unscaledTime - inGameSince < SettleSeconds || Time.unscaledTime < nextHello) return;
        nextHello = Time.unscaledTime + RetrySeconds;
        using (var w = new FastBufferWriter(8, Allocator.Temp))
        {
            w.WriteValueSafe((byte)1);
            nm.CustomMessagingManager.SendNamedMessage(HelloMessage, NetworkManager.ServerClientId, w);
        }
    }

    static void OnState(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || nm.IsServer) return;
        reader.ReadValueSafe(out byte[] bytes);
        if (!SceneNames.IsGameActive || HamletStoresKeeper.Instance == null) return;   // too early: the hello asks again
        State state;
        try { state = JsonUtility.FromJson<State>(Unzip(bytes)); }
        catch (Exception e) { Debug.LogWarning($"{LogTag} État illisible : {e.Message}"); return; }
        if (state == null) return;
        Apply(state, announce: received);   // the first state of a scene: no toast for every hamlet already known
        received = true;
    }

    static void Apply(State state, bool announce)
    {
        var tiersBefore = new Dictionary<string, ReputationTier>();
        foreach (string id in HamletReputation.ScoredHamlets()) tiersBefore[id] = HamletReputation.TierOf(id);

        Applying = true;
        try
        {
            if (state.stores != null) HamletStoresSaveData.Apply(state.stores);
            if (state.shops != null) ShopStockSaveData.Apply(state.shops);
            if (state.reputation != null) ReputationSaveData.Apply(state.reputation);
            NPCInjuries.Restore(state.injuries);
        }
        finally { Applying = false; }

        if (announce) AnnounceTiers(tiersBefore);
        WorldRequests.RaiseWorldChanged();
        if (Verbose) Debug.Log($"{LogTag} État du monde reçu de l'hôte (réserves, boutiques, réputation, blessés).");
    }

    /// <summary>A tier changed by the host's state: the same toast as on the host (<see cref="HamletReputation"/>).</summary>
    static void AnnounceTiers(Dictionary<string, ReputationTier> before)
    {
        if (NotificationManager.Instance == null) return;
        foreach (string id in HamletReputation.ScoredHamlets())
        {
            ReputationTier now = HamletReputation.TierOf(id);
            ReputationTier was = before.TryGetValue(id, out ReputationTier t) ? t : ReputationTier.Neutral;
            if (now == was) continue;
            string text = $"À « {HamletLabel.Of(id)} », {HamletReputation.PlayerFacingLabel(now)}.";
            if (now >= ReputationTier.Liked) NotificationManager.Instance.ShowSuccess(text);
            else NotificationManager.Instance.ShowInfo(text);
        }
    }

    // ───────────────────────── Payload ─────────────────────────

    static byte[] Zip(string text)
    {
        byte[] raw = Encoding.UTF8.GetBytes(text);
        using (var output = new MemoryStream())
        {
            using (var gz = new GZipStream(output, System.IO.Compression.CompressionLevel.Optimal, true))
                gz.Write(raw, 0, raw.Length);
            return output.ToArray();
        }
    }

    static string Unzip(byte[] data)
    {
        using (var input = new MemoryStream(data))
        using (var gz = new GZipStream(input, CompressionMode.Decompress))
        using (var reader = new StreamReader(gz, Encoding.UTF8))
            return reader.ReadToEnd();
    }
}
