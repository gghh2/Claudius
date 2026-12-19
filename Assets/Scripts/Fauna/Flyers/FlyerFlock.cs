using UnityEngine;

public enum FlockState { Wander, Circle, Landing, Perched, TakeOff }
public enum FlyerState { Flying, Landing, Perched, Diving, Skimming }

/// <summary>One animal. Plain data, stored in arrays (no per-frame allocation).</summary>
public struct Flyer
{
    public Vector3 position, velocity;
    /// <summary>Perch (Landing / Perched) or dive point (Diving).</summary>
    public Vector3 target;
    /// <summary>Position relative to the flock centre in far (path-following) mode.</summary>
    public Vector3 offset;
    public Quaternion rotation;
    public FlyerState state;
    public float yaw, bank, pitch;
    public float scale, speedBias, altitudeBias;
    public float flapPhase, flapAmp, fold;
    public float flapTimer, glideTimer;
    public float stateTimer, delay, splashTimer;
    /// <summary>A wing beat started this frame (flap sounds).</summary>
    public bool beat;
    /// <summary>Taking off: flaps hard until airborne.</summary>
    public bool launched;
}

/// <summary>
/// Shared per-frame inputs of the flocks (filled by <see cref="FlyerManager"/>).
/// </summary>
public class FlyerContext
{
    public FlyerWorld World;
    public FlyerAudio Audio;
    public Vector3 CameraPosition;
    public Vector3 ListenerPosition;
    public float Daylight = 1f;
    /// <summary>Storm, strong gusts or downpour: every flock lands and waits (SPEC_meteo §4.5).</summary>
    public bool StormGrounded;
}

/// <summary>
/// A flock (small birds) or loose group (pterosaurs): a state machine at the
/// group level (wander between points of interest, circle a thermal, land,
/// rest, take off) and the flight of each individual.
///
/// Near the camera every individual is simulated (boids: separation,
/// alignment, cohesion + goal + altitude band above the obstacles + flapping /
/// gliding + banking). Far away the group centre follows its path and the
/// individuals keep a fixed formation around it (cheap).
/// </summary>
public class FlyerFlock
{
    const float ArriveRadius = 50f;
    const float WanderTimeout = 120f;
    const float LandingTimeout = 45f;
    const float NearHysteresis = 60f;

    public readonly FlyingCreatureConfig Config;
    public readonly Flyer[] Birds;
    public readonly Vector3[] Perches;
    public int Count => Birds.Length;

    public FlockState State { get; private set; }
    public Vector3 Home;
    public Vector3 Goal { get; private set; }
    public Vector3 Centre { get; private set; }
    public Vector3 CentreVelocity { get; private set; }
    public bool Near { get; private set; }
    public bool Roosting { get; private set; }
    public bool Panicking => panicTimer > 0f;
    /// <summary>Optional per-flock render data (pooled prefab instances).</summary>
    public object RenderData;

    readonly FlyerWorld world;
    float stateTimer, panicTimer;
    float circleRadius, circleDir, circleBoost;
    Vector3 circleCentre, panicAway;
    float nextCall, nextFishCheck;
    float nextRoostSearch;
    bool nightFlyer, wasActive = true;

    bool Soaring => Config.flapDuty < 0.25f;

    public FlyerFlock(FlyingCreatureConfig config, int count, Vector3 home, FlyerWorld world, bool startPerched, float daylight)
    {
        Config = config;
        this.world = world;
        Birds = new Flyer[count];
        Perches = new Vector3[count];
        Home = home;

        float mid = Mathf.Lerp(config.altitudeBand.x, config.altitudeBand.y, 0.5f);
        Vector3 c = new Vector3(home.x, world.Clearance(home.x, home.z) + mid, home.z);
        Centre = c;
        Vector3 dir = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward;
        CentreVelocity = dir * config.cruiseSpeed;
        for (int i = 0; i < count; i++)
        {
            ref Flyer b = ref Birds[i];
            b.scale = Random.Range(config.sizeVariation.x, config.sizeVariation.y);
            b.speedBias = Random.Range(0.92f, 1.08f);
            b.altitudeBias = Random.value;
            b.offset = RandomOffset();
            b.position = c + b.offset;
            b.velocity = CentreVelocity;
            b.rotation = Quaternion.LookRotation(dir);
            b.yaw = Quaternion.LookRotation(dir).eulerAngles.y;
            b.flapPhase = Random.Range(0f, Mathf.PI * 2f);
            b.state = FlyerState.Flying;
        }
        nextCall = Time.time + Random.Range(config.callInterval.x, config.callInterval.y);
        nextFishCheck = Time.time + Random.Range(1f, config.fishingCheckInterval);

        bool active = IsActive(daylight);
        wasActive = active;
        NewGoal();
        if (startPerched || !active)
        {
            BeginLanding(!active);
            FinishLandingInstantly();
            stateTimer = Random.Range(config.restDuration.x * 0.3f, config.restDuration.y);
        }
    }

