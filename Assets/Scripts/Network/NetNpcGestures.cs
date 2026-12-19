using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// The clip an NPC plays over its Animator controller, as the host's copy plays it (lot mp_visuel): the chore pose
/// (<see cref="NPCChorePose"/>: work loop, artisan's work at the anvil or the wheel, taking / putting down / drawing a
/// tool, lighting gesture), the lookout's climb and watch (<see cref="NPCClipOverlay"/>) and the defender's spear thrust
/// (<see cref="NPCStrikePose"/>). 5 bytes, sent when it changes.
/// </summary>
public struct NpcGestureState
{
    public const byte FromStart = 1;

    /// <summary>Chore pose clip (<see cref="NetNpcClips"/> index, 0: none).</summary>
    public byte Clip;
    /// <summary><see cref="ChoreKind"/> of that clip (the tool the pose shows).</summary>
    public byte Kind;
    public byte Flags;
    /// <summary>Overlay clip (<see cref="NetNpcClips"/> index, 0: none).</summary>
    public byte Overlay;
    /// <summary>Spear thrusts so far (wraps): one is played when it changes.</summary>
    public byte Strikes;

    public bool IsEmpty => Clip == 0 && Kind == 0 && Flags == 0 && Overlay == 0 && Strikes == 0;
    public bool SameAs(in NpcGestureState o) => Clip == o.Clip && Kind == o.Kind && Flags == o.Flags && Overlay == o.Overlay && Strikes == o.Strikes;
}

/// <summary>
/// The NPC clips a client may be asked to play, numbered the same way on every machine (same build, same assets):
/// the chore library's, the artisans' (<see cref="WorkStations.WorkClip"/>), the tool gestures (<see cref="NPCToolProps"/>).
/// </summary>
public static class NetNpcClips
{
    static List<AnimationClip> table;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => table = null;

    static List<AnimationClip> Table
    {
        get
        {
            if (table != null) return table;
            table = new List<AnimationClip> { null };
            foreach (ChoreKind k in System.Enum.GetValues(typeof(ChoreKind)))
            {
                Add(NPCChoreLibrary.ClipFor(k));
                Add(WorkStations.WorkClip(k));
            }
            Add(NPCChoreLibrary.SpearThrust);
            Add(NPCChoreLibrary.ClimbUp);
            Add(NPCChoreLibrary.ClimbDown);
            Add(NPCChoreLibrary.ClimbIdle);
            Add(NPCChoreLibrary.Lookout);
            NPCToolProps props = NPCToolProps.Load();
            if (props != null)
            {
                Add(props.pickUpLow);
                Add(props.pickUpHigh);
                Add(props.smithWork);
                Add(props.wheelWork);
            }
            return table;
        }
    }

    static void Add(AnimationClip clip)
    {
        if (clip != null && table.Count < 255 && !table.Contains(clip)) table.Add(clip);
    }

    /// <summary>Index of <paramref name="clip"/> (0: none, or a clip outside the table).</summary>
    public static byte IndexOf(AnimationClip clip)
    {
        if (clip == null) return 0;
        int i = Table.IndexOf(clip);
        return i > 0 ? (byte)i : (byte)0;
    }

    public static AnimationClip At(byte index) => index > 0 && index < Table.Count ? Table[index] : null;
}

/// <summary>
/// The NPCs' gestures in a network session (lot mp_visuel, next to <see cref="NetNpcGearSync"/> and on the same model):
///   - host: every 0.1 s, what each replicated NPC plays (<see cref="NpcGestureState"/>); only the changes are sent
///     (reliable) to the clients in the game;
///   - a client in the game scene says « hello »: it gets every NPC's state that is not empty, then the changes;
///   - client: the state is kept by NPC id until its copy exists, then played by <see cref="NetNpcGesture"/>.
/// Solo: <see cref="NetSession.IsActive"/> is false, nothing runs.
/// </summary>
public static class NetNpcGestureSync
{
    const string StateMessage = "claudius.npcgesture";
    const string HelloMessage = "claudius.npcgesture.hello";
    const string LogTag = "[NET][PNJ]";

    const float SendInterval = 0.1f, NpcListInterval = 1f, ClientSweepInterval = 0.25f;
    const int BatchMax = 120;   // 7 bytes each

