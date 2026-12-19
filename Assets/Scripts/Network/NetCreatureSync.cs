using System.Collections;
using System.Collections.Generic;
using System.Text;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// The same animals on every machine (lot mp_faune, ETUDE_MULTIJOUEUR step 3): the host's fauna, its puppets on the
/// clients. Plugged into <see cref="NetPuppets"/> as <see cref="NetPuppetKind.Creature"/>.
///   - Host: the ecosystem runs there only, its live bubble around EVERY player (<see cref="AddRemoteAnchors"/>:
///     the other players' avatars) and its « nearest player » questions see them too (<see cref="NearerRemotePlayer"/>:
///     carcasses, recolonisation). Every creature of the scene (CreatureBrain: wild, pen beasts, raiders, hand-placed
///     ones) is described (species, wild / pen, size, record id, age) and sampled: alive / dead, Speed, playback rate,
///     Sleep / Eat / Display, Attack and Hit counters. Each remote player's avatar carries a
///     <see cref="NetRemotePlayerTarget"/>: the creatures see, flee, charge and bite that player like the host's own.
///   - Client: no ecosystem (EcosystemManager not created), the creatures placed in Game.unity and the pens' beasts are
///     removed at load (one hidden copy per species kept as a template), the pens are switched off; each host creature
///     is built from that template or the species prefab and made a puppet (brain, locomotion, perception, pen beast
///     off; bound to a copy of its record for the reads: species, size, alive). The animator follows the samples.
///   - Blows: a client's arrow / spear / blade on a puppet goes to the host (« strike »: animal id, point, damage,
///     head), checked there (animal alive, striker's avatar within <see cref="StrikeReach"/> m, damage capped), applied
///     with the remote player as attacker (the animal flees from or charges him); the host answers « killed ».
///   - Bites: a creature biting a remote player's target sends him « bite » (animal id, species): his own vitals take
///     it (<see cref="PlayerVitals.TakeBite"/>: damage by species, grace, knock-back).
///   - Carcass: the dead animal stays on the host (Carcass) and in the snapshots until it is eaten or far away; the
///     client shows it lying (death clip, or a fall on the side). While the host's carcass can be butchered (flag 16 of
///     the sample), the client's copy carries a <see cref="Carcass"/> copy: its player butchers it by a request to the
///     host (<see cref="CarcassInteraction"/>, lot mp_requetes_2).
/// Brachiosaurs stay immune to human blows on both sides. Solo: nothing here runs (no session).
/// </summary>
public static class NetCreatureSync
{
    const string StrikeMessage = "claudius.creature.strike";
    const string ResultMessage = "claudius.creature.result";
    const string BiteMessage = "claudius.creature.bite";
    const string LogTag = "[NET][FAUNE]";

    /// <summary>A blow is accepted when the striker's avatar stands this close to the animal (m): bow and throw range.</summary>
    public const float StrikeReach = 150f;
    /// <summary>Largest blow accepted from a client (bite units; the strongest weapon doubled by a head shot).</summary>
    const float MaxStrikeDamage = 30f;
    const float TargetsInterval = 1f;

    static readonly int SpeedParam = Animator.StringToHash("Speed");
    static readonly int SleepParam = Animator.StringToHash("Sleep");
    static readonly int EatParam = Animator.StringToHash("Eat");
    static readonly int DisplayParam = Animator.StringToHash("Display");

    static CustomMessagingManager registered;
    static GameObject driver;
    static float nextTargets;

    /// <summary>This machine is a network client: its animals come from the host, it spawns none.</summary>
    public static bool ClientReceivesFauna => NetSession.IsClientOnly;

    internal static bool Verbose => GlobalDebugManager.IsDebugEnabled(DebugSystem.Creature);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        registered = null;
        driver = null;
        nextTargets = 0f;
        templates.Clear();
        templateRoot = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Install()
    {
        NetPuppets.Register(new Source(), new Sink());
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        if (driver != null) return;
        driver = new GameObject("NetCreatureSync");
        driver.hideFlags = HideFlags.HideInHierarchy;
        Object.DontDestroyOnLoad(driver);
        driver.AddComponent<NetCreatureSyncDriver>();
    }

