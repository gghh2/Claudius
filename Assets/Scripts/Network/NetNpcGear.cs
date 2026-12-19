using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// What an NPC carries, as the host's copy shows it (lot mp_pnj_outils): the world tool in the fist or put away on it
/// (belt, back: outil_dos), the guard's spears (right hand, left hand at the night watch), the fight's spear, the
/// lantern, the back rack (spear, bow, rod, basket). The chore's own tool in hand (basket, rod...) comes with the work
/// loop already (<see cref="NetNpcPuppet"/>). 10 bytes on the wire, sent when it changes.
/// </summary>
public struct NpcGearState
{
    public const byte Lantern = 1, SpearRight = 2, SpearLeft = 4, ToolInHand = 8, ToolStowed = 16;

    public byte Flags;
    /// <summary>A bit per <see cref="BackItem"/> on the back rack (<see cref="NPCBackGear.Mask"/>).</summary>
    public ushort Back;
    /// <summary><see cref="ToolKind"/> of the world tool shown (None: none).</summary>
    public byte ToolKind;
    /// <summary>Network id of that tool (<see cref="WorldTools.NetId"/>): its own model (another broom of the pack...).</summary>
    public uint Tool;

    public bool Has(byte flag) => (Flags & flag) != 0;
    public bool IsEmpty => Flags == 0 && Back == 0 && ToolKind == 0 && Tool == 0;
    public bool SameAs(in NpcGearState o) => Flags == o.Flags && Back == o.Back && ToolKind == o.ToolKind && Tool == o.Tool;
}

/// <summary>
/// The NPCs' gear and the laid tools in a network session (lot mp_pnj_outils, next to <see cref="NetPuppets"/>):
///   - host: every 0.2 s, what each replicated NPC (<see cref="NetPuppets.HostIdOf"/>) carries
///     (<see cref="NpcGearState"/>, read from its routine, its back rack, its defender); every 0.25 s, where every laid
///     tool is (<see cref="WorldTools.NetCapture"/>). Only the changes are sent (reliable), to the clients in the game;
///   - a client in the game scene says « hello » (once per scene): it gets every NPC's gear that is not empty and every
///     tool away from its place, then the changes;
///   - client: the gear is kept by NPC id until its copy exists, then shown by <see cref="NetNpcGear"/> with the solo
///     display code (same models, same bones); the tools by <see cref="WorldTools.NetApply"/>.
/// Named messages, no NetworkObject, no prefab. Solo: <see cref="NetSession.IsActive"/> is false, nothing runs.
/// </summary>
public static class NetNpcGearSync
{
    const string GearMessage = "claudius.npcgear";
    const string ToolsMessage = "claudius.worldtools";
    const string HelloMessage = "claudius.npcgear.hello";
    const string LogTag = "[NET][PNJ]";

