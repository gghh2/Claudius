using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A place to sit by a hamlet fire for the evening vigil (<see cref="NPCRoutine"/>, night):
/// a stump, a log, a stone, or a bare spot on the ground.
///
/// Placement convention: the forest tools place empty markers named
/// <c>Seat_Stump_NN</c> / <c>Seat_Ground_NN</c>, +Z towards the fire. They become FireSeats
/// through Tools/Claudius/World/Tag Fire Seats (idempotent, kind from the name, surface height
/// probed under the marker), or at run time the first time a seat is looked for
/// (<see cref="EnsureMarkers"/>). The sitting surface is <see cref="Surface"/>: the marker plus
/// <see cref="surfaceOffset"/> (top of the stump when the marker sits lower).
/// Up to one NPC at a time: claimed at dusk, released at bedtime or in the morning.
///
/// Every other seat of the world (chairs, stools, benches, logs, stumps: BUG-20261215-144635) is a FireSeat too,
/// a « generic » one made at run time by <see cref="SeatIndex"/> (<see cref="CreateGeneric"/>): the player sits on
/// it like on a vigil seat, the NPCs take it by day (NPCRoutine.Seats.cs), and the vigil leaves it alone
/// (<see cref="ClaimNear"/>). It knows its own floor (a plank floor, a deck) and from where to walk up to it.
///
/// First person, the reticle aims at the seat itself (<see cref="IAimShape"/>, BUG-20261215-231712): a box from the
/// floor to a little above the sitting surface, so aiming at the stump, the log or the chair is aiming at the seat,
/// and the stump's own collider (a sibling of the marker) does not hide it.
/// </summary>
[DisallowMultipleComponent]
public class FireSeat : MonoBehaviour, IAimShape
{
    public enum Kind { Stump, Ground }

    static readonly List<FireSeat> all = new List<FireSeat>();
    public static IReadOnlyList<FireSeat> All => all;

    public const string StumpPrefix = "Seat_Stump_";
    public const string GroundPrefix = "Seat_Ground_";

    [SerializeField] Kind kind = Kind.Stump;
    [Tooltip("Height of the sitting surface above this transform (m), probed when tagged.")]
    [SerializeField] float surfaceOffset;
    static bool markersScanned;

    // Generic seat (SeatIndex): not serialized, made at run time.
    bool generic;
    float floorY;
    Vector3 approach;
    Transform source;

    /// <summary>A seat of the world that is not a vigil marker (chair, bench, log...).</summary>
    public bool IsGeneric => generic;

    /// <summary>The scene object sat on (null: an instanced prop, or a vigil marker).</summary>
    public Transform Source => source;

    /// <summary>
    /// Makes a generic seat: <paramref name="surface"/> = centre of the sitting surface, <paramref name="facing"/> flat,
    /// <paramref name="floor"/> = height of the floor the feet rest on, <paramref name="walkTo"/> = free spot next to it.
    /// </summary>
    public static FireSeat CreateGeneric(Transform parent, Vector3 surface, Vector3 facing, float floor, Vector3 walkTo, Transform sourceObject)
    {
        var go = new GameObject("Seat_Generic");
        go.transform.SetParent(parent, false);
        facing.y = 0f;
        go.transform.SetPositionAndRotation(surface, facing.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(facing.normalized) : Quaternion.identity);
        var seat = go.AddComponent<FireSeat>();
        seat.kind = Kind.Stump;
        seat.surfaceOffset = 0f;
        seat.generic = true;
        seat.floorY = floor;
        seat.approach = walkTo;
        seat.source = sourceObject;
        return seat;
    }

    /// <summary>Height of the floor under the sitter's feet, when the seat knows it (generic seats). Else: the terrain.</summary>
    public bool TryFloorY(out float y)
    {
        y = floorY;
        return generic;
    }

    const float AimWidth = 0.6f;        // a stump is 0.5 m across, a chair seat about as much
    const float AimAboveSurface = 0.35f; // a little of where the sitter will be
    const float AimGroundHeight = 0.5f;  // a bare spot on the ground: a low box
    bool aimFloorKnown;
    float aimFloor;

