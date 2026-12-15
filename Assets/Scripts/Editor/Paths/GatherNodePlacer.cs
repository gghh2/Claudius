using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Paths
{
    /// <summary>
    /// Tools/Claudius/World/Gather Nodes (Lot C1): writes the gather nodes as DATA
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
        const string Menu = "Tools/Claudius/World/Gather Nodes/";
        const string SetPath = "Assets/Resources/World/GatherNodes.asset";

        [MenuItem(Menu + "Place (from props)", priority = 10)]
        static void PlaceMenu() => Place(false);

        [MenuItem(Menu + "Report (dry run)", priority = 11)]
        static void ReportMenu() => Place(true);

        [MenuItem(Menu + "Clear", priority = 12)]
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

        [MenuItem(Menu + "Select Rules", priority = 30)]
        static void SelectRules() => Selection.activeObject = LoadOrCreateRules();

        [MenuItem(Menu + "Select Node Set", priority = 31)]
        static void SelectSet() => Selection.activeObject = LoadOrCreateSet();

        struct Candidate
        {
            public Vector3 prop;
            public GatherKind kind;
            public float chance;
        }

        public static void Place(bool dryRun)
        {
            GatherNodeRules rules = LoadOrCreateRules();
            var candidates = new List<Candidate>();
            int props = 0, trees = 0;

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
                    if (!kinds.TryGetValue(inst.prefab, out GatherNodeRules.Rule rule)) continue;
                    candidates.Add(new Candidate { prop = inst.position, kind = rule.kind, chance = rule.chance });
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
                        candidates.Add(new Candidate { prop = pos, kind = rule.kind, chance = rule.TerrainChance(rules.terrainTreeFactor) });
                    }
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

                float angle = (float)(rnd.NextDouble() * Mathf.PI * 2.0);
                float dist = Mathf.Lerp(rules.offsetFromProp.x, rules.offsetFromProp.y, (float)rnd.NextDouble());
                Vector3 pos = c.prop + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * dist;
                if (!GroundSnap.TryTerrainHeight(pos, out float y)) continue;
                pos.y = y;
                if (!NPCMovement.IsDryPoint(pos)) continue;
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
            sb.Append($"[Gather] {(dryRun ? "(essai) " : "")}{nodes.Count} points de collecte ({candidates.Count} candidats sur {props} props et {trees} arbres ; {nearHamlet} près des hameaux) :");
            for (int k = 0; k < perKind.Length; k++) sb.Append($" {(GatherKind)k} {perKind[k]}");
            if (dryRun) { Debug.Log(sb.ToString()); return; }

            GatherNodeSet target = LoadOrCreateSet();
            Undo.RecordObject(target, "Place Gather Nodes");
            target.nodes = nodes;
            EditorUtility.SetDirty(target);
            AssetDatabase.SaveAssets();
            Debug.Log(sb.Append(" → ").Append(SetPath).ToString());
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
