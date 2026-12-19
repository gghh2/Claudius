using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// The same bird flocks and pterosaur groups on every machine (lot mp_ancres, ETUDE_MULTIJOUEUR step 0.6).
/// Choice: the host is the authority at the flock level, the wings stay local.
///   - The flocks themselves (species, size, home, perched or flying) come from the host: a client asks once it
///     has its <see cref="FlyerManager"/> (« hello », repeated every <see cref="HelloRetry"/> s until answered) and
///     rebuilds its flocks from the host's list (<see cref="FlyerManager.NetRebuild"/>).
///   - What moves a flock as a whole is decided on the host and sent at once: a scatter (a player, the clients'
///     avatars included, a predator, an alarm: <see cref="HostScatter"/>) and a relocation around the players
///     (<see cref="HostRelocate"/>). A client runs neither threats nor relocations.
///   - Each bird's flight (boids near the camera, path following far away) stays computed on each machine: the
///     same flock at the same place doing the same thing, the wing beats not to the frame. Sending every bird
///     (hundreds, 10 Hz) would cost far more for a decor; a shared deterministic draw would drift at once (frame
///     times differ, threats differ per machine).
/// NGO named messages (no network prefab), like <see cref="NetWorldTime"/>. Solo: nothing runs.
/// </summary>
public static class NetFlyerSync
{
    const string HelloMessage = "claudius.flyers.hello";
    const string SnapshotMessage = "claudius.flyers.snapshot";
    const string ScatterMessage = "claudius.flyers.scatter";
    const string RelocateMessage = "claudius.flyers.relocate";
    const float HelloRetry = 5f;
    const string LogTag = "[NET][VOLANTS]";

    static CustomMessagingManager registered;
    static GameObject driver;
    static bool received;
    static float nextHello;

    static bool Verbose => GlobalDebugManager.IsDebugEnabled(DebugSystem.Fauna);