    Vector3 RandomOffset()
    {
        Vector3 o = Random.insideUnitSphere * Config.formationSpread;
        o.y = (Random.value - 0.5f) * Config.verticalSpread;
        return o;
    }

    // ================================================================== group state

    bool IsActive(float daylight) => !Config.diurnal || nightFlyer || daylight >= Config.roostBelowDaylight;

    public void Step(float dt, FlyerContext ctx)
    {
        if (dt <= 0f) return;
        stateTimer -= dt;
        if (panicTimer > 0f) panicTimer -= dt;

        // Day / night: roll once per dusk whether this flock keeps flying tonight.
        bool activeNow = !Config.diurnal || ctx.Daylight >= Config.roostBelowDaylight;
        if (!activeNow && wasActive) nightFlyer = Random.value < Config.nightFlightChance;
        if (activeNow) nightFlyer = false;
        wasActive = activeNow;
        bool active = (activeNow || nightFlyer) && !ctx.StormGrounded;

        switch (State)
        {
            case FlockState.Wander:
                if (!active) { TryRoost(); break; }
                if (HorizontalDistance(Centre, Goal) < ArriveRadius || stateTimer <= 0f) OnArrived();
                break;
            case FlockState.Circle:
                if (!active) { TryRoost(); break; }
                circleBoost = Mathf.Min(Config.circleClimb, circleBoost + dt * 0.8f);
                if (stateTimer <= 0f) OnArrived(false);
                break;
            case FlockState.TakeOff:
                if (stateTimer <= 0f) State = FlockState.Wander;
                break;
            case FlockState.Landing:
                if (AllPerched()) { State = FlockState.Perched; stateTimer = Random.Range(Config.restDuration.x, Config.restDuration.y); }
                else if (stateTimer <= 0f) { FinishLandingInstantly(); }
                break;
            case FlockState.Perched:
                if (!active) { Roosting = true; break; }
                if (Roosting)
                {
                    // Morning: staggered take-off of the roosts.
                    Roosting = false;
                    stateTimer = Random.Range(0f, 60f);
                }
                if (stateTimer <= 0f) TakeOff(RandomHorizontal(), false);
                break;
        }

        float camDist = HorizontalDistance(Centre, ctx.CameraPosition);
        bool wantNear = camDist < Config.simulationRadius + (Near ? NearHysteresis : 0f);
        if (wantNear != Near)
        {
            if (!wantNear) EnterFar();
            Near = wantNear;
        }

        if (Near) StepNear(dt, ctx, active);
        else StepFar(dt);

        UpdateCalls(ctx, active);
    }

    void TryRoost()
    {
        if (Time.time < nextRoostSearch) return;
        nextRoostSearch = Time.time + 10f;
        BeginLanding(true);
    }

    void OnArrived(bool allowCircle = true)
    {
        float r = Random.value;
        if (r < Config.perchChance) { BeginLanding(false); return; }
        if (allowCircle && r < Config.perchChance + Config.circleChance) { BeginCircle(); return; }
        NewGoal();
    }

    void NewGoal()
    {
        Vector3 g;
        world.TryRandomPoint(Config.habitats, Home, Config.homeRange, out g);
        Goal = g;
        State = FlockState.Wander;
        stateTimer = WanderTimeout;
        circleBoost = 0f;
    }

    void BeginCircle()
    {
        State = FlockState.Circle;
        circleCentre = new Vector3(Goal.x, 0f, Goal.z);
        circleRadius = Random.Range(Config.circleRadius.x, Config.circleRadius.y);
        circleDir = Random.value < 0.5f ? -1f : 1f;
        stateTimer = Random.Range(Config.circleDuration.x, Config.circleDuration.y);
        circleBoost = 0f;
    }

    void BeginLanding(bool roost)
    {
        FlyerPerch mask = Config.perches;
        if (roost && (mask & ~FlyerPerch.Ground) != 0) mask &= ~FlyerPerch.Ground; // no sleeping on the ground
        float radius = Config.perchSearchRadius * (roost ? 3f : 1f);
        bool found = world.FindPerches(mask, Centre, radius, Config.groundSpread, Perches, Count)
                  || (roost && world.FindPerches(mask, Centre, 800f, Config.groundSpread, Perches, Count));
        if (!found) { NewGoal(); return; }

        Vector3 sum = Vector3.zero;
        for (int i = 0; i < Count; i++)
        {
            ref Flyer b = ref Birds[i];
            sum += Perches[i];
            b.target = Perches[i];
            if (b.state == FlyerState.Perched) continue;
            b.state = FlyerState.Landing;
            b.stateTimer = 0f;
            b.delay = 0f;
        }
        Goal = sum / Count;
        State = FlockState.Landing;
        stateTimer = LandingTimeout;
        Roosting = roost;
        circleBoost = 0f;
    }

