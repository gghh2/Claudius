using System.Collections.Generic;
using Claudius.EditorTools.Paths;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// A few work tools of the Gardening Tools pack leaning against the hamlets (corvees2): a broom, a rake,
    /// a pitchfork or a scythe beside some house doors, two or three on the barn's outer walls, a pitchfork
    /// against each hay stack. Not too many: about one house in three, <see cref="MaxHouses"/> at most.
    /// Data, not scene objects: hand props of the hamlet set (Settings/Hamlets/HamletPropSet, drawn by the
    /// HamletProps renderer), so the scene is not touched and the hamlet dressing placer keeps them
    /// (<see cref="PropHandLayer"/>). Non solid (no collider: nothing to bump into).
    /// Re-runnable and deterministic: the hand props of these prefabs are removed first, then placed again
    /// (backup of the set in Library/ClaudiusDev/PropEditBackups first). Needs Game.unity open (houses,
    /// barn, hay stacks and their colliders are read from it).
    /// outils_pnj (BUG-20261216-093356): the NPCs take these tools where they lie and put them back (WorldTools), so
    /// the hand tools of the chores are laid too, with the held model and scale of NPCToolProps (same look in hand):
    /// an axe across each chopping block (Prop_Firewood), a sickle at the end of some vegetable beds, a scraper at the
    /// foot of the hide racks, and a hammer on the forge's anvil (the smith's own stays on the bench, scene dressing).
    /// </summary>
    public static class ChoreToolDecorPlacer
    {
        const string SetPath = "Assets/Settings/Hamlets/HamletPropSet.asset";
        const string Pack = "Assets/Gardening_Tools_Pack_26_PBR_objects/Prefabs/";
        const int MaxHouses = 8;
        const float HouseShare = 0.35f;
        const float MinSpacing = 1.2f;

        // Tools laid in the world (the held ones of NPCToolProps are Broom_001, Rake_002, Pitchfork_001, Scythe_001:
        // the decor uses all the pack's long tools, the held models included).
        static readonly string[] HouseTools =
        {
            "Broom_001", "Broom_002", "Broom_003", "Rake_002", "Rake_003", "Pitchfork_002", "Pitchfork_003", "Scythe_002",
        };
        static readonly string[] BarnTools = { "Pitchfork_001", "Scythe_001", "Rake_003", "Broom_001" };
        const string HayTool = "Pitchfork_003";
        static readonly string[] AllTools =
        {
            "Broom_001", "Broom_002", "Broom_003", "Rake_002", "Rake_003",
            "Pitchfork_001", "Pitchfork_002", "Pitchfork_003", "Scythe_001", "Scythe_002",
        };

        const string ToolPropsPath = "Assets/Resources/NPC/NPCToolProps.asset";
        const float SickleSpacing = 6f, ScraperSpacing = 4f;   // one per bed / rack group, not a sickle at every bed
        const string AnvilPath = "InteriorDressing/Forge/Smith_Anvil";

        // Hand tools of NPCToolProps laid flat (outils_pnj): prefab and scale of the held model.
        static readonly Dictionary<string, (GameObject prefab, float scale)> handTools = new Dictionary<string, (GameObject, float)>();

        static PathPropSet set;
        static List<Vector3> placed;
        static readonly Dictionary<string, GameObject> prefabs = new Dictionary<string, GameObject>();
        static readonly Dictionary<GameObject, Bounds> bounds = new Dictionary<GameObject, Bounds>();

        [MenuItem("Tools/Claudius/World/Hameaux/Outils posés - placer (balais, râteaux, fourches, faux)", priority = 123)]
        public static void Place()
        {
            if (!Begin()) return;
            NavMeshDirtyZones.MarkHamlets("outils posés");
            Physics.SyncTransforms();
            int removed = RemoveOurs();
            placed = new List<Vector3>();
            int houses = PlaceAtHouses(), barn = PlaceAtBarns(), hay = PlaceAtHayStacks();
            int axes = PlaceAxes(), sickles = PlaceAtProps("Hamlet_VegBed", "Bed", "sickle", SickleSpacing),
                scrapers = PlaceAtProps("Hamlet_HideRack", "Hides", "scraper", ScraperSpacing), forge = PlaceOnAnvil();
            string layer = PropHandLayer.Apply(set);
            Debug.Log($"[Decor] Outils posés : {houses} près des maisons, {barn} contre la grange, {hay} contre les meules, "
                      + $"{axes} haches sur les billots, {sickles} faucilles aux potagers, {scrapers} grattoirs aux séchoirs, "
                      + $"{forge} marteau sur l'enclume ({removed} anciens retirés). {layer}");
        }

        [MenuItem("Tools/Claudius/World/Hameaux/Outils posés - retirer", priority = 124)]
        public static void Clear()
        {
            if (!Begin()) return;
            NavMeshDirtyZones.MarkHamlets("outils posés retirés");
            int removed = RemoveOurs();
            string layer = PropHandLayer.Apply(set);
            Debug.Log($"[Decor] Outils posés retirés : {removed}. {layer}");
        }

        static bool Begin()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[Decor] Pas en Play."); return false; }
            if (PropEditWindow.SessionOpen) { Debug.LogWarning("[Decor] Une zone de l'éditeur de props est ouverte : la valider ou l'annuler d'abord."); return false; }
            set = AssetDatabase.LoadAssetAtPath<PathPropSet>(SetPath);
            if (set == null) { Debug.LogWarning("[Decor] " + SetPath + " absent (Hameaux/Habillage - placer d'abord)."); return false; }
            if (Object.FindObjectsByType<NPCHome>(FindObjectsSortMode.None).Length == 0)
            {
                Debug.LogWarning("[Decor] Aucune maison de PNJ dans la scène ouverte : ouvrir Game.unity.");
                return false;
            }
            prefabs.Clear();
            bounds.Clear();
            foreach (string name in AllTools)
            {
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(Pack + name + ".prefab");
                if (go == null) { Debug.LogWarning("[Decor] Modèle absent : " + Pack + name); continue; }
                prefabs[name] = go;
                bounds[go] = MeshBounds(go);
            }
            LoadHandTools();
            if (prefabs.Count == 0) return false;
            PropHandLayer.Backup(set);
            Undo.RegisterCompleteObjectUndo(set, "Outils posés");
            if (set.handProps == null) set.handProps = new List<PathPropSet.HandProp>();
            return true;
        }

        static int RemoveOurs()
        {
            var ours = new HashSet<GameObject>(prefabs.Values);
            return set.handProps.RemoveAll(h => h.prefab != null && ours.Contains(h.prefab));
        }

        // ───────── Sites ─────────

        static int PlaceAtHouses()
        {
            var homes = new List<NPCHome>(Object.FindObjectsByType<NPCHome>(FindObjectsSortMode.None));
            homes.Sort((a, b) => Key(a.Door).CompareTo(Key(b.Door)));   // deterministic order
            int done = 0;
            foreach (NPCHome home in homes)
            {
                if (done >= MaxHouses) break;
                var rng = new System.Random(Key(home.Door));
                if (rng.NextDouble() > HouseShare) continue;
                if (!TryWallNear(home.Door + Vector3.up * 1.0f, 2.5f, out RaycastHit wall)) continue;
                Vector3 n = Flat(wall.normal);
                Vector3 t = Vector3.Cross(Vector3.up, n);
                string tool = HouseTools[rng.Next(HouseTools.Length)];
                float side = rng.NextDouble() < 0.5 ? 1f : -1f;
                foreach (float s in new[] { 1.1f * side, 1.5f * side, -1.1f * side, -1.5f * side })
                {
                    if (!TryWallAt(wall.point + t * s, n, out RaycastHit at)) continue;
                    if (Lean(tool, at.point, Flat(at.normal), (float)rng.NextDouble() * 20f - 10f)) { done++; break; }
                }
            }
            return done;
        }

        static int PlaceAtBarns()
        {
            int done = 0;
            foreach (Transform t in Object.FindObjectsByType<Transform>(FindObjectsSortMode.None))
            {
                if (t.name != "Grange_Barn") continue;
                // Long side away from the lean-to woodshed (+X), and beside the doors (+Z wall, right of the opening).
                var aims = new[]
                {
                    (new Vector3(7f, 1.2f, 2.2f), -Vector3.right), (new Vector3(7f, 1.2f, -1.4f), -Vector3.right),
                    (new Vector3(2.8f, 1.2f, 9f), -Vector3.forward), (new Vector3(-2.9f, 1.2f, 9f), -Vector3.forward),
                };
                for (int i = 0; i < aims.Length && i < BarnTools.Length; i++)
                {
                    Vector3 from = t.TransformPoint(aims[i].Item1);
                    Vector3 dir = Flat(t.TransformDirection(aims[i].Item2));
                    if (!Physics.Raycast(from, dir, out RaycastHit hit, 6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
                    if (Lean(BarnTools[i], hit.point, Flat(hit.normal), i % 2 == 0 ? 6f : -8f)) done++;
                }
            }
            return done;
        }

        static int PlaceAtHayStacks()
        {
            int done = 0;
            foreach (BoxCollider bc in Object.FindObjectsByType<BoxCollider>(FindObjectsSortMode.None))
            {
                if (bc.name != "Bales") continue;
                Transform t = bc.transform;
                Vector3 c = t.TransformPoint(bc.center);
                Vector3 axis = Flat(t.forward);   // the long side faces ±Z (box 3.1 x 1.25)
                Vector3 from = c + axis * 2.5f + Vector3.up * 0.05f;
                if (!Physics.Raycast(from, -axis, out RaycastHit hit, 3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
                if (Lean(HayTool, hit.point + Flat(t.right) * 0.6f, Flat(hit.normal), 4f)) done++;
            }
            return done;
        }

        // ───────── Hand tools (outils_pnj) ─────────

        /// <summary>The axe, sickle, scraper and hammer of NPCToolProps (NPC - Tool Props first): laid with the held model's scale.</summary>
        static void LoadHandTools()
        {
            handTools.Clear();
            var props = AssetDatabase.LoadAssetAtPath<NPCToolProps>(ToolPropsPath);
            if (props == null) { Debug.LogWarning("[Decor] " + ToolPropsPath + " absent : lancer Characters/NPC - Tool Props d'abord (pas de hache, faucille, grattoir ni marteau posés)."); return; }
            void Add(string key, NPCToolProps.Entry e)
            {
                if (e == null || e.prefab == null) { Debug.LogWarning("[Decor] NPCToolProps." + key + " vide : rien de posé pour lui."); return; }
                handTools[key] = (e.prefab, Mathf.Max(0.01f, e.scale));
                prefabs[e.prefab.name] = e.prefab;   // removed again on the next run like the long tools
                bounds[e.prefab] = MeshBounds(e.prefab);
            }
            Add("axe", props.axe);
            Add("sickle", props.sickle);
            Add("scraper", props.scraper);
            Add("hammer", props.hammer);
        }

        /// <summary>An axe across the chopping block of every firewood pile of the set (the woodcutters' and splitters' axes).</summary>
        static int PlaceAxes()
        {
            if (!handTools.TryGetValue("axe", out var axe)) return 0;
            int done = 0;
            foreach ((PathPropSet.Instance inst, Bounds block) in PropParts("Prop_Firewood", "Block"))
            {
                Matrix4x4 m = inst.Matrix;
                Vector3 top = m.MultiplyPoint3x4(new Vector3(block.center.x, block.max.y, block.center.z));
                var rng = new System.Random(Key(top));
                Vector3 along = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f) * Vector3.forward;
                if (LayFlat(axe.prefab, axe.scale, top, along, MinSpacing)) done++;
            }
            return done;
        }

        /// <summary>
        /// A hand tool on the ground at the end of the part <paramref name="part"/> of the props <paramref name="propName"/>
        /// (a sickle by the beds, a scraper at the racks' foot), one per <paramref name="spacing"/> m.
        /// </summary>
        static int PlaceAtProps(string propName, string part, string tool, float spacing)
        {
            if (!handTools.TryGetValue(tool, out var t)) return 0;
            int done = 0;
            foreach ((PathPropSet.Instance inst, Bounds b) in PropParts(propName, part))
            {
                Matrix4x4 m = inst.Matrix;
                bool longX = b.size.x * Mathf.Abs(inst.scale.x) >= b.size.z * Mathf.Abs(inst.scale.z);
                Vector3 axis = Flat(m.MultiplyVector(longX ? Vector3.right : Vector3.forward));
                if (axis == Vector3.zero) continue;
                float half = 0.5f * (longX ? b.size.x * Mathf.Abs(inst.scale.x) : b.size.z * Mathf.Abs(inst.scale.z));
                Vector3 centre = m.MultiplyPoint3x4(b.center);
                var rng = new System.Random(Key(centre));
                float end = rng.NextDouble() < 0.5 ? 1f : -1f;
                Vector3 at = centre + axis * end * (half + 0.35f);
                if (!Physics.Raycast(at + Vector3.up * 2f, Vector3.down, out RaycastHit ground, 5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
                if (ground.normal.y < 0.8f) continue;
                Vector3 across = Quaternion.Euler(0f, 70f + (float)rng.NextDouble() * 40f, 0f) * axis;
                if (LayFlat(t.prefab, t.scale, ground.point, across, spacing)) done++;
            }
            return done;
        }

        /// <summary>A hammer lying on the anvil of the forge dressing (Interior dressing - Place (forge) first).</summary>
        static int PlaceOnAnvil()
        {
            if (!handTools.TryGetValue("hammer", out var hammer)) return 0;
            GameObject anvil = GameObject.Find(AnvilPath);
            if (anvil == null) { Debug.LogWarning("[Decor] " + AnvilPath + " absent (Interior dressing - Place (forge) d'abord) : pas de marteau posé."); return 0; }
            Renderer[] rs = anvil.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) return 0;
            Bounds b = rs[0].bounds;
            foreach (Renderer r in rs) b.Encapsulate(r.bounds);
            Vector3 top = new Vector3(b.center.x, b.max.y, b.center.z);
            Vector3 along = Quaternion.Euler(0f, 25f, 0f) * Flat(anvil.transform.right);
            return LayFlat(hammer.prefab, hammer.scale, top, along == Vector3.zero ? Vector3.forward : along, 0.3f) ? 1 : 0;
        }

        /// <summary>The instances of <paramref name="propName"/> in the set and the bounds of their part <paramref name="part"/> (prefab space).</summary>
        static IEnumerable<(PathPropSet.Instance, Bounds)> PropParts(string propName, string part)
        {
            int index = -1;
            for (int p = 0; p < set.prefabs.Count; p++) if (set.prefabs[p] != null && set.prefabs[p].name == propName) { index = p; break; }
            if (index < 0 || !TryPartBounds(set.prefabs[index], part, out Bounds b)) yield break;
            for (int i = 0; i < set.InstanceCount; i++)
            {
                PathPropSet.Instance inst = set.Get(i);
                if (inst.prefab == index) yield return (inst, b);
            }
        }

        /// <summary>
        /// Bounds, in prefab root space, of the part named <paramref name="part"/>: its meshes, and its box colliders.
        /// The rustic props name their parts on the collider proxies (Prop_Firewood/Colliders/Block, Hamlet_VegBed/Colliders/Bed,
        /// Hamlet_HideRack/Colliders/Hides: a BoxCollider, no mesh); the meshes alone found nothing there (0 axes, sickles,
        /// scrapers laid on the first run of outils_pnj).
        /// </summary>
        static bool TryPartBounds(GameObject prefab, string part, out Bounds result)
        {
            Bounds acc = default;
            bool found = false;
            Transform root = prefab.transform;
            void Add(Transform t, Bounds local)
            {
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = local.center + Vector3.Scale(local.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 p = root.InverseTransformPoint(t.TransformPoint(corner));
                    if (!found) { acc = new Bounds(p, Vector3.zero); found = true; }
                    else acc.Encapsulate(p);
                }
            }
            foreach (Transform t in prefab.GetComponentsInChildren<Transform>(true))
            {
                if (t.name != part) continue;
                foreach (MeshFilter mf in t.GetComponentsInChildren<MeshFilter>(true))
                    if (mf.sharedMesh != null) Add(mf.transform, mf.sharedMesh.bounds);
                foreach (BoxCollider bc in t.GetComponentsInChildren<BoxCollider>(true))
                    Add(bc.transform, new Bounds(bc.center, bc.size));
            }
            result = acc;
            return found;
        }

        /// <summary>
        /// Lays <paramref name="prefab"/> flat on the surface at <paramref name="surface"/>: its longest side along
        /// <paramref name="along"/> (horizontal), its thinnest side up, its lowest point on the surface, centred over the point.
        /// </summary>
        static bool LayFlat(GameObject prefab, float scale, Vector3 surface, Vector3 along, float spacing)
        {
            along = Flat(along);
            if (prefab == null || along == Vector3.zero) return false;
            foreach (Vector3 p in placed) if ((p - surface).sqrMagnitude < spacing * spacing) return false;
            Bounds b = bounds[prefab];
            Vector3 size = b.size;
            int longest = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
            int thinnest = -1;
            for (int i = 0; i < 3; i++) if (i != longest && (thinnest < 0 || size[i] < size[thinnest])) thinnest = i;
            Vector3 l = Vector3.zero, t = Vector3.zero;
            l[longest] = 1f;
            t[thinnest] = 1f;
            Quaternion r = Quaternion.LookRotation(along, Vector3.up) * Quaternion.Inverse(Quaternion.LookRotation(l, t));
            float minY = float.MaxValue;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                minY = Mathf.Min(minY, (r * (corner * scale)).y);
            }
            Vector3 c = r * (b.center * scale);
            var position = new Vector3(surface.x - c.x, surface.y - minY + 0.005f, surface.z - c.z);
            set.handProps.Add(new PathPropSet.HandProp
            {
                prefab = prefab, flags = 0, story = PathPropSet.NoStory,
                position = position, rotation = r, scale = Vector3.one * scale,
            });
            placed.Add(surface);
            return true;
        }

        // ───────── Geometry ─────────

        /// <summary>Nearest wall around <paramref name="from"/> (8 horizontal rays).</summary>
        static bool TryWallNear(Vector3 from, float range, out RaycastHit wall)
        {
            wall = default;
            float best = float.MaxValue;
            for (int a = 0; a < 8; a++)
            {
                Vector3 d = Quaternion.Euler(0f, a * 45f, 0f) * Vector3.forward;
                if (!Physics.Raycast(from, d, out RaycastHit hit, range, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
                if (Mathf.Abs(hit.normal.y) > 0.3f || hit.distance >= best) continue;
                best = hit.distance;
                wall = hit;
            }
            return best < float.MaxValue;
        }

        /// <summary>The same wall goes on at <paramref name="p"/> (a ray back onto it, same facing).</summary>
        static bool TryWallAt(Vector3 p, Vector3 n, out RaycastHit hit)
        {
            if (!Physics.Raycast(p + n * 0.6f, -n, out hit, 0.9f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return false;
            return Vector3.Dot(Flat(hit.normal), n) > 0.85f;
        }

        /// <summary>
        /// Leans <paramref name="tool"/> on the surface at <paramref name="surface"/> (normal <paramref name="n"/>):
        /// foot on the ground a hand's width out, handle resting on the surface (its top, or the tool's own top on
        /// a high wall), head down, flat along the surface.
        /// </summary>
        static bool Lean(string tool, Vector3 surface, Vector3 n, float spin)
        {
            if (!prefabs.TryGetValue(tool, out GameObject prefab) || n.sqrMagnitude < 0.5f) return false;
            Bounds b = bounds[prefab];
            float height = Mathf.Max(0.3f, b.size.y);
            float gap = height < 1f ? 0.12f : 0.22f;
            Vector3 foot = surface + n * gap;
            if (!Physics.Raycast(new Vector3(foot.x, surface.y + 0.6f, foot.z), Vector3.down, out RaycastHit ground, 4f,
                                 Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return false;
            if (ground.normal.y < 0.8f) return false;   // a step, a slope: not there
            foot = ground.point;
            foreach (Vector3 p in placed) if ((p - foot).sqrMagnitude < MinSpacing * MinSpacing) return false;

            // Where the handle rests: as high as the surface goes, up to the tool's top.
            float rest = height * 0.92f;
            for (float h = rest; h > 0.25f; h -= 0.15f)
            {
                if (Physics.Raycast(foot + Vector3.up * h + n * 0.5f, -n, 0.5f + gap + 0.15f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                { rest = h; break; }
                rest = h - 0.15f;
            }
            if (rest <= 0.25f) return false;
            float tilt = Mathf.Atan2(gap, rest);
            Vector3 up = Vector3.up * Mathf.Cos(tilt) - n * Mathf.Sin(tilt);
            Vector3 along = Vector3.Cross(Vector3.up, n);
            Quaternion r = Quaternion.AngleAxis(spin, up) * Quaternion.LookRotation(Vector3.Cross(along, up), up);
            // the model stands on its lowest point (head at the bottom), sunk 1 cm
            Vector3 position = foot - r * new Vector3(b.center.x, b.min.y, b.center.z) - Vector3.up * 0.01f;
            if (Physics.CheckSphere(foot + up * 0.15f, 0.05f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return false;

            set.handProps.Add(new PathPropSet.HandProp
            {
                prefab = prefab, flags = 0, story = PathPropSet.NoStory,
                position = position, rotation = r, scale = Vector3.one,
            });
            placed.Add(foot);
            return true;
        }

        static Bounds MeshBounds(GameObject prefab)
        {
            var result = new Bounds(Vector3.zero, Vector3.zero);
            bool found = false;
            Transform root = prefab.transform;
            foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                Bounds m = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = m.center + Vector3.Scale(m.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 p = root.InverseTransformPoint(mf.transform.TransformPoint(corner));
                    if (!found) { result = new Bounds(p, Vector3.zero); found = true; }
                    else result.Encapsulate(p);
                }
            }
            return result;
        }

        static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.zero;
        }

        static int Key(Vector3 p) => Mathf.RoundToInt(p.x * 10f) * 73856093 ^ Mathf.RoundToInt(p.z * 10f) * 19349663;
    }
}
