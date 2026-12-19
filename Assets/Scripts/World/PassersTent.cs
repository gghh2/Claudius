using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The passers' tent of a hamlet (BUG-20261217-213437): a canvas wall tent near the fire, with a few
/// berths (straw mattress, blanket) lent for the night to whoever has no bed there:
///   - an NPC without a house (a settler the houses could not hold, a travelling merchant halted in the
///     hamlet) asks for a berth at nightfall (NPCRoutine.PassersTent.cs) and lies down on it until morning;
///   - the traveller may sleep there too (key H, <see cref="RestSpot"/>, or E on a berth aimed at:
///     <see cref="PassersTentBerth"/>, <see cref="PlayerTentBerth"/>, BUG-20261217-224553): free when the hamlet likes him,
///     a few credits otherwise (<see cref="FeeFor"/>); no berth is kept for him any more (<see cref="KeepOneForTraveller"/> off, user decision of 2026-12-17: first come, first served).
/// Every berth is taken and released through <see cref="RequestBerth"/> / <see cref="Release"/> (one request
/// that checks then applies: the host will run it for a client). The tent empties itself in the morning:
/// a berth is lent for one night, nothing is saved (the NPCs ask again at the next dusk).
/// No grass nor fern grows through the berths: the terrain details of the tent's floor are cleared at run time,
/// in the run-time copy of the terrain data (<see cref="TerrainDetailClearing"/>; the asset is never written).
/// Placed by Tools/Claudius/World/Passers tent - Place in hamlets (prefab Hamlet_PassersTent).
/// </summary>
[DisallowMultipleComponent]
public class PassersTent : MonoBehaviour
{
    static readonly List<PassersTent> all = new List<PassersTent>();
    public static IReadOnlyList<PassersTent> All => all;

    /// <summary>The traveller sleeps « in the tent » within this distance of its centre (flat, m).</summary>
    public const float UseRadius = 3.2f;
    /// <summary>Hours of the day when the tent is emptied (berths lent for one night only).</summary>
    public const float DayFromHour = 7f, DayToHour = 17f;
    /// <summary>One berth is kept for the traveller: the NPCs take the others only.</summary>
    public static bool KeepOneForTraveller = false;

    [Tooltip("Root point of a sleeper lying on each berth, on the mattress; +Z = the way the body faces before lying down.")]
    [SerializeField] Transform[] berths = new Transform[0];
    [Tooltip("On the ground, in the opening: where an NPC walks to before lying down.")]
    [SerializeField] Transform entrance;
    [Tooltip("Hamlet this tent belongs to (its fire, its reputation).")]
    [SerializeField] NPCHamlet hamlet;

    GameObject[] occupants = new GameObject[0];
    float nextCheck;
    bool terrainUser;   // holds the run-time terrain copy (its floor cleared)

    public NPCHamlet Hamlet => hamlet;
    /// <summary>Hamlet key (reputation, stores).</summary>
    public string ZoneId => HamletStores.KeyOf(hamlet);
    public int Capacity => berths != null ? berths.Length : 0;
    public Vector3 Entrance => entrance != null ? entrance.position : transform.position + transform.forward * 2f;
    public Vector3 BerthPoint(int i) => berths[i] != null ? berths[i].position : transform.position;
    public Quaternion BerthFacing(int i) => berths[i] != null ? Quaternion.Euler(0f, berths[i].eulerAngles.y, 0f) : transform.rotation;

    void OnEnable() { if (!all.Contains(this)) all.Add(this); EnsureSlots(); EnsureBerthTargets(); }

    void Start() => ClearFloorDetails();

    void OnDestroy() { if (terrainUser) TerrainRuntimeData.Release(this); }
    void OnDisable() { all.Remove(this); System.Array.Clear(occupants, 0, occupants.Length); }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { all.Clear(); KeepOneForTraveller = false; }