    void FinishLandingInstantly()
    {
        for (int i = 0; i < Count; i++)
        {
            ref Flyer b = ref Birds[i];
            if (b.state != FlyerState.Landing && b.state != FlyerState.Perched) b.target = Perches[i];
            Perch(ref b, true);
        }
        Centre = Goal;
        State = FlockState.Perched;
        stateTimer = Random.Range(Config.restDuration.x, Config.restDuration.y);
    }

    bool AllPerched()
    {
        for (int i = 0; i < Count; i++) if (Birds[i].state != FlyerState.Perched) return false;
        return true;
    }

    void TakeOff(Vector3 away, bool panic)
    {
        for (int i = 0; i < Count; i++)
        {
            ref Flyer b = ref Birds[i];
            if (b.state != FlyerState.Perched && b.state != FlyerState.Landing) continue;
            bool wasPerched = b.state == FlyerState.Perched;
            b.state = FlyerState.Flying;
            b.delay = wasPerched ? (panic ? Random.Range(0f, 0.35f) : Random.Range(0f, 2.5f)) : 0f;
            Vector3 h = (away + Random.insideUnitSphere * 0.5f); h.y = 0f;
            if (h.sqrMagnitude < 0.01f) h = RandomHorizontal();
            h.Normalize();
            b.velocity = h * Config.minSpeed + Vector3.up * Config.maxClimbRate * 1.2f;
            b.flapTimer = Random.Range(1.5f, 2.5f);
            b.glideTimer = 0f;
            b.launched = true;
        }
        Roosting = false;
        NewGoal();
        if (panic)
        {
            Goal = Centre + away * Mathf.Min(Config.homeRange, 250f);
        }
        State = FlockState.TakeOff;
        stateTimer = 3f;
    }

    /// <summary>A threat (player, predator, loud noise) at <paramref name="from"/>.</summary>
    public bool Scatter(Vector3 from)
    {
        Vector3 away = Centre - from; away.y = 0f;
        if (away.sqrMagnitude < 0.01f) away = RandomHorizontal();
        away.Normalize();
        panicTimer = Config.panicDuration;
        panicAway = away;
        if (State == FlockState.Perched || State == FlockState.Landing)
        {
            TakeOff(away, true);
            FlyingFaunaHooks.RaiseScattered(Config.speciesId, Centre);
            return true;
        }
        Goal = Centre + away * Mathf.Min(Config.homeRange, 250f);
        if (State == FlockState.Circle) State = FlockState.Wander;
        stateTimer = WanderTimeout;
        for (int i = 0; i < Count; i++) Birds[i].flapTimer = Mathf.Max(Birds[i].flapTimer, 1.5f);
        return false;
    }

    /// <summary>Moves the whole flock to a new home (out of sight), flying.</summary>
    public void Relocate(Vector3 newHome, float daylight)
    {
        Home = newHome;
        float mid = Mathf.Lerp(Config.altitudeBand.x, Config.altitudeBand.y, 0.5f);
        Centre = new Vector3(newHome.x, world.Clearance(newHome.x, newHome.z) + mid, newHome.z);
        for (int i = 0; i < Count; i++)
        {
            ref Flyer b = ref Birds[i];
            b.state = FlyerState.Flying;
            b.delay = 0f;
            b.position = Centre + b.offset;
            b.velocity = CentreVelocity;
        }
        Roosting = false;
        panicTimer = 0f;
        NewGoal();
        if (!IsActive(daylight)) { BeginLanding(true); FinishLandingInstantly(); }
    }

    // ================================================================== far mode (path following)

    void EnterFar()
    {
        // Rebuild the formation from the current positions.
        Vector3 sum = Vector3.zero, vel = Vector3.zero;
        int n = 0;
        for (int i = 0; i < Count; i++)
        {
            if (Birds[i].state == FlyerState.Perched) continue;
            sum += Birds[i].position; vel += Birds[i].velocity; n++;
        }
        if (n == 0) return;
        Centre = sum / n;
        CentreVelocity = vel / n;
        for (int i = 0; i < Count; i++)
        {
            ref Flyer b = ref Birds[i];
            b.offset = Vector3.ClampMagnitude(b.position - Centre, Config.formationSpread * 1.5f);
            if (b.state == FlyerState.Diving || b.state == FlyerState.Skimming) b.state = FlyerState.Flying;
        }
    }

