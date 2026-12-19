using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A hamlet's pen for its beasts of burden (<see cref="DomesticAnimal"/>): their home point and wander
/// radius, and their keeper, the resident of the hamlet whose trade is to look after the beasts
/// (palefrenier, bouvier, charretier, éleveur...).
/// Leading: when the keeper walks off from near the pen, he takes one beast with him (it follows him,
/// <see cref="CreatureBrain.FollowLeader"/>), at most once every <see cref="LeadCooldownSeconds"/>; the
/// beast is let go back to the pen when he comes back to it, goes indoors, goes beyond
/// <see cref="MaxLeadMeters"/>, or after <see cref="MaxLeadSeconds"/>. Other systems may lead one too
/// (<see cref="Lead"/> / <see cref="Release"/>).
/// Placed by Tools/Claudius/World/Domestic Protoceratops - Place Pen At La Grange.
/// Saved on the world side, and a slow birth refills it: DomesticPen.Save.cs. The beasts eat the hamlet's
/// fodder (hay), else graze: DomesticPen.Feed.cs. The keeper sells a grown one to the traveller: DomesticPen.Trade.cs.
/// Deaths are told to the keeper and the hamlet makes up for its losses: DomesticPen.Restock.cs.
/// </summary>
public partial class DomesticPen : MonoBehaviour
{
    const float CheckInterval = 0.5f;
    const float KeeperSearchInterval = 5f;
    /// <summary>The keeper picks up a beast when he walks off from this close to the pen (m).</summary>
    const float LeadPickupMeters = 20f;
    const float LeadCooldownSeconds = 150f;
    const float LeadChance = 0.5f;
    const float MaxLeadMeters = 250f;
    const float MaxLeadSeconds = 600f;
    const float WalkingSpeed = 0.6f;

    static readonly string[] KeeperTrades = { "palefreni", "bouvi", "charreti", "eleveu", "éleveu", "vacher", "vachère", "berger", "bergère", "muletier" };

    [Tooltip("Zone id of the hamlet that owns the pen (« grange »).")]
    [SerializeField] string hamletZoneId = "grange";
    [Tooltip("Half size of the pen (m): the beasts wander within 80 % of it.")]
    [SerializeField] float radius = 5.5f;
    [Tooltip("The keeper takes a beast along on his walks (« suit le PNJ qui le mène »).")]
    [SerializeField] bool keeperLeads = true;

    NPCRoutine keeper;
    float nextKeeperSearch;
    float nextCheck;
    Vector3 keeperLast;
    float keeperSpeed;
    bool keeperWasNear;
    DomesticAnimal led;
    Transform ledBy;
    float ledSince;
    float nextLeadAllowed;

    public string HamletZoneId => hamletZoneId;
    public Vector3 Centre => transform.position;
    public float Radius => radius;
    public float WanderRadius => radius * 0.8f;
    /// <summary>Pens in the scene (DomesticPen.Save.cs registry; iterate, do not keep).</summary>
    public static IReadOnlyList<DomesticPen> All => pens;

    /// <summary>The resident who looks after the beasts (null: nobody of that trade in the hamlet; HamletPenKeepers makes sure there is one).</summary>
    public NPCRoutine Keeper => keeper;

    /// <summary>Beasts of this pen (live, not dead).</summary>
    public void Collect(List<DomesticAnimal> into)
    {
        into.Clear();
        IReadOnlyList<DomesticAnimal> all = DomesticAnimal.All;
        for (int i = 0; i < all.Count; i++)
        {
            DomesticAnimal a = all[i];
            if (a != null && a.Pen == this && a.Life != null && a.Life.IsBound && !a.Life.IsDead) into.Add(a);
        }
    }

    /// <summary><paramref name="who"/> leads <paramref name="animal"/> away (one beast led at a time per pen).</summary>
    public void Lead(DomesticAnimal animal, Transform who)
    {
        if (animal == null || who == null || animal.Brain == null) return;
        if (led != null && led != animal) Release();
        led = animal;
        ledBy = who;
        ledSince = Time.time;
        animal.Brain.FollowLeader(who);
    }

    /// <summary>The beast led goes back to the pen.</summary>
    public void Release()
    {
        if (led != null && led.Brain != null) led.Brain.FollowLeader(null);
        led = null;
        ledBy = null;
    }

    readonly List<DomesticAnimal> beasts = new List<DomesticAnimal>();

