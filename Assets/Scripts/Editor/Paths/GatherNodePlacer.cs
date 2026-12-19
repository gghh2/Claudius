using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Paths
{
    /// <summary>
    /// Tools/Claudius/World/Monde/Points de cueillette (Lot C1): writes the gather nodes as DATA
    /// (<see cref="GatherNodeSet"/>, Assets/Resources/World/GatherNodes.asset), next to existing props
    /// of the open scene, no scene object:
    ///   - the instances of every <see cref="PathPropRenderer"/> set (path dressing, vignettes, hamlet
    ///     dressing), matched by prefab name against <see cref="GatherNodeRules"/>;
    ///   - optionally the terrain trees (a small factor), for a few nodes off the paths;
    ///   - chance × <see cref="GatherNodeRules.hamletBonus"/> near a hamlet; same-kind spacing; a cap.
    /// The node stands on the terrain, beside its prop. Ids are stable (<see cref="GatherNodeSet.StableId"/>):
    /// re-running keeps the save state of the nodes that did not move. The set's visuals are kept.
    /// Run AFTER the path dressing and the hamlet dressing (it reads their data).
    /// </summary>
    public static class GatherNodePlacer
    {
        const string Menu = "Tools/Claudius/World/Monde/Points de cueillette/";
        const string SetPath = "Assets/Resources/World/GatherNodes.asset";

        [MenuItem(Menu + "Placer (depuis les props)", priority = 56)]
        static void PlaceMenu() => Place(false);

        [MenuItem(Menu + "Rapport (essai à blanc)", priority = 57)]
        static void ReportMenu() => Place(true);

        [MenuItem(Menu + "Retirer", priority = 58)]
        static void Clear()
        {
            GatherNodeSet set = AssetDatabase.LoadAssetAtPath<GatherNodeSet>(SetPath);
            if (set == null) { Debug.Log("[Gather] Aucun set à vider."); return; }
            Undo.RecordObject(set, "Clear Gather Nodes");
            set.nodes.Clear();
            EditorUtility.SetDirty(set);
            AssetDatabase.SaveAssets();
            Debug.Log("[Gather] Points de collecte vidés.");
        }

        [MenuItem(Menu + "Sélectionner les règles", priority = 70)]
        static void SelectRules() => Selection.activeObject = LoadOrCreateRules();

        [MenuItem(Menu + "Sélectionner le jeu de points", priority = 71)]
        static void SelectSet() => Selection.activeObject = LoadOrCreateSet();

        struct Candidate
        {
            public Vector3 prop;
            public GatherKind kind;
            public float chance;
            public float propRadius;   // low footprint of the source prop (m): the node goes just outside it
        }

        public static void Place(bool dryRun)
        {
            GatherNodeRules rules = LoadOrCreateRules();
            var candidates = new List<Candidate>();
            int props = 0, trees = 0, blocked = 0;
            footprintCache.Clear();
            var obstacles = new Dictionary<long, List<Vector4>>();   // xyz = centre, w = radius

            // Path, vignette and hamlet dressing (data).
            foreach (PathPropRenderer r in Object.FindObjectsByType<PathPropRenderer>(FindObjectsSortMode.None))
            {
                PathPropSet set = r != null ? r.set : null;
                if (set == null) continue;
                var kinds = new Dictionary<int, GatherNodeRules.Rule>();
                for (int p = 0; p < set.prefabs.Count; p++)
                {
                    GatherNodeRules.Rule rule = set.prefabs[p] != null ? Match(rules, set.prefabs[p].name) : null;
                    if (rule != null) kinds[p] = rule;
                }
                for (int i = 0; i < set.InstanceCount; i++)
                {
                    PathPropSet.Instance inst = set.Get(i);
                    props++;
                    GameObject prefab = inst.prefab < set.prefabs.Count ? set.prefabs[inst.prefab] : null;
                    float radius = prefab != null
                        ? Footprint(prefab, rules.footprintHeight / Mathf.Max(inst.scale.y, 0.05f)) * Mathf.Max(Mathf.Abs(inst.scale.x), Mathf.Abs(inst.scale.z))
                        : 0f;
                    if (inst.Solid && radius > 0.05f) AddObstacle(obstacles, inst.position, radius);
                    if (!kinds.TryGetValue(inst.prefab, out GatherNodeRules.Rule rule)) continue;
                    candidates.Add(new Candidate { prop = inst.position, kind = rule.kind, chance = rule.chance, propRadius = radius });
                }
            }

            var hamlets = new List<Vector3>();
            foreach (NPCHamlet h in Object.FindObjectsByType<NPCHamlet>(FindObjectsSortMode.None)) hamlets.Add(h.transform.position);

            // Terrain trees (few, near the trails): resin, branches.
            bool anyTerrain = rules.terrainTreeFactor > 0f;
            foreach (GatherNodeRules.Rule r in rules.rules) anyTerrain |= r.terrainChance > 0f;
            if (anyTerrain)
            {
                HashSet<long> nearCells = NearTrailCells(hamlets, rules.terrainTreeMaxDistance);
                Dictionary<long, List<Vector3>> trailProps = rules.resinMaxTrailDistance > 0f ? TrailPropGrid(rules.resinMaxTrailDistance) : null;
                foreach (Terrain t in Terrain.activeTerrains)
                {
                    TerrainData d = t != null ? t.terrainData : null;
                    if (d == null) continue;
                    TreePrototype[] protos = d.treePrototypes;
                    var protoRule = new GatherNodeRules.Rule[protos.Length];
                    for (int p = 0; p < protos.Length; p++)
                        protoRule[p] = protos[p].prefab != null ? Match(rules, protos[p].prefab.name) : null;
                    Vector3 o = t.GetPosition(), size = d.size;
                    foreach (TreeInstance ti in d.treeInstances)
                    {
                        trees++;
                        GatherNodeRules.Rule rule = ti.prototypeIndex < protoRule.Length ? protoRule[ti.prototypeIndex] : null;
                        if (rule == null || rule.TerrainChance(rules.terrainTreeFactor) <= 0f) continue;
                        Vector3 pos = o + Vector3.Scale(ti.position, size);
                        if (nearCells != null && !nearCells.Contains(Cell(pos, rules.terrainTreeMaxDistance))) continue;
                        float chance = rule.TerrainChance(rules.terrainTreeFactor);
                        if (rule.kind == GatherKind.Resin && trailProps != null)
                        {
                            if (!WithinGrid(trailProps, pos, rules.resinMaxTrailDistance)) continue;
                            chance = Mathf.Min(1f, chance * rules.resinTrailBoost);
                        }
                        GameObject prefab = ti.prototypeIndex < protos.Length ? protos[ti.prototypeIndex].prefab : null;
                        float radius = prefab != null ? Footprint(prefab, rules.footprintHeight / Mathf.Max(ti.heightScale, 0.05f)) * ti.widthScale : 0f;
                        candidates.Add(new Candidate { prop = pos, kind = rule.kind, chance = chance, propRadius = radius });
                    }
                }
            }

            // Footprints of every terrain tree (trunks, buttresses, bushes, rocks): a node must stay visible.
            foreach (Terrain t in Terrain.activeTerrains)
            {
                TerrainData d = t != null ? t.terrainData : null;
                if (d == null) continue;
                TreePrototype[] protos = d.treePrototypes;
                var baseRadius = new float[protos.Length];
                for (int p = 0; p < protos.Length; p++)
                    baseRadius[p] = protos[p].prefab != null ? Footprint(protos[p].prefab, rules.footprintHeight) : 0f;
                Vector3 o = t.GetPosition(), size = d.size;
                foreach (TreeInstance ti in d.treeInstances)
                {
                    if (ti.prototypeIndex < 0 || ti.prototypeIndex >= baseRadius.Length) continue;
                    float r = baseRadius[ti.prototypeIndex] * ti.widthScale;
                    if (r > 0.05f) AddObstacle(obstacles, o + Vector3.Scale(ti.position, size), r);
                }
            }

            // Draw, space, snap. Shuffled first (seeded) so the cap trims every kind and place evenly,
            // not the last sources read (the terrain trees).
            var rnd = new System.Random(rules.seed);
            for (int i = candidates.Count - 1; i > 0; i--)
            {
                int j = rnd.Next(i + 1);
                Candidate tmp = candidates[i];
                candidates[i] = candidates[j];
                candidates[j] = tmp;
            }
            var nodes = new List<GatherNodeSet.Node>();
            var ids = new HashSet<uint>();
            var grid = new Dictionary<long, List<Vector3>>[MaterialCatalog.GatherKindCount];
            for (int k = 0; k < grid.Length; k++) grid[k] = new Dictionary<long, List<Vector3>>();
            var perKind = new int[MaterialCatalog.GatherKindCount];
            int nearHamlet = 0;

            foreach (Candidate c in candidates)
            {
                if (nodes.Count >= rules.maxNodes) break;
                bool near = NearAny(hamlets, c.prop, rules.hamletRadius);
                float chance = c.chance * (near ? rules.hamletBonus : 1f);
                if (rnd.NextDouble() >= chance) continue;

                // Beside the prop, just outside its low footprint, clear of any other footprint or collider.
                Vector3 pos = default(Vector3);
                bool found = false;
                for (int attempt = 0; attempt < Mathf.Max(1, rules.placementTries) && !found; attempt++)
                {
                    float angle = (float)(rnd.NextDouble() * Mathf.PI * 2.0);
                    float dist = c.propRadius + rules.clearance + Mathf.Lerp(rules.offsetFromProp.x, rules.offsetFromProp.y, (float)rnd.NextDouble());
                    pos = c.prop + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * dist;
                    if (!GroundSnap.TryTerrainHeight(pos, out float y)) continue;
                    pos.y = y;
                    if (!NPCMovement.IsDryPoint(pos)) continue;
                    if (InsideObstacle(obstacles, pos, rules.clearance) || HitsCollider(pos)) { blocked++; continue; }
                    found = true;
                }
                if (!found) continue;
                if (TooClose(grid[(int)c.kind], pos, rules.minSpacing)) continue;

                uint id = GatherNodeSet.StableId(c.kind, pos);
                for (int tries = 0; ids.Contains(id) && tries < 8; tries++)
                {
                    pos.x += 0.25f;   // rare collision: nudge one rounding step
                    id = GatherNodeSet.StableId(c.kind, pos);
                }
                if (ids.Contains(id)) continue;
                ids.Add(id);

                nodes.Add(new GatherNodeSet.Node { id = id, kind = c.kind, position = pos, yaw = (float)(rnd.NextDouble() * 360.0) });
                AddToGrid(grid[(int)c.kind], pos, rules.minSpacing);
                perKind[(int)c.kind]++;
                if (near) nearHamlet++;
            }

            var sb = new StringBuilder();
            sb.Append($"[Gather] {(dryRun ? "(essai) " : "")}{nodes.Count} points de collecte ({candidates.Count} candidats sur {props} props et {trees} arbres ; {nearHamlet} près des hameaux ; {blocked} essais écartés sous un arbre, un rocher ou un collider) :");
            for (int k = 0; k < perKind.Length; k++) sb.Append($" {(GatherKind)k} {perKind[k]}");
            if (dryRun) { Debug.Log(sb.ToString()); return; }

            GatherNodeSet target = LoadOrCreateSet();
            Undo.RecordObject(target, "Place Gather Nodes");
            target.nodes = nodes;
            EditorUtility.SetDirty(target);
            AssetDatabase.SaveAssets();
            Debug.Log(sb.Append(" → ").Append(SetPath).ToString());
        }

        // ───── Clearance ─────

        const float ObstacleCell = 4f;
        const float MaxObstacleRadius = 8f;
        static readonly Dictionary<(GameObject, float), float> footprintCache = new Dictionary<(GameObject, float), float>();

        /// <summary>
        /// Horizontal radius (prefab space, from the pivot) of the prefab's geometry below <paramref name="height"/>:
        /// trunk and buttresses of a tree, a bush's low leaves, a rock. The canopy does not count.
        /// LOD0 only when there is a LODGroup.
        /// </summary>
        static float Footprint(GameObject prefab, float height)
        {
            var key = (prefab, Mathf.Round(height * 10f) / 10f);
            if (footprintCache.TryGetValue(key, out float cached)) return cached;
            float best = 0f;
            Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix;
            HashSet<Renderer> lod0 = null;
            LODGroup group = prefab.GetComponentInChildren<LODGroup>(true);
            if (group != null && group.lodCount > 0) lod0 = new HashSet<Renderer>(group.GetLODs()[0].renderers);
            foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh mesh = mf.sharedMesh;
                if (mesh == null) continue;
                Renderer r = mf.GetComponent<Renderer>();
                if (r == null || (lod0 != null && !lod0.Contains(r))) continue;
                Matrix4x4 m = toRoot * mf.transform.localToWorldMatrix;
                Vector3[] vertices = mesh.vertices;
                for (int i = 0; i < vertices.Length; i++)
                {
                    Vector3 v = m.MultiplyPoint3x4(vertices[i]);
                    if (v.y > height) continue;
                    float d = v.x * v.x + v.z * v.z;
                    if (d > best) best = d;
                }
            }
            float radius = Mathf.Min(Mathf.Sqrt(best), MaxObstacleRadius);
            footprintCache[key] = radius;
            return radius;
        }

        static void AddObstacle(Dictionary<long, List<Vector4>> grid, Vector3 p, float radius)
        {
            radius = Mathf.Min(radius, MaxObstacleRadius);
            int x0 = Mathf.FloorToInt((p.x - radius) / ObstacleCell), x1 = Mathf.FloorToInt((p.x + radius) / ObstacleCell);
            int z0 = Mathf.FloorToInt((p.z - radius) / ObstacleCell), z1 = Mathf.FloorToInt((p.z + radius) / ObstacleCell);
            for (int x = x0; x <= x1; x++)
                for (int z = z0; z <= z1; z++)
                {
                    long key = ((long)x << 32) ^ (uint)z;
                    if (!grid.TryGetValue(key, out List<Vector4> list)) grid[key] = list = new List<Vector4>(2);
                    list.Add(new Vector4(p.x, p.y, p.z, radius));
                }
        }

        static bool InsideObstacle(Dictionary<long, List<Vector4>> grid, Vector3 p, float margin)
        {
            long key = Cell(p, ObstacleCell);
            if (!grid.TryGetValue(key, out List<Vector4> list)) return false;
            foreach (Vector4 o in list)
            {
                float dx = p.x - o.x, dz = p.z - o.z, r = o.w + margin;
                if (dx * dx + dz * dz < r * r) return true;
            }
            return false;
        }

        /// <summary>A scene collider (building, prop, fence…) around the kneeling gatherer, terrain excepted.</summary>
        static bool HitsCollider(Vector3 p)
        {
            foreach (Collider c in Physics.OverlapCapsule(p + Vector3.up * 0.35f, p + Vector3.up * 1.2f, 0.3f, ~0, QueryTriggerInteraction.Ignore))
                if (!(c is TerrainCollider)) return true;
            return false;
        }

        /// <summary>Path, vignette and hamlet props on a grid of <paramref name="size"/> m cells.</summary>
        static Dictionary<long, List<Vector3>> TrailPropGrid(float size)
        {
            var grid = new Dictionary<long, List<Vector3>>();
            foreach (PathPropRenderer r in Object.FindObjectsByType<PathPropRenderer>(FindObjectsSortMode.None))
            {
                PathPropSet set = r != null ? r.set : null;
                if (set == null) continue;
                for (int i = 0; i < set.InstanceCount; i++) AddToGrid(grid, set.Get(i).position, size);
            }
            return grid;
        }

        static bool WithinGrid(Dictionary<long, List<Vector3>> grid, Vector3 p, float distance)
        {
            float sq = distance * distance;
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (!grid.TryGetValue(Cell(p, distance, dx, dz), out List<Vector3> list)) continue;
                    foreach (Vector3 q in list)
                    {
                        float x = q.x - p.x, z = q.z - p.z;
                        if (x * x + z * z <= sq) return true;
                    }
                }
            return false;
        }

        static GatherNodeRules.Rule Match(GatherNodeRules rules, string prefabName)
        {
            string n = prefabName.ToLowerInvariant();
            foreach (GatherNodeRules.Rule r in rules.rules)
                foreach (string w in r.words)
                    if (!string.IsNullOrEmpty(w) && n.Contains(w.ToLowerInvariant())) return r;
            return null;
        }

        /// <summary>
        /// Cells (size <paramref name="distance"/>) within about <paramref name="distance"/> of a prop of the
        /// PathPropRenderer sets (trails, vignettes, hamlet dressing) or of a hamlet. Null: no limit.
        /// </summary>
        static HashSet<long> NearTrailCells(List<Vector3> hamlets, float distance)
        {
            if (distance <= 0f) return null;
            var seeds = new HashSet<long>();
            foreach (PathPropRenderer r in Object.FindObjectsByType<PathPropRenderer>(FindObjectsSortMode.None))
            {
                PathPropSet set = r != null ? r.set : null;
                if (set == null) continue;
                for (int i = 0; i < set.InstanceCount; i++) seeds.Add(Cell(set.Get(i).position, distance));
            }
            foreach (Vector3 h in hamlets) seeds.Add(Cell(h, distance));
            var cells = new HashSet<long>();
            foreach (long key in seeds)
            {
                int x = (int)(key >> 32), z = (int)(uint)key;
                for (int dx = -1; dx <= 1; dx++)
                    for (int dz = -1; dz <= 1; dz++)
                        cells.Add(((long)(x + dx) << 32) ^ (uint)(z + dz));
            }
            return cells;
        }

        static bool NearAny(List<Vector3> points, Vector3 p, float radius)
        {
            float sq = radius * radius;
            foreach (Vector3 q in points)
            {
                Vector3 d = q - p;
                d.y = 0f;
                if (d.sqrMagnitude <= sq) return true;
            }
            return false;
        }

        static long Cell(Vector3 p, float size, int dx = 0, int dz = 0)
        {
            int x = Mathf.FloorToInt(p.x / size) + dx, z = Mathf.FloorToInt(p.z / size) + dz;
            return ((long)x << 32) ^ (uint)z;
        }

        static bool TooClose(Dictionary<long, List<Vector3>> grid, Vector3 p, float spacing)
        {
            if (spacing <= 0f) return false;
            float sq = spacing * spacing;
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (!grid.TryGetValue(Cell(p, spacing, dx, dz), out List<Vector3> list)) continue;
                    foreach (Vector3 q in list)
                    {
                        Vector3 d = q - p;
                        d.y = 0f;
                        if (d.sqrMagnitude < sq) return true;
                    }
                }
            return false;
        }

        static void AddToGrid(Dictionary<long, List<Vector3>> grid, Vector3 p, float spacing)
        {
            if (spacing <= 0f) return;
            long key = Cell(p, spacing);
            if (!grid.TryGetValue(key, out List<Vector3> list)) grid[key] = list = new List<Vector3>();
            list.Add(p);
        }

        static GatherNodeRules LoadOrCreateRules()
        {
            var rules = AssetDatabase.LoadAssetAtPath<GatherNodeRules>(GatherNodeRules.AssetPath);
            if (rules != null) return rules;
            rules = ScriptableObject.CreateInstance<GatherNodeRules>();
            EnsureFolder("Assets/Settings/Paths");
            AssetDatabase.CreateAsset(rules, GatherNodeRules.AssetPath);
            AssetDatabase.SaveAssets();
            Debug.Log("[Gather] Règles créées avec les valeurs par défaut : " + GatherNodeRules.AssetPath);
            return rules;
        }

        static GatherNodeSet LoadOrCreateSet()
        {
            var set = AssetDatabase.LoadAssetAtPath<GatherNodeSet>(SetPath);
            if (set != null) return set;
            set = ScriptableObject.CreateInstance<GatherNodeSet>();
            EnsureFolder("Assets/Resources/World");
            AssetDatabase.CreateAsset(set, SetPath);
            AssetDatabase.SaveAssets();
            return set;
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
        }
    }
}
