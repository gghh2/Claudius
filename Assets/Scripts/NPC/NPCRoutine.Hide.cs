using UnityEngine;

/// <summary>
/// By day, the alarm of the hamlet's day watch (<see cref="HamletAlarm.RaiseByDay"/>, user decision of 2026-12-17: « aussi
/// cri et fuite »): a villager who does not fight runs home and goes in, the door shut, until the alarm has passed
/// (<see cref="HamletAlarm.AlarmSeconds"/>, renewed while the watcher still calls the beast out), then comes out and goes
/// back to its day. Not when its house is too far, or on the beast's side (it then runs away from it: NPCThreatResponse).
/// Hooks: NPCRoutine.NightWatch.cs (<see cref="UpdateHiding"/> in UpdateNightWatch, <see cref="UpdateHideShelter"/> in
/// UpdateShelteredWatch). Not saved.
/// </summary>
public partial class NPCRoutine
{
    /// <summary>A house farther than this is not run to (m).</summary>
    const float HideHomeMeters = 60f;
    /// <summary>A door this close to the beast, and closer to it than the villager, is not run to (m).</summary>
    const float HideDoorBeastMeters = 20f;
    const float HideRunFactor = 1.6f;
    const float HideDoorReach = 3f;

    float hideUntil = float.NegativeInfinity;
    bool hiding, hideWalking;

    /// <summary>Hiding from a beast by day (on its way home or indoors).</summary>
    public bool HidingFromBeast => hiding;

    /// <summary>
    /// Runs home to hide from a beast at <paramref name="beastAt"/> for <paramref name="seconds"/> (already hiding: the time
    /// is renewed). False if it cannot (night, no house in reach, house on the beast's side, busy elsewhere).
    /// </summary>
    public bool HideFromBeast(Vector3 beastAt, float seconds)
    {
        if (!errandsEnabled || !started || IsNight() || myHome == null || IsQuestBound()) return false;
        if (hiding) { hideUntil = Mathf.Max(hideUntil, Time.time + seconds); return true; }
        if (Current == State.Sheltered || Current == State.Away || hunt != null || lookoutPhase != LookoutPhase.None) return false;
        if (movement == null || movement.IsInDialogue || movement.RoutineSuspended) return false;
        Vector3 door = myHome.Door;
        if (WorldRouteGraph.FlatDistance(transform.position, door) > HideHomeMeters) return false;
        float doorToBeast = WorldRouteGraph.FlatDistance(door, beastAt);
        if (doorToBeast < HideDoorBeastMeters && doorToBeast < WorldRouteGraph.FlatDistance(transform.position, beastAt)) return false;

        ReleaseStormCover();   // NPCRoutine.Weather.cs: the beast before the rain
        if (choreBout) EndChoreBout();
        hideUntil = Time.time + seconds;
        if (WorldRouteGraph.FlatDistance(transform.position, door) <= HideDoorReach)
        {
            hiding = true;
            hideWalking = false;
            EnterShelter();
            LogHide("rentre se cacher chez lui");
            return true;
        }
        if (!StartTravel(Errand.Home, door, homeZone, travelSpeed * HideRunFactor, State.Travel)) return false;
        hiding = hideWalking = true;
        LogHide("court se cacher chez lui");
        return true;
    }

    /// <summary>UpdateNightWatch, by day: the run home. True while it handles the frame.</summary>
    bool UpdateHiding()
    {
        if (!hiding) return false;
        if (!hideWalking)
        {
            if (Current != State.Sheltered) hiding = false;   // let out by something else (time skip, load)
            return false;
        }
        if (IsNight() || Current != State.Travel) { hiding = hideWalking = false; return false; }   // cut (talk, flight, night)
        if (movement.HasDestination) return true;
        hideWalking = false;
        if (myHome != null && WorldRouteGraph.FlatDistance(transform.position, myHome.Door) <= HideDoorReach)
        {
            EnterShelter();
            LogHide("caché chez lui");
            return true;
        }
        hiding = false;   // did not get there: its day goes on (NPCThreatResponse still runs from what it sees)
        Enter(State.Idle);
        return true;
    }

    /// <summary>UpdateShelteredWatch, by day: indoors while the alarm lasts, then out at its door. True when it handled the frame.</summary>
    bool UpdateHideShelter()
    {
        if (!hiding) return false;
        if (Time.time < hideUntil) return true;
        hiding = hideWalking = false;
        RestoreFromShelter();
        if (myHome != null)
        {
            Vector3 facing = myHome.DoorFacing * Vector3.forward;
            facing.y = 0f;
            if (facing.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(facing);
        }
        Enter(State.Idle);
        nextDecisionTime = Time.time + Random.Range(0.5f, 5f);   // not the whole hamlet in the same second
        LogHide("ressort, l'alerte est passée");
        return true;
    }

    void LogHide(string what)
    {
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {name} (alerte de jour) : {what}");
    }
}
