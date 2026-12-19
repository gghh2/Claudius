using UnityEngine;

/// <summary>
/// A pack beast as a mount (user decision of 2026-12-16 « monture »). Two world requests, the host will call them for a
/// client (ADR 0003):
///   - <see cref="TryMount"/>: checks (its owner, grown, sound, saddled, nobody on it, not in deep water, within reach)
///     then applies (the rider sits on it, <see cref="CreatureBrain.SetRider"/>; it is led by him too);
///   - <see cref="Dismount"/>: the rider gets off on the ground beside it (<see cref="DismountPointFor"/>); it follows him.
/// While ridden, its rider steers it (<see cref="SetRideInput"/>: a direction, walk or trot):
///   - walk and trot are its own Walk and Run clips played faster (<see cref="rideWalkRate"/>, <see cref="trotClipRate"/>:
///     at the pack beast's scale 1.8, about 1 m/s and 4 m/s, user decision of 2026-12-16);
///   - endurance: the trot drains it (<see cref="trotSeconds"/>), the walk and the rest bring it back
///     (<see cref="recoverSeconds"/>); winded, it walks until <see cref="WindedUntil"/>;
///   - it does not swim: it will not step into water deeper than <see cref="WadeFraction"/> of its back's height;
///   - it throws its rider off only when badly hurt (user decision of 2026-12-16): a single blow of more than
///     <see cref="ThrowBlowShare"/> of its health, or its health falling under <see cref="ThrowHealthBelow"/>; a lighter
///     blow makes it shy (it bolts a moment, the rider stays on). Also when it loses its footing in deep water, or dead.
/// Being ridden is not saved: a game saved in the saddle loads with the rider on the ground beside it
/// (<see cref="PlayerRiding.SavePositionOf"/>), the beast led by him (DomesticBeastState.ownerLed).
/// </summary>
public partial class DomesticAnimal
{
    [Header("Monture")]
    [Tooltip("Au pas : le clip Walk joué à cette cadence (vitesse = cadence × vitesse du clip × échelle).")]
    [SerializeField] float rideWalkRate = 2f;
    // Renamed from rideTrotRate (2.6, ≈ 3 m/s) so that the prefab's saved value gives way to the new default.
    [Tooltip("Au trot : le clip Run joué à cette cadence (3,5 ≈ 4 m/s à l'échelle 1,8).")]
    [SerializeField] float trotClipRate = 3.5f;
    [Tooltip("Virage monté : multiple de la vitesse de rotation de l'espèce.")]
    [SerializeField] float rideTurnMultiplier = 4f;
    [Tooltip("Secondes de trot d'une endurance pleine à vide.")]
    [SerializeField] float trotSeconds = 45f;
    [Tooltip("Secondes au pas ou à l'arrêt pour retrouver toute son endurance.")]
    [SerializeField] float recoverSeconds = 60f;

    /// <summary>Winded: back to the trot from this endurance.</summary>
    public const float WindedUntil = 0.35f;
    /// <summary>A single blow taking more than this share of its full health throws the rider off.</summary>
    public const float ThrowBlowShare = 0.25f;
    /// <summary>Health under which a blow throws the rider off.</summary>
    public const float ThrowHealthBelow = 0.3f;
    /// <summary>Deepest water it steps into, as a share of its back's height above its feet.</summary>
    const float WadeFraction = 0.55f;
    /// <summary>Mounting reach (m, flat, at scale 1) from its centre.</summary>
    const float MountReach = 3.5f;
    /// <summary>The seat is this share of the saddle's height below its top (horn and cantle stand higher).</summary>
    const float SeatBelowTop = 0.3f;
    const float WaterProbeAhead = 1.3f;
    const float RiderClearRadius = 0.35f, RiderClearHeight = 1.7f;
    const string SaddleName = "Saddle";

    GameObject rider;
    float rideStamina = 1f;
    bool winded;
    float rideHealth;
    string rideNotice;
    float refusalNoticeAt = float.MinValue;
    Transform saddle;
    Vector3 seatLocal;
    bool hasSeat;
    CapsuleCollider bodyCapsule;
    CreatureLocomotion locomotionCache;

