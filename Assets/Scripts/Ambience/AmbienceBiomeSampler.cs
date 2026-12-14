using System.Collections.Generic;
using UnityEngine;

/// <summary>Weights (0..1) of each biome at a point. Layers, not exclusive: water and village add on top.</summary>
public struct BiomeWeights
{
    public float forest, meadow, water, mountain, village;
    public Vector3 nearestVillage;
    public bool hasVillage;

    public float this[AmbienceBiome biome]
    {
        get
        {
            switch (biome)
            {
                case AmbienceBiome.Forest: return forest;
                case AmbienceBiome.Meadow: return meadow;
                case AmbienceBiome.Water: return water;
                case AmbienceBiome.Mountain: return mountain;
                case AmbienceBiome.Village: return village;
                default: return 0f;
            }
        }
    }

    public static BiomeWeights MoveTowards(BiomeWeights from, BiomeWeights to, float maxDelta)
    {
        from.forest = Mathf.MoveTowards(from.forest, to.forest, maxDelta);
        from.meadow = Mathf.MoveTowards(from.meadow, to.meadow, maxDelta);
        from.water = Mathf.MoveTowards(from.water, to.water, maxDelta);
        from.mountain = Mathf.MoveTowards(from.mountain, to.mountain, maxDelta);
        from.village = Mathf.MoveTowards(from.village, to.village, maxDelta);
        from.nearestVillage = to.nearestVillage;
        from.hasVillage = to.hasVillage;
        return from;
    }

    public override string ToString() =>
        $"forest {forest:0.00} meadow {meadow:0.00} water {water:0.00} mountain {mountain:0.00} village {village:0.00}";
}

/// <summary>
/// Derives biomes from the world at runtime, no authoring needed:
/// - forest: density of terrain "trees" that are plants (rocks excluded), bucketed once in a 20 m grid;
/// - water: distance to the nearest ground lying below the water plane;
/// - mountain: altitude above the water plane;
/// - village: distance to QuestZones named Zone_Village_*.
/// </summary>
public class AmbienceBiomeSampler
{
    const float CellSize = 20f;
    const float DefaultWaterLevel = 1.5f;
    static readonly float[] WaterProbeRadii = { 10f, 25f, 45f, 70f };
    const int WaterProbeDirections = 8;

    readonly AmbienceProfile profile;
    readonly Dictionary<long, int> plantCells = new Dictionary<long, int>();
    readonly List<Transform> villages = new List<Transform>();
    Terrain[] terrains = new Terrain[0];

    public float WaterLevel { get; private set; } = DefaultWaterLevel;
    public int PlantCount { get; private set; }

    public AmbienceBiomeSampler(AmbienceProfile profile)
    {
        this.profile = profile;
    }

