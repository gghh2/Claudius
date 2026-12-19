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
/// The things of the world a player picks, drops or works, the same on every machine (lot mp_requetes_2, next to
/// <see cref="NetWorldEconomy"/>): the gather nodes emptied (<see cref="GatherNodes"/>), the fish stocks
/// (<see cref="FishStocks"/>), what lies on the ground (<see cref="GroundItem"/>), the lore notes still in the world
/// (<see cref="LoreNote"/>, with the host's draw of their content), the arrows and spears at rest
/// (<see cref="WeaponProjectile"/>), the players' campfires (<see cref="PlayerCampfires"/>) and the woodcutting
/// (<see cref="LumberWorld"/>: trees down, billets). One state, JSON + gzip, NGO named messages:
///   - host: checks every <see cref="CheckSeconds"/> whether the state changed (or <see cref="MarkDirty"/>: a request
///     was applied), sends it to every client when it did, and every <see cref="RefreshSeconds"/> anyway; the fish
///     stocks (they grow back every minute) ride along but do not make a state « changed » by themselves;
///   - client: asks once in the game scene (« hello », again until a state came), then replaces its copies
///     (<see cref="Applying"/> meanwhile: nothing it changes is sent back as a request).
/// The host also gives back what a client gone held: its borrowed tools, the billet on its shoulder.
/// A client's own changes of these things are requests (<see cref="WorldRequests"/>). Solo: nothing here runs.
/// </summary>
public static class NetWorldObjects
{
    const string StateMessage = "claudius.objects.state";
    const string HelloMessage = "claudius.objects.hello";
    const string LogTag = "[NET][OBJ]";
    const float CheckSeconds = 0.5f;
    const float RefreshSeconds = 20f;
    const float SettleSeconds = 2f, RetrySeconds = 5f;
    const float GoneCheckSeconds = 2f;

    [Serializable]
    public class State
    {
        public GatherNodesSaveData gather;
        public List<GroundItem.NetEntry> ground = new List<GroundItem.NetEntry>();
        public List<LoreNote.NetEntry> notes = new List<LoreNote.NetEntry>();
        public List<WeaponProjectile.NetEntry> projectiles = new List<WeaponProjectile.NetEntry>();
        public PlayerFiresSaveData fires;
        public LumberNetState lumber;
        public bool hasLumber;
        /// <summary>Not counted in the « changed » check (see the class summary).</summary>
        public FishStocksSaveData fish;
    }

    static float nextCheck, lastSent, inGameSince = -1f, nextHello, nextGoneCheck;
    static int sentHash;
    static bool dirty, received;
    static CustomMessagingManager registered;
    static GameObject driver;
    static readonly List<ulong> connected = new List<ulong>();

    /// <summary>The client is replacing its copies with the host's: changes made meanwhile are the host's, not requests.</summary>
    public static bool Applying { get; private set; }

    static bool Verbose => NetWorldRequests.Verbose;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        nextCheck = lastSent = nextHello = nextGoneCheck = 0f;
        inGameSince = -1f;
        sentHash = 0;
        dirty = received = Applying = false;
        registered = null;
        driver = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Install()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        if (driver != null) return;
        driver = new GameObject("NetWorldObjects");
        driver.hideFlags = HideFlags.HideInHierarchy;
        UnityEngine.Object.DontDestroyOnLoad(driver);
        driver.AddComponent<NetWorldObjectsDriver>();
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
        if (!SceneNames.IsGameActive || PlayerRegistry.Local == null) { inGameSince = -1f; return; }
        if (inGameSince < 0f) inGameSince = Time.unscaledTime;

        if (nm.IsServer) HostTick(nm);
        else ClientTick(nm);
    }

    // ───────────────────────── Host ─────────────────────────

    static void HostTick(NetworkManager nm)
    {
        float now = Time.unscaledTime;
        if (now >= nextGoneCheck)
        {
            nextGoneCheck = now + GoneCheckSeconds;
            connected.Clear();
            foreach (ulong id in nm.ConnectedClientsIds) connected.Add(id);
            PlayerBorrowedTool.NetReleaseGone(connected);
            LumberWorld.NetDropGoneCarriers(connected);
        }
        if (now < nextCheck) return;
        nextCheck = now + CheckSeconds;
        if (nm.ConnectedClientsIds.Count < 2) return;
        State state = Capture();
        string json = JsonUtility.ToJson(state);   // fish not in yet: their regrowth alone is no change
        int hash = json.GetHashCode();
        if (!dirty && hash == sentHash && now - lastSent < RefreshSeconds) return;
        dirty = false;
        state.fish = FishStocks.Capture();
        Send(nm, JsonUtility.ToJson(state), null);
        sentHash = hash;
        lastSent = now;
    }

    static State Capture()
    {
        LumberNetState lumber = LumberWorld.NetCapture();
        return new State
        {
            gather = GatherNodes.Capture(),
            ground = GroundItem.NetCapture(),
            notes = LoreNote.NetCapture(),
            projectiles = WeaponProjectile.NetCapture(),
            fires = PlayerCampfires.Capture(),
            lumber = lumber,
            hasLumber = lumber != null,
        };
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
        if (Verbose) Debug.Log($"{LogTag} Objets du monde envoyés ({bytes.Length} o){(target.HasValue ? " à " + NetSession.NameOf(target.Value) : "")}.");
    }

    static void OnHello(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || !nm.IsServer || !SceneNames.IsGameActive || PlayerRegistry.Local == null) return;   // the client asks again
        State state = Capture();
        state.fish = FishStocks.Capture();
        Send(nm, JsonUtility.ToJson(state), sender);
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
        if (!SceneNames.IsGameActive || PlayerRegistry.Local == null) return;   // too early: the hello asks again
        State state;
        try { state = JsonUtility.FromJson<State>(Unzip(bytes)); }
        catch (Exception e) { Debug.LogWarning($"{LogTag} État illisible : {e.Message}"); return; }
        if (state == null) return;
        Apply(state, nm.LocalClientId);
        received = true;
    }

    static void Apply(State state, ulong localClientId)
    {
        Applying = true;
        try
        {
            Run("cueillette", () => GatherNodes.Apply(state.gather ?? new GatherNodesSaveData()));
            if (state.fish != null) Run("poissons", () => FishStocks.Apply(state.fish));
            Run("sol", () => GroundItem.NetApply(state.ground));
            Run("notes", () => LoreNote.NetApply(state.notes));
            Run("projectiles", () => WeaponProjectile.NetApply(state.projectiles));
            Run("feux", () => PlayerCampfires.NetApply(state.fires));
            if (state.hasLumber) Run("bois", () => LumberWorld.NetApply(state.lumber, localClientId));
        }
        finally { Applying = false; }
        WorldRequests.RaiseWorldChanged();
        if (Verbose) Debug.Log($"{LogTag} Objets du monde reçus de l'hôte.");
    }

    /// <summary>One part failing (a system missing in this scene) does not stop the others.</summary>
    static void Run(string part, Action apply)
    {
        try { apply(); }
        catch (Exception e) { Debug.LogWarning($"{LogTag} {part} : {e.Message}"); }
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

/// <summary>Per-frame driver of <see cref="NetWorldObjects"/> (persistent, hidden).</summary>
public class NetWorldObjectsDriver : MonoBehaviour
{
    void Update() => NetWorldObjects.Tick();
}
