using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// What the network replication of the NPCs reads from the routine on the host (lot mp_pnj, <see cref="NetNpcSync"/>;
/// what it carries: lot mp_pnj_outils, <see cref="NetNpcGearSync"/>), and the host's lantern shown on a client's copy.
/// Nothing here runs in solo.
/// </summary>
public partial class NPCRoutine
{
    /// <summary>Body hidden (indoors for the night, out hunting): the clients hide their copy too.</summary>
    internal bool NetBodyHidden => sheltered;

    // ───────── Host: what it carries (lot mp_pnj_outils) ─────────

    /// <summary>The world tool whose model it shows now, in the fist or put away on it (<paramref name="stowed"/>); null if none.</summary>
    internal LaidTool NetToolShown(out bool stowed)
    {
        stowed = false;
        if (worldTool == null || worldToolModel == null) return null;
        stowed = worldTool.Stowed;
        return worldTool;
    }

    /// <summary>The guard's spear in the right hand (<see cref="ShowGuardSpear"/>).</summary>
    internal bool NetGuardSpearShown => guardSpear != null && guardSpear.activeSelf;

    /// <summary>The night watch's spear in the left hand (<see cref="ShowGuardSpearLeft"/>).</summary>
    internal bool NetGuardSpearLeftShown => guardSpearLeft != null && guardSpearLeft.activeSelf;

    /// <summary>Its back rack (spear, bow, rod, basket), null if it never carried anything.</summary>
    internal NPCBackGear NetBackGear => backGear;

    // ───────── Client: the host's lantern on this copy (the routine itself is off) ─────────

    sbyte netLanternShown = -1;   // -1: this machine's own routine decides (solo, host)
    static readonly List<NPCRoutine> netLanternBearers = new List<NPCRoutine>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetNetStatics() { netLanternBearers.Clear(); }

    /// <summary>
    /// Network client: shows (or not) the lantern the host's copy carries; <see cref="NPCLanterns"/> builds, swings and
    /// lights it as for a living villager (<see cref="LanternShown"/> reads this value).
    /// </summary>
    internal void NetShowLantern(bool on)
    {
        if (animator == null) animator = GetComponentInChildren<NPCAnimator>(true);   // LanternHand (the routine's Update does not run)
        netLanternShown = (sbyte)(on ? 1 : 0);
        if (!on) return;
        NPCLanterns.Ensure();
        if (!netLanternBearers.Contains(this)) netLanternBearers.Add(this);
    }

    /// <summary>The routines whose lantern may be shown (<see cref="NPCLanterns"/>): the running ones, and on a network client the host's bearers.</summary>
    public static IEnumerable<NPCRoutine> LanternCandidates
    {
        get
        {
            foreach (NPCRoutine r in All) yield return r;
            if (netLanternBearers.Count == 0) yield break;
            netLanternBearers.RemoveAll(r => r == null || r.netLanternShown <= 0);
            foreach (NPCRoutine r in netLanternBearers) yield return r;
        }
    }
}
