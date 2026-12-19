using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;

/// <summary>
/// The same NPCs on every machine (lot mp_pnj, ETUDE_MULTIJOUEUR step 3): the host's population, its puppets on the
/// clients. Plugged into <see cref="NetPuppets"/> as <see cref="NetPuppetKind.Npc"/>.
///   - Host: every named NPC of the scene (populated by the AI, the dev cache, a save, newcomers, travelling merchants,
///     the guided-start mentor) is described by its save entry (<see cref="SaveGameManager.CaptureNPCSaveData"/>: name,
///     role, description, colour, home, house, shop catalogue), JSON + gzip; sent again when the role, the description
///     or the catalogue change. Sample: body pose (stand / seated / ground / lying) and seat height, body hidden
///     (indoors, out hunting), work loop (field, wood, hides...).
///   - Client: <see cref="ClientReceivesPopulation"/> stops its own population (WorldNPCPopulator, merchants: no AI,
///     no dev cache); each NPC is built through the save path (<see cref="SaveGameManager.ApplyNPCSaveData"/>, same
///     body, seeded by the name) then turned into a puppet: routine, movement, needs and flight off, kinematic body,
///     position and yaw from the host (<see cref="NetPuppetBody"/>), pose, hiding and work loop applied by
///     <see cref="NetNpcPuppet"/>. Name over the head, Parler / Boutique / Vendre work as before.
///   - Identity: the NPC's name, unique in a world (the save key), now the same on every machine: the dialogue
///     (NetDialogue) keeps using it.
///   - A client talking to an NPC: the host's copy stops and faces that client's avatar (<see cref="HostDialogueHold"/>).
/// Solo: nothing here runs (<see cref="NetSession.IsActive"/> false).
/// </summary>
public static class NetNpcSync
{
    const string LogTag = "[NET][PNJ]";
    const string TemplateNpcName = "Alien Trader";   // NPC_Template's default name: never a villager (SaveGameManager)
    const int PayloadWarnBytes = 5000;

    /// <summary>This machine is a network client: its NPCs come from the host, it generates none.</summary>
    public static bool ClientReceivesPopulation => NetSession.IsClientOnly;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Install()
    {
        NetPuppets.Register(new Source(), new Sink());
    }

    [System.Serializable]
    class Payload
    {
        public NPCSaveData npc;
        public bool merchant;
        /// <summary>The host's body look (<see cref="NPCAppearance.Look"/>), 0: none (lot mp_pnj_tenue).</summary>
        public long look;
    }

    /// <summary>
    /// Host: the look of <paramref name="npc"/>'s body as built here (or as Start will build it). The client dresses its
    /// copy with it, so a role changed after the body was built (keeper, fisher, newcomer...) does not change the copy.
    /// </summary>
    static long LookCode(NPC npc)
    {
        NPCAppearance appearance = npc != null ? npc.GetComponent<NPCAppearance>() : null;
        return appearance != null ? appearance.CurrentLook.Pack() : 0L;
    }

    static bool IsVillager(NPC npc) =>
        npc != null && !string.IsNullOrWhiteSpace(npc.npcName) && npc.npcName != TemplateNpcName;

    static NPC FindNpc(string npcName)
    {
        if (string.IsNullOrEmpty(npcName)) return null;
        foreach (NPC n in Object.FindObjectsByType<NPC>(FindObjectsSortMode.None))
            if (n.npcName == npcName) return n;
        return null;
    }

    // ═════════════════════════ Host ═════════════════════════

    sealed class Parts
    {
        public NPCRoutine Routine;
        public NPCMovement Movement;
        public NPCAnimator Animator;
        public NPCChorePose Chore;
    }

    sealed class Source : INetPuppetSource
    {
        readonly Dictionary<NPC, Parts> parts = new Dictionary<NPC, Parts>();
        Dictionary<string, NPCSaveData> captured;

        public NetPuppetKind Kind => NetPuppetKind.Npc;

        public void BeginScan() { captured = null; }

        public void Scan(List<Object> live)
        {
            foreach (NPC npc in Object.FindObjectsByType<NPC>(FindObjectsSortMode.None))
                if (IsVillager(npc)) live.Add(npc);
            if (parts.Count > 0)
            {
                var dead = new List<NPC>();
                foreach (NPC k in parts.Keys) if (k == null) dead.Add(k);
                foreach (NPC k in dead) parts.Remove(k);
            }
        }

