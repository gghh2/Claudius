using UnityEngine;

/// <summary>Settings of the mountain detail pass (values for 2 m height cells).</summary>
public struct MountainDetailSettings
{
    // Where the pass works (altitudes relative to the water level, m)
    public Vector2 MountainAltitude;   // start / full of the mountain mask by altitude
    public Vector2 MountainSlope;      // start / full by slope (degrees), for steep low faces
    public float ProtectedMargin;      // untouched ground around protected areas (m)
    public float ProtectedRamp;        // then the pass fades in over this distance (m)
    public float ShoreAltitude;        // untouched below this altitude (lakes, rivers, shores)
    public float WorldEdgeMargin;      // fades out near the outer edge of the 3x3 world (seams)

    // Ridged detail: sharp crests and spurs instead of rounded domes
    public float RidgeAmplitude;       // m, first octave
    public float RidgeWavelength;      // m, first octave
    public int RidgeOctaves;

    public float RidgePersistence;     // amplitude ratio between octaves
    public float RidgeLacunarity;      // wavelength ratio between octaves

    // Hydraulic erosion: gullies down the faces, fans of debris at their foot. Coarse pass
    // first (ravines tens of metres wide, read from afar), then a fine one (rills).
    public ErosionPass CoarseErosion;
    public ErosionPass FineErosion;

    // Terraces on steep faces: cliff bands (risers) and ledges where green can hold
    public float TerraceHeight;        // m
    public Vector2 TerraceSlope;       // start / full (degrees)
    public float TerraceStrength;      // 0..1

    // Fluting (Ko'olau-like): steep faces carved into parallel grooves down the fall line,
    // separated by knife-edge ribs. Simulated stream-power incision on the steep part only.
    public float FluteDepth;           // m, deepest groove
    public Vector2 FluteSlope;         // start / full (degrees)
    public float FluteSpacing;         // m, wavelength of the seed relief: sets the groove spacing
    public int FluteIterations;

    public int Seed;

    public static readonly MountainDetailSettings Default = new MountainDetailSettings
    {
        MountainAltitude = new Vector2(25f, 90f),
        MountainSlope = new Vector2(24f, 36f),
        ProtectedMargin = 35f,
        ProtectedRamp = 70f,
        ShoreAltitude = 4f,
        WorldEdgeMargin = 40f,
        RidgeAmplitude = 42f,
        RidgeWavelength = 320f,
        RidgeOctaves = 5,
        RidgePersistence = 0.42f,
        RidgeLacunarity = 0.42f,
        CoarseErosion = new ErosionPass { Droplets = 150000, CellFactor = 4, Radius = 3, MaxCut = 40f, MaxFill = 14f },
        FineErosion = new ErosionPass { Droplets = 120000, CellFactor = 2, Radius = 2, MaxCut = 10f, MaxFill = 4f },
        TerraceHeight = 42f,
        TerraceSlope = new Vector2(22f, 34f),
        TerraceStrength = 1f,
        FluteDepth = 14f,
        FluteSlope = new Vector2(32f, 46f),
        FluteSpacing = 24f,
        FluteIterations = 14,
        Seed = 4242,
    };
}

/// <summary>One particle hydraulic-erosion pass.</summary>
public struct ErosionPass
{
    public int Droplets;
    public int CellFactor;     // erosion grid = height grid / this (wider gullies)
    public int Radius;         // brush radius in erosion cells
    public float MaxCut;       // droplets can dig or fill a pit far beyond what reads as a
    public float MaxFill;      // gully: the change is clamped to this range (m)
}