    void StepFar(float dt)
    {
        if (State == FlockState.Perched) return;
        if (State == FlockState.Landing) { FinishLandingInstantly(); return; }

        Vector3 hv = CentreVelocity; hv.y = 0f;
        Vector3 fwd = hv.sqrMagnitude > 0.01f ? hv.normalized : Vector3.forward;
        Vector3 goalDir = GoalDirection(Centre);
        Vector3 newFwd = Vector3.RotateTowards(fwd, goalDir, Config.turnRate * 0.5f * Mathf.Deg2Rad * dt, 0f);
        newFwd.y = 0f; newFwd.Normalize();
        float yawRate = Vector3.SignedAngle(fwd, newFwd, Vector3.up) / dt;

        Vector3 ahead = Centre + newFwd * Config.cruiseSpeed * Config.lookAhead;
        float floor = Mathf.Max(world.Clearance(Centre.x, Centre.z), world.Clearance(ahead.x, ahead.z));
        float targetY = floor + Mathf.Lerp(Config.altitudeBand.x, Config.altitudeBand.y, 0.5f) + circleBoost;
        float vy = Mathf.Clamp((targetY - Centre.y) * 0.4f, -Config.maxSinkRate, Config.maxClimbRate);
        float speed = Config.cruiseSpeed * (Panicking ? Config.panicSpeedMultiplier : 1f);
        CentreVelocity = newFwd * speed + Vector3.up * vy;
        Vector3 c = Centre + CentreVelocity * dt;
        if (c.y < floor + 2f) c.y = floor + 2f;
        Centre = c;

        float bank = Mathf.Clamp(-yawRate * Config.bankPerTurnRate, -Config.maxBank, Config.maxBank);
        Quaternion rot = Quaternion.LookRotation(newFwd) * Quaternion.Euler(-Mathf.Atan2(vy, speed) * Mathf.Rad2Deg * Config.pitchResponse, 0f, bank);
        for (int i = 0; i < Count; i++)
        {
            ref Flyer b = ref Birds[i];
            b.state = FlyerState.Flying;
            b.delay = 0f;
            b.position = c + b.offset;
            b.velocity = CentreVelocity;
            b.rotation = rot;
            b.bank = bank;
            b.fold = Mathf.MoveTowards(b.fold, 0f, dt * 2f);
            bool flapping = UpdateFlapping(ref b, dt, vy, speed, Panicking || State == FlockState.TakeOff);
            Animate(ref b, dt, flapping);
        }
    }

    // ================================================================== near mode (full simulation)

    void StepNear(float dt, FlyerContext ctx, bool active)
    {
        // Centre of the airborne individuals.
        Vector3 sum = Vector3.zero, vel = Vector3.zero;
        int n = 0;
        for (int i = 0; i < Count; i++)
        {
            FlyerState s = Birds[i].state;
            if (s == FlyerState.Perched || Birds[i].delay > 0f) continue;
            sum += Birds[i].position; vel += Birds[i].velocity; n++;
        }
        if (n > 0) { Centre = sum / n; CentreVelocity = vel / n; }
        else if (State == FlockState.Perched) Centre = Goal;

        if (Config.fishingChance > 0f && active && Time.time >= nextFishCheck)
        {
            nextFishCheck = Time.time + Config.fishingCheckInterval * Random.Range(0.7f, 1.3f);
            if ((State == FlockState.Wander || State == FlockState.Circle) && Random.value < Config.fishingChance)
                TryStartFishing();
        }

        for (int i = 0; i < Count; i++)
        {
            ref Flyer b = ref Birds[i];
            b.beat = false;
            switch (b.state)
            {
                case FlyerState.Flying: StepFlying(ref b, i, dt); break;
                case FlyerState.Landing: StepLanding(ref b, dt); break;
                case FlyerState.Perched: StepPerched(ref b, dt); break;
                case FlyerState.Diving: StepDiving(ref b, dt); break;
                case FlyerState.Skimming: StepSkimming(ref b, dt, ctx); break;
            }

            if (b.beat && Config.flapClips != null && Config.flapClips.Length > 0 && Random.value < Config.flapSoundChance
                && (b.position - ctx.ListenerPosition).sqrMagnitude < Config.flapDistance.y * Config.flapDistance.y)
                ctx.Audio.Play(Config.flapClips, b.position, Config.flapVolume, Config.flapDistance);
        }
    }

