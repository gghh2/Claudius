using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Weather in the villagers' day (SPEC_meteo §4.3, user decision of 2026-12-16): under a storm or a downpour
/// (<see cref="WeatherSystem.KeepsPeopleIn"/>, with hysteresis) an NPC drops its errand, hunt or chore and takes
/// cover where it is: under a roof, on a house's threshold or under a big tree within <see cref="CoverSearchRadius"/>
/// (<see cref="NPCStormCover"/>, one villager per place). It waits there, standing, looking out, until the rain
/// eases, then goes back to its day (its agenda decides: the chore, the work, home). No cover in reach: it waits
/// where it stands. Never while the player has business with it (quest bound). At nightfall the night takes over
/// (home, as usual). The vigil is called off by the rain (<see cref="VigilGoesOn"/>, NPCRoutine.Night.cs).
/// </summary>
public partial class NPCRoutine
{
    const float CoverSearchRadius = 40f;
    const float CoverArrival = 1.2f;
    const float CoverBlockedReach = 3f;     // blocked this close to the place: it is under cover enough
    const float CoverLeash = 2.5f;          // pushed farther than this from its place: seeks again
    const int MaxCoverRetries = 2;
    const int MaxCoverTries = 4;            // places tried in one go before waiting where it stands

    enum CoverPhase { None, Walking, Waiting }
    CoverPhase coverPhase;
    NPCStormCover.Spot coverSpot;
    bool coverInPlace;                      // no cover found: waits where it stands
    int coverRetries;
    readonly HashSet<long> coverRefused = new HashSet<long>(); // places it could not reach this storm

    /// <summary>Taking cover from the storm (on its way or waiting).</summary>
    public bool RainSheltered => coverPhase != CoverPhase.None;

    /// <summary>From <see cref="Decide"/>: true when the weather decides (<paramref name="walk"/>: a walk started).</summary>
    bool DecideWeatherShelter(bool questBound, out bool walk)
    {
        walk = false;
        if (questBound || !WeatherSystem.KeepsPeopleIn)
        {
            if (coverRefused.Count > 0 && coverPhase == CoverPhase.None) coverRefused.Clear(); // next storm: everything again
            return false;
        }
        if (coverPhase != CoverPhase.None) return true; // on its way or waiting (UpdateStormCover)
        SeekStormCover(out walk);
        return true;
    }

    /// <summary>Claims the best cover in reach and walks there; none: waits where it stands.</summary>
    void SeekStormCover(out bool walk)
    {
        walk = false;
        coverInPlace = false;
        for (int tries = 0; tries < MaxCoverTries; tries++)
        {
            if (!NPCStormCover.TryClaim(gameObject, transform.position, CoverSearchRadius, coverRefused, out coverSpot)) break;
            if (WorldRouteGraph.FlatDistance(transform.position, coverSpot.Position) <= CoverArrival)
            {
                BeginCoverWait();
                return;
            }
            List<Vector3> route = NPCTravel.Plan(transform.position, coverSpot.Position);
            if (route != null)
            {
                LeaveChat();
                SetAttention(null, false);
                ReleaseWatch();
                if (Posed && !sheltered) { napping = false; SetPose(BodyPose.Stand); }
                travelErrand = Errand.Home;   // never « arrives » (UpdateStormCover takes the end of the walk)
                travelTarget = coverSpot.Position;
                travelZone = anchorZone;
                travelPace = Pace(travelSpeed);
                travelFailures = 0;
                Current = State.Travel;
                movement.GoAlong(route, travelPace);
                coverPhase = CoverPhase.Walking;
                coverRetries = 0;
                walk = true;
                if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
                    Debug.Log($"[NPC] {name} : s'abrite de l'orage ({CoverLabel(coverSpot.Kind)}, {WorldRouteGraph.FlatDistance(transform.position, coverSpot.Position):F0} m)");
                return;
            }
            coverRefused.Add(coverSpot.Key);
            NPCStormCover.Release(gameObject);
        }
        coverInPlace = true;
        BeginCoverWait();
        WeatherSystem.Log($"{name} : aucun abri à {CoverSearchRadius:F0} m, attend sur place");
    }

