using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.AI;

/// <summary>How a walk was planned (measures of <see cref="NavTripStats"/>).</summary>
public enum NavTripSystem { Legacy, NavMesh, Mixed }

/// <summary>
/// NavMesh of the NPCs (pilot of 2026-12-15, world blocks since ADR 0006). <see cref="NPCMovement"/> hands it the
/// waypoints it was asked to walk; each leg whose two ends lie in a loaded, active <see cref="NavPilotZone"/> and on
/// its mesh is replaced by the corners of a NavMesh path (consecutive short legs are merged up to
/// <see cref="MergeStride"/> m, one query for them). A leg that enters or leaves the covered area is split at the
/// edge of the mesh: straight (old way) outside, NavMesh inside. The old way (straight legs, feelers, watchdog) is
/// the fallback: no NavMesh there, or no complete path (a ford under water, a block not baked).
/// Trips longer than <see cref="MaxDirectDistance"/> keep the paths of the route graph as waypoints (realistic
/// trails, and bounded path queries); the NavMesh then walks each stretch.
/// Switch: <see cref="Enabled"/> (console « navmesh on | off ») or <see cref="NavPilotZone.PilotActive"/> per zone.
/// Host-side and player-agnostic: it only reads the static NavMesh.
/// </summary>
public static class NPCNavPilot
{
    /// <summary>Master switch of the pilot (console « navmesh on | off »).</summary>
    public static bool Enabled = true;

    const float ZoneInset = 2f;          // a point this close to the side of the volume is outside (mesh border)
    const float SampleRadius = 2f;       // a waypoint may lie this far from the mesh
    const float MaxSampleRise = 1.5f;    // ...but not more than this above or below it
    const float MergeEnd = 1f;           // the wanted point replaces the last corner when this close (horizontal)
    const float BoundaryStep = 2f;       // search step for the edge of the mesh on a leg in or out
    const float StepCheckDistance = 1.2f;
    /// <summary>Beyond this, <see cref="CanWalk"/> leaves the trip to the route graph (one bounded query per stretch).</summary>
    public const float MaxDirectDistance = 250f;
    /// <summary>Consecutive plan legs on the NavMesh are merged up to this length (fewer queries along a trail).</summary>
    public const float MergeStride = 40f;

    static NavMeshPath path;
    static readonly Vector3[] cornerBuffer = new Vector3[256];
    static readonly List<Vector3> legCorners = new List<Vector3>();
    static readonly Stopwatch watch = new Stopwatch();

    /// <summary>Name of the NPC agent type (Navigation > Agents), created by the hamlet bake menu.</summary>
    public const string AgentTypeName = "PNJ";

    static NavMeshQueryFilter Filter => new NavMeshQueryFilter { agentTypeID = AgentTypeID, areaMask = NavMesh.AllAreas };

    /// <summary>
    /// Agent type of the queries: the one the loaded zones were baked for (exact by construction), else the type
    /// named <see cref="AgentTypeName"/>, else 0 (Humanoid).
    /// </summary>
    public static int AgentTypeID
    {
        get
        {
            int zone = NavPilotZone.LoadedAgentTypeID;
            if (zone != NoAgentType) return zone;
            int named = FindAgentType(AgentTypeName);
            return named != NoAgentType ? named : 0;
        }
    }

    /// <summary>
    /// « No agent type »: agent type ids are random ints, negative ones included (the « PNJ » type got one: every bake
    /// stopped silently and created the type again), so -1 cannot mean « none ».
    /// </summary>
    public const int NoAgentType = int.MinValue;

    /// <summary>The id of the agent type named <paramref name="name"/> in the project settings, or <see cref="NoAgentType"/>.</summary>
    public static int FindAgentType(string name)
    {
        int count = NavMesh.GetSettingsCount();
        for (int i = 0; i < count; i++)
        {
            int id = NavMesh.GetSettingsByIndex(i).agentTypeID;
            if (NavMesh.GetSettingsNameFromID(id) == name) return id;
        }
        return NoAgentType;
    }

    /// <summary>The pilot runs: switched on and at least one active zone loaded.</summary>
    public static bool IsActive => Enabled && NavPilotZone.ActiveCount > 0;

    /// <summary>True when <paramref name="p"/> lies in a pilot volume, switched on or not (measures).</summary>
    public static bool InPilotVolume(Vector3 p) => NavPilotZone.Find(p, ZoneInset, false) != null;

    /// <summary><paramref name="p"/> in an active zone and near its mesh: the point on the mesh.</summary>
    public static bool TrySample(Vector3 p, out Vector3 onMesh)
    {
        onMesh = p;
        if (NavPilotZone.Find(p, ZoneInset) == null) return false;
        if (!NavMesh.SamplePosition(p, out NavMeshHit hit, SampleRadius, Filter)) return false;
        if (Mathf.Abs(hit.position.y - p.y) > MaxSampleRise) return false;
        onMesh = hit.position;
        return true;
    }

