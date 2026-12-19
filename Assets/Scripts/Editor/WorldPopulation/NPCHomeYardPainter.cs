using System.Collections.Generic;
using Claudius.EditorTools.Paths;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// Trampled-earth yards around the settler houses and hamlet fires (BUG-20261213-225405).
    /// NPC Homes Place clears the grass details on each pad, which bared the terrain's
    /// bright base grass layer as a flat light-green disc. This paints the PathEarth layer
    /// (packed dark earth + litter, the one of the forest paths) over the cleared disc,
    /// with a noisy border that runs out under the surrounding grass, as in concept C01.
    /// Idempotent (earth weight raised to its target, never accumulated). No Undo
    /// (terrain-wide edit); the TerrainData assets are saved, never the scene.
    /// </summary>
    public static class NPCHomeYardPainter
    {
        const string SettingsPath = "Assets/Settings/Paths/PathDressingSettings.asset";
        const float NoiseScale = 0.4f;
        const float FireYard = 6.5f;     // beaten-earth square around a hamlet fire (m, C01)
        const float Border = 3.5f;       // noisy fade beyond the cleared disc (m)
        const float Opacity = 0.92f;     // a little of the ground below shows through

        [MenuItem("Tools/Claudius/World/Hameaux/Maisons PNJ - peindre les cours", priority = 103)]
        public static void Paint()
        {
            var s = AssetDatabase.LoadAssetAtPath<PathDressingSettings>(SettingsPath);
            if (s == null || s.pathEarthLayer == null) { Debug.LogError("[Homes] No PathEarth layer (run Build Path Assets)."); return; }

            // (centre, radius of the grass-cleared disc)
            var yards = new List<Vector4>();
            foreach (NPCHome h in Object.FindObjectsByType<NPCHome>(FindObjectsSortMode.None))
                yards.Add(new Vector4(h.transform.position.x, 0f, h.transform.position.z, ClearedRadius(h.gameObject)));
            foreach (NPCHamlet hm in Object.FindObjectsByType<NPCHamlet>(FindObjectsSortMode.None))
                if (hm.Campfire != null)
                    yards.Add(new Vector4(hm.Campfire.transform.position.x, 0f, hm.Campfire.transform.position.z, FireYard));
            if (yards.Count == 0) { Debug.LogWarning("[Homes] No NPCHome in the scene."); return; }

            int texels = 0, tiles = 0;
            foreach (Terrain t in Terrain.activeTerrains)
            {
                TerrainData data = t.terrainData;
                Vector3 origin = t.transform.position, size = data.size;
                int res = data.alphamapResolution;
                float cx = size.x / (res - 1), cz = size.z / (res - 1);
                int layer = -1;
                bool touched = false;
                foreach (Vector4 y in yards)
                {
                    float outer = y.w + Border;
                    int x0 = Mathf.Max(0, Mathf.FloorToInt((y.x - outer - origin.x) / cx));
                    int x1 = Mathf.Min(res - 1, Mathf.CeilToInt((y.x + outer - origin.x) / cx));
                    int z0 = Mathf.Max(0, Mathf.FloorToInt((y.z - outer - origin.z) / cz));
                    int z1 = Mathf.Min(res - 1, Mathf.CeilToInt((y.z + outer - origin.z) / cz));
                    if (x0 > x1 || z0 > z1) continue;
                    if (layer < 0) layer = EnsureLayer(data, s.pathEarthLayer);

                    int w = x1 - x0 + 1, h = z1 - z0 + 1;
                    float[,,] maps = data.GetAlphamaps(x0, z0, w, h);
                    int layers = maps.GetLength(2);
                    bool changed = false;
                    for (int z = 0; z < h; z++)
                        for (int x = 0; x < w; x++)
                        {
                            float wx = origin.x + (x0 + x) * cx, wz = origin.z + (z0 + z) * cz;
                            float d = Vector2.Distance(new Vector2(wx, wz), new Vector2(y.x, y.z));
                            float noise = (Mathf.PerlinNoise(wx * NoiseScale + 41.7f, wz * NoiseScale + 13.3f) * 2f - 1f) * Border * 0.6f;
                            float target = Fade(d + noise, y.w * 0.6f, y.w + Border) * Opacity;
                            float cur = maps[z, x, layer];
                            if (target <= cur + 0.001f) continue;
                            // Raise the earth to the target, scale the other layers down to keep the sum at 1.
                            float others = 1f - cur;
                            float k = others > 1e-4f ? (1f - target) / others : 0f;
                            for (int l = 0; l < layers; l++) if (l != layer) maps[z, x, l] *= k;
                            maps[z, x, layer] = target;
                            changed = true; texels++;
                        }
                    if (changed) { data.SetAlphamaps(x0, z0, maps); touched = true; }
                }
                if (touched) { EditorUtility.SetDirty(data); tiles++; }
            }
            AssetDatabase.SaveAssets();
            Debug.LogFormat("[Homes] Yards painted: {0} yards, {1} texels on {2} tile(s).", yards.Count, texels, tiles);
        }

        // ------------------------------------------------------------------ trodden ground (C01)
        const float FireBare = 5f;         // bare-earth disc around a hamlet fire (m)
        const float FireBareFade = 2f;     // soft edge beyond it
        const float TrailHalf = 0.8f;      // door -> fire trail half-width
        const float TrailFade = 1.2f;
        const float TrailMax = 35f;        // longer door-fire distances: no trail (spread hamlets)

        struct Trodden { public Vector2 a, b; public float core, fade; }

        /// <summary>
        /// C01 trodden ground: removes the terrain details (grass, ferns) and the terrain trees (fern trees,
        /// bushes) in a bare disc around each hamlet fire and along a trail from each house door to its fire,
        /// with a noisy soft edge (details thinned, trees removed with a probability), and paints PathEarth
        /// on the trails. Idempotent. No Undo (terrain-wide); TerrainData assets saved, never the scene.
        /// Re-run after any vegetation regeneration.
        /// </summary>
        [MenuItem("Tools/Claudius/World/Hameaux/Habillage - effacer le sol piétiné", priority = 122)]
        public static void ClearTrodden()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[Homes] Not in Play mode."); return; }
            var s = AssetDatabase.LoadAssetAtPath<PathDressingSettings>(SettingsPath);
            var shapes = new List<Trodden>();
            foreach (NPCHamlet hm in Object.FindObjectsByType<NPCHamlet>(FindObjectsSortMode.None))
            {
                if (hm.Campfire == null) continue;
                Vector3 f = hm.Campfire.transform.position;
                var fire = new Vector2(f.x, f.z);
                shapes.Add(new Trodden { a = fire, b = fire, core = FireBare, fade = FireBareFade });
                foreach (NPCHome h in hm.Homes)
                {
                    if (h == null) continue;
                    var door = new Vector2(h.Door.x, h.Door.z);
                    if (Vector2.Distance(door, fire) > TrailMax) continue;
                    shapes.Add(new Trodden { a = door, b = fire, core = TrailHalf, fade = TrailFade });
                }
            }
            if (shapes.Count == 0) { Debug.LogWarning("[Homes] No hamlet fire in the scene."); return; }

            int trees = 0, cells = 0, texels = 0;
            foreach (Terrain t in Terrain.activeTerrains)
            {
                TerrainData data = t.terrainData;
                Vector3 origin = t.transform.position, size = data.size;
                var tile = new Rect(origin.x, origin.z, size.x, size.z);
                var local = new List<Trodden>();
                foreach (Trodden sh in shapes) if (Bounds(sh).Overlaps(tile)) local.Add(sh);
                if (local.Count == 0) continue;
                bool touched = false;

                // terrain trees: removed with probability = bareness
                TreeInstance[] all = data.treeInstances;
                var kept = new List<TreeInstance>(all.Length);
                foreach (TreeInstance tree in all)
                {
                    float x = origin.x + tree.position.x * size.x, z = origin.z + tree.position.z * size.z;
                    if (Hash01(x, z) < Bareness(local, x, z)) trees++;
                    else kept.Add(tree);
                }
                if (kept.Count != all.Length) { data.SetTreeInstances(kept.ToArray(), false); touched = true; }

                // details: density scaled by (1 - bareness), dithered
                int res = data.detailResolution;
                foreach (Trodden sh in local)
                {
                    if (res <= 0 || !TerrainEditing.Patch(t, Bounds(sh), res, res, out RectInt patch)) continue;
                    for (int layer = 0; layer < data.detailPrototypes.Length; layer++)
                    {
                        int[,] map = data.GetDetailLayer(patch.x, patch.y, patch.width, patch.height, layer);
                        bool changed = false;
                        for (int z = 0; z < patch.height; z++)
                            for (int x = 0; x < patch.width; x++)
                            {
                                if (map[z, x] == 0) continue;
                                float wx = origin.x + (patch.x + x + 0.5f) / res * size.x;
                                float wz = origin.z + (patch.y + z + 0.5f) / res * size.z;
                                float bare = Bareness(local, wx, wz);
                                if (bare <= 0f) continue;
                                int n = Mathf.FloorToInt(map[z, x] * (1f - bare) + Hash01(wx + 7.1f, wz - 3.3f));
                                if (n >= map[z, x]) continue;
                                map[z, x] = n; changed = true; cells++;
                            }
                        if (changed) { data.SetDetailLayer(patch.x, patch.y, layer, map); touched = true; }
                    }
                }

                // PathEarth on the trails (the fire disc is already a painted yard)
                if (s != null && s.pathEarthLayer != null)
                {
                    int ares = data.alphamapResolution;
                    float cx = size.x / (ares - 1), cz = size.z / (ares - 1);
                    foreach (Trodden sh in local)
                    {
                        if (sh.a == sh.b) continue;
                        Rect r = Bounds(sh);
                        int x0 = Mathf.Max(0, Mathf.FloorToInt((r.xMin - origin.x) / cx)), x1 = Mathf.Min(ares - 1, Mathf.CeilToInt((r.xMax - origin.x) / cx));
                        int z0 = Mathf.Max(0, Mathf.FloorToInt((r.yMin - origin.z) / cz)), z1 = Mathf.Min(ares - 1, Mathf.CeilToInt((r.yMax - origin.z) / cz));
                        if (x0 > x1 || z0 > z1) continue;
                        int layer = EnsureLayer(data, s.pathEarthLayer);
                        int w = x1 - x0 + 1, h = z1 - z0 + 1;
                        float[,,] maps = data.GetAlphamaps(x0, z0, w, h);
                        int layers = maps.GetLength(2);
                        bool changed = false;
                        for (int z = 0; z < h; z++)
                            for (int x = 0; x < w; x++)
                            {
                                float wx = origin.x + (x0 + x) * cx, wz = origin.z + (z0 + z) * cz;
                                float target = Bare(sh, wx, wz) * Opacity;
                                float cur = maps[z, x, layer];
                                if (target <= cur + 0.001f) continue;
                                float others = 1f - cur;
                                float k = others > 1e-4f ? (1f - target) / others : 0f;
                                for (int l = 0; l < layers; l++) if (l != layer) maps[z, x, l] *= k;
                                maps[z, x, layer] = target;
                                changed = true; texels++;
                            }
                        if (changed) { data.SetAlphamaps(x0, z0, maps); touched = true; }
                    }
                }
                if (touched) EditorUtility.SetDirty(data);
            }
            AssetDatabase.SaveAssets();
            Debug.LogFormat("[Homes] Trodden ground: {0} shapes, {1} terrain trees removed, {2} detail cells thinned, {3} earth texels.",
                            shapes.Count, trees, cells, texels);
        }

        static Rect Bounds(Trodden sh)
        {
            float r = sh.core + sh.fade + 1f;
            return Rect.MinMaxRect(Mathf.Min(sh.a.x, sh.b.x) - r, Mathf.Min(sh.a.y, sh.b.y) - r,
                                   Mathf.Max(sh.a.x, sh.b.x) + r, Mathf.Max(sh.a.y, sh.b.y) + r);
        }

        static float Bareness(List<Trodden> shapes, float x, float z)
        {
            float best = 0f;
            foreach (Trodden sh in shapes) best = Mathf.Max(best, Bare(sh, x, z));
            return best;
        }

        // 1 inside the core, smooth fall-off over 'fade', noisy edge (+-0.6 m)
        static float Bare(Trodden sh, float x, float z)
        {
            var p = new Vector2(x, z);
            Vector2 ab = sh.b - sh.a;
            float u = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p - sh.a, ab) / ab.sqrMagnitude) : 0f;
            float d = Vector2.Distance(p, sh.a + ab * u);
            if (d > sh.core + sh.fade + 0.6f) return 0f;
            float noise = (Mathf.PerlinNoise(x * 0.5f + 91.3f, z * 0.5f + 27.9f) * 2f - 1f) * 0.6f;
            return Fade(d + noise, sh.core, sh.core + sh.fade);
        }

        static float Hash01(float x, float z)
        {
            float h = Mathf.Sin(x * 12.9898f + z * 78.233f) * 43758.5453f;
            return h - Mathf.Floor(h);
        }

        /// <summary>Yard radius: the whole mesh reach + 2 m (wider than the grass-cleared pad).</summary>
        static float ClearedRadius(GameObject house)
        {
            float r = 0f;
            Matrix4x4 toRoot = house.transform.worldToLocalMatrix;
            foreach (MeshFilter mf in house.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                Bounds b = mf.sharedMesh.bounds;
                Matrix4x4 m = toRoot * mf.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 q = m.MultiplyPoint3x4(corner);
                    r = Mathf.Max(r, new Vector2(q.x, q.z).magnitude);
                }
            }
            return (r > 0f ? r : 3.5f) + 2f;   // whole footprint + 2 m (light-green rims showed at 0.85 x + 1)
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
