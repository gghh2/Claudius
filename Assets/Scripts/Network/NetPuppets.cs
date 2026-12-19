using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Kinds of world entities replicated as puppets (lot mp_pnj; creatures: lot mp_faune).</summary>
public enum NetPuppetKind : byte { Npc = 1, Creature = 2 }

/// <summary>
/// One compact sample of a puppet: position, yaw, and four kind-defined fields (pose, chore, life state...).
/// On the wire: id 2 + position 12 (cm) + yaw 1 + flags 1 + A 1 + B 1 + C 2 = 20 bytes.
/// </summary>
public struct NetPuppetState
{
    public Vector3 Position;
    public float Yaw;
    public byte Flags, A, B;
    public ushort C;

    /// <summary>Same sample on the wire (position to 2 cm, yaw to one step, same fields).</summary>
    public bool SameAs(in NetPuppetState o)
    {
        return Flags == o.Flags && A == o.A && B == o.B && C == o.C
               && (Position - o.Position).sqrMagnitude < 0.0004f
               && NetPuppets.YawToByte(Yaw) == NetPuppets.YawToByte(o.Yaw);
    }
}

/// <summary>Host side of a kind: which entities exist, what builds them on a client, what they do now.</summary>
public interface INetPuppetSource
{
    NetPuppetKind Kind { get; }
    /// <summary>Start of a scan (once per second): caches may be refreshed lazily.</summary>
    void BeginScan();
    /// <summary>Fills <paramref name="live"/> with the entities that exist now (keys stay the same object while they live).</summary>
    void Scan(List<Object> live);
    Transform TransformOf(Object key);
    /// <summary>Version of what <see cref="Payload"/> describes: when it changes, the payload is sent again.</summary>
    int Signature(Object key);
    /// <summary>What a client needs to build the entity (null: not ready, asked again at the next scan).</summary>
    byte[] Payload(Object key);
    /// <summary>Fills Flags / A / B / C (position and yaw are taken from <see cref="TransformOf"/>).</summary>
    void Sample(Object key, ref NetPuppetState state);
}

/// <summary>Client side of a kind: builds, updates and removes the local copies.</summary>
public interface INetPuppetSink
{
    NetPuppetKind Kind { get; }
    /// <summary>Builds the copy from <paramref name="payload"/>, or updates <paramref name="existing"/>; null on failure.</summary>
    NetPuppetBody Spawn(ushort id, byte[] payload, NetPuppetBody existing);
    void Despawn(NetPuppetBody body);
    /// <summary>A new sample arrived (position already handled by the body).</summary>
    void Apply(NetPuppetBody body, in NetPuppetState state);
}

/// <summary>
/// Shared world entities in a network session (lot mp_pnj, ETUDE_MULTIJOUEUR §4.2 / §4.4): the host simulates, the
/// clients show puppets. One driver for every kind (NPCs now, creatures next), NGO named messages, no NetworkObject:
///   - spawn (reliable): id, kind, payload built by the kind's source, first sample; sent again when the payload's
///     signature changes (new trade, shop catalogue...). A client that arrives (« hello ») gets every live entity.
///   - despawn (reliable): the entity is gone on the host (scan once per second).
///   - snapshots (unreliable, 10 Hz tick): per client, an entity is sent every 0.1 s within 50 m of that player's
///     avatar, 0.25 s within 130 m, 1 s within 250 m, 5 s beyond; an unchanged sample only every 3 s. Batches of 40
///     entries (≈ 800 bytes, under the MTU); a sequence number per batch drops the late ones. Each batch and each spawn
///     carries the host's time (lot mp_lissage); a sample that becomes unchanged is still sent once (« stopped here »),
///     so the client never extrapolates past a halt.
/// The client plays each copy from a buffer of timed samples, a little in the past (<see cref="NetPuppetBody"/>,
/// lot mp_lissage); a jump between two samples snaps (time skip, first sight). Solo: <see cref="NetSession.IsActive"/>
/// is false, nothing runs.
/// </summary>
public static class NetPuppets
{
    const string SpawnMessage = "claudius.puppet.spawn";
    const string DespawnMessage = "claudius.puppet.despawn";
    const string SnapshotMessage = "claudius.puppet.snap";
    const string HelloMessage = "claudius.puppet.hello";
    const string LogTag = "[NET][PNJ]";