    const float GearInterval = 0.2f, ToolsInterval = 0.25f, NpcListInterval = 1f, ClientSweepInterval = 0.25f;
    const int GearBatchMax = 100;   // 10 bytes each
    const int ToolsBatchMax = 60;   // 5 to 21 bytes each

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
        driver = new GameObject("NetNpcGearSync");
        driver.hideFlags = HideFlags.HideInHierarchy;
        Object.DontDestroyOnLoad(driver);
        driver.AddComponent<NetNpcGearSyncDriver>();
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
        cmm.RegisterNamedMessageHandler(GearMessage, OnGear);
        cmm.RegisterNamedMessageHandler(ToolsMessage, OnTools);
        cmm.RegisterNamedMessageHandler(HelloMessage, OnHello);
    }

    // ═════════════════════════ Host ═════════════════════════

    sealed class Parts
    {
        public NPC Npc;
        public NPCRoutine Routine;
        public NPCDefender Defender;
        public NPCAnimator Animator;
    }

    static readonly List<Parts> npcs = new List<Parts>();
    static readonly Dictionary<ushort, NpcGearState> sentGear = new Dictionary<ushort, NpcGearState>();
    static readonly Dictionary<uint, NetToolState> sentTools = new Dictionary<uint, NetToolState>();
    static readonly HashSet<ulong> ready = new HashSet<ulong>();
    static readonly HashSet<ushort> seenIds = new HashSet<ushort>();
    static readonly List<ushort> goneIds = new List<ushort>();
    static readonly List<NetToolState> toolScratch = new List<NetToolState>();
    static readonly List<KeyValuePair<ushort, NpcGearState>> gearChanges = new List<KeyValuePair<ushort, NpcGearState>>();
    static readonly List<NetToolState> toolChanges = new List<NetToolState>();
    static float nextGear, nextTools, nextNpcList;

    static void ResetHost()
    {
        npcs.Clear();
        sentGear.Clear();
        sentTools.Clear();
        ready.Clear();
        nextGear = nextTools = nextNpcList = 0f;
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
        if (now >= nextGear)
        {
            nextGear = now + GearInterval;
            CollectGearChanges();
            if (gearChanges.Count > 0) foreach (ulong c in ready) SendGear(nm, c, gearChanges);
        }
        if (now >= nextTools)
        {
            nextTools = now + ToolsInterval;
            CollectToolChanges();
            if (toolChanges.Count > 0) foreach (ulong c in ready) SendTools(nm, c, toolChanges);
        }
    }

    static void RefreshNpcs()
    {
        npcs.RemoveAll(p => p.Npc == null);
        foreach (NPC npc in Object.FindObjectsByType<NPC>(FindObjectsSortMode.None))
        {
            bool known = false;
            foreach (Parts p in npcs) if (p.Npc == npc) { known = true; break; }
            if (known) continue;
            npcs.Add(new Parts { Npc = npc, Routine = npc.GetComponent<NPCRoutine>(), Defender = npc.GetComponent<NPCDefender>() });
        }
    }

    /// <summary>What <paramref name="p"/>'s NPC carries now (host).</summary>
    static NpcGearState Capture(Parts p)
    {
        var s = new NpcGearState();
        NPCRoutine r = p.Routine;
        NPCBackGear rack = null;
        if (r != null)
        {
            if (r.LanternShown) s.Flags |= NpcGearState.Lantern;
            if (r.NetGuardSpearShown) s.Flags |= NpcGearState.SpearRight;
            if (r.NetGuardSpearLeftShown) s.Flags |= NpcGearState.SpearLeft;
            LaidTool tool = r.NetToolShown(out bool stowed);
            if (tool != null)
            {
                s.Flags |= stowed ? NpcGearState.ToolStowed : NpcGearState.ToolInHand;
                s.ToolKind = (byte)tool.Kind;
                s.Tool = WorldTools.NetId(tool);
            }
            rack = r.NetBackGear;
        }
        if (p.Defender != null && p.Defender.IsEngaged) s.Flags |= NpcGearState.SpearRight;   // the fight's spear (NPCStrikePose)
        if (rack == null)
        {
            if (p.Animator == null) p.Animator = p.Npc.GetComponentInChildren<NPCAnimator>(true);
            if (p.Animator != null) rack = p.Animator.GetComponent<NPCBackGear>();
        }
        if (rack != null) s.Back = (ushort)(rack.Mask & 0xFFFF);
        return s;
    }

    static void CollectGearChanges()
    {
        gearChanges.Clear();
        seenIds.Clear();
        foreach (Parts p in npcs)
        {
            if (p.Npc == null) continue;
            ushort id = NetPuppets.HostIdOf(p.Npc);
            if (id == 0) continue;   // not replicated (yet)
            seenIds.Add(id);
            NpcGearState s = Capture(p);
            bool had = sentGear.TryGetValue(id, out NpcGearState prev);
            if (had ? s.SameAs(prev) : s.IsEmpty) continue;
            sentGear[id] = s;
            gearChanges.Add(new KeyValuePair<ushort, NpcGearState>(id, s));
        }
        // Gone NPCs: their id may be given to another one, which starts empty.
        goneIds.Clear();
        foreach (ushort id in sentGear.Keys) if (!seenIds.Contains(id)) goneIds.Add(id);
        foreach (ushort id in goneIds)
        {
            sentGear.Remove(id);
            gearChanges.Add(new KeyValuePair<ushort, NpcGearState>(id, default));
        }
    }

    static void CollectToolChanges()
    {
        toolChanges.Clear();
        if (!WorldTools.NetReady) return;
        WorldTools.NetCapture(toolScratch);
        foreach (NetToolState s in toolScratch)
        {
            bool had = sentTools.TryGetValue(s.Id, out NetToolState prev);
            if (had ? s.SameAs(prev) : s.Place == NetToolPlace.Home) continue;
            sentTools[s.Id] = s;
            toolChanges.Add(s);
        }
    }

    static void SendGear(NetworkManager nm, ulong client, List<KeyValuePair<ushort, NpcGearState>> list)
    {
        for (int start = 0; start < list.Count; start += GearBatchMax)
        {
            int n = Mathf.Min(GearBatchMax, list.Count - start);
            using (var w = new FastBufferWriter(4 + n * 10, Allocator.Temp))
            {
                w.WriteValueSafe((byte)n);
                for (int i = start; i < start + n; i++)
                {
                    NpcGearState s = list[i].Value;
                    w.WriteValueSafe(list[i].Key);
                    w.WriteValueSafe(s.Flags);
                    w.WriteValueSafe(s.Back);
                    w.WriteValueSafe(s.ToolKind);
                    w.WriteValueSafe(s.Tool);
                }
                nm.CustomMessagingManager.SendNamedMessage(GearMessage, client, w, NetworkDelivery.ReliableFragmentedSequenced);
            }
        }
    }

    static void SendTools(NetworkManager nm, ulong client, List<NetToolState> list)
    {
        for (int start = 0; start < list.Count; start += ToolsBatchMax)
        {
            int n = Mathf.Min(ToolsBatchMax, list.Count - start);
            using (var w = new FastBufferWriter(4 + n * 21, Allocator.Temp))
            {
                w.WriteValueSafe((byte)n);
                for (int i = start; i < start + n; i++)
                {
                    NetToolState s = list[i];
                    w.WriteValueSafe(s.Id);
                    w.WriteValueSafe((byte)s.Place);
                    if (s.Place != NetToolPlace.Dropped) continue;
                    w.WriteValueSafe(s.Ground.x);
                    w.WriteValueSafe(s.Ground.y);
                    w.WriteValueSafe(s.Ground.z);
                    w.WriteValueSafe(s.Yaw);
                }
                nm.CustomMessagingManager.SendNamedMessage(ToolsMessage, client, w, NetworkDelivery.ReliableFragmentedSequenced);
            }
        }
    }

    /// <summary>A client is in the game scene: everything that is not at rest, then the changes.</summary>
    static void OnHello(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || !nm.IsServer || sender == NetworkManager.ServerClientId) return;
        ready.Add(sender);
        if (!SceneNames.IsGameActive) return;
        RefreshNpcs();
        CollectGearChanges();
        CollectToolChanges();
        // The changes found now go to the clients already in; the newcomer gets the whole state below.
        foreach (ulong c in ready) if (c != sender && gearChanges.Count > 0) SendGear(nm, c, gearChanges);
        foreach (ulong c in ready) if (c != sender && toolChanges.Count > 0) SendTools(nm, c, toolChanges);
        gearChanges.Clear();
        foreach (var kv in sentGear) if (!kv.Value.IsEmpty) gearChanges.Add(kv);
        if (gearChanges.Count > 0) SendGear(nm, sender, gearChanges);
        toolChanges.Clear();
        foreach (NetToolState s in sentTools.Values) if (s.Place != NetToolPlace.Home) toolChanges.Add(s);
        if (toolChanges.Count > 0) SendTools(nm, sender, toolChanges);
        if (NetPuppets.Verbose)
            Debug.Log($"{LogTag} {NetSession.NameOf(sender)} reçoit l'équipement de {gearChanges.Count} PNJ et {toolChanges.Count} outil(s) déplacé(s).");
        gearChanges.Clear();
        toolChanges.Clear();
    }

    // ═════════════════════════ Client ═════════════════════════

    static readonly Dictionary<ushort, NpcGearState> wanted = new Dictionary<ushort, NpcGearState>();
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
            WorldTools.Prepare();   // the registry (the routines that build it are off on a client)
            using (var w = new FastBufferWriter(8, Allocator.Temp))
            {
                w.WriteValueSafe((byte)1);
                nm.CustomMessagingManager.SendNamedMessage(HelloMessage, NetworkManager.ServerClientId, w);
            }
        }
        float now = Time.unscaledTime;
        if (now < nextSweep || wanted.Count == 0) return;
        nextSweep = now + ClientSweepInterval;
        // An NPC built after its gear arrived, or built again (new payload): shown now.
        foreach (var kv in wanted) Show(kv.Key, kv.Value);
    }

    static void Show(ushort id, in NpcGearState s)
    {
        NetPuppetBody body = NetPuppets.ClientBody(id);
        if (body == null) return;
        NetNpcGear gear = body.GetComponent<NetNpcGear>();
        if (gear == null)
        {
            if (s.IsEmpty) return;
            gear = body.gameObject.AddComponent<NetNpcGear>();
        }
        gear.Show(s);
    }

    static void OnGear(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || nm.IsServer || !SceneNames.IsGameActive) return;
        reader.ReadValueSafe(out byte count);
        for (int i = 0; i < count; i++)
        {
            reader.ReadValueSafe(out ushort id);
            var s = new NpcGearState();
            reader.ReadValueSafe(out s.Flags);
            reader.ReadValueSafe(out s.Back);
            reader.ReadValueSafe(out s.ToolKind);
            reader.ReadValueSafe(out s.Tool);
            if (s.IsEmpty) wanted.Remove(id);
            else wanted[id] = s;
            Show(id, s);
        }
    }

    static void OnTools(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || nm.IsServer || !SceneNames.IsGameActive) return;
        reader.ReadValueSafe(out byte count);
        for (int i = 0; i < count; i++)
        {
            var s = new NetToolState();
            reader.ReadValueSafe(out s.Id);
            reader.ReadValueSafe(out byte place);
            s.Place = (NetToolPlace)place;
            if (s.Place == NetToolPlace.Dropped)
            {
                reader.ReadValueSafe(out float x);
                reader.ReadValueSafe(out float y);
                reader.ReadValueSafe(out float z);
                reader.ReadValueSafe(out s.Yaw);
                s.Ground = new Vector3(x, y, z);
            }
            WorldTools.NetApply(s);
        }
    }
}

