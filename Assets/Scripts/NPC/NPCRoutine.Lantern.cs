using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The villager's own hand lantern (lanternes_crochet, user decision of 2026-12-16): it hangs on a hook by the door
/// of its house (<see cref="LanternHooks"/>, a laid tool of <see cref="WorldTools"/>), it does not appear by magic.
///   - dusk: setting off for the night (<see cref="StartNight"/>: on its way, State.GoHome), a villager with a house
///     first walks to its hook, reaches up (UAL PickUp_Table) and takes a lantern; then on with its night (the fire,
///     the lighting round, the vigil, home). Too far from its door (<see cref="LanternFetchMaxMeters"/>) or none free
///     (a housemate took the last one): the night without a lantern. Interrupted on the way (a talk): tried again;
///   - the evening: always in its hand, walking, standing, seated or busy (user decision of 2026-12-17: no more set
///     down on the ground at a stop), lit when dark enough (<see cref="NPCLanterns"/>, capped lights); indoors with it
///     at bedtime;
///   - dawn: out of the door, it hangs it back on the hook (same gesture); away from home at dawn (a vigil elsewhere),
///     it hangs it when it next comes by (<see cref="LanternHangNearMeters"/>);
///   - time skip: placed at night, it has its lantern (taken during the skipped evening, <see cref="WorldTools.TakeNow"/>);
///     by day the lanterns are on their hooks (WorldTools' catch-up). A load: on the hooks, taken again at dusk.
/// Hooks: <see cref="UpdateLanternErrand"/> first in UpdateLightingRound (NPCRoutine.Lighting.cs), the gesture clip
/// through LightingGestureClip, <see cref="SyncLanternAfterSkip"/> in OnTimeSkipped (NPCRoutine.TimeSkip.cs).
/// </summary>
public partial class NPCRoutine
{
    const float LanternHookRadius = 4f;          // its home's lanterns hang this close to its door (m)
    const float LanternFetchMaxMeters = 400f;     // farther from its door when the night starts: no detour (the night spot is by its home anyway)
    const float LanternHangNearMeters = 40f;      // by day, its lantern still in hand, this close to the hook: hangs it
    const float LanternCheckSeconds = 1.5f;
    const float LanternGestureFallback = 1.2f;

    enum LanternStep { None, Fetch, Take, Return, Hang }

    LaidTool ownLantern;
    LanternStep lanternStep;
    float lanternSwapTime, lanternGestureEnd, nextLanternCheck;
    bool lanternTriedTonight;
    AnimationClip lanternGestureClip;

    /// <summary>Holds its own lantern (taken from its hook).</summary>
    public bool HasLantern => ownLantern != null && ownLantern.InHand && ownLantern.Holder == (Object)this;

    /// <summary>Its lantern is seen (NPCLanterns): its own, out of doors; a travelling merchant's own on the road at night.</summary>
    public bool LanternShown => netLanternShown >= 0 ? netLanternShown > 0 : !sheltered && (HasLantern || MerchantLanternOut);   // network client: the host's (NPCRoutine.Net.cs)

    /// <summary>In its hand: always while it is shown (walking or at a stop; user decision of 2026-12-17).</summary>
    public bool LanternInHand => LanternShown;

    /// <summary>Lit: shown, and dark enough (the pool's lights go to the nearest).</summary>
    public bool LanternLit => LanternShown && WorldDaylight.Night >= LanternLevel;

    bool LanternGesturing => lanternStep == LanternStep.Take || lanternStep == LanternStep.Hang;

    /// <summary>A travelling merchant on the road in the dark: its own lantern (personal gear, no hook).</summary>
    bool MerchantLanternOut
    {
        get
        {
            if (WorldDaylight.Night < LanternLevel || movement == null || !movement.RoutineSuspended || movement.IsFleeing) return false;
            if (merchant == null) merchant = GetComponent<TravellingMerchant>();
            return merchant != null && merchant.IsOnRoad;
        }
    }

    /// <summary>Clip of the reaching gesture at the hook while it plays (NPCRoutine.Lighting.cs LightingGestureClip), else null.</summary>
    AnimationClip LanternGestureClip() => LanternGesturing ? lanternGestureClip : null;

