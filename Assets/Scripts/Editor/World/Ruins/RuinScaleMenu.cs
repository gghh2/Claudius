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
    /// Ruins at human scale (user decision of 2026-12-18, BUG-20261218-105926: the player is 1.86 m, the NPCs 1.9-2.1 m;
    /// the ruins were oversized: columns 5.7 m, slabs 2.6 m, blocks 2.5 m, sarcophagus 4 m, obelisk 13.7 m).
    ///
    /// Sites (roots under World3D) and what is done:
    ///   - layout sites (Temple, L'Oratoire, Maison du charpentier): every piece of the « Columns ancient ruins » pack and the
    ///     sarcophagus shrink by the site factor k, measured on the site itself (upright « column . » → 3.4 m, else
    ///     « stone panel 4 » → 1.6 m, else « wall 2 » → 1.2 m high), and the layout shrinks by k around the zone centre
    ///     (pivot on the ground). The small plants lying on / next to the pieces follow the layout (not scaled). The
    ///     stairs (groups « marche… ») shrink where they stand: they keep going down to the foot of the slope;
    ///   - in-place sites (Ancien labyrinthe, Ancien Obélisque): each listed model shrinks around its own foot to a target
    ///     height (obelisk 7 m, archways 3.4 m, « Solitude in the woods » 6 m); nothing moves (the obelisk keeps its place);
    ///   - everywhere: Celtic crosses → 2 m high. The maze itself, the rocks, the boulders and the vegetation are kept.
    /// Ground: every piece keeps its height above the terrain scaled by k (a block stacked on another stays on it), then a
    /// piece that was on the ground is lowered if a corner floats (pieces stacked on it follow). TerrainData is never written.
    /// Hamlet: a piece whose new place would overlap something of the scene that it did not overlap before (house, palisade,
    /// tower, dressing, rock…) is scaled in place instead of moving, and listed as a conflict.
    /// Re-runnable: the factor is measured on the current state, so a second run finds k ≈ 1 and changes nothing.
    /// Simulation: same report, nothing changed. Apply: Game.unity saved and copied to Library/ClaudiusDev/SceneBackups first,
    /// saved after; Undo-able. Report in the console and in Library/ClaudiusDev/Reports/ruines_echelle_*.txt.
    /// </summary>
    public static class RuinScaleMenu
    {
        class SiteSpec
        {
            public readonly string Root, Zone, Label;
            public readonly bool Layout;
            public SiteSpec(string root, string zone, string label, bool layout) { Root = root; Zone = zone; Label = label; Layout = layout; }
        }

        static readonly SiteSpec[] Sites =
        {
            new SiteSpec("Ruine_Zone_Temple_3", "Zone_Ruins_Temple_3", "Temple", true),
            new SiteSpec("Ruin_Zone_1", "Zone_Ruins_01", "L'Oratoire", true),
            new SiteSpec("Ruin_Zone_2", "Zone_Ruins_Carpenter_01", "Maison du charpentier", true),
            new SiteSpec("Ruine_Zone_Maze", "Zone_Ruins_Maze", "Ancien labyrinthe", false),
            new SiteSpec("Ruine_Zone_Obelisque", "Zone_Obelisque", "Ancien Obélisque", false),
        };

        // Pack pieces (one factor per site, from its reference pieces).
        const string PackFolder = "/Columns ancient  ruins/";
        static readonly string[] PackLikeKeys = { PackFolder, "Gothic_stone__Sarcophagus" };
        const float ColumnHeight = 3.4f, SlabSize = 1.6f, WallHeight = 1.2f;

        // Models scaled to their own target height, around their foot.
        static readonly KeyValuePair<string, float>[] OwnHeights =
        {
            new KeyValuePair<string, float>("Stone_Obelisk_Monumen", 7f),
            new KeyValuePair<string, float>("Ancient_Archway_Ruins", 3.4f),
            new KeyValuePair<string, float>("Ancient_Stone_Archway", 3.4f),
            new KeyValuePair<string, float>("Solitude_in_the_Woods", 6f),
            new KeyValuePair<string, float>("Celtic_Stone_Cross", 2f),
        };

        // Followers: small plants on / next to the pieces move with the layout (scale kept).
        static readonly string[] FollowerKeys = { "/Prefabs/Plants/", "/Prefabs/Vegetation/", "/Prefabs/Props/Nature/RealStick" };
        const float FollowerReach = 2.5f;
        const string StairsGroup = "marche";

        const float MinFactor = 0.3f, MinChange = 0.03f;
        const float GroundOffset = 0.4f;      // a piece whose foot is within this of the terrain is « on the ground »
        const float FloatTolerance = 0.08f, FloatKeep = 0.03f, MaxFloatFix = 0.6f;
        const float ConflictShrink = 0.15f, ForeignPropSize = 12f;

        enum Kind { Pack, Own, Follower }

        class Item
        {
            public GameObject Go;
            public Kind Kind;
            public string Prefab;
            public float Scale = 1f;          // scale factor of the object itself
            public Bounds Old;                // old renderer bounds (followers: a point box)
            public Vector3 Foot;              // old bottom centre
            public float Offset;              // old foot height above the terrain
            public Vector3 NewFoot;
            public bool Moved;                // follows the layout
            public bool InPlace;              // conflict: scaled where it stands
            public bool KeepPlace;            // stairs (« marche » groups): scaled where they stand, they keep reaching the slope foot
            public string Conflict;
            public float Lowered;             // float correction (m)
            public Bounds NewBounds;
            public bool OnGround => Mathf.Abs(Offset) < GroundOffset;
        }

        [MenuItem(RuinsEditorCommon.MenuRoot + "Échelle humaine - simulation (rapport)", priority = 90)]
        static void Simulate() { Run(false); }

        [MenuItem(RuinsEditorCommon.MenuRoot + "Échelle humaine - appliquer", priority = 91)]
        static void Apply() { Run(true); }

        static void Run(bool apply)
        {
            if (!RuinsEditorCommon.CanRun(out Scene scene)) return;
            var ground = SceneTerrainHeightField.FromOpenScene();
            var report = new StringBuilder();
            report.Append(apply ? "RUINES À L'ÉCHELLE HUMAINE — APPLICATION\n" : "RUINES À L'ÉCHELLE HUMAINE — SIMULATION (rien n'est changé)\n");
            report.Append($"Cibles : colonne {ColumnHeight} m, dalle {SlabSize} m, mur « wall 2 » {WallHeight} m ; ")
                  .Append(string.Join(", ", OwnHeights.Select(o => o.Key + " " + o.Value + " m"))).Append("\n\n");

            var siteRoots = new List<Transform>();
            foreach (SiteSpec s in Sites) { Transform r = FindRoot(s.Root); if (r != null) siteRoots.Add(r); }
            List<KeyValuePair<Renderer, Bounds>> foreign = CollectForeign(siteRoots);

            var plans = new List<KeyValuePair<SiteSpec, List<Item>>>();
            int total = 0, conflicts = 0;
            foreach (SiteSpec site in Sites)
            {
                Transform root = FindRoot(site.Root);
                if (root == null) { report.Append($"## {site.Label} ({site.Root}) : introuvable, ignoré.\n\n"); continue; }
                List<Item> items = PlanSite(site, root, ground, foreign, report);
                plans.Add(new KeyValuePair<SiteSpec, List<Item>>(site, items));
                total += items.Count(i => i.Kind != Kind.Follower && i.Scale < 1f - MinChange);
                conflicts += items.Count(i => i.Conflict != null);
            }

            if (apply)
            {
                if (total == 0 && plans.All(p => p.Value.All(i => !i.Moved)))
                {
                    report.Append("Rien à changer (déjà à l'échelle).\n");
                }
                else
                {
                    if (!RuinsEditorCommon.SaveFirst(scene, "avant_ruines_echelle")) return;
                    Undo.IncrementCurrentGroup();
                    Undo.SetCurrentGroupName("Ruines à l'échelle humaine");
                    foreach (var p in plans) foreach (Item it in p.Value) ApplyItem(it);
                    EditorSceneManager.MarkSceneDirty(scene);
                    EditorSceneManager.SaveScene(scene);
                    report.Append("Game.unity sauvée.\n");
                }
            }

            string file = RuinsEditorCommon.WriteReport(apply ? "ruines_echelle_application" : "ruines_echelle_simulation", report);
            string head = $"[Ruines] Échelle humaine {(apply ? "appliquée" : "(simulation)")} : {total} pièce(s) réduite(s), {conflicts} conflit(s)."
                          + (file != null ? " Rapport complet : " + file : "");
            if (conflicts > 0) Debug.LogWarning(head + "\n" + Truncate(report));
            else Debug.Log(head + "\n" + Truncate(report));
        }

        static string Truncate(StringBuilder sb) => sb.Length <= 14000 ? sb.ToString() : sb.ToString(0, 14000) + "\n… (suite dans le rapport)";

        // ───────────────────────── Plan of one site ─────────────────────────

        static List<Item> PlanSite(SiteSpec site, Transform root, IWorldHeightField ground,
                                   List<KeyValuePair<Renderer, Bounds>> foreign, StringBuilder report)
        {
            var items = new List<Item>();
            var followers = new List<Item>();
            Collect(root, items, followers);

            // pivot: the zone centre on the ground (else the centre of the pieces)
            Transform zone = FindChild(root, site.Zone);
            Vector3 pivot;
            if (zone != null) pivot = zone.position;
            else if (items.Count > 0) pivot = new Vector3(items.Average(i => i.Foot.x), 0f, items.Average(i => i.Foot.z));
            else pivot = root.position;
            pivot.y = ground.Height(pivot.x, pivot.z);

            // site factor of the pack pieces
            string why;
            float k = SiteFactor(items, out why);
            float layout = site.Layout ? k : 1f;
            report.Append($"## {site.Label} ({site.Root}) — pivot ({pivot.x:F1}, {pivot.y:F1}, {pivot.z:F1}), ")
                  .Append(site.Layout ? "plan réduit autour du pivot" : "chaque pièce réduite sur place").Append('\n')
                  .Append($"   facteur du pack : {k:F2} ({why})\n");

            foreach (Item it in items)
            {
                if (it.Kind == Kind.Pack) it.Scale = k;
                else if (it.Kind == Kind.Own)
                {
                    float target = OwnTarget(it.Prefab);
                    it.Scale = Mathf.Clamp(target / Mathf.Max(0.01f, it.Old.size.y), MinFactor, 1f);
                }
                if (it.Scale > 1f - MinChange) it.Scale = 1f;
                it.Moved = layout < 1f - MinChange && !it.KeepPlace;
            }

            // followers: only next to a piece, only when the layout shrinks
            if (layout < 1f - MinChange)
                foreach (Item f in followers)
                {
                    bool near = items.Any(i => DistanceXZ(i.Old, f.Foot) <= FollowerReach);
                    if (!near || f.KeepPlace) continue;
                    f.Moved = true;
                    items.Add(f);
                }

            // new feet and bounds
            foreach (Item it in items) Place(it, pivot, layout, ground);

            // conflicts with the rest of the scene (houses, palisades, towers, dressing, rocks…): scaled in place instead
            Physics.SyncTransforms();
            var planned = new HashSet<GameObject>(items.Select(i => i.Go));
            foreach (Item it in items)
            {
                if (!it.Moved) continue;
                string hit = FirstNewOverlap(it, foreign, planned);
                if (hit == null) continue;
                it.Conflict = hit;
                it.InPlace = true;
                it.Moved = false;
                Place(it, pivot, 1f, ground);
            }

            // pieces on the ground: no floating corner; the pieces stacked on them follow
            foreach (Item it in items)
            {
                if (it.Kind == Kind.Follower || !it.OnGround) continue;
                if (!it.Moved && it.Scale >= 1f) continue;
                Bounds b = it.NewBounds;
                float lowest = Mathf.Min(ground.Height(b.center.x, b.center.z),
                    Mathf.Min(Mathf.Min(ground.Height(b.min.x, b.min.z), ground.Height(b.min.x, b.max.z)),
                              Mathf.Min(ground.Height(b.max.x, b.min.z), ground.Height(b.max.x, b.max.z))));
                float gap = b.min.y - lowest;
                if (gap <= FloatTolerance) continue;
                it.Lowered = Mathf.Min(gap - FloatKeep, MaxFloatFix, b.size.y * 0.5f);
            }
            foreach (Item it in items)
            {
                if (it.Kind == Kind.Follower || it.OnGround) continue;
                float follow = 0f;
                foreach (Item support in items)
                {
                    if (support == it || support.Lowered <= 0f || support.Kind == Kind.Follower) continue;
                    if (!OverlapXZ(support.Old, it.Old)) continue;
                    if (it.Old.min.y < support.Old.max.y - 0.35f) continue;
                    follow = Mathf.Max(follow, support.Lowered);
                }
                it.Lowered = follow;
            }
            foreach (Item it in items)
            {
                if (it.Lowered <= 0f) continue;
                it.NewFoot.y -= it.Lowered;
                it.NewBounds.center -= Vector3.up * it.Lowered;
            }

            // report
            int changed = 0;
            foreach (Item it in items)
            {
                float move = RuinsEditorCommon.FlatDistance(it.Foot, it.NewFoot);
                bool scaled = it.Scale < 1f;
                if (!scaled && move < 0.05f && it.Lowered <= 0f && it.Conflict == null) continue;
                changed++;
                report.Append("   - ").Append(it.Go.name).Append(" [").Append(KindLabel(it.Kind)).Append("] ");
                if (it.Kind != Kind.Follower)
                    report.Append($"{RuinsEditorCommon.Size(it.Old.size)} → {RuinsEditorCommon.Size(it.NewBounds.size)} (×{it.Scale:F2})");
                if (move >= 0.05f) report.Append($", déplacé de {move:F1} m");
                if (it.Lowered > 0f) report.Append($", descendu de {it.Lowered:F2} m (coin flottant)");
                if (it.Conflict != null) report.Append(" — CONFLIT avec « ").Append(it.Conflict).Append(" » : réduit sur place");
                report.Append('\n');
            }
            int kept = followers.Count - items.Count(i => i.Kind == Kind.Follower);
            report.Append($"   {changed} objet(s) changé(s) ; {kept} plante(s) loin des pièces laissée(s) en place ; rochers et maillage du labyrinthe gardés.\n\n");
            return items;
        }

        static void Collect(Transform parent, List<Item> pieces, List<Item> followers, bool keepPlace = false)
        {
            foreach (Transform child in parent)
            {
                GameObject go = child.gameObject;
                if (!go.activeInHierarchy) continue;
                if (go.GetComponent<QuestZone>() != null) continue;
                string prefab = RuinsEditorCommon.PrefabPathOf(go);
                if (prefab == null)
                {
                    // plain group (« marche », « RuinOvergrowth »…): look inside; a plain object with a renderer is left as it is
                    if (go.GetComponents<Component>().Length == 1)
                        Collect(child, pieces, followers, keepPlace || go.name.StartsWith(StairsGroup, System.StringComparison.OrdinalIgnoreCase));
                    continue;
                }
                Kind? kind = Classify(prefab);
                if (kind == null) continue;
                var it = new Item { Go = go, Kind = kind.Value, Prefab = prefab, KeepPlace = keepPlace };
                if (kind == Kind.Follower)
                {
                    it.Foot = go.transform.position;
                    it.Old = new Bounds(it.Foot, Vector3.zero);
                    followers.Add(it);
                    continue;
                }
                if (!RuinsEditorCommon.TryBounds(go, out it.Old)) continue;
                it.Foot = new Vector3(it.Old.center.x, it.Old.min.y, it.Old.center.z);
                pieces.Add(it);
            }
        }

        static Kind? Classify(string prefab)
        {
            foreach (string key in PackLikeKeys) if (prefab.Contains(key)) return Kind.Pack;
            foreach (var own in OwnHeights) if (prefab.Contains(own.Key)) return Kind.Own;
            foreach (string key in FollowerKeys) if (prefab.Contains(key)) return Kind.Follower;
            return null;
        }

        static float OwnTarget(string prefab)
        {
            foreach (var own in OwnHeights) if (prefab.Contains(own.Key)) return own.Value;
            return float.MaxValue;
        }

        /// <summary>Factor bringing the site's reference pieces to their target (median), clamped to [MinFactor, 1].</summary>
        static float SiteFactor(List<Item> items, out string why)
        {
            var columns = new List<float>();
            var slabs = new List<float>();
            var walls = new List<float>();
            foreach (Item it in items)
            {
                if (it.Kind != Kind.Pack) continue;
                string file = System.IO.Path.GetFileNameWithoutExtension(it.Prefab);
                Vector3 s = it.Old.size;
                float horizontal = Mathf.Max(s.x, s.z);
                if (file == "column ." && s.y > horizontal) columns.Add(s.y);
                else if (file == "stone panel 4" && s.y < 0.5f * horizontal) slabs.Add(horizontal);
                else if (file == "wall 2") walls.Add(s.y);
            }
            float k;
            if (columns.Count > 0) { float m = Median(columns); k = ColumnHeight / m; why = $"{columns.Count} colonne(s) debout, {m:F2} m"; }
            else if (slabs.Count > 0) { float m = Median(slabs); k = SlabSize / m; why = $"{slabs.Count} dalle(s), {m:F2} m"; }
            else if (walls.Count > 0) { float m = Median(walls); k = WallHeight / m; why = $"{walls.Count} mur(s) « wall 2 », {m:F2} m de haut"; }
            else { why = "aucune pièce de référence : pack gardé"; return 1f; }
            if (k > 1f - MinChange) { why += " — déjà à l'échelle"; return 1f; }
            return Mathf.Clamp(k, MinFactor, 1f);
        }

        static float Median(List<float> v)
        {
            v.Sort();
            int n = v.Count;
            return n % 2 == 1 ? v[n / 2] : 0.5f * (v[n / 2 - 1] + v[n / 2]);
        }

        /// <summary>New foot (layout shrunk by <paramref name="layout"/> around the pivot, height above the terrain scaled) and new bounds.</summary>
        static void Place(Item it, Vector3 pivot, float layout, IWorldHeightField ground)
        {
            float oldGround = ground.Height(it.Foot.x, it.Foot.z);
            it.Offset = it.Foot.y - oldGround;
            if (layout >= 1f - MinChange || it.InPlace || it.KeepPlace)
            {
                it.NewFoot = it.Foot;
            }
            else
            {
                float x = pivot.x + (it.Foot.x - pivot.x) * layout;
                float z = pivot.z + (it.Foot.z - pivot.z) * layout;
                it.NewFoot = new Vector3(x, ground.Height(x, z) + it.Offset * layout, z);
            }
            it.NewBounds = new Bounds(it.NewFoot + (it.Old.center - it.Foot) * it.Scale, it.Old.size * it.Scale);
        }

        static void ApplyItem(Item it)
        {
            Transform t = it.Go.transform;
            Vector3 newPos = it.NewFoot + (t.position - it.Foot) * it.Scale;
            bool scaled = it.Scale < 1f;
            if (!scaled && (newPos - t.position).sqrMagnitude < 1e-6f) return;
            Undo.RecordObject(t, RuinsEditorCommon.UndoName);
            if (scaled) t.localScale *= it.Scale;
            t.position = newPos;
            PrefabUtility.RecordPrefabInstancePropertyModifications(t);
        }

        // ───────────────────────── Conflicts ─────────────────────────

        /// <summary>
        /// Renderers of the scene outside the ruin sites, at most <see cref="ForeignPropSize"/> wide (houses, palisades,
        /// towers, dressing without collider…); terrain, vegetation, NPCs and the player aside. Big objects (rocks, cliffs)
        /// are tested by their colliders instead (an AABB of a 25 m boulder says nothing).
        /// </summary>
        static List<KeyValuePair<Renderer, Bounds>> CollectForeign(List<Transform> siteRoots)
        {
            var list = new List<KeyValuePair<Renderer, Bounds>>();
            foreach (Renderer r in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy || r is ParticleSystemRenderer) continue;
                Bounds b = r.bounds;
                if (b.size.x > ForeignPropSize || b.size.z > ForeignPropSize) continue;
                Transform t = r.transform;
                if (siteRoots.Any(s => t.IsChildOf(s))) continue;
                if (IgnoredForeign(r.gameObject)) continue;
                list.Add(new KeyValuePair<Renderer, Bounds>(r, b));
            }
            return list;
        }

        static bool IgnoredForeign(GameObject go)
        {
            if (go.GetComponentInParent<NPC>() != null || go.GetComponentInParent<PlayerControllerCC>() != null) return true;
            if (go.GetComponentInParent<Terrain>() != null) return true;
            if (go.name.IndexOf("fog", System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
            GameObject root = PrefabUtility.GetOutermostPrefabInstanceRoot(go);
            string prefab = root != null ? PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(root) : null;
            return prefab != null && (prefab.Contains("/Vegetation/") || prefab.Contains("/Plants/") || prefab.Contains("/Grass"));
        }

        /// <summary>First thing of the scene the item's new place overlaps and its old place did not, else null.</summary>
        static string FirstNewOverlap(Item it, List<KeyValuePair<Renderer, Bounds>> foreign, HashSet<GameObject> planned)
        {
            Bounds now = it.NewBounds, before = it.Old;
            if (it.Kind == Kind.Follower)
            {
                now = new Bounds(it.NewFoot + Vector3.up * 0.5f, new Vector3(0.6f, 1f, 0.6f));
                before = new Bounds(it.Foot + Vector3.up * 0.5f, new Vector3(0.6f, 1f, 0.6f));
            }
            else
            {
                now.Expand(-2f * ConflictShrink);
                before.Expand(-2f * ConflictShrink);
                // the foot sits in the ground: only what stands above it counts
                now.min = new Vector3(now.min.x, now.min.y + ConflictShrink, now.min.z);
                before.min = new Vector3(before.min.x, before.min.y + ConflictShrink, before.min.z);
            }

            // colliders (exact shapes): rocks, cliffs, walls, houses…
            var hadBefore = new HashSet<Collider>(Physics.OverlapBox(before.center, Vector3.Max(before.extents, Vector3.one * 0.05f),
                Quaternion.identity, ~0, QueryTriggerInteraction.Ignore));
            foreach (Collider c in Physics.OverlapBox(now.center, Vector3.Max(now.extents, Vector3.one * 0.05f), Quaternion.identity, ~0,
                         QueryTriggerInteraction.Ignore))
            {
                if (c == null || c is TerrainCollider || hadBefore.Contains(c)) continue;
                if (planned.Contains(PlannedRoot(c.gameObject))) continue;
                if (IgnoredForeign(c.gameObject)) continue;
                return RuinsEditorCommon.PathOf(c.transform);
            }

            // props without collider, outside the ruin sites
            foreach (var f in foreign)
            {
                if (!f.Value.Intersects(now) || f.Value.Intersects(before)) continue;
                return RuinsEditorCommon.PathOf(f.Key.transform);
            }
            return null;
        }

        static GameObject PlannedRoot(GameObject go)
        {
            GameObject root = PrefabUtility.GetOutermostPrefabInstanceRoot(go);
            return root != null ? root : go;
        }

        // ───────────────────────── Helpers ─────────────────────────

        static Transform FindRoot(string name)
        {
            GameObject world = GameObject.Find("World3D");
            if (world != null)
            {
                Transform t = world.transform.Find(name);
                if (t != null) return t;
            }
            GameObject go = GameObject.Find(name);
            return go != null ? go.transform : null;
        }

        static Transform FindChild(Transform root, string name)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        static float DistanceXZ(Bounds b, Vector3 p)
        {
            float dx = Mathf.Max(0f, Mathf.Max(b.min.x - p.x, p.x - b.max.x));
            float dz = Mathf.Max(0f, Mathf.Max(b.min.z - p.z, p.z - b.max.z));
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        static bool OverlapXZ(Bounds a, Bounds b)
        {
            return a.min.x < b.max.x && a.max.x > b.min.x && a.min.z < b.max.z && a.max.z > b.min.z;
        }

        static string KindLabel(Kind k)
        {
            switch (k)
            {
                case Kind.Pack: return "pièce du pack";
                case Kind.Own: return "modèle, hauteur cible";
                default: return "plante qui suit";
            }
        }
    }
}