    /// <summary>Called every frame by <see cref="NetCreatureSyncDriver"/>.</summary>
    internal static void Tick()
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null) { registered = null; return; }
        if (registered != nm.CustomMessagingManager)
        {
            registered = nm.CustomMessagingManager;
            registered.RegisterNamedMessageHandler(StrikeMessage, OnStrike);
            registered.RegisterNamedMessageHandler(ResultMessage, OnResult);
            registered.RegisterNamedMessageHandler(BiteMessage, OnBite);
        }
        if (!nm.IsServer || !SceneNames.IsGameActive || Time.unscaledTime < nextTargets) return;
        nextTargets = Time.unscaledTime + TargetsInterval;
        foreach (NetworkAvatar a in NetworkAvatar.All)
        {
            if (!IsRemote(a) || a.GetComponent<NetRemotePlayerTarget>() != null) continue;
            a.gameObject.AddComponent<NetRemotePlayerTarget>().ClientId = a.OwnerClientId;
            if (Verbose) Debug.Log($"{LogTag} {a.PlayerName} devient une cible pour la faune de l'hôte.");
        }
    }

    static bool IsRemote(NetworkAvatar a) => a != null && a.IsSpawned && a.OwnerClientId != NetworkManager.ServerClientId;

    static float FlatSqr(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x, dz = a.z - b.z;
        return dx * dx + dz * dz;
    }

    // ═════════════════════════ Host: anchors ═════════════════════════

    /// <summary>Network host: adds the other players' avatar positions (the ecosystem's live bubble). Solo: nothing.</summary>
    public static void AddRemoteAnchors(List<Vector3> into)
    {
        if (!NetSession.IsHost || into == null) return;
        foreach (NetworkAvatar a in NetworkAvatar.All)
            if (IsRemote(a)) into.Add(a.transform.position);
    }

    /// <summary>
    /// Network host: replaces <paramref name="position"/> by a remote player's avatar closer to <paramref name="from"/>
    /// (or by the nearest one when <paramref name="found"/> is false). True when it did. Solo: false, untouched.
    /// </summary>
    public static bool NearerRemotePlayer(Vector3 from, ref Vector3 position, bool found)
    {
        if (!NetSession.IsHost) return false;
        float best = found ? FlatSqr(position, from) : float.MaxValue;
        bool changed = false;
        foreach (NetworkAvatar a in NetworkAvatar.All)
        {
            if (!IsRemote(a)) continue;
            float d = FlatSqr(a.transform.position, from);
            if (d < best) { best = d; position = a.transform.position; changed = true; }
        }
        return changed;
    }

    static NetworkAvatar AvatarOf(ulong client)
    {
        foreach (NetworkAvatar a in NetworkAvatar.All)
            if (a != null && a.IsSpawned && a.OwnerClientId == client) return a;
        return null;
    }

    // ═════════════════════════ Host: replication ═════════════════════════

    [System.Serializable]
    class Payload
    {
        public int species;
        public bool domestic;
        public bool bound;
        public string name;
        public Vector3 scale;
        public int recordId;
        public float ageDays;
        public float lifespanDays;
    }

    sealed class Parts
    {
        public CreatureLife Life;
        public CreatureLocomotion Locomotion;
        public Animator Animator;
        public HashSet<int> Params;
    }

    static Parts PartsOf(GameObject go)
    {
        var p = new Parts
        {
            Life = go.GetComponent<CreatureLife>(),
            Locomotion = go.GetComponent<CreatureLocomotion>(),
            Animator = go.GetComponentInChildren<Animator>(),
            Params = new HashSet<int>()
        };
        if (p.Animator != null && p.Animator.runtimeAnimatorController != null)
            foreach (AnimatorControllerParameter ap in p.Animator.parameters) p.Params.Add(ap.nameHash);
        return p;
    }

    sealed class Source : INetPuppetSource
    {
        readonly Dictionary<CreatureBrain, Parts> parts = new Dictionary<CreatureBrain, Parts>();

        public NetPuppetKind Kind => NetPuppetKind.Creature;

        public void BeginScan() { }

        public void Scan(List<Object> live)
        {
            if (ClientReceivesFauna) return;
            foreach (CreatureBrain b in Object.FindObjectsByType<CreatureBrain>(FindObjectsSortMode.None))
                if (b != null && b.gameObject.activeInHierarchy && b.GetComponent<NetPuppetBody>() == null) live.Add(b);
            if (parts.Count > 0)
            {
                var gone = new List<CreatureBrain>();
                foreach (CreatureBrain k in parts.Keys) if (k == null) gone.Add(k);
                foreach (CreatureBrain k in gone) parts.Remove(k);
            }
        }

        public Transform TransformOf(Object key) => key is CreatureBrain b && b != null ? b.transform : null;

        public int Signature(Object key)
        {
            CreatureBrain b = key as CreatureBrain;
            if (b == null) return 0;
            CreatureLife life = b.GetComponent<CreatureLife>();
            Vector3 s = b.transform.localScale * 50f;
            unchecked
            {
                int h = 17;
                h = h * 31 + (b.name ?? "").GetHashCode();
                h = h * 31 + Mathf.RoundToInt(s.x) * 7 + Mathf.RoundToInt(s.y) * 13 + Mathf.RoundToInt(s.z) * 19;
                h = h * 31 + (life != null && life.IsBound ? 1 : 0);
                h = h * 31 + (b.GetComponent<DomesticAnimal>() != null ? 1 : 0);
                return h;
            }
        }

        public byte[] Payload(Object key)
        {
            CreatureBrain b = key as CreatureBrain;
            if (b == null) return null;
            CreatureLife life = b.GetComponent<CreatureLife>();
            bool bound = life != null && life.IsBound;
            var p = new Payload
            {
                species = (int)(bound ? life.Species : CreatureSpecies.Identify(b)),
                domestic = b.GetComponent<DomesticAnimal>() != null,
                bound = bound,
                name = b.name,
                scale = b.transform.localScale,
                recordId = bound ? life.Record.id : 0,
                ageDays = bound ? life.Record.ageDays : 0f,
                lifespanDays = bound ? life.Record.lifespanDays : 0f
            };
            return Encoding.UTF8.GetBytes(JsonUtility.ToJson(p));
        }

        public void Sample(Object key, ref NetPuppetState s)
        {
            CreatureBrain b = key as CreatureBrain;
            if (b == null) return;
            if (!parts.TryGetValue(b, out Parts p)) { p = PartsOf(b.gameObject); parts[b] = p; }
            byte flags = 0;
            if (p.Life != null && p.Life.IsDead)
            {
                flags |= 1;
                Carcass carcass = b.GetComponent<Carcass>();
                if (carcass != null && carcass.CanButcher) flags |= 16;   // butcherable: the clients offer « Dépecer »
            }
            Animator a = p.Animator;
            if (a != null && a.isActiveAndEnabled)
            {
                if (p.Params.Contains(SleepParam) && a.GetBool(SleepParam)) flags |= 2;
                if (p.Params.Contains(EatParam) && a.GetBool(EatParam)) flags |= 4;
                if (p.Params.Contains(DisplayParam) && a.GetBool(DisplayParam)) flags |= 8;
                if (p.Params.Contains(SpeedParam)) s.A = (byte)Mathf.Clamp(Mathf.RoundToInt(a.GetFloat(SpeedParam) * 10f), 0, 255);
                s.B = (byte)Mathf.Clamp(Mathf.RoundToInt(a.speed * 50f), 0, 255);
            }
            s.Flags = flags;
            int attacks = p.Locomotion != null ? p.Locomotion.NetAttacks : 0;
            int hits = p.Life != null ? p.Life.NetHits : 0;
            s.C = (ushort)(attacks | (hits << 8));
        }
    }

    // ═════════════════════════ Client: building the puppets ═════════════════════════

    static readonly Dictionary<int, GameObject> templates = new Dictionary<int, GameObject>();
    static GameObject templateRoot;

    static int TemplateKey(CreatureSpeciesId species, bool domestic) => (int)species * 2 + (domestic ? 1 : 0);

    /// <summary>
    /// Client entering Game: the pens are switched off, the scene's creatures (hand-placed, pen beasts) removed —
    /// the host's ones arrive as puppets — and one hidden copy per species is kept to build them.
    /// </summary>
    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode != LoadSceneMode.Single) return;
        templates.Clear();
        templateRoot = null;
        if (scene.name != SceneNames.Game || !ClientReceivesFauna) return;

        foreach (DomesticPen pen in Object.FindObjectsByType<DomesticPen>(FindObjectsSortMode.None)) pen.enabled = false;
        templateRoot = new GameObject("NetCreatureTemplates");
        templateRoot.SetActive(false);
        SceneManager.MoveGameObjectToScene(templateRoot, scene);
        int removed = 0;
        foreach (CreatureBrain b in Object.FindObjectsByType<CreatureBrain>(FindObjectsSortMode.None))
        {
            if (b == null) continue;
            int key = TemplateKey(CreatureSpecies.Identify(b), b.GetComponent<DomesticAnimal>() != null);
            if (!templates.ContainsKey(key))
            {
                GameObject copy = Object.Instantiate(b.gameObject, templateRoot.transform);
                copy.name = b.name;
                copy.transform.localScale = b.transform.localScale;
                templates[key] = copy;
            }
            Object.Destroy(b.gameObject);
            removed++;
        }
        Debug.Log($"{LogTag} Client : faune locale retirée ({removed} créature(s) de la scène), celle de l'hôte arrive.");
    }

    static GameObject TemplateFor(CreatureSpeciesId species, bool domestic, out EcosystemSpeciesProfile profile)
    {
        EcosystemConfig config = EcosystemConfig.Load();
        profile = config != null ? config.Profile(species) : null;
        if (templates.TryGetValue(TemplateKey(species, domestic), out GameObject t) && t != null) return t;
        if (profile != null && profile.prefab != null) return profile.prefab;
        if (templates.TryGetValue(TemplateKey(species, !domestic), out t) && t != null) return t;
        return null;
    }

    sealed class Sink : INetPuppetSink
    {
        public NetPuppetKind Kind => NetPuppetKind.Creature;

        public NetPuppetBody Spawn(ushort id, byte[] payload, NetPuppetBody existing)
        {
            Payload p = JsonUtility.FromJson<Payload>(Encoding.UTF8.GetString(payload));
            if (p == null) return null;
            if (existing != null)
            {
                existing.name = p.name;
                existing.transform.localScale = p.scale;
                return existing;
            }
            var species = (CreatureSpeciesId)p.species;
            GameObject source = TemplateFor(species, p.domestic, out EcosystemSpeciesProfile profile);
            if (source == null)
            {
                Debug.LogWarning($"{LogTag} {p.name} ({species}) : aucun modèle chez le client, animal non montré.");
                return null;
            }

            // Built under an inactive holder: nothing of the copy wakes before it is a puppet.
            var holder = new GameObject("NetCreatureHolder");
            holder.SetActive(false);
            GameObject go = Object.Instantiate(source, holder.transform);
            go.name = p.name;
            Strip(go);
            CreatureLife life = go.GetComponent<CreatureLife>();
            if (life == null) life = go.AddComponent<CreatureLife>();
            life.NetPuppet = true;
            go.transform.SetParent(null, false);
            SceneManager.MoveGameObjectToScene(go, SceneManager.GetActiveScene());
            Object.Destroy(holder);
            go.transform.localScale = p.scale;
            go.SetActive(true);
            foreach (CreatureHuntTarget t in go.GetComponents<CreatureHuntTarget>()) t.enabled = false;   // re-added by a pen beast's Awake

            if (p.bound && profile != null)
            {
                EcosystemSpeciesProfile used = p.domestic ? profile.CloneAsDomestic() : profile;
                var record = new AnimalRecord
                {
                    id = p.recordId,
                    species = species,
                    territoryId = -1,
                    ageDays = p.ageDays,
                    lifespanDays = p.lifespanDays,
                    health = 1f,
                    position = go.transform.position,
                    hasPosition = true
                };
                life.Bind(record, used, null, p.scale.y);
                go.transform.localScale = p.scale;   // the host's size, not a regrowth
            }

            go.AddComponent<NetCreaturePuppet>();
            NetPuppetBody body = go.AddComponent<NetPuppetBody>();
            if (Verbose) Debug.Log($"{LogTag} {p.name} ({species}{(p.domestic ? ", bête d'enclos" : "")}) reçu de l'hôte.");
            return body;
        }

        public void Despawn(NetPuppetBody body)
        {
            if (body != null) Object.Destroy(body.gameObject);
        }

        public void Apply(NetPuppetBody body, in NetPuppetState state)
        {
            NetCreaturePuppet puppet = body != null ? body.GetComponent<NetCreaturePuppet>() : null;
            if (puppet != null) puppet.Apply(state, body);
        }
    }

    /// <summary>The copy has no life of its own: brain, legs, senses, pen beast and prey marker off, no physics.</summary>
    static void Strip(GameObject go)
    {
        Disable<CreatureBrain>(go);
        Disable<CreatureLocomotion>(go);
        Disable<CreaturePerception>(go);
        Disable<DomesticAnimal>(go);
        Disable<CreatureHuntTarget>(go);
        foreach (UnityEngine.AI.NavMeshAgent agent in go.GetComponentsInChildren<UnityEngine.AI.NavMeshAgent>(true)) agent.enabled = false;
        foreach (Rigidbody rb in go.GetComponentsInChildren<Rigidbody>(true))
        {
            rb.isKinematic = true;
            rb.useGravity = false;
            rb.interpolation = RigidbodyInterpolation.None;
        }
    }

    static void Disable<T>(GameObject go) where T : Behaviour
    {
        foreach (T b in go.GetComponents<T>()) b.enabled = false;
    }

    // ═════════════════════════ Blows: client → host ═════════════════════════

    /// <summary>
    /// Client: a weapon blow on a puppet (<see cref="WeaponHits.Strike"/>). Sent to the host, which applies it;
    /// the hit is shown at once, the kill when the host confirms it.
    /// </summary>
    public static StrikeResult ClientStrike(CreatureLife life, Vector3 point, Vector3 origin, float damage, bool headshotBonus)
    {
        NetPuppetBody body = life != null ? life.GetComponent<NetPuppetBody>() : null;
        NetworkManager nm = NetWorldTime.Manager;
        if (body == null || nm == null || life.IsDead) return StrikeResult.NotAnimal;
        bool head = headshotBonus && WeaponHits.IsHeadshot(life, point);
        using (var w = new FastBufferWriter(64, Allocator.Temp))
        {
            w.WriteValueSafe(body.Id);
            w.WriteValueSafe(point);
            w.WriteValueSafe(origin);
            w.WriteValueSafe(damage);
            w.WriteValueSafe(head);
            nm.CustomMessagingManager.SendNamedMessage(StrikeMessage, NetworkManager.ServerClientId, w);
        }
        var hit = new DamageInfo(head ? damage * 2f : damage, DamageSourceKind.Player, null, point, origin) { headshot = head };
        PlayerWeapon weapon = PlayerRegistry.LocalWeapon;
        if (weapon != null) weapon.RaiseHit(hit, life);
        return StrikeResult.Hurt;
    }

    static void OnStrike(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || !nm.IsServer) return;
        reader.ReadValueSafe(out ushort id);
        reader.ReadValueSafe(out Vector3 point);
        reader.ReadValueSafe(out Vector3 origin);
        reader.ReadValueSafe(out float damage);
        reader.ReadValueSafe(out bool head);

        CreatureBrain brain = NetPuppets.HostKeyOf(id) as CreatureBrain;
        CreatureLife life = brain != null ? brain.GetComponent<CreatureLife>() : null;
        NetworkAvatar avatar = AvatarOf(sender);
        if (life == null || !life.IsBound || life.IsDead || avatar == null) return;
        if ((avatar.transform.position - life.transform.position).sqrMagnitude > StrikeReach * StrikeReach)
        {
            Debug.LogWarning($"{LogTag} Coup de {NetSession.NameOf(sender)} sur {brain.name} refusé : trop loin.");
            return;
        }
        if (WeaponCatalog.IsHumanProof(life.Species)) return;   // the brachiosaur: no human blow, ever
        var hit = new DamageInfo(Mathf.Clamp(damage, 0f, MaxStrikeDamage), DamageSourceKind.Player,
                                 avatar.GetComponent<NetRemotePlayerTarget>(), point, origin) { headshot = head };
        if (head) hit.amount = Mathf.Min(hit.amount * 2f, MaxStrikeDamage);
        CreatureSpeciesId species = life.Species;
        bool killed = life.TakeDamage(hit);
        if (Verbose)
            Debug.Log($"{LogTag} {NetSession.NameOf(sender)} touche {brain.name} ({hit.amount:0.00}{(head ? ", tête" : "")})" + (killed ? " : abattu" : ""));
        using (var w = new FastBufferWriter(8, Allocator.Temp))
        {
            w.WriteValueSafe(id);
            w.WriteValueSafe((byte)species);
            w.WriteValueSafe(killed);
            nm.CustomMessagingManager.SendNamedMessage(ResultMessage, sender, w);
        }
    }

    static void OnResult(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || nm.IsServer) return;
        reader.ReadValueSafe(out ushort id);
        reader.ReadValueSafe(out byte species);
        reader.ReadValueSafe(out bool killed);
        if (!killed) return;
        NetPuppetBody body = NetPuppets.ClientBody(id);
        CreatureLife life = body != null ? body.GetComponent<CreatureLife>() : null;
        if (life != null) WeaponHits.OnKilled(life, (CreatureSpeciesId)species);
    }

    // ═════════════════════════ Bites: host → client ═════════════════════════

    /// <summary>Host: <paramref name="biter"/> closes its jaws on the remote player <paramref name="client"/>.</summary>
    internal static void HostBite(ulong client, CreatureBrain biter)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || !nm.IsServer || client == NetworkManager.ServerClientId) return;
        using (var w = new FastBufferWriter(8, Allocator.Temp))
        {
            w.WriteValueSafe(NetPuppets.HostIdOf(biter));
            w.WriteValueSafe((byte)CreatureSpecies.Identify(biter));
            nm.CustomMessagingManager.SendNamedMessage(BiteMessage, client, w);
        }
        if (Verbose) Debug.Log($"{LogTag} {(biter != null ? biter.name : "?")} mord {NetSession.NameOf(client)}.");
    }

    static void OnBite(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || nm.IsServer) return;
        reader.ReadValueSafe(out ushort id);
        reader.ReadValueSafe(out byte species);
        PlayerVitals vitals = PlayerRegistry.LocalVitals;
        if (vitals == null) return;
        NetPuppetBody body = NetPuppets.ClientBody(id);
        CreatureBrain brain = body != null ? body.GetComponent<CreatureBrain>() : null;
        if (brain != null) vitals.TakeBite(brain);
        else vitals.TakeDamage(PlayerVitals.BiteDamage((CreatureSpeciesId)species), DamageCause.CreatureBite);
    }
}

