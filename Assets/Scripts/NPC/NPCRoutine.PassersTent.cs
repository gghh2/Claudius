using UnityEngine;

/// <summary>
/// The night of an NPC without a bed (BUG-20261217-213437): a settler with no free bed in the houses, or a
/// travelling merchant halted in a hamlet, asks the hamlet's <see cref="PassersTent"/> for a berth at nightfall
/// (<see cref="PickNightSpot"/>). Granted: it still joins the vigil at the fire (a settler), then walks to the
/// tent's opening and lies down on its berth (<see cref="LieDown"/>), until the morning (<see cref="WakeUp"/>).
/// Refused (no tent near, every berth taken): the old night, lying by the fire or standing where it halts.
/// </summary>
public partial class NPCRoutine
{
    /// <summary>A halted merchant looks for a tent this close to where it halts (m).</summary>
    const float MerchantTentRadius = 70f;

    PassersTent passersTent;

    /// <summary>Sleeps (or will sleep) tonight on a berth of a passers' tent.</summary>
    public bool SleepsInPassersTent => passersTent != null && nightSpot == NightSpot.Tent;

    /// <summary>
    /// A berth of the nearest passers' tent for an NPC without a house: sets the night spot (<see cref="NightSpot.Tent"/>,
    /// the tent's hamlet for the vigil) and <paramref name="target"/> = the tent's opening. False: no tent or no berth.
    /// </summary>
    bool TryPassersTent(ref Vector3 target)
    {
        if (myHome != null || IsQuestBound()) { ReleaseTentBerth(); return false; }
        Vector3 from = errandsEnabled ? home : transform.position;
        PassersTent tent = PassersTent.Nearest(from, errandsEnabled ? HamletSearchRadius : MerchantTentRadius);
        if (tent != passersTent) ReleaseTentBerth();
        if (tent == null) return false;
        if (!tent.RequestBerth(gameObject, out int berth, out _, out string refusal))
        {
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
                Debug.Log($"[NPC] {name} : pas de couchage a la tente des passants ({refusal}).");
            return false;
        }
        passersTent = tent;
        nightSpot = NightSpot.Tent;
        nightHamlet = errandsEnabled ? tent.Hamlet : null;   // a merchant takes no part in the hamlet's evening (vigil, lights)
        hasNightFocus = false;
        target = NPCTravel.DryPointNear(tent.Entrance, 0.5f);
        return true;
    }

    /// <summary>At its night spot in the tent: lies down on its berth (snapped, facing along the mattress). False: not a tent night.</summary>
    bool LieInTent()
    {
        if (nightSpot != NightSpot.Tent || passersTent == null) return false;
        if (!passersTent.Holds(gameObject, out int berth))
        {
            // The berth was lost (tent emptied, taken back): lies down where it stands.
            passersTent = null;
            SetPose(BodyPose.Lie);
            return true;
        }
        Vector3 p = passersTent.BerthPoint(berth);
        float groundY = GroundYUnder(p);
        SetPose(BodyPose.Lie); // kinematic before the snap (as SitForVigil)
        PlaceFeetAt(new Vector3(p.x, groundY, p.z), passersTent.BerthFacing(berth));
        return true;
    }

    /// <summary>Gives the berth back (morning, or another night spot).</summary>
    void ReleaseTentBerth()
    {
        if (passersTent != null) passersTent.Release(gameObject);
        passersTent = null;
    }
}