    void Update()
    {
        if (Time.time < nextCheck) return;
        float dt = Time.time - (nextCheck - CheckInterval);
        nextCheck = Time.time + CheckInterval;

        if (Time.time >= nextKeeperSearch)
        {
            nextKeeperSearch = Time.time + KeeperSearchInterval;
            FindKeeper();
        }
        UpdateBirths();   // DomesticPen.Save.cs
        UpdateFeeding();  // DomesticPen.Feed.cs
        UpdateOwners();   // DomesticPen.Trade.cs
        UpdateVanished(); // DomesticPen.Restock.cs: a beast gone without dying comes back
        UpdateRestock();  // DomesticPen.Restock.cs: too few grown beasts -> the hamlet gets one
        if (led != null) { UpdateLead(); return; }
        if (!keeperLeads || keeper == null || Time.time < nextLeadAllowed) return;

        Vector3 k = keeper.transform.position;
        Vector3 moved = k - keeperLast;
        moved.y = 0f;
        keeperLast = k;
        keeperSpeed = moved.magnitude / Mathf.Max(0.05f, dt);
        Vector3 fromPen = k - Centre;
        fromPen.y = 0f;
        bool near = fromPen.magnitude <= LeadPickupMeters;
        // Walking off: was near the pen, still near, moving away from it.
        bool leaving = keeperWasNear && near && keeperSpeed > WalkingSpeed && Vector3.Dot(moved, fromPen) > 0f
                       && fromPen.magnitude > radius;
        keeperWasNear = near;
        if (!leaving || !KeeperOutside()) return;
        nextLeadAllowed = Time.time + LeadCooldownSeconds;
        if (Random.value > LeadChance) return;
        DomesticAnimal nearest = NearestFree(k);
        if (nearest != null) Lead(nearest, keeper.transform);
    }

    void UpdateLead()
    {
        bool dead = led.Life == null || led.Life.IsDead;
        if (dead || ledBy == null || !ledBy.gameObject.activeInHierarchy) { Release(); return; }
        Vector3 fromPen = ledBy.position - Centre;
        fromPen.y = 0f;
        bool back = fromPen.magnitude <= radius + 2f;
        bool tooFar = fromPen.magnitude > MaxLeadMeters;
        bool tooLong = Time.time - ledSince > MaxLeadSeconds;
        bool indoors = keeper != null && ledBy == keeper.transform && !KeeperOutside();
        if (back || tooFar || tooLong || indoors)
        {
            Release();
            nextLeadAllowed = Time.time + LeadCooldownSeconds;
        }
    }

    bool KeeperOutside()
    {
        if (keeper == null || !keeper.isActiveAndEnabled) return false;
        NPCRoutine.State s = keeper.Current;
        return s != NPCRoutine.State.Sheltered && s != NPCRoutine.State.Away;
    }

    DomesticAnimal NearestFree(Vector3 from)
    {
        Collect(beasts);
        DomesticAnimal best = null;
        float bestSq = float.MaxValue;
        foreach (DomesticAnimal a in beasts)
        {
            if (a.IsLed || a.Life.IsJuvenile || a.IsOwned) continue;   // a young one stays in the pen; a sold one is its owner's
            CreatureBrain.State s = a.Brain.CurrentState;
            if (s != CreatureBrain.State.Idle && s != CreatureBrain.State.Roam) continue;
            float d = (a.transform.position - from).sqrMagnitude;
            if (d < bestSq) { bestSq = d; best = a; }
        }
        return best;
    }

    void FindKeeper()
    {
        if (keeper != null && keeper.isActiveAndEnabled) return;
        keeper = null;
        float bestSq = float.MaxValue;
        foreach (NPCRoutine r in HamletLabel.Residents(hamletZoneId))
        {
            NPC npc = r.GetComponent<NPC>();
            if (npc == null || !IsKeeperTrade(npc.npcRole)) continue;
            float d = (r.transform.position - Centre).sqrMagnitude;
            if (d < bestSq) { bestSq = d; keeper = r; }
        }
        if (keeper != null) keeperLast = keeper.transform.position;
    }

    /// <summary>A trade that looks after the beasts (palefrenier, bouvier, charretier, éleveur, vacher, berger, muletier).</summary>
    public static bool IsKeeperTrade(string role)
    {
        if (string.IsNullOrEmpty(role)) return false;
        string r = role.ToLowerInvariant();
        foreach (string t in KeeperTrades) if (r.Contains(t)) return true;
        return false;
    }

    void OnDisable() { Release(); pens.Remove(this); }   // registry: DomesticPen.Save.cs

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.8f, 0.6f, 0.2f);
        Gizmos.DrawWireCube(transform.position + Vector3.up * 0.5f, new Vector3(radius * 2f, 1f, radius * 2f));
    }
}
