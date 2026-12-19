using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The evening lighting of a hamlet, by hand (user decision of 2026-12-16): no light comes on by itself.
/// A villager back in its hamlet for the night (<see cref="ArriveForNight"/>) first lights the fire, then walks
/// to the lanterns and lights them one by one, with a short gesture (the kneeling clip at the fire, the reaching
/// clip at a lantern: <see cref="NPCChoreLibrary"/>, played by NPCChorePose without a tool). Each light is claimed
/// by one villager only (<see cref="NPCHamlet.TryClaimLightJob"/>, then <see cref="NPCHamlet.TryLight"/>): several
/// villagers back share the lanterns. When nothing is left, it goes on with its night (vigil, home).
/// A villager seated at the vigil gets up to light what is still dark (a lighter interrupted, a light given up).
/// A light it cannot reach is skipped for the night (another villager may manage). Dialogue, flight, morning:
/// the round stops and its claim is dropped.
/// Morning (user decision of 2026-12-17), the mirror: a villager up (<see cref="WakeUp"/>, then free: idle or strolling)
/// near its hamlet puts the lanterns still lit out one by one, same walk and same reaching gesture
/// (<see cref="NPCHamlet.TryClaimDouseJob"/>, then <see cref="NPCHamlet.TryDouse"/>); the last one out, the hamlet goes back
/// to daylight (the fire to its day smoulder). Nobody did it: HamletNightLighting puts the hamlet out one hour after
/// sunrise (<see cref="HamletNightLighting.SafetyHour"/>).
/// </summary>
public partial class NPCRoutine
{
    const int NoLightJob = -2;
    const float LightReach = 2.2f;          // flat distance to the light that counts as « at hand »
    const float LightBlockedReach = 3.5f;   // blocked this close (hearth stones, a wall): lights from there
    const float LightStandOff = 1f;         // stands this far in front of a lantern
    const float FireStandOff = 1.3f;
    const float FireGestureSeconds = 4f;
    const float LanternGestureSeconds = 2.5f;
    const float LightAtShare = 0.6f;        // the flame comes at this share of the gesture
    const int MaxLightRetries = 2;
    const float LightCheckInterval = 5f;    // seated at the vigil: looks for an unlit light this often (s)
    const float DouseCheckInterval = 6f;    // morning, free: looks for a lantern still lit this often (s)
    const float DouseRadius = 120f;         // that close to its hamlet's fire (as HamletNightLighting's « at home »)

    NPCHamlet lightHamlet;
    int lightJob = NoLightJob;
    Vector3 lightTarget;
    bool lightGesturing;
    bool lightApplied;
    float lightGestureEnd;
    float lightApplyTime;
    int lightRetries;
    float nextLightCheck;
    bool lightDousing;      // the round puts the lanterns out (morning) instead of lighting them
    bool douseOnWake;       // just up, its hamlet still lit: tries the morning round as soon as it is free
    float nextDouseCheck;
    readonly HashSet<int> lightSkipped = new HashSet<int>(); // lights this NPC could not reach tonight

    /// <summary>Doing the round of the hamlet lights (lighting them in the evening, putting them out in the morning).</summary>
    public bool LightingRound => lightJob != NoLightJob;

    /// <summary>Clip of the lighting gesture while it plays (NPCRoutine.Chores.cs LateUpdate), else null.</summary>
    AnimationClip LightingGestureClip()
    {
        AnimationClip lantern = LanternGestureClip();   // reaching for the lantern's hook (NPCRoutine.Lantern.cs)
        if (lantern != null) return lantern;
        if (!lightGesturing || lightJob == NoLightJob) return null;
        return NPCChoreLibrary.ClipFor(lightJob == NPCHamlet.FireJob ? ChoreKind.Hides : ChoreKind.Gather);
    }

    /// <summary>From <see cref="ArriveForNight"/> and the vigil: starts the round if a light of its hamlet is still to do.</summary>
    bool TryStartLightingRound()
    {
        NPCHamlet h = nightHamlet;
        if (h == null || !errandsEnabled || IsQuestBound()) return false;
        if (lightHamlet != h) { lightSkipped.Clear(); lightHamlet = h; }
        lightDousing = false;
        return NextLightJob();
    }