    const float ScanInterval = 1f;
    const float TickInterval = 0.1f;
    const float NearRadius = 50f, MidRadius = 130f, InterestRadius = 250f;
    const float NearInterval = 0.1f, MidInterval = 0.25f, FarInterval = 1f, OutInterval = 5f, NoAvatarInterval = 1f;
    const float KeepAlive = 3f;
    const int BatchMax = 40;
    const int EntryBytes = 20;

    static readonly Dictionary<NetPuppetKind, INetPuppetSource> sources = new Dictionary<NetPuppetKind, INetPuppetSource>();
    static readonly Dictionary<NetPuppetKind, INetPuppetSink> sinks = new Dictionary<NetPuppetKind, INetPuppetSink>();

    static CustomMessagingManager registered;
    static GameObject driver;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        registered = null;
        driver = null;
        sources.Clear();
        sinks.Clear();
        ResetHost();
        ResetClient();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Install()
    {
        if (driver != null) return;
        driver = new GameObject("NetPuppets");
        driver.hideFlags = HideFlags.HideInHierarchy;
        Object.DontDestroyOnLoad(driver);
        driver.AddComponent<NetPuppetsDriver>();
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    /// <summary>Plugs a kind in (both sides; idempotent).</summary>
    public static void Register(INetPuppetSource source, INetPuppetSink sink)
    {
        if (source != null) sources[source.Kind] = source;
        if (sink != null) sinks[sink.Kind] = sink;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode != LoadSceneMode.Single) return;
        // A new scene: the copies of the old one are gone, the host starts again from its own world.
        ResetHost();
        ResetClient();
    }