    Vector3 GoalDirection(Vector3 pos)
    {
        Vector3 d;
        if (Panicking) return panicAway;
        if (State == FlockState.Circle)
        {
            Vector3 r = pos - circleCentre; r.y = 0f;
            float dist = r.magnitude;
            if (dist < 0.01f) return RandomHorizontal();
            Vector3 rn = r / dist;
            Vector3 tangent = Vector3.Cross(Vector3.up, rn) * circleDir;
            d = tangent + rn * Mathf.Clamp((circleRadius - dist) / circleRadius * 2f, -1.5f, 1.5f);
        }
        else
        {
            d = Goal - pos;
        }
        d.y = 0f;
        return d.sqrMagnitude > 0.0001f ? d.normalized : Vector3.forward;
    }

    void StepFlying(ref Flyer b, int index, float dt)
    {
        if (b.delay > 0f)
        {
            // Still on the perch, about to take off.
            b.delay -= dt;
            StepPerchedPose(ref b, dt);
            return;
        }
        b.fold = Mathf.MoveTowards(b.fold, 0f, dt * 3f);

        Vector3 pos = b.position, vel = b.velocity;
        Vector3 hv = new Vector3(vel.x, 0f, vel.z);
        float hs = hv.magnitude;
        Vector3 fwd = hs > 0.01f ? hv / hs : GoalDirection(pos);

        // --- boids (horizontal)
        Vector3 sep = Vector3.zero, ali = Vector3.zero, coh = Vector3.zero;
        int n = 0;
        float nR2 = Config.neighbourRadius * Config.neighbourRadius;
        float sD = Config.separationDistance, sD2 = sD * sD;
        for (int j = 0; j < Birds.Length; j++)
        {
            if (j == index) continue;
            if (Birds[j].state != FlyerState.Flying || Birds[j].delay > 0f) continue;
            Vector3 d = Birds[j].position - pos;
            float d2 = d.sqrMagnitude;
            if (d2 > nR2) continue;
            n++;
            ali += Birds[j].velocity;
            coh += Birds[j].position;
            if (d2 < sD2 && d2 > 0.0001f) sep -= d * (sD / d2);
        }
        Vector3 steer = Vector3.zero;
        if (n > 0)
        {
            Vector3 a = ali / n; a.y = 0f;
            if (a.sqrMagnitude > 0.01f) steer += a.normalized * Config.alignmentWeight;
            Vector3 c = coh / n - pos; c.y = 0f;
            float cm = c.magnitude;
            if (cm > 0.01f) steer += c / cm * (Config.cohesionWeight * Mathf.Clamp01(cm / Config.neighbourRadius));
        }
        sep.y = 0f;
        steer += Vector3.ClampMagnitude(sep, 3f) * Config.separationWeight;
        steer += GoalDirection(pos) * Config.goalWeight * (Panicking ? 2f : 1f);

        Vector3 desired = fwd + steer; desired.y = 0f;
        if (desired.sqrMagnitude < 0.0001f) desired = fwd;
        float turn = Config.turnRate * Mathf.Deg2Rad * dt * (Panicking ? 1.5f : 1f);
        Vector3 newFwd = Vector3.RotateTowards(fwd, desired.normalized, turn, 0f);
        newFwd.y = 0f;
        newFwd.Normalize();
        float yawRate = Vector3.SignedAngle(fwd, newFwd, Vector3.up) / dt;

        // --- altitude band above the obstacles, with look-ahead
        float lookSpeed = Mathf.Max(hs, Config.minSpeed);
        Vector3 ahead = pos + newFwd * lookSpeed * Config.lookAhead;
        Vector3 mid = pos + newFwd * lookSpeed * Config.lookAhead * 0.5f;
        float floor = Mathf.Max(world.Clearance(pos.x, pos.z), Mathf.Max(world.Clearance(mid.x, mid.z), world.Clearance(ahead.x, ahead.z)));
        float band = Mathf.Lerp(Config.altitudeBand.x, Config.altitudeBand.y, b.altitudeBias);
        float boost = State == FlockState.Circle ? circleBoost : 0f;
        if (Panicking) boost += Config.altitudeBand.x;
        float targetY = floor + band + boost;
        float vyWanted = Mathf.Clamp((targetY - pos.y) * 0.4f, -Config.maxSinkRate, Config.maxClimbRate);
        if (pos.y < floor + Config.altitudeBand.x * 0.5f) vyWanted = Config.maxClimbRate * 1.3f;
        float vy = Mathf.MoveTowards(vel.y, vyWanted, 4f * dt);

        // --- flapping vs gliding, speed
        bool thermal = State == FlockState.Circle && Soaring; // rising air: soar, no beats
        bool forced = Panicking || State == FlockState.TakeOff || b.launched;
        bool flapping = UpdateFlapping(ref b, dt, thermal ? 0f : vy, hs, forced);
        float targetSpeed = Config.cruiseSpeed * b.speedBias * (Panicking ? Config.panicSpeedMultiplier : 1f);
        if (flapping) hs = Mathf.MoveTowards(hs, targetSpeed, 3f * dt);
        else hs += (-Config.glideSpeedLoss - vy * 0.5f) * dt; // gliding trades height for speed
        if (thermal) hs = Mathf.MoveTowards(hs, targetSpeed * 0.85f, 2f * dt);
        hs = Mathf.Clamp(hs, Config.minSpeed, Config.maxSpeed * (Panicking ? Config.panicSpeedMultiplier : 1f));
        b.launched = false;

        b.velocity = newFwd * hs + Vector3.up * vy;
        pos += b.velocity * dt;
        float hardFloor = world.Clearance(pos.x, pos.z) + 0.5f;
        if (pos.y < hardFloor) pos.y = hardFloor;
        b.position = pos;

        float k4 = 1f - Mathf.Exp(-4f * dt);
        b.bank = Mathf.Lerp(b.bank, Mathf.Clamp(-yawRate * Config.bankPerTurnRate, -Config.maxBank, Config.maxBank), k4);
        b.pitch = Mathf.Lerp(b.pitch, -Mathf.Atan2(vy, hs) * Mathf.Rad2Deg * Config.pitchResponse, k4);
        b.yaw = Mathf.Atan2(newFwd.x, newFwd.z) * Mathf.Rad2Deg;
        b.rotation = Quaternion.Euler(b.pitch, b.yaw, b.bank);
        Animate(ref b, dt, flapping);
    }

