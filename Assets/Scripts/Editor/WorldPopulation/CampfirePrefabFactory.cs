using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// Builds the village campfire prefab (the project has no fire asset):
    /// stone ring, crossed logs, the shared procedural fire (<see cref="FireVfxFactory"/>),
    /// empty crackle AudioSource, small collider, and the <see cref="Campfire"/>
    /// component. Built once; edit the prefab freely afterwards, or rebuild it from the menu.
    /// </summary>
    public static class CampfirePrefabFactory
    {
        const string Folder = "Assets/Prefabs/World/Campfire";
        const string PrefabPath = Folder + "/Campfire.prefab";
        const string StonePath = "Assets/AssetsStore/Columns ancient  ruins/Prefab/stone cube 1.prefab";

        [MenuItem("Tools/Claudius/World/Rebuild Campfire Prefab", priority = 60)]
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
                AddLogs(root.transform, logMat);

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

        static void AddStones(Transform parent, Scene scene)
        {
            var stone = AssetDatabase.LoadAssetAtPath<GameObject>(StonePath);
            const int count = 9;
            for (int i = 0; i < count; i++)
            {
                float a = i * Mathf.PI * 2f / count;
                GameObject s = stone != null
                    ? (GameObject)PrefabUtility.InstantiatePrefab(stone, scene)
                    : GameObject.CreatePrimitive(PrimitiveType.Cube);
                s.name = "Stone_" + (i + 1);
                FireVfxFactory.Adopt(s, parent);
                s.transform.localPosition = new Vector3(Mathf.Cos(a) * 0.8f, -0.05f, Mathf.Sin(a) * 0.8f);
                s.transform.localRotation = Quaternion.Euler(0f, -a * Mathf.Rad2Deg + 90f + (i % 3) * 17f, 0f);
                s.transform.localScale = Vector3.one * (stone != null ? 0.22f + (i % 2) * 0.04f : 0.3f);
                foreach (Collider c in s.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);
            }
        }

        static void AddLogs(Transform parent, Material mat)
        {
            for (int i = 0; i < 4; i++)
            {
                GameObject log = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                Object.DestroyImmediate(log.GetComponent<Collider>());
                log.name = "Log_" + (i + 1);
                FireVfxFactory.Adopt(log, parent);
                float yaw = i * 90f + 20f;
                // Teepee: each log leans towards the center.
                log.transform.localRotation = Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(62f, 0f, 0f);
                log.transform.localPosition = Quaternion.Euler(0f, yaw, 0f) * new Vector3(0f, 0.3f, -0.18f);
                log.transform.localScale = new Vector3(0.11f, 0.38f, 0.11f);
                log.GetComponent<MeshRenderer>().sharedMaterial = mat;
            }
        }
    }
}