    internal static bool Verbose => GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC);
    /// <summary>Smoothing measurements in the console every few seconds (lot mp_lissage).</summary>
    internal static bool SmoothingVerbose => GlobalDebugManager.IsDebugEnabled(DebugSystem.Network);

    public static byte YawToByte(float yaw) => (byte)Mathf.RoundToInt(Mathf.Repeat(yaw, 360f) / 360f * 256f);
    static float ByteToYaw(byte b) => b * (360f / 256f);

    /// <summary>Called every frame by <see cref="NetPuppetsDriver"/>.</summary>
    internal static void Tick()
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null)
        {
            if (registered != null) { registered = null; ResetHost(); ResetClient(); }
            return;
        }
        if (registered != nm.CustomMessagingManager) Register(nm.CustomMessagingManager);
        if (!SceneNames.IsGameActive) return;
        if (nm.IsServer) HostTick(nm);
        else { ClientTick(nm); NetPuppetClock.Tick(); }
    }

    static void Register(CustomMessagingManager cmm)
    {
        registered = cmm;
        cmm.RegisterNamedMessageHandler(SpawnMessage, OnSpawn);
        cmm.RegisterNamedMessageHandler(DespawnMessage, OnDespawn);
        cmm.RegisterNamedMessageHandler(SnapshotMessage, OnSnapshot);
        cmm.RegisterNamedMessageHandler(HelloMessage, OnHello);
    }

    static void WriteState(FastBufferWriter w, in NetPuppetState s)
    {
        w.WriteValueSafe(Mathf.RoundToInt(s.Position.x * 100f));
        w.WriteValueSafe(Mathf.RoundToInt(s.Position.y * 100f));
        w.WriteValueSafe(Mathf.RoundToInt(s.Position.z * 100f));
        w.WriteValueSafe(YawToByte(s.Yaw));
        w.WriteValueSafe(s.Flags);
        w.WriteValueSafe(s.A);
        w.WriteValueSafe(s.B);
        w.WriteValueSafe(s.C);
    }

    static NetPuppetState ReadState(FastBufferReader r)
    {
        r.ReadValueSafe(out int x);
        r.ReadValueSafe(out int y);
        r.ReadValueSafe(out int z);
        r.ReadValueSafe(out byte yaw);
        var s = new NetPuppetState { Position = new Vector3(x * 0.01f, y * 0.01f, z * 0.01f), Yaw = ByteToYaw(yaw) };
        r.ReadValueSafe(out s.Flags);
        r.ReadValueSafe(out s.A);
        r.ReadValueSafe(out s.B);
        r.ReadValueSafe(out s.C);
        return s;
    }

    // ═════════════════════════ Host ═════════════════════════

    sealed class Tracked
    {
        public ushort Id;
        public INetPuppetSource Source;
        public Object Key;
        public Transform T;
        public int Signature;
        public byte[] Payload;
        public NetPuppetState Sample;
        public int SampledFrame = -1;
    }

    sealed class ClientView
    {
        public ulong Id;
        public ushort Seq;
        public readonly Dictionary<ushort, float> Next = new Dictionary<ushort, float>();
        public readonly Dictionary<ushort, NetPuppetState> Sent = new Dictionary<ushort, NetPuppetState>();
        public readonly Dictionary<ushort, float> SentAt = new Dictionary<ushort, float>();
        /// <summary>Entities whose last sent sample repeated the one before (the client knows they stand still).</summary>
        public readonly HashSet<ushort> Confirmed = new HashSet<ushort>();
    }

    static readonly Dictionary<Object, Tracked> byKey = new Dictionary<Object, Tracked>();
    static readonly Dictionary<ushort, Tracked> byId = new Dictionary<ushort, Tracked>();
    static readonly Dictionary<ulong, ClientView> views = new Dictionary<ulong, ClientView>();
    static readonly List<Object> liveKeys = new List<Object>();
    static readonly HashSet<Object> seenKeys = new HashSet<Object>();
    static readonly List<Tracked> scratch = new List<Tracked>();
    static ushort nextId;
    static float nextScan, nextSnap;

    static void ResetHost()
    {
        byKey.Clear(); byId.Clear(); views.Clear();
        nextId = 0; nextScan = 0f; nextSnap = 0f;
    }

    /// <summary>Host: number of entities replicated now (console / tests).</summary>
    public static int HostTrackedCount => byId.Count;

    /// <summary>Host: network id of <paramref name="key"/> (0: not replicated).</summary>
    public static ushort HostIdOf(Object key) => key != null && byKey.TryGetValue(key, out Tracked t) ? t.Id : (ushort)0;

    /// <summary>Host: the entity of network id <paramref name="id"/>, null if gone.</summary>
    public static Object HostKeyOf(ushort id) => byId.TryGetValue(id, out Tracked t) && t.Key != null ? t.Key : null;

    static void HostTick(NetworkManager nm)
    {
        float now = Time.unscaledTime;
        if (now >= nextScan)
        {
            nextScan = now + ScanInterval;
            PruneViews(nm);
            Scan(nm);
        }
        if (now >= nextSnap && views.Count > 0)
        {
            nextSnap = now + TickInterval;
            foreach (ClientView v in views.Values) SendSnapshots(nm, v, now);
        }
    }

    static void PruneViews(NetworkManager nm)
    {
        if (views.Count == 0) return;
        var gone = new List<ulong>();
        foreach (ulong id in views.Keys)
            if (!nm.ConnectedClients.ContainsKey(id)) gone.Add(id);
        foreach (ulong id in gone) views.Remove(id);
    }

    static void Scan(NetworkManager nm)
    {
        seenKeys.Clear();
        foreach (INetPuppetSource src in sources.Values)
        {
            src.BeginScan();
            liveKeys.Clear();
            src.Scan(liveKeys);
            foreach (Object key in liveKeys)
            {
                if (key == null) continue;
                seenKeys.Add(key);
                if (!byKey.TryGetValue(key, out Tracked t))
                {
                    byte[] payload = src.Payload(key);
                    if (payload == null) continue;   // not ready: next scan
                    t = new Tracked { Id = NewId(), Source = src, Key = key, T = src.TransformOf(key), Signature = src.Signature(key), Payload = payload };
                    byKey[key] = t;
                    byId[t.Id] = t;
                    foreach (ClientView v in views.Values) SendSpawn(nm, v, t);
                    continue;
                }
                int sig = src.Signature(key);
                if (sig == t.Signature) continue;
                byte[] updated = src.Payload(key);
                if (updated == null) continue;
                t.Signature = sig;
                t.Payload = updated;
                foreach (ClientView v in views.Values) SendSpawn(nm, v, t);
            }
        }
        scratch.Clear();
        foreach (Tracked t in byKey.Values)
            if (t.Key == null || t.T == null || !seenKeys.Contains(t.Key)) scratch.Add(t);
        foreach (Tracked t in scratch)
        {
            RemoveTracked(t);
            foreach (ClientView v in views.Values) SendDespawn(nm, v, t.Id);
        }
    }

    static void RemoveTracked(Tracked t)
    {
        byId.Remove(t.Id);
        // A destroyed key compares equal to null but stays a dictionary key: find it by reference.
        Object found = null;
        foreach (var kv in byKey) if (ReferenceEquals(kv.Value, t)) { found = kv.Key; break; }
        if (!ReferenceEquals(found, null)) byKey.Remove(found);
        foreach (ClientView v in views.Values) { v.Next.Remove(t.Id); v.Sent.Remove(t.Id); v.SentAt.Remove(t.Id); v.Confirmed.Remove(t.Id); }
    }

    static ushort NewId()
    {
        for (int i = 0; i < 65535; i++)
        {
            nextId++;
            if (nextId == 0) nextId = 1;
            if (!byId.ContainsKey(nextId)) return nextId;
        }
        return nextId;
    }

    static NetPuppetState SampleOf(Tracked t)
    {
        if (t.SampledFrame == Time.frameCount) return t.Sample;
        var s = new NetPuppetState();
        if (t.T != null)
        {
            s.Position = t.T.position;
            s.Yaw = t.T.eulerAngles.y;
        }
        t.Source.Sample(t.Key, ref s);
        t.Sample = s;
        t.SampledFrame = Time.frameCount;
        return s;
    }

    static void SendSpawn(NetworkManager nm, ClientView v, Tracked t)
    {
        if (t.Payload == null) return;
        NetPuppetState s = SampleOf(t);
        using (var w = new FastBufferWriter(64 + t.Payload.Length, Allocator.Temp))
        {
            w.WriteValueSafe(t.Id);
            w.WriteValueSafe((byte)t.Source.Kind);
            w.WriteValueSafe(Time.unscaledTimeAsDouble);   // host time of the sample (lot mp_lissage)
            WriteState(w, s);
            w.WriteValueSafe(t.Payload);
            nm.CustomMessagingManager.SendNamedMessage(SpawnMessage, v.Id, w, NetworkDelivery.ReliableFragmentedSequenced);
        }
        v.Sent[t.Id] = s;
        v.SentAt[t.Id] = Time.unscaledTime;
        v.Confirmed.Remove(t.Id);
    }

    static void SendDespawn(NetworkManager nm, ClientView v, ushort id)
    {
        using (var w = new FastBufferWriter(8, Allocator.Temp))
        {
            w.WriteValueSafe(id);
            nm.CustomMessagingManager.SendNamedMessage(DespawnMessage, v.Id, w, NetworkDelivery.ReliableSequenced);
        }
    }

    static bool TryAvatarPosition(ulong client, out Vector3 position)
    {
        foreach (NetworkAvatar a in NetworkAvatar.All)
            if (a != null && a.OwnerClientId == client) { position = a.transform.position; return true; }
        position = default;
        return false;
    }

    static readonly List<ushort> batchIds = new List<ushort>();
    static readonly List<NetPuppetState> batchStates = new List<NetPuppetState>();

    static void SendSnapshots(NetworkManager nm, ClientView v, float now)
    {
        bool hasFocus = TryAvatarPosition(v.Id, out Vector3 focus);
        batchIds.Clear();
        batchStates.Clear();
        foreach (Tracked t in byId.Values)
        {
            if (t.T == null) continue;
            if (v.Next.TryGetValue(t.Id, out float next) && now < next) continue;
            float interval = NoAvatarInterval;
            if (hasFocus)
            {
                Vector3 p = t.T.position;
                float dx = p.x - focus.x, dz = p.z - focus.z;
                float d2 = dx * dx + dz * dz;
                interval = d2 < NearRadius * NearRadius ? NearInterval
                         : d2 < MidRadius * MidRadius ? MidInterval
                         : d2 < InterestRadius * InterestRadius ? FarInterval : OutInterval;
            }
            v.Next[t.Id] = now + interval;
            NetPuppetState s = SampleOf(t);
            bool same = v.Sent.TryGetValue(t.Id, out NetPuppetState prev) && s.SameAs(prev);
            // An unchanged sample is skipped only once the client has had it twice: a halt is confirmed (no overshoot).
            if (same && v.Confirmed.Contains(t.Id)
                && v.SentAt.TryGetValue(t.Id, out float at) && now - at < KeepAlive) continue;
            if (same) v.Confirmed.Add(t.Id);
            else v.Confirmed.Remove(t.Id);
            v.Sent[t.Id] = s;
            v.SentAt[t.Id] = now;
            batchIds.Add(t.Id);
            batchStates.Add(s);
            if (batchIds.Count >= BatchMax) FlushBatch(nm, v);
        }
        FlushBatch(nm, v);
    }

    static void FlushBatch(NetworkManager nm, ClientView v)
    {
        if (batchIds.Count == 0) return;
        v.Seq++;
        using (var w = new FastBufferWriter(16 + batchIds.Count * EntryBytes, Allocator.Temp))
        {
            w.WriteValueSafe(v.Seq);
            w.WriteValueSafe(Time.unscaledTimeAsDouble);   // host time of the samples (all taken this frame)
            w.WriteValueSafe((byte)batchIds.Count);
            for (int i = 0; i < batchIds.Count; i++)
            {
                w.WriteValueSafe(batchIds[i]);
                WriteState(w, batchStates[i]);
            }
            nm.CustomMessagingManager.SendNamedMessage(SnapshotMessage, v.Id, w, NetworkDelivery.Unreliable);
        }
        batchIds.Clear();
        batchStates.Clear();
    }

    /// <summary>A client is in the game scene: it gets every live entity, then the snapshots.</summary>
    static void OnHello(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || !nm.IsServer || sender == NetworkManager.ServerClientId) return;
        var v = new ClientView { Id = sender };
        views[sender] = v;
        if (SceneNames.IsGameActive) Scan(nm);   // (new ones are sent to v by the scan itself)
        foreach (Tracked t in byId.Values)
            if (!v.Sent.ContainsKey(t.Id)) SendSpawn(nm, v, t);
        Debug.Log($"{LogTag} {NetSession.NameOf(sender)} reçoit le monde partagé : {byId.Count} entité(s).");
    }

    // ═════════════════════════ Client ═════════════════════════

    static readonly Dictionary<ushort, NetPuppetBody> bodies = new Dictionary<ushort, NetPuppetBody>();
    static bool helloSent;

    static void ResetClient()
    {
        bodies.Clear();
        helloSent = false;
        NetPuppetClock.Reset();
    }

    /// <summary>Client: number of puppets shown now.</summary>
    public static int ClientPuppetCount => bodies.Count;

    /// <summary>Client: the puppet of network id <paramref name="id"/>, null if none.</summary>
    public static NetPuppetBody ClientBody(ushort id) => bodies.TryGetValue(id, out NetPuppetBody b) && b != null ? b : null;

    static void ClientTick(NetworkManager nm)
    {
        if (helloSent || PlayerRegistry.Local == null) return;
        helloSent = true;
        using (var w = new FastBufferWriter(8, Allocator.Temp))
        {
            w.WriteValueSafe((byte)1);
            nm.CustomMessagingManager.SendNamedMessage(HelloMessage, NetworkManager.ServerClientId, w);
        }
    }

    static void OnSpawn(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || nm.IsServer || !SceneNames.IsGameActive) return;
        reader.ReadValueSafe(out ushort id);
        reader.ReadValueSafe(out byte kind);
        reader.ReadValueSafe(out double hostTime);
        NetPuppetState s = ReadState(reader);
        reader.ReadValueSafe(out byte[] payload);
        NetPuppetClock.ObserveReliable(hostTime);
        if (!sinks.TryGetValue((NetPuppetKind)kind, out INetPuppetSink sink)) return;
        bodies.TryGetValue(id, out NetPuppetBody existing);
        if (existing == null) existing = null;   // destroyed locally
        NetPuppetBody body;
        try { body = sink.Spawn(id, payload, existing); }
        catch (System.Exception e)
        {
            Debug.LogWarning($"{LogTag} Entité {id} ({(NetPuppetKind)kind}) non construite : {e.Message}");
            return;
        }
        if (body == null) return;
        body.Id = id;
        body.Kind = (NetPuppetKind)kind;
        body.Sink = sink;
        bodies[id] = body;
        body.Push(s, hostTime, existing == null);
    }

    static void OnDespawn(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || nm.IsServer) return;
        reader.ReadValueSafe(out ushort id);
        if (!bodies.TryGetValue(id, out NetPuppetBody body)) return;
        bodies.Remove(id);
        if (body != null && body.Sink != null) body.Sink.Despawn(body);
    }

    static void OnSnapshot(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || nm.IsServer || !SceneNames.IsGameActive) return;
        reader.ReadValueSafe(out ushort seq);
        reader.ReadValueSafe(out double hostTime);
        reader.ReadValueSafe(out byte count);
        NetPuppetClock.Observe(hostTime);
        for (int i = 0; i < count; i++)
        {
            reader.ReadValueSafe(out ushort id);
            NetPuppetState s = ReadState(reader);
            if (bodies.TryGetValue(id, out NetPuppetBody body) && body != null && body.AcceptSeq(seq)) body.Push(s, hostTime, false);
        }
    }
}