    /// <summary>Who sits on it (null: nobody).</summary>
    public GameObject Rider => rider;
    public bool IsRidden => rider != null;
    /// <summary>Endurance 0..1 (trot).</summary>
    public float RideStamina => rideStamina;
    /// <summary>Out of breath: walk only until <see cref="WindedUntil"/>.</summary>
    public bool IsWinded => winded;
    /// <summary>Trotting now (ridden).</summary>
    public bool IsTrotting { get; private set; }

    float BodyScaleNow => CreatureRig.BodyScale(transform);

    // ───────────────────────── Requests ─────────────────────────

    /// <summary>
    /// Request: <paramref name="who"/> (a player) gets into the saddle. Checks then applies. <paramref name="refusal"/>:
    /// French reason shown to him when it fails.
    /// </summary>
    public bool TryMount(GameObject who, out string refusal)
    {
        refusal = null;
        if (who == null) return false;
        if (rider == who) return true;
        if (life == null || !life.IsBound || life.IsDead || brain == null) { refusal = "Cette bête ne peut pas vous porter."; return false; }
        if (!OwnedBy(DomesticPen.OwnerIdOf(who))) { refusal = "Ce n'est pas votre bête."; return false; }
        if (life.IsJuvenile) { refusal = "Elle est bien trop jeune pour porter quelqu'un."; return false; }
        if (rider != null) { refusal = "Quelqu'un est déjà en selle."; return false; }
        if (life.IsBadlyHurt) { refusal = "Elle est trop blessée pour vous porter : laissez-la se remettre."; return false; }
        if (packGear == null || !packGear.gameObject.activeInHierarchy) { refusal = "Elle n'a pas de selle."; return false; }
        if (DeepWaterAt(transform.position)) { refusal = "Pas en selle dans l'eau profonde."; return false; }
        Vector3 d = who.transform.position - transform.position;
        d.y = 0f;
        if (d.magnitude > MountReach * Mathf.Max(1f, BodyScaleNow)) { refusal = "Approchez-vous de votre bête."; return false; }

        ResolveSeat();
        rider = who;
        rideHealth = life.Record.health;
        rideNotice = null;
        IsTrotting = false;
        brain.SetRider(who.transform);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Fauna))
            Debug.Log($"[Domestic] {name} : {who.name} se met en selle (endurance {rideStamina:0.00}).");
        return true;
    }

    /// <summary>
    /// Request: <paramref name="who"/>, its rider, gets off. <paramref name="groundPoint"/>: where he stands then (beside
    /// it). It follows him afterwards. False if he was not on it.
    /// </summary>
    public bool Dismount(GameObject who, out Vector3 groundPoint)
    {
        groundPoint = who != null ? who.transform.position : transform.position;
        if (who == null || who != rider) return false;
        groundPoint = DismountPointFor(who);
        EndRide("pied à terre");
        return true;
    }

    /// <summary>
    /// The rider's intent: <paramref name="wish"/> (world, horizontal, length 0..1: the stick's push) and the trot
    /// key. Only its rider steers it.
    /// </summary>
    public void SetRideInput(GameObject who, Vector3 wish, bool trot)
    {
        if (who == null || who != rider || brain == null) return;
        CreatureLocomotion locomotion = Locomotion;
        wish.y = 0f;
        float push = Mathf.Clamp01(wish.magnitude);
        if (push < 0.1f || locomotion == null)
        {
            brain.SetRideIntent(Vector3.zero, 0f, -1f, 1f);
            IsTrotting = false;
            return;
        }
        Vector3 heading = wish / wish.magnitude;
        if (DeepWaterAhead(heading))
        {
            brain.SetRideIntent(Vector3.zero, 0f, -1f, 1f);
            IsTrotting = false;
            if (Time.time >= refusalNoticeAt)
            {
                refusalNoticeAt = Time.time + 5f;
                rideNotice = "Votre bête refuse d'avancer : l'eau est trop profonde, elle ne nage pas.";
            }
            return;
        }
        bool trotNow = trot && !winded;
        float gait = trotNow ? locomotion.RunSpeed : locomotion.WalkSpeed;
        float rate = trotNow ? trotClipRate : rideWalkRate;
        float clip = gait * Mathf.Max(1f, rate) * Mathf.Lerp(0.5f, 1f, push);
        brain.SetRideIntent(heading, clip, gait, rideTurnMultiplier);
        IsTrotting = trotNow && locomotion.CurrentSpeed > locomotion.WalkSpeed * Mathf.Max(1f, rideWalkRate) * 1.05f;
    }

    /// <summary>A message for its rider (refused deep water, out of breath), once; null if none.</summary>
    public string TakeRideNotice()
    {
        string n = rideNotice;
        rideNotice = null;
        return n;
    }

    // ───────────────────────── Seat and ground ─────────────────────────

    /// <summary>The seat on its saddle (world) and the way it faces; false without a saddle.</summary>
    public bool TryGetSeat(out Vector3 point, out Quaternion facing)
    {
        Vector3 forward = transform.forward;
        forward.y = 0f;
        facing = forward.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(forward.normalized, Vector3.up) : transform.rotation;
        if (!hasSeat) ResolveSeat();
        if (saddle != null) { point = saddle.TransformPoint(seatLocal); return true; }
        point = transform.position + Vector3.up * (BackHeightAtScale1 * BodyScaleNow);
        return false;
    }

    /// <summary>Height of its back above its feet (m), the saddle's seat.</summary>
    public float BackHeight
    {
        get
        {
            TryGetSeat(out Vector3 seat, out _);
            return Mathf.Max(0.2f, seat.y - transform.position.y);
        }
    }

    /// <summary>Where <paramref name="who"/> stands once off: beside it on the left, else right, behind, ahead.</summary>
    public Vector3 DismountPointFor(GameObject who)
    {
        float scale = BodyScaleNow;
        Vector3 forward = transform.forward;
        forward.y = 0f;
        forward = forward.sqrMagnitude > 1e-6f ? forward.normalized : Vector3.forward;
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        float side = HalfWidthAtScale1 * scale + RiderClearRadius + 0.2f;
        float end = HalfLengthAtScale1 * scale + RiderClearRadius + 0.2f;
        Vector3 p = transform.position;
        Vector3[] candidates = { p - right * side, p + right * side, p - forward * end, p + forward * end };
        Vector3 fallback = Grounded(candidates[0]);
        foreach (Vector3 c in candidates)
        {
            Vector3 g = Grounded(c);
            if (DeepWaterAt(g) || !IsClear(g, who)) continue;
            return g;
        }
        return fallback;
    }

    Vector3 Grounded(Vector3 p)
    {
        if (WaterLevel.TryGetGroundHeight(p, Physics.DefaultRaycastLayers, transform, out float y)) p.y = y;
        return p;
    }

    bool IsClear(Vector3 feet, GameObject who)
    {
        Vector3 a = feet + Vector3.up * (RiderClearRadius + 0.1f);
        Vector3 b = feet + Vector3.up * (RiderClearHeight - RiderClearRadius);
        Collider[] hits = Physics.OverlapCapsule(a, b, RiderClearRadius, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        foreach (Collider c in hits)
        {
            if (c.transform.IsChildOf(transform)) continue;
            if (who != null && c.transform.IsChildOf(who.transform)) continue;
            return false;
        }
        return true;
    }

    void ResolveSeat()
    {
        hasSeat = true;
        if (saddle == null && packGear != null) saddle = FindDeep(packGear, SaddleName);
        Renderer r = saddle != null ? saddle.GetComponent<Renderer>() : null;
        if (r == null) { saddle = null; return; }
        Bounds b = r.bounds;   // in the pose of the moment
        seatLocal = saddle.InverseTransformPoint(new Vector3(b.center.x, b.max.y - b.size.y * SeatBelowTop, b.center.z));
    }

    CreatureLocomotion Locomotion => locomotionCache != null ? locomotionCache : (locomotionCache = GetComponent<CreatureLocomotion>());
    CapsuleCollider Body => bodyCapsule != null ? bodyCapsule : (bodyCapsule = GetComponent<CapsuleCollider>());
    /// <summary>Its back at scale 1 without a saddle (the capsule's top), half width, half length.</summary>
    float BackHeightAtScale1 => Body != null ? Body.center.y + Body.radius : 0.65f;
    float HalfWidthAtScale1 => Body != null ? Body.radius : 0.3f;
    float HalfLengthAtScale1 => Body != null ? Mathf.Max(Body.radius, Body.height * 0.5f) : 1.15f;

    bool DeepWaterAt(Vector3 position)
    {
        if (!WaterLevel.IsAvailable) return false;
        float depth = WaterLevel.DepthAt(position, Physics.DefaultRaycastLayers, transform);
        return depth > WadeFraction * BackHeight;
    }

    bool DeepWaterAhead(Vector3 heading)
    {
        if (!WaterLevel.IsAvailable) return false;
        Vector3 ahead = transform.position + heading * (WaterProbeAhead * Mathf.Max(1f, BodyScaleNow));
        if (!DeepWaterAt(ahead)) return false;
        // Already deeper here than ahead (walking out): let it go.
        float here = WaterLevel.DepthAt(transform.position, Physics.DefaultRaycastLayers, transform);
        float there = WaterLevel.DepthAt(ahead, Physics.DefaultRaycastLayers, transform);
        return there >= here;
    }

    // ───────────────────────── Each frame ─────────────────────────

    void UpdateRide()
    {
        float dt = Time.deltaTime;
        if (rider != null)
        {
            if (!rider.activeInHierarchy) { EndRide("cavalier disparu"); return; }
            if (life == null || life.IsDead) { Throw("Votre bête s'effondre : vous voilà à terre."); return; }
            float health = life.Record.health;
            if (health < rideHealth - 1e-4f)
            {
                // A blow (health is 0..1 of its full health): only a bad one throws the rider off.
                if (rideHealth - health > ThrowBlowShare || health < ThrowHealthBelow)
                { Throw("Votre bête est gravement blessée : elle se cabre et vous désarçonne."); return; }
                rideNotice = "Votre bête est touchée : elle fait un écart, vous tenez en selle.";
                if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Fauna))
                    Debug.Log($"[Domestic] {name} : touchée en selle ({rideHealth:0.00} -> {health:0.00}), le cavalier tient.");
            }
            rideHealth = health;   // it heals or took a light blow: the next one is measured from here
            if (DeepWaterAt(transform.position)) { Throw("L'eau est trop profonde : votre bête perd pied, vous mettez pied à terre."); return; }
            if (life.IsJuvenile) { EndRide("trop jeune"); return; }
        }
        if (dt <= 0f || TimeSkipDirector.IsLapsing) return;
        if (IsTrotting) rideStamina = Mathf.Max(0f, rideStamina - dt / Mathf.Max(1f, trotSeconds));
        else rideStamina = Mathf.Min(1f, rideStamina + dt / Mathf.Max(1f, recoverSeconds));
        if (!winded && rideStamina <= 0f)
        {
            winded = true;
            IsTrotting = false;
            if (rider != null) rideNotice = "Votre bête est essoufflée : elle reprend le pas.";
        }
        else if (winded && rideStamina >= WindedUntil) winded = false;
    }

    /// <summary>It throws its rider off: he reads <paramref name="why"/> (<see cref="TakeRideNotice"/>) and lands beside it.</summary>
    void Throw(string why)
    {
        rideNotice = why;
        EndRide(why);
    }

    void EndRide(string why)
    {
        if (rider == null) return;
        GameObject was = rider;
        rider = null;
        IsTrotting = false;
        if (brain != null) brain.SetRider(null);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Fauna))
            Debug.Log($"[Domestic] {name} : {was.name} descend ({why}).");
    }
}