    void StepLanding(ref Flyer b, float dt)
    {
        b.stateTimer += dt;
        Vector3 to = b.target - b.position;
        float hd = Mathf.Sqrt(to.x * to.x + to.z * to.z);
        float dist = to.magnitude;
        if (dist < 0.3f || b.stateTimer > LandingTimeout) { Perch(ref b, false); return; }

        float speed = Mathf.Clamp(dist * 0.6f, Config.landingSpeed, Config.cruiseSpeed);
        // Approach from above, then drop onto the perch.
        Vector3 aim = hd < 4f ? b.target : b.target + Vector3.up * Mathf.Min(hd * 0.35f, 25f);
        Vector3 dir = (aim - b.position).normalized;
        Vector3 cur = b.velocity.sqrMagnitude > 0.01f ? b.velocity.normalized : dir;
        float prevYaw = b.yaw;
        Vector3 nd = Vector3.RotateTowards(cur, dir, Config.turnRate * 1.8f * Mathf.Deg2Rad * dt, 0f);
        if (hd > 12f)
        {
            float floor = world.Clearance(b.position.x, b.position.z);
            if (b.position.y < floor + 2f && nd.y < 0.15f) { nd.y = 0.3f; nd.Normalize(); }
        }
        float step = Mathf.Min(speed * dt, dist);
        b.velocity = nd * speed;
        b.position += nd * step;

        Vector3 h = new Vector3(nd.x, 0f, nd.z);
        if (h.sqrMagnitude > 0.0001f) b.yaw = Mathf.Atan2(h.x, h.z) * Mathf.Rad2Deg;
        float yawRate = Mathf.DeltaAngle(prevYaw, b.yaw) / dt;
        float k4 = 1f - Mathf.Exp(-4f * dt);
        bool flare = hd < 6f;
        b.bank = Mathf.Lerp(b.bank, Mathf.Clamp(-yawRate * Config.bankPerTurnRate, -Config.maxBank, Config.maxBank), k4);
        b.pitch = Mathf.Lerp(b.pitch, flare ? -30f : -Mathf.Asin(Mathf.Clamp(nd.y, -1f, 1f)) * Mathf.Rad2Deg * Config.pitchResponse, k4);
        b.rotation = Quaternion.Euler(b.pitch, b.yaw, b.bank);
        b.fold = Mathf.MoveTowards(b.fold, 0f, dt * 2f);
        bool flapping = flare || nd.y > 0.3f;
        if (!flapping) UpdateFlapping(ref b, dt, nd.y * speed, speed, false);
        Animate(ref b, dt, flapping || b.flapTimer > 0f);
    }

    void Perch(ref Flyer b, bool instant)
    {
        if (instant)
        {
            b.fold = 1f;
            b.flapAmp = 0f;
            b.pitch = 0f;
            b.bank = 0f;
            b.rotation = Quaternion.Euler(0f, b.yaw, 0f);
        }
        b.state = FlyerState.Perched;
        b.position = b.target;
        b.velocity = Vector3.zero;
        b.delay = 0f;
        b.flapTimer = 0f;
        b.glideTimer = 0f;
    }

