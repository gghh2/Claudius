using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A dwelling an NPC can live in: door point (where the NPC walks to at nightfall and
/// disappears / rests), capacity in beds and the current occupants. Placed by
/// Tools/Claudius/World/Place NPC Homes; NPC assignment belongs to the characters side
/// (NPCRoutine): it calls Claim() once and goes to Door at night.
/// </summary>
[DisallowMultipleComponent]
public class NPCHome : MonoBehaviour
{
    static readonly List<NPCHome> all = new List<NPCHome>();
    public static IReadOnlyList<NPCHome> All => all;

    [Tooltip("Point in front of the door, on the ground (child transform).")]
    [SerializeField] Transform door;
    [Min(1)] [SerializeField] int capacity = 2;
    [Tooltip("Hamlet this home belongs to (null = isolated hut).")]
    [SerializeField] NPCHamlet hamlet;
    [Tooltip("Zone id of the settlement it serves (QuestZone.zoneName), empty for an isolated hut.")]
    [SerializeField] string zoneId;

    readonly List<GameObject> occupants = new List<GameObject>();

    public Vector3 Door => door != null ? door.position : transform.position;
    public Quaternion DoorFacing => door != null ? door.rotation : transform.rotation;
    public int Capacity => capacity;
    public int FreeBeds => Mathf.Max(0, capacity - occupants.Count);
    public NPCHamlet Hamlet => hamlet;
    public string ZoneId => zoneId;
    public IReadOnlyList<GameObject> Occupants => occupants;

    void OnEnable() { if (!all.Contains(this)) all.Add(this); }
    void OnDisable() { all.Remove(this); occupants.Clear(); }

    public bool Claim(GameObject npc)
    {
        if (npc == null) return false;
        if (occupants.Contains(npc)) return true;
        occupants.RemoveAll(o => o == null);
        if (occupants.Count >= capacity) return false;
        occupants.Add(npc);
        return true;
    }

    public void Release(GameObject npc) => occupants.Remove(npc);

    /// <summary>Nearest home with a free bed (same zone first when zoneId is given).</summary>
    public static NPCHome FindFree(Vector3 near, string preferredZone = null, float maxDistance = 400f)
    {
        NPCHome best = null;
        float bestScore = float.MaxValue;
        foreach (NPCHome h in all)
        {
            if (h.FreeBeds == 0) continue;
            float d = Vector3.Distance(near, h.Door);
            if (d > maxDistance) continue;
            // Same zone, old or new id (ZoneIdAliases: "Hangar" = "grange").
            float score = d - (!string.IsNullOrEmpty(preferredZone) && ZoneIdAliases.Same(h.zoneId, preferredZone) ? 1000f : 0f);
            if (score < bestScore) { bestScore = score; best = h; }
        }
        return best;
    }

    /// <summary>Editor placer only.</summary>
    public void Setup(Transform doorPoint, int beds, NPCHamlet owner, string zone)
    {
        door = doorPoint; capacity = Mathf.Max(1, beds); hamlet = owner; zoneId = zone;
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(Door, 0.4f);
        Gizmos.DrawRay(Door, DoorFacing * Vector3.forward);
    }
}
