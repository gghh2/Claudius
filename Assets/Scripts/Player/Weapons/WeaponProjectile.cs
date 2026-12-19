using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Common flight of the thrown spear and the arrow: integrated by hand (no Rigidbody), a ray
/// per frame (thin, fast objects never tunnel), gravity reduced for game feel. On impact: a
/// live animal is struck (<see cref="WeaponHits.Strike"/>) and the projectile sticks in it and
/// follows it (falls to the ground if the body disappears); scenery: it sticks in; an NPC or a
/// moving body: it drops at its feet. Once at rest it may be picked up (E, <see cref="HuntInteraction"/>).
/// Its picture is the subclass's model (<see cref="BuildModel"/>, from <see cref="HeldWeaponProps"/>),
/// else a primitive shaft.
/// </summary>
public abstract class WeaponProjectile : MonoBehaviour
{
    static readonly List<WeaponProjectile> active = new List<WeaponProjectile>();
    static readonly RaycastHit[] hits = new RaycastHit[16];

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { active.Clear(); nextNetId = 1; }

    const float MaxFlightSeconds = 5f;
    const float GravityFactor = 0.45f;

    Vector3 velocity;
    Vector3 launchPoint;
    float damage;
    bool headshotBonus;
    HuntTarget shooter;
    Transform owner;
    float flightTime;
    Transform stuckTo;
    Vector3 stuckLocalPos;
    Quaternion stuckLocalRot;
    bool wasStuckToSomething;
    /// <summary>Network id (lot mp_requetes_2): given by the host to its projectiles at rest, copied by the clients.</summary>
    uint netId;
    /// <summary>A network client's copy of a host projectile at rest (<see cref="NetApply"/>): picked up through the host.</summary>
    bool netCopy;
    /// <summary>A network client's own projectile, come to rest: handed to the host's world (its copy comes back).</summary>
    bool netSent;
    bool takePending;
    static uint nextNetId = 1;

    public bool Flying { get; private set; }
    public bool AtRest { get { return !Flying; } }
    /// <summary>Can be picked up (at rest and not broken).</summary>
    public bool Recoverable { get; protected set; }

    /// <summary>Label of the E prompt (« Ramasser la flèche »).</summary>
    public abstract string PickUpLabel { get; }
    protected abstract float Length { get; }
    protected abstract float Thickness { get; }
    protected abstract Color Tint { get; }
    /// <summary>Called on impact (anything): decides <see cref="Recoverable"/>.</summary>
    protected abstract void OnLanded(bool hitAnimal);
    /// <summary>Gives the item back to the player who picks it up (<paramref name="who"/>), with his toast.</summary>
    protected abstract void GiveBack(PlayerIdentity who);
    /// <summary>The model in projectile space (point at the origin, shaft toward −Z), inactive; null = primitive shaft.</summary>
    protected virtual GameObject BuildModel() => null;

    /// <summary>At rest and recoverable within <paramref name="radius"/> of <paramref name="position"/>, nearest first.</summary>
    public static WeaponProjectile Nearest(Vector3 position, float radius)
    {
        WeaponProjectile best = null;
        float bestSq = radius * radius;
        for (int i = 0; i < active.Count; i++)
        {
            WeaponProjectile p = active[i];
            if (p == null || !p.AtRest || !p.Recoverable) continue;
            float d = (p.transform.position - position).sqrMagnitude;
            if (d < bestSq) { bestSq = d; best = p; }
        }
        return best;
    }

    protected static T Create<T>(string name) where T : WeaponProjectile
    {
        var go = new GameObject(name);
        T p = go.AddComponent<T>();
        p.BuildVisual();
        return p;
    }

    void BuildVisual()
    {
        GameObject model = BuildModel();
        if (model != null)
        {
            model.transform.SetParent(transform, false);
            model.SetActive(true);
            return;
        }
        GameObject shaft = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        shaft.name = "Shaft";
        Object.Destroy(shaft.GetComponent<Collider>());
        shaft.transform.SetParent(transform, false);
        // Cylinder: 2 m tall along Y; lay it along Z, tip at the origin (it sticks by the tip).
        shaft.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        shaft.transform.localScale = new Vector3(Thickness, Length * 0.5f, Thickness);
        shaft.transform.localPosition = new Vector3(0f, 0f, -Length * 0.5f);
        var r = shaft.GetComponent<Renderer>();
        if (r != null) r.material.color = Tint;
    }

