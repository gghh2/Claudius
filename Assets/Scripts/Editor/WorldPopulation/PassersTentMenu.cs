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
    /// The passers' tent of every hamlet (BUG-20261217-213437, <see cref="PassersTent"/>).
    ///   - Build prefab: a canvas wall tent (3.2 × 3.6 m, walls 1.15 m, ridge 2.35 m), open at the front, on two
    ///     pairs of crossed poles and a ridge pole, guy ropes and stakes; inside, two berths (straw mattress, fur
    ///     blanket, rolled pillow). Simple shapes and flat URP materials (Assets/Materials/PassersTent/), the canvas
    ///     a mesh asset; colliders on the walls only (the opening and the inside stay walkable). Re-runnable: the
    ///     prefab is rebuilt at the same path (its GUID kept, scene instances follow).
    ///   - Place in hamlets: one tent per <see cref="NPCHamlet"/>, 7 to 16 m from its fire, its opening toward the fire,
    ///     on a clear and nearly flat spot (no collider, no tree, no water), away from the houses and their doors, off
    ///     the paths, out of the way between the fire and each door, its opening on the NavMesh where one is baked.
    ///     Re-runnable: the previous tents (root « PassersTents ») are removed first. Game.unity is saved before (a copy
    ///     kept in Library/ClaudiusDev/SceneBackups) and after.
    ///   - Clear: removes the tents (scene saved the same way).
    /// </summary>
    public static class PassersTentMenu
    {
        const string PrefabPath = "Assets/Prefabs/Props/Rustic/Hamlet_PassersTent.prefab";
        const string ModelDir = "Assets/Models/Props/Rustic/Hamlet_PassersTent";
        const string MeshPath = ModelDir + "/Hamlet_PassersTent_Canvas.asset";
        const string MatDir = "Assets/Materials/PassersTent";
        const string RootName = "PassersTents";
        const string BackupFolder = "Library/ClaudiusDev/SceneBackups";

        // Tent, local metres: +Z = the opening, origin on the ground at the centre.
        const float HalfW = 1.6f, HalfL = 1.8f, WallH = 1.15f, RidgeH = 2.35f, Eave = 0.2f, Buried = 0.35f, RoofOverhang = 0.12f;
        static readonly float[] BerthX = { -0.78f, 0.78f };
        const float BerthZ = -0.1f, MattressL = 1.95f, MattressW = 0.78f;
        /// <summary>
        /// Facing of a sleeper before lying down (+Z of the berth). The UAL IdleToLay clip sits then lies back: facing the
        /// opening, the head ends toward the back wall, on the pillow. If the clip lies the other way, set 180 and rebuild.
        /// </summary>
        const float BerthYaw = 0f;
        const float EntranceOut = 0.6f;   // entrance point beyond the opening

        // Placement.
        const float RingMin = 7f, RingMax = 24f, RingPreferred = 9f, AngleStep = 15f;
        const float FootprintRadius = 2.6f;   // tent + ropes, around its centre
        const float MaxGroundStep = 0.65f;     // highest - lowest corner (walls buried 0.35 m below the mean height)
        const float DryMargin = 0.35f;         // above the water level
        const float HouseClear = 5.5f, DoorClear = 4.5f, PathClear = 3.4f, DoorLineClear = 3f, SeatClear = 3.4f, PropClear = 2.8f;
        const float TreeClear = 3f;

        // ───────────────────────── Prefab ─────────────────────────

        [MenuItem("Tools/Claudius/World/Prefabs et réexports/Tente des passants - construire le prefab", priority = 303)]
        public static void BuildPrefab()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("[Hamlet] Pas en Play."); return; }
            EnsureFolder("Assets/Prefabs/Props/Rustic");
            EnsureFolder(ModelDir);
            EnsureFolder(MatDir);

            Material canvas = LitMaterial("PassersTent_Canvas", new Color(0.63f, 0.57f, 0.45f), 0.06f);
            Material wood = LitMaterial("PassersTent_Wood", new Color(0.36f, 0.27f, 0.18f), 0.12f);
            Material rope = LitMaterial("PassersTent_Rope", new Color(0.55f, 0.48f, 0.36f), 0.04f);
            Material straw = LitMaterial("PassersTent_Straw", new Color(0.58f, 0.49f, 0.32f), 0.04f);
            Material fur = LitMaterial("PassersTent_Fur", new Color(0.31f, 0.24f, 0.18f), 0.03f);
            Material wool = LitMaterial("PassersTent_Wool", new Color(0.47f, 0.42f, 0.35f), 0.05f);
            Mesh canvasMesh = SaveMesh(BuildCanvasMesh(), MeshPath);

            var root = new GameObject("Hamlet_PassersTent");
            try
            {
                var model = new GameObject("Model").transform;
                model.SetParent(root.transform, false);

                var cloth = new GameObject("Canvas");
                cloth.transform.SetParent(model, false);
                cloth.AddComponent<MeshFilter>().sharedMesh = canvasMesh;
                var mr = cloth.AddComponent<MeshRenderer>();
                mr.sharedMaterial = canvas;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;

                // Front flaps rolled and tied back on each side of the opening.
                for (int s = -1; s <= 1; s += 2)
                    Pole(model, "Flap", canvas, new Vector3(s * (HalfW - 0.14f), 0.05f, HalfL + 0.06f), new Vector3(s * (HalfW - 0.14f), WallH + 0.2f, HalfL + 0.06f), 0.085f);

                // Crossed poles at both ends, the ridge pole resting in the cross.
                foreach (float z in new[] { HalfL + 0.12f, -HalfL - 0.12f })
                    for (int s = -1; s <= 1; s += 2)
                        Pole(model, "Shear", wood, new Vector3(s * 0.8f, -0.15f, z), new Vector3(-s * 0.16f, RidgeH + 0.24f, z), 0.045f);
                Pole(model, "Ridge", wood, new Vector3(0f, RidgeH + 0.05f, -HalfL - 0.35f), new Vector3(0f, RidgeH + 0.05f, HalfL + 0.35f), 0.05f);

                // Guy ropes from the eave corners and the back of the ridge, to stakes.
                Vector3 eaveDir = new Vector3(HalfW, WallH - RidgeH, 0f).normalized;
                for (int s = -1; s <= 1; s += 2)
                    foreach (float z in new[] { HalfL - 0.1f, -HalfL + 0.1f })
                    {
                        Vector3 eave = new Vector3(s * HalfW, WallH, z) + new Vector3(s * eaveDir.x, eaveDir.y, 0f) * Eave;
                        Vector3 stake = new Vector3(s * (HalfW + 1.0f), 0.12f, z + Mathf.Sign(z) * 0.25f);
                        Pole(model, "Rope", rope, eave, stake, 0.01f);
                        Pole(model, "Stake", wood, stake + Vector3.down * 0.25f, stake + Vector3.up * 0.06f, 0.025f);
                    }
                Vector3 backStake = new Vector3(0f, 0.12f, -HalfL - 1.5f);
                Pole(model, "Rope", rope, new Vector3(0f, RidgeH + 0.05f, -HalfL - 0.3f), backStake, 0.01f);
                Pole(model, "Stake", wood, backStake + Vector3.down * 0.25f, backStake + Vector3.up * 0.06f, 0.025f);

                // Berths: straw mattress, fur blanket over the feet half, rolled pillow at the back.
                var berths = new Transform[BerthX.Length];
                for (int i = 0; i < BerthX.Length; i++)
                {
                    var bedding = new GameObject("Bedding_" + (i + 1)).transform;
                    bedding.SetParent(model, false);
                    bedding.localPosition = new Vector3(BerthX[i], 0f, BerthZ);
                    Block(bedding, "Mattress", straw, new Vector3(0f, 0.06f, 0f), Vector3.zero, new Vector3(MattressW, 0.12f, MattressL));
                    Block(bedding, "Blanket", fur, new Vector3(0.02f, 0.14f, 0.3f), new Vector3(0f, i == 0 ? 4f : -5f, 0f), new Vector3(MattressW * 0.95f, 0.045f, 1.15f));
                    GameObject pillow = Shape(bedding, PrimitiveType.Cylinder, "Pillow", wool);
                    pillow.transform.localPosition = new Vector3(0f, 0.18f, -(MattressL * 0.5f - 0.2f));
                    pillow.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                    pillow.transform.localScale = new Vector3(0.18f, 0.3f, 0.18f);

                    var berth = new GameObject("Berth_" + (i + 1)).transform;
                    berth.SetParent(root.transform, false);
                    berth.localPosition = new Vector3(BerthX[i], 0f, BerthZ);
                    berth.localRotation = Quaternion.Euler(0f, BerthYaw, 0f);
                    berths[i] = berth;
                }
                var entrance = new GameObject("Entrance").transform;
                entrance.SetParent(root.transform, false);
                entrance.localPosition = new Vector3(0f, 0f, HalfL + EntranceOut);

                // Walls only: the opening and the inside stay free (an NPC walks to the opening, the player walks in).
                var cols = new GameObject("Colliders").transform;
                cols.SetParent(root.transform, false);
                for (int s = -1; s <= 1; s += 2)
                    Box(cols, "Wall_Side", new Vector3(s * HalfW, WallH * 0.5f, 0f), new Vector3(0.08f, WallH, HalfL * 2f));
                Box(cols, "Wall_Back", new Vector3(0f, WallH * 0.5f, -HalfL), new Vector3(HalfW * 2f, WallH, 0.08f));

                root.AddComponent<PassersTent>().Setup(berths, entrance, null);
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally { Object.DestroyImmediate(root); }
            AssetDatabase.SaveAssets();
            Debug.Log("[Hamlet] Tente des passants : prefab " + PrefabPath + " (2 couchages).");
        }

        static Mesh BuildCanvasMesh()
        {
            var b = new MeshBuild();
            Vector3 eaveDir = new Vector3(HalfW, WallH - RidgeH, 0f).normalized;
            float zb = -HalfL - RoofOverhang, zf = HalfL + RoofOverhang;
            for (int s = -1; s <= 1; s += 2)
            {
                // side wall
                b.Quad(new Vector3(s * HalfW, -Buried, -HalfL), new Vector3(s * HalfW, -Buried, HalfL),
                       new Vector3(s * HalfW, WallH, HalfL), new Vector3(s * HalfW, WallH, -HalfL));
                // roof slope, past the wall (eave) and past both gables
                Vector3 eave = new Vector3(s * HalfW, WallH, 0f) + new Vector3(s * eaveDir.x, eaveDir.y, 0f) * Eave;
                b.Quad(new Vector3(eave.x, eave.y, zb), new Vector3(eave.x, eave.y, zf),
                       new Vector3(0f, RidgeH, zf), new Vector3(0f, RidgeH, zb));
            }
            // back wall and gable, front gable over the opening
            b.Quad(new Vector3(-HalfW, -Buried, -HalfL), new Vector3(HalfW, -Buried, -HalfL),
                   new Vector3(HalfW, WallH, -HalfL), new Vector3(-HalfW, WallH, -HalfL));
            b.Tri(new Vector3(-HalfW, WallH, -HalfL), new Vector3(HalfW, WallH, -HalfL), new Vector3(0f, RidgeH, -HalfL));
            b.Tri(new Vector3(-HalfW, WallH, HalfL), new Vector3(HalfW, WallH, HalfL), new Vector3(0f, RidgeH, HalfL));
            // the opening's valance: a strip of canvas from the wall height down a little
            b.Quad(new Vector3(-HalfW, WallH - 0.18f, HalfL), new Vector3(HalfW, WallH - 0.18f, HalfL),
                   new Vector3(HalfW, WallH, HalfL), new Vector3(-HalfW, WallH, HalfL));
            return b.ToMesh("Hamlet_PassersTent_Canvas");
        }

        /// <summary>Double-sided flat-shaded triangles, planar UVs in metres.</summary>
        class MeshBuild
        {
            readonly List<Vector3> v = new List<Vector3>();
            readonly List<Vector2> uv = new List<Vector2>();
            readonly List<int> t = new List<int>();

            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) { Tri(a, b, c); Tri(a, c, d); }

            public void Tri(Vector3 a, Vector3 b, Vector3 c)
            {
                Vector3 n = Vector3.Cross(b - a, c - a).normalized;
                Vector3 u = (b - a).normalized, w = Vector3.Cross(n, u);
                Add(a, b, c, u, w);
                Add(a, c, b, u, w);   // back face
            }

            void Add(Vector3 a, Vector3 b, Vector3 c, Vector3 u, Vector3 w)
            {
                int i = v.Count;
                foreach (Vector3 p in new[] { a, b, c })
                {
                    v.Add(p);
                    uv.Add(new Vector2(Vector3.Dot(p, u), Vector3.Dot(p, w)) * 0.5f);
                }
                t.Add(i); t.Add(i + 1); t.Add(i + 2);
            }

            public Mesh ToMesh(string name)
            {
                var m = new Mesh { name = name };
                m.SetVertices(v);
                m.SetUVs(0, uv);
                m.SetTriangles(t, 0);
                m.RecalculateNormals();
                m.RecalculateTangents();
                m.RecalculateBounds();
                return m;
            }
        }

        /// <summary>Writes the mesh at <paramref name="path"/>: an existing asset is updated through the Mesh API (never CopySerialized).</summary>
        static Mesh SaveMesh(Mesh built, string path)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(built, path);
                return built;
            }
            existing.Clear();
            existing.SetVertices(built.vertices);
            existing.SetUVs(0, built.uv);
            existing.SetTriangles(built.triangles, 0);
            existing.SetNormals(built.normals);
            existing.SetTangents(built.tangents);
            existing.RecalculateBounds();
            existing.UploadMeshData(false);
            EditorUtility.SetDirty(existing);
            Object.DestroyImmediate(built);
            return existing;
        }

        static Material LitMaterial(string name, Color color, float smoothness)
        {
            string path = MatDir + "/" + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                Shader lit = Shader.Find("Universal Render Pipeline/Lit");
                m = new Material(lit != null ? lit : Shader.Find("Standard"));
                AssetDatabase.CreateAsset(m, path);
            }
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Smoothness", smoothness);
            m.SetFloat("_Metallic", 0f);
            EditorUtility.SetDirty(m);
            return m;
        }

        static GameObject Shape(Transform parent, PrimitiveType type, string name, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }

        static void Block(Transform parent, string name, Material mat, Vector3 pos, Vector3 euler, Vector3 size)
        {
            GameObject go = Shape(parent, PrimitiveType.Cube, name, mat);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(euler);
            go.transform.localScale = size;
        }

        /// <summary>A cylinder from <paramref name="a"/> to <paramref name="b"/> (local), of radius <paramref name="radius"/>.</summary>
        static void Pole(Transform parent, string name, Material mat, Vector3 a, Vector3 b, float radius)
        {
            GameObject go = Shape(parent, PrimitiveType.Cylinder, name, mat);
            Vector3 d = b - a;
            go.transform.localPosition = (a + b) * 0.5f;
            go.transform.localRotation = Quaternion.FromToRotation(Vector3.up, d.normalized);
            go.transform.localScale = new Vector3(radius * 2f, d.magnitude * 0.5f, radius * 2f);
        }

        static void Box(Transform parent, string name, Vector3 center, Vector3 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var c = go.AddComponent<BoxCollider>();
            c.center = center;
            c.size = size;
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        // ───────────────────────── Placement ─────────────────────────

        [MenuItem("Tools/Claudius/World/Hameaux/Tente des passants - placer", priority = 200)]
        public static void Place()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("[Hamlet] Pas en Play."); return; }
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null) { Debug.LogError("[Hamlet] Prefab absent : lancer d'abord « Prefabs et réexports/Tente des passants - construire le prefab »."); return; }
            Scene scene = SceneManager.GetActiveScene();
            if (scene.name != "Game") { Debug.LogError("[Hamlet] Ouvrir Game.unity (scène active : " + scene.name + ")."); return; }
            if (!SaveFirst(scene, "avant_tentes")) return;
            NavMeshDirtyZones.MarkHamlets("tentes des passants");

            RemoveRoot();
            Physics.SyncTransforms();
            var context = new Context();
            var root = new GameObject(RootName).transform;
            var hamlets = new List<NPCHamlet>(Object.FindObjectsByType<NPCHamlet>(FindObjectsSortMode.None));
            hamlets.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            var report = new StringBuilder();
            int placedCount = 0;
            foreach (NPCHamlet hm in hamlets)
            {
                Vector3 fire = hm.Campfire != null ? hm.Campfire.transform.position : hm.GatheringPoint;
                var rejects = new Dictionary<string, int>();
                if (!FindSpot(hm, fire, context, rejects, out Vector3 centre, out Quaternion rot))
                {
                    report.Append("- ").Append(hm.name).Append(" : AUCUNE place (").Append(Describe(rejects)).Append(")\n");
                    continue;
                }
                var tent = (GameObject)PrefabUtility.InstantiatePrefab(prefab, root);
                tent.name = "PassersTent_" + hm.name;
                tent.transform.SetPositionAndRotation(centre, rot);
                SnapBedding(tent.transform);
                PassersTent pt = tent.GetComponent<PassersTent>();
                if (pt != null) { pt.Setup(null, null, hm); EditorUtility.SetDirty(pt); }
                context.placedTents.Add(centre);
                placedCount++;
                report.Append("- ").Append(hm.name).Append($" : {Flat(centre - fire):F1} m du feu, à ({centre.x:F1}, {centre.y:F1}, {centre.z:F1})\n");
            }
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log($"[Hamlet] Tentes des passants : {placedCount}/{hamlets.Count} hameau(x), Game.unity sauvée.\n" + report +
                      "NavMesh : blocs des hameaux marqués à recuire (Tools/Claudius/World/Monde/NavMesh - recuire les zones modifiées).");
        }

        [MenuItem("Tools/Claudius/World/Hameaux/Tente des passants - retirer", priority = 201)]
        public static void ClearMenu()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("[Hamlet] Pas en Play."); return; }
            Scene scene = SceneManager.GetActiveScene();
            if (!SaveFirst(scene, "avant_retrait_tentes")) return;
            NavMeshDirtyZones.MarkHamlets("tentes des passants retirées");
            int n = RemoveRoot();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log($"[Hamlet] Tentes des passants retirées ({n} racine(s)).");
        }

        static int RemoveRoot()
        {
            int n = 0;
            foreach (GameObject go in Object.FindObjectsByType<GameObject>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (go != null && go.transform.parent == null && go.name == RootName) { Object.DestroyImmediate(go); n++; }
            return n;
        }

        /// <summary>Game.unity saved when dirty, and a copy of the file kept, before any change.</summary>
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

        /// <summary>Mattresses and berth points on the ground under them (the tent stands on the mean height).</summary>
        static void SnapBedding(Transform tent)
        {
            foreach (Transform t in tent.GetComponentsInChildren<Transform>(true))
            {
                if (!t.name.StartsWith("Bedding_") && !t.name.StartsWith("Berth_") && t.name != "Entrance") continue;
                Vector3 p = t.position;
                p.y = Height(p.x, p.z);
                t.position = p;
            }
        }

        class Context
        {
            public readonly float water = WorldReliefMenu.FindWaterLevel();
            public readonly CentrelineIndex trails;
            public readonly List<Vector3> props = new List<Vector3>();
            public readonly List<Vector3> seats = new List<Vector3>();
            public readonly List<Vector3> placedTents = new List<Vector3>();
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

        static bool FindSpot(NPCHamlet hm, Vector3 fire, Context cx, Dictionary<string, int> rejects, out Vector3 centre, out Quaternion rot)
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
            // what lies around this hamlet only (the world has many trees)
            float reach = RingMax + 6f;
            cx.nearTrees.Clear();
            foreach (Vector3 t in cx.trees) if (Flat(t - fire) <= reach) cx.nearTrees.Add(t);
            cx.nearProps.Clear();
            foreach (Vector3 t in cx.props) if (Flat(t - fire) <= reach) cx.nearProps.Add(t);

            foreach (Vector3 c in candidates)
            {
                Vector3 toFire = fire - c;
                toFire.y = 0f;
                Quaternion q = Quaternion.LookRotation(toFire.normalized, Vector3.up);
                string why = Check(hm, fire, c, q, cx, out float y);
                if (why != null) { rejects[why] = rejects.TryGetValue(why, out int n) ? n + 1 : 1; continue; }
                centre = new Vector3(c.x, y, c.z);
                rot = q;
                return true;
            }
            return false;
        }

        /// <summary>Null when the spot is good (<paramref name="y"/> = ground height for the tent), else why not.</summary>
        static string Check(NPCHamlet hm, Vector3 fire, Vector3 c, Quaternion q, Context cx, out float y)
        {
            y = 0f;
            // ground: nearly flat, dry, on the terrain
            float min = float.MaxValue, max = float.MinValue, sum = 0f;
            int count = 0;
            foreach (Vector3 local in new[]
            {
                new Vector3(-HalfW, 0f, -HalfL), new Vector3(HalfW, 0f, -HalfL), new Vector3(-HalfW, 0f, HalfL),
                new Vector3(HalfW, 0f, HalfL), Vector3.zero, new Vector3(0f, 0f, HalfL + EntranceOut + 0.5f)
            })
            {
                Vector3 p = c + q * local;
                float h = Height(p.x, p.z);
                if (h < -50f) return "hors du terrain";
                if (h < cx.water + DryMargin) return "eau";
                min = Mathf.Min(min, h); max = Mathf.Max(max, h);
                if (count < 5) { sum += h; count++; }
            }
            if (max - min > MaxGroundStep) return "pente";
            y = sum / count;

            // houses, doors, the way from the fire to each door
            foreach (NPCHome home in hm.Homes)
            {
                if (home == null) continue;
                if (Flat(home.transform.position - c) < HouseClear) return "maison";
                if (Flat(home.Door - c) < DoorClear) return "porte";
                if (SegmentDistance(c, fire, home.Door) < DoorLineClear) return "passage feu-porte";
            }
            foreach (NPCHome home in Object.FindObjectsByType<NPCHome>(FindObjectsSortMode.None))
                if (home != null && Flat(home.transform.position - c) < HouseClear) return "maison";
            if (cx.trails != null && cx.trails.Distance(c.x, c.z, PathClear + 1f) < PathClear) return "sentier";
            foreach (Vector3 s in cx.seats) if (Flat(s - c) < SeatClear) return "siège du feu";
            foreach (Vector3 p in cx.nearProps) if (Flat(p - c) < PropClear) return "décor du hameau";
            foreach (Vector3 t in cx.nearTrees) if (Flat(t - c) < TreeClear) return "arbre";
            foreach (Vector3 t in cx.placedTents) if (Flat(t - c) < FootprintRadius * 2f) return "autre tente";

            // anything solid in the footprint (props, buildings, rocks), the terrain aside
            Vector3 boxCentre = new Vector3(c.x, y + 1.3f, c.z) + q * new Vector3(0f, 0f, 0.4f);
            Vector3 half = new Vector3(HalfW + 1.0f, 1.1f, HalfL + 0.9f);
            foreach (Collider col in Physics.OverlapBox(boxCentre, half, q, ~0, QueryTriggerInteraction.Ignore))
            {
                if (col == null || col is TerrainCollider) continue;
                if (col.GetComponentInParent<NPC>() != null || col.GetComponentInParent<PlayerControllerCC>() != null) continue;
                if (col.GetComponentInParent<PassersTent>() != null) continue;
                return "obstacle";
            }

            // the opening on the NavMesh, where one is baked here
            Vector3 entrance = new Vector3(c.x, y, c.z) + q * new Vector3(0f, 0f, HalfL + EntranceOut);
            if (NavMesh.SamplePosition(entrance, out NavMeshHit _, 30f, NavMesh.AllAreas)
                && !NavMesh.SamplePosition(entrance, out _, 0.8f, NavMesh.AllAreas))
                return "entrée hors NavMesh";
            return null;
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