/// <summary>Per-frame driver of <see cref="NetPuppets"/> (persistent, hidden).</summary>
public class NetPuppetsDriver : MonoBehaviour
{
    void Update() => NetPuppets.Tick();
}

/// <summary>
/// Client estimate of the host's clock for the puppets (lot mp_lissage). Every batch carries the host's time:
/// offset = local arrival - host time. The floor of the offsets (the fastest arrivals) is the latency without jitter;
/// it drops at once on a faster arrival and creeps up slowly (slower route, clock drift). The render clock follows the
/// floor at a bounded rate (never a jump in the shown motion). The jitter (mean lateness above the floor) sets the
/// safety margin of every buffer (<see cref="Margin"/>).
/// Measurements every <see cref="StatsPeriod"/> s with DebugSystem.Network: batches received, interval mean / max,
/// jitter, mean render delay, extrapolations, snaps.
/// </summary>
public static class NetPuppetClock
{
    const double FloorCreep = 0.002;   // share of a late arrival the floor climbs toward
    const float JitterBlend = 0.05f;
    const float RenderSlew = 0.15f;    // s of correction per s of the render clock (±15 % speed at most)
    const float RenderJump = 0.25f;    // beyond this error, the render clock is set at once (late first batch, long freeze):
                                       // slewing a bigger error took seconds of stutter after joining
    const float MarginMin = 0.03f, MarginMax = 0.35f, MarginPerJitter = 2.5f;
    const float StatsPeriod = 5f;
    const string LogTag = "[NET][LISSAGE]";