    static bool DebugOn => GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC);

    void EnsureSlots()
    {
        if (occupants.Length != Capacity) occupants = new GameObject[Capacity];
    }

    /// <summary>Each berth is an aimable target (E: sleep there), added at run time (no prefab change).</summary>
    void EnsureBerthTargets()
    {
        if (berths == null) return;
        for (int i = 0; i < berths.Length; i++)
        {
            if (berths[i] == null) continue;
            PassersTentBerth b = berths[i].GetComponent<PassersTentBerth>();
            if (b == null) b = berths[i].gameObject.AddComponent<PassersTentBerth>();
            b.Bind(this, i);
        }
    }

    // ───────────────────────── Floor ─────────────────────────

    /// <summary>Margin past the walls where the details are cleared too (the canvas is buried a little), m.</summary>
    const float FloorMargin = 0.1f;
    /// <summary>Extra clearing in the opening (the threshold one steps on), m.</summary>
    const float OpeningMargin = 0.3f;

    /// <summary>
    /// The tent's floor (its wall colliders, else the prefab's 3.2 × 3.6 m) in its own frame: grass and ferns are
    /// taken off it, in the run-time terrain copy (BUG-20261217-224553: they grew through the berths).
    /// </summary>
    void ClearFloorDetails()
    {
        Vector3 min = new Vector3(-1.6f, 0f, -1.8f), max = new Vector3(1.6f, 0f, 1.8f);
        bool any = false;
        Matrix4x4 toLocal = transform.worldToLocalMatrix;
        foreach (BoxCollider box in GetComponentsInChildren<BoxCollider>(true))
        {
            if (box == null || box.isTrigger) continue;
            Matrix4x4 m = toLocal * box.transform.localToWorldMatrix;
            for (int c = 0; c < 8; c++)
            {
                Vector3 e = box.size * 0.5f;
                Vector3 local = m.MultiplyPoint3x4(box.center + new Vector3((c & 1) == 0 ? -e.x : e.x, (c & 2) == 0 ? -e.y : e.y, (c & 4) == 0 ? -e.z : e.z));
                if (!any) { min = max = local; any = true; }
                else { min = Vector3.Min(min, local); max = Vector3.Max(max, local); }
            }
        }
        // The opening (+Z) has no wall: the floor runs to the walls' front ends.
        var rect = new Rect(min.x - FloorMargin, min.z - FloorMargin, max.x - min.x + 2f * FloorMargin, max.z - min.z + FloorMargin + OpeningMargin);
        int cells = TerrainDetailClearing.ClearRect(this, transform, rect);
        terrainUser = cells > 0;
        if (DebugOn && cells > 0) Debug.Log($"[NPC] Tente des passants ({ZoneId}) : herbe retirée du sol ({cells} cellules).");
    }

    void Update()
    {
        if (Time.time < nextCheck) return;
        nextCheck = Time.time + 2f;
        Prune();
        if (IsDaytime()) EmptyForTheDay();
    }

    /// <summary>Gone or disabled occupants free their berth.</summary>
    void Prune()
    {
        EnsureSlots();
        for (int i = 0; i < occupants.Length; i++)
            if (occupants[i] == null || !occupants[i].activeInHierarchy) occupants[i] = null; // destroyed or disabled
    }

    static bool IsDaytime()
    {
        if (GameClock.Instance == null) return false;
        float h = GameClock.Instance.HourOfDay;
        return h >= DayFromHour && h < DayToHour;
    }

    void EmptyForTheDay()
    {
        bool any = false;
        for (int i = 0; i < occupants.Length; i++)
            if (occupants[i] != null) { occupants[i] = null; any = true; }
        if (any && DebugOn) Debug.Log($"[NPC] Tente des passants ({ZoneId}) : vidée pour la journée.");
    }

    // ───────────────────────── Reading ─────────────────────────

    static bool IsTraveller(GameObject who) => who != null && who.GetComponentInParent<PlayerControllerCC>() != null;

    int IndexOf(GameObject who)
    {
        if (who == null) return -1;
        for (int i = 0; i < occupants.Length; i++) if (occupants[i] == who) return i;
        return -1;
    }

    /// <summary>Holds a berth of this tent tonight (its index), else false.</summary>
    public bool Holds(GameObject who, out int berth)
    {
        EnsureSlots();
        berth = IndexOf(who);
        return berth >= 0;
    }

    /// <summary>Holds a berth in any passers' tent tonight (a merchant then waits for the morning to leave).</summary>
    public static bool Holds(GameObject who)
    {
        foreach (PassersTent t in all) if (t != null && t.Holds(who, out _)) return true;
        return false;
    }

    public int FreeBerths
    {
        get
        {
            EnsureSlots();
            int n = 0;
            foreach (GameObject o in occupants) if (o == null) n++;
            return n;
        }
    }

    int NpcCount()
    {
        int n = 0;
        foreach (GameObject o in occupants) if (o != null && !IsTraveller(o)) n++;
        return n;
    }

    /// <summary>Nearest tent within <paramref name="maxDistance"/> (flat), or null.</summary>
    public static PassersTent Nearest(Vector3 p, float maxDistance)
    {
        PassersTent best = null;
        float bd = maxDistance * maxDistance;
        foreach (PassersTent t in all)
        {
            if (t == null || t.Capacity == 0) continue;
            Vector3 d = t.transform.position - p;
            d.y = 0f;
            if (d.sqrMagnitude <= bd) { bd = d.sqrMagnitude; best = t; }
        }
        return best;
    }

    /// <summary>
    /// What a night in the tent costs the traveller, by his standing in the hamlet: free when liked,
    /// 2 credits for a stranger, more when disliked (never refused, as the workshops).
    /// </summary>
    public static int FeeFor(string zoneId)
    {
        switch (HamletReputation.TierOf(zoneId))
        {
            case ReputationTier.Wary: return 5;
            case ReputationTier.Cold: return 3;
            case ReputationTier.Neutral: return 2;
            default: return 0;
        }
    }

    /// <summary>
    /// Would a berth be given to <paramref name="sleeper"/> now (no change made)? <paramref name="sleeper"/> null:
    /// the traveller (a berth already held by a traveller counts as his). The fee is what he would pay.
    /// </summary>
    public bool CanOffer(GameObject sleeper, out int fee, out string refusal)
    {
        EnsureSlots();
        bool traveller = sleeper == null || IsTraveller(sleeper);
        fee = 0;
        refusal = null;
        int held = sleeper != null ? IndexOf(sleeper) : -1;
        if (held < 0 && sleeper == null)
            for (int i = 0; i < occupants.Length; i++) if (IsTraveller(occupants[i])) { held = i; break; }
        if (held >= 0) return true;   // already lent tonight (paid)
        if (Capacity == 0) { refusal = "pas de couchage"; return false; }
        if (FreeBerths == 0) { refusal = "tous les couchages sont pris"; return false; }
        if (!traveller)
        {
            if (KeepOneForTraveller && Capacity > 1 && NpcCount() >= Capacity - 1) { refusal = "la dernière place est gardée pour un voyageur"; return false; }
            return true;
        }
        fee = FeeFor(ZoneId);
        if (fee > 0)
        {
            PlayerWallet wallet = WalletOf(sleeper);
            if (wallet == null || wallet.Credits < fee) { refusal = $"il faut {fee} crédits pour un couchage"; return false; }
        }
        return true;
    }

    /// <summary>
    /// Would berth <paramref name="berth"/> be given to <paramref name="sleeper"/> now (no change made)? Same rules as
    /// <see cref="CanOffer(GameObject, out int, out string)"/>, and the berth must be free, or already his tonight.
    /// A traveller who holds another berth of this tent tonight may move to this one, free. <paramref name="berth"/> &lt; 0: any berth.
    /// </summary>
    public bool CanOffer(GameObject sleeper, int berth, out int fee, out string refusal)
    {
        if (berth < 0) return CanOffer(sleeper, out fee, out refusal);
        EnsureSlots();
        fee = 0;
        refusal = null;
        if (berth >= Capacity) { refusal = "pas de couchage"; return false; }
        GameObject occupant = occupants[berth];
        if (occupant != null && !occupant.activeInHierarchy) occupant = null;   // gone: free (Prune clears it)
        if (occupant != null)
        {
            if (occupant == sleeper || (sleeper == null && IsTraveller(occupant))) return true;   // his, paid
            refusal = "ce couchage est pris";
            return false;
        }
        if (HeldBy(sleeper) >= 0) return true;   // moves from his other berth, already paid
        return CanOffer(sleeper, out fee, out refusal);
    }

    /// <summary>The berth <paramref name="sleeper"/> holds tonight (null: the traveller's), else −1.</summary>
    int HeldBy(GameObject sleeper)
    {
        if (sleeper != null) return IndexOf(sleeper);
        for (int i = 0; i < occupants.Length; i++) if (IsTraveller(occupants[i])) return i;
        return -1;
    }

    static PlayerWallet WalletOf(GameObject sleeper)
    {
        PlayerWallet w = sleeper != null ? sleeper.GetComponentInParent<PlayerWallet>() : null;
        return w != null ? w : PlayerRegistry.LocalWallet;
    }

    // ───────────────────────── The one request ─────────────────────────

    /// <summary>
    /// <paramref name="sleeper"/> asks for a berth tonight: checked (free berth, the traveller's place, the fee),
    /// then applied (the traveller pays, the berth is his until the morning). Asking again the same night gives the
    /// same berth, free. <paramref name="paid"/>: credits taken now.
    /// </summary>
    public bool RequestBerth(GameObject sleeper, out int berth, out int paid, out string refusal)
        => RequestBerth(sleeper, -1, out berth, out paid, out refusal);

    /// <summary>
    /// Same request for one berth, <paramref name="preferred"/> (the one the traveller aimed at, E): refused when someone
    /// else holds it; a sleeper who holds another berth of this tent tonight moves to it, free. &lt; 0: any free berth.
    /// </summary>
    public bool RequestBerth(GameObject sleeper, int preferred, out int berth, out int paid, out string refusal)
    {
        berth = -1;
        paid = 0;
        refusal = null;
        if (sleeper == null) { refusal = "personne"; return false; }
        Prune();
        if (preferred >= Capacity) preferred = -1;
        int held = IndexOf(sleeper);
        if (held >= 0 && (preferred < 0 || preferred == held)) { berth = held; return true; }
        if (preferred >= 0)
        {
            if (occupants[preferred] != null) { refusal = "ce couchage est pris"; return false; }
            if (held >= 0)
            {
                occupants[held] = null;
                occupants[preferred] = sleeper;
                berth = preferred;
                return true;
            }
        }
        int fee;
        if (!CanOffer(sleeper, out fee, out refusal)) return false;
        if (preferred >= 0) berth = preferred;
        else
            for (int i = 0; i < occupants.Length; i++)
                if (occupants[i] == null) { berth = i; break; }
        if (berth < 0) { refusal = "tous les couchages sont pris"; return false; }
        if (fee > 0)
        {
            PlayerWallet wallet = WalletOf(sleeper);
            if (wallet == null || !wallet.SpendCredits(fee)) { berth = -1; refusal = $"il faut {fee} crédits pour un couchage"; return false; }
            paid = fee;
        }
        occupants[berth] = sleeper;
        if (IsTraveller(sleeper)) HamletReputation.MarkContact(ZoneId);
        if (DebugOn) Debug.Log($"[NPC] Tente des passants ({ZoneId}) : couchage {berth + 1}/{Capacity} pour {sleeper.name}" + (paid > 0 ? $" ({paid} cr)" : ""));
        return true;
    }

    /// <summary>Gives back the berth of <paramref name="sleeper"/> (woken up, gone elsewhere).</summary>
    public void Release(GameObject sleeper)
    {
        int i = IndexOf(sleeper);
        if (i >= 0) occupants[i] = null;
    }

    /// <summary>Editor placer only.</summary>
    public void Setup(Transform[] berthPoints, Transform entrancePoint, NPCHamlet owner)
    {
        if (berthPoints != null) berths = berthPoints;
        if (entrancePoint != null) entrance = entrancePoint;
        hamlet = owner;
        EnsureSlots();
    }

    /// <summary>The berth's transform (on the ground under the mattress), or null.</summary>
    public Transform BerthTransform(int i) => berths != null && i >= 0 && i < berths.Length ? berths[i] : null;

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(1f, 0.8f, 0.3f);
        if (berths != null)
            foreach (Transform b in berths)
                if (b != null) { Gizmos.DrawWireSphere(b.position, 0.25f); Gizmos.DrawRay(b.position, b.forward * 0.6f); }
        Gizmos.color = Color.green;
        Gizmos.DrawWireSphere(Entrance, 0.3f);
    }
}
