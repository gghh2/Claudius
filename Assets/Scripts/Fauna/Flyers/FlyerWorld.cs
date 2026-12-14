using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// What the flyers know of the world, built once when the Game scene loads:
///   - a 20 m "clearance" grid: highest obstacle per cell (terrain, tree tops,
///     cliff tops), dilated by one cell, sampled bilinearly — the floor of the
///     flight altitude band, so no per-frame raycast;
///   - habitat points of interest (forest, meadow, lake shores, cliffs,
///     mountains, village outskirts);
///   - perches (tree canopy tops, cliff / tall rock tops, steep high terrain)
///     in a spatial hash.
/// Read-only after <see cref="Build"/>; no allocation at query time.
/// </summary>
public class FlyerWorld
{
    const float Cell = 20f;
    const float PerchCell = 50f;
    const float TallTreeHeight = 6f;
    const float TallRockHeight = 4f;
    const float MountainHeight = 140f;
    const float HighTerrainHeight = 90f;
    const float DefaultWaterLevel = 1.5f;
    const int HabitatCount = 6;
    const int PerchKinds = 4;

    Terrain[] terrains = new Terrain[0];
    float minX, minZ;
    int nx, nz;
    float[] clearance;  // dilated max obstacle height per cell
    float[] ground;     // terrain height at the cell centre
    int[] tallTrees;
    int[] cliffs;

    readonly List<Vector3>[] habitatPoints = new List<Vector3>[HabitatCount];
    readonly List<Vector3>[] perchPoints = new List<Vector3>[PerchKinds];
    readonly Dictionary<long, List<int>>[] perchHash = new Dictionary<long, List<int>>[PerchKinds];
    readonly List<Vector3> villages = new List<Vector3>();
    readonly List<int> scratch = new List<int>(1024);

    public float WaterLevel { get; private set; } = DefaultWaterLevel;
    public bool IsBuilt { get; private set; }
    public Bounds WorldBounds { get; private set; }

    public FlyerWorld()
    {
        for (int i = 0; i < HabitatCount; i++) habitatPoints[i] = new List<Vector3>();
        for (int i = 0; i < PerchKinds; i++)
        {
            perchPoints[i] = new List<Vector3>();
            perchHash[i] = new Dictionary<long, List<int>>();
        }
    }

    public int HabitatPointCount(FlyerHabitat h) => habitatPoints[BitIndex((int)h)].Count;
    public int PerchCount(FlyerPerch p) => perchPoints[BitIndex((int)p)].Count;

    // ================================================================== build

    public void Build()
    {
        terrains = Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None);
        if (terrains.Length == 0) return;

        Bounds b = TerrainBounds(terrains[0]);
        for (int i = 1; i < terrains.Length; i++) b.Encapsulate(TerrainBounds(terrains[i]));
        WorldBounds = b;
        minX = b.min.x; minZ = b.min.z;
        nx = Mathf.CeilToInt(b.size.x / Cell);
        nz = Mathf.CeilToInt(b.size.z / Cell);
        int n = nx * nz;
        clearance = new float[n];
        ground = new float[n];
        tallTrees = new int[n];
        cliffs = new int[n];

        GameObject water = GameObject.Find("WaterBlock_50m");
        WaterLevel = water != null ? water.transform.position.y : DefaultWaterLevel;