/// <summary>
/// Additive pass over the whole world heightmap (m, [z, x], shared grid so tile borders
/// match) that turns the smooth, thermally-eroded mountains into readable ones: ridged
/// crests, gullies carved by simulated rain (particle hydraulic erosion), debris at the
/// foot of the faces and terraced cliff bands (tall walls, flat ledges). Works only inside a mask (high or steep
/// ground, away from protected areas, water and the world edge): everywhere else the
/// heights are returned unchanged.
/// </summary>
public class MountainDetail
{
    // Mean of one weighted ridged octave: subtracted so the ridges carve as much as they add.
    const float RidgeMean = 0.42f;
    // Speed cap of an erosion droplet (cells per step, scaled): keeps capacity bounded on long faces.
    const float MaxDropletSpeed = 3f;
    // Despike: the largest gap (per metre of cell) a cell may keep from its 8-neighbour mean.
    const float DespikeSlope = 1.4f;

    readonly MountainDetailSettings s;
    readonly float cell;          // m between height samples
    readonly Vector2 origin;      // world x, z of sample [0, 0]
    readonly float waterLevel;

    public MountainDetail(MountainDetailSettings settings, Vector2 origin, float cellSize, float waterLevel)
    {
        s = settings;
        this.origin = origin;
        cell = cellSize;
        this.waterLevel = waterLevel;
    }

    /// <summary>Share of the grid the pass may change (mask > 0), for the report.</summary>
    public float Coverage { get; private set; }

    /// <summary>Largest change (m), for the report.</summary>
    public float MaxRaise { get; private set; }
    public float MaxCut { get; private set; }

