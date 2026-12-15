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
    static void ResetStatics() { active.Clear(); }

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
    /// <summary>Gives the item back to the player.</summary>
    protected abstract void GiveBack();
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

        if (drop) { DropToGround(point); return; }
        // Sinks a little into what it hit.
        transform.position = point + transform.forward * Mathf.Min(0.25f, Length * 0.2f);
        if (into != null)
        {
            stuckTo = into;
            wasStuckToSomething = true;
            stuckLocalPos = into.InverseTransformPoint(transform.position);
            stuckLocalRot = Quaternion.Inverse(into.rotation) * transform.rotation;
        }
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
    public void PickUp()
    {
        if (!AtRest || !Recoverable) return;
        Recoverable = false;
        GiveBack();
        Destroy(gameObject);
    }
}
