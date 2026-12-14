using System.Collections.Generic;
using Claudius.EditorTools.WorldPopulation;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Paths
{
    /// <summary>
    /// Tools/Claudius/Paths/Vignettes/Restore Grass at Old Vignette Spots: Dress Paths clears the grass / ferns under each
    /// roadside vignette; when the vignettes move (catalogue tuning), the old spots stay bare. This finds small, round,
    /// fully bare patches beside the trails that no current vignette covers, and refills them by copying the detail
    /// densities of the nearest vegetated cells. Trails, water, hamlets and zones are left alone. No Undo (terrain-wide).
    /// </summary>
    public static class PathVignetteGrassRestore
    {
        const float TrailStrip = 2.2f;      // cells this close to a trail centreline belong to the trail (left bare)
        const float NearTrail = 10f;        // a patch's centre must be this close to a trail
        const int MinCells = 3, MaxCells = 80, MaxSpan = 10;
        const float HamletMargin = 100f, ZoneMargin = 40f;
        const float HintRadius = 7f;

        [MenuItem("Tools/Claudius/Paths/Vignettes/Restore Grass at Old Vignette Spots (dry run)", priority = 63)]
        static void DryRunMenu() { Debug.Log("[Paths] " + Run(false, null)); }

        [MenuItem("Tools/Claudius/Paths/Vignettes/Restore Grass at Old Vignette Spots", priority = 64)]
        static void ApplyMenu()
        {
            if (Application.isPlaying) { Debug.LogWarning("[Paths] Leave Play mode first."); return; }
            Debug.Log("[Paths] " + Run(true, null));
        }

        /// <param name="hints">Optional (x, z) of known old vignette spots: only patches within HintRadius of one are refilled
        /// (much safer than the shape test alone, which also catches natural gaps in sparse undergrowth).</param>
        public static string Run(bool apply, List<Vector2> hints)
        {
            WorldPathNetwork network = Object.FindFirstObjectByType<WorldPathNetwork>();
            if (network == null) return "No WorldPathNetwork.";
            PathDressingSettings s = PathDressingSettings.LoadOrCreate();
            float water = WorldReliefMenu.FindWaterLevel();
            var sampler = new PathSectionSampler(network, s, water, WorldPopulationDefaults.LoadOrCreate().pathWidthMeters * 0.5f);

            List<Vector3> keep = CurrentFootprints(s);
            var avoid = new List<Vector3>();   // x, z, radius
            foreach (NPCHamlet h in Object.FindObjectsByType<NPCHamlet>(FindObjectsSortMode.None))
                avoid.Add(new Vector3(h.GatheringPoint.x, h.GatheringPoint.z, HamletMargin));
            foreach (QuestZone z in Object.FindObjectsByType<QuestZone>(FindObjectsSortMode.None))
                avoid.Add(new Vector3(z.transform.position.x, z.transform.position.z, ZoneMargin));

            int patches = 0, cells = 0;
            foreach (Terrain t in Terrain.activeTerrains)
            {
                TerrainData d = t.terrainData;
                int res = d.detailResolution, layers = d.detailPrototypes.Length;
                if (res <= 0 || layers == 0) continue;
                Vector3 o = t.transform.position, size = d.size;
                float cx = size.x / res, cz = size.z / res;
                var maps = new int[layers][,];
                for (int l = 0; l < layers; l++) maps[l] = d.GetDetailLayer(0, 0, res, res, l);
                var total = new int[res, res];
                for (int l = 0; l < layers; l++)
                    for (int z = 0; z < res; z++)
                        for (int x = 0; x < res; x++) total[z, x] += maps[l][z, x];

                // Near-trail band and the trail strip itself, stamped from the trail samples.
                var near = new bool[res, res];
                var strip = new bool[res, res];
                foreach (List<PathSample> path in sampler.Paths)
                    for (int k = 0; k < path.Count; k++)
                    {
                        Vector3 p = path[k].position;
                        if (k % 4 == 0) Stamp(near, res, (p.x - o.x) / cx, (p.z - o.z) / cz, NearTrail / cx);
                        Stamp(strip, res, (p.x - o.x) / cx, (p.z - o.z) / cz, TrailStrip / cx);
                    }

                // Bare cells that could be an old vignette patch.
                var bare = new bool[res, res];
                for (int z = 0; z < res; z++)
                    for (int x = 0; x < res; x++)
                    {
                        if (total[z, x] != 0 || !near[z, x] || strip[z, x]) continue;
                        float wx = o.x + (x + 0.5f) * cx, wz = o.z + (z + 0.5f) * cz;
                        if (InDisc(keep, wx, wz) || InDisc(avoid, wx, wz)) continue;
                        float h = t.SampleHeight(new Vector3(wx, 0f, wz)) + o.y;
                        if (h < water + 0.3f) continue;
                        bare[z, x] = true;
                    }

                // Small, compact components surrounded by vegetation.
                var seen = new bool[res, res];
                var queue = new Queue<int>();
                var comp = new List<int>();
                var holes = new List<List<int>>();
                for (int z = 0; z < res; z++)
                    for (int x = 0; x < res; x++)
                    {
                        if (!bare[z, x] || seen[z, x]) continue;
                        comp.Clear();
                        queue.Enqueue(z * res + x);
                        seen[z, x] = true;
                        int minX = x, maxX = x, minZ = z, maxZ = z, edgeGreen = 0, edgeAll = 0;
                        while (queue.Count > 0)
                        {
                            int c = queue.Dequeue();
                            comp.Add(c);
                            int ux = c % res, uz = c / res;
                            minX = Mathf.Min(minX, ux); maxX = Mathf.Max(maxX, ux);
                            minZ = Mathf.Min(minZ, uz); maxZ = Mathf.Max(maxZ, uz);
                            for (int k = 0; k < 4; k++)
                            {
                                int nx = ux + (k == 0 ? 1 : k == 1 ? -1 : 0), nz = uz + (k == 2 ? 1 : k == 3 ? -1 : 0);
                                if (nx < 0 || nz < 0 || nx >= res || nz >= res) continue;
                                if (bare[nz, nx]) { if (!seen[nz, nx]) { seen[nz, nx] = true; queue.Enqueue(nz * res + nx); } continue; }
                                edgeAll++;
                                if (total[nz, nx] > 0) edgeGreen++;
                            }
                        }
                        if (comp.Count < MinCells || comp.Count > MaxCells) continue;
                        if (maxX - minX + 1 > MaxSpan || maxZ - minZ + 1 > MaxSpan) continue;
                        if (edgeAll == 0 || edgeGreen < edgeAll * 0.6f) continue;
                        if (hints != null)
                        {
                            float sx = 0f, sz = 0f;
                            foreach (int c in comp) { sx += c % res; sz += c / res; }
                            float wx = o.x + (sx / comp.Count + 0.5f) * cx, wz = o.z + (sz / comp.Count + 0.5f) * cz;
                            bool hinted = false;
                            foreach (Vector2 h in hints)
                                if ((h.x - wx) * (h.x - wx) + (h.y - wz) * (h.y - wz) <= HintRadius * HintRadius) { hinted = true; break; }
                            if (!hinted) continue;
                        }
                        holes.Add(new List<int>(comp));
                    }

                if (holes.Count == 0) continue;
                patches += holes.Count;
                var isHole = new HashSet<int>();
                foreach (var h in holes) foreach (int c in h) isHole.Add(c);
                foreach (var h in holes)
                    foreach (int c in h)
                    {
                        cells++;
                        if (!apply) continue;
                        int donor = Donor(c, res, total, isHole);
                        if (donor < 0) continue;
                        int ux = c % res, uz = c / res, dx = donor % res, dz = donor / res;
                        for (int l = 0; l < layers; l++) maps[l][uz, ux] = maps[l][dz, dx];
                    }
                if (apply)
                {
                    for (int l = 0; l < layers; l++) d.SetDetailLayer(0, 0, l, maps[l]);
                    EditorUtility.SetDirty(d);
                }
            }
            return string.Format("Restore grass at old vignette spots{0}: {1} bare patch(es), {2} detail cells {3}.",
                                 apply ? "" : " (dry run)", patches, cells, apply ? "refilled from their neighbours" : "would be refilled");
        }

        /// <summary>Nearest vegetated, non-hole cell (rings of growing radius, fixed order): its densities are copied.</summary>
        static int Donor(int c, int res, int[,] total, HashSet<int> isHole)
        {
            int ux = c % res, uz = c / res;
            for (int r = 1; r <= 8; r++)
                for (int k = 0; k < 8 * r; k++)
                {
                    float a = (k + 0.5f) / (8 * r) * Mathf.PI * 2f;
                    int x = ux + Mathf.RoundToInt(Mathf.Cos(a) * r), z = uz + Mathf.RoundToInt(Mathf.Sin(a) * r);
                    if (x < 0 || z < 0 || x >= res || z >= res) continue;
                    if (total[z, x] > 0 && !isHole.Contains(z * res + x)) return z * res + x;
                }
            return -1;
        }

        static void Stamp(bool[,] mask, int res, float fx, float fz, float r)
        {
            if (fx < -r || fz < -r || fx > res + r || fz > res + r) return;
            int x0 = Mathf.Max(0, Mathf.FloorToInt(fx - r)), x1 = Mathf.Min(res - 1, Mathf.CeilToInt(fx + r));
            int z0 = Mathf.Max(0, Mathf.FloorToInt(fz - r)), z1 = Mathf.Min(res - 1, Mathf.CeilToInt(fz + r));
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                {
                    float ex = x + 0.5f - fx, ez = z + 0.5f - fz;
                    if (ex * ex + ez * ez <= r * r) mask[z, x] = true;
                }
        }

        static bool InDisc(List<Vector3> discs, float x, float z)
        {
            foreach (Vector3 c in discs)
            {
                float ex = c.x - x, ez = c.y - z;
                if (ex * ex + ez * ez <= c.z * c.z) return true;
            }
            return false;
        }

        /// <summary>The current vignettes (PathProps.asset story ids), grouped per scene: centre and footprint radius + margin.</summary>
        static List<Vector3> CurrentFootprints(PathDressingSettings s)
        {
            var result = new List<Vector3>();
            var set = AssetDatabase.LoadAssetAtPath<PathPropSet>(s.propSetPath);
            var vignettes = AssetDatabase.LoadAssetAtPath<PathVignetteSet>(s.vignetteSetPath);
            if (set == null) return result;
            var radius = new Dictionary<byte, float>();
            if (vignettes != null) foreach (var v in vignettes.vignettes) if (v != null) radius[v.id] = v.radius;
            var groups = new List<KeyValuePair<byte, List<Vector3>>>();
            for (int i = 0; i < set.InstanceCount; i++)
            {
                PathPropSet.Instance inst = set.Get(i);
                if (inst.story == PathPropSet.NoStory) continue;
                List<Vector3> into = null;
                foreach (var g in groups)
                    if (g.Key == inst.story && (g.Value[0] - inst.position).sqrMagnitude < 64f) { into = g.Value; break; }
                if (into == null) { into = new List<Vector3>(); groups.Add(new KeyValuePair<byte, List<Vector3>>(inst.story, into)); }
                into.Add(inst.position);
            }
            foreach (var g in groups)
            {
                Vector3 c = Vector3.zero;
                foreach (Vector3 p in g.Value) c += p;
                c /= g.Value.Count;
                float r;
                if (!radius.TryGetValue(g.Key, out r)) r = 3f;
                result.Add(new Vector3(c.x, c.z, r + 1.5f));
            }
            return result;
        }
    }
}