    public float[,] Apply(float[,] heights, ProtectedAreaMap protectedAreas)
    {
        int n = heights.GetLength(0);
        float[,] mask = BuildMask(heights, protectedAreas);

        var h = (float[,])heights.Clone();
        AddRidges(h, mask);
        Terrace(h, mask);
        // Erosion after the terraces: ravines and rills cut through the cliff bands, so the
        // walls are broken into buttresses instead of running round the mountain like contour lines.
        Erode(h, mask, s.CoarseErosion, s.Seed + 1);
        Erode(h, mask, s.FineErosion, s.Seed + 2);
        // Last: the flutes are the finest, sharpest features; erosion would round them off.
        Flute(h, mask);
        // Single-cell spikes and pits left by the channels read as a sawtooth on the crests.
        Despike(h, mask, 4, DespikeSlope * cell);

        float raise = 0f, cut = 0f;
        for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                // The mask already scales every step; this keeps untouched cells bit-exact.
                if (mask[z, x] <= 0f) { h[z, x] = heights[z, x]; continue; }
                h[z, x] = Mathf.Max(0f, h[z, x]);
                float d = h[z, x] - heights[z, x];
                raise = Mathf.Max(raise, d);
                cut = Mathf.Max(cut, -d);
            }
        MaxRaise = raise;
        MaxCut = cut;
        return h;
    }

    // ---------------------------------------------------------------------------------
    // Mask
    // ---------------------------------------------------------------------------------

    float[,] BuildMask(float[,] h, ProtectedAreaMap protectedAreas)
    {
        int n = h.GetLength(0);
        var mask = new float[n, n];
        int covered = 0;
        float worldSize = (n - 1) * cell;
        for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                float altitude = h[z, x] - waterLevel;
                if (altitude < s.ShoreAltitude) continue;

                float slope = SlopeDegrees(h, x, z);
                float mountain = Mathf.Max(Smooth(s.MountainAltitude.x, s.MountainAltitude.y, altitude),
                    Smooth(s.MountainSlope.x, s.MountainSlope.y, slope) * Smooth(s.ShoreAltitude, s.ShoreAltitude + 14f, altitude));
                if (mountain <= 0f) continue;

                float wx = origin.x + x * cell, wz = origin.y + z * cell;
                float distance = protectedAreas.DistanceAt(wx, wz);
                float freedom = Smooth(s.ProtectedMargin, s.ProtectedMargin + s.ProtectedRamp, distance);
                float edge = Mathf.Min(Mathf.Min(x, n - 1 - x), Mathf.Min(z, n - 1 - z)) * cell;
                float border = Smooth(0f, s.WorldEdgeMargin, edge);
                float shore = Smooth(s.ShoreAltitude, s.ShoreAltitude + 10f, altitude);

                mask[z, x] = mountain * freedom * border * shore;
                if (mask[z, x] > 0f) covered++;
            }
        Coverage = covered / (float)(n * n);
        return mask;
    }

    // ---------------------------------------------------------------------------------
    // Ridged detail
    // ---------------------------------------------------------------------------------

    /// <summary>
    /// Ridged multifractal, centred on its mean so the mountains keep their mass: sharp
    /// crests and spurs, more of it higher up (young rock) than on the foothills.
    /// </summary>
    void AddRidges(float[,] h, float[,] mask)
    {
        int n = h.GetLength(0);
        var rng = new System.Random(s.Seed);
        float ox = (float)rng.NextDouble() * 9000f, oz = (float)rng.NextDouble() * 9000f;
        for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                float m = mask[z, x];
                if (m <= 0f) continue;
                float wx = origin.x + x * cell + ox, wz = origin.y + z * cell + oz;

                // Domain warp: crests meander instead of following the noise lattice.
                float warpX = Mathf.PerlinNoise(wx / 260f + 3.1f, wz / 260f + 7.7f) - 0.5f;
                float warpZ = Mathf.PerlinNoise(wx / 260f + 11.3f, wz / 260f + 1.9f) - 0.5f;
                wx += warpX * 140f;
                wz += warpZ * 140f;

                float sum = 0f, amp = s.RidgeAmplitude, wavelength = s.RidgeWavelength, weight = 1f;
                for (int o = 0; o < s.RidgeOctaves; o++)
                {
                    float r = 1f - Mathf.Abs(Mathf.PerlinNoise(wx / wavelength + o * 17.3f, wz / wavelength + o * 5.1f) * 2f - 1f);
                    r *= r;
                    // Smaller ridges mostly on the bigger ones (multifractal weighting).
                    float ridge = r * Mathf.Lerp(0.5f, 1f, weight);
                    weight = Mathf.Clamp01(r * 1.5f);
                    sum += (ridge - RidgeMean) * amp;
                    amp *= s.RidgePersistence;
                    wavelength *= s.RidgeLacunarity;
                }
                float altitude = h[z, x] - waterLevel;
                float heightFactor = Mathf.Lerp(0.45f, 1f, Smooth(40f, 220f, altitude));
                h[z, x] += sum * heightFactor * m;
            }
    }

    // ---------------------------------------------------------------------------------
    // Hydraulic erosion (particle droplets, after H. Beyer 2015 / S. Lague 2019)
    // ---------------------------------------------------------------------------------

    void Erode(float[,] h, float[,] mask, ErosionPass pass, int seed)
    {
        if (pass.Droplets <= 0) return;
        int n = h.GetLength(0);
        int f = Mathf.Max(1, pass.CellFactor);
        int m = (n - 1) / f + 1;
        float coarseCell = cell * f;

        // Coarse copy (point samples) and coarse mask.
        var map = new float[m * m];
        var spawn = new float[m * m];
        for (int z = 0; z < m; z++)
            for (int x = 0; x < m; x++)
            {
                map[z * m + x] = h[Mathf.Min(z * f, n - 1), Mathf.Min(x * f, n - 1)];
                spawn[z * m + x] = mask[Mathf.Min(z * f, n - 1), Mathf.Min(x * f, n - 1)];
            }
        var before = (float[])map.Clone();

        // Spawn cells: only where the pass works.
        var cells = new System.Collections.Generic.List<int>();
        for (int i = 0; i < spawn.Length; i++)
        {
            int x = i % m, z = i / m;
            if (spawn[i] > 0.2f && x > 8 && z > 8 && x < m - 9 && z < m - 9) cells.Add(i);
        }
        if (cells.Count == 0) return;

        int radius = Mathf.Max(1, pass.Radius);
        BuildBrush(m, radius, out int[] brushOffsets, out float[] brushWeights);
        var rng = new System.Random(seed);

        // Heights are in metres, cells are coarseCell metres: the algorithm wants slopes per cell.
        const float inertia = 0.05f, capacityFactor = 4f, minCapacity = 0.01f, erodeSpeed = 0.3f, depositSpeed = 0.3f;
        const float evaporateSpeed = 0.012f, gravity = 4f;
        const int maxLifetime = 70;
        float maxErodePerStep = coarseCell * 0.6f;

        for (int d = 0; d < pass.Droplets; d++)
        {
            int start = cells[rng.Next(cells.Count)];
            float px = start % m + (float)rng.NextDouble(), pz = start / m + (float)rng.NextDouble();
            float dirX = 0f, dirZ = 0f, speed = 1f, water = 1f, sediment = 0f;

            for (int life = 0; life < maxLifetime; life++)
            {
                int cx = (int)px, cz = (int)pz;
                int index = cz * m + cx;
                float offX = px - cx, offZ = pz - cz;
                HeightAndGradient(map, m, px, pz, out float height, out float gx, out float gz);

                dirX = dirX * inertia - gx * (1f - inertia);
                dirZ = dirZ * inertia - gz * (1f - inertia);
                float len = Mathf.Sqrt(dirX * dirX + dirZ * dirZ);
                if (len < 1e-6f) break;
                dirX /= len;
                dirZ /= len;
                px += dirX;
                pz += dirZ;
                if (px < radius + 1 || pz < radius + 1 || px >= m - radius - 2 || pz >= m - radius - 2) break;

                HeightAndGradient(map, m, px, pz, out float newHeight, out _, out _);
                float deltaHeight = (newHeight - height) / coarseCell; // slope per cell, dimensionless

                float capacity = Mathf.Max(-deltaHeight * speed * water * capacityFactor, minCapacity) * coarseCell;
                if (sediment > capacity || deltaHeight > 0f)
                {
                    // Uphill: fill the pit behind; otherwise drop the excess.
                    float amount = deltaHeight > 0f ? Mathf.Min(deltaHeight * coarseCell, sediment) : (sediment - capacity) * depositSpeed;
                    sediment -= amount;
                    map[index] += amount * (1f - offX) * (1f - offZ);
                    map[index + 1] += amount * offX * (1f - offZ);
                    map[index + m] += amount * (1f - offX) * offZ;
                    map[index + m + 1] += amount * offX * offZ;
                }
                else
                {
                    float amount = Mathf.Min((capacity - sediment) * erodeSpeed, -deltaHeight * coarseCell, maxErodePerStep);
                    for (int b = 0; b < brushOffsets.Length; b++)
                    {
                        int k = index + brushOffsets[b];
                        float take = Mathf.Min(map[k], amount * brushWeights[b]);
                        map[k] -= take;
                        sediment += take;
                    }
                }

                // Downhill (deltaHeight < 0) the droplet speeds up. (Lague's sample adds deltaHeight,
                // which stops droplets on their first step down and erodes almost nothing.)
                speed = Mathf.Min(Mathf.Sqrt(Mathf.Max(0f, speed * speed - deltaHeight * gravity)), MaxDropletSpeed);
                water *= 1f - evaporateSpeed;
            }
        }

        // Upsample the change (bilinear) and add it where the pass works.
        for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                float w = mask[z, x];
                if (w <= 0f) continue;
                float gx = x / (float)f, gz = z / (float)f;
                int ix = Mathf.Min((int)gx, m - 2), iz = Mathf.Min((int)gz, m - 2);
                float fx = gx - ix, fz = gz - iz;
                int i = iz * m + ix;
                float a = Mathf.Lerp(map[i] - before[i], map[i + 1] - before[i + 1], fx);
                float b = Mathf.Lerp(map[i + m] - before[i + m], map[i + m + 1] - before[i + m + 1], fx);
                h[z, x] += Mathf.Clamp(Mathf.Lerp(a, b, fz), -pass.MaxCut, pass.MaxFill) * w;
            }
    }

    static void HeightAndGradient(float[] map, int m, float px, float pz, out float height, out float gx, out float gz)
    {
        int cx = (int)px, cz = (int)pz;
        float x = px - cx, z = pz - cz;
        int i = cz * m + cx;
        float nw = map[i], ne = map[i + 1], sw = map[i + m], se = map[i + m + 1];
        gx = (ne - nw) * (1f - z) + (se - sw) * z;
        gz = (sw - nw) * (1f - x) + (se - ne) * x;
        height = nw * (1f - x) * (1f - z) + ne * x * (1f - z) + sw * (1f - x) * z + se * x * z;
    }

    /// <summary>
    /// Erosion brush: relative indices and normalised weights of the cells within radius
    /// (the same for every cell; droplets near the grid edge are stopped before using it).
    /// </summary>
    static void BuildBrush(int m, int radius, out int[] offsets, out float[] weights)
    {
        var idx = new System.Collections.Generic.List<int>();
        var wts = new System.Collections.Generic.List<float>();
        float sum = 0f;
        for (int dz = -radius; dz <= radius; dz++)
            for (int dx = -radius; dx <= radius; dx++)
            {
                float dist = Mathf.Sqrt(dx * dx + dz * dz);
                if (dist > radius) continue;
                float w = 1f - dist / (radius + 1f);
                idx.Add(dz * m + dx);
                wts.Add(w);
                sum += w;
            }
        for (int k = 0; k < wts.Count; k++) wts[k] /= sum;
        offsets = idx.ToArray();
        weights = wts.ToArray();
    }

    // ---------------------------------------------------------------------------------
    // Terraces
    // ---------------------------------------------------------------------------------

    /// <summary>
    /// A few big cliff walls, not contour rings: on some steep faces the height is pushed
    /// towards steps (a near-flat bench, then a wall). Everything wanders so the walls never
    /// line up round a mountain: the step height (noise), its phase (warped by two noises),
    /// which faces carry walls at all (a coarse patch noise) and, per wall, where it fades in
    /// and out along the face (an independent noise per step index).
    /// </summary>
    void Terrace(float[,] h, float[,] mask)
    {
        if (s.TerraceStrength <= 0f || s.TerraceHeight <= 0f) return;
        int n = h.GetLength(0);
        // Slope over +-4 cells: the steepness of the face, not of every ridge and rill on it.
        var slope = new float[n, n];
        for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
                slope[z, x] = mask[z, x] > 0f ? SlopeDegrees(h, x, z, 4) : 0f;

        for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                float m = mask[z, x];
                if (m <= 0f) continue;
                float steep = Smooth(s.TerraceSlope.x, s.TerraceSlope.y, slope[z, x]);
                if (steep <= 0f) continue;

                float wx = origin.x + x * cell, wz = origin.y + z * cell;
                // Only some faces get walls.
                float face = Smooth(0.42f, 0.62f, Mathf.PerlinNoise(wx / 380f + 21.7f, wz / 380f + 63.1f));
                if (face <= 0f) continue;
                // Not on river banks and lake shores: cliffs belong to the mountains.
                float altitude = Smooth(s.MountainAltitude.x, s.MountainAltitude.y, h[z, x] - waterLevel);

                float stepHeight = s.TerraceHeight * Mathf.Lerp(0.65f, 1.5f, Mathf.PerlinNoise(wx / 600f + 5.9f, wz / 600f + 33.3f));
                float offset = Mathf.PerlinNoise(wx / 230f + 40.7f, wz / 230f + 9.2f) * 1.6f
                             + Mathf.PerlinNoise(wx / 70f + 3.3f, wz / 70f + 71.4f) * 0.35f;
                float k = h[z, x] / stepHeight + offset;
                float step = Mathf.Floor(k);
                float t = k - step;
                // Each wall fades in and out along the face on its own.
                float wall = Smooth(0.4f, 0.62f, Mathf.PerlinNoise(wx / 160f + step * 7.13f, wz / 160f + step * 3.37f));
                float strength = steep * s.TerraceStrength * m * altitude * face * wall;
                if (strength <= 0f) continue;

                // Bench (a tenth of the original slope) for 78 % of the step, then the wall:
                // a 35 degree face becomes ~70 degree cliffs between near-flat benches.
                float shaped = 0.1f * t + 0.9f * Smooth(0.78f, 1f, t);
                float terraced = (step + shaped - offset) * stepHeight;
                h[z, x] = Mathf.Lerp(h[z, x], terraced, strength);
            }
    }

    // ---------------------------------------------------------------------------------
    // Fluting
    // ---------------------------------------------------------------------------------

    /// <summary>
    /// Vertical grooves on the steep faces, the way rain carves basalt cliffs: a small seed
    /// relief (noise at the groove spacing) is incised by repeated stream-power erosion —
    /// each cell cuts by K * sqrt(drained area) * slope towards its steepest neighbour (D8) —
    /// so water gathers into parallel channels running down the face and the ground between
    /// them is left as sharp ribs. The cut is then widened (two box blurs) into V grooves.
    /// Only the steep, masked part of the faces changes.
    /// </summary>
    void Flute(float[,] h, float[,] mask)
    {
        if (s.FluteDepth <= 0f || s.FluteIterations <= 0) return;
        int n = h.GetLength(0), count = n * n;
        var weight = new float[count];
        bool any = false;
        for (int z = 1; z < n - 1; z++)
            for (int x = 1; x < n - 1; x++)
            {
                float m = mask[z, x];
                if (m <= 0f) continue;
                float steep = Smooth(s.FluteSlope.x, s.FluteSlope.y, SlopeDegrees(h, x, z, 3));
                float high = Smooth(s.ShoreAltitude + 6f, s.ShoreAltitude + 30f, h[z, x] - waterLevel);
                float w = m * steep * high;
                weight[z * n + x] = w;
                any |= w > 0f;
            }
        if (!any) return;

        // Seed relief: where the channels start (sets their spacing).
        var map = new float[count];
        var rng = new System.Random(s.Seed + 7);
        float ox = (float)rng.NextDouble() * 5000f, oz = (float)rng.NextDouble() * 5000f;
        for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                int i = z * n + x;
                map[i] = h[z, x];
                if (weight[i] <= 0f) continue;
                float wx = origin.x + x * cell + ox, wz = origin.y + z * cell + oz;
                float seed = Mathf.PerlinNoise(wx / s.FluteSpacing, wz / s.FluteSpacing) - 0.5f
                           + 0.4f * (Mathf.PerlinNoise(wx / (s.FluteSpacing * 0.37f) + 7.3f, wz / (s.FluteSpacing * 0.37f) + 2.9f) - 0.5f);
                map[i] += seed * 2.4f * weight[i];
            }
        var seeded = (float[])map.Clone();

        int[] dx = { -1, 0, 1, -1, 1, -1, 0, 1 };
        int[] dz = { -1, -1, -1, 0, 0, 1, 1, 1 };
        var offsets = new int[8];
        var dist = new float[8];
        for (int k = 0; k < 8; k++) { offsets[k] = dz[k] * n + dx[k]; dist[k] = cell * ((dx[k] != 0 && dz[k] != 0) ? 1.41421356f : 1f); }

        var receiver = new int[count];
        var drop = new float[count];
        var area = new float[count];
        var order = new int[count];
        var keys = new float[count];
        var cut = new float[count];
        // Per-iteration cut so a channel draining ~400 cells (a 150 m face) reaches the full
        // depth in about two thirds of the iterations.
        float k0 = s.FluteDepth / (s.FluteIterations * 0.66f * 20f * 1.5f);

        for (int it = 0; it < s.FluteIterations; it++)
        {
            for (int i = 0; i < count; i++)
            {
                receiver[i] = -1;
                int x = i % n, z = i / n;
                if (x == 0 || z == 0 || x == n - 1 || z == n - 1) continue;
                float best = 0f;
                for (int k = 0; k < 8; k++)
                {
                    float slope = (map[i] - map[i + offsets[k]]) / dist[k];
                    if (slope > best) { best = slope; receiver[i] = i + offsets[k]; }
                }
                drop[i] = best;
            }

            for (int i = 0; i < count; i++) { order[i] = i; keys[i] = -map[i]; area[i] = 1f; }
            System.Array.Sort(keys, order);
            for (int o = 0; o < count; o++)
            {
                int i = order[o];
                if (receiver[i] >= 0) area[receiver[i]] += area[i];
            }

            for (int i = 0; i < count; i++)
            {
                float w = weight[i];
                if (w <= 0f || receiver[i] < 0) continue;
                float e = k0 * Mathf.Sqrt(area[i]) * Mathf.Min(drop[i], 3f) * w;
                e = Mathf.Min(e, s.FluteDepth * w - cut[i]);
                if (e <= 0f) continue;
                map[i] -= e;
                cut[i] += e;
            }
        }

        // Widen the one-cell channels into V grooves (three 3x3 box blurs), keeping their depth.
        var tmp = new float[count];
        for (int pass = 0; pass < 3; pass++)
        {
            for (int z = 1; z < n - 1; z++)
                for (int x = 1; x < n - 1; x++)
                {
                    int i = z * n + x;
                    float sum = 0f;
                    for (int k = 0; k < 8; k++) sum += cut[i + offsets[k]];
                    tmp[i] = (sum + cut[i]) / 9f;
                }
            var swap = cut; cut = tmp; tmp = swap;
        }

        for (int z = 1; z < n - 1; z++)
            for (int x = 1; x < n - 1; x++)
            {
                int i = z * n + x;
                float w = weight[i];
                if (w <= 0f) continue;
                h[z, x] = seeded[i] - Mathf.Min(cut[i] * 2.4f, s.FluteDepth) * w;
            }
    }

    /// <summary>
    /// Removes one-cell extremes inside the mask: a cell higher than all 8 neighbours drops to
    /// the highest of them, a cell lower than all of them rises to the lowest. Ridges and grooves
    /// (which have neighbours at the same level along their line) are left as they are.
    /// </summary>
    void Despike(float[,] h, float[,] mask, int iterations, float maxDev)
    {
        int n = h.GetLength(0);
        var copy = new float[n, n];
        for (int it = 0; it < iterations; it++)
        {
            System.Array.Copy(h, copy, h.Length);
            for (int z = 1; z < n - 1; z++)
                for (int x = 1; x < n - 1; x++)
                {
                    float m = mask[z, x];
                    if (m <= 0f) continue;
                    float hi = float.MinValue, lo = float.MaxValue, sum = 0f;
                    for (int dz = -1; dz <= 1; dz++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dz == 0) continue;
                            float v = copy[z + dz, x + dx];
                            sum += v;
                            if (v > hi) hi = v;
                            if (v < lo) lo = v;
                        }
                    float c = copy[z, x];
                    float target = c;
                    if (c > hi) target = hi;
                    else if (c < lo) target = lo;
                    // Two-cell teeth survive the test above: also bound the gap to the local
                    // mean (maxDev in m: a 3-cell span may not rise more than ~70 degrees).
                    float mean = sum / 8f;
                    target = Mathf.Clamp(target, mean - maxDev, mean + maxDev);
                    h[z, x] = Mathf.Lerp(c, target, m);
                }
        }
    }

    // ---------------------------------------------------------------------------------

    float SlopeDegrees(float[,] h, int x, int z, int reach = 1)
    {
        int n = h.GetLength(0);
        int x0 = Mathf.Max(0, x - reach), x1 = Mathf.Min(n - 1, x + reach);
        int z0 = Mathf.Max(0, z - reach), z1 = Mathf.Min(n - 1, z + reach);
        float dx = (h[z, x1] - h[z, x0]) / ((x1 - x0) * cell);
        float dz = (h[z1, x] - h[z0, x]) / ((z1 - z0) * cell);
        return Mathf.Atan(Mathf.Sqrt(dx * dx + dz * dz)) * Mathf.Rad2Deg;
    }

    static float Smooth(float a, float b, float v)
    {
        float t = Mathf.Clamp01((v - a) / (b - a));
        return t * t * (3f - 2f * t);
    }
}