        SampleTerrain();
        IndexTrees();
        IndexCliffProps();
        DilateClearance();
        FindVillages();
        BuildHabitats();
        IsBuilt = true;
    }

    static Bounds TerrainBounds(Terrain t)
    {
        Vector3 s = t.terrainData.size;
        Vector3 o = t.transform.position;
        return new Bounds(o + s * 0.5f, s);
    }

    void SampleTerrain()
    {
        float h = Cell * 0.5f;
        for (int z = 0; z < nz; z++)
            for (int x = 0; x < nx; x++)
            {
                float cx = minX + (x + 0.5f) * Cell, cz = minZ + (z + 0.5f) * Cell;
                float c = TerrainHeight(cx, cz);
                float m = c;
                m = Mathf.Max(m, TerrainHeight(cx - h, cz - h));
                m = Mathf.Max(m, TerrainHeight(cx + h, cz - h));
                m = Mathf.Max(m, TerrainHeight(cx - h, cz + h));
                m = Mathf.Max(m, TerrainHeight(cx + h, cz + h));
                int i = z * nx + x;
                ground[i] = c;
                clearance[i] = Mathf.Max(m, WaterLevel);
            }
    }

    void IndexTrees()
    {
        foreach (Terrain t in terrains)
        {
            TerrainData data = t.terrainData;
            if (data == null) continue;
            TreePrototype[] protos = data.treePrototypes;
            var height = new float[protos.Length];
            var kind = new int[protos.Length]; // 0 ignore, 1 tree, 2 cliff/rock
            for (int p = 0; p < protos.Length; p++)
            {
                GameObject prefab = protos[p].prefab;
                if (prefab == null) continue;
                height[p] = PrefabHeight(prefab);
                string nm = prefab.name;
                bool rock = nm.StartsWith("Cliff_") || nm.IndexOf("Rock", System.StringComparison.OrdinalIgnoreCase) >= 0
                         || nm.IndexOf("Boulder", System.StringComparison.OrdinalIgnoreCase) >= 0;
                if (rock) kind[p] = height[p] >= TallRockHeight || nm.StartsWith("Cliff_") ? 2 : 0;
                else kind[p] = height[p] >= TallTreeHeight ? 1 : 0;
            }

            Vector3 origin = t.transform.position;
            Vector3 size = data.size;
            TreeInstance[] trees = data.treeInstances;
            for (int i = 0; i < trees.Length; i++)
            {
                int p = trees[i].prototypeIndex;
                if (p < 0 || p >= kind.Length || kind[p] == 0) continue;
                Vector3 pos = origin + Vector3.Scale(trees[i].position, size);
                float top = pos.y + height[p] * trees[i].heightScale;
                int cell = CellIndex(pos.x, pos.z);
                if (cell < 0) continue;
                if (top > clearance[cell]) clearance[cell] = top;
                if (kind[p] == 1)
                {
                    tallTrees[cell]++;
                    AddPerch(FlyerPerch.TreeCanopy, new Vector3(pos.x, pos.y + height[p] * trees[i].heightScale * 0.93f, pos.z));
                }
                else
                {
                    cliffs[cell]++;
                    AddPerch(FlyerPerch.CliffTop, new Vector3(pos.x, top, pos.z));
                }
            }
        }
    }

    /// <summary>Height of a prefab above its pivot, from its meshes (works on assets and in builds).</summary>
    static float PrefabHeight(GameObject prefab)
    {
        Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix;
        float maxY = 0f;
        foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>(true))
            if (mf.sharedMesh != null) maxY = Mathf.Max(maxY, TopOf(mf.sharedMesh.bounds, toRoot * mf.transform.localToWorldMatrix));
        foreach (SkinnedMeshRenderer sr in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            if (sr.sharedMesh != null) maxY = Mathf.Max(maxY, TopOf(sr.sharedMesh.bounds, toRoot * sr.transform.localToWorldMatrix));
        return maxY * prefab.transform.localScale.y;
    }

    static float TopOf(Bounds b, Matrix4x4 m)
    {
        float top = float.NegativeInfinity;
        for (int i = 0; i < 8; i++)
        {
            Vector3 c = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
            top = Mathf.Max(top, m.MultiplyPoint3x4(c).y);
        }
        return top;
    }

    void IndexCliffProps()
    {
        GameObject root = GameObject.Find("VegetationRocks");
        if (root == null) return;
        Transform[] all = root.GetComponentsInChildren<Transform>(false);
        foreach (Transform tr in all)
        {
            string nm = tr.name;
            if (!nm.StartsWith("Cliff_") || nm.Contains("_LOD")) continue;
            Renderer[] rs = tr.GetComponentsInChildren<Renderer>(false);
            if (rs.Length == 0) continue;
            Bounds b = rs[0].bounds;
            for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);

            Vector3 top = new Vector3(b.center.x, b.max.y, b.center.z);
            // Land on the actual surface under the bounds centre when it has a collider.
            RaycastHit hit;
            if (Physics.Raycast(top + Vector3.up * 3f, Vector3.down, out hit, b.size.y + 3f, ~0, QueryTriggerInteraction.Ignore)
                && hit.normal.y > 0.6f)
                top = hit.point;

            int cell = CellIndex(top.x, top.z);
            if (cell < 0) continue;
            if (b.max.y > clearance[cell]) clearance[cell] = b.max.y;
            cliffs[cell]++;
            float groundHere = ground[cell];
            if (top.y - groundHere >= TallRockHeight) AddPerch(FlyerPerch.CliffTop, top);
        }
    }

    void DilateClearance()
    {
        var src = (float[])clearance.Clone();
        for (int z = 0; z < nz; z++)
            for (int x = 0; x < nx; x++)
            {
                float m = src[z * nx + x];
                for (int dz = -1; dz <= 1; dz++)
                {
                    int zz = z + dz;
                    if (zz < 0 || zz >= nz) continue;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int xx = x + dx;
                        if (xx < 0 || xx >= nx) continue;
                        m = Mathf.Max(m, src[zz * nx + xx]);
                    }
                }
                clearance[z * nx + x] = m;
            }
    }

    void FindVillages()
    {
        villages.Clear();
        foreach (QuestZone zone in Object.FindObjectsByType<QuestZone>(FindObjectsSortMode.None))
            if (zone.name.StartsWith("Zone_Village_")) villages.Add(zone.transform.position);
    }

    void BuildHabitats()
    {
        for (int i = 0; i < HabitatCount; i++) habitatPoints[i].Clear();

        // 40 m blocks (2x2 cells).
        for (int z = 0; z + 1 < nz; z += 2)
            for (int x = 0; x + 1 < nx; x += 2)
            {
                int trees = 0, cl = 0;
                float gMin = float.PositiveInfinity, gMax = float.NegativeInfinity;
                for (int dz = 0; dz < 2; dz++)
                    for (int dx = 0; dx < 2; dx++)
                    {
                        int i = (z + dz) * nx + x + dx;
                        trees += tallTrees[i];
                        cl += cliffs[i];
                        gMin = Mathf.Min(gMin, ground[i]);
                        gMax = Mathf.Max(gMax, ground[i]);
                    }
                float cx = minX + (x + 1) * Cell, cz = minZ + (z + 1) * Cell;
                float g = TerrainHeight(cx, cz);
                var p = new Vector3(cx, g, cz);

                if (g < WaterLevel - 0.5f)
                {
                    if (LandWithin(x, z, 3)) habitatPoints[BitIndex((int)FlyerHabitat.Lake)].Add(new Vector3(cx, WaterLevel, cz));
                    continue;
                }
                float slope = (gMax - gMin) / Cell;
                if (g > MountainHeight) habitatPoints[BitIndex((int)FlyerHabitat.Mountain)].Add(p);
                if (cl >= 1 && g > WaterLevel + 4f) habitatPoints[BitIndex((int)FlyerHabitat.Cliff)].Add(p);
                if (trees >= 6) habitatPoints[BitIndex((int)FlyerHabitat.Forest)].Add(p);
                else if (trees <= 1 && slope < 0.35f && g < MountainHeight && g > WaterLevel + 0.5f)
                    habitatPoints[BitIndex((int)FlyerHabitat.Meadow)].Add(p);

                // Steep high ground: a perch for big flyers.
                if (g > HighTerrainHeight && slope > 0.45f)
                    AddPerch(FlyerPerch.HighTerrain, new Vector3(cx, gMax, cz));
            }

        // Village outskirts: a ring 90-170 m around each village, on dry land.
        List<Vector3> outskirts = habitatPoints[BitIndex((int)FlyerHabitat.VillageOutskirts)];
        foreach (Vector3 v in villages)
            for (int k = 0; k < 12; k++)
            {
                float a = k * Mathf.PI * 2f / 12f;
                float r = (k % 2 == 0) ? 110f : 160f;
                float x = v.x + Mathf.Cos(a) * r, z = v.z + Mathf.Sin(a) * r;
                float g = TerrainHeight(x, z);
                if (g > WaterLevel + 0.5f) outskirts.Add(new Vector3(x, g, z));
            }
    }

    bool LandWithin(int x, int z, int radius)
    {
        for (int dz = -radius; dz <= radius; dz++)
        {
            int zz = z + dz;
            if (zz < 0 || zz >= nz) continue;
            for (int dx = -radius; dx <= radius; dx++)
            {
                int xx = x + dx;
                if (xx < 0 || xx >= nx) continue;
                if (ground[zz * nx + xx] > WaterLevel + 0.3f) return true;
            }
        }
        return false;
    }

    void AddPerch(FlyerPerch kind, Vector3 p)
    {
        int k = BitIndex((int)kind);
        List<Vector3> list = perchPoints[k];
        list.Add(p);
        long key = PerchKey(p.x, p.z);
        List<int> bucket;
        if (!perchHash[k].TryGetValue(key, out bucket)) perchHash[k][key] = bucket = new List<int>(8);
        bucket.Add(list.Count - 1);
    }

    // ================================================================== queries

    static int BitIndex(int flag)
    {
        int i = 0;
        while (flag > 1) { flag >>= 1; i++; }
        return i;
    }

    static long PerchKey(float x, float z) =>
        ((long)Mathf.FloorToInt(x / PerchCell) << 32) ^ (uint)Mathf.FloorToInt(z / PerchCell);

    int CellIndex(float x, float z)
    {
        int cx = Mathf.FloorToInt((x - minX) / Cell), cz = Mathf.FloorToInt((z - minZ) / Cell);
        if (cx < 0 || cz < 0 || cx >= nx || cz >= nz) return -1;
        return cz * nx + cx;
    }

    /// <summary>Exact terrain height (water level outside every terrain).</summary>
    public float TerrainHeight(float x, float z)
    {
        for (int i = 0; i < terrains.Length; i++)
        {
            Terrain t = terrains[i];
            if (t == null) continue;
            Vector3 o = t.transform.position;
            Vector3 s = t.terrainData.size;
            if (x < o.x || z < o.z || x > o.x + s.x || z > o.z + s.z) continue;
            return t.SampleHeight(new Vector3(x, 0f, z)) + o.y;
        }
        return WaterLevel;
    }

    /// <summary>Highest obstacle (terrain, canopy, cliff, water) around (x, z), conservative. Bilinear, no allocation.</summary>
    public float Clearance(float x, float z) => Bilinear(clearance, x, z, WaterLevel);

    /// <summary>Approximate ground height (20 m grid, bilinear).</summary>
    public float GroundFast(float x, float z) => Bilinear(ground, x, z, WaterLevel - 5f);

    public bool IsWater(float x, float z) => GroundFast(x, z) < WaterLevel - 0.4f;

    float Bilinear(float[] grid, float x, float z, float outside)
    {
        if (grid == null) return outside;
        float fx = (x - minX) / Cell - 0.5f, fz = (z - minZ) / Cell - 0.5f;
        int x0 = Mathf.FloorToInt(fx), z0 = Mathf.FloorToInt(fz);
        float tx = fx - x0, tz = fz - z0;
        if (x0 < -1 || z0 < -1 || x0 >= nx || z0 >= nz) return outside;
        int x1 = Mathf.Min(x0 + 1, nx - 1), z1 = Mathf.Min(z0 + 1, nz - 1);
        x0 = Mathf.Max(x0, 0); z0 = Mathf.Max(z0, 0);
        float a = grid[z0 * nx + x0], b = grid[z0 * nx + x1];
        float c = grid[z1 * nx + x0], d = grid[z1 * nx + x1];
        return Mathf.Lerp(Mathf.Lerp(a, b, tx), Mathf.Lerp(c, d, tx), tz);
    }

    /// <summary>
    /// Random point of interest among <paramref name="mask"/> habitats, preferably
    /// within <paramref name="radius"/> of <paramref name="near"/>. y = ground (or water).
    /// </summary>
    public bool TryRandomPoint(FlyerHabitat mask, Vector3 near, float radius, out Vector3 point)
    {
        float r2 = radius * radius;
        Vector3 fallback = Vector3.zero;
        bool hasFallback = false;
        for (int attempt = 0; attempt < 24; attempt++)
        {
            List<Vector3> list = PickHabitatList(mask);
            if (list == null) break;
            Vector3 p = list[Random.Range(0, list.Count)];
            float dx = p.x - near.x, dz = p.z - near.z;
            if (dx * dx + dz * dz <= r2) { point = p; return true; }
            if (!hasFallback || dx * dx + dz * dz < (fallback.x - near.x) * (fallback.x - near.x) + (fallback.z - near.z) * (fallback.z - near.z))
            {
                fallback = p; hasFallback = true;
            }
        }
        if (hasFallback && radius > 0f)
        {
            // Nothing of that habitat close by: head towards the closest found, capped to the radius.
            Vector3 dir = fallback - near; dir.y = 0f;
            point = dir.magnitude > radius ? near + dir.normalized * radius : fallback;
            point.y = TerrainHeight(point.x, point.z);
            return true;
        }
        // No habitat point at all: anywhere dry around.
        Vector2 c = Random.insideUnitCircle * Mathf.Max(50f, radius);
        point = new Vector3(near.x + c.x, 0f, near.z + c.y);
        point.y = TerrainHeight(point.x, point.z);
        return true;
    }

    /// <summary>Random point of a habitat in a distance ring around <paramref name="centre"/> (relocation, spawning).</summary>
    public bool TryPointInRing(FlyerHabitat mask, Vector3 centre, float minDist, float maxDist, out Vector3 point)
    {
        float min2 = minDist * minDist, max2 = maxDist * maxDist;
        for (int attempt = 0; attempt < 40; attempt++)
        {
            List<Vector3> list = PickHabitatList(mask);
            if (list == null) break;
            Vector3 p = list[Random.Range(0, list.Count)];
            float dx = p.x - centre.x, dz = p.z - centre.z;
            float d2 = dx * dx + dz * dz;
            if (d2 >= min2 && d2 <= max2) { point = p; return true; }
        }
        point = Vector3.zero;
        return false;
    }

    List<Vector3> PickHabitatList(FlyerHabitat mask)
    {
        // Weighted by the square root of the counts: rare habitats (cliffs, lakes) still get picked.
        float total = 0f;
        for (int i = 0; i < HabitatCount; i++)
            if (((int)mask & (1 << i)) != 0 && habitatPoints[i].Count > 0) total += Mathf.Sqrt(habitatPoints[i].Count);
        if (total <= 0f) return null;
        float r = Random.value * total;
        for (int i = 0; i < HabitatCount; i++)
        {
            if (((int)mask & (1 << i)) == 0 || habitatPoints[i].Count == 0) continue;
            r -= Mathf.Sqrt(habitatPoints[i].Count);
            if (r <= 0f) return habitatPoints[i];
        }
        return null;
    }

    /// <summary>True if a habitat point of <paramref name="mask"/> lies within radius (thermal / fishing hotspots).</summary>
    public bool HasHabitatNear(FlyerHabitat mask, Vector3 p, float radius)
    {
        float r2 = radius * radius;
        for (int i = 0; i < HabitatCount; i++)
        {
            if (((int)mask & (1 << i)) == 0) continue;
            List<Vector3> list = habitatPoints[i];
            // Sparse probe: lists are big, a stride keeps it cheap (called on state changes only).
            int stride = Mathf.Max(1, list.Count / 400);
            for (int k = Random.Range(0, stride); k < list.Count; k += stride)
            {
                float dx = list[k].x - p.x, dz = list[k].z - p.z;
                if (dx * dx + dz * dz <= r2) return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Fills <paramref name="result"/>[0..count) with perch points of the allowed
    /// kinds around <paramref name="near"/>. Kinds are tried in random order; a
    /// kind with too few points reuses them with a small jitter. Returns false
    /// if no perch at all was found.
    /// </summary>
    public bool FindPerches(FlyerPerch mask, Vector3 near, float radius, float groundSpread, Vector3[] result, int count)
    {
        int start = Random.Range(0, PerchKinds);
        for (int n = 0; n < PerchKinds; n++)
        {
            int k = (start + n) % PerchKinds;
            if (((int)mask & (1 << k)) == 0) continue;
            if ((FlyerPerch)(1 << k) == FlyerPerch.Ground)
            {
                if (FindGroundPerches(near, radius, groundSpread, result, count)) return true;
                continue;
            }
            if (FindHashedPerches(k, near, radius, result, count)) return true;
        }
        return false;
    }

    bool FindHashedPerches(int kind, Vector3 near, float radius, Vector3[] result, int count)
    {
        scratch.Clear();
        float r2 = radius * radius;
        int c0x = Mathf.FloorToInt((near.x - radius) / PerchCell), c1x = Mathf.FloorToInt((near.x + radius) / PerchCell);
        int c0z = Mathf.FloorToInt((near.z - radius) / PerchCell), c1z = Mathf.FloorToInt((near.z + radius) / PerchCell);
        List<Vector3> pts = perchPoints[kind];
        Dictionary<long, List<int>> hash = perchHash[kind];
        for (int cz = c0z; cz <= c1z; cz++)
            for (int cx = c0x; cx <= c1x; cx++)
            {
                List<int> bucket;
                if (!hash.TryGetValue(((long)cx << 32) ^ (uint)cz, out bucket)) continue;
                for (int i = 0; i < bucket.Count; i++)
                {
                    Vector3 p = pts[bucket[i]];
                    float dx = p.x - near.x, dz = p.z - near.z;
                    if (dx * dx + dz * dz <= r2) scratch.Add(bucket[i]);
                }
            }
        if (scratch.Count == 0) return false;

        // Cluster: pick a random seed perch, then its nearest neighbours (a flock lands together).
        Vector3 seed = pts[scratch[Random.Range(0, scratch.Count)]];
        for (int i = 0; i < count; i++)
        {
            if (i < scratch.Count)
            {
                // Partial selection sort by distance to the seed.
                int best = i;
                float bestD = float.PositiveInfinity;
                for (int j = i; j < scratch.Count; j++)
                {
                    float d = (pts[scratch[j]] - seed).sqrMagnitude;
                    if (d < bestD) { bestD = d; best = j; }
                }
                int tmp = scratch[i]; scratch[i] = scratch[best]; scratch[best] = tmp;
                result[i] = pts[scratch[i]];
            }
            else
            {
                // More birds than perches: share a crown with a little offset.
                Vector3 p = result[i % scratch.Count];
                Vector2 j = Random.insideUnitCircle * 1.6f;
                result[i] = new Vector3(p.x + j.x, p.y - Random.Range(0f, 0.8f), p.z + j.y);
            }
        }
        return true;
    }

    bool FindGroundPerches(Vector3 near, float radius, float spread, Vector3[] result, int count)
    {
        // A meadow spot close by, then the individuals spread around it.
        for (int attempt = 0; attempt < 10; attempt++)
        {
            Vector3 c;
            if (!TryRandomPoint(FlyerHabitat.Meadow, near, radius, out c)) return false;
            float dx = c.x - near.x, dz = c.z - near.z;
            if (dx * dx + dz * dz > radius * radius * 2.25f) continue;
            if (Clearance(c.x, c.z) - c.y > 3f) continue; // something tall right there
            int ok = 0;
            for (int i = 0; i < count; i++)
            {
                Vector2 j = Random.insideUnitCircle * spread;
                float x = c.x + j.x, z = c.z + j.y;
                float g = TerrainHeight(x, z);
                if (g < WaterLevel + 0.2f) { x = c.x; z = c.z; g = c.y; }
                result[i] = new Vector3(x, g, z);
                ok++;
            }
            if (ok == count) return true;
        }
        return false;
    }
}