    /// <summary>
    /// Both ends in a pilot zone with a complete NavMesh path between them: <see cref="NPCTravel.Plan"/> then goes
    /// straight to the end and leaves the way to the NavMesh (no path graph, no pontoon detour).
    /// </summary>
    public static bool CanWalk(Vector3 from, Vector3 to)
    {
        if (!IsActive) return false;
        if (WorldRouteGraph.FlatDistance(from, to) > MaxDirectDistance) return false;
        if (!TrySample(from, out Vector3 a) || !TrySample(to, out Vector3 b)) return false;
        legCorners.Clear();
        return Corners(a, b, legCorners);
    }

    /// <summary>
    /// Turns the waypoints <paramref name="plan"/> (walked from <paramref name="from"/>) into the points to walk:
    /// <paramref name="route"/>, with per point <paramref name="navLeg"/> (reached along a NavMesh path) and
    /// <paramref name="planIndex"/> (the plan waypoint it leads to). Without the pilot: route = plan.
    /// </summary>
    public static NavTripSystem Refine(Vector3 from, IList<Vector3> plan, List<Vector3> route, List<bool> navLeg,
                                       List<int> planIndex)
    {
        route.Clear();
        navLeg.Clear();
        planIndex.Clear();
        bool pilot = IsActive;
        int nav = 0, legacy = 0;
        Vector3 a = from;
        for (int i = 0; i < plan.Count; i++)
        {
            if (pilot) i = MergeAhead(a, plan, i);
            Vector3 b = plan[i];
            switch (pilot ? AppendLeg(a, b, i, route, navLeg, planIndex) : Leg.Legacy)
            {
                case Leg.Nav: nav++; break;
                case Leg.Partial: nav++; legacy++; break;
                default:
                    Add(route, navLeg, planIndex, b, false, i);
                    legacy++;
                    break;
            }
            a = b;
        }
        return nav == 0 ? NavTripSystem.Legacy : legacy == 0 ? NavTripSystem.NavMesh : NavTripSystem.Mixed;
    }

    enum Leg { Legacy, Nav, Partial }

    /// <summary>
    /// From plan point <paramref name="i"/> (walked from <paramref name="a"/>, on the mesh), the farthest plan point
    /// reached by consecutive legs of at most <see cref="MergeStride"/> m in all, every point on the mesh; the last
    /// plan point is never skipped past.
    /// </summary>
    static int MergeAhead(Vector3 a, IList<Vector3> plan, int i)
    {
        if (!TrySample(a, out _) || !TrySample(plan[i], out _)) return i;
        float length = WorldRouteGraph.FlatDistance(a, plan[i]);
        int best = i;
        for (int j = i + 1; j < plan.Count; j++)
        {
            length += WorldRouteGraph.FlatDistance(plan[j - 1], plan[j]);
            if (length > MergeStride || !TrySample(plan[j], out _)) break;
            best = j;
        }
        return best;
    }

    static Leg AppendLeg(Vector3 a, Vector3 b, int index, List<Vector3> route, List<bool> navLeg, List<int> planIndex)
    {
        bool inA = TrySample(a, out Vector3 na);
        bool inB = TrySample(b, out Vector3 nb);
        if (!inA && !inB) return Leg.Legacy;
        legCorners.Clear();

        if (inA && inB)
        {
            if (!Corners(na, nb, legCorners)) { NavTripStats.CountRefused(); return Leg.Legacy; }
            foreach (Vector3 c in legCorners) Add(route, navLeg, planIndex, c, true, index);
            FinishAt(b, route, navLeg, planIndex, index);
            return Leg.Nav;
        }

        if (inA)
        {
            // Leaving: NavMesh to the edge of the mesh toward b, then straight on (old way).
            if (!EdgeToward(a, b, out Vector3 exit) || !Corners(na, exit, legCorners)) { NavTripStats.CountRefused(); return Leg.Legacy; }
            foreach (Vector3 c in legCorners) Add(route, navLeg, planIndex, c, true, index);
            Add(route, navLeg, planIndex, b, false, index);
            return Leg.Partial;
        }

        // Entering: straight to the edge of the mesh (old way), then NavMesh.
        if (!EdgeToward(b, a, out Vector3 entry) || !Corners(entry, nb, legCorners)) { NavTripStats.CountRefused(); return Leg.Legacy; }
        Add(route, navLeg, planIndex, entry, false, index);
        foreach (Vector3 c in legCorners) Add(route, navLeg, planIndex, c, true, index);
        FinishAt(b, route, navLeg, planIndex, index);
        return Leg.Partial;
    }

    /// <summary>The last corner is the mesh point of b: b itself when close, else one short straight step to b.</summary>
    static void FinishAt(Vector3 b, List<Vector3> route, List<bool> navLeg, List<int> planIndex, int index)
    {
        int last = route.Count - 1;
        if (last >= 0 && WorldRouteGraph.FlatDistance(route[last], b) <= MergeEnd) route[last] = b;
        else Add(route, navLeg, planIndex, b, false, index);
    }