    public void Build()
    {
        terrains = Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None);
        BuildPlantGrid();
        FindWaterLevel();
        RefreshVillages();
    }

    void BuildPlantGrid()
    {
        plantCells.Clear();
        PlantCount = 0;
        foreach (Terrain terrain in terrains)
        {
            TerrainData data = terrain.terrainData;
            if (data == null) continue;
            TreePrototype[] prototypes = data.treePrototypes;
            var isPlant = new bool[prototypes.Length];
            for (int i = 0; i < prototypes.Length; i++)
            {
                string n = prototypes[i].prefab != null ? prototypes[i].prefab.name : "";
                isPlant[i] = n.IndexOf("Rock", System.StringComparison.OrdinalIgnoreCase) < 0
                          && n.IndexOf("Boulder", System.StringComparison.OrdinalIgnoreCase) < 0
                          && n.IndexOf("Stone", System.StringComparison.OrdinalIgnoreCase) < 0;
            }

            Vector3 origin = terrain.transform.position;
            Vector3 size = data.size;
            foreach (TreeInstance tree in data.treeInstances)
            {
                if (tree.prototypeIndex < 0 || tree.prototypeIndex >= isPlant.Length || !isPlant[tree.prototypeIndex]) continue;
                Vector3 p = origin + Vector3.Scale(tree.position, size);
                long key = CellKey(Mathf.FloorToInt(p.x / CellSize), Mathf.FloorToInt(p.z / CellSize));
                plantCells.TryGetValue(key, out int count);
                plantCells[key] = count + 1;
                PlantCount++;
            }
        }
    }

    void FindWaterLevel()
    {
        // The sea is the big WaterBlock plane. WaterUnderwater may point at a
        // small local pool, so it is only a fallback.
        WaterLevel = DefaultWaterLevel;
        GameObject block = GameObject.Find("WaterBlock_50m");
        if (block != null)
        {
            WaterLevel = block.transform.position.y;
            return;
        }
        var underwater = Object.FindFirstObjectByType<WaterUnderwater>();
        if (underwater != null && underwater.waterRenderer != null)
            WaterLevel = underwater.waterRenderer.bounds.center.y;
    }

    public void RefreshVillages()
    {
        villages.Clear();
        foreach (QuestZone zone in Object.FindObjectsByType<QuestZone>(FindObjectsSortMode.None))
            if (zone.name.StartsWith("Zone_Village_")) villages.Add(zone.transform);
    }

    static long CellKey(int x, int z) => ((long)x << 32) ^ (uint)z;

    /// <summary>Number of plants in the 3x3 cells (60 m square) around p.</summary>
    public int PlantsAround(Vector3 p)
    {
        int cx = Mathf.FloorToInt(p.x / CellSize), cz = Mathf.FloorToInt(p.z / CellSize);
        int sum = 0;
        for (int dx = -1; dx <= 1; dx++)
            for (int dz = -1; dz <= 1; dz++)
                if (plantCells.TryGetValue(CellKey(cx + dx, cz + dz), out int c)) sum += c;
        return sum;
    }

    public float Forest01(Vector3 p) =>
        Smooth(Mathf.InverseLerp(profile.forestMinPlants, profile.forestFullPlants, PlantsAround(p)));

    /// <summary>Terrain height at p, or float.NaN outside every terrain.</summary>
    public float GroundHeight(Vector3 p)
    {
        foreach (Terrain t in terrains)
        {
            if (t == null) continue;
            Vector3 o = t.transform.position;
            Vector3 s = t.terrainData.size;
            if (p.x < o.x || p.z < o.z || p.x > o.x + s.x || p.z > o.z + s.z) continue;
            return t.SampleHeight(p) + o.y;
        }
        return float.NaN;
    }

    public bool IsSubmerged(Vector3 p)
    {
        float h = GroundHeight(p);
        return !float.IsNaN(h) && h < WaterLevel - 0.2f;
    }

    /// <summary>1 near submerged ground, 0 beyond waterFarDistance. ~33 height samples.</summary>
    public float Water01(Vector3 p)
    {
        if (IsSubmerged(p)) return 1f;
        float nearest = float.PositiveInfinity;
        foreach (float r in WaterProbeRadii)
        {
            for (int i = 0; i < WaterProbeDirections; i++)
            {
                float a = (i + (r * 0.37f)) * Mathf.PI * 2f / WaterProbeDirections;
                Vector3 q = p + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
                if (IsSubmerged(q)) { nearest = r; break; }
            }
            if (!float.IsPositiveInfinity(nearest)) break;
        }
        if (float.IsPositiveInfinity(nearest)) return 0f;
        return Smooth(Mathf.InverseLerp(profile.waterFarDistance, profile.waterNearDistance, nearest));
    }

    public BiomeWeights Sample(Vector3 p)
    {
        var w = new BiomeWeights();
        float ground = GroundHeight(p);
        float altitude = (float.IsNaN(ground) ? p.y : Mathf.Max(ground, p.y - 30f)) - WaterLevel;

        w.mountain = Smooth(Mathf.InverseLerp(profile.mountainStartAltitude, profile.mountainFullAltitude, altitude));
        float forest = Forest01(p);
        w.forest = forest * (1f - w.mountain);
        w.meadow = (1f - forest) * (1f - w.mountain);
        w.water = Water01(p);

        float best = float.PositiveInfinity;
        foreach (Transform v in villages)
        {
            if (v == null) continue;
            float d = Vector2.Distance(new Vector2(p.x, p.z), new Vector2(v.position.x, v.position.z));
            if (d < best) { best = d; w.nearestVillage = v.position; w.hasVillage = true; }
        }
        w.village = w.hasVillage ? Smooth(Mathf.InverseLerp(profile.villageOuterRadius, profile.villageInnerRadius, best)) : 0f;
        return w;
    }

    static float Smooth(float x) => x * x * (3f - 2f * x);
}
