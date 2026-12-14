using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// What the ecosystem needs to know about the world at runtime: ground height
/// and slope (terrain tiles), water surfaces, settlements (quest zones), world
/// bounds. Built once by <see cref="EcosystemManager"/>.
/// </summary>
public class EcosystemWorld
{
    struct WaterArea
    {
        public Rect Area;
        public float SurfaceY;
    }

    readonly List<WaterArea> water = new List<WaterArea>();
    readonly List<Vector3> settlements = new List<Vector3>();
    Terrain[] terrains;
    Rect area;

    public Rect Area => area;
    public IReadOnlyList<Vector3> Settlements => settlements;

    public static EcosystemWorld Capture()
    {
        var w = new EcosystemWorld();
        w.terrains = Terrain.activeTerrains;
        bool any = false;
        foreach (Terrain t in w.terrains)
        {
            Vector3 p = t.transform.position, s = t.terrainData.size;
            var r = new Rect(p.x, p.z, s.x, s.z);
            w.area = any ? Rect.MinMaxRect(Mathf.Min(w.area.xMin, r.xMin), Mathf.Min(w.area.yMin, r.yMin),
                                           Mathf.Max(w.area.xMax, r.xMax), Mathf.Max(w.area.yMax, r.yMax)) : r;
            any = true;
        }
        if (!any) w.area = new Rect(-1500f, -1500f, 3000f, 3000f);

        foreach (Renderer r in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
        {
            if (r.name.IndexOf("water", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
            Bounds b = r.bounds;
            if (b.size.x < 20f || b.size.z < 20f) continue;
            w.water.Add(new WaterArea { Area = new Rect(b.min.x, b.min.z, b.size.x, b.size.z), SurfaceY = b.max.y });
        }

        foreach (QuestZone z in Object.FindObjectsByType<QuestZone>(FindObjectsSortMode.None))
            if (!z.IsWild) w.settlements.Add(z.transform.position); // wild landmarks are not settlements
        return w;
    }

    Terrain TerrainAt(float x, float z)
    {
        if (terrains == null) return null;
        foreach (Terrain t in terrains)
        {
            if (t == null) continue;
            Vector3 p = t.transform.position, s = t.terrainData.size;
            if (x >= p.x && x <= p.x + s.x && z >= p.z && z <= p.z + s.z) return t;
        }
        return null;
    }

    /// <summary>Ground point and normal under (x, z). False outside the terrain.</summary>
    public bool TryGround(float x, float z, out Vector3 point, out Vector3 normal)
    {
        Terrain t = TerrainAt(x, z);
        if (t != null)
        {
            Vector3 p = t.transform.position, s = t.terrainData.size;
            float y = t.SampleHeight(new Vector3(x, 0f, z)) + p.y;
            point = new Vector3(x, y, z);
            normal = t.terrainData.GetInterpolatedNormal((x - p.x) / s.x, (z - p.z) / s.z);
            return true;
        }
        RaycastHit hit;
        if (Physics.Raycast(new Vector3(x, 2000f, z), Vector3.down, out hit, 4000f, 1, QueryTriggerInteraction.Ignore))
        {
            point = hit.point;
            normal = hit.normal;
            return true;
        }
        point = new Vector3(x, 0f, z);
        normal = Vector3.up;
        return false;
    }

    public bool IsUnderWater(Vector3 ground)
    {
        for (int i = 0; i < water.Count; i++)
            if (water[i].Area.Contains(new Vector2(ground.x, ground.z)) && ground.y < water[i].SurfaceY - 0.2f) return true;
        return false;
    }

    /// <summary>Water depth (m) above <paramref name="ground"/>; 0 on dry land.</summary>
    public float WaterDepth(Vector3 ground)
    {
        float depth = 0f;
        for (int i = 0; i < water.Count; i++)
            if (water[i].Area.Contains(new Vector2(ground.x, ground.z)))
                depth = Mathf.Max(depth, water[i].SurfaceY - ground.y);
        return depth;
    }

    /// <summary>
    /// From a point in the water: the nearest dry ground within <paramref name="maxDistance"/>
    /// (16 directions, 2 m steps). False if the whole disc is water.
    /// </summary>
    public bool TryFindDryLand(Vector3 center, float maxDistance, out Vector3 dry)
    {
        dry = Vector3.zero;
        const int Directions = 16;
        const float Step = 2f;
        float best = float.MaxValue;
        for (int d = 0; d < Directions; d++)
        {
            float angle = d * Mathf.PI * 2f / Directions;
            var dir = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            for (float r = Step; r <= maxDistance && r < best; r += Step)
            {
                Vector3 p = center + dir * r;
                Vector3 g, n;
                if (!TryGround(p.x, p.z, out g, out n)) break;
                if (IsUnderWater(g)) continue;
                best = r;
                dry = g;
                break;
            }
        }
        return best < float.MaxValue;
    }

    /// <summary>Dry ground with a gentle slope: an animal can stand there.</summary>
    public bool TryWalkable(float x, float z, float minNormalY, out Vector3 point)
    {
        Vector3 normal;
        if (!TryGround(x, z, out point, out normal)) return false;
        return normal.y >= minNormalY && !IsUnderWater(point);
    }

    public float DistanceToSettlements(Vector3 p)
    {
        float best = float.MaxValue;
        for (int i = 0; i < settlements.Count; i++)
        {
            float dx = settlements[i].x - p.x, dz = settlements[i].z - p.z;
            best = Mathf.Min(best, Mathf.Sqrt(dx * dx + dz * dz));
        }
        return best;
    }

    /// <summary>
    /// A shore point within <paramref name="maxDistance"/> of <paramref name="center"/>:
    /// the last dry point before the water, in the direction of the closest water.
    /// </summary>
    public bool TryFindShore(Vector3 center, float maxDistance, out Vector3 shore)
    {
        shore = Vector3.zero;
        if (water.Count == 0) return false;
        const int Directions = 16;
        const float Step = 6f;
        float bestDistance = float.MaxValue;
        for (int d = 0; d < Directions; d++)
        {
            float angle = d * Mathf.PI * 2f / Directions;
            var dir = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            Vector3 lastDry = center;
            for (float r = Step; r <= maxDistance && r < bestDistance; r += Step)
            {
                Vector3 p = center + dir * r;
                Vector3 g, n;
                if (!TryGround(p.x, p.z, out g, out n)) break;
                if (IsUnderWater(g))
                {
                    bestDistance = r;
                    shore = lastDry;
                    break;
                }
                lastDry = g;
            }
        }
        return bestDistance < float.MaxValue;
    }
}
