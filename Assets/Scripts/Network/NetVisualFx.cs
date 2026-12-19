using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// What a client sees and hears like the host, display only (lot mp_visuel). Named messages, no NetworkObject:
///   - host → clients (transient, to the clients in the game scene, filtered by distance to their avatar):
///     an NPC's speech bubble (the host's text as is, <see cref="SpeechBubbles.Shown"/>: no AI on a client), a raid's
///     toast (<see cref="ShareToast"/>), a hamlet alarm's shout or pot (<see cref="ShareSound"/>), a lightning strike
///     (<see cref="ShareLightning"/>);
///   - a player's own state and events, from its machine to the host then the others (« player » message): a bubble
///     over the player (« Ça tombe ! »), a wound (blood on the avatar), the fishing bobber
///     (<see cref="PlayerFishingAction.NetBobber"/>), the death bag (<see cref="DeathBag.Current"/>). The host keeps the
///     last bobber and bag of each player and gives them to a client that arrives (« hello »);
///   - each other player's avatar gets <see cref="NetAvatarFx"/>: footsteps, a body that cannot be walked through,
///     the bobber and its line, the blood of a wound.
/// Solo: <see cref="NetSession.IsActive"/> is false, nothing runs and every Share* returns at once.
/// </summary>
public static class NetVisualFx
{
    const string HostMessage = "claudius.fx.host";
    const string PlayerMessage = "claudius.fx.player";
    const string HelloMessage = "claudius.fx.hello";
    const string LogTag = "[NET][FX]";

    /// <summary>Resources folder of the hamlet alarm's sounds (HamletAlarm).</summary>
    public const string AlarmSoundFolder = "Sounds/HamletAlarm";

    const byte EvNpcBubble = 1, EvToast = 2, EvSound = 3, EvLightning = 4;
    const byte EvBubble = 1, EvHurt = 2, EvBobber = 3, EvBag = 4;

    const int MaxLine = 400;
    const float BubbleSendDistance = SpeechBubbles.HideDistance + 20f;
    const float OwnerPollInterval = 0.2f, AvatarScanInterval = 0.5f;

