using System.Collections.Generic;
using System.Linq;
using System.Text;
using Claudius.EditorTools.WorldPopulation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Claudius.EditorTools.Ruins
{
    /// <summary>
    /// Wild ruins (user decision of 2026-12-18): a few uninhabited ruins in the jungle, goals for EXPLORE quests
    /// (QuestTokenDetector refuses lived-in places and places within 80 m of the giver) and TREASURE digs.
    ///
    /// Site search (TerrainData read only, never written): a 12 m grid over the terrains; a site is kept when its centre is
    /// dry (3 m above the water), below 160 m, 180-650 m from any settlement (hamlet, home, inhabited zone), 150 m from any
    /// other zone, 25-220 m from a trail (off the trail, not lost), nearly flat (≤ 3 m of relief and ≤ 18° within 11 m),
    /// with no water within 22 m, no solid object within 11 m, at most 4 big terrain trees within 10 m, and a walkable way
    /// (no step over 38°) to the nearest trail. Best score first (relief, trees, distance to the hamlets ~350 m and to the
    /// trail ~70 m), 280 m between two sites: <see cref="SiteCount"/> sites.
    /// Each site: a small ruin of the « Columns ancient ruins » pack at the human scale of the rescaled ruins (×0.6:
    /// columns 3.4 m, slabs 1.6 m), one of five layouts (colonnade, enclosure, altar, terrace, standing stones), some
    /// jungle plants and rubble; pieces avoid the terrain trees. A QuestZone (type Ruins, abandoned: nobody lives there,
    /// treated as a wild place; major place; Item / Marker / InteractableObject), a discovery trigger and the mini-map
    /// marker. Missing prefabs are skipped (reported).
    /// Root: World3D/WildRuins. « placer » removes the previous root first (re-runnable, same result: fixed seed).
    /// Simulation: the plan and the rejections, nothing changed. Game.unity saved and copied to
    /// Library/ClaudiusDev/SceneBackups before any change, saved after.
    /// </summary>
    public static class WildRuinsMenu
    {
        const string RootName = "WildRuins";
        const int SiteCount = 5;
        const int Seed = 18122026;
        const float PieceScale = 0.6f;   // same as the rescaled pack in the hamlets (RuinScaleMenu)

        // Search.
        const float GridStep = 12f, EdgeMargin = 80f;
        const float MinFromSettlement = 180f, MaxFromSettlement = 900f, PreferredFromSettlement = 350f;
        const float MinFromOtherZone = 150f, MinBetweenSites = 220f;
        const float MinFromPath = 25f, MaxFromPath = 350f, PreferredFromPath = 70f;
        const float CoreRadius = 11f, MaxRelief = 4.5f, MaxSlope = 22f, DryAbove = 3f, DryRingRadius = 22f, MaxAltitude = 220f;
        const float AccessMaxSlope = 38f, AccessStep = 4f;
        const int MaxBigTrees = 4;
        const float TreeCountRadius = 10f, PieceTreeClear = 1.0f;

        // Zone.
        const float ZoneTrigger = 20f, ZoneSpawnRadius = 8f;

        const string Pack = "Assets/AssetsStore/Columns ancient  ruins/Prefab/";
        const string Jungle = "Assets/Prefabs/Vegetation/Jungle/";
        const string Nature = "Assets/Prefabs/Props/Nature/";

        enum Layout { Colonnade, Enclosure, Altar, Terrace, Circle }

        class SiteName
        {
            public readonly string Id, Display, Description;
            public readonly Layout Layout;
            public SiteName(string id, string display, string description, Layout layout) { Id = id; Display = display; Description = description; Layout = layout; }
        }

        /// <summary>Names in placing order (the best site gets the first). Ids are snake_case data, display names French.</summary>
        static readonly SiteName[] Names =
        {
            new SiteName("colonnade_effondree", "La Colonnade effondrée",
                "Deux rangées de colonnes de pierre, la plupart brisées, sur un dallage envahi par la jungle. Bâtie bien avant l'arrivée des colons ; personne n'y vit.",
                Layout.Colonnade),
            new SiteName("enceinte_aux_lianes", "L'Enceinte aux lianes",
                "Un carré de murs bas et éboulés, pris dans les lianes, autour d'une cour dallée. Abandonnée depuis des siècles.",
                Layout.Enclosure),
            new SiteName("autel_moussu", "L'Autel moussu",
                "Un autel de blocs empilés couvert de mousse, au milieu d'un cercle de dalles. Nul ne sait qui l'a dressé.",
                Layout.Altar),
            new SiteName("terrasse_oubliee", "La Terrasse oubliée",
                "Une terrasse de grandes dalles bordée d'un mur effondré, où la forêt reprend ses droits.",
                Layout.Terrace),
            new SiteName("cercle_des_pierres_levees", "Le Cercle des pierres levées",
                "Un cercle de blocs et de fûts de colonnes dressés autour d'une dalle, perdu dans la jungle.",
                Layout.Circle),
            new SiteName("vieux_sanctuaire", "Le Vieux Sanctuaire",
                "Les restes d'un petit sanctuaire de pierre : un seuil, des colonnes et des pans de murs.",
                Layout.Enclosure),
        };

        [MenuItem(RuinsEditorCommon.MenuRoot + "Ruines sauvages - plan (simulation)", priority = 102)]
        static void PlanMenu() { Run(false); }

        [MenuItem(RuinsEditorCommon.MenuRoot + "Ruines sauvages - placer", priority = 103)]
        static void PlaceMenu() { Run(true); }

        [MenuItem(RuinsEditorCommon.MenuRoot + "Ruines sauvages - retirer", priority = 104)]
        static void ClearMenu()
        {
            if (!RuinsEditorCommon.CanRun(out Scene scene)) return;
            if (FindRoots().Count == 0) { Debug.Log("[Ruines] Aucune ruine sauvage à retirer."); return; }
            if (!RuinsEditorCommon.SaveFirst(scene, "avant_retrait_ruines_sauvages")) return;
            int n = RemoveRoots();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log($"[Ruines] Ruines sauvages retirées ({n} racine(s)), Game.unity sauvée.");
        }

        // ───────────────────────── Run ─────────────────────────

        static void Run(bool place)
        {
            if (!RuinsEditorCommon.CanRun(out Scene scene)) return;
            var report = new StringBuilder();
            report.Append(place ? "RUINES SAUVAGES — PLACEMENT\n" : "RUINES SAUVAGES — PLAN (simulation, rien n'est changé)\n");

            var world = new World(FindRoots());
            List<Vector3> sites = FindSites(world, report);
            report.Append($"\n{sites.Count} site(s) retenu(s) sur {SiteCount} voulu(s).\n");
            if (sites.Count == 0)
            {
                Debug.LogWarning("[Ruines] Aucun site trouvé pour les ruines sauvages.\n" + report);
                RuinsEditorCommon.WriteReport("ruines_sauvages_plan", report);
                return;
            }
            for (int i = 0; i < sites.Count; i++)
            {
                SiteName n = Names[i % Names.Length];
                Vector3 c = sites[i];
                report.Append($"- {n.Display} ({n.Id}, {n.Layout}) à ({c.x:F0}, {c.y:F1}, {c.z:F0}) : " +
                              $"{world.SettlementDistance(c):F0} m du lieu habité le plus proche ({world.NearestSettlementName(c)}), " +
                              $"{world.PathDistance(c, 1000f):F0} m du sentier, {world.BigTreesNear(c, TreeCountRadius)} gros arbre(s) à 10 m\n");
            }

            if (place)
            {
                if (!RuinsEditorCommon.SaveFirst(scene, "avant_ruines_sauvages")) return;
                Undo.IncrementCurrentGroup();
                Undo.SetCurrentGroupName("Ruines sauvages");
                RemoveRoots();
                Transform parent = GameObject.Find("World3D")?.transform;
                var root = new GameObject(RootName);
                Undo.RegisterCreatedObjectUndo(root, RuinsEditorCommon.UndoName);
                if (parent != null) root.transform.SetParent(parent, false);
                report.Append('\n');
                for (int i = 0; i < sites.Count; i++)
                    BuildSite(root.transform, Names[i % Names.Length], sites[i], i, world, report);
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                report.Append("\nGame.unity sauvée. Les zones sont de type Ruins, « abandoned » (traitées comme lieux sauvages).\n");
            }

            string file = RuinsEditorCommon.WriteReport(place ? "ruines_sauvages_placement" : "ruines_sauvages_plan", report);
            Debug.Log($"[Ruines] Ruines sauvages {(place ? "placées" : "(plan)")} : {sites.Count} site(s)."
                      + (file != null ? " Rapport complet : " + file : "") + "\n" + report);
        }

        // ───────────────────────── World data (read only) ─────────────────────────

        class WaterArea { public Rect Area; public float SurfaceY; }

        class World
        {
            public readonly SceneTerrainHeightField Ground = SceneTerrainHeightField.FromOpenScene();
            public readonly float WaterLevel = WorldReliefMenu.FindWaterLevel();
            readonly List<WaterArea> waters = new List<WaterArea>();
            readonly List<KeyValuePair<string, Vector3>> settlements = new List<KeyValuePair<string, Vector3>>();
            public readonly List<Vector3> OtherZones = new List<Vector3>();
            readonly Dictionary<long, List<Vector2>> pathCells = new Dictionary<long, List<Vector2>>();
            readonly Dictionary<long, List<Vector2>> treeCells = new Dictionary<long, List<Vector2>>();
            readonly List<Transform> ownRoots;
            const float PathCell = 40f, TreeCell = 8f;

            public World(List<Transform> ownRoots)
            {
                this.ownRoots = ownRoots;
                foreach (Renderer r in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
                {
                    if (r == null || r.name.IndexOf("water", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                    Bounds b = r.bounds;
                    if (b.size.x < 20f || b.size.z < 20f) continue;
                    waters.Add(new WaterArea { Area = new Rect(b.min.x, b.min.z, b.size.x, b.size.z), SurfaceY = b.max.y });
                }
                foreach (NPCHamlet h in Object.FindObjectsByType<NPCHamlet>(FindObjectsSortMode.None))
                {
                    settlements.Add(new KeyValuePair<string, Vector3>(h.name, h.GatheringPoint));
                    settlements.Add(new KeyValuePair<string, Vector3>(h.name, h.transform.position));
                }
                foreach (NPCHome home in Object.FindObjectsByType<NPCHome>(FindObjectsSortMode.None))
                    settlements.Add(new KeyValuePair<string, Vector3>(home.name, home.transform.position));
                foreach (QuestZone z in Object.FindObjectsByType<QuestZone>(FindObjectsSortMode.None))
                {
                    if (Own(z.transform)) continue;
                    if (z.IsWild) OtherZones.Add(z.transform.position);
                    else settlements.Add(new KeyValuePair<string, Vector3>(z.DisplayName, z.transform.position));
                }
                WorldPathNetwork net = Object.FindFirstObjectByType<WorldPathNetwork>();
                if (net != null && net.paths != null)
                    foreach (WorldPathNetwork.Path p in net.paths)
                    {
                        if (p == null || p.points == null) continue;
                        for (int i = 0; i < p.points.Count; i++)
                        {
                            AddPathPoint(p.points[i]);
                            if (i == 0) continue;
                            // densify long segments (one point every 4 m)
                            Vector3 a = p.points[i - 1], b = p.points[i];
                            int steps = Mathf.FloorToInt(RuinsEditorCommon.FlatDistance(a, b) / 4f);
                            for (int s = 1; s < steps; s++) AddPathPoint(Vector3.Lerp(a, b, s / (float)steps));
                        }
                    }
                else Debug.LogWarning("[Ruines] Pas de WorldPathNetwork : la distance aux sentiers n'est pas vérifiée.");
                foreach (Terrain t in Ground.Terrains)
                {
                    TerrainData d = t.terrainData;
                    if (d == null) continue;
                    var obstacle = new bool[d.treePrototypes.Length];
                    for (int i = 0; i < obstacle.Length; i++) obstacle[i] = IsObstacleTree(d.treePrototypes[i].prefab);
                    Vector3 o = t.transform.position, size = d.size;
                    foreach (TreeInstance ti in d.treeInstances)
                    {
                        if (ti.prototypeIndex < 0 || ti.prototypeIndex >= obstacle.Length || !obstacle[ti.prototypeIndex]) continue;
                        Add(treeCells, TreeCell, new Vector2(o.x + ti.position.x * size.x, o.z + ti.position.z * size.z));
                    }
                }
                HasPaths = pathCells.Count > 0;
            }

            public bool HasPaths { get; }

            bool Own(Transform t) => ownRoots.Any(r => r != null && t.IsChildOf(r));
            public bool IsOwn(Transform t) => Own(t);

            void AddPathPoint(Vector3 p) => Add(pathCells, PathCell, new Vector2(p.x, p.z));

            static void Add(Dictionary<long, List<Vector2>> cells, float cell, Vector2 p)
            {
                long key = Key(Mathf.FloorToInt(p.x / cell), Mathf.FloorToInt(p.y / cell));
                if (!cells.TryGetValue(key, out List<Vector2> list)) cells[key] = list = new List<Vector2>();
                list.Add(p);
            }

            static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;

            static bool IsObstacleTree(GameObject prefab)
            {
                if (prefab == null) return true;
                string n = prefab.name;
                foreach (string small in new[] { "Grass", "Fern", "Moss", "Horsetail", "Fiddlehead", "Stick", "Leaf", "Litter", "Flower", "Clover", "Weed" })
                    if (n.IndexOf(small, System.StringComparison.OrdinalIgnoreCase) >= 0 && n.IndexOf("TreeFern", System.StringComparison.OrdinalIgnoreCase) < 0)
                        return false;
                return true;
            }

            static float Nearest(Dictionary<long, List<Vector2>> cells, float cell, Vector3 p, float max, out Vector2 at)
            {
                at = new Vector2(p.x, p.z);
                int span = Mathf.CeilToInt(max / cell);
                int bx = Mathf.FloorToInt(p.x / cell), bz = Mathf.FloorToInt(p.z / cell);
                float best = max * max;
                for (int dz = -span; dz <= span; dz++)
                    for (int dx = -span; dx <= span; dx++)
                    {
                        if (!cells.TryGetValue(Key(bx + dx, bz + dz), out List<Vector2> list)) continue;
                        foreach (Vector2 q in list)
                        {
                            float ex = q.x - p.x, ez = q.y - p.z, d = ex * ex + ez * ez;
                            if (d < best) { best = d; at = q; }
                        }
                    }
                return Mathf.Sqrt(best);
            }

            public float PathDistance(Vector3 p, float max) => Nearest(pathCells, PathCell, p, max, out _);
            public float PathDistance(Vector3 p, float max, out Vector2 at) => Nearest(pathCells, PathCell, p, max, out at);

            public int BigTreesNear(Vector3 p, float radius)
            {
                int n = 0, span = Mathf.CeilToInt(radius / TreeCell);
                int bx = Mathf.FloorToInt(p.x / TreeCell), bz = Mathf.FloorToInt(p.z / TreeCell);
                for (int dz = -span; dz <= span; dz++)
                    for (int dx = -span; dx <= span; dx++)
                    {
                        if (!treeCells.TryGetValue(Key(bx + dx, bz + dz), out List<Vector2> list)) continue;
                        foreach (Vector2 q in list) if ((q - new Vector2(p.x, p.z)).sqrMagnitude <= radius * radius) n++;
                    }
                return n;
            }

            public bool TreeWithin(Vector3 p, float radius) => BigTreesNear(p, radius) > 0;

            public float SettlementDistance(Vector3 p)
            {
                float best = float.MaxValue;
                foreach (var s in settlements) best = Mathf.Min(best, RuinsEditorCommon.FlatDistance(s.Value, p));
                return best;
            }

            public string NearestSettlementName(Vector3 p)
            {
                string name = "?";
                float best = float.MaxValue;
                foreach (var s in settlements)
                {
                    float d = RuinsEditorCommon.FlatDistance(s.Value, p);
                    if (d < best) { best = d; name = s.Key; }
                }
                return name;
            }

            /// <summary>Under water or on its edge (dry margin), any water body.</summary>
            public bool Wet(float x, float z, float h, float margin)
            {
                if (h < WaterLevel + margin) return true;
                foreach (WaterArea w in waters)
                    if (w.Area.Contains(new Vector2(x, z)) && h < w.SurfaceY + margin) return true;
                return false;
            }
        }

        // ───────────────────────── Site search ─────────────────────────

        static List<Vector3> FindSites(World w, StringBuilder report)
        {
            Rect area = w.Ground.Area;
            var rejects = new Dictionary<string, int>();
            var candidates = new List<KeyValuePair<float, Vector3>>();
            for (float z = area.yMin + EdgeMargin; z <= area.yMax - EdgeMargin; z += GridStep)
                for (float x = area.xMin + EdgeMargin; x <= area.xMax - EdgeMargin; x += GridStep)
                {
                    string why = Check(w, x, z, out float score, out float h);
                    if (why != null) { rejects[why] = rejects.TryGetValue(why, out int n) ? n + 1 : 1; continue; }
                    candidates.Add(new KeyValuePair<float, Vector3>(score, new Vector3(x, h, z)));
                }
            candidates.Sort((a, b) => a.Key.CompareTo(b.Key));
            report.Append($"Grille de {GridStep} m : {candidates.Count} point(s) acceptable(s). Refus : ")
                  .Append(string.Join(", ", rejects.OrderByDescending(r => r.Value).Select(r => $"{r.Key} {r.Value}"))).Append('\n');

            var chosen = new List<Vector3>();
            foreach (var c in candidates)
            {
                if (chosen.Count >= SiteCount) break;
                if (chosen.Any(s => RuinsEditorCommon.FlatDistance(s, c.Value) < MinBetweenSites)) continue;
                chosen.Add(c.Value);
            }
            return chosen;
        }

        /// <summary>Null when the point can hold a wild ruin (<paramref name="score"/>: lower is better), else why not.</summary>
        static string Check(World w, float x, float z, out float score, out float h)
        {
            score = 0f;
            var c = new Vector3(x, 0f, z);
            h = w.Ground.Height(x, z);
            c.y = h;
            if (h < -1000f) return "hors du terrain";
            if (w.Wet(x, z, h, DryAbove)) return "eau";
            if (h > MaxAltitude) return "altitude";

            float dSettlement = w.SettlementDistance(c);
            if (dSettlement < MinFromSettlement) return "trop près d'un lieu habité";
            if (dSettlement > MaxFromSettlement) return "trop loin des lieux habités";
            foreach (Vector3 o in w.OtherZones) if (RuinsEditorCommon.FlatDistance(o, c) < MinFromOtherZone) return "autre lieu trop proche";

            float dPath = MaxFromPath;
            Vector2 pathAt = new Vector2(x, z);
            if (w.HasPaths)
            {
                dPath = w.PathDistance(c, MaxFromPath + 1f, out pathAt);
                if (dPath < MinFromPath) return "sur un sentier";
                if (dPath > MaxFromPath) return "trop loin des sentiers";
            }

            // relief and slope within the core
            float min = h, max = h;
            float worstSlope = 0f;
            for (int ring = 1; ring <= 2; ring++)
            {
                float r = CoreRadius * ring / 2f;
                for (int a = 0; a < 8; a++)
                {
                    float rad = a * Mathf.PI / 4f;
                    float px = x + Mathf.Cos(rad) * r, pz = z + Mathf.Sin(rad) * r;
                    float ph = w.Ground.Height(px, pz);
                    if (ph < -1000f) return "hors du terrain";
                    min = Mathf.Min(min, ph); max = Mathf.Max(max, ph);
                    worstSlope = Mathf.Max(worstSlope, w.Ground.Steepness(px, pz));
                }
            }
            if (max - min > MaxRelief) return "relief";
            if (worstSlope > MaxSlope) return "pente";

            for (int a = 0; a < 12; a++)
            {
                float rad = a * Mathf.PI / 6f;
                float px = x + Mathf.Cos(rad) * DryRingRadius, pz = z + Mathf.Sin(rad) * DryRingRadius;
                if (w.Wet(px, pz, w.Ground.Height(px, pz), 1f)) return "eau proche";
            }

            int trees = w.BigTreesNear(c, TreeCountRadius);
            if (trees > MaxBigTrees) return "trop d'arbres";

            foreach (Collider col in Physics.OverlapSphere(c + Vector3.up * 2f, CoreRadius, ~0, QueryTriggerInteraction.Ignore))
            {
                if (col == null || col is TerrainCollider || w.IsOwn(col.transform)) continue;
                return "objet sur place";
            }

            // a walkable way to the nearest trail
            if (w.HasPaths)
            {
                Vector3 target = new Vector3(pathAt.x, 0f, pathAt.y);
                float length = RuinsEditorCommon.FlatDistance(c, target);
                int steps = Mathf.Max(1, Mathf.CeilToInt(length / AccessStep));
                float prev = h;
                for (int s = 1; s <= steps; s++)
                {
                    Vector3 p = Vector3.Lerp(c, target, s / (float)steps);
                    float ph = w.Ground.Height(p.x, p.z);
                    float step = length / steps;
                    if (Mathf.Atan2(Mathf.Abs(ph - prev), step) * Mathf.Rad2Deg > AccessMaxSlope) return "accès trop raide";
                    if (w.Wet(p.x, p.z, ph, 0f)) return "accès par l'eau";
                    prev = ph;
                }
            }

            score = (max - min) + 0.3f * trees + Mathf.Abs(dSettlement - PreferredFromSettlement) / 200f
                    + Mathf.Abs(dPath - PreferredFromPath) / 100f + worstSlope / 30f;
            return null;
        }

        // ───────────────────────── Building one site ─────────────────────────

        class Builder
        {
            public Transform Root;
            public Vector3 Centre;
            public Quaternion Frame;
            public System.Random Rng;
            public World World;
            public readonly List<Bounds> Placed = new List<Bounds>();
            public int Count, SkippedTree, Missing;
            public readonly HashSet<string> MissingPaths = new HashSet<string>();

            public float Range(float a, float b) => a + (float)Rng.NextDouble() * (b - a);
            public bool Chance(float p) => Rng.NextDouble() < p;
            public T Pick<T>(params T[] items) => items[Rng.Next(items.Length)];

            public Vector3 World2(float lx, float lz)
            {
                Vector3 p = Centre + Frame * new Vector3(lx, 0f, lz);
                p.y = World.Ground.Height(p.x, p.z);
                return p;
            }

            public float Yaw => Frame.eulerAngles.y;

            GameObject Load(string path)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null) { Missing++; MissingPaths.Add(path); }
                return prefab;
            }

            /// <summary>
            /// A prefab at local (lx, lz), turned by <paramref name="yaw"/> (site frame) then <paramref name="tilt"/>, scaled,
            /// resting on the ground (sunk <paramref name="sink"/>), or on top of <paramref name="on"/>. Null if skipped.
            /// </summary>
            public GameObject Put(string path, float lx, float lz, float yaw, Quaternion tilt, float scale, float sink,
                                  GameObject on = null, bool avoidTrees = true)
            {
                GameObject prefab = Load(path);
                if (prefab == null) return null;
                Vector3 p = World2(lx, lz);
                if (avoidTrees && World.TreeWithin(p, PieceTreeClear + 0.4f)) { SkippedTree++; return null; }
                var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, Root.gameObject.scene);
                Undo.RegisterCreatedObjectUndo(go, RuinsEditorCommon.UndoName);
                go.transform.SetParent(Root, false);
                go.transform.localScale = prefab.transform.localScale * scale;
                go.transform.SetPositionAndRotation(p, Quaternion.Euler(0f, Yaw + yaw, 0f) * tilt);
                if (on != null && RuinsEditorCommon.TryBounds(on, out Bounds below) && RuinsEditorCommon.TryBounds(go, out Bounds b))
                    go.transform.position += Vector3.up * (below.max.y - 0.02f - b.min.y);
                else
                    ScenePlacement.RestOnGround(go, World.Ground, sink);
                if (RuinsEditorCommon.TryBounds(go, out Bounds placed)) Placed.Add(placed);
                Count++;
                return go;
            }

            /// <summary>Like <see cref="Put"/>, the longest horizontal side of the piece along the local direction <paramref name="alongYaw"/>.</summary>
            public GameObject PutAlong(string path, float lx, float lz, float alongYaw, float scale, float sink)
            {
                GameObject go = Put(path, lx, lz, alongYaw, Quaternion.identity, scale, sink);
                if (go == null) return null;
                if (RuinsEditorCommon.TryBounds(go, out Bounds b))
                {
                    // measured with the piece already turned by alongYaw: if its long side ended up across, turn it a quarter
                    Vector3 dir = Quaternion.Euler(0f, Yaw + alongYaw, 0f) * Vector3.forward;
                    float alongSize = Mathf.Abs(dir.x) * b.size.x + Mathf.Abs(dir.z) * b.size.z;
                    float acrossSize = Mathf.Abs(dir.z) * b.size.x + Mathf.Abs(dir.x) * b.size.z;
                    if (acrossSize > alongSize * 1.2f)
                    {
                        go.transform.rotation = Quaternion.Euler(0f, 90f, 0f) * go.transform.rotation;
                        ScenePlacement.RestOnGround(go, World.Ground, sink);
                        Placed.RemoveAt(Placed.Count - 1);
                        if (RuinsEditorCommon.TryBounds(go, out Bounds nb)) Placed.Add(nb);
                    }
                }
                return go;
            }
        }

        static void BuildSite(Transform root, SiteName name, Vector3 centre, int index, World world, StringBuilder report)
        {
            var site = new GameObject("WildRuin_" + name.Id);
            Undo.RegisterCreatedObjectUndo(site, RuinsEditorCommon.UndoName);
            site.transform.SetParent(root, false);
            site.transform.position = centre;

            var rng = new System.Random(Seed + index * 7919);
            var b = new Builder
            {
                Root = site.transform, Centre = centre, Rng = rng, World = world,
                Frame = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f),
            };

            switch (name.Layout)
            {
                case Layout.Colonnade: Colonnade(b); break;
                case Layout.Enclosure: Enclosure(b); break;
                case Layout.Altar: Altar(b); break;
                case Layout.Terrace: Terrace(b); break;
                default: StoneCircle(b); break;
            }
            Overgrowth(b);
            CreateZone(site.transform, name, centre, world);

            report.Append($"- {name.Display} : {b.Count} objet(s) posé(s)");
            if (b.SkippedTree > 0) report.Append($", {b.SkippedTree} pièce(s) sautée(s) (arbre du terrain)");
            if (b.Missing > 0) report.Append($", {b.Missing} prefab(s) absent(s) : ").Append(string.Join(", ", b.MissingPaths));
            report.Append('\n');
        }

        // Pieces of the pack, at the human scale.
        const string Column = Pack + "column .prefab", ColumnBroken2 = Pack + "column_2.prefab", ColumnBroken3 = Pack + "column_3.prefab";
        const string Cube1 = Pack + "stone cube 1.prefab", Cube2 = Pack + "stone cube 2.prefab";
        static readonly string[] Panels = { Pack + "stone panel 4.prefab", Pack + "stone panel 4.prefab", Pack + "stone panel 4.prefab", Pack + "stone panel 1.prefab", Pack + "stone panel 2.prefab", Pack + "stone panel 3.prefab" };
        static readonly string[] Walls = { Pack + "wall 1.prefab", Pack + "wall 2.prefab", Pack + "wall 3.prefab", Pack + "wall 4.prefab" };

        static Quaternion Jitter(Builder b, float degrees) => Quaternion.Euler(b.Range(-degrees, degrees), 0f, b.Range(-degrees, degrees));

        static void Slab(Builder b, float lx, float lz)
        {
            b.Put(b.Pick(Panels), lx + b.Range(-0.1f, 0.1f), lz + b.Range(-0.1f, 0.1f), b.Rng.Next(4) * 90f + b.Range(-4f, 4f),
                  Jitter(b, 2.5f), PieceScale, b.Range(0.04f, 0.14f));
        }

        static void FallenColumn(Builder b, float lx, float lz)
        {
            b.Put(b.Pick(Column, ColumnBroken2), lx, lz, b.Range(0f, 360f), Quaternion.Euler(90f, 0f, 0f), PieceScale, 0.18f);
        }

        static void StandingColumn(Builder b, float lx, float lz, float wholeChance)
        {
            string prefab = b.Chance(wholeChance) ? Column : b.Pick(ColumnBroken2, ColumnBroken3);
            b.Put(prefab, lx, lz, b.Range(0f, 360f), Jitter(b, 2f), PieceScale, 0.12f);
        }

        static void ScatteredBlocks(Builder b, int count, float rMin, float rMax)
        {
            for (int i = 0; i < count; i++)
            {
                float a = b.Range(0f, Mathf.PI * 2f), r = b.Range(rMin, rMax);
                b.Put(b.Pick(Cube1, Cube1, Cube2), Mathf.Cos(a) * r, Mathf.Sin(a) * r, b.Range(0f, 360f),
                      Quaternion.Euler(b.Range(-12f, 12f), 0f, b.Range(-12f, 12f)), PieceScale, b.Range(0.08f, 0.25f));
            }
        }

        static void Colonnade(Builder b)
        {
            for (float x = -2.4f; x <= 2.41f; x += 1.6f)
                for (float z = -3.2f; z <= 3.21f; z += 1.6f)
                    if (b.Chance(0.6f)) Slab(b, x, z);
            foreach (float x in new[] { -3.5f, 3.5f })
                foreach (float z in new[] { -3.2f, 0f, 3.2f })
                {
                    if (b.Chance(0.2f)) FallenColumn(b, x + Mathf.Sign(x) * 1.6f, z + b.Range(-0.6f, 0.6f));
                    else StandingColumn(b, x, z, 0.35f);
                }
            ScatteredBlocks(b, 3, 4.5f, 7f);
        }

        static void Enclosure(Builder b)
        {
            const float half = 3.6f;
            // north and south walls run along X (local yaw 90), east and west along Z (yaw 0); a gap for the way in
            b.PutAlong(b.Pick(Walls), -1.3f, half, 90f, PieceScale, 0.1f);
            b.PutAlong(b.Pick(Walls), 1.5f, half, 90f, PieceScale, 0.1f);
            b.PutAlong(b.Pick(Walls), half, 0.8f, 0f, PieceScale, 0.1f);
            b.PutAlong(b.Pick(Walls), -half, -0.6f, 0f, PieceScale, 0.1f);
            b.PutAlong(b.Pick(Walls), -1.8f, -half, 90f, PieceScale, 0.1f);
            for (int i = 0; i < 4; i++) Slab(b, b.Range(-2f, 2f), b.Range(-2f, 2f));
            StandingColumn(b, 2.2f, -half, 0f);     // the doorway
            ScatteredBlocks(b, 4, 4.2f, 6.5f);
        }

        static void Altar(Builder b)
        {
            GameObject baseBlock = b.Put(Cube2, 0f, 0f, b.Range(0f, 360f), Quaternion.identity, PieceScale, 0.1f, null, false);
            if (baseBlock != null) b.Put(Cube1, 0f, 0f, b.Range(0f, 360f), Quaternion.identity, PieceScale, 0f, baseBlock, false);
            for (int i = 0; i < 8; i++)
            {
                if (!b.Chance(0.65f)) continue;
                float a = i * Mathf.PI / 4f;
                Slab(b, Mathf.Cos(a) * 2.6f, Mathf.Sin(a) * 2.6f);
            }
            StandingColumn(b, -2.4f, -3.2f, 0.3f);
            StandingColumn(b, 2.4f, -3.2f, 0.3f);
            ScatteredBlocks(b, 2, 4f, 6f);
        }

        static void Terrace(Builder b)
        {
            for (float x = -3.2f; x <= 3.21f; x += 1.6f)
                for (float z = -2.4f; z <= 2.41f; z += 1.6f)
                    if (b.Chance(0.75f)) Slab(b, x, z);
            b.PutAlong(b.Pick(Walls), -1.6f, 3.6f, 90f, PieceScale, 0.1f);
            b.PutAlong(b.Pick(Walls), 1.4f, 3.7f, 90f, PieceScale, 0.12f);
            StandingColumn(b, 3.6f, -2.8f, 0.6f);
            FallenColumn(b, -3.4f, -4.2f);
            ScatteredBlocks(b, 2, 4.5f, 6f);
        }

        static void StoneCircle(Builder b)
        {
            Slab(b, 0f, 0f);
            b.Put(Cube2, 0.2f, 0.1f, b.Range(0f, 360f), Quaternion.identity, PieceScale, 0.05f, null, false);
            const int stones = 8;
            for (int i = 0; i < stones; i++)
            {
                float a = i * Mathf.PI * 2f / stones + b.Range(-0.08f, 0.08f);
                float lx = Mathf.Cos(a) * 4.2f, lz = Mathf.Sin(a) * 4.2f;
                if (i % 3 == 2 && b.Chance(0.5f)) continue;   // a gap or two
                if (i % 2 == 0) StandingColumn(b, lx, lz, 0f);
                else b.Put(Cube1, lx, lz, -a * Mathf.Rad2Deg, Quaternion.Euler(0f, 0f, 90f) * Jitter(b, 4f), PieceScale, 0.3f); // a block stood on end
            }
            ScatteredBlocks(b, 2, 5.5f, 7f);
        }

        static void Overgrowth(Builder b)
        {
            string[] plants = { Jungle + "JungleFernLow.prefab", Jungle + "JungleMossClump.prefab", Jungle + "JungleFiddlehead.prefab",
                                Jungle + "JungleGunnera.prefab", Jungle + "JungleFernTall.prefab", Jungle + "JungleBush.prefab" };
            int count = 5 + b.Rng.Next(4);
            for (int i = 0; i < count; i++)
            {
                float a = b.Range(0f, Mathf.PI * 2f), r = b.Range(1.5f, 8f);
                b.Put(b.Pick(plants), Mathf.Cos(a) * r, Mathf.Sin(a) * r, b.Range(0f, 360f), Quaternion.identity, b.Range(0.8f, 1.1f), 0.02f);
            }
            string[] rubble = { Nature + "RealStone_1.prefab", Nature + "RealStone_3.prefab", Nature + "RealStone_5.prefab", Nature + "JungleMossSlab.prefab" };
            for (int i = 0; i < 3; i++)
            {
                float a = b.Range(0f, Mathf.PI * 2f), r = b.Range(4.5f, 9f);
                b.Put(b.Pick(rubble), Mathf.Cos(a) * r, Mathf.Sin(a) * r, b.Range(0f, 360f), Quaternion.identity, b.Range(0.8f, 1.2f), 0.1f);
            }
        }

        static void CreateZone(Transform site, SiteName name, Vector3 centre, World world)
        {
            float top = centre.y;
            for (int a = 0; a < 8; a++)
            {
                float rad = a * Mathf.PI / 4f;
                top = Mathf.Max(top, world.Ground.Height(centre.x + Mathf.Cos(rad) * ZoneSpawnRadius, centre.z + Mathf.Sin(rad) * ZoneSpawnRadius));
            }
            var go = new GameObject("Zone_WildRuin_" + name.Id);
            Undo.RegisterCreatedObjectUndo(go, RuinsEditorCommon.UndoName);
            go.transform.SetParent(site, false);
            go.transform.position = new Vector3(centre.x, top + 1.5f, centre.z);   // spawn points: ground under the zone height + a step
            try { go.tag = "QuestZone"; }
            catch (UnityException) { Debug.LogWarning("[Ruines] Tag « QuestZone » absent : zone laissée sans tag."); }

            var zone = go.AddComponent<QuestZone>();
            zone.zoneName = name.Id;
            zone.displayName = name.Display;
            zone.zoneType = QuestZoneType.Ruins;
            zone.abandoned = true;
            zone.isMajorPlace = true;
            zone.description = name.Description;
            zone.supportedObjects = new List<QuestObjectType> { QuestObjectType.Item, QuestObjectType.Marker, QuestObjectType.InteractableObject };
            zone.spawnRadius = ZoneSpawnRadius;
            zone.spawnInnerRadius = 0f;
            zone.maxSpawnPoints = 5;
            zone.obstacleLayer = LayerMask.GetMask("Obstacles");
            zone.zoneColor = new Color(0.6f, 0.5f, 0.4f);
            EditorUtility.SetDirty(zone);

            go.AddComponent<DiscoveredPlaceMarker>();   // on the mini-map once discovered
            var trigger = go.AddComponent<SphereCollider>();
            trigger.isTrigger = true;
            trigger.radius = ZoneTrigger;
        }

        // ───────────────────────── Roots ─────────────────────────

        static List<Transform> FindRoots()
        {
            var list = new List<Transform>();
            foreach (GameObject go in Object.FindObjectsByType<GameObject>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (go != null && go.name == RootName && go.scene.IsValid()) list.Add(go.transform);
            return list;
        }

        static int RemoveRoots()
        {
            List<Transform> roots = FindRoots();
            foreach (Transform t in roots) if (t != null) Undo.DestroyObjectImmediate(t.gameObject);
            return roots.Count;
        }
    }
}