        public Transform TransformOf(Object key) => key is NPC n && n != null ? n.transform : null;

        public int Signature(Object key)
        {
            NPC npc = key as NPC;
            if (npc == null) return 0;
            unchecked
            {
                int h = 17;
                h = h * 31 + (npc.npcName ?? "").GetHashCode();
                h = h * 31 + (npc.npcRole ?? "").GetHashCode();
                h = h * 31 + (npc.npcDescription ?? "").GetHashCode();
                h = h * 31 + npc.npcColor.GetHashCode();
                h = h * 31 + (npc.GetComponent<TravellingMerchant>() != null ? 1 : 0);
                h = h * 31 + LookCode(npc).GetHashCode();
                Shop shop = npc.GetComponent<Shop>();
                if (shop != null && shop.catalog != null)
                    foreach (ShopItem it in shop.catalog)
                        if (it != null) h = h * 31 + (it.itemName ?? "").GetHashCode() + it.price;
                return h;
            }
        }

        public byte[] Payload(Object key)
        {
            NPC npc = key as NPC;
            if (npc == null) return null;
            if (captured == null)
            {
                captured = new Dictionary<string, NPCSaveData>();
                foreach (NPCSaveData d in SaveGameManager.CaptureNPCSaveData())
                    if (d != null && !string.IsNullOrEmpty(d.npcName)) captured[d.npcName] = d;
            }
            if (!captured.TryGetValue(npc.npcName, out NPCSaveData data)) return null;
            // The client needs what builds and shows the NPC: no day log / facts (the AI runs on the host), no needs.
            data.life = null;
            data.hasNeeds = false;
            data.needs = default;
            var p = new Payload { npc = data, merchant = npc.GetComponent<TravellingMerchant>() != null, look = LookCode(npc) };
            byte[] bytes = Zip(JsonUtility.ToJson(p));
            if (bytes.Length > PayloadWarnBytes)
                Debug.LogWarning($"{LogTag} Fiche de {npc.npcName} volumineuse ({bytes.Length} octets).");
            return bytes;
        }

        public void Sample(Object key, ref NetPuppetState s)
        {
            NPC npc = key as NPC;
            if (npc == null) return;
            if (!parts.TryGetValue(npc, out Parts p))
            {
                p = new Parts { Routine = npc.GetComponent<NPCRoutine>(), Movement = npc.GetComponent<NPCMovement>() };
                parts[npc] = p;
            }
            if (p.Animator == null) p.Animator = npc.GetComponentInChildren<NPCAnimator>(true);   // the body is built in Start
            if (p.Chore == null && p.Animator != null) p.Chore = p.Animator.GetComponent<NPCChorePose>();

            byte flags = 0;
            if (p.Animator != null) flags |= (byte)((int)p.Animator.Pose & 3);
            if (p.Routine != null && p.Routine.NetBodyHidden) flags |= 4;
            s.Flags = flags;
            s.A = p.Chore != null ? (byte)p.Chore.LoopKind : (byte)0;
            s.B = p.Animator != null ? (byte)Mathf.Clamp(Mathf.RoundToInt(p.Animator.SeatHeight * 100f), 0, 255) : (byte)0;
        }
    }