    public void Launch(Vector3 position, Vector3 initialVelocity, float hitDamage, bool headshot, HuntTarget by, Transform ignoreRoot)
    {
        transform.position = position;
        transform.rotation = Quaternion.LookRotation(initialVelocity);
        velocity = initialVelocity;
        launchPoint = position;
        damage = hitDamage;
        headshotBonus = headshot;
        shooter = by;
        owner = ignoreRoot;
        Flying = true;
        flightTime = 0f;
    }

    void OnEnable() { active.Add(this); }

    void OnDisable() { active.Remove(this); }

    void Update()
    {
        if (Flying) Fly(Time.deltaTime);
    }

    void LateUpdate()
    {
        if (Flying || !wasStuckToSomething) return;
        if (stuckTo == null)
        {
            // The body it was in is gone (carcass sunk or removed): it falls where it was.
            wasStuckToSomething = false;
            DropToGround(transform.position);
            return;
        }
        transform.SetPositionAndRotation(stuckTo.TransformPoint(stuckLocalPos), stuckTo.rotation * stuckLocalRot);
    }

    void Fly(float dt)
    {
        if (dt <= 0f) return;
        flightTime += dt;
        Vector3 from = transform.position;
        Vector3 step = velocity * dt;
        velocity += Physics.gravity * GravityFactor * dt;

        RaycastHit hit;
        if (FirstHit(from, step, out hit)) { Impact(hit); return; }

        transform.position = from + step;
        if (velocity.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(velocity);
        if (flightTime > MaxFlightSeconds) Land(false, null, transform.position, true);
    }

    bool FirstHit(Vector3 from, Vector3 step, out RaycastHit best)
    {
        best = default(RaycastHit);
        float dist = step.magnitude;
        if (dist < 0.0001f) return false;
        int n = Physics.RaycastNonAlloc(from, step / dist, hits, dist, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float bestDist = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            Collider c = hits[i].collider;
            if (owner != null && c.transform.IsChildOf(owner)) continue;
            if (c.transform.IsChildOf(transform)) continue;
            if (hits[i].distance < bestDist) { bestDist = hits[i].distance; best = hits[i]; }
        }
        return bestDist < float.MaxValue;
    }

    void Impact(RaycastHit hit)
    {
        transform.position = hit.point;
        CreatureLife life = WeaponHits.AnimalOf(hit.collider);
        if (life != null)
        {
            StrikeResult r = WeaponHits.Strike(life, hit.point, launchPoint, damage, headshotBonus, shooter);
            WeaponFx.Impact(hit.point, hit.normal, hit.collider, r != StrikeResult.Immune);
            Land(true, r == StrikeResult.Immune ? null : life.transform, hit.point, r == StrikeResult.Immune);
            return;
        }

        WeaponFx.Impact(hit.point, hit.normal, hit.collider, false);
        bool moving = hit.rigidbody != null || hit.collider.GetComponentInParent<CharacterController>() != null
                      || hit.collider.GetComponentInParent<NPC>() != null || hit.collider.GetComponentInParent<CreatureBrain>() != null;
        Land(false, null, hit.point, moving);
    }

    /// <summary>Stops: sticks in <paramref name="into"/> (animal), in the scenery, or drops to the ground.</summary>
    void Land(bool hitAnimal, Transform into, Vector3 point, bool drop)
    {
        Flying = false;
        OnLanded(hitAnimal);
        if (!Recoverable) { Destroy(gameObject, 0.6f); return; }

        if (drop) { DropToGround(point); SendPlaceIfClient(null); return; }
        // Sinks a little into what it hit.
        transform.position = point + transform.forward * Mathf.Min(0.25f, Length * 0.2f);
        if (into != null)
        {
            stuckTo = into;
            wasStuckToSomething = true;
            stuckLocalPos = into.InverseTransformPoint(transform.position);
            stuckLocalRot = Quaternion.Inverse(into.rotation) * transform.rotation;
        }
        SendPlaceIfClient(into);
    }

    void DropToGround(Vector3 near)
    {
        Vector3 ground = near;
        RaycastHit hit;
        if (Physics.Raycast(near + Vector3.up * 3f, Vector3.down, out hit, 50f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            ground = hit.point;
        Vector3 flat = transform.forward;
        flat.y = 0f;
        if (flat.sqrMagnitude < 0.0001f) flat = Vector3.forward;
        // Lying on the ground, centred on the drop point.
        transform.rotation = Quaternion.LookRotation(flat.normalized);
        transform.position = ground + Vector3.up * Thickness + flat.normalized * (Length * 0.5f);
    }

    /// <summary>Picked up by the player (E): the item goes back to the inventory / hand.</summary>
    /// <summary>
    /// World request (ADR 0003, <see cref="RequestFeedback"/>): <paramref name="who"/> picks the projectile up.
    /// World: the projectile (gone). Character: the arrow into the bag, or the spear back in the thrower's hands.
    /// </summary>
    public bool TryPickUp(PlayerIdentity who)
    {
        if (who == null || !AtRest || !Recoverable || netSent) return false;
        if (netCopy) return WorldRequests.Routes(who) && SendTake(who);   // a network client: the host's projectile
        Recoverable = false;
        GiveBack(who);
        Destroy(gameObject);
        return true;
    }

    // ───────────────────────── Network (lot mp_requetes_2) ─────────────────────────
    // A projectile at rest is world: anyone may pick it up. Its flight stays the shooter's (each machine flies its own);
    // once a client's projectile comes to rest it is handed to the host (« projectile.place », kind, item, pose, the
    // animal it is stuck in), the host's projectiles at rest are mirrored to the clients (NetWorldObjects), and a client
    // picks one up by a request (« projectile.take »). Solo and host: nothing here runs.

    const string PlaceRequest = "projectile.place", TakeRequest = "projectile.take";
    const byte KindArrow = 0, KindSpear = 1;
    /// <summary>A client hands over a projectile this far from his avatar at most (bow range) (m).</summary>
    const float RemotePlaceReach = 150f;
    /// <summary>A client picks up a projectile this close to his avatar at most (m).</summary>
    const float RemoteTakeReach = 5f;
    /// <summary>Seconds the client's own projectile stays after the host took it over (its copy comes meanwhile).</summary>
    const float HandOverSeconds = 1f;

    /// <summary>The item of the projectile (an arrow's kind of arrow); null for none.</summary>
    protected virtual string NetItem { get => null; set { } }
    /// <summary>Seconds a projectile handed over by a client lasts on the host's ground (0: until picked up).</summary>
    protected virtual float NetLifeSeconds => 0f;

    byte NetKind => this is ThrownSpear ? KindSpear : KindArrow;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void RegisterRequests()
    {
        WorldRequests.Register(PlaceRequest, HostPlace);
        WorldRequests.Register(TakeRequest, HostTake);
    }

    static WeaponProjectile Make(byte kind, string item)
    {
        WeaponProjectile p = kind == KindSpear ? (WeaponProjectile)Create<ThrownSpear>("ThrownSpear") : Create<Arrow>("Arrow");
        p.NetItem = item;
        p.Flying = false;
        p.Recoverable = true;
        return p;
    }

    /// <summary>Client: its projectile came to rest (recoverable): the host's world gets it, its copy replaces this one.</summary>
    void SendPlaceIfClient(Transform into)
    {
        if (netCopy || !NetWorldRequests.CanSend) return;
        NetPuppetBody body = into != null ? into.GetComponentInParent<NetPuppetBody>() : null;
        netSent = true;
        Quaternion r = transform.rotation;
        Vector3 p = transform.position;
        var args = new RequestArgs().I(NetKind).I(body != null ? body.Id : 0).S(NetItem ?? "")
            .F(p.x).F(p.y).F(p.z).F(r.x).F(r.y).F(r.z).F(r.w);
        WorldRequests.Send(PlaceRequest, args, reply =>
        {
            if (this == null) return;
            if (reply.Ok) Destroy(gameObject, HandOverSeconds);
            else netSent = false;   // refused or lost: it stays this machine's own, as before
        });
    }

    /// <summary>Host: args (kind, creature network id or 0; item; position x, y, z, rotation x, y, z, w).</summary>
    static void HostPlace(RequestActor actor, RequestArgs args, RequestReply reply)
    {
        var pos = new Vector3(args.Float(0), args.Float(1), args.Float(2));
        var rot = new Quaternion(args.Float(3), args.Float(4), args.Float(5), args.Float(6));
        if (!actor.Within(pos, RemotePlaceReach)) { reply.Refuse(null); return; }
        WeaponProjectile p = Make((byte)args.Int(0), args.Str(0));
        p.transform.SetPositionAndRotation(pos, rot.normalized);
        CreatureBrain brain = args.Int(1) != 0 ? NetPuppets.HostKeyOf((ushort)args.Int(1)) as CreatureBrain : null;
        if (brain != null)
        {
            p.stuckTo = brain.transform;
            p.wasStuckToSomething = true;
            p.stuckLocalPos = brain.transform.InverseTransformPoint(pos);
            p.stuckLocalRot = Quaternion.Inverse(brain.transform.rotation) * p.transform.rotation;
        }
        if (p.NetLifeSeconds > 0f) Destroy(p.gameObject, p.NetLifeSeconds);
        reply.Done();
        NetWorldObjects.MarkDirty();
    }

    bool SendTake(PlayerIdentity who)
    {
        if (takePending) return false;
        takePending = true;
        WorldRequests.Send(TakeRequest, new RequestArgs().I((int)netId), reply =>
        {
            if (this != null) takePending = false;
            if (reply.Ok)
            {
                if (this != null)
                {
                    Recoverable = false;
                    GiveBack(who);   // this machine's player: the arrow in his bag, the spear in his hands, his toast
                    Destroy(gameObject);
                }
                else if (reply.Result.Int(0) == KindArrow && who != null && who.Inventory != null)
                    who.Inventory.AddItem(string.IsNullOrEmpty(reply.Result.Str(0)) ? WeaponCatalog.Arrow : reply.Result.Str(0), 1, "");
            }
            WorldRequests.Show(reply);
        });
        return true;
    }

    /// <summary>Host: args (network id). Result: kind; item.</summary>
    static void HostTake(RequestActor actor, RequestArgs args, RequestReply reply)
    {
        uint id = (uint)args.Int(0);
        WeaponProjectile p = active.Find(x => x != null && x.netId == id && x.AtRest && x.Recoverable);
        if (p == null) { reply.Refuse("Quelqu'un l'a déjà ramassé.", NotificationType.Info); return; }
        if (!actor.Within(p.transform.position, RemoteTakeReach)) { reply.Refuse(null); return; }
        p.Recoverable = false;
        reply.Result.I(p.NetKind).S(p.NetItem ?? "");
        Destroy(p.gameObject);
        reply.Done();
        NetWorldObjects.MarkDirty();
    }

    /// <summary>One projectile at rest in the host's world.</summary>
    [System.Serializable]
    public class NetEntry
    {
        public uint id;
        public byte kind;
        public string item;
        public Vector3 position;
        public Quaternion rotation;
    }

    /// <summary>Host: every projectile at rest that may be picked up (ids given on first sight).</summary>
    internal static List<NetEntry> NetCapture()
    {
        var list = new List<NetEntry>();
        foreach (WeaponProjectile p in active)
        {
            if (p == null || p.netCopy || !p.AtRest || !p.Recoverable) continue;
            if (p.netId == 0) p.netId = nextNetId++;
            list.Add(new NetEntry { id = p.netId, kind = p.NetKind, item = p.NetItem ?? "", position = p.transform.position, rotation = p.transform.rotation });
        }
        return list;
    }

    /// <summary>Client: the host's projectiles at rest, as copies (kept by id); this machine's own in flight stay.</summary>
    internal static void NetApply(List<NetEntry> list)
    {
        var byId = new Dictionary<uint, WeaponProjectile>();
        foreach (WeaponProjectile p in active) if (p != null && p.netCopy) byId[p.netId] = p;
        var seen = new HashSet<uint>();
        if (list != null)
            foreach (NetEntry e in list)
            {
                if (e == null) continue;
                seen.Add(e.id);
                if (!byId.TryGetValue(e.id, out WeaponProjectile p))
                {
                    p = Make(e.kind, e.item);
                    p.netId = e.id;
                    p.netCopy = true;
                }
                p.transform.SetPositionAndRotation(e.position, e.rotation);
            }
        foreach (KeyValuePair<uint, WeaponProjectile> kv in byId)
            if (!seen.Contains(kv.Key) && kv.Value != null) Destroy(kv.Value.gameObject);
    }
}