/// <summary>Per-frame driver of <see cref="NetNpcGearSync"/> (persistent, hidden).</summary>
public class NetNpcGearSyncDriver : MonoBehaviour
{
    void Update() => NetNpcGearSync.Tick();
}

/// <summary>
/// A client's copy of a host NPC, its gear (lot mp_pnj_outils): the same models in the same bones as on the host, built
/// by the solo code (<see cref="WorldTools.BuildHeld(LaidTool)"/>, <see cref="NPCChoreTools.Attach"/>,
/// <see cref="BackGear.Place"/> on the slots of <see cref="BackGearProps"/>, <see cref="NPCChoreTools.BuildSpear"/>,
/// the back rack <see cref="NPCBackGear"/>, the lantern of <see cref="NPCLanterns"/>), rebuilt when the host's
/// <see cref="NpcGearState"/> changes. No logic: nothing is reserved, taken or put back here. Added by
/// <see cref="NetNpcGearSync"/>, never in solo.
/// </summary>
[DisallowMultipleComponent]
public class NetNpcGear : MonoBehaviour
{
    NpcGearState state;
    bool dirty, bound;

    Animator body;
    NetNpcPuppet puppet;
    NPCRoutine routine;
    NPCBackGear rack;

    GameObject tool;
    uint toolId;
    byte toolKind;
    bool toolStowed;
    GameObject spearRight, spearLeft;
    bool spearRightFailed, spearLeftFailed;