    static CustomMessagingManager registered;
    static GameObject driver;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        registered = null;
        driver = null;
        ResetHost();
        ResetClient();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Install()
    {
        if (driver != null) return;
        driver = new GameObject("NetNpcGestureSync");
        driver.hideFlags = HideFlags.HideInHierarchy;
        Object.DontDestroyOnLoad(driver);
        driver.AddComponent<NetNpcGestureSyncDriver>();
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode != LoadSceneMode.Single) return;
        ResetHost();
        ResetClient();
    }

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
        else ClientTick(nm);
    }

    static void Register(CustomMessagingManager cmm)
    {
        registered = cmm;
        cmm.RegisterNamedMessageHandler(StateMessage, OnState);
        cmm.RegisterNamedMessageHandler(HelloMessage, OnHello);
    }

    // ═════════════════════════ Host ═════════════════════════

    sealed class Parts
    {
        public NPC Npc;
        public NPCAnimator Animator;
        public NPCChorePose Chore;
        public NPCClipOverlay Overlay;
        public NPCStrikePose Strike;
    }

    static readonly List<Parts> npcs = new List<Parts>();
    static readonly Dictionary<ushort, NpcGestureState> sent = new Dictionary<ushort, NpcGestureState>();
    static readonly HashSet<ulong> ready = new HashSet<ulong>();
    static readonly HashSet<ushort> seenIds = new HashSet<ushort>();
    static readonly List<ushort> goneIds = new List<ushort>();
    static readonly List<KeyValuePair<ushort, NpcGestureState>> changes = new List<KeyValuePair<ushort, NpcGestureState>>();
    static float nextSend, nextNpcList;

    static void ResetHost()
    {
        npcs.Clear();
        sent.Clear();
        ready.Clear();
        nextSend = nextNpcList = 0f;
    }

    static void HostTick(NetworkManager nm)
    {
        float now = Time.unscaledTime;
        if (now >= nextNpcList)
        {
            nextNpcList = now + NpcListInterval;
            if (ready.Count > 0) ready.RemoveWhere(id => !nm.ConnectedClients.ContainsKey(id));
            RefreshNpcs();
        }
        if (now < nextSend || ready.Count == 0) return;
        nextSend = now + SendInterval;
        CollectChanges();
        if (changes.Count > 0) foreach (ulong c in ready) Send(nm, c, changes, false);
    }

    static void RefreshNpcs()
    {
        npcs.RemoveAll(p => p.Npc == null);
        foreach (NPC npc in Object.FindObjectsByType<NPC>(FindObjectsSortMode.None))
        {
            bool known = false;
            foreach (Parts p in npcs) if (p.Npc == npc) { known = true; break; }
            if (!known) npcs.Add(new Parts { Npc = npc });
        }
    }

    /// <summary>What <paramref name="p"/>'s NPC plays now (host).</summary>
    static NpcGestureState Capture(Parts p)
    {
        var s = new NpcGestureState();
        if (p.Animator == null)
        {
            p.Animator = p.Npc.GetComponentInChildren<NPCAnimator>(true);   // the body is built in Start
            if (p.Animator == null) return s;
        }
        // Added on first use by the routine, the lookout, the defender.
        if (p.Chore == null) p.Chore = p.Animator.GetComponent<NPCChorePose>();
        if (p.Overlay == null) p.Overlay = p.Animator.GetComponent<NPCClipOverlay>();
        if (p.Strike == null) p.Strike = p.Animator.GetComponent<NPCStrikePose>();
        if (p.Chore != null && p.Chore.WantedClip != null)
        {
            s.Clip = NetNpcClips.IndexOf(p.Chore.WantedClip);
            if (s.Clip != 0)
            {
                s.Kind = (byte)p.Chore.WantedKind;
                if (p.Chore.WantedFromStart) s.Flags |= NpcGestureState.FromStart;
            }
        }
        if (p.Overlay != null) s.Overlay = NetNpcClips.IndexOf(p.Overlay.Clip);
        if (p.Strike != null) s.Strikes = p.Strike.NetStrikes;
        return s;
    }

    static void CollectChanges()
    {
        changes.Clear();
        seenIds.Clear();
        foreach (Parts p in npcs)
        {
            if (p.Npc == null) continue;
            ushort id = NetPuppets.HostIdOf(p.Npc);
            if (id == 0) continue;   // not replicated (yet)
            seenIds.Add(id);
            NpcGestureState s = Capture(p);
            bool had = sent.TryGetValue(id, out NpcGestureState prev);
            if (had ? s.SameAs(prev) : s.IsEmpty) continue;
            sent[id] = s;
            changes.Add(new KeyValuePair<ushort, NpcGestureState>(id, s));
        }
        // Gone NPCs: their id may be given to another one, which starts empty.
        goneIds.Clear();
        foreach (ushort id in sent.Keys) if (!seenIds.Contains(id)) goneIds.Add(id);
        foreach (ushort id in goneIds)
        {
            sent.Remove(id);
            changes.Add(new KeyValuePair<ushort, NpcGestureState>(id, default));
        }
    }

    static void Send(NetworkManager nm, ulong client, List<KeyValuePair<ushort, NpcGestureState>> list, bool catchUp)
    {
        for (int start = 0; start < list.Count; start += BatchMax)
        {
            int n = Mathf.Min(BatchMax, list.Count - start);
            using (var w = new FastBufferWriter(4 + n * 7, Allocator.Temp))
            {
                w.WriteValueSafe((byte)n);
                w.WriteValueSafe(catchUp);
                for (int i = start; i < start + n; i++)
                {
                    NpcGestureState s = list[i].Value;
                    w.WriteValueSafe(list[i].Key);
                    w.WriteValueSafe(s.Clip);
                    w.WriteValueSafe(s.Kind);
                    w.WriteValueSafe(s.Flags);
                    w.WriteValueSafe(s.Overlay);
                    w.WriteValueSafe(s.Strikes);
                }
                nm.CustomMessagingManager.SendNamedMessage(StateMessage, client, w, NetworkDelivery.ReliableFragmentedSequenced);
            }
        }
    }

    /// <summary>A client is in the game scene: every NPC that plays something, then the changes.</summary>
    static void OnHello(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || !nm.IsServer || sender == NetworkManager.ServerClientId) return;
        if (!SceneNames.IsGameActive) { ready.Add(sender); return; }
        RefreshNpcs();
        CollectChanges();
        // The changes found now go to the clients already in; the newcomer gets the whole state below.
        if (changes.Count > 0) foreach (ulong c in ready) if (c != sender) Send(nm, c, changes, false);
        ready.Add(sender);
        changes.Clear();
        foreach (var kv in sent) if (!kv.Value.IsEmpty) changes.Add(kv);
        if (changes.Count > 0) Send(nm, sender, changes, true);
        if (NetPuppets.Verbose) Debug.Log($"{LogTag} {NetSession.NameOf(sender)} reçoit les gestes de {changes.Count} PNJ.");
        changes.Clear();
    }

    // ═════════════════════════ Client ═════════════════════════

    static readonly Dictionary<ushort, NpcGestureState> wanted = new Dictionary<ushort, NpcGestureState>();
    static bool helloSent;
    static float nextSweep;

    static void ResetClient()
    {
        wanted.Clear();
        helloSent = false;
        nextSweep = 0f;
    }

    static void ClientTick(NetworkManager nm)
    {
        if (!helloSent && PlayerRegistry.Local != null)
        {
            helloSent = true;
            using (var w = new FastBufferWriter(8, Allocator.Temp))
            {
                w.WriteValueSafe((byte)1);
                nm.CustomMessagingManager.SendNamedMessage(HelloMessage, NetworkManager.ServerClientId, w);
            }
        }
        float now = Time.unscaledTime;
        if (now < nextSweep || wanted.Count == 0) return;
        nextSweep = now + ClientSweepInterval;
        // An NPC built after its state arrived, or built again (new payload): played now, without replaying a thrust.
        foreach (var kv in wanted) Show(kv.Key, kv.Value, true);
    }

    static void Show(ushort id, in NpcGestureState s, bool catchUp)
    {
        NetPuppetBody body = NetPuppets.ClientBody(id);
        if (body == null) return;
        NetNpcGesture g = body.GetComponent<NetNpcGesture>();
        if (g == null)
        {
            if (s.IsEmpty) return;
            g = body.gameObject.AddComponent<NetNpcGesture>();
        }
        g.Show(s, catchUp);
    }

    static void OnState(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || nm.IsServer || !SceneNames.IsGameActive) return;
        reader.ReadValueSafe(out byte count);
        reader.ReadValueSafe(out bool catchUp);
        for (int i = 0; i < count; i++)
        {
            reader.ReadValueSafe(out ushort id);
            var s = new NpcGestureState();
            reader.ReadValueSafe(out s.Clip);
            reader.ReadValueSafe(out s.Kind);
            reader.ReadValueSafe(out s.Flags);
            reader.ReadValueSafe(out s.Overlay);
            reader.ReadValueSafe(out s.Strikes);
            if (s.IsEmpty) wanted.Remove(id);
            else wanted[id] = s;
            Show(id, s, catchUp);
        }
    }
}