    static bool has;
    static double floorOffset, renderOffset;
    static float jitter;

    // Measurements (client, reset every period).
    static double lastArrival = -1.0;
    static int batches, intervals, extrapolations, snaps, delaySamples;
    static float intervalSum, intervalMax, delaySum, nextStats;

    /// <summary>The clock has heard from the host.</summary>
    public static bool IsReady => has;
    /// <summary>Host time shown now, before each body's own delay.</summary>
    public static double HostNow => Time.unscaledTimeAsDouble - renderOffset;
    /// <summary>Mean lateness of the batches above the fastest ones (s).</summary>
    public static float Jitter => jitter;
    /// <summary>Safety margin added to every body's delay (s).</summary>
    public static float Margin => Mathf.Clamp(MarginPerJitter * jitter + MarginMin, MarginMin, MarginMax);

    internal static void Reset()
    {
        has = false;
        floorOffset = renderOffset = 0.0;
        jitter = 0f;
        lastArrival = -1.0;
        ResetStats();
    }

    static void ResetStats()
    {
        batches = intervals = extrapolations = snaps = delaySamples = 0;
        intervalSum = intervalMax = delaySum = 0f;
    }

    /// <summary>A snapshot batch (unreliable) stamped <paramref name="hostTime"/> arrived now.</summary>
    internal static void Observe(double hostTime)
    {
        double now = Time.unscaledTimeAsDouble;
        if (lastArrival >= 0.0)
        {
            float gap = (float)(now - lastArrival);
            intervalSum += gap;
            intervals++;
            if (gap > intervalMax) intervalMax = gap;
        }
        lastArrival = now;
        batches++;
        Feed(now - hostTime, true);
    }

