using System.Collections.Generic;
using System.IO;
using System.Text;
using Claudius.EditorTools.Paths;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// A watchtower in every hamlet (BUG-20261217-221230 « une tour par village ? le guetteur anti-raid la nuit »): the
    /// same rustic tower as the guard post's (<c>Poste_Watchtower.prefab</c>, its <see cref="Ladder"/> climbed by the
    /// lookout and the night watcher, NPCRoutine.Lookout.cs / NightWatch.cs), for each <see cref="NPCHamlet"/> that has none
    /// yet (no tall ladder within <see cref="TowerReachMeters"/> of its fire).
    /// Placement, as the passers' tent (PassersTentMenu): at the edge of the hamlet, 10 to 24 m from the fire (15 preferred),
    /// on nearly flat dry ground (legs and ladder foot within <see cref="MaxGroundStep"/>), no collider, tree, house, door,
    /// seat, tent or prop in its footprint, off the paths, out of the way between the fire and each door; the ladder faces
    /// the fire and its foot is on the NavMesh where one is baked.
    /// Re-runnable: the towers placed before (root « HamletWatchtowers ») are removed first; the guard post's own tower is
    /// never touched. Game.unity is saved before (a copy in Library/ClaudiusDev/SceneBackups) and after.
    /// </summary>
    public static class HamletWatchtowerMenu
    {
        const string PrefabPath = "Assets/Prefabs/Props/Rustic/Poste_Watchtower.prefab";
        const string RootName = "HamletWatchtowers";
        const string BackupFolder = "Library/ClaudiusDev/SceneBackups";

        const float RingMin = 10f, RingMax = 32f, RingPreferred = 15f, AngleStep = 15f;
        const float MaxGroundStep = 1.2f;   // placed at the lowest corner: the high-side legs sink up to 1.2 m
        const float DryMargin = 0.35f;
        const float HouseClear = 6f, DoorClear = 5f, PathClear = 3.4f, DoorLineClear = 3f, SeatClear = 3f, PropClear = 2.5f;
        const float TreeClear = 2.5f, TentClear = 4f, TowerSpacing = 25f;
        const float LadderFootOut = Ladder.StandOff + 0.9f;   // where the lookout stands at the foot (NPCRoutine.LookoutFoot)
        /// <summary>A tall ladder this close to the fire is the hamlet's tower (HamletNightWatch.TowerReachMeters).</summary>
        const float TowerReachMeters = 40f;

        [MenuItem("Tools/Claudius/World/Hameaux/Tours de guet - placer", priority = 162)]
        public static void Place()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("[Hamlet] Pas en Play."); return; }
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null) { Debug.LogError("[Hamlet] Prefab de la tour absent : " + PrefabPath); return; }
            Scene scene = SceneManager.GetActiveScene();
            if (scene.name != "Game") { Debug.LogError("[Hamlet] Ouvrir Game.unity (scène active : " + scene.name + ")."); return; }
            if (!SaveFirst(scene, "avant_tours")) return;
            NavMeshDirtyZones.MarkHamlets("tours de guet");

            RemoveRoot();
            Physics.SyncTransforms();
            if (!MeasurePrefab(prefab, out Shape shape)) { Debug.LogError("[Hamlet] La tour n'a pas d'échelle (Ladder) : rien n'est fait."); return; }
            var cx = new Context();
            var root = new GameObject(RootName).transform;
            var hamlets = new List<NPCHamlet>(Object.FindObjectsByType<NPCHamlet>(FindObjectsSortMode.None));
            hamlets.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            var report = new StringBuilder();
            var rebake = new List<string>();
            int placed = 0, already = 0;
            foreach (NPCHamlet hm in hamlets)
            {
                Vector3 fire = hm.Campfire != null ? hm.Campfire.transform.position : hm.GatheringPoint;
                if (HasTower(fire, cx))
                {
                    already++;
                    report.Append("- ").Append(hm.name).Append(" : a déjà une tour de guet\n");
                    continue;
                }
                var rejects = new Dictionary<string, int>();
                if (!FindSpot(hm, fire, shape, cx, rejects, out Vector3 centre, out Quaternion rot))
                {
                    report.Append("- ").Append(hm.name).Append(" : AUCUNE place (").Append(Describe(rejects)).Append(")\n");
                    continue;
                }
                var tower = (GameObject)PrefabUtility.InstantiatePrefab(prefab, root);
                tower.name = "Watchtower_" + hm.name;
                tower.transform.SetPositionAndRotation(centre, rot);
                cx.towers.Add(centre);
                placed++;
                report.Append("- ").Append(hm.name).Append($" : {Flat(centre - fire):F1} m du feu, à ({centre.x:F1}, {centre.y:F1}, {centre.z:F1})\n");
                NavPilotZone zone = NavPilotZone.Find(centre, 0f, false);
                if (zone != null) rebake.Add(zone.HamletId);
            }
            Physics.SyncTransforms();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log($"[Hamlet] Tours de guet : {placed} posée(s), {already} hameau(x) en avaient déjà une, sur {hamlets.Count}. Game.unity sauvée.\n" + report +
                      (rebake.Count > 0 ? "NavMesh à recuire autour de : " + string.Join(", ", rebake.ToArray()) + " (Tools/Claudius/World/Monde/NavMesh - recuire les zones modifiées)."
                                         : "Aucune tour dans un volume de NavMesh cuit : rien à recuire."));
        }

        [MenuItem("Tools/Claudius/World/Hameaux/Tours de guet - retirer", priority = 163)]
        public static void ClearMenu()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("[Hamlet] Pas en Play."); return; }
            Scene scene = SceneManager.GetActiveScene();
            if (scene.name != "Game") { Debug.LogError("[Hamlet] Ouvrir Game.unity."); return; }
            if (!SaveFirst(scene, "avant_retrait_tours")) return;
            NavMeshDirtyZones.MarkHamlets("tours de guet retirées");
            int n = RemoveRoot();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log($"[Hamlet] Tours de guet des hameaux retirées ({n} racine(s)) ; la tour du Poste de garde reste.");
        }

        static int RemoveRoot()
        {
            int n = 0;
            foreach (GameObject go in Object.FindObjectsByType<GameObject>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (go != null && go.transform.parent == null && go.name == RootName) { Object.DestroyImmediate(go); n++; }
            return n;
        }

        static bool SaveFirst(Scene scene, string tag)
        {
            if (scene.isDirty && !EditorSceneManager.SaveScene(scene)) { Debug.LogError("[Hamlet] La scène n'a pas pu être sauvée : rien n'est fait."); return false; }
            try
            {
                Directory.CreateDirectory(BackupFolder);
                string copy = $"{BackupFolder}/{scene.name}_{System.DateTime.Now:yyyyMMdd_HHmmss}_{tag}.unity";
                File.Copy(scene.path, copy, true);
                Debug.Log("[Hamlet] Copie de la scène : " + copy);
            }
            catch (System.Exception e) { Debug.LogWarning("[Hamlet] Copie de sauvegarde impossible : " + e.Message); }
            return true;
        }

        // ───────────────────────── The tower's shape ─────────────────────────

        /// <summary>Footprint of the tower (local, at the ground) and where its ladder's foot and outward side are.</summary>
        struct Shape
        {
            public float halfX, halfZ, radius;
            public Vector3 foot;          // local, the lookout's feet at the foot of the ladder
            public Quaternion toOutward;  // local rotation turning +Z to the ladder's outward side (flat)
        }

        static bool MeasurePrefab(GameObject prefab, out Shape shape)
        {
            shape = default;
            var temp = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            try
            {
                temp.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                Ladder ladder = temp.GetComponentInChildren<Ladder>(true);
                if (ladder == null) return false;
                bool any = false;
                Bounds b = default;
                foreach (Renderer r in temp.GetComponentsInChildren<Renderer>(true))
                {
                    if (!any) { b = r.bounds; any = true; }
                    else b.Encapsulate(r.bounds);
                }
                if (!any) b = new Bounds(Vector3.zero, new Vector3(3.2f, 7f, 3.2f));
                // the ladder leans out of the frame: the frame's footprint is the deck's at most, the legs splay a little
                shape.halfX = Mathf.Max(Mathf.Abs(b.min.x), Mathf.Abs(b.max.x));
                shape.halfZ = Mathf.Max(Mathf.Abs(b.min.z), Mathf.Abs(b.max.z));
                shape.radius = Mathf.Sqrt(shape.halfX * shape.halfX + shape.halfZ * shape.halfZ);
                Vector3 outward = ladder.OutwardWorld;
                outward.y = 0f;
                if (outward.sqrMagnitude < 1e-4f) outward = Vector3.forward;
                outward.Normalize();
                Vector3 foot = ladder.BottomWorld + outward * LadderFootOut;
                foot.y = 0f;
                shape.foot = foot;
                shape.toOutward = Quaternion.FromToRotation(Vector3.forward, outward);
                return true;
            }
            finally { Object.DestroyImmediate(temp); }
        }

        static bool HasTower(Vector3 fire, Context cx)
        {
            foreach (Ladder l in Object.FindObjectsByType<Ladder>(FindObjectsSortMode.None))
                if (l != null && l.Length >= 3.5f && Flat(l.BottomWorld - fire) <= TowerReachMeters) return true;
            foreach (Vector3 t in cx.towers) if (Flat(t - fire) <= TowerReachMeters) return true;
            return false;
        }

        // ───────────────────────── Placement ─────────────────────────

        class Context
        {
            public readonly float water = WorldReliefMenu.FindWaterLevel();
            public readonly CentrelineIndex trails;
            public readonly List<Vector3> props = new List<Vector3>();
            public readonly List<Vector3> seats = new List<Vector3>();
            public readonly List<Vector3> tents = new List<Vector3>();
            public readonly List<Vector3> towers = new List<Vector3>();
            public readonly List<Vector3> trees = new List<Vector3>();
            public readonly List<Vector3> nearTrees = new List<Vector3>();
            public readonly List<Vector3> nearProps = new List<Vector3>();

            public Context()
            {
                var network = Object.FindFirstObjectByType<WorldPathNetwork>();
                trails = network != null
                    ? new CentrelineIndex(new PathSectionSampler(network, PathDressingSettings.LoadOrCreate(), water))
                    : null;
                if (trails == null) Debug.LogWarning("[Hamlet] Pas de WorldPathNetwork : les sentiers ne sont pas évités.");
                var set = AssetDatabase.LoadAssetAtPath<PathPropSet>("Assets/Settings/Hamlets/HamletPropSet.asset");
                if (set != null && set.data != null)
                    for (int o = 0; o + PathPropSet.Stride <= set.data.Length; o += PathPropSet.Stride)
                        props.Add(new Vector3(System.BitConverter.ToSingle(set.data, o + 4), System.BitConverter.ToSingle(set.data, o + 8),
                                              System.BitConverter.ToSingle(set.data, o + 12)));
                if (set != null) foreach (PathPropSet.HandProp h in set.handProps) props.Add(h.position);
                foreach (FireSeat s in Object.FindObjectsByType<FireSeat>(FindObjectsSortMode.None)) seats.Add(s.transform.position);
                foreach (PassersTent t in Object.FindObjectsByType<PassersTent>(FindObjectsSortMode.None)) tents.Add(t.transform.position);
                foreach (Terrain t in Terrain.activeTerrains)
                {
                    TerrainData d = t.terrainData;
                    if (d == null) continue;
                    Vector3 o = t.transform.position, size = d.size;
                    foreach (TreeInstance ti in d.treeInstances)
                        trees.Add(new Vector3(o.x + ti.position.x * size.x, o.y + ti.position.y * size.y, o.z + ti.position.z * size.z));
                }
            }
        }

        static bool FindSpot(NPCHamlet hm, Vector3 fire, Shape shape, Context cx, Dictionary<string, int> rejects, out Vector3 centre, out Quaternion rot)
        {
            centre = Vector3.zero;
            rot = Quaternion.identity;
            var candidates = new List<Vector3>();
            float offset = (Hash(hm.name) & 0xffff) / 65535f * AngleStep;
            for (float r = RingMin; r <= RingMax; r += 1f)
                for (float a = 0f; a < 360f; a += AngleStep)
                {
                    float rad = (a + offset) * Mathf.Deg2Rad;
                    candidates.Add(new Vector3(fire.x + Mathf.Cos(rad) * r, 0f, fire.z + Mathf.Sin(rad) * r));
                }
            candidates.Sort((p, q) => Mathf.Abs(Flat(p - fire) - RingPreferred).CompareTo(Mathf.Abs(Flat(q - fire) - RingPreferred)));
            float reach = RingMax + shape.radius + 6f;
            cx.nearTrees.Clear();
            foreach (Vector3 t in cx.trees) if (Flat(t - fire) <= reach) cx.nearTrees.Add(t);
            cx.nearProps.Clear();
            foreach (Vector3 t in cx.props) if (Flat(t - fire) <= reach) cx.nearProps.Add(t);

            foreach (Vector3 c in candidates)
            {
                Vector3 toFire = fire - c;
                toFire.y = 0f;
                // the ladder's outward side toward the fire: the watcher climbs from the hamlet's side
                Quaternion q = Quaternion.LookRotation(toFire.normalized, Vector3.up) * Quaternion.Inverse(shape.toOutward);
                string why = Check(hm, fire, c, q, shape, cx, out float y);
                if (why != null) { rejects[why] = rejects.TryGetValue(why, out int n) ? n + 1 : 1; continue; }
                centre = new Vector3(c.x, y, c.z);
                rot = q;
                return true;
            }
            return false;
        }

        /// <summary>Null when the spot is good (<paramref name="y"/> = ground height for the tower's base), else why not.</summary>
        static string Check(NPCHamlet hm, Vector3 fire, Vector3 c, Quaternion q, Shape shape, Context cx, out float y)
        {
            y = 0f;
            float min = float.MaxValue, max = float.MinValue;
            foreach (Vector3 local in new[]
            {
                new Vector3(-shape.halfX, 0f, -shape.halfZ), new Vector3(shape.halfX, 0f, -shape.halfZ),
                new Vector3(-shape.halfX, 0f, shape.halfZ), new Vector3(shape.halfX, 0f, shape.halfZ), Vector3.zero, shape.foot
            })
            {
                Vector3 p = c + q * local;
                float h = Height(p.x, p.z);
                if (h < -50f) return "hors du terrain";
                if (h < cx.water + DryMargin) return "eau";
                min = Mathf.Min(min, h);
                max = Mathf.Max(max, h);
            }
            if (max - min > MaxGroundStep) return "pente";
            y = min;   // no leg in the air; the high side sinks a little

            float r = shape.radius * 0.75f;   // the bounds' corners (roof, ladder) are wider than the legs
            Vector3 footWorld = c + q * shape.foot;
            foreach (NPCHome home in hm.Homes)
            {
                if (home == null) continue;
                if (SegmentDistance(c, fire, home.Door) < DoorLineClear + r) return "passage feu-porte";
                if (SegmentDistance(footWorld, fire, home.Door) < DoorLineClear) return "passage feu-porte";
                if (Flat(home.Door - c) < DoorClear + r) return "porte";
            }
            foreach (NPCHome home in Object.FindObjectsByType<NPCHome>(FindObjectsSortMode.None))
                if (home != null && Flat(home.transform.position - c) < HouseClear + r) return "maison";
            if (cx.trails != null && (cx.trails.Distance(c.x, c.z, PathClear + r + 1f) < PathClear + r
                                      || cx.trails.Distance(footWorld.x, footWorld.z, PathClear + 1f) < PathClear * 0.5f)) return "sentier";
            foreach (Vector3 s in cx.seats) if (Flat(s - c) < SeatClear + r) return "siège";
            foreach (Vector3 p in cx.nearProps) if (Flat(p - c) < PropClear + r || Flat(p - footWorld) < 1.2f) return "décor du hameau";
            foreach (Vector3 t in cx.nearTrees) if (Flat(t - c) < TreeClear + r || Flat(t - footWorld) < 1.5f) return "arbre";
            foreach (Vector3 t in cx.tents) if (Flat(t - c) < TentClear + r) return "tente des passants";
            foreach (Vector3 t in cx.towers) if (Flat(t - c) < TowerSpacing) return "autre tour";

            // anything solid in the frame's footprint and at the foot of the ladder, the terrain aside
            Vector3 half = new Vector3(shape.halfX + 0.3f, 3f, shape.halfZ + 0.3f);
            if (Blocked(new Vector3(c.x, y + 3.2f, c.z), half, q)) return "obstacle";
            if (Blocked(new Vector3(footWorld.x, y + 1.1f, footWorld.z), new Vector3(0.6f, 0.9f, 0.6f), q)) return "obstacle au pied de l'échelle";

            // the ladder's foot on the NavMesh, where one is baked here
            Vector3 foot = new Vector3(footWorld.x, Height(footWorld.x, footWorld.z), footWorld.z);
            if (NavMesh.SamplePosition(foot, out NavMeshHit _, 30f, NavMesh.AllAreas)
                && !NavMesh.SamplePosition(foot, out _, 0.8f, NavMesh.AllAreas))
                return "pied de l'échelle hors NavMesh";
            return null;
        }

        static bool Blocked(Vector3 centre, Vector3 half, Quaternion q)
        {
            foreach (Collider col in Physics.OverlapBox(centre, half, q, ~0, QueryTriggerInteraction.Ignore))
            {
                if (col == null || col is TerrainCollider) continue;
                if (col.GetComponentInParent<NPC>() != null || col.GetComponentInParent<PlayerControllerCC>() != null) continue;
                return true;
            }
            return false;
        }

        static string Describe(Dictionary<string, int> rejects)
        {
            var parts = new List<string>();
            foreach (KeyValuePair<string, int> kv in rejects) parts.Add(kv.Key + " " + kv.Value);
            return string.Join(", ", parts.ToArray());
        }

        static float SegmentDistance(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector2 P = new Vector2(p.x, p.z), A = new Vector2(a.x, a.z), B = new Vector2(b.x, b.z);
            Vector2 ab = B - A;
            float t = ab.sqrMagnitude < 1e-4f ? 0f : Mathf.Clamp01(Vector2.Dot(P - A, ab) / ab.sqrMagnitude);
            return Vector2.Distance(P, A + ab * t);
        }

        static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }

        static float Height(float x, float z)
        {
            foreach (Terrain t in Terrain.activeTerrains)
            {
                Vector3 o = t.transform.position, s = t.terrainData.size;
                if (x >= o.x && x <= o.x + s.x && z >= o.z && z <= o.z + s.z) return t.SampleHeight(new Vector3(x, 0f, z)) + o.y;
            }
            return -100f;
        }

        static int Hash(string s)
        {
            unchecked
            {
                int h = 23;
                foreach (char ch in s) h = h * 31 + ch;
                return h & 0x7fffffff;
            }
        }
    }
}