    /// <summary>
    /// The point of the mesh nearest to <paramref name="outside"/> on the segment from <paramref name="inside"/>
    /// (searched from the outer end inward): where a leg crosses the edge of the zone.
    /// </summary>
    static bool EdgeToward(Vector3 inside, Vector3 outside, out Vector3 edge)
    {
        float length = WorldRouteGraph.FlatDistance(inside, outside);
        int steps = Mathf.Max(1, Mathf.CeilToInt(length / BoundaryStep));
        for (int i = steps - 1; i >= 1; i--)
        {
            Vector3 p = Vector3.Lerp(inside, outside, i / (float)steps);
            p.y = WorldRouteGraph.GroundHeight(p, p.y);
            if (TrySample(p, out edge)) return true;
        }
        edge = inside;
        return false;
    }

    /// <summary>Corners of a complete path from a to b (a excluded); false if none.</summary>
    static bool Corners(Vector3 a, Vector3 b, List<Vector3> corners)
    {
        if (path == null) path = new NavMeshPath();
        watch.Restart();
        bool ok = NavMesh.CalculatePath(a, b, Filter, path) && path.status == NavMeshPathStatus.PathComplete;
        watch.Stop();
        NavTripStats.CountPathQuery(watch.Elapsed.TotalMilliseconds);
        if (!ok) return false;
        int n = path.GetCornersNonAlloc(cornerBuffer);
        Vector3[] all = n < cornerBuffer.Length ? cornerBuffer : path.corners;
        if (all != cornerBuffer) n = all.Length;
        for (int i = 1; i < n; i++) corners.Add(all[i]);
        if (n < 2) corners.Add(b);
        return true;
    }

    static void Add(List<Vector3> route, List<bool> navLeg, List<int> planIndex, Vector3 p, bool nav, int index)
    {
        route.Add(p);
        navLeg.Add(nav);
        planIndex.Add(index);
    }

    /// <summary>
    /// A side step of the feelers along a NavMesh leg stays on the mesh (no step off a deck edge or into the water).
    /// </summary>
    public static bool IsStepOnMesh(Vector3 position, Vector3 direction, float distance = StepCheckDistance)
    {
        if (!NavMesh.SamplePosition(position, out NavMeshHit start, 1f, Filter)) return false;
        return !NavMesh.Raycast(start.position, start.position + direction * distance, out NavMeshHit _, Filter);
    }

    // ───────────────────────── Console ─────────────────────────

    /// <summary>« navmesh » [stats [reset] | on | off | zones].</summary>
    public static string ConsoleRun(string[] a)
    {
        string sub = a.Length > 0 ? a[0].ToLowerInvariant() : "";
        switch (sub)
        {
            case "on":
                Enabled = true;
                return "Pilote NavMesh activé. " + Status();
            case "off":
                Enabled = false;
                return "Pilote NavMesh coupé : tous les PNJ marchent à l'ancienne (les trajets en cours gardent leur plan).";
            case "stats":
                if (a.Length > 1 && a[1].ToLowerInvariant() == "reset") { NavTripStats.Reset(); return "Compteurs de trajets remis à zéro."; }
                return Status() + "\n" + NavTripStats.Report();
            case "zones":
            case "":
                return Status();
            default:
                return "Usage : navmesh [stats [reset] | on | off | zones]";
        }
    }

    static string Status()
    {
        var names = new List<string>();
        int blocks = 0, fine = 0, off = 0;
        foreach (NavPilotZone z in NavPilotZone.All)
        {
            if (!z.PilotActive) off++;
            if (z.IsBlock)
            {
                blocks++;
                if (z.VoxelSize > 0f && z.VoxelSize <= 0.11f) fine++;
                continue;
            }
            names.Add(z.HamletId + (z.PilotActive ? "" : " (zone coupée)") + $" {z.WorldBounds.size.x:F0}×{z.WorldBounds.size.z:F0} m");
        }
        if (blocks > 0)
            names.Insert(0, $"{blocks} bloc(s) de {NavPilotZone.BlockSize:F0} m ({fine} fins de hameau, {blocks - fine} du monde, ≈ {blocks * NavPilotZone.BlockSize * NavPilotZone.BlockSize / 1e6f:F1} km²)");
        if (off > 0) names.Add($"{off} zone(s) coupée(s)");
        string zones = names.Count == 0 ? "aucune zone cuite chargée" : string.Join(", ", names);
        int agent = AgentTypeID;
        return $"Pilote NavMesh : {(Enabled ? "ACTIF" : "COUPÉ")} — zones : {zones} — agent : {NavMesh.GetSettingsNameFromID(agent)} ({agent}).";
    }
}
