using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

public enum FishWaterKind { River, Lake }

/// <summary>One body of water of the world (a connected wet area), see <see cref="FishWaters"/>.</summary>
public class FishWater
{
    public int index;
    /// <summary>The nearest quest zone's id (etang_aux_roseaux, gue_de_la_riviere...), else eau_&lt;n&gt;.</summary>
    public string id;
    /// <summary>French, with its article: « l'étang aux roseaux », « la rivière près de « La Grange » ».</summary>
    public string label;
    public FishWaterKind kind;
    public float area;          // m²
    public float maxDepth;      // m
    public Vector3 center;      // mean of the wet cells, on the water
    public bool reeds;          // a reed bed (the zone etang_aux_roseaux)
    public Rect bounds;
    internal readonly List<Vector2> cells = new List<Vector2>();   // centres of the wet cells (x, z)
}

/// <summary>
/// The bodies of water (SPEC_peche §3.1). The world has one technical water plane, so the wet
/// surface (<see cref="EcosystemWorld.IsUnderWater"/> on an <see cref="CellSize"/> m grid over the
/// terrain) is cut into connected components (8 neighbours), each a <see cref="FishWater"/>:
/// River when long and narrow (bounding diagonal² / area &gt; <see cref="RiverAspect"/>), else Lake;
/// its id is the nearest quest zone's within <see cref="ZoneReach"/> m. Deterministic (same terrain,
/// same waters, same order), built once per Game scene on first use (a few hundred ms at most, logged).
/// Not cached on disk: cheap enough, and always matches the terrain.
/// </summary>
public static class FishWaters
{
    public const float CellSize = 8f;
    const int MinCells = 5;              // smaller: a puddle in a hollow of the terrain
    const float RiverAspect = 4f;
    const float ZoneReach = 80f;

