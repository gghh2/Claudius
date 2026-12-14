using UnityEngine;

/// <summary>
/// Distance (m) from any world point to the nearest protected area: buildings,
/// props, quest zones... anything placed by hand that the relief must not bury
/// or lift. Built once on a coarse grid with a chamfer distance transform.
/// </summary>
public class ProtectedAreaMap
{
    const float CellSize = 8f;
    const float ZoneRadius = 40f;          // quest zones have no renderer: keep a disc around them
    const float MaxObjectFootprint = 150f; // bigger renderers are planes / water, not buildings
    const float PathHalfWidth = 6f;        // around each path point (path width + shoulders)

    readonly Vector2 min;
    readonly int width, height;
    readonly float[] distance;

    public ProtectedAreaMap(Rect worldArea)
    {
        min = worldArea.min;
        width = Mathf.CeilToInt(worldArea.width / CellSize) + 1;
        height = Mathf.CeilToInt(worldArea.height / CellSize) + 1;
        distance = new float[width * height];
        for (int i = 0; i < distance.Length; i++) distance[i] = float.MaxValue;

        StampSceneObjects();
        ChamferDistance.Transform(distance, width, height, CellSize);
    }

    public int ProtectedCellCount { get; private set; }

    /// <summary>Bilinear distance lookup (m).</summary>
    public float DistanceAt(float x, float z) => ChamferDistance.Sample(distance, width, height, min, CellSize, x, z);

    void StampSceneObjects()
    {
        foreach (Renderer r in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
        {
            if (IsMovingOrTerrain(r.transform)) continue;
            Bounds b = r.bounds;
            if (b.size.x > MaxObjectFootprint || b.size.z > MaxObjectFootprint) continue;
            StampRect(b.min.x, b.min.z, b.max.x, b.max.z);
        }

        foreach (QuestZone zone in Object.FindObjectsByType<QuestZone>(FindObjectsSortMode.None))
        {
            Vector3 p = zone.transform.position;
            StampRect(p.x - ZoneRadius, p.z - ZoneRadius, p.x + ZoneRadius, p.z + ZoneRadius);
        }

        // Paths have no renderer (painted into the splatmap): keep their bed as it was shaped.
        foreach (WorldPathNetwork network in Object.FindObjectsByType<WorldPathNetwork>(FindObjectsSortMode.None))
            foreach (WorldPathNetwork.Path path in network.paths)
                foreach (Vector3 p in path.points)
                    StampRect(p.x - PathHalfWidth, p.z - PathHalfWidth, p.x + PathHalfWidth, p.z + PathHalfWidth);
    }

    /// <summary>
    /// Creatures, NPCs, the player, the terrain itself and the scattered rocks (regenerated
    /// with the vegetation, see RockObjectPlacer) do not pin the ground.
    /// </summary>
    static bool IsMovingOrTerrain(Transform t)
    {
        return t.GetComponentInParent<Terrain>() != null
            || t.GetComponentInParent<CreatureBrain>() != null
            || t.GetComponentInParent<NPC>() != null
            || t.GetComponentInParent<CharacterController>() != null
            || t.root.name == Claudius.EditorTools.Vegetation.RockObjectPlacer.RootName;
    }

    void StampRect(float x0, float z0, float x1, float z1)
    {
        int ix0 = Mathf.Max(0, Mathf.FloorToInt((x0 - min.x) / CellSize));
        int iz0 = Mathf.Max(0, Mathf.FloorToInt((z0 - min.y) / CellSize));
        int ix1 = Mathf.Min(width - 1, Mathf.CeilToInt((x1 - min.x) / CellSize));
        int iz1 = Mathf.Min(height - 1, Mathf.CeilToInt((z1 - min.y) / CellSize));
        for (int z = iz0; z <= iz1; z++)
            for (int x = ix0; x <= ix1; x++)
            {
                int i = z * width + x;
                if (distance[i] != 0f) ProtectedCellCount++;
                distance[i] = 0f;
            }
    }
}