    /// <summary>What the first-person reticle aims at: the seat's body, floor to just above the sitting surface.</summary>
    public bool TryGetAimShape(out Bounds shape)
    {
        Vector3 s = Surface;
        if (kind == Kind.Ground)
        {
            shape = new Bounds(s + Vector3.up * (AimGroundHeight * 0.5f), new Vector3(AimWidth, AimGroundHeight, AimWidth));
            return true;
        }
        if (!aimFloorKnown)
        {
            float t;
            aimFloor = generic ? floorY : GroundSnap.TryTerrainHeight(s, out t) && t < s.y ? t : s.y - 0.45f;
            aimFloorKnown = true;
        }
        float bottom = Mathf.Min(aimFloor, s.y - 0.1f);
        float top = s.y + AimAboveSurface;
        shape = new Bounds(new Vector3(s.x, (bottom + top) * 0.5f, s.z), new Vector3(AimWidth, top - bottom, AimWidth));
        return true;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { markersScanned = false; }

    /// <summary>Centre of the sitting surface.</summary>
    public Vector3 Surface => transform.position + Vector3.up * surfaceOffset;

    /// <summary>Kind from a marker name, false if the name is not a seat marker.</summary>
    public static bool TryKindFromName(string objectName, out Kind k)
    {
        k = Kind.Stump;
        if (objectName.StartsWith(StumpPrefix)) return true;
        if (objectName.StartsWith(GroundPrefix)) { k = Kind.Ground; return true; }
        return false;
    }

    /// <summary>
    /// Types this seat from its marker name and probes the sitting surface (a collider just
    /// under / around the marker: top of the stump). Safe to call again (idempotent).
    /// </summary>
    public void Configure()
    {
        if (!TryKindFromName(name, out kind)) return;
        surfaceOffset = 0f;
        aimFloorKnown = false;
        if (kind == Kind.Ground) return;
        Vector3 p = transform.position;
        RaycastHit[] hits = Physics.RaycastAll(p + Vector3.up * 1.2f, Vector3.down, 2.4f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float best = float.NegativeInfinity;
        foreach (RaycastHit h in hits)
        {
            if (h.collider is TerrainCollider) continue;
            float off = h.point.y - p.y;
            if (off > -0.2f && off < 0.8f && off > best) best = off;
        }
        if (!float.IsNegativeInfinity(best)) surfaceOffset = best;
    }

    /// <summary>Run-time fallback: markers not tagged in the editor get their FireSeat (once per scene load).</summary>
    public static void EnsureMarkers()
    {
        if (markersScanned) return;
        markersScanned = true;
        int added = 0;
        foreach (Transform t in Object.FindObjectsByType<Transform>(FindObjectsSortMode.None))
        {
            if (!TryKindFromName(t.name, out Kind k) || t.GetComponent<FireSeat>() != null) continue;
            t.gameObject.AddComponent<FireSeat>().Configure();
            added++;
        }
        if (added > 0 && GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {added} sieges de veillee ajoutes a l'execution (Tools/Claudius/World/Tag Fire Seats pour les poser en scene).");
    }

    public Kind SeatKind => kind;
    public BodyPose Pose => kind == Kind.Stump ? BodyPose.SitSeat : BodyPose.SitGround;
    public GameObject Occupant { get; private set; }
    public bool IsFree => Occupant == null || !Occupant.activeInHierarchy;

    /// <summary>Facing of the sitter, levelled.</summary>
    public Quaternion Facing
    {
        get
        {
            Vector3 f = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
            return f.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(f.normalized) : Quaternion.identity;
        }
    }

    void OnEnable() { if (!all.Contains(this)) all.Add(this); }
    void OnDisable() { all.Remove(this); Occupant = null; }

    /// <summary>
    /// Where the sitter's feet / root go: below the seat, shifted by the hips offset of the
    /// Sitting clip (<paramref name="bodyScale"/> = the body's scale). Y = the seat's own Y
    /// for a Ground seat, else the caller keeps its ground height.
    /// </summary>
    public Vector3 RootPoint(float bodyScale)
    {
        if (kind == Kind.Ground) return transform.position;
        return Surface - Facing * Vector3.forward * (UALLocomotion.SeatHipsForward * bodyScale);
    }

    /// <summary>
    /// Where to walk to (and where a time skip drops the sitter): <see cref="ApproachBack"/> behind
    /// the seat, away from the fire, so the last stretch never crosses the fire pit and its tripod.
    /// </summary>
    public Vector3 ApproachPoint(float bodyScale)
    {
        if (generic) return approach;
        Vector3 back = -(Facing * Vector3.forward);
        Vector3 p = RootPoint(bodyScale) + back * ApproachBack;
        p.y = transform.position.y;
        return p;
    }

    const float ApproachBack = 0.7f;

    /// <summary>Height of the sitting surface above <paramref name="groundY"/> (0 for a Ground seat).</summary>
    public float HeightAbove(float groundY) => kind == Kind.Ground ? 0f : Mathf.Max(0f, Surface.y - groundY);

    public bool Claim(GameObject who)
    {
        if (who == null) return false;
        if (Occupant == who) return true;
        if (!IsFree) return false;
        Occupant = who;
        return true;
    }

    public void Release(GameObject who)
    {
        if (Occupant == who) Occupant = null;
    }

    /// <summary>
    /// Claims a free generic seat within <paramref name="radius"/> of <paramref name="center"/>, among the nearest to
    /// <paramref name="from"/> (a little chance in it, so the same NPC does not always take the same stool).
    /// </summary>
    public static FireSeat ClaimGenericNear(Vector3 center, float radius, Vector3 from, GameObject who)
    {
        FireSeat best = null;
        float bestScore = float.MaxValue;
        foreach (FireSeat s in all)
        {
            if (s == null || !s.generic || !s.IsFree) continue;
            Vector3 d = s.transform.position - center;
            d.y = 0f;
            if (d.magnitude > radius) continue;
            Vector3 f = s.transform.position - from;
            if (Mathf.Abs(f.y) > 2.5f) continue;   // another storey, a cliff
            f.y = 0f;
            float score = f.magnitude + Random.Range(0f, 5f);
            if (score < bestScore) { bestScore = score; best = s; }
        }
        return best != null && best.Claim(who) ? best : null;
    }

    /// <summary>Claims the free vigil seat nearest to <paramref name="center"/> within <paramref name="radius"/> (stumps first). Generic seats are not vigil seats.</summary>
    public static FireSeat ClaimNear(Vector3 center, float radius, GameObject who)
    {
        EnsureMarkers();
        FireSeat best = null;
        float bestScore = float.MaxValue;
        foreach (FireSeat s in all)
        {
            if (s == null || s.generic || !s.IsFree) continue;
            Vector3 d = s.transform.position - center;
            d.y = 0f;
            float dist = d.magnitude;
            if (dist > radius) continue;
            float score = dist + (s.kind == Kind.Ground ? 100f : 0f);
            if (score < bestScore) { bestScore = score; best = s; }
        }
        return best != null && best.Claim(who) ? best : null;
    }

    void OnDrawGizmos()
    {
        Gizmos.color = IsFree ? new Color(1f, 0.6f, 0.1f) : Color.red;
        Gizmos.DrawWireSphere(Surface, 0.2f);
        Gizmos.DrawLine(Surface, Surface + Facing * Vector3.forward * 0.6f);
    }
}