/// <summary>Per-frame driver of <see cref="NetNpcGestureSync"/> (persistent, hidden).</summary>
public class NetNpcGestureSyncDriver : MonoBehaviour
{
    void Update() => NetNpcGestureSync.Tick();
}

/// <summary>
/// A client's copy of a host NPC, the clip it plays over its controller (lot mp_visuel): the chore pose (work loop,
/// artisan, tool gesture, lighting), the lookout's overlay and the spear thrust, through the solo components
/// (<see cref="NPCChorePose"/>, <see cref="NPCClipOverlay"/>, <see cref="NPCStrikePose"/>). Once added, it is the one that
/// drives the chore pose of the copy (it asks it again every frame, after <see cref="NetNpcPuppet"/>). Added by
/// <see cref="NetNpcGestureSync"/>, never in solo.
/// </summary>
[DisallowMultipleComponent]
public class NetNpcGesture : MonoBehaviour
{
    const float ThrustSeconds = 0.9f;   // NPCDefender

    NpcGestureState state;
    bool hasState, strikeKnown;
    byte playedStrikes, shownOverlay;

    Animator body;
    NetNpcPuppet puppet;
    NPCChorePose chore;
    NPCClipOverlay overlay;
    NPCStrikePose strike;

    public void Show(in NpcGestureState s, bool catchUp)
    {
        if (!strikeKnown)
        {
            // A whole state (arrival, copy built late): no thrust replayed. A change from nothing: a thrust just started.
            strikeKnown = true;
            playedStrikes = catchUp ? s.Strikes : (byte)0;
        }
        state = s;
        hasState = true;
    }