    /// <summary>
    /// A reliable message (spawn): ignored by the clock. The spawns arrive while the scene is still loading, late, and
    /// starting the clock on them showed the world far in the past for seconds (buffers overflowing: stutter).
    /// Until the first snapshot batch, each body plays its newest sample.
    /// </summary>
    internal static void ObserveReliable(double hostTime) { }

    static void Feed(double offset, bool measureJitter)
    {
        if (!has)
        {
            has = true;
            floorOffset = renderOffset = offset;
            jitter = 0.02f;
            nextStats = Time.unscaledTime + StatsPeriod;
            return;
        }
        double late = offset - floorOffset;
        if (late < 0.0) { floorOffset = offset; late = 0.0; }
        else floorOffset += late * FloorCreep;
        if (measureJitter) jitter = Mathf.Lerp(jitter, Mathf.Min((float)late, 1f), JitterBlend);
    }

    /// <summary>Once per frame (client): the render clock moves toward the floor.</summary>
    internal static void Tick()
    {
        if (!has) return;
        double error = floorOffset - renderOffset;
        if (System.Math.Abs(error) > RenderJump) renderOffset = floorOffset;
        else
        {
            double step = RenderSlew * Time.unscaledDeltaTime;
            renderOffset += error > step ? step : error < -step ? -step : error;
        }
        if (Time.unscaledTime < nextStats) return;
        nextStats = Time.unscaledTime + StatsPeriod;
        if (NetPuppets.SmoothingVerbose)
        {
            float mean = intervals > 0 ? intervalSum / intervals : 0f;
            float delay = delaySamples > 0 ? delaySum / delaySamples : 0f;
            Debug.Log($"{LogTag} {StatsPeriod:0} s : {batches} paquet(s), intervalle moyen {mean * 1000f:0} ms, "
                      + $"max {intervalMax * 1000f:0} ms, gigue {jitter * 1000f:0} ms, marge {Margin * 1000f:0} ms, "
                      + $"retard de rendu moyen {delay * 1000f:0} ms, extrapolations {extrapolations}, sauts {snaps}, "
                      + $"marionnettes {NetPuppets.ClientPuppetCount}.");
        }
        ResetStats();
    }

