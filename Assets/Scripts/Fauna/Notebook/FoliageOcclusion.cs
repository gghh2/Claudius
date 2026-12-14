using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Sight lines through the vegetation for the fauna observation: the terrain
/// trees (ferns, bushes, palms, tree crowns) have no collider for their leaves,
/// so a physics raycast sees through a dense thicket. Each tree instance is
/// approximated by an ellipsoid fitted to its prototype's mesh bounds
/// (shrunk a little: foliage is not a solid box), stored in a 2D grid built
/// once per terrain set. A line that crosses one is hidden.
/// A tree that contains the eye or the observer is ignored (the player looking
/// out of a bush, the third-person camera behind them). Grass / details are
/// ignored (too low).
/// </summary>
public static class FoliageOcclusion
{
    const float CellSize = 8f;
    /// <summary>Ellipsoid radii = half the mesh bounds x this (crowns are not solid).</summary>
    const float FoliageShrink = 0.7f;
    /// <summary>Trees smaller than this (m) never hide anything.</summary>
    const float MinOccluderHeight = 0.8f;

    struct Occluder
    {
        public Vector3 Center;
        public Vector3 InvRadii;
    }

    static readonly Dictionary<long, List<Occluder>> grid = new Dictionary<long, List<Occluder>>();
    static readonly HashSet<long> visitedCells = new HashSet<long>();
    static int builtTreeCount = -1;
    static float maxRadius;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        grid.Clear();
        builtTreeCount = -1;
        maxRadius = 0f;
    }

    /// <summary>
    /// True if vegetation hides <paramref name="to"/> from <paramref name="from"/>. A bush
    /// containing <paramref name="observer"/> (the player's head) does not count.
    /// </summary>
    public static bool IsBlocked(Vector3 from, Vector3 to, Vector3 observer)
    {
        EnsureBuilt();
        if (grid.Count == 0) return false;

        // Cells along the segment, widened by the largest crown radius.
        visitedCells.Clear();
        Vector3 delta = to - from;
        float length = new Vector2(delta.x, delta.z).magnitude;
        int steps = Mathf.Max(1, Mathf.CeilToInt(length / (CellSize * 0.5f)));
        int pad = Mathf.CeilToInt(maxRadius / CellSize);
        for (int s = 0; s <= steps; s++)
        {
            Vector3 p = Vector3.Lerp(from, to, s / (float)steps);
            int cx = Mathf.FloorToInt(p.x / CellSize), cz = Mathf.FloorToInt(p.z / CellSize);
            for (int dx = -pad; dx <= pad; dx++)
                for (int dz = -pad; dz <= pad; dz++)
                {
                    long key = Key(cx + dx, cz + dz);
                    if (!visitedCells.Add(key)) continue;
                    if (!grid.TryGetValue(key, out List<Occluder> list)) continue;
                    for (int i = 0; i < list.Count; i++)
                        if (Crosses(list[i], from, to) && !Contains(list[i], observer)) return true;
                }
        }
        return false;
    }

    /// <summary>Segment against the ellipsoid (unit sphere in scaled space); ignored if it holds the eye.</summary>
    static bool Crosses(Occluder o, Vector3 from, Vector3 to)
    {
        Vector3 a = Vector3.Scale(from - o.Center, o.InvRadii);
        if (a.sqrMagnitude <= 1f) return false;
        Vector3 b = Vector3.Scale(to - o.Center, o.InvRadii);
        Vector3 ab = b - a;
        float lenSq = ab.sqrMagnitude;
        float t = lenSq > 1e-6f ? Mathf.Clamp01(-Vector3.Dot(a, ab) / lenSq) : 0f;
        // The target itself inside the bush: hidden too (b inside gives t such that the closest point is inside).
        return (a + ab * t).sqrMagnitude < 1f;
    }

    static bool Contains(Occluder o, Vector3 p) => Vector3.Scale(p - o.Center, o.InvRadii).sqrMagnitude <= 1f;

    static void EnsureBuilt()
    {
        Terrain[] terrains = Terrain.activeTerrains;
        int count = 0;
        foreach (Terrain t in terrains)
            if (t != null && t.terrainData != null) count += t.terrainData.treeInstanceCount;
        if (count == builtTreeCount) return;

        builtTreeCount = count;
        grid.Clear();
        maxRadius = 0f;
        foreach (Terrain t in terrains)
        {
            if (t == null || t.terrainData == null) continue;
            TerrainData data = t.terrainData;
            Bounds[] prototypes = PrototypeBounds(data);
            Vector3 origin = t.transform.position, size = data.size;
            TreeInstance[] instances = data.treeInstances;
            for (int i = 0; i < instances.Length; i++)
            {
                TreeInstance tree = instances[i];
                if (tree.prototypeIndex < 0 || tree.prototypeIndex >= prototypes.Length) continue;
                Bounds b = prototypes[tree.prototypeIndex];
                float height = b.size.y * tree.heightScale;
                if (height < MinOccluderHeight) continue;

                Vector3 basePos = origin + Vector3.Scale(tree.position, size);
                var radii = new Vector3(b.extents.x * tree.widthScale, b.extents.y * tree.heightScale, b.extents.z * tree.widthScale) * FoliageShrink;
                // Rotation ignored: make the crown round (largest horizontal extent).
                radii.x = radii.z = Mathf.Max(radii.x, radii.z);
                if (radii.x < 0.05f || radii.y < 0.05f) continue;
                var center = basePos + new Vector3(0f, b.center.y * tree.heightScale, 0f);
                maxRadius = Mathf.Max(maxRadius, radii.x);

                long key = Key(Mathf.FloorToInt(center.x / CellSize), Mathf.FloorToInt(center.z / CellSize));
                if (!grid.TryGetValue(key, out List<Occluder> list)) grid[key] = list = new List<Occluder>();
                list.Add(new Occluder { Center = center, InvRadii = new Vector3(1f / radii.x, 1f / radii.y, 1f / radii.z) });
            }
        }
        // A huge crown would widen every query: cap the padding.
        maxRadius = Mathf.Min(maxRadius, CellSize * 2f);
    }

    /// <summary>Mesh bounds of each tree prototype, in the prefab root space (base at y = 0).</summary>
    static Bounds[] PrototypeBounds(TerrainData data)
    {
        TreePrototype[] prototypes = data.treePrototypes;
        var result = new Bounds[prototypes.Length];
        for (int p = 0; p < prototypes.Length; p++)
        {
            GameObject prefab = prototypes[p].prefab;
            bool any = false;
            Bounds bounds = new Bounds(new Vector3(0f, 1f, 0f), new Vector3(2f, 2f, 2f));
            if (prefab != null)
            {
                Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix;
                foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf.sharedMesh == null) continue;
                    // Only the first LOD matters; other LODs have the same extent.
                    Bounds local = Transform(mf.sharedMesh.bounds, toRoot * mf.transform.localToWorldMatrix);
                    if (!any) { bounds = local; any = true; }
                    else bounds.Encapsulate(local);
                }
            }
            result[p] = bounds;
        }
        return result;
    }

    static Bounds Transform(Bounds b, Matrix4x4 m)
    {
        Vector3 c = m.MultiplyPoint3x4(b.center);
        Vector3 e = b.extents;
        Vector3 ax = m.MultiplyVector(new Vector3(e.x, 0f, 0f));
        Vector3 ay = m.MultiplyVector(new Vector3(0f, e.y, 0f));
        Vector3 az = m.MultiplyVector(new Vector3(0f, 0f, e.z));
        var ext = new Vector3(
            Mathf.Abs(ax.x) + Mathf.Abs(ay.x) + Mathf.Abs(az.x),
            Mathf.Abs(ax.y) + Mathf.Abs(ay.y) + Mathf.Abs(az.y),
            Mathf.Abs(ax.z) + Mathf.Abs(ay.z) + Mathf.Abs(az.z));
        return new Bounds(c, ext * 2f);
    }

    static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;
}