    void StepPerched(ref Flyer b, float dt)
    {
        StepPerchedPose(ref b, dt);
        // Look around now and then.
        if (Random.value < dt * 0.08f) b.yaw += Random.Range(-70f, 70f);
    }

    void StepPerchedPose(ref Flyer b, float dt)
    {
        b.fold = Mathf.MoveTowards(b.fold, 1f, dt * 1.5f);
        float k = 1f - Mathf.Exp(-5f * dt);
        b.pitch = Mathf.Lerp(b.pitch, 0f, k);
        b.bank = Mathf.Lerp(b.bank, 0f, k);
        b.rotation = Quaternion.Euler(b.pitch, b.yaw, b.bank);
        Animate(ref b, dt, false);
    }

    // ================================================================== fishing (skim the water)

    void TryStartFishing()
    {
        int i = Random.Range(0, Count);
        ref Flyer b = ref Birds[i];
        if (b.state != FlyerState.Flying || b.delay > 0f) return;
        Vector3 fwd = new Vector3(b.velocity.x, 0f, b.velocity.z);
        if (fwd.sqrMagnitude < 0.01f) return;
        fwd.Normalize();
        float lead = Mathf.Clamp((b.position.y - world.WaterLevel) * 1.6f, 30f, 90f);
        Vector3 t = b.position + fwd * lead;
        Vector3 after = t + fwd * (Config.cruiseSpeed * Config.skimDuration + 10f);
        if (!world.IsWater(t.x, t.z) || !world.IsWater(after.x, after.z)) return;
        b.state = FlyerState.Diving;
        b.target = new Vector3(t.x, world.WaterLevel + Config.skimHeight, t.z);
        b.stateTimer = 0f;
    }

    void StepDiving(ref Flyer b, float dt)
    {
        b.stateTimer += dt;
        Vector3 to = b.target - b.position;
        if (b.position.y <= b.target.y + 0.6f || to.magnitude < 3f)
        {
            b.state = FlyerState.Skimming;
            b.stateTimer = Config.skimDuration;
            b.splashTimer = 0f;
            FishStocks.TakeByFlyer(b.position);   // the dive takes a fish now and then (SPEC_peche, user decision 6)
            return;
        }
        if (b.stateTimer > 15f) { b.state = FlyerState.Flying; return; }

        // Shallow dive: aim a bit ahead of the point so the pull-out is level.
        Vector3 dir = to.normalized;
        Vector3 cur = b.velocity.sqrMagnitude > 0.01f ? b.velocity.normalized : dir;
        Vector3 nd = Vector3.RotateTowards(cur, dir, Config.turnRate * Mathf.Deg2Rad * dt, 0f);
        float speed = Mathf.MoveTowards(b.velocity.magnitude, Config.cruiseSpeed * 1.4f, 3f * dt);
        b.velocity = nd * speed;
        b.position += b.velocity * dt;
        Vector3 h = new Vector3(nd.x, 0f, nd.z);
        if (h.sqrMagnitude > 0.0001f) b.yaw = Mathf.Atan2(h.x, h.z) * Mathf.Rad2Deg;
        float k = 1f - Mathf.Exp(-4f * dt);
        b.pitch = Mathf.Lerp(b.pitch, -Mathf.Asin(Mathf.Clamp(nd.y, -1f, 1f)) * Mathf.Rad2Deg, k);
        b.bank = Mathf.Lerp(b.bank, 0f, k);
        b.fold = Mathf.MoveTowards(b.fold, 0.35f, dt);
        b.rotation = Quaternion.Euler(b.pitch, b.yaw, b.bank);
        Animate(ref b, dt, false);
    }

    void StepSkimming(ref Flyer b, float dt, FlyerContext ctx)
    {
        Vector3 fwd = new Vector3(b.velocity.x, 0f, b.velocity.z);
        float hs = Mathf.Max(fwd.magnitude, Config.cruiseSpeed);
        fwd = fwd.sqrMagnitude > 0.0001f ? fwd.normalized : Vector3.forward;
        float waterY = world.WaterLevel;
        Vector3 p = b.position + fwd * hs * dt;
        p.y = Mathf.MoveTowards(p.y, waterY + Config.skimHeight, 4f * dt);
        b.position = p;
        b.velocity = fwd * hs;

        if (b.stateTimer == Config.skimDuration && Config.splashClips != null && Config.splashClips.Length > 0)
            ctx.Audio.Play(Config.splashClips, new Vector3(p.x, waterY, p.z), Config.splashVolume, Config.callDistance);
        b.stateTimer -= dt;
        b.splashTimer -= dt;
        if (b.splashTimer <= 0f)
        {
            b.splashTimer = 0.12f;
            ctx.Audio.Splash(new Vector3(p.x, waterY, p.z) + fwd * 0.6f, 5);
        }

        float k = 1f - Mathf.Exp(-6f * dt);
        b.pitch = Mathf.Lerp(b.pitch, 8f, k); // beak down into the water
        b.bank = Mathf.Lerp(b.bank, 0f, k);
        b.fold = Mathf.MoveTowards(b.fold, 0f, dt * 2f);
        b.rotation = Quaternion.Euler(b.pitch, b.yaw, b.bank);
        Animate(ref b, dt, false);

        Vector3 ahead = p + fwd * 10f;
        if (b.stateTimer <= 0f || !world.IsWater(ahead.x, ahead.z))
        {
            // Pull up with strong beats.
            b.state = FlyerState.Flying;
            b.flapTimer = 2.5f;
            b.velocity = fwd * hs + Vector3.up * Config.maxClimbRate;
        }
    }