    public void Show(in NpcGearState s)
    {
        if (s.SameAs(state) && !dirty) return;
        state = s;
        dirty = true;
        if (routine == null) routine = GetComponent<NPCRoutine>();
        if (routine != null) routine.NetShowLantern(s.Has(NpcGearState.Lantern));   // the pool swings and lights it
    }

    void LateUpdate()
    {
        if (bound && body == null)
        {
            // The body was built again (a new payload from the host): the props went with the old bones.
            bound = false;
            tool = spearRight = spearLeft = null;
            spearRightFailed = spearLeftFailed = false;
            rack = null;
            dirty = true;
        }
        if (!dirty) return;
        if (body == null)
        {
            NPCAnimator a = GetComponentInChildren<NPCAnimator>(true);
            body = a != null ? a.GetComponent<Animator>() : null;
            if (body == null) return;   // the body is not built yet (NPCAppearance.Start): next frame
            bound = true;
        }
        if (puppet == null) puppet = GetComponent<NetNpcPuppet>();
        if (puppet != null && puppet.IsHidden) return;   // indoors: shown when it comes out (a model built now would show)
        dirty = false;
        RebuildTool();
        spearRight = ShowSpear(spearRight, ref spearRightFailed, state.Has(NpcGearState.SpearRight), HumanBodyBones.RightHand);
        spearLeft = ShowSpear(spearLeft, ref spearLeftFailed, state.Has(NpcGearState.SpearLeft), HumanBodyBones.LeftHand);
        if (state.Back != 0 || rack != null)
        {
            if (rack == null) rack = NPCBackGear.For(body);
            if (rack != null)
                foreach (BackItem item in System.Enum.GetValues(typeof(BackItem)))
                    if ((int)item < 16) rack.Set(item, (state.Back & (1 << (int)item)) != 0);
        }
    }