    // ───────── Every frame (from UpdateLightingRound) ─────────

    /// <summary>The lantern's own steps; True when it handled the frame (walking to the hook, the gesture).</summary>
    bool UpdateLanternErrand()
    {
        if (lanternStep != LanternStep.None) return RunLanternStep();
        if (Time.time < nextLanternCheck) return false;
        nextLanternCheck = Time.time + LanternCheckSeconds * Random.Range(0.8f, 1.2f);
        if (!errandsEnabled || IsQuestBound() || hunt != null) return false;
        if (IsNight()) return TryFetchLantern();
        lanternTriedTonight = false;
        return HasLantern && TryHangLantern();
    }

    /// <summary>Night started, on its way (GoHome): the detour to its hook first.</summary>
    bool TryFetchLantern()
    {
        if (lanternTriedTonight || HasLantern || myHome == null) return false;
        if (Current != State.GoHome || travelErrand != Errand.Home || LightingRound || inVigil) return false;
        lanternTriedTonight = true;
        Vector3 door = myHome.Door;
        if (WorldRouteGraph.FlatDistance(transform.position, door) > LanternFetchMaxMeters) return false;
        if (!WorldTools.TryReserve(ToolKind.Lantern, door, LanternHookRadius, door, LanternHookRadius, this, out LaidTool lantern))
        {
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC)) Debug.Log($"[NPC] {name} : pas de lanterne libre au crochet de sa maison, la nuit sans lumière");
            return false;
        }
        ownLantern = lantern;
        if (!WalkToLantern(LanternStep.Fetch))
        {
            WorldTools.Release(lantern, this);
            ownLantern = null;
            return false;
        }
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {name} va prendre sa lanterne au crochet ({WorldRouteGraph.FlatDistance(transform.position, lantern.HomePosition):F0} m)");
        return true;
    }

    /// <summary>Day, its lantern in hand, free and near its hook: hangs it back.</summary>
    bool TryHangLantern()
    {
        if (Current != State.Idle && Current != State.Linger && Current != State.Stroll && Current != State.Travel) return false;
        if (Posed || WorldRouteGraph.FlatDistance(transform.position, ownLantern.HomePosition) > LanternHangNearMeters) return false;
        if (!WalkToLantern(LanternStep.Return)) return false;
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC)) Debug.Log($"[NPC] {name} raccroche sa lanterne");
        return true;
    }

    /// <summary>To the hook (GoHome at its walking pace), or straight to the gesture when it stands there.</summary>
    bool WalkToLantern(LanternStep step)
    {
        lanternStep = step;
        if (WorldRouteGraph.FlatDistance(transform.position, ownLantern.HomePosition) <= WorldTools.Reach * 0.8f)
        {
            Current = State.GoHome;
            BeginLanternGesture();
            return true;
        }
        Vector3 stand = WorldTools.HomeStandPoint(ownLantern, transform.position);
        List<Vector3> route = NPCTravel.Plan(transform.position, stand);
        if (route == null) { lanternStep = LanternStep.None; return false; }
        LeaveChat();
        SetAttention(null, false);
        travelErrand = Errand.Home;
        travelTarget = stand;
        travelZone = homeZone;
        travelPace = Pace(walkSpeed);
        Current = State.GoHome;
        movement.GoAlong(route, travelPace);
        return true;
    }

    void BeginLanternGesture()
    {
        movement.ClearDestination();
        NPCToolProps props = NPCToolProps.Load();
        AnimationClip clip = props != null ? props.pickUpHigh : null;   // the hook at shoulder height
        float seconds = clip != null ? Mathf.Clamp(clip.length, 0.8f, 2.5f) : LanternGestureFallback;
        lanternGestureClip = clip;
        lanternSwapTime = Time.time + seconds * 0.5f;   // the hand reaches the hook
        lanternGestureEnd = Time.time + seconds;
        lanternStep = lanternStep == LanternStep.Fetch ? LanternStep.Take : LanternStep.Hang;
    }

    bool RunLanternStep()
    {
        bool hungBack = lanternStep == LanternStep.Hang && lanternSwapTime == 0f;   // put on the hook already, the arm comes down
        if (ownLantern == null || Current != State.GoHome || (ownLantern.Holder != (Object)this && !hungBack))
        {
            // Talked to, fled, a time skip: the step stops (a lantern only reserved goes back free; one in hand is kept).
            bool fetching = lanternStep == LanternStep.Fetch || lanternStep == LanternStep.Take;
            AbortLanternStep();
            if (fetching) lanternTriedTonight = false;   // tried again when its night goes on
            return false;
        }
        if (LanternGesturing)
        {
            FaceTowards(ownLantern.HomePosition);
            if (lanternSwapTime > 0f && Time.time >= lanternSwapTime)
            {
                lanternSwapTime = 0f;
                if (lanternStep == LanternStep.Take)
                {
                    if (!WorldTools.TryTake(ownLantern, this, transform.position)) { AbortLanternStep(); FinishLanternStep(true); return true; }
                    if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC)) Debug.Log($"[NPC] {name} prend sa lanterne");
                }
                else if (WorldTools.PutBack(ownLantern, this, transform.position) && GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
                    Debug.Log($"[NPC] {name} a raccroché sa lanterne");
            }
            if (Time.time < lanternGestureEnd) return true;
            bool took = lanternStep == LanternStep.Take;
            if (!took && ownLantern.Holder != (Object)this) ownLantern = null;   // on its hook
            lanternStep = LanternStep.None;
            lanternGestureClip = null;
            FinishLanternStep(took);
            return true;
        }

        // Walking to the hook.
        float d = WorldRouteGraph.FlatDistance(transform.position, ownLantern.HomePosition);
        if (movement.HasDestination)
        {
            if (d <= WorldTools.Reach * 0.8f) BeginLanternGesture();
            return true;
        }
        if (d <= WorldTools.Reach) { BeginLanternGesture(); return true; }
        // Stopped short (blocked): no lantern tonight / hung another time.
        bool fetch = lanternStep == LanternStep.Fetch;
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {name} n'atteint pas le crochet de sa lanterne ({d:F1} m)");
        AbortLanternStep();
        FinishLanternStep(fetch);
        return true;
    }

    /// <summary>After the hook: on with the night (taking), or a new decision (hanging).</summary>
    void FinishLanternStep(bool night)
    {
        if (night && IsNight()) { StartNight(); return; }
        Enter(State.Idle);
        nextDecisionTime = Time.time + Random.Range(0.5f, 3f);
    }

    void AbortLanternStep()
    {
        if (ownLantern != null && ownLantern.Holder == (Object)this && !ownLantern.InHand) WorldTools.Release(ownLantern, this);
        if (ownLantern != null && ownLantern.Holder != (Object)this) ownLantern = null;
        else if (ownLantern != null && !ownLantern.InHand) ownLantern = null;
        lanternStep = LanternStep.None;
        lanternGestureClip = null;
        lanternSwapTime = 0f;
    }

    /// <summary>
    /// Time skip (OnTimeSkipped, after the villager is placed): at night a villager with a house has its lantern
    /// (taken during the skipped evening), by day the lanterns are on their hooks (WorldTools' catch-up, order 140).
    /// </summary>
    void SyncLanternAfterSkip()
    {
        lanternStep = LanternStep.None;
        lanternGestureClip = null;
        lanternSwapTime = 0f;
        if (ownLantern != null && (ownLantern.Holder != (Object)this || !ownLantern.InHand)) ownLantern = null;
        if (!nightFlag) { lanternTriedTonight = false; return; }
        lanternTriedTonight = true;
        if (HasLantern || myHome == null) return;
        Vector3 door = myHome.Door;
        if (!WorldTools.TryReserve(ToolKind.Lantern, door, LanternHookRadius, door, LanternHookRadius, this, out LaidTool lantern)) return;
        if (WorldTools.TakeNow(lantern, this)) ownLantern = lantern;
        else WorldTools.Release(lantern, this);
    }
}
