using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Paths
{
    /// <summary>
    /// Paints the PathEarth terrain layer (packed dark earth + leaf litter) under the forest / slope
    /// sections, with a noisy, irregular border. Meadow and village sections keep the layer painted by
    /// Populate World. Idempotent: the earth weight is raised to its target (max), never accumulated,
    /// so Dress Paths can be re-run. Undo recorded per tile.
    /// </summary>
    public static class PathGroundPainter
    {
        const float NoiseScale = 0.35f;
        const float BreakScale = 0.09f;

        public static string Apply(PathSectionSampler sampler, PathDressingSettings s, float half)
        {
            if (s.pathEarthLayer == null) return "no PathEarth layer (run Build Path Assets)";
            // Main trails: the given half-width; the other tiers carry theirs (PathSample.half).
            float outer = Mathf.Max(half, sampler.MaxHalf) + s.earthEdge + 1f;
            var pts = new List<PathSample>();
            foreach (var path in sampler.Paths)
                foreach (PathSample p in path)
                    // Game trails: trampled earth on any dry section (no Populate World layer under them).
                    if (p.earth > 0.01f || (p.tier == PathTier.GameTrail && p.section != PathSection.Ford)) pts.Add(p);
            if (pts.Count == 0) return "no forest / slope section to paint";

            int tiles = 0, texels = 0, details = 0;
            foreach (Terrain t in Terrain.activeTerrains)
            {
                TerrainData data = t.terrainData;
                Vector3 origin = t.transform.position, size = data.size;
                var near = new List<PathSample>();
                foreach (PathSample p in pts)
                    if (p.position.x > origin.x - outer && p.position.x < origin.x + size.x + outer
                        && p.position.z > origin.z - outer && p.position.z < origin.z + size.z + outer) near.Add(p);
                if (near.Count == 0) continue;

                int res = data.alphamapResolution;
                float cx = size.x / (res - 1), cz = size.z / (res - 1);
                var target = new Dictionary<int, float>();
                int minX = res, minZ = res, maxX = -1, maxZ = -1;
                foreach (PathSample p in near)
                {
                    float ph = p.tier == PathTier.Main ? half : p.half;
                    float po = ph + s.earthEdge + 1f;
                    float pe = p.tier == PathTier.GameTrail ? Mathf.Max(p.earth, 0.6f) * s.gameTrailEarthOpacity : p.earth;
                    int x0 = Mathf.Max(0, Mathf.FloorToInt((p.position.x - outer - origin.x) / cx));
                    int x1 = Mathf.Min(res - 1, Mathf.CeilToInt((p.position.x + outer - origin.x) / cx));
                    int z0 = Mathf.Max(0, Mathf.FloorToInt((p.position.z - outer - origin.z) / cz));
                    int z1 = Mathf.Min(res - 1, Mathf.CeilToInt((p.position.z + outer - origin.z) / cz));
                    for (int z = z0; z <= z1; z++)
                        for (int x = x0; x <= x1; x++)
                        {
                            float wx = origin.x + x * cx, wz = origin.z + z * cz;
                            float d = Vector2.Distance(new Vector2(wx, wz), new Vector2(p.position.x, p.position.z));
                            if (d > po) continue;
                            float noise = (Mathf.PerlinNoise(wx * NoiseScale + 17.3f, wz * NoiseScale + 5.1f) * 2f - 1f) * s.earthEdge * 0.7f;
                            // Litter-covered patches break the earth inside the path too (not a uniform stripe).
                            float breakup = Mathf.Lerp(0.85f, 1f, Mathf.PerlinNoise(wx * BreakScale + 3.7f, wz * BreakScale + 9.2f));
                            float w = Fade(d + noise, ph * 0.55f, ph + s.earthEdge * (p.tier == PathTier.Main ? 1f : 0.6f)) * pe * s.earthOpacity * breakup;
                            if (w <= 0f) continue;
                            int i = z * res + x;
                            float old;
                            if (!target.TryGetValue(i, out old) || w > old) target[i] = w;
                            if (x < minX) minX = x; if (x > maxX) maxX = x;
                            if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
                        }
                }
                if (target.Count == 0) continue;

                var undo = new List<Object> { data };
                undo.AddRange(data.alphamapTextures);
                Undo.RegisterCompleteObjectUndo(undo.ToArray(), "Dress Paths (ground)");
                int layer = EnsureLayer(data, s.pathEarthLayer);
                int w0 = maxX - minX + 1, h0 = maxZ - minZ + 1;
                float[,,] maps = data.GetAlphamaps(minX, minZ, w0, h0);
                int layers = maps.GetLength(2);
                foreach (var kv in target)
                {
                    int x = kv.Key % res - minX, z = kv.Key / res - minZ;
                    float e = maps[z, x, layer];
                    float ne = Mathf.Max(e, kv.Value);
                    if (ne <= e + 1e-4f) continue;
                    float rest = 1f - e, scale = rest > 1e-4f ? (1f - ne) / rest : 0f;
                    for (int l = 0; l < layers; l++) if (l != layer) maps[z, x, l] *= scale;
                    maps[z, x, layer] = ne;
                    texels++;
                }
                data.SetAlphamaps(minX, minZ, maps);
                details += ClearDetails(t, near, half);   // per-sample half-width for the narrower tiers
                EditorUtility.SetDirty(data);
                tiles++;
            }
            return string.Format("PathEarth painted on {0} tile(s), {1} texels raised, {2} grass/fern detail cells cleared on the trail",
                                 tiles, texels, details);
        }

        /// <summary>No detail grass / ferns growing through the stones: clears the detail cells within the path half-width.</summary>
        static int ClearDetails(Terrain t, List<PathSample> pts, float half)
        {
            TerrainData data = t.terrainData;
            int res = data.detailResolution;
            if (res <= 0 || data.detailPrototypes.Length == 0) return 0;
            Vector3 origin = t.transform.position, size = data.size;
            float cx = size.x / res, cz = size.z / res;
            var cells = new HashSet<int>();
            int minX = res, minZ = res, maxX = -1, maxZ = -1;
            foreach (PathSample p in pts)
            {
                bool game = p.tier == PathTier.GameTrail;
                if (game ? p.section == PathSection.Ford : p.section != PathSection.Forest && p.section != PathSection.Village) continue;
                // Game trails: only the trodden middle (grass brushes the sides).
                float r = p.tier == PathTier.Main ? half : game ? p.half * 0.6f : p.half;
                int x0 = Mathf.Max(0, Mathf.FloorToInt((p.position.x - r - origin.x) / cx));
                int x1 = Mathf.Min(res - 1, Mathf.FloorToInt((p.position.x + r - origin.x) / cx));
                int z0 = Mathf.Max(0, Mathf.FloorToInt((p.position.z - r - origin.z) / cz));
                int z1 = Mathf.Min(res - 1, Mathf.FloorToInt((p.position.z + r - origin.z) / cz));
                for (int z = z0; z <= z1; z++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float wx = origin.x + (x + 0.5f) * cx - p.position.x, wz = origin.z + (z + 0.5f) * cz - p.position.z;
                        if (wx * wx + wz * wz > r * r) continue;
                        cells.Add(z * res + x);
                        if (x < minX) minX = x; if (x > maxX) maxX = x;
                        if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
                    }
            }
            if (cells.Count == 0) return 0;
            int w = maxX - minX + 1, h = maxZ - minZ + 1, cleared = 0;
            for (int layer = 0; layer < data.detailPrototypes.Length; layer++)
            {
                int[,] map = data.GetDetailLayer(minX, minZ, w, h, layer);
                bool changed = false;
                foreach (int i in cells)
                {
                    int x = i % res - minX, z = i / res - minZ;
                    if (map[z, x] == 0) continue;
                    map[z, x] = 0; changed = true; cleared++;
                }
                if (changed) data.SetDetailLayer(minX, minZ, layer, map);
            }
            return cleared;
        }

        static int EnsureLayer(TerrainData data, TerrainLayer layer)
        {
            TerrainLayer[] layers = data.terrainLayers;
            for (int i = 0; i < layers.Length; i++) if (layers[i] == layer) return i;
            var list = new List<TerrainLayer>(layers) { layer };
            data.terrainLayers = list.ToArray();
            return list.Count - 1;
        }

        static float Fade(float d, float from, float to)
        {
            float t = 1f - Mathf.Clamp01((d - from) / Mathf.Max(0.001f, to - from));
            return t * t * (3f - 2f * t);
        }
    }
}