    internal static void CountExtrapolation() => extrapolations++;
    internal static void CountSnap() => snaps++;
    internal static void AddDelay(float delay) { delaySum += delay; delaySamples++; }
}

/// <summary>
/// Client copy of a host entity (lot mp_pnj; smoothing: lot mp_lissage). The samples are kept in a buffer, stamped
/// with the host's time, and played a little in the past (<see cref="RenderDelay"/> = this entity's send interval,
/// learnt from its samples, plus the clock's margin): the body is interpolated between the two samples around that
/// time (position linear, yaw by the shortest way), then eased a few hundredths of a second (no corner at a sample).
/// A missing sample: short, bounded extrapolation, then it waits. A jump between two samples (time skip, teleport)
/// places the body at once. The kind's fields (pose, chore, animation...) are applied when their sample is played, in
/// step with the shown motion. <see cref="DisplaySpeed"/> is the speed of that shown motion, for the animators.
/// </summary>
public class NetPuppetBody : MonoBehaviour
{
    public const float SnapDistance = 8f;
    const float MaxPlausibleSpeed = 20f;    // m/s between two samples: faster is a jump
    const float FirstInterval = 0.1f, MinInterval = 0.05f, MaxInterval = 5f;
    const float IntervalBlend = 0.2f;
    const float IdleGapFactor = 2f;         // a gap this many intervals long after a confirmed halt: it stood still
    const float MaxExtrapolation = 0.25f;   // s past the newest sample, at most
    const float DelayRise = 0.5f, DelayFall = 0.1f;   // s of delay change per s (render at 0.5x .. 1.1x speed)
    const float SmoothTime = 0.05f;         // easing of the shown position / rotation toward the interpolated one
    const float SpeedSmoothing = 10f;       // 1/s, as NPCAnimator
    const int BufferMax = 64;               // ~6 s of near samples: room while the render clock settles

    public ushort Id { get; internal set; }
    public NetPuppetKind Kind { get; internal set; }
    internal INetPuppetSink Sink;

    /// <summary>Latest sample played (applied to the body).</summary>
    public NetPuppetState Current { get; private set; }
    /// <summary>The last sample played placed the body at once (first sight, time skip, teleport).</summary>
    public bool LastPushSnapped { get; private set; }
    /// <summary>The kind keeps the rotation itself (e.g. a creature lying dead), the body only moves it.</summary>
    public bool HoldRotation { get; set; }
    /// <summary>Horizontal speed of the shown motion (m/s, smoothed): drives the walk / run of the copy.</summary>
    public float DisplaySpeed { get; private set; }
    /// <summary>How far in the past this copy is shown (s).</summary>
    public float RenderDelay => delay;

    struct Sample
    {
        public double T;
        public NetPuppetState S;
        public bool Played;
    }

    readonly List<Sample> buffer = new List<Sample>(BufferMax);
    float interval = FirstInterval, delay = -1f;
    bool has, hasSeq, extrapolating;
    ushort lastSeq;

    internal bool AcceptSeq(ushort seq)
    {
        if (hasSeq && (short)(seq - lastSeq) <= 0) return false;   // an older batch arriving late
        hasSeq = true;
        lastSeq = seq;
        return true;
    }

