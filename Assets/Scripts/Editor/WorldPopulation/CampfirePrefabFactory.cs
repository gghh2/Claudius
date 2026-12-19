using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// Builds the village campfire prefab (the project has no fire asset):
    /// ring of real stones (RealStone_*), leaning branches (RealStick_*), the shared procedural fire (<see cref="FireVfxFactory"/>),
    /// empty crackle AudioSource, small collider, and the <see cref="Campfire"/>
    /// component. Built once; edit the prefab freely afterwards, or rebuild it from the menu.
    /// <see cref="Redress"/> only swaps the stones and the logs of the existing prefab: the fire, the
    /// light, the sound, the collider and the component keep whatever was tuned by hand.
    /// </summary>
    public static class CampfirePrefabFactory
    {
        const string Folder = "Assets/Prefabs/World/Campfire";
        const string PrefabPath = Folder + "/Campfire.prefab";
        const string NatureFolder = "Assets/Prefabs/Props/Nature/";
        const int StoneModels = 6, StickModels = 9;   // RealStone_1..6, RealStick_1..9
        const float RingRadius = 0.8f;

        [MenuItem("Tools/Claudius/World/Archives (ponctuel)/Feu de camp - rhabiller pierres et bûches (garde feu, lumière, collision)", priority = 503)]
        static void RedressMenu() { Debug.Log("[WorldPop] " + Redress()); }

        /// <summary>
        /// Replaces the Stone_* and Log_* children of the existing prefab by the current dressing, in
        /// place: nothing else in the prefab is touched. Scene instances and the crafted campfire
        /// (CraftingAssets) follow, as they are instances of this prefab.
        /// </summary>
        public static string Redress()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) == null) return "Campfire prefab missing: use Prefabs et réexports/Feu de camp - reconstruire le prefab.";
            Material logMat = FireVfxFactory.LitMaterial(Folder, "Campfire_Logs", new Color(0.23f, 0.14f, 0.08f));
            GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
            try
            {
                int removed = 0;
                for (int i = root.transform.childCount - 1; i >= 0; i--)
                {
                    Transform child = root.transform.GetChild(i);
                    if (!child.name.StartsWith("Stone_") && !child.name.StartsWith("Log_")) continue;
                    Object.DestroyImmediate(child.gameObject);
                    removed++;
                }
                AddStones(root.transform, root.scene);
                AddLogs(root.transform, logMat, root.scene);
                // Dressing first, as the factory builds it: the fire, light and sound keep their order after it.
                int dressing = 0;
                for (int i = 0; i < root.transform.childCount; i++)
                {
                    Transform child = root.transform.GetChild(i);
                    if (child.name.StartsWith("Stone_") || child.name.StartsWith("Log_")) child.SetSiblingIndex(dressing++);
                }
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                return "Campfire redressed: " + removed + " old pieces removed, " + dressing + " placed (" + PrefabPath + ").";
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        [MenuItem("Tools/Claudius/World/Prefabs et réexports/Feu de camp - reconstruire le prefab", priority = 304)]
        static void RebuildMenu()
        {
            GameObject prefab = Build();
            Selection.activeObject = prefab;
            EditorGUIUtility.PingObject(prefab);
        }

        public static GameObject LoadOrCreate()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            return prefab != null ? prefab : Build();
        }

        public static GameObject Build()
        {
            Vegetation.TerrainPrototypeBaker.EnsureFolder(Folder);
            Material logMat = FireVfxFactory.LitMaterial(Folder, "Campfire_Logs", new Color(0.23f, 0.14f, 0.08f));

            // Built in a preview scene: the open scene is never touched.
            Scene preview = EditorSceneManager.NewPreviewScene();
            try
            {
                var root = new GameObject("Campfire");
                SceneManager.MoveGameObjectToScene(root, preview);

                var collider = root.AddComponent<CapsuleCollider>();
                collider.radius = 0.85f;
                collider.height = 1.2f;
                collider.center = new Vector3(0f, 0.6f, 0f);

                AddStones(root.transform, preview);
                AddLogs(root.transform, logMat, preview);

                FireVfxFactory.Fire fire = FireVfxFactory.Build(root.transform, Vector3.zero, FireVfxFactory.Style.Campfire);
                Light light = FireVfxFactory.FireLight(root.transform, new Vector3(0f, 0.8f, 0f), 11f, 2.2f);
                AudioSource audio = FireVfxFactory.Crackle(root.transform, new Vector3(0f, 0.4f, 0f), 22f, 0.7f);

                root.AddComponent<Campfire>().Configure(fire.Flames, fire.Smoke, fire.Embers, light, audio);
                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                Debug.Log("[WorldPop] Campfire prefab built: " + PrefabPath);
                return prefab;
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(preview);
            }
        }

        /// <summary>Ring of nine real stones, each fitted to a hand-carried size and half sunk.</summary>
        static void AddStones(Transform parent, Scene scene)
        {
            const int count = 9;
            for (int i = 0; i < count; i++)
            {
                float a = i * Mathf.PI * 2f / count;
                var stone = AssetDatabase.LoadAssetAtPath<GameObject>(NatureFolder + "RealStone_" + (i % StoneModels + 1) + ".prefab");
                GameObject s = stone != null
                    ? (GameObject)PrefabUtility.InstantiatePrefab(stone, scene)
                    : GameObject.CreatePrimitive(PrimitiveType.Cube);
                s.name = "Stone_" + (i + 1);
                FireVfxFactory.Adopt(s, parent);
                s.transform.localPosition = Vector3.zero;
                s.transform.localRotation = Quaternion.Euler(0f, -a * Mathf.Rad2Deg + 90f + (i % 3) * 37f, 0f);
                s.transform.localScale = Vector3.one;
                float width = 0.38f + (i % 3) * 0.05f;   // 38 to 48 cm across
                Bounds b = LocalBounds(s, parent);
                float largest = Mathf.Max(b.size.x, b.size.z, 1e-4f);
                float k = stone != null ? width / largest : 0.3f;
                s.transform.localScale = Vector3.one * k;
                // Centre of the footprint on the ring, a third of the height in the ground.
                Vector3 centre = b.center * k;
                float sink = stone != null ? b.size.y * k * 0.3f : 0.05f;
                s.transform.localPosition = new Vector3(Mathf.Cos(a) * RingRadius - centre.x, -(b.min.y * k) - sink, Mathf.Sin(a) * RingRadius - centre.z);
                NoPhysics(s);
            }
        }

        // BACKLOG 1054 : the RealStick teepee read as crossed twigs. A real log teepee (Blender, ArtSource/Props/Rustic/
        // scripts/campfire_logs.py: four 8-10 cm logs charred at the top, two half-burnt logs across the base) is used
        // when its model is in the project; otherwise the sticks below, as before.
        const string LogModelDir = "Assets/Models/Props/Rustic/Campfire_Logs";
        const string LogModelAsset = "Campfire_Logs";

        static bool AddLogModel(Transform parent, Scene scene)
        {
            string fbx = LogModelDir + "/" + LogModelAsset + ".fbx";
            var importer = AssetImporter.GetAtPath(fbx) as ModelImporter;
            if (importer == null) return false;
            if (importer.materialImportMode != ModelImporterMaterialImportMode.None)
            {
                importer.materialImportMode = ModelImporterMaterialImportMode.None;
                importer.SaveAndReimport();
            }
            SettlerPrefabFactory.SetNormalMap(LogModelDir + "/Textures/" + LogModelAsset + "_Normal.png");
            Material mat = SettlerPrefabFactory.BuildMaterial(LogModelAsset, LogModelDir, false);
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
            if (model == null || mat == null) return false;

            GameObject holder = FireVfxFactory.Adopt(new GameObject("Log_Teepee"), parent);   // « Log_ »: Redress replaces it
            holder.transform.localRotation = Quaternion.Euler(0f, 20f, 0f);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(model, scene);
            instance.name = "Wood";
            instance.transform.SetParent(holder.transform, false);
            foreach (Renderer r in instance.GetComponentsInChildren<Renderer>(true)) r.sharedMaterial = mat;
            SettlerPrefabFactory.SetupLods(instance);
            NoPhysics(instance);
            return true;
        }

        /// <summary>Four branches leaning to the centre (teepee), same pose as the former cylinders.</summary>
        static void AddLogs(Transform parent, Material fallback, Scene scene)
        {
            if (AddLogModel(parent, scene)) return;
            const float length = 0.78f, thickness = 0.09f;
            for (int i = 0; i < 4; i++)
            {
                // The holder carries the teepee pose; its +Y is the axis of the log.
                GameObject log = FireVfxFactory.Adopt(new GameObject("Log_" + (i + 1)), parent);
                float yaw = i * 90f + 20f;
                log.transform.localRotation = Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(62f, 0f, 0f);
                log.transform.localPosition = Quaternion.Euler(0f, yaw, 0f) * new Vector3(0f, 0.3f, -0.18f);

                var stick = AssetDatabase.LoadAssetAtPath<GameObject>(NatureFolder + "RealStick_" + ((i * 2) % StickModels + 1) + ".prefab");
                if (stick == null)
                {
                    GameObject cylinder = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    Object.DestroyImmediate(cylinder.GetComponent<Collider>());
                    cylinder.name = "Wood";
                    cylinder.transform.SetParent(log.transform, false);
                    cylinder.transform.localScale = new Vector3(0.11f, length * 0.5f, 0.11f);
                    cylinder.GetComponent<MeshRenderer>().sharedMaterial = fallback;
                    continue;
                }

                var wood = (GameObject)PrefabUtility.InstantiatePrefab(stick, scene);
                wood.name = "Wood";
                wood.transform.SetParent(log.transform, false);
                wood.transform.localPosition = Vector3.zero;
                wood.transform.localScale = Vector3.one;
                // Longest side of the branch along the holder's +Y.
                wood.transform.localRotation = Quaternion.identity;
                Bounds b = LocalBounds(wood, log.transform);
                Quaternion turn = Quaternion.identity;
                if (b.size.x >= b.size.y && b.size.x >= b.size.z) turn = Quaternion.Euler(0f, 0f, 90f);
                else if (b.size.z >= b.size.y && b.size.z >= b.size.x) turn = Quaternion.Euler(-90f, 0f, 0f);
                wood.transform.localRotation = turn;
                b = LocalBounds(wood, log.transform);
                float k = length / Mathf.Max(b.size.y, 1e-4f);
                // A thin branch is thickened (sideways only) so it reads as firewood.
                float side = Mathf.Max(b.size.x, b.size.z) * k;
                float fat = side > 1e-4f ? Mathf.Clamp(thickness / side, 1f, 3f) : 1f;
                // Sideways thickening is done on the holder axes X and Z: scale the holder, not the turned model.
                log.transform.localScale = new Vector3(fat, 1f, fat);
                wood.transform.localScale = Vector3.one * k;
                wood.transform.localPosition = -(b.center * k);
                NoPhysics(wood);
            }
        }

        /// <summary>Renderer bounds of <paramref name="go"/> in the space of <paramref name="space"/> (identity when it sits at its origin, unrotated).</summary>
        static Bounds LocalBounds(GameObject go, Transform space)
        {
            var bounds = new Bounds();
            bool any = false;
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            {
                Bounds w = r.bounds;
                for (int c = 0; c < 8; c++)
                {
                    Vector3 corner = w.center + Vector3.Scale(w.extents, new Vector3((c & 1) == 0 ? -1f : 1f, (c & 2) == 0 ? -1f : 1f, (c & 4) == 0 ? -1f : 1f));
                    Vector3 local = space.InverseTransformPoint(corner);
                    if (!any) { bounds = new Bounds(local, Vector3.zero); any = true; } else bounds.Encapsulate(local);
                }
            }
            return any ? bounds : new Bounds(Vector3.zero, Vector3.one * 0.3f);
        }

        /// <summary>Dressing only: the campfire keeps its single capsule collider.</summary>
        static void NoPhysics(GameObject go)
        {
            foreach (Collider c in go.GetComponentsInChildren<Collider>(true)) c.enabled = false;
        }
    }
}