/// <summary>Per-frame driver of <see cref="NetCreatureSync"/> (persistent, hidden).</summary>
public class NetCreatureSyncDriver : MonoBehaviour
{
    void Update() => NetCreatureSync.Tick();
}

/// <summary>
/// Host: a remote player as seen by the creatures (lot mp_faune), on his avatar. Same rank as the host's own player
/// (priority 10, tracked to the end); a bite is sent to him (<see cref="NetCreatureSync"/>).
/// </summary>
public class NetRemotePlayerTarget : HuntTarget
{
    const float AimHeight = 1.2f;

    public ulong ClientId { get; set; }

    public override int Priority => 10;
    public override bool IsPlayer => true;
    public override bool IsHuntable
    {
        get
        {
            if (!NetSession.IsHost || !isActiveAndEnabled) return false;
            NetPlayerDowned downed = NetPlayerDowned.Of(ClientId);
            return downed == null || !downed.IsDown;
        }
    }
    public override Vector3 AimPoint => transform.position + Vector3.up * AimHeight;

    public override bool OnBitten(CreatureBrain biter)
    {
        if (!IsHuntable) return false;
        NetCreatureSync.HostBite(ClientId, biter);
        return true;
    }
}

/// <summary>
/// Client copy of a host creature (lot mp_faune): the animator follows the host's samples (Speed, playback rate,
/// Sleep / Eat / Display, Attack and Hit when their counters move), death shown once (clip, or a fall on the side).
/// </summary>
[DisallowMultipleComponent]
public class NetCreaturePuppet : MonoBehaviour
{
    static readonly int SpeedParam = Animator.StringToHash("Speed");
    static readonly int SleepParam = Animator.StringToHash("Sleep");
    static readonly int EatParam = Animator.StringToHash("Eat");
    static readonly int DisplayParam = Animator.StringToHash("Display");
    static readonly int AttackParam = Animator.StringToHash("Attack");
    static readonly int HitParam = Animator.StringToHash("Hit");
    static readonly int DeadParam = Animator.StringToHash("Dead");
    const float FallSeconds = 0.8f;