    void BeginCoverWait()
    {
        movement.ClearDestination();
        Enter(State.Linger);
        coverPhase = CoverPhase.Waiting;
        WeatherSystem.Log($"{name} s'abrite ({(coverInPlace ? "sur place" : CoverLabel(coverSpot.Kind))})");
    }

    /// <summary>From Update, before the state switch: the walk to the cover and the wait. True when it handled the frame.</summary>
    bool UpdateStormCover()
    {
        if (coverPhase == CoverPhase.None) return false;
        if (coverPhase == CoverPhase.Waiting && !movement.IsFleeing)
        {
            if (Current == State.Greet) return false; // a nod to the player, then back to waiting
            // Back from a greeting or a talk with the player (both end in Idle): still under its cover.
            if (Current == State.Idle && (coverInPlace || WorldRouteGraph.FlatDistance(transform.position, coverSpot.Position) <= CoverLeash))
                Enter(State.Linger);
        }
        State expected = coverPhase == CoverPhase.Walking ? State.Travel : State.Linger;
        if (Current != expected || movement.IsFleeing || IsNight())
        {
            ReleaseStormCover(); // something else took over (a need, the night, a fright, the player)
            return false;
        }
        if (!WeatherSystem.KeepsPeopleIn)
        {
            ReleaseStormCover();
            coverRefused.Clear();
            Enter(State.Idle);
            nextDecisionTime = Time.time + Random.Range(0.5f, 8f); // not the whole hamlet in the same second
            WeatherSystem.Log($"{name} reprend après l'orage");
            return true;
        }

        if (coverPhase == CoverPhase.Waiting)
        {
            if (!coverInPlace && WorldRouteGraph.FlatDistance(transform.position, coverSpot.Position) > CoverLeash)
            {
                ReleaseStormCover(); // pushed off its place (or moved by a time skip): the next decision seeks again
                Enter(State.Idle);
                return true;
            }
            if (!coverInPlace)
            {
                Quaternion look = Quaternion.LookRotation(coverSpot.Facing);
                transform.rotation = Quaternion.Slerp(transform.rotation, look, 1f - Mathf.Exp(-3f * Time.deltaTime));
            }
            return true; // stands there (no stroll, no linger timer)
        }

        // Walking.
        if (movement.HasDestination) return true;
        float d = WorldRouteGraph.FlatDistance(transform.position, coverSpot.Position);
        bool blocked = movement.LastDestinationBlocked;
        if (d <= CoverArrival || blocked && d <= CoverBlockedReach)
        {
            BeginCoverWait();
            return true;
        }
        if (blocked && coverRetries < MaxCoverRetries)
        {
            coverRetries++;
            Vector3 aside = NPCTravel.DryPointNear(transform.position, 2f + 2f * coverRetries);
            List<Vector3> route = NPCTravel.Plan(aside, coverSpot.Position, true);
            if (route != null)
            {
                route.Insert(0, aside);
                movement.GoAlong(route, travelPace);
                return true;
            }
        }
        // Cannot get there: another place, or here.
        coverRefused.Add(coverSpot.Key);
        ReleaseStormCover();
        SeekStormCover(out _);
        return true;
    }

    /// <summary>Gives the cover back (time skip, interruption, end of the storm).</summary>
    void ReleaseStormCover()
    {
        if (coverPhase == CoverPhase.None && !coverInPlace) return;
        NPCStormCover.Release(gameObject);
        coverPhase = CoverPhase.None;
        coverInPlace = false;
    }

    static string CoverLabel(NPCStormCover.Kind kind)
    {
        switch (kind)
        {
            case NPCStormCover.Kind.Roof: return "sous un toit";
            case NPCStormCover.Kind.Doorway: return "sur le seuil d'une maison";
            default: return "sous un arbre";
        }
    }

    /// <summary>For the chat AI while taking cover (null otherwise).</summary>
    string DescribeStormCover()
    {
        if (coverPhase == CoverPhase.None) return null;
        string where = coverInPlace ? "faute d'abri à proximité, vous attendez sous la pluie" : "vous vous êtes mis à l'abri " + CoverLabel(coverSpot.Kind);
        string doing = coverPhase == CoverPhase.Walking ? "vous cherchiez un abri contre l'orage" : where + " en attendant que l'orage passe";
        return "Votre activité du moment : " + doing + ". Vous pouvez en parler naturellement si c'est pertinent.";
    }
}