    /// <summary>The world tool in the fist or put away on the NPC, as NPCRoutine.Tools.cs places it.</summary>
    void RebuildTool()
    {
        bool stowed = state.Has(NpcGearState.ToolStowed);
        bool want = state.Has(NpcGearState.ToolInHand) || stowed;
        if (tool != null && want && toolId == state.Tool && toolKind == state.ToolKind && toolStowed == stowed) return;
        if (tool != null) Destroy(tool);
        tool = null;
        if (!want) return;
        toolId = state.Tool;
        toolKind = state.ToolKind;
        toolStowed = stowed;
        var kind = (ToolKind)state.ToolKind;
        LaidTool laid = WorldTools.NetFind(state.Tool);
        GameObject model = laid != null ? WorldTools.BuildHeld(laid) : WorldTools.BuildHeld(kind);
        if (model == null) return;
        bool placed;
        if (stowed)
        {
            BackGearProps props = BackGearProps.Load();
            BackGearProps.Slot slot = props != null && WorldTools.StowSlot(kind, out BackItem item) ? props.Find(item, true) : null;
            placed = slot != null && BackGear.Place(model, body, slot);
        }
        else placed = NPCChoreTools.Attach(model, body, HumanBodyBones.RightHand);
        if (!placed) { Destroy(model); return; }
        model.SetActive(true);
        tool = model;
    }

    /// <summary>The guard's (or the fight's) spear at rest in <paramref name="hand"/>, as NPCRoutine.Arms.cs builds it.</summary>
    GameObject ShowSpear(GameObject spear, ref bool failed, bool on, HumanBodyBones hand)
    {
        if (on && spear == null && !failed)
        {
            spear = NPCChoreTools.BuildSpear();
            if (spear == null || !NPCChoreTools.Attach(spear, body, hand))
            {
                if (spear != null) Destroy(spear);
                spear = null;
                failed = true;
            }
        }
        if (spear != null && spear.activeSelf != on) spear.SetActive(on);
        return spear;
    }

    void OnDestroy()
    {
        if (tool != null) Destroy(tool);
        if (spearRight != null) Destroy(spearRight);
        if (spearLeft != null) Destroy(spearLeft);
        if (routine != null) routine.NetShowLantern(false);
    }
}