    static readonly List<FishWater> waters = new List<FishWater>();
    static readonly Dictionary<long, int> cellWater = new Dictionary<long, int>();
    static EcosystemWorld world;
    static bool built;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Invalidate(); }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode) { if (mode == LoadSceneMode.Single) Invalidate(); }

    /// <summary>Forgets the waters (scene change): rebuilt on next use.</summary>
    public static void Invalidate()
    {
        waters.Clear();
        cellWater.Clear();
        world = null;
        built = false;
    }

    public static bool IsBuilt => built;

    public static IReadOnlyList<FishWater> All { get { EnsureBuilt(); return waters; } }

    /// <summary>The world as the ecosystem sees it (terrain, water), captured for the waters.</summary>
    public static EcosystemWorld World { get { EnsureBuilt(); return world; } }

    public static FishWater ById(string id)
    {
        EnsureBuilt();
        foreach (FishWater w in waters) if (w.id == id) return w;
        return null;
    }

    /// <summary>The water at <paramref name="p"/> (its cell, or a wet cell within <paramref name="search"/> m), or null.</summary>
    public static FishWater At(Vector3 p, float search = 12f)
    {
        EnsureBuilt();
        int cx = Mathf.FloorToInt(p.x / CellSize), cz = Mathf.FloorToInt(p.z / CellSize);
        if (cellWater.TryGetValue(Key(cx, cz), out int i)) return waters[i];
        int r = Mathf.CeilToInt(search / CellSize);
        FishWater best = null;
        float bestSq = search * search;
        for (int dz = -r; dz <= r; dz++)
            for (int dx = -r; dx <= r; dx++)
            {
                if (!cellWater.TryGetValue(Key(cx + dx, cz + dz), out int j)) continue;
                Vector2 c = new Vector2((cx + dx + 0.5f) * CellSize, (cz + dz + 0.5f) * CellSize);
                float sq = (c - new Vector2(p.x, p.z)).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; best = waters[j]; }
            }
        return best;
    }

    /// <summary>The water whose nearest wet cell is closest to <paramref name="p"/>, within <paramref name="maxDistance"/> (flat), or null.</summary>
    public static FishWater Nearest(Vector3 p, float maxDistance, out float distance)
    {
        EnsureBuilt();
        FishWater best = null;
        float bestSq = maxDistance * maxDistance;
        var q = new Vector2(p.x, p.z);
        foreach (FishWater w in waters)
        {
            // Cheap reject on the bounds first.
            float dx = Mathf.Max(0f, Mathf.Max(w.bounds.xMin - q.x, q.x - w.bounds.xMax));
            float dz = Mathf.Max(0f, Mathf.Max(w.bounds.yMin - q.y, q.y - w.bounds.yMax));
            if (dx * dx + dz * dz > bestSq) continue;
            foreach (Vector2 c in w.cells)
            {
                float sq = (c - q).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; best = w; }
            }
        }
        distance = best != null ? Mathf.Sqrt(bestSq) : float.MaxValue;
        return best;
    }

    public static FishWater Nearest(Vector3 p, float maxDistance) => Nearest(p, maxDistance, out _);

    /// <summary>
    /// A dry spot on the bank for an NPC fisher within <paramref name="maxDistance"/> of
    /// <paramref name="from"/>: the last dry ground before the water (<see cref="EcosystemWorld.TryFindShore"/>),
    /// and a point of the water in front of it (to face).
    /// </summary>
    public static bool TryShore(Vector3 from, float maxDistance, out Vector3 shore, out Vector3 water)
    {
        shore = water = Vector3.zero;
        EcosystemWorld w = World;
        if (w == null || !w.TryFindShore(from, maxDistance, out shore)) return false;
        FishWater fw = Nearest(shore, 30f);
        if (fw == null) return false;
        // Face the nearest wet cell.
        var q = new Vector2(shore.x, shore.z);
        Vector2 bestCell = q;
        float bestSq = float.MaxValue;
        foreach (Vector2 c in fw.cells)
        {
            float sq = (c - q).sqrMagnitude;
            if (sq < bestSq) { bestSq = sq; bestCell = c; }
        }
        water = new Vector3(bestCell.x, shore.y, bestCell.y);
        return true;
    }

    static void EnsureBuilt()
    {
        if (built) return;
        built = true;
        Build();
    }

    static void Build()
    {
        float t0 = Time.realtimeSinceStartup;
        world = EcosystemWorld.Capture();
        Rect area = world.Area;
        int x0 = Mathf.FloorToInt(area.xMin / CellSize), x1 = Mathf.CeilToInt(area.xMax / CellSize);
        int z0 = Mathf.FloorToInt(area.yMin / CellSize), z1 = Mathf.CeilToInt(area.yMax / CellSize);

        // Wet cells and their depth.
        var depth = new Dictionary<long, float>();
        for (int z = z0; z < z1; z++)
            for (int x = x0; x < x1; x++)
            {
                float wx = (x + 0.5f) * CellSize, wz = (z + 0.5f) * CellSize;
                if (!world.TryGround(wx, wz, out Vector3 g, out _)) continue;
                if (!world.IsUnderWater(g)) continue;
                depth[Key(x, z)] = world.WaterDepth(g);
            }

        // Connected components, scanned in a fixed order (deterministic).
        var seen = new HashSet<long>();
        var stack = new Stack<long>();
        var components = new List<List<long>>();
        for (int z = z0; z < z1; z++)
            for (int x = x0; x < x1; x++)
            {
                long k = Key(x, z);
                if (!depth.ContainsKey(k) || seen.Contains(k)) continue;
                var comp = new List<long>();
                seen.Add(k);
                stack.Push(k);
                while (stack.Count > 0)
                {
                    long c = stack.Pop();
                    comp.Add(c);
                    Unpack(c, out int cx, out int cz);
                    for (int dz = -1; dz <= 1; dz++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dz == 0) continue;
                            long n = Key(cx + dx, cz + dz);
                            if (depth.ContainsKey(n) && seen.Add(n)) stack.Push(n);
                        }
                }
                if (comp.Count >= MinCells) components.Add(comp);
            }

        QuestZone[] zones = Object.FindObjectsByType<QuestZone>(FindObjectsSortMode.None);
        System.Array.Sort(zones, (a, b) => string.CompareOrdinal(a.zoneName, b.zoneName));
        var usedIds = new HashSet<string>();
        float surface = WaterLevel.IsAvailable ? WaterLevel.Height : 0f;

        foreach (List<long> comp in components)
        {
            var w = new FishWater { index = waters.Count };
            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            Vector2 sum = Vector2.zero;
            foreach (long k in comp)
            {
                Unpack(k, out int cx, out int cz);
                var c = new Vector2((cx + 0.5f) * CellSize, (cz + 0.5f) * CellSize);
                w.cells.Add(c);
                sum += c;
                w.maxDepth = Mathf.Max(w.maxDepth, depth[k]);
                minX = Mathf.Min(minX, c.x); maxX = Mathf.Max(maxX, c.x);
                minZ = Mathf.Min(minZ, c.y); maxZ = Mathf.Max(maxZ, c.y);
                cellWater[k] = w.index;
            }
            w.area = comp.Count * CellSize * CellSize;
            w.bounds = Rect.MinMaxRect(minX - CellSize * 0.5f, minZ - CellSize * 0.5f, maxX + CellSize * 0.5f, maxZ + CellSize * 0.5f);
            float diagSq = w.bounds.width * w.bounds.width + w.bounds.height * w.bounds.height;
            w.kind = diagSq / Mathf.Max(1f, w.area) > RiverAspect ? FishWaterKind.River : FishWaterKind.Lake;
            Vector2 mean = sum / comp.Count;
            w.center = new Vector3(mean.x, surface, mean.y);

            QuestZone zone = NearestZone(w, zones);
            string id = zone != null ? zone.zoneName : null;
            if (string.IsNullOrEmpty(id) || usedIds.Contains(id)) id = (id != null ? id + "_" : "eau_") + w.index;
            usedIds.Add(id);
            w.id = id;
            w.reeds = id.Contains("roseau");
            w.label = Label(w, zone);
            waters.Add(w);
        }

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player) || Application.isEditor)
            Debug.Log($"[Fish] {waters.Count} plans d'eau détectés ({depth.Count} cellules mouillées de {CellSize} m) en {(Time.realtimeSinceStartup - t0) * 1000f:F0} ms.");
    }

    static QuestZone NearestZone(FishWater w, QuestZone[] zones)
    {
        QuestZone best = null;
        float bestSq = ZoneReach * ZoneReach;
        foreach (QuestZone z in zones)
        {
            if (z == null) continue;
            var p = new Vector2(z.transform.position.x, z.transform.position.z);
            float dx = Mathf.Max(0f, Mathf.Max(w.bounds.xMin - p.x, p.x - w.bounds.xMax));
            float dz = Mathf.Max(0f, Mathf.Max(w.bounds.yMin - p.y, p.y - w.bounds.yMax));
            if (dx * dx + dz * dz > bestSq) continue;
            foreach (Vector2 c in w.cells)
            {
                float sq = (c - p).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; best = z; }
            }
        }
        return best;
    }

    static string Label(FishWater w, QuestZone zone)
    {
        string kind = w.kind == FishWaterKind.River ? "la rivière" : w.area < 4000f ? "l'étang" : "le lac";
        if (zone == null)
        {
            QuestZone settlement = NPCWorkplaces.NearestSettlement(w.center);
            return settlement != null ? $"{kind} près de « {settlement.DisplayName} »" : kind;
        }
        // Wild places are named after the water itself (« Étang aux roseaux », « Gué de la rivière »).
        return zone.IsWild ? $"« {zone.DisplayName} »" : $"{kind} de « {zone.DisplayName} »";
    }

    static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;
    static void Unpack(long k, out int x, out int z) { x = (int)(k >> 32); z = (int)(uint)(k & 0xffffffffL); }
}