    /// <summary>
    /// Host: <paramref name="client"/> took (<paramref name="on"/>) or left the dialogue with <paramref name="npcName"/>
    /// (NetDialogue lock). The NPC stops and turns to that player's avatar, as for the host's own player.
    /// </summary>
    public static void HostDialogueHold(string npcName, ulong client, bool on)
    {
        if (!NetSession.IsHost) return;
        NPC npc = FindNpc(npcName);
        if (npc == null) return;
        NPCMovement movement = npc.GetComponent<NPCMovement>();
        NPCAnimator animator = npc.GetComponentInChildren<NPCAnimator>(true);
        if (on)
        {
            Transform avatar = null;
            foreach (NetworkAvatar a in NetworkAvatar.All)
                if (a != null && a.OwnerClientId == client) { avatar = a.transform; break; }
            if (animator != null) animator.DialogueFocus = avatar;
            if (movement != null) movement.StopMovement();
        }
        else
        {
            if (animator != null) animator.DialogueFocus = null;
            if (movement != null && movement.IsInDialogue) movement.ResumeMovement();
        }
        if (NetPuppets.Verbose)
            Debug.Log($"{LogTag} {npcName} {(on ? "s'arrête pour parler avec" : "reprend sa journée après")} {NetSession.NameOf(client)}.");
    }

    // ═════════════════════════ Client ═════════════════════════

    sealed class Sink : INetPuppetSink
    {
        public NetPuppetKind Kind => NetPuppetKind.Npc;

        public NetPuppetBody Spawn(ushort id, byte[] payload, NetPuppetBody existing)
        {
            Payload p = JsonUtility.FromJson<Payload>(Unzip(payload));
            if (p == null || p.npc == null || string.IsNullOrEmpty(p.npc.npcName)) return null;
            NPC npc = existing != null ? existing.GetComponent<NPC>() : null;
            if (npc != null && npc.npcName != p.npc.npcName) npc = null;
            // The save path builds (or updates) the NPC from its entry, as a loaded game does.
            SaveGameManager.ApplyNPCSaveData(new List<NPCSaveData> { p.npc });
            if (npc == null) npc = FindNpc(p.npc.npcName);
            if (npc == null) return null;
            NetNpcPuppet puppet = npc.GetComponent<NetNpcPuppet>();
            if (puppet == null) puppet = npc.gameObject.AddComponent<NetNpcPuppet>();
            puppet.MakePuppet();
            // The host's look, not one drawn here from the role it has now (lot mp_pnj_tenue).
            NPCAppearance appearance = npc.GetComponent<NPCAppearance>();
            if (appearance != null && NPCAppearance.Look.TryUnpack(p.look, out NPCAppearance.Look look) && appearance.ApplyLook(look))
            {
                puppet.BodyRebuilt();
                if (NetPuppets.Verbose) Debug.Log($"{LogTag} {p.npc.npcName} rhabillé comme chez l'hôte ({look}).");
            }
            NetPuppetBody body = npc.GetComponent<NetPuppetBody>();
            if (body == null) body = npc.gameObject.AddComponent<NetPuppetBody>();
            if (existing == null && NetPuppets.Verbose)
                Debug.Log($"{LogTag} {p.npc.npcName} ({p.npc.npcRole}{(p.merchant ? ", marchand itinérant" : "")}) reçu de l'hôte.");
            return body;
        }

        public void Despawn(NetPuppetBody body)
        {
            if (body == null) return;
            if (NetPuppets.Verbose) Debug.Log($"{LogTag} {body.name} retiré (parti chez l'hôte).");
            Object.Destroy(body.gameObject);
        }

        public void Apply(NetPuppetBody body, in NetPuppetState state)
        {
            NetNpcPuppet puppet = body != null ? body.GetComponent<NetNpcPuppet>() : null;
            if (puppet != null) puppet.Want(state, body.LastPushSnapped);
        }
    }

    // ═════════════════════════ Payload ═════════════════════════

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

/// <summary>
/// Client copy of a host NPC (lot mp_pnj): no life of its own (routine, movement, needs, flight off), the body follows
/// the host (<see cref="NetPuppetBody"/>); pose, seat height, hiding and work loop come from the host's samples.
/// </summary>
[DisallowMultipleComponent]
public class NetNpcPuppet : MonoBehaviour
{
    NPCAnimator animator;
    NPCChorePose chore;
    NPCNameDisplay nameDisplay;
    bool puppet;

    NetPuppetState wanted;
    bool hasWanted, dirty, snapped;
    BodyPose shownPose = BodyPose.Stand;
    float shownSeat = -1f;
    ChoreKind shownChore = ChoreKind.None;
    bool hidden;

    /// <summary>Body hidden like the host's (indoors, away): the gear waits to be shown (NetNpcGear, lot mp_pnj_outils).</summary>
    public bool IsHidden => hidden;
    readonly List<Renderer> hiddenRenderers = new List<Renderer>();
    readonly List<Collider> hiddenColliders = new List<Collider>();
    readonly List<Behaviour> pausedBehaviours = new List<Behaviour>();

    /// <summary>Turns the local NPC off (idempotent): the host lives its life.</summary>
    public void MakePuppet()
    {
        if (puppet) return;
        puppet = true;
        NPCRoutine routine = GetComponent<NPCRoutine>();
        if (routine != null) { routine.StopAllCoroutines(); routine.enabled = false; }
        Disable<NPCMovement>();
        Disable<NPCNeeds>();
        Disable<NPCThreatResponse>();
        TravellingMerchant merchant = GetComponent<TravellingMerchant>();
        if (merchant != null) { merchant.StopAllCoroutines(); merchant.enabled = false; }
        UnityEngine.AI.NavMeshAgent agent = GetComponent<UnityEngine.AI.NavMeshAgent>();
        if (agent != null) agent.enabled = false;
        Rigidbody rb = GetComponent<Rigidbody>();
        if (rb == null) rb = gameObject.AddComponent<Rigidbody>();
        rb.isKinematic = true;
        rb.useGravity = false;
        rb.interpolation = RigidbodyInterpolation.None;
        rb.constraints = RigidbodyConstraints.FreezeRotation;
    }

    /// <summary>
    /// The body was built again with the host's look (lot mp_pnj_tenue): the old one is gone, so pose, seat, work loop
    /// and hiding are applied anew to the new one.
    /// </summary>
    public void BodyRebuilt()
    {
        animator = null;
        chore = null;
        if (hidden) SetHidden(false);   // gives back the collider and the name; the new body is hidden again below
        shownPose = BodyPose.Stand;
        shownSeat = -1f;
        shownChore = ChoreKind.None;
        dirty = hasWanted;
    }

    void Disable<T>() where T : Behaviour
    {
        T b = GetComponent<T>();
        if (b != null) b.enabled = false;
    }

    internal void Want(in NetPuppetState s, bool snap)
    {
        wanted = s;
        hasWanted = true;
        dirty = true;
        snapped |= snap;
    }

    void Update()
    {
        if (!hasWanted || !dirty) return;
        if (animator == null) animator = GetComponentInChildren<NPCAnimator>(true);
        if (animator == null) return;   // body not built yet (NPCAppearance.Start): next frame
        if (nameDisplay == null) nameDisplay = GetComponent<NPCNameDisplay>();
        dirty = false;

        bool hide = (wanted.Flags & 4) != 0;
        if (hide != hidden) SetHidden(hide);

        var pose = (BodyPose)(wanted.Flags & 3);
        float seat = wanted.B / 100f;
        if (pose != shownPose || !Mathf.Approximately(seat, shownSeat))
        {
            animator.SetPose(pose, seat);
            shownPose = pose;
            shownSeat = seat;
        }

        var kind = (ChoreKind)wanted.A;
        if (kind != shownChore)
        {
            if (chore == null)
            {
                chore = animator.GetComponent<NPCChorePose>();
                if (chore == null && kind != ChoreKind.None) chore = animator.gameObject.AddComponent<NPCChorePose>();
            }
            if (chore != null)
            {
                AnimationClip clip = kind != ChoreKind.None ? NPCChoreLibrary.ClipFor(kind) : null;
                chore.Set(clip, clip != null ? kind : ChoreKind.None);
            }
            shownChore = kind;
        }

        if (snapped) { animator.Teleported(); snapped = false; }
    }

    /// <summary>As NPCRoutine.HideBody on the host: no renderer, no collider, paused animation, no name.</summary>
    void SetHidden(bool on)
    {
        hidden = on;
        if (on)
        {
            hiddenRenderers.Clear();
            foreach (Renderer r in GetComponentsInChildren<Renderer>())
                if (r.enabled) { r.enabled = false; hiddenRenderers.Add(r); }
            hiddenColliders.Clear();
            foreach (Collider c in GetComponentsInChildren<Collider>())
                if (c.enabled) { c.enabled = false; hiddenColliders.Add(c); }
            pausedBehaviours.Clear();
            Pause<NPCAnimator>();
            Pause<Animator>();
            Pause<NPCNameDisplay>();
            return;
        }
        foreach (Renderer r in hiddenRenderers) if (r != null) r.enabled = true;
        foreach (Collider c in hiddenColliders) if (c != null) c.enabled = true;
        foreach (Behaviour b in pausedBehaviours) if (b != null) b.enabled = true;
        hiddenRenderers.Clear();
        hiddenColliders.Clear();
        pausedBehaviours.Clear();
        if (animator != null) animator.Teleported();
    }

    void Pause<T>() where T : Behaviour
    {
        foreach (T b in GetComponentsInChildren<T>())
            if (b.enabled) { b.enabled = false; pausedBehaviours.Add(b); }
    }
}