    // ================================================================== wings

    /// <summary>Flap bursts alternating with glides, matching flapDuty; forced flapping when climbing or slow.</summary>
    bool UpdateFlapping(ref Flyer b, float dt, float vy, float hs, bool forced)
    {
        bool need = forced || vy > Config.maxClimbRate * 0.35f || hs < Config.minSpeed * 1.1f;
        if (b.flapTimer > 0f)
        {
            b.flapTimer -= dt;
            if (b.flapTimer <= 0f)
            {
                float duty = Mathf.Max(Config.flapDuty, 0.01f);
                float burst = (Config.flapBurst.x + Config.flapBurst.y) * 0.5f;
                b.glideTimer = burst * (1f - duty) / duty * Random.Range(0.5f, 1.5f);
            }
        }
        else if (b.glideTimer > 0f)
        {
            b.glideTimer -= dt;
            if (need) b.glideTimer = 0f;
        }
        else
        {
            b.flapTimer = Random.Range(Config.flapBurst.x, Config.flapBurst.y);
        }
        return need || b.flapTimer > 0f;
    }

    void Animate(ref Flyer b, float dt, bool flapping)
    {
        b.flapAmp = Mathf.MoveTowards(b.flapAmp, flapping ? 1f : 0f, dt * 3f);
        if (b.flapAmp <= 0f) return; // glide pose: phase frozen, wings at rest
        float before = b.flapPhase;
        b.flapPhase += dt * Mathf.PI * 2f * Config.flapFrequency * b.speedBias / Mathf.Max(0.5f, b.scale);
        const float TwoPi = Mathf.PI * 2f;
        // Sound on the down-stroke (phase pi: wings passing the horizontal on the way down).
        if (before < Mathf.PI && b.flapPhase >= Mathf.PI && b.flapAmp > 0.5f) b.beat = true;
        if (b.flapPhase >= TwoPi) b.flapPhase -= TwoPi;
    }

    // ================================================================== audio

    void UpdateCalls(FlyerContext ctx, bool active)
    {
        if (Time.time < nextCall) return;
        nextCall = Time.time + Random.Range(Config.callInterval.x, Config.callInterval.y);
        if (!active || Roosting || Config.callClips == null || Config.callClips.Length == 0) return;
        Vector3 p = Birds[Random.Range(0, Count)].position;
        if ((p - ctx.ListenerPosition).sqrMagnitude > Config.callDistance.y * Config.callDistance.y) return;
        ctx.Audio.Play(Config.callClips, p, Config.callVolume, Config.callDistance);
    }

    /// <summary>Take-off flutter and alarm calls of a scattering flock.</summary>
    public void PlayScatterSounds(FlyerContext ctx)
    {
        if (Config.takeoffClips != null && Config.takeoffClips.Length > 0)
            ctx.Audio.Play(Config.takeoffClips, Centre, Config.takeoffVolume, Config.flapDistance * 1.5f);
        if (Config.alarmClips != null && Config.alarmClips.Length > 0)
            ctx.Audio.Play(Config.alarmClips, Centre + Vector3.up, Config.callVolume, Config.callDistance);
    }

    // ================================================================== helpers

    static float HorizontalDistance(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x, dz = a.z - b.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    static Vector3 RandomHorizontal()
    {
        float a = Random.Range(0f, Mathf.PI * 2f);
        return new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
    }

    public string Describe()
    {
        int perched = 0;
        for (int i = 0; i < Count; i++) if (Birds[i].state == FlyerState.Perched) perched++;
        return $"{Config.speciesId} x{Count} {State}{(Roosting ? " (roost)" : "")}{(Panicking ? " PANIC" : "")} " +
               $"{(Near ? "near" : "far")} perched {perched} centre {Centre:F0}";
    }
}