    void LateUpdate()
    {
        if (!hasState) return;
        if (body == null)
        {
            // Not built yet, or built again (a new payload from the host): the components went with the old body.
            chore = null;
            overlay = null;
            strike = null;
            shownOverlay = 0;
            NPCAnimator a = GetComponentInChildren<NPCAnimator>(true);
            body = a != null ? a.GetComponent<Animator>() : null;
            if (body == null) return;
        }
        if (puppet == null) puppet = GetComponent<NetNpcPuppet>();
        if (puppet != null && puppet.IsHidden) return;   // indoors: nothing to play

        AnimationClip clip = NetNpcClips.At(state.Clip);
        if (chore == null && clip != null)
        {
            chore = body.GetComponent<NPCChorePose>();
            if (chore == null) chore = body.gameObject.AddComponent<NPCChorePose>();
        }
        if (chore != null)
            chore.Set(clip, clip != null ? (ChoreKind)state.Kind : ChoreKind.None, (state.Flags & NpcGestureState.FromStart) != 0);

        if (state.Overlay != shownOverlay)
        {
            AnimationClip o = NetNpcClips.At(state.Overlay);
            if (o != null)
            {
                if (overlay == null) overlay = NPCClipOverlay.On(body);
                if (overlay != null) overlay.Play(o);
            }
            else if (overlay != null) overlay.Stop();
            shownOverlay = state.Overlay;
        }

        if (state.Strikes != playedStrikes)
        {
            playedStrikes = state.Strikes;
            AnimationClip thrust = NPCChoreLibrary.SpearThrust;
            if (thrust != null)
            {
                if (strike == null)
                {
                    strike = body.GetComponent<NPCStrikePose>();
                    if (strike == null) strike = body.gameObject.AddComponent<NPCStrikePose>();
                }
                strike.Strike(thrust, ThrustSeconds);
            }
        }
    }

    void OnDestroy()
    {
        if (overlay != null) overlay.Stop();
    }
}