    /// <summary>Claims the next light and walks there (or lights it from here). False: nothing left for it.</summary>
    bool NextLightJob()
    {
        lightGesturing = false;
        int job = 0;
        while (lightHamlet != null && (lightDousing
                   ? lightHamlet.TryClaimDouseJob(gameObject, transform.position, lightSkipped, out job)
                   : lightHamlet.TryClaimLightJob(gameObject, transform.position, lightSkipped, out job)))
        {
            lightJob = job;
            lightRetries = 0;
            lightTarget = lightHamlet.LightPosition(job);
            if (WorldRouteGraph.FlatDistance(transform.position, lightTarget) <= LightReach)
            {
                BeginLightGesture();
                return true;
            }
            if (WalkToLight(LightStandSpot(job))) return true;
            lightHamlet.ReleaseLightClaims(gameObject);
            lightSkipped.Add(job);
        }
        lightJob = NoLightJob;
        return false;
    }

    /// <summary>Where to stand: in front of a lantern (a free, dry side), beside the fire on the side it comes from.</summary>
    Vector3 LightStandSpot(int job)
    {
        Vector3 at = lightTarget;
        Vector3 from = transform.position - at;
        from.y = 0f;
        if (from.sqrMagnitude < 0.01f) from = Vector3.forward;
        from.Normalize();
        if (job == NPCHamlet.FireJob) return NPCTravel.DryPointNear(at + from * FireStandOff, 0.4f);

        Vector3 fwd = lightHamlet.LightForward(job);
        fwd.y = 0f;
        fwd = fwd.sqrMagnitude > 0.01f ? fwd.normalized : from;
        Vector3 right = Vector3.Cross(Vector3.up, fwd);
        Vector3[] sides = { fwd, -fwd, right, -right };
        System.Array.Sort(sides, (a, b) => Vector3.Dot(b, from).CompareTo(Vector3.Dot(a, from))); // its side first
        foreach (Vector3 s in sides)
        {
            Vector3 p = at + s * LightStandOff;
            float y;
            if (!GroundSnap.TryTerrainHeight(p, out y)) continue;
            p.y = y;
            if (!NPCMovement.IsDryPoint(p)) continue;
            if (Physics.CheckCapsule(p + Vector3.up * 0.5f, p + Vector3.up * 1.6f, 0.25f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
            return p;
        }
        return NPCTravel.DryPointNear(at + from * LightStandOff, 1f);
    }

    /// <summary>Walks to <paramref name="spot"/> at its errand pace (the hand lantern comes with the dark: WantsLantern).</summary>
    bool WalkToLight(Vector3 spot)
    {
        List<Vector3> route = NPCTravel.Plan(transform.position, spot);
        if (route == null) return false;
        LeaveChat();
        SetAttention(null, false);
        if (Posed && !sheltered) { napping = false; SetPose(BodyPose.Stand); } // up from the vigil seat (kept)
        travelErrand = Errand.Home;
        travelTarget = spot;
        travelZone = homeZone;
        travelPace = Pace(travelSpeed);
        Current = State.GoHome;
        movement.GoAlong(route, travelPace);
        return true;
    }

    void BeginLightGesture()
    {
        movement.ClearDestination();
        if (Posed && !sheltered) { napping = false; SetPose(BodyPose.Stand); }
        Current = State.GoHome;
        lightGesturing = true;
        lightApplied = false;
        float seconds = lightJob == NPCHamlet.FireJob ? FireGestureSeconds : LanternGestureSeconds;
        lightApplyTime = Time.time + seconds * LightAtShare;
        lightGestureEnd = Time.time + seconds;
    }

    /// <summary>From Update, before the night: runs the round. True when it handled the frame.</summary>
    bool UpdateLightingRound()
    {
        if (UpdateLanternErrand()) return true;   // lanternes_crochet: the walk to the lantern's hook and the gesture (NPCRoutine.Lantern.cs)
        if (lightJob == NoLightJob) return TryStartDouseRound();
        bool wrongTime = lightDousing ? IsNight() : !IsNight();   // lighting is for the night, putting out for the day
        if (lightHamlet == null || Current != State.GoHome || wrongTime)
        {
            EndLightingRound(); // talked to, fled, morning (or night), time skip: the claim goes back
            return false;
        }

        if (lightGesturing)
        {
            FaceTowards(lightTarget);
            if (!lightApplied && Time.time >= lightApplyTime)
            {
                lightApplied = true;
                bool done = lightDousing ? lightHamlet.TryDouse(gameObject, lightJob) : lightHamlet.TryLight(gameObject, lightJob);
                if (done && GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
                    Debug.Log($"[NPC] {name} {(lightDousing ? "éteint" : "allume")} {(lightJob == NPCHamlet.FireJob ? "le feu" : $"la lanterne {lightJob}")} ({HamletLabel.Of(HamletStores.KeyOf(lightHamlet))})"
                              + (lightDousing && !lightHamlet.Lit.HasValue ? " : le hameau repasse au jour" : ""));
            }
            if (Time.time < lightGestureEnd) return true;
            if (!NextLightJob()) FinishLightingRound();
            return true;
        }

        float d = WorldRouteGraph.FlatDistance(transform.position, lightTarget);
        if (movement.HasDestination)
        {
            if (d <= LightReach * 0.75f) BeginLightGesture(); // at hand already: no need to reach the exact spot
            return true;
        }
        bool blocked = movement.LastDestinationBlocked;
        if (d <= LightReach || d <= LightBlockedReach && (blocked || WorldRouteGraph.FlatDistance(transform.position, travelTarget) <= 0.8f))
        {
            BeginLightGesture();
            return true;
        }
        if (blocked && lightRetries < MaxLightRetries)
        {
            lightRetries++;
            Vector3 aside = NPCTravel.DryPointNear(transform.position, 2f + 2f * lightRetries);
            List<Vector3> route = NPCTravel.Plan(aside, travelTarget, true);
            if (route != null)
            {
                route.Insert(0, aside);
                movement.GoAlong(route, travelPace);
                return true;
            }
        }
        // Out of reach: left for another villager, the next one for this one.
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {name} n'atteint pas {(lightJob == NPCHamlet.FireJob ? "le feu" : $"la lanterne {lightJob}")} ({d:F1} m), passe.");
        lightHamlet.ReleaseLightClaims(gameObject);
        lightSkipped.Add(lightJob);
        if (!NextLightJob()) FinishLightingRound();
        return true;
    }

    /// <summary>Nothing left for it: on with the night (evening), or a new decision (morning).</summary>
    void FinishLightingRound()
    {
        if (!lightDousing) { ResumeNightAfterLighting(); return; }
        EndLightingRound();
        Enter(State.Idle);
        nextDecisionTime = Time.time + Random.Range(0.5f, 3f);
    }

    /// <summary>Round over: on with the night (the vigil seat, home, the ring).</summary>
    void ResumeNightAfterLighting()
    {
        lightJob = NoLightJob;
        lightGesturing = false;
        StartNight();
    }

    /// <summary>Stops the round (claim dropped); the night flow takes over.</summary>
    void EndLightingRound()
    {
        if (lightHamlet != null) lightHamlet.ReleaseLightClaims(gameObject);
        lightJob = NoLightJob;
        lightGesturing = false;
        lightDousing = false;
    }

    /// <summary>From UpdateRest (vigil): a light still dark that nobody has claimed: gets up and lights it.</summary>
    bool CheckVigilLighting()
    {
        if (!inVigil || nightHamlet == null || Time.time < nextLightCheck) return false;
        nextLightCheck = Time.time + LightCheckInterval * Random.Range(0.8f, 1.4f);
        if (lightHamlet != nightHamlet) { lightSkipped.Clear(); lightHamlet = nightHamlet; }
        return nightHamlet.HasOpenLightJob(gameObject, lightSkipped) && TryStartLightingRound();
    }

    /// <summary>
    /// Morning (from UpdateLightingRound, nothing under way): just up, or free every few seconds, near its hamlet still
    /// lit: claims the nearest lantern still on and walks there to put it out. True when it set off.
    /// </summary>
    bool TryStartDouseRound()
    {
        if (!douseOnWake)
        {
            if (Time.time < nextDouseCheck) return false;
            nextDouseCheck = Time.time + DouseCheckInterval * Random.Range(0.8f, 1.4f);
        }
        NPCHamlet h = nightHamlet;
        if (h == null || !h.Lit.HasValue || IsNight() || GameClock.Instance == null || GameClock.Instance.HourOfDay >= HamletNightLighting.SafetyHour)
        {
            douseOnWake = false;
            return false;
        }
        // Free only: not at a tool, a hunt, a quest, a seat (just up: tried again as soon as it is free).
        if (!errandsEnabled || IsQuestBound() || hunt != null || worldTool != null || Posed) return false;
        if (Current != State.Idle && Current != State.Stroll) return false;
        douseOnWake = false;
        if (WorldRouteGraph.FlatDistance(transform.position, h.GatheringPoint) > DouseRadius) return false;
        if (lightHamlet != h) { lightSkipped.Clear(); lightHamlet = h; }
        if (!h.HasOpenDouseJob(gameObject, lightSkipped)) return false;
        lightDousing = true;
        if (!NextLightJob()) { lightDousing = false; return false; }
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {name} va éteindre les lanternes du hameau ({HamletLabel.Of(HamletStores.KeyOf(h))})");
        return true;
    }
}