    Animator animator;
    readonly HashSet<int> animatorParams = new HashSet<int>();
    bool initialised, shownDead;
    byte lastAttacks, lastHits;
    NetPuppetBody puppetBody;
    float hostRate = 1f;

    /// <summary>
    /// The host plays the clip at its own rate (rate 1): Speed is then the clip speed of the motion, so the copy takes
    /// it from the motion it shows (feet in step with the smoothed body, lot mp_lissage). Faster than its clip (a
    /// chase, a ridden gait), the host's Speed and rate are kept.
    /// </summary>
    bool SpeedFromMotion => hostRate <= 1.01f;

    void Awake()
    {
        animator = GetComponentInChildren<Animator>();
        if (animator != null && animator.runtimeAnimatorController != null)
            foreach (AnimatorControllerParameter p in animator.parameters) animatorParams.Add(p.nameHash);
    }

    bool Has(int hash) => animatorParams.Contains(hash);

    internal void Apply(in NetPuppetState s, NetPuppetBody body)
    {
        byte attacks = (byte)(s.C & 0xFF), hits = (byte)(s.C >> 8);
        bool dead = (s.Flags & 1) != 0;
        if (dead)
        {
            if (!shownDead) ShowDeath(body, body.LastPushSnapped || !initialised);
            SyncCarcass((s.Flags & 16) != 0, body);
        }
        else if (animator != null)
        {
            hostRate = s.B / 50f;
            if (Has(SpeedParam) && !SpeedFromMotion) animator.SetFloat(SpeedParam, s.A / 10f);
            animator.speed = hostRate;
            if (Has(SleepParam)) animator.SetBool(SleepParam, (s.Flags & 2) != 0);
            if (Has(EatParam)) animator.SetBool(EatParam, (s.Flags & 4) != 0);
            if (Has(DisplayParam)) animator.SetBool(DisplayParam, (s.Flags & 8) != 0);
            if (initialised && attacks != lastAttacks && Has(AttackParam)) animator.SetTrigger(AttackParam);
            if (initialised && hits != lastHits && Has(HitParam)) animator.SetTrigger(HitParam);
        }
        lastAttacks = attacks;
        lastHits = hits;
        initialised = true;
    }