    /// <summary>This machine is a network client: its flocks follow the host's.</summary>
    public static bool ClientFollowsHost => NetSession.IsClientOnly;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        registered = null;
        driver = null;
        received = false;
        nextHello = 0f;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Install()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        if (driver != null) return;
        driver = new GameObject("NetFlyerSync");
        driver.hideFlags = HideFlags.HideInHierarchy;
        Object.DontDestroyOnLoad(driver);
        driver.AddComponent<NetFlyerSyncDriver>();
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode != LoadSceneMode.Single) return;
        received = false;   // a client asks again in each game scene
        nextHello = 0f;
    }

    /// <summary>Called every frame by <see cref="NetFlyerSyncDriver"/>.</summary>
    internal static void Tick()
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null) { registered = null; return; }
        if (registered != nm.CustomMessagingManager)
        {
            registered = nm.CustomMessagingManager;
            registered.RegisterNamedMessageHandler(HelloMessage, OnHello);
            registered.RegisterNamedMessageHandler(SnapshotMessage, OnSnapshot);
            registered.RegisterNamedMessageHandler(ScatterMessage, OnScatter);
            registered.RegisterNamedMessageHandler(RelocateMessage, OnRelocate);
        }
        if (nm.IsServer || received || !SceneNames.IsGameActive || Time.unscaledTime < nextHello) return;
        FlyerManager m = FlyerManager.Instance;
        if (m == null || !m.IsReady) return;
        nextHello = Time.unscaledTime + HelloRetry;
        using (var w = new FastBufferWriter(8, Allocator.Temp))
        {
            w.WriteValueSafe((byte)1);
            nm.CustomMessagingManager.SendNamedMessage(HelloMessage, NetworkManager.ServerClientId, w);
        }
    }

    // ═════════════════════════ Host ═════════════════════════

    /// <summary>Host: a flock was scattered from <paramref name="from"/>; the clients scatter theirs. Solo: nothing.</summary>
    public static void HostScatter(int flock, Vector3 from)
    {
        if (!NetSession.IsHost || flock < 0) return;
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || nm.ConnectedClientsIds.Count < 2) return;
        using (var w = new FastBufferWriter(24, Allocator.Temp))
        {
            w.WriteValueSafe((ushort)flock);
            w.WriteValueSafe(from);
            SendToClients(nm, ScatterMessage, w, NetworkDelivery.ReliableSequenced);
        }
    }

    /// <summary>Host: a flock got a new home; the clients move theirs. Solo: nothing.</summary>
    public static void HostRelocate(int flock, Vector3 home)
    {
        if (!NetSession.IsHost || flock < 0) return;
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || nm.ConnectedClientsIds.Count < 2) return;
        using (var w = new FastBufferWriter(24, Allocator.Temp))
        {
            w.WriteValueSafe((ushort)flock);
            w.WriteValueSafe(home);
            SendToClients(nm, RelocateMessage, w, NetworkDelivery.ReliableSequenced);
        }
    }

    static void SendToClients(NetworkManager nm, string message, FastBufferWriter w, NetworkDelivery delivery)
    {
        foreach (ulong id in nm.ConnectedClientsIds)
            if (id != NetworkManager.ServerClientId) nm.CustomMessagingManager.SendNamedMessage(message, id, w, delivery);
    }

    /// <summary>A client has its flyers: it gets the host's flocks.</summary>
    static void OnHello(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = NetWorldTime.Manager;
        FlyerManager m = FlyerManager.Instance;
        if (nm == null || !nm.IsServer || m == null || !m.IsReady) return;
        var flocks = new List<FlyerManager.NetFlock>();
        m.NetCapture(flocks);
        using (var w = new FastBufferWriter(64 + flocks.Count * 48, Allocator.Temp, 65536))
        {
            w.WriteValueSafe((ushort)flocks.Count);
            foreach (FlyerManager.NetFlock f in flocks)
            {
                w.WriteValueSafe(f.Species, true);
                w.WriteValueSafe((ushort)f.Size);
                w.WriteValueSafe(f.Home);
                w.WriteValueSafe(f.Perched);
            }
            nm.CustomMessagingManager.SendNamedMessage(SnapshotMessage, sender, w, NetworkDelivery.ReliableFragmentedSequenced);
        }
        if (Verbose) Debug.Log($"{LogTag} {flocks.Count} vols envoyés à {NetSession.NameOf(sender)}.");
    }

    // ═════════════════════════ Client ═════════════════════════

    static void OnSnapshot(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || nm.IsServer) return;
        reader.ReadValueSafe(out ushort count);
        var flocks = new List<FlyerManager.NetFlock>(count);
        for (int i = 0; i < count; i++)
        {
            var f = new FlyerManager.NetFlock();
            reader.ReadValueSafe(out f.Species, true);
            reader.ReadValueSafe(out ushort size);
            f.Size = size;
            reader.ReadValueSafe(out f.Home);
            reader.ReadValueSafe(out f.Perched);
            flocks.Add(f);
        }
        FlyerManager m = FlyerManager.Instance;
        if (m == null || !m.IsReady || !SceneNames.IsGameActive) return;   // asked again later (hello)
        m.NetRebuild(flocks);
        received = true;
        if (Verbose) Debug.Log($"{LogTag} {flocks.Count} vols reçus de l'hôte.");
    }

    static void OnScatter(ulong sender, FastBufferReader reader)
    {
        reader.ReadValueSafe(out ushort flock);
        reader.ReadValueSafe(out Vector3 from);
        FlyerManager m = FlyerManager.Instance;
        if (!received || m == null || !m.IsReady) return;
        m.NetScatter(flock, from);
    }

    static void OnRelocate(ulong sender, FastBufferReader reader)
    {
        reader.ReadValueSafe(out ushort flock);
        reader.ReadValueSafe(out Vector3 home);
        FlyerManager m = FlyerManager.Instance;
        if (!received || m == null || !m.IsReady) return;
        m.NetRelocate(flock, home);
    }
}

/// <summary>Per-frame driver of <see cref="NetFlyerSync"/> (persistent, hidden).</summary>
public class NetFlyerSyncDriver : MonoBehaviour
{
    void Update() => NetFlyerSync.Tick();
}
