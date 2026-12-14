using System.Collections.Generic;
using UnityEngine;

/// <summary>Why an ecosystem animal is moving (or staying put).</summary>
public enum TripMotive { Wander, Graze, Drink, Hunt, Herd, Patrol, Cover, Rest, ReturnAfterFlee, LeaveWater }

/// <summary>
/// Motivated trips of an ecosystem animal (owned by <see cref="CreatureBrain"/>):
/// instead of a random point every few seconds, each trip has a reason and a
/// matching pause on arrival.
///   - Rest phase: go once under the nearest tree cover, then stay there.
///   - After a flight: walk back to where it was.
///   - Thirst (timer): the territory's water point or the nearest shore.
///   - Hungry predator: a hunting ground (<see cref="CreatureLife.TryPickHuntingDestination"/>).
///   - Herd / pack: rejoin the group when strayed; followers copy the trip of
///     whoever planned first (shared per territory).
///   - Predator: patrol along the edge of the territory.
///   - Herbivore: graze in another part of the territory, sometimes beyond.
/// Cheap: straight-line goals (the locomotion feelers and stuck watchdog do the
/// rest), terrain samples only when a trip is planned, tree cover cached per
/// territory.
/// </summary>
public class CreatureTrips
{
    public struct Plan
    {
        public TripMotive Motive;
        public Vector3 Destination;
        /// <summary>No move: pause where it stands (resting under cover).</summary>
        public bool StayPut;
        public bool Run;
        /// <summary>Pause on arrival (s), before the rest-phase multiplier.</summary>
        public float Idle;
        /// <summary>Head down on arrival (graze / drink animation, if any).</summary>
        public bool HeadDown;
    }

    // ===== Shared caches (per territory) =====

    class GroupTrip
    {
        public Plan Plan;
        public float Time = -1f;
        public float Spread;
    }

    const float GroupTripLifetime = 45f;
    const float MinWalkableNormalY = 0.75f;
    const float ShoreSearchDistance = 120f;
    const int MaxCoverPerTerritory = 64;
    const int MaxTreesScanned = 60000;