    /// <summary>A sample of host time <paramref name="hostTime"/> arrived.</summary>
    internal void Push(in NetPuppetState s, double hostTime, bool snap)
    {
        if (has && !snap && buffer.Count > 0)
        {
            Sample last = buffer[buffer.Count - 1];
            float gap = (float)(hostTime - last.T);
            if (gap <= 0f) return;   // not newer than what the buffer holds (a late spawn update)
            bool idle = gap > interval * IdleGapFactor && buffer.Count >= 2
                        && buffer[buffer.Count - 2].S.SameAs(last.S);
            float moveTime = idle ? interval : gap;
            float reach = Mathf.Max(SnapDistance, MaxPlausibleSpeed * moveTime);
            if ((s.Position - last.S.Position).sqrMagnitude > reach * reach) snap = true;
            else if (idle)
            {
                // It stood still until just before this sample: hold the last place until then, the walk starts on time.
                double holdAt = hostTime - interval;
                if (holdAt > last.T) buffer.Add(new Sample { T = holdAt, S = last.S, Played = true });
            }
            else interval = Mathf.Clamp(Mathf.Lerp(interval, gap, IntervalBlend), MinInterval, MaxInterval);
        }
        if (!has || snap)
        {
            SnapTo(s, hostTime);
            return;
        }
        buffer.Add(new Sample { T = hostTime, S = s });
        while (buffer.Count > BufferMax)
        {
            if (!buffer[0].Played) Play(buffer[0].S, false);
            buffer.RemoveAt(0);
        }
    }

    void SnapTo(in NetPuppetState s, double hostTime)
    {
        if (has) NetPuppetClock.CountSnap();
        buffer.Clear();
        buffer.Add(new Sample { T = hostTime, S = s, Played = true });
        has = true;
        extrapolating = false;
        DisplaySpeed = 0f;
        if (HoldRotation) transform.position = s.Position;
        else transform.SetPositionAndRotation(s.Position, Quaternion.Euler(0f, s.Yaw, 0f));
        Play(s, true);
    }

    void Play(in NetPuppetState s, bool snapped)
    {
        LastPushSnapped = snapped;
        Current = s;
        if (Sink != null) Sink.Apply(this, s);
    }

    void Update()
    {
        if (!has || buffer.Count == 0) return;
        float dt = Time.unscaledDeltaTime;

        float target = interval + NetPuppetClock.Margin;
        delay = delay < 0f ? target : Mathf.MoveTowards(delay, target, (target > delay ? DelayRise : DelayFall) * dt);
        double render = NetPuppetClock.IsReady ? NetPuppetClock.HostNow - delay : buffer[buffer.Count - 1].T;
        NetPuppetClock.AddDelay(delay);

        // The kind's fields, in order, when their sample is reached.
        for (int i = 0; i < buffer.Count; i++)
        {
            Sample x = buffer[i];
            if (x.Played) continue;
            if (x.T > render) break;
            x.Played = true;
            buffer[i] = x;
            Play(x.S, false);
            if (!has || buffer.Count == 0) return;   // the kind removed or snapped the body
        }
        // Keep the last sample before the render time and all after it (two at least, for the extrapolation).
        while (buffer.Count > 2 && buffer[1].T <= render) buffer.RemoveAt(0);

        Vector3 position;
        float yaw;
        Sample a = buffer[0];
        if (buffer.Count < 2 || render <= a.T)
        {
            position = a.S.Position;
            yaw = a.S.Yaw;
            Extrapolating(false);
        }
        else
        {
            Sample b = buffer[1];
            float span = (float)(b.T - a.T);
            if (render < b.T)
            {
                float k = (float)(render - a.T) / span;
                position = Vector3.Lerp(a.S.Position, b.S.Position, k);
                yaw = Mathf.LerpAngle(a.S.Yaw, b.S.Yaw, k);
                Extrapolating(false);
            }
            else
            {
                // Late sample: carry on a moment along the last segment, then wait.
                float over = Mathf.Min((float)(render - b.T), Mathf.Min(MaxExtrapolation, interval));
                position = b.S.Position + (b.S.Position - a.S.Position) * (over / span);
                yaw = b.S.Yaw;
                Extrapolating(true);
            }
        }

        Vector3 shown = transform.position;
        float ease = (position - shown).sqrMagnitude > SnapDistance * SnapDistance ? 1f : 1f - Mathf.Exp(-dt / SmoothTime);
        Vector3 next = Vector3.Lerp(shown, position, ease);
        if (HoldRotation) transform.position = next;
        else transform.SetPositionAndRotation(next, Quaternion.Slerp(transform.rotation, Quaternion.Euler(0f, yaw, 0f), ease));

        if (dt > 0f)
        {
            Vector3 moved = next - shown;
            moved.y = 0f;
            DisplaySpeed = Mathf.Lerp(DisplaySpeed, moved.magnitude / dt, 1f - Mathf.Exp(-SpeedSmoothing * dt));
        }
    }

    void Extrapolating(bool on)
    {
        if (on && !extrapolating) NetPuppetClock.CountExtrapolation();
        extrapolating = on;
    }
}
