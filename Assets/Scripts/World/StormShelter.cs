using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Marker of a storm cover (abris_marqueur, user decision of 2026-12-16): where villagers caught out in a storm wait
/// for it to pass (<see cref="NPCStormCover"/>), one villager per place.
///   - <see cref="Kind.Roof"/>: on an open building (tin shelter, forge shelter, barn, granary, healer's and herbalist's
///     corners, watchtower): the ground under its roof is sampled at run time (dry, room to stand, a roof overhead, not
///     walled in on four sides), the <see cref="Places"/> spots nearest its middle are kept;
///   - <see cref="Kind.Doorway"/>: on an NPC home (<see cref="NPCHome"/> on the same object, else this transform): the
///     threshold, side by side along the wall, looking out.
/// Placed by Tools/Claudius/World/Abris d'orage - Marquer (re-runnable: the prefabs' roots, the homes of the scene);
/// tune <see cref="Places"/> by hand on a prefab or an instance, the menu leaves an existing marker alone.
/// The big trees stay a computed fallback (NPCStormCover), they have no marker.
/// </summary>
[DisallowMultipleComponent]
public class StormShelter : MonoBehaviour
{
    public enum Kind { Roof, Doorway }

    static readonly List<StormShelter> all = new List<StormShelter>();
    /// <summary>Markers enabled in the loaded scenes.</summary>
    public static IReadOnlyList<StormShelter> All => all;

    [Tooltip("Roof: the ground under this object's roof. Doorway: the threshold of the NPC home on this object.")]
    [SerializeField] Kind kind = Kind.Roof;
    [Tooltip("How many villagers take cover here at most (one per place).")]
    [Min(1)] [SerializeField] int places = 2;

    public Kind ShelterKind => kind;
    public int Places => Mathf.Max(1, places);

    void OnEnable() { if (!all.Contains(this)) all.Add(this); }
    void OnDisable() { all.Remove(this); }

    /// <summary>Editor marker menu only.</summary>
    public void Setup(Kind shelterKind, int placeCount)
    {
        kind = shelterKind;
        places = Mathf.Max(1, placeCount);
    }

    /// <summary>Doorway: the threshold point and the way out (the NPC home's door when there is one).</summary>
    public void Threshold(out Vector3 point, out Vector3 outward)
    {
        NPCHome home = GetComponent<NPCHome>();
        point = home != null ? home.Door : transform.position;
        outward = (home != null ? home.DoorFacing : transform.rotation) * Vector3.forward;
        outward.y = 0f;
        outward = outward.sqrMagnitude > 0.01f ? outward.normalized : Vector3.forward;
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.3f, 0.6f, 1f);
        if (kind == Kind.Doorway)
        {
            Threshold(out Vector3 p, out Vector3 o);
            Gizmos.DrawWireSphere(p, 0.35f);
            Gizmos.DrawRay(p, o);
        }
        else Gizmos.DrawWireCube(transform.position + Vector3.up, new Vector3(1f, 2f, 1f));
    }
}