    static readonly Dictionary<int, GroupTrip> groupTrips = new Dictionary<int, GroupTrip>();
    static readonly Dictionary<int, Vector3?> shores = new Dictionary<int, Vector3?>();
    static readonly Dictionary<int, List<Vector3>> covers = new Dictionary<int, List<Vector3>>();
    static List<Vector3> trees;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        groupTrips.Clear();
        shores.Clear();
        covers.Clear();
        trees = null;
    }

    // ===== Per-animal memory =====

    float nextDrinkTime = -1f;
    float patrolAngle = float.NaN;
    int patrolDirection = 1;
    bool sheltered;
    bool hasReturnPoint;
    Vector3 returnPoint;
    float groupTripTaken = -1f;

    /// <summary>New territory or new animal in a pooled body: forget everything.</summary>
    public void Reset()
    {
        nextDrinkTime = -1f;
        patrolAngle = float.NaN;
        sheltered = false;
        hasReturnPoint = false;
        groupTripTaken = -1f;
    }

    /// <summary>A flight is over: the next trip walks back to <paramref name="point"/>.</summary>
    public void RequestReturn(Vector3 point)
    {
        returnPoint = point;
        hasReturnPoint = true;
    }

    /// <summary>Next trip of a bound ecosystem animal. Always returns a plan (fallback: wander).</summary>
    public Plan Next(CreatureLife life, Vector3 position, Vector3 home, float roamRadius, Vector2 wanderIdle)
    {
        EcosystemSpeciesProfile profile = life.Profile;
        EcosystemTerritory territory = life.Territory;
        Vector3 center = territory != null ? territory.center : home;
        float radius = territory != null ? territory.radius : roamRadius;
        bool social = profile.sociality != EcosystemSociality.Solitary;
        Plan plan;

        // 1. Rest phase: under cover once, then stay.
        if (!life.IsActivePhase)
        {
            if (sheltered) return Stay(TripMotive.Rest, Random.Range(30f, 60f));
            sheltered = true;
            if (TryCover(territory, center, radius, position, out plan)) return plan;
            return Stay(TripMotive.Rest, Random.Range(20f, 40f));
        }
        sheltered = false;

        // 2. Back to where it was before the flight.
        if (hasReturnPoint)
        {
            hasReturnPoint = false;
            if (!CrossesWater(position, returnPoint))
                return Go(TripMotive.ReturnAfterFlee, returnPoint, false, Random.Range(5f, 12f), false);
        }

        // 3. Herd / pack: someone already planned a trip for the group.
        if (social && TryFollowGroup(life, position, out plan)) return plan;

        // 4. Thirst.
        if (nextDrinkTime < 0f) nextDrinkTime = Time.time + Random.Range(0.2f, 1f) * DrinkInterval(profile);
        if (Time.time >= nextDrinkTime)
        {
            nextDrinkTime = Time.time + DrinkInterval(profile) * Random.Range(0.7f, 1.3f);
            Vector3 water, spot;
            if (TryWater(territory, center, out water))
            {
                // On the dry bank, never in the water: retry the jitter, else the shore point itself.
                spot = water;
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    Vector3 j = Jitter(water, 3f);
                    if (Walkable(j.x, j.z, out j)) { spot = j; break; }
                }
                if (!CrossesWater(position, spot))
                    return Publish(life, Go(TripMotive.Drink, spot, false, Random.Range(8f, 15f), true), social);
            }
        }

        // 5. Hungry predator: a hunting ground.
        Vector3 hunt;
        if (life.TryPickHuntingDestination(out hunt))
            return Publish(life, Go(TripMotive.Hunt, hunt, false, Random.Range(3f, 8f), false), social);

        // 6. Strayed from the herd / pack: rejoin it.
        Vector3 groupCenter;
        if (social && TryGroupCenter(life, out groupCenter))
        {
            float strayed = FlatDistance(position, groupCenter);
            if (strayed > Mathf.Max(8f, radius * 0.5f) && !CrossesWater(position, groupCenter))
                return Go(TripMotive.Herd, Jitter(groupCenter, radius * 0.2f), strayed > 25f, Random.Range(4f, 10f), false);
        }

        // 7. Predator: patrol the edge of the territory.
        if (profile.IsPredator && TryPatrol(center, radius, position, out plan)) return Publish(life, plan, social);

        // 8. Herbivore: graze elsewhere in (or just beyond) the territory.
        if (!profile.IsPredator && TryGraze(center, radius, position, out plan)) return Publish(life, plan, social);

        // 9. Fallback: a stroll around home.
        Vector2 offset = Random.insideUnitCircle * roamRadius;
        return Go(TripMotive.Wander, home + new Vector3(offset.x, 0f, offset.y), false,
                  Random.Range(wanderIdle.x, wanderIdle.y), false);
    }

    // ===== Motives =====

    /// <summary>Seconds between two drinks: thirstier species (higher drinkChance) drink more often.</summary>
    static float DrinkInterval(EcosystemSpeciesProfile profile)
    {
        return Mathf.Lerp(300f, 90f, Mathf.Clamp01(profile.drinkChance * 3f));
    }

    bool TryPatrol(Vector3 center, float radius, Vector3 position, out Plan plan)
    {
        plan = default(Plan);
        if (float.IsNaN(patrolAngle))
        {
            patrolAngle = Random.Range(0f, 360f);
            patrolDirection = Random.value < 0.5f ? -1 : 1;
        }
        for (int attempt = 0; attempt < 3; attempt++)
        {
            patrolAngle += Random.Range(60f, 90f) * patrolDirection;
            float rad = patrolAngle * Mathf.Deg2Rad;
            float r = radius * Random.Range(0.8f, 1.2f);
            Vector3 p;
            if (!Walkable(center.x + Mathf.Cos(rad) * r, center.z + Mathf.Sin(rad) * r, out p)) continue;
            if (CrossesWater(position, p)) continue;
            // Now and then the round goes the other way.
            if (Random.value < 0.1f) patrolDirection = -patrolDirection;
            plan = Go(TripMotive.Patrol, p, false, Random.Range(2f, 5f), false);
            return true;
        }
        return false;
    }

    static bool TryGraze(Vector3 center, float radius, Vector3 position, out Plan plan)
    {
        plan = default(Plan);
        for (int attempt = 0; attempt < 4; attempt++)
        {
            // Mostly another part of the territory; sometimes a pasture beyond it.
            float r = Random.value < 0.25f ? radius * Random.Range(1.2f, 1.8f) : radius * Random.Range(0.3f, 1f);
            Vector2 dir = Random.insideUnitCircle.normalized;
            Vector3 p;
            if (!Walkable(center.x + dir.x * r, center.z + dir.y * r, out p)) continue;
            // A real move, not a step aside.
            if (FlatDistance(p, position) < radius * 0.4f) continue;
            if (CrossesWater(position, p)) continue;
            plan = Go(TripMotive.Graze, p, false, Random.Range(15f, 40f), true);
            return true;
        }
        return false;
    }

    static bool TryWater(EcosystemTerritory territory, Vector3 center, out Vector3 water)
    {
        water = Vector3.zero;
        if (territory == null) return false;
        if (territory.hasWater) { water = territory.waterPoint; return true; }

        Vector3? shore;
        if (!shores.TryGetValue(territory.id, out shore))
        {
            EcosystemManager m = EcosystemManager.Instance;
            Vector3 found;
            shore = m != null && m.World != null && m.World.TryFindShore(center, ShoreSearchDistance, out found)
                ? found : (Vector3?)null;
            shores[territory.id] = shore;
        }
        if (!shore.HasValue) return false;
        water = shore.Value;
        return true;
    }

    static bool TryCover(EcosystemTerritory territory, Vector3 center, float radius, Vector3 position, out Plan plan)
    {
        plan = default(Plan);
        List<Vector3> list = CoversOf(territory, center, radius);
        if (list == null || list.Count == 0) return false;

        // Nearest tree, among a few random candidates (not always the same one).
        Vector3 best = Vector3.zero;
        float bestScore = float.MaxValue;
        for (int i = 0; i < Mathf.Min(6, list.Count); i++)
        {
            Vector3 tree = list[Random.Range(0, list.Count)];
            float score = FlatDistance(tree, position);
            if (score < bestScore) { bestScore = score; best = tree; }
        }
        // Beside the trunk, not inside it.
        Vector2 side = Random.insideUnitCircle.normalized * Random.Range(1.5f, 2.5f);
        Vector3 spot;
        if (!Walkable(best.x + side.x, best.z + side.y, out spot)) return false;
        if (CrossesWater(position, spot)) return false;
        plan = Go(TripMotive.Cover, spot, false, Random.Range(40f, 90f), false);
        return true;
    }

    // ===== Herd / pack =====

    /// <summary>
    /// Planned by the first member: the others copy it for a while. A fresh
    /// group trip is not replaced by a mere stroll (graze / patrol), only by a
    /// need (drink, hunt): the group does not zigzag after each member.
    /// </summary>
    Plan Publish(CreatureLife life, Plan plan, bool social)
    {
        if (!social || life.Territory == null || plan.StayPut) return plan;
        GroupTrip g;
        if (!groupTrips.TryGetValue(life.Territory.id, out g)) groupTrips[life.Territory.id] = g = new GroupTrip();
        bool fresh = g.Time > 0f && Time.time - g.Time <= GroupTripLifetime;
        bool need = plan.Motive == TripMotive.Drink || plan.Motive == TripMotive.Hunt;
        if (fresh && !need) return plan;
        g.Plan = plan;
        g.Time = Time.time;
        g.Spread = Mathf.Max(3f, life.Territory.radius * 0.25f);
        groupTripTaken = g.Time;
        return plan;
    }

    bool TryFollowGroup(CreatureLife life, Vector3 position, out Plan plan)
    {
        plan = default(Plan);
        GroupTrip g;
        if (life.Territory == null || !groupTrips.TryGetValue(life.Territory.id, out g)) return false;
        if (Time.time - g.Time > GroupTripLifetime || groupTripTaken >= g.Time) return false;
        groupTripTaken = g.Time;
        // A hunting ground only interests a predator of the pack; a patrol too.
        if ((g.Plan.Motive == TripMotive.Hunt || g.Plan.Motive == TripMotive.Patrol) && !life.Profile.IsPredator) return false;

        plan = g.Plan;
        Vector3 p;
        Vector3 target = Jitter(g.Plan.Destination, g.Spread);
        plan.Destination = Walkable(target.x, target.z, out p) ? p : g.Plan.Destination;
        if (CrossesWater(position, plan.Destination)) return false;
        // Drank with the group: its own thirst is quenched too (no herd drinking in a loop).
        if (plan.Motive == TripMotive.Drink) nextDrinkTime = Time.time + DrinkInterval(life.Profile) * Random.Range(0.7f, 1.3f);
        // Late to the party: hurry up.
        plan.Run = FlatDistance(position, plan.Destination) > 30f;
        plan.Idle *= Random.Range(0.8f, 1.2f);
        return true;
    }

    static bool TryGroupCenter(CreatureLife life, out Vector3 center)
    {
        center = Vector3.zero;
        int count = 0;
        IReadOnlyList<CreatureLife> all = CreatureLife.Active;
        for (int i = 0; i < all.Count; i++)
        {
            CreatureLife mate = all[i];
            if (mate == life || mate.IsDead || mate.Territory != life.Territory) continue;
            center += mate.transform.position;
            count++;
        }
        if (count == 0) return false;
        center /= count;
        return true;
    }

    // ===== Tree cover =====

    static List<Vector3> CoversOf(EcosystemTerritory territory, Vector3 center, float radius)
    {
        int key = territory != null ? territory.id : int.MinValue;
        List<Vector3> list;
        if (covers.TryGetValue(key, out list)) return list;

        list = new List<Vector3>();
        covers[key] = list;
        List<Vector3> all = AllTrees();
        float reach = Mathf.Max(20f, radius * 1.5f);
        float reachSq = reach * reach;
        // Evenly spread sample: every k-th tree in range, up to the cap.
        int inRange = 0;
        for (int i = 0; i < all.Count; i++)
        {
            Vector3 d = all[i] - center;
            if (d.x * d.x + d.z * d.z <= reachSq) inRange++;
        }
        int stride = Mathf.Max(1, inRange / MaxCoverPerTerritory);
        int seen = 0;
        for (int i = 0; i < all.Count && list.Count < MaxCoverPerTerritory; i++)
        {
            Vector3 d = all[i] - center;
            if (d.x * d.x + d.z * d.z > reachSq) continue;
            if (seen++ % stride == 0) list.Add(all[i]);
        }
        return list;
    }

    /// <summary>World positions of the terrain trees, read once (capped, evenly thinned).</summary>
    static List<Vector3> AllTrees()
    {
        if (trees != null) return trees;
        trees = new List<Vector3>();
        Terrain[] terrains = Terrain.activeTerrains;
        int total = 0;
        foreach (Terrain t in terrains)
            if (t != null && t.terrainData != null) total += t.terrainData.treeInstanceCount;
        int stride = Mathf.Max(1, total / MaxTreesScanned);
        foreach (Terrain t in terrains)
        {
            if (t == null || t.terrainData == null) continue;
            TreeInstance[] instances = t.terrainData.treeInstances;
            Vector3 origin = t.transform.position, size = t.terrainData.size;
            for (int i = 0; i < instances.Length; i += stride)
            {
                Vector3 n = instances[i].position;
                trees.Add(origin + new Vector3(n.x * size.x, n.y * size.y, n.z * size.z));
            }
        }
        return trees;
    }

    // ===== Helpers =====

    static Plan Go(TripMotive motive, Vector3 destination, bool run, float idle, bool headDown)
    {
        return new Plan { Motive = motive, Destination = destination, Run = run, Idle = idle, HeadDown = headDown };
    }

    static Plan Stay(TripMotive motive, float idle)
    {
        return new Plan { Motive = motive, StayPut = true, Idle = idle };
    }

    static Vector3 Jitter(Vector3 p, float radius)
    {
        Vector2 o = Random.insideUnitCircle * radius;
        return p + new Vector3(o.x, 0f, o.y);
    }

    public static bool Walkable(float x, float z, out Vector3 point)
    {
        EcosystemManager m = EcosystemManager.Instance;
        if (m == null || m.World == null)
        {
            point = new Vector3(x, 0f, z);
            return false;
        }
        return m.World.TryWalkable(x, z, MinWalkableNormalY, out point);
    }

    /// <summary>
    /// Does the straight line cross water (sampled every ~6 m)? Trips are
    /// straight lines: a lake or an inlet on the way would send the animal swimming.
    /// </summary>
    public static bool CrossesWater(Vector3 from, Vector3 to)
    {
        EcosystemManager m = EcosystemManager.Instance;
        if (m == null || m.World == null) return false;
        float length = FlatDistance(from, to);
        int samples = Mathf.Clamp(Mathf.CeilToInt(length / 6f), 1, 40);
        for (int i = 1; i <= samples; i++)
        {
            Vector3 p = Vector3.Lerp(from, to, i / (float)samples);
            Vector3 g, n;
            if (m.World.TryGround(p.x, p.z, out g, out n) && m.World.IsUnderWater(g)) return true;
        }
        return false;
    }

    static float FlatDistance(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x, dz = a.z - b.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }
}
