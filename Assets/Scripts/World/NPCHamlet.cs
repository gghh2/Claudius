using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A group of NPC homes around one settlement, with its campfire and lanterns.
/// Lighting is driven by the characters side (an NPC lights the fire at dusk);
/// until something calls SetLit, the Campfire / NightLight children keep their own
/// daylight behaviour. Placed by Tools/Claudius/World/Place NPC Homes.
/// </summary>
[DisallowMultipleComponent]
public class NPCHamlet : MonoBehaviour
{
    static readonly List<NPCHamlet> all = new List<NPCHamlet>();
    public static IReadOnlyList<NPCHamlet> All => all;

    [SerializeField] string zoneId;
    [SerializeField] Transform gatheringPoint;      // around the campfire, where NPCs meet in the evening
    [SerializeField] Campfire campfire;
    [SerializeField] List<NightLight> lanterns = new List<NightLight>();
    [SerializeField] List<NPCHome> homes = new List<NPCHome>();

    public string ZoneId => zoneId;
    public Vector3 GatheringPoint => gatheringPoint != null ? gatheringPoint.position : transform.position;
    public Campfire Campfire => campfire;
    public IReadOnlyList<NightLight> Lanterns => lanterns;
    public IReadOnlyList<NPCHome> Homes => homes;

    /// <summary>null = automatic (daylight), true / false = forced by an NPC.</summary>
    public bool? Lit { get; private set; }

    void OnEnable() { if (!all.Contains(this)) all.Add(this); }
    void OnDisable() { all.Remove(this); }

    /// <summary>
    /// Lights or puts out the hamlet's campfire and lanterns (true / false), or
    /// gives them back to the daylight cycle (null).
    /// </summary>
    public void SetLit(bool? lit)
    {
        Lit = lit;
        if (campfire != null) campfire.ForceLit = lit;
        foreach (NightLight l in lanterns) if (l != null) l.ForceLit = lit;
    }

    public static NPCHamlet Nearest(Vector3 p)
    {
        NPCHamlet best = null; float bd = float.MaxValue;
        foreach (NPCHamlet h in all) { float d = (h.transform.position - p).sqrMagnitude; if (d < bd) { bd = d; best = h; } }
        return best;
    }

    /// <summary>Editor placer only.</summary>
    public void Setup(string zone, Transform gathering, Campfire fire, List<NightLight> lamps, List<NPCHome> houses)
    {
        zoneId = zone; gatheringPoint = gathering; campfire = fire; lanterns = lamps; homes = houses;
    }
}