    static CustomMessagingManager registered;
    static GameObject driver;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        registered = null;
        driver = null;
        ResetScene();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Install()
    {
        if (driver != null) return;
        driver = new GameObject("NetVisualFx");
        driver.hideFlags = HideFlags.HideInHierarchy;
        Object.DontDestroyOnLoad(driver);
        driver.AddComponent<NetVisualFxDriver>();
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        SpeechBubbles.Shown -= OnBubbleShown;
        SpeechBubbles.Shown += OnBubbleShown;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Single) ResetScene();
    }

    static void ResetScene()
    {
        ready.Clear();
        bobbers.Clear();
        bags.Clear();
        bagViews.Clear();
        helloSent = false;
        sentBobber = 0;
        sentBag = false;
        nextPoll = nextScan = 0f;
        UnhookVitals();
    }

    internal static void Tick()
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null)
        {
            if (registered != null) { registered = null; ResetScene(); }
            return;
        }
        if (registered != nm.CustomMessagingManager) Register(nm.CustomMessagingManager);
        if (!SceneNames.IsGameActive) return;
        float now = Time.unscaledTime;
        if (!nm.IsServer && !helloSent && PlayerRegistry.Local != null)
        {
            helloSent = true;
            using (var w = new FastBufferWriter(8, Allocator.Temp))
            {
                w.WriteValueSafe((byte)1);
                nm.CustomMessagingManager.SendNamedMessage(HelloMessage, NetworkManager.ServerClientId, w);
            }
        }
        if (now >= nextPoll)
        {
            nextPoll = now + OwnerPollInterval;
            HookVitals();
            PollOwnState(nm);
        }
        if (now >= nextScan)
        {
            nextScan = now + AvatarScanInterval;
            if (nm.IsServer)
            {
                if (ready.Count > 0) ready.RemoveWhere(id => !nm.ConnectedClients.ContainsKey(id));
                ForgetGonePlayers(nm);
            }
            foreach (NetworkAvatar a in NetworkAvatar.All)
                if (a != null && a.IsSpawned && !a.IsOwner && a.GetComponent<NetAvatarFx>() == null) a.gameObject.AddComponent<NetAvatarFx>();
        }
    }

    static void Register(CustomMessagingManager cmm)
    {
        registered = cmm;
        cmm.RegisterNamedMessageHandler(HostMessage, OnHostMessage);
        cmm.RegisterNamedMessageHandler(PlayerMessage, OnPlayerMessage);
        cmm.RegisterNamedMessageHandler(HelloMessage, OnHello);
    }

    // ═════════════════════════ Shared helpers ═════════════════════════

    /// <summary>The avatar of <paramref name="client"/> (null: none spawned yet).</summary>
    public static NetworkAvatar AvatarOf(ulong client)
    {
        foreach (NetworkAvatar a in NetworkAvatar.All)
            if (a != null && a.IsSpawned && a.OwnerClientId == client) return a;
        return null;
    }

    /// <summary>Host: a client's player is in the game (its avatar placed).</summary>
    public static bool HasRemoteListeners
    {
        get
        {
            if (!NetSession.IsHost) return false;
            foreach (NetworkAvatar a in NetworkAvatar.All)
                if (a != null && a.IsSpawned && !a.IsOwner && a.HasState) return true;
            return false;
        }
    }

    /// <summary>Host: a client's player stands within <paramref name="radius"/> of <paramref name="position"/> (NPCChatter).</summary>
    public static bool RemoteListenerNear(Vector3 position, float radius)
    {
        if (!NetSession.IsHost) return false;
        float r2 = radius * radius;
        foreach (NetworkAvatar a in NetworkAvatar.All)
            if (a != null && a.IsSpawned && !a.IsOwner && a.HasState && (a.transform.position - position).sqrMagnitude <= r2) return true;
        return false;
    }

    /// <summary>The client is in the game scene and its avatar (if known) within <paramref name="radius"/> of <paramref name="at"/>.</summary>
    static bool Within(ulong client, Vector3 at, float radius)
    {
        if (radius <= 0f) return true;
        NetworkAvatar a = AvatarOf(client);
        if (a == null || !a.HasState) return true;   // not placed yet: told anyway
        Vector3 d = a.transform.position - at;
        d.y = 0f;
        return d.sqrMagnitude <= radius * radius;
    }

    static FastBufferWriter NewWriter() => new FastBufferWriter(64, Allocator.Temp, 8192);

    static string Clip(string text) => text == null ? "" : text.Length > MaxLine ? text.Substring(0, MaxLine) : text;

    // ═════════════════════════ Host → clients ═════════════════════════

    static readonly HashSet<ulong> ready = new HashSet<ulong>();
    static readonly List<ulong> targets = new List<ulong>();

    /// <summary>The clients in the game scene to tell about something at <paramref name="at"/> (radius 0: all of them).</summary>
    static List<ulong> Targets(Vector3 at, float radius)
    {
        targets.Clear();
        foreach (ulong c in ready) if (Within(c, at, radius)) targets.Add(c);
        return targets;
    }

    static void SendHost(NetworkManager nm, List<ulong> to, FastBufferWriter w, NetworkDelivery delivery)
    {
        if (to.Count == 0) return;
        nm.CustomMessagingManager.SendNamedMessage(HostMessage, to, w, delivery);
    }

    /// <summary>
    /// Host: shows the toast <paramref name="text"/> to the clients' players within <paramref name="radius"/> of
    /// <paramref name="at"/> (null or radius 0: all of them). Not to the host's own player: the caller shows it there.
    /// </summary>
    public static void ShareToast(string text, NotificationType type, Vector3? at, float radius)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || !nm.IsServer || ready.Count == 0 || string.IsNullOrEmpty(text)) return;
        List<ulong> to = Targets(at ?? Vector3.zero, at.HasValue ? radius : 0f);
        if (to.Count == 0) return;
        using (FastBufferWriter w = NewWriter())
        {
            w.WriteValueSafe(EvToast);
            w.WriteValueSafe((byte)type);
            w.WriteValueSafe(Clip(text));
            SendHost(nm, to, w, NetworkDelivery.ReliableFragmentedSequenced);
        }
    }

    /// <summary>Host: the clip <paramref name="clipName"/> of Resources/<paramref name="folder"/> plays at <paramref name="at"/> for the clients near.</summary>
    public static void ShareSound(string folder, string clipName, Vector3 at, float volume, float maxDistance)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || !nm.IsServer || ready.Count == 0 || string.IsNullOrEmpty(clipName)) return;
        List<ulong> to = Targets(at, maxDistance + 10f);
        if (to.Count == 0) return;
        using (FastBufferWriter w = NewWriter())
        {
            w.WriteValueSafe(EvSound);
            w.WriteValueSafe(folder ?? "");
            w.WriteValueSafe(clipName);
            w.WriteValueSafe(at);
            w.WriteValueSafe(volume);
            w.WriteValueSafe(maxDistance);
            SendHost(nm, to, w, NetworkDelivery.Reliable);
        }
    }

    /// <summary>Host: a lightning strike at <paramref name="point"/> (<see cref="LightningFx.StrikeAt"/>) for every client.</summary>
    public static void ShareLightning(Vector3 point, int seed)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || !nm.IsServer || ready.Count == 0) return;
        List<ulong> to = Targets(point, 0f);
        using (FastBufferWriter w = NewWriter())
        {
            w.WriteValueSafe(EvLightning);
            w.WriteValueSafe(point);
            w.WriteValueSafe(seed);
            SendHost(nm, to, w, NetworkDelivery.Reliable);
        }
    }

    /// <summary>Where a strike is drawn around: <paramref name="local"/>, or on the host one of the players at random.</summary>
    public static Vector3 LightningCentre(Vector3 local)
    {
        if (!NetSession.IsHost) return local;
        int n = 1;
        Vector3 pick = local;
        foreach (NetworkAvatar a in NetworkAvatar.All)
        {
            if (a == null || !a.IsSpawned || a.IsOwner || !a.HasState) continue;
            n++;
            if (Random.Range(0, n) == 0) pick = a.transform.position;   // reservoir: each player equally likely
        }
        return pick;
    }

    /// <summary>A bubble asked above a speaker: the host relays its NPCs' lines; each machine relays its own player's.</summary>
    static void OnBubbleShown(Transform speaker, string line, float seconds)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || speaker == null || !SceneNames.IsGameActive) return;
        if (speaker == PlayerRegistry.LocalTransform)
        {
            using (FastBufferWriter w = NewWriter())
            {
                w.WriteValueSafe(EvBubble);
                w.WriteValueSafe(Clip(line));
                w.WriteValueSafe(seconds);
                PublishOwn(nm, w, NetworkDelivery.ReliableFragmentedSequenced);
            }
            return;
        }
        if (!nm.IsServer || ready.Count == 0) return;
        NPC npc = speaker.GetComponent<NPC>();
        ushort id = npc != null ? NetPuppets.HostIdOf(npc) : (ushort)0;
        if (id == 0) return;
        List<ulong> to = Targets(speaker.position, BubbleSendDistance);
        if (to.Count == 0) return;
        using (FastBufferWriter w = NewWriter())
        {
            w.WriteValueSafe(EvNpcBubble);
            w.WriteValueSafe(id);
            w.WriteValueSafe(Clip(line));
            w.WriteValueSafe(seconds);
            SendHost(nm, to, w, NetworkDelivery.ReliableFragmentedSequenced);
        }
    }

    /// <summary>Client: what the host shows.</summary>
    static void OnHostMessage(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || nm.IsServer || sender != NetworkManager.ServerClientId || !SceneNames.IsGameActive) return;
        reader.ReadValueSafe(out byte ev);
        switch (ev)
        {
            case EvNpcBubble:
            {
                reader.ReadValueSafe(out ushort id);
                reader.ReadValueSafe(out string line);
                reader.ReadValueSafe(out float seconds);
                NetPuppetBody body = NetPuppets.ClientBody(id);
                if (body != null) SpeechBubbles.Show(body.transform, line, seconds);
                break;
            }
            case EvToast:
            {
                reader.ReadValueSafe(out byte type);
                reader.ReadValueSafe(out string text);
                if (NotificationManager.Instance != null) NotificationManager.Instance.ShowNotification(text, (NotificationType)type, 6f);
                break;
            }
            case EvSound:
            {
                reader.ReadValueSafe(out string folder);
                reader.ReadValueSafe(out string clipName);
                reader.ReadValueSafe(out Vector3 at);
                reader.ReadValueSafe(out float volume);
                reader.ReadValueSafe(out float maxDistance);
                AudioClip clip = FindClip(folder, clipName);
                if (clip != null) WeaponFx.Play(clip, at, volume, maxDistance);
                break;
            }
            case EvLightning:
            {
                reader.ReadValueSafe(out Vector3 point);
                reader.ReadValueSafe(out int seed);
                LightningFx fx = WeatherSystem.Instance != null ? WeatherSystem.Instance.GetComponent<LightningFx>() : null;
                if (fx != null) fx.StrikeAt(point, seed);
                break;
            }
        }
    }

    static readonly Dictionary<string, AudioClip[]> soundFolders = new Dictionary<string, AudioClip[]>();

    static AudioClip FindClip(string folder, string clipName)
    {
        if (string.IsNullOrEmpty(folder) || string.IsNullOrEmpty(clipName)) return null;
        if (!soundFolders.TryGetValue(folder, out AudioClip[] clips))
        {
            clips = Resources.LoadAll<AudioClip>(folder);
            soundFolders[folder] = clips;
        }
        foreach (AudioClip c in clips) if (c != null && c.name == clipName) return c;
        return null;
    }

    // ═════════════════════════ Players: own state and events ═════════════════════════

    /// <summary>Host: last bobber and bag of each player (the host's own under ServerClientId), for the clients that arrive.</summary>
    sealed class BobberState { public byte State; public Vector3 At; }
    sealed class BagState { public Vector3 At; public float Yaw; }
    static readonly Dictionary<ulong, BobberState> bobbers = new Dictionary<ulong, BobberState>();
    static readonly Dictionary<ulong, BagState> bags = new Dictionary<ulong, BagState>();
    static readonly List<ulong> gone = new List<ulong>();

    /// <summary>Every machine: the other players' bags (look only, nothing to pick up).</summary>
    static readonly Dictionary<ulong, GameObject> bagViews = new Dictionary<ulong, GameObject>();

    static bool helloSent;
    static float nextPoll, nextScan;
    static byte sentBobber;
    static Vector3 sentBobberAt;
    static bool sentBag;
    static Vector3 sentBagAt;
    static PlayerVitals hookedVitals;

    /// <summary>Sends this machine's own event: a client to the host, the host to the clients in the game.</summary>
    static void PublishOwn(NetworkManager nm, FastBufferWriter payload, NetworkDelivery delivery)
    {
        if (nm.IsServer)
        {
            if (ready.Count == 0) return;
            ForwardToOthers(nm, NetworkManager.ServerClientId, payload, delivery);
        }
        else nm.CustomMessagingManager.SendNamedMessage(PlayerMessage, NetworkManager.ServerClientId, payload, delivery);
    }

    /// <summary>Host: <paramref name="payload"/> (an event of <paramref name="origin"/>) to every client in the game but that one.</summary>
    static void ForwardToOthers(NetworkManager nm, ulong origin, FastBufferWriter payload, NetworkDelivery delivery)
    {
        targets.Clear();
        foreach (ulong c in ready) if (c != origin) targets.Add(c);
        if (targets.Count == 0) return;
        using (FastBufferWriter w = new FastBufferWriter(payload.Length + 16, Allocator.Temp, payload.Length + 16))
        {
            w.WriteValueSafe(origin);
            w.WriteBytesSafe(payload.ToArray());
            nm.CustomMessagingManager.SendNamedMessage(PlayerMessage, targets, w, delivery);
        }
    }

    static void HookVitals()
    {
        PlayerVitals v = PlayerRegistry.LocalVitals;
        if (v == hookedVitals) return;
        UnhookVitals();
        hookedVitals = v;
        if (v != null) v.Damaged += OnLocalDamaged;
    }

    static void UnhookVitals()
    {
        if (hookedVitals != null) hookedVitals.Damaged -= OnLocalDamaged;
        hookedVitals = null;
    }

    static void OnLocalDamaged(float amount, DamageCause cause)
    {
        // Wounds that bleed only (hunger, thirst, exhaustion, a fall or drowning: the body's animation says it).
        if (cause != DamageCause.CreatureBite && cause != DamageCause.Other) return;
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || !SceneNames.IsGameActive) return;
        using (FastBufferWriter w = NewWriter())
        {
            w.WriteValueSafe(EvHurt);
            w.WriteValueSafe((byte)cause);
            w.WriteValueSafe(amount);
            PublishOwn(nm, w, NetworkDelivery.Reliable);
        }
    }

    /// <summary>This machine's bobber and death bag: sent when they change.</summary>
    static void PollOwnState(NetworkManager nm)
    {
        PlayerControllerCC player = PlayerRegistry.Local;
        if (player == null) return;

        byte state = 0;
        Vector3 at = Vector3.zero;
        HuntInteraction hunt = player.GetComponent<HuntInteraction>();
        PlayerFishingAction fishing = hunt != null ? hunt.FishingAction : null;
        if (fishing != null && fishing.NetBobber(out Vector3 p, out byte s)) { state = s; at = p; }
        if (state != sentBobber || (state != 0 && (at - sentBobberAt).sqrMagnitude > 0.01f))
        {
            sentBobber = state;
            sentBobberAt = at;
            using (FastBufferWriter w = NewWriter())
            {
                w.WriteValueSafe(EvBobber);
                w.WriteValueSafe(state);
                w.WriteValueSafe(at);
                if (nm.IsServer) RememberBobber(NetworkManager.ServerClientId, state, at);
                PublishOwn(nm, w, NetworkDelivery.ReliableSequenced);
            }
        }

        DeathBag bag = DeathBag.Current;
        bool has = bag != null && bag.Items.Count > 0;
        Vector3 bagAt = has ? bag.transform.position : Vector3.zero;
        if (has != sentBag || (has && (bagAt - sentBagAt).sqrMagnitude > 0.01f))
        {
            sentBag = has;
            sentBagAt = bagAt;
            float yaw = has ? bag.transform.eulerAngles.y : 0f;
            using (FastBufferWriter w = NewWriter())
            {
                w.WriteValueSafe(EvBag);
                w.WriteValueSafe(has);
                w.WriteValueSafe(bagAt);
                w.WriteValueSafe(yaw);
                if (nm.IsServer) RememberBag(NetworkManager.ServerClientId, has, bagAt, yaw);
                PublishOwn(nm, w, NetworkDelivery.ReliableSequenced);
            }
        }
    }

    static void RememberBobber(ulong origin, byte state, Vector3 at)
    {
        if (state == 0) bobbers.Remove(origin);
        else bobbers[origin] = new BobberState { State = state, At = at };
    }

    static void RememberBag(ulong origin, bool has, Vector3 at, float yaw)
    {
        if (!has) bags.Remove(origin);
        else bags[origin] = new BagState { At = at, Yaw = yaw };
    }

    /// <summary>
    /// Host: an event from a client's player (shown here, then passed to the other clients).
    /// Client: an event of another player, passed by the host (origin first).
    /// </summary>
    static void OnPlayerMessage(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || !SceneNames.IsGameActive) return;
        ulong origin;
        if (nm.IsServer)
        {
            if (sender == NetworkManager.ServerClientId) return;
            origin = sender;
            // Passed on as received, origin first.
            byte[] payload = new byte[reader.Length - reader.Position];
            reader.ReadBytesSafe(ref payload, payload.Length);
            using (var copy = new FastBufferWriter(payload.Length + 4, Allocator.Temp, payload.Length + 4))
            {
                copy.WriteBytesSafe(payload);
                ForwardToOthers(nm, origin, copy, NetworkDelivery.ReliableFragmentedSequenced);
            }
            using (var r = new FastBufferReader(payload, Allocator.Temp))
                Apply(nm, origin, r);
            return;
        }
        if (sender != NetworkManager.ServerClientId) return;
        reader.ReadValueSafe(out origin);
        if (origin == nm.LocalClientId) return;
        Apply(nm, origin, reader);
    }

    /// <summary>Shows on this machine an event of the player <paramref name="origin"/>.</summary>
    static void Apply(NetworkManager nm, ulong origin, FastBufferReader reader)
    {
        reader.ReadValueSafe(out byte ev);
        switch (ev)
        {
            case EvBubble:
            {
                reader.ReadValueSafe(out string line);
                reader.ReadValueSafe(out float seconds);
                NetworkAvatar a = AvatarOf(origin);
                if (a != null) SpeechBubbles.Show(a.transform, line, seconds);
                break;
            }
            case EvHurt:
            {
                reader.ReadValueSafe(out byte cause);
                reader.ReadValueSafe(out float amount);
                NetAvatarFx fx = FxOf(origin);
                if (fx != null) fx.Hurt(amount);
                break;
            }
            case EvBobber:
            {
                reader.ReadValueSafe(out byte state);
                reader.ReadValueSafe(out Vector3 at);
                if (nm.IsServer) RememberBobber(origin, state, at);
                NetAvatarFx fx = FxOf(origin);
                if (fx != null) fx.ShowBobber(state, at);
                break;
            }
            case EvBag:
            {
                reader.ReadValueSafe(out bool has);
                reader.ReadValueSafe(out Vector3 at);
                reader.ReadValueSafe(out float yaw);
                if (nm.IsServer) RememberBag(origin, has, at, yaw);
                ShowBag(origin, has, at, yaw);
                break;
            }
        }
    }

    static NetAvatarFx FxOf(ulong origin)
    {
        NetworkAvatar a = AvatarOf(origin);
        if (a == null || a.IsOwner) return null;
        NetAvatarFx fx = a.GetComponent<NetAvatarFx>();
        return fx != null ? fx : a.gameObject.AddComponent<NetAvatarFx>();
    }

    /// <summary>Another player's death bag, where it lies on its machine: the look of the bag only (it gives nothing here).</summary>
    static void ShowBag(ulong origin, bool has, Vector3 at, float yaw)
    {
        if (bagViews.TryGetValue(origin, out GameObject old) && old != null) Object.Destroy(old);
        bagViews.Remove(origin);
        if (!has) return;
        GameObject view = DeathBag.BuildSackVisual(at);
        if (view == null) return;
        view.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        view.name = "DeathBag (" + NetSession.NameOf(origin) + ")";
        bagViews[origin] = view;
        if (NetPuppets.Verbose) Debug.Log($"{LogTag} Sac de {NetSession.NameOf(origin)} posé à {at}.");
    }

    /// <summary>Host: a client in the game scene gets the players' bobbers and bags, then the events.</summary>
    static void OnHello(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || !nm.IsServer || sender == NetworkManager.ServerClientId) return;
        ready.Add(sender);
        foreach (var kv in bobbers)
        {
            if (kv.Key == sender) continue;
            using (FastBufferWriter w = NewWriter())
            {
                w.WriteValueSafe(kv.Key);
                w.WriteValueSafe(EvBobber);
                w.WriteValueSafe(kv.Value.State);
                w.WriteValueSafe(kv.Value.At);
                nm.CustomMessagingManager.SendNamedMessage(PlayerMessage, sender, w, NetworkDelivery.ReliableSequenced);
            }
        }
        foreach (var kv in bags)
        {
            if (kv.Key == sender) continue;
            using (FastBufferWriter w = NewWriter())
            {
                w.WriteValueSafe(kv.Key);
                w.WriteValueSafe(EvBag);
                w.WriteValueSafe(true);
                w.WriteValueSafe(kv.Value.At);
                w.WriteValueSafe(kv.Value.Yaw);
                nm.CustomMessagingManager.SendNamedMessage(PlayerMessage, sender, w, NetworkDelivery.ReliableSequenced);
            }
        }
        if (NetPuppets.Verbose)
            Debug.Log($"{LogTag} {NetSession.NameOf(sender)} reçoit {bobbers.Count} bouchon(s) et {bags.Count} sac(s) de mort.");
    }

    /// <summary>Host: a player who left takes his bobber and his bag away (for everyone).</summary>
    static void ForgetGonePlayers(NetworkManager nm)
    {
        if (bobbers.Count == 0 && bags.Count == 0) return;
        gone.Clear();
        foreach (ulong id in bobbers.Keys) if (id != NetworkManager.ServerClientId && !nm.ConnectedClients.ContainsKey(id)) gone.Add(id);
        foreach (ulong id in bags.Keys) if (id != NetworkManager.ServerClientId && !nm.ConnectedClients.ContainsKey(id) && !gone.Contains(id)) gone.Add(id);
        foreach (ulong id in gone)
        {
            bobbers.Remove(id);
            bags.Remove(id);
            ShowBag(id, false, Vector3.zero, 0f);
            using (FastBufferWriter w = NewWriter())
            {
                w.WriteValueSafe(EvBag);
                w.WriteValueSafe(false);
                w.WriteValueSafe(Vector3.zero);
                w.WriteValueSafe(0f);
                ForwardToOthers(nm, id, w, NetworkDelivery.ReliableSequenced);
            }
        }
    }
}

/// <summary>Per-frame driver of <see cref="NetVisualFx"/> (persistent, hidden).</summary>
public class NetVisualFxDriver : MonoBehaviour
{
    void Update() => NetVisualFx.Tick();
}