    Carcass carcass;

    /// <summary>
    /// The host's carcass can be butchered: a <see cref="Carcass"/> copy offers it here (lot mp_requetes_2); no longer
    /// (butchered by anyone): the copy is marked, big game turns to remains.
    /// </summary>
    void SyncCarcass(bool butcherable, NetPuppetBody body)
    {
        if (butcherable)
        {
            if (carcass != null || body == null) return;
            CreatureLife life = GetComponent<CreatureLife>();
            CreatureSpeciesId species = life != null && life.IsBound ? life.Species : CreatureSpecies.Identify(GetComponent<CreatureBrain>());
            carcass = Carcass.AddNetCopy(gameObject, species, body.Id);
        }
        else if (carcass != null && !carcass.Butchered) carcass.NetMarkButchered();
    }

    void Update()
    {
        if (!initialised || shownDead || animator == null || !Has(SpeedParam) || !SpeedFromMotion) return;
        if (puppetBody == null) puppetBody = GetComponent<NetPuppetBody>();
        if (puppetBody == null) return;
        animator.SetFloat(SpeedParam, puppetBody.DisplaySpeed / CreatureRig.BodyScale(transform));
    }

    /// <summary>As CreatureLife.Die on the host: no collider, no cry, the death clip or a fall on the side.</summary>
    void ShowDeath(NetPuppetBody body, bool atOnce)
    {
        shownDead = true;
        CreatureLife life = GetComponent<CreatureLife>();
        if (life != null) life.NetSetDead();
        CreatureVoice voice = GetComponent<CreatureVoice>();
        if (voice != null) voice.AmbientEnabled = false;
        foreach (Collider c in GetComponents<Collider>()) c.enabled = false;
        if (animator != null && Has(DeadParam))
        {
            animator.speed = 1f;
            if (Has(SleepParam)) animator.SetBool(SleepParam, false);
            if (Has(EatParam)) animator.SetBool(EatParam, false);
            if (Has(DisplayParam)) animator.SetBool(DisplayParam, false);
            if (Has(SpeedParam)) animator.SetFloat(SpeedParam, 0f);
            animator.SetTrigger(DeadParam);
            return;
        }
        if (body != null) body.HoldRotation = true;   // the body keeps its roll; the host still moves it (settling)
        StartCoroutine(FallOver(atOnce ? 0f : FallSeconds));
    }

    IEnumerator FallOver(float duration)
    {
        Quaternion start = transform.rotation;
        Quaternion end = Quaternion.AngleAxis(Random.value < 0.5f ? 85f : -85f, transform.forward) * start;
        for (float t = 0f; t < duration; t += Time.deltaTime)
        {
            float k = t / duration;
            transform.rotation = Quaternion.Slerp(start, end, k * k);
            yield return null;
        }
        transform.rotation = end;
        if (animator != null) animator.speed = 0f;
    }
}
