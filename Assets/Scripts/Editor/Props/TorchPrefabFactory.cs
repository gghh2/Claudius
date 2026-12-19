using Claudius.EditorTools.WorldPopulation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Claudius.EditorTools.Props
{
    /// <summary>
    /// Builds the player's medieval torch prefab: the Blender model
    /// (ArtSource/Props/Torch/scripts/torch.py -> Assets/Models/Props/Torch/Torch.fbx),
    /// URP materials, the shared procedural fire on its cloth head
    /// (<see cref="FireVfxFactory"/>), a warm point light, an empty crackle
    /// AudioSource and the <see cref="HandTorch"/> component. Saved in Resources
    /// so <see cref="PlayerTorch"/> can load it at runtime.
    /// Origin of the prefab = grip point, +Y = towards the burning head.
    /// </summary>
    public static class TorchPrefabFactory
    {
        const string ModelFolder = "Assets/Models/Props/Torch";
        const string ModelPath = ModelFolder + "/Torch.fbx";
        const string PrefabFolder = "Assets/Resources/Player";
        const string PrefabPath = PrefabFolder + "/PlayerTorch.prefab";

        /// <summary>Height of the top of the cloth head above the grip (see torch.py).</summary>
        const float HeadTop = 0.45f;

        [MenuItem("Tools/Claudius/Player/Rebuild Torch Prefab", priority = 60)]
        static void RebuildMenu()
        {
            GameObject prefab = Build();
            if (prefab == null) return;
            Selection.activeObject = prefab;
            EditorGUIUtility.PingObject(prefab);
        }

        public static GameObject Build()
        {
            ConfigureImporter();
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (model == null)
            {
                Debug.LogError("[Torch] Model missing: " + ModelPath + " (run ArtSource/Props/Torch/scripts/torch.py in Blender).");
                return null;
            }
            Material wood = FireVfxFactory.LitMaterial(ModelFolder, "Torch_Wood", new Color(0.24f, 0.15f, 0.08f), 0.15f);
            Material cloth = FireVfxFactory.LitMaterial(ModelFolder, "Torch_Cloth", new Color(0.12f, 0.09f, 0.07f), 0.05f);
            Material rope = FireVfxFactory.LitMaterial(ModelFolder, "Torch_Rope", new Color(0.36f, 0.28f, 0.17f), 0.05f);
            Vegetation.TerrainPrototypeBaker.EnsureFolder(PrefabFolder);

            Scene preview = EditorSceneManager.NewPreviewScene();
            try
            {
                var root = new GameObject("PlayerTorch");
                SceneManager.MoveGameObjectToScene(root, preview);

                var body = (GameObject)PrefabUtility.InstantiatePrefab(model, preview);
                body.name = "Model";
                FireVfxFactory.Adopt(body, root.transform);
                foreach (var r in body.GetComponentsInChildren<Renderer>())
                {
                    Material[] mats = r.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++) mats[i] = i == 0 ? wood : i == 1 ? cloth : rope;
                    r.sharedMaterials = mats;
                    r.shadowCastingMode = ShadowCastingMode.Off;   // held in front of its own light
                }
                foreach (Collider c in body.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);

                var head = new Vector3(0f, HeadTop - 0.07f, 0f);
                FireVfxFactory.Fire fire = FireVfxFactory.Build(root.transform, head, FireVfxFactory.Style.Torch);
                Light light = FireVfxFactory.FireLight(root.transform, head + new Vector3(0f, 0.15f, 0f), 18f, 4.5f);   // HandTorch drives range/intensity
                AudioSource audio = FireVfxFactory.Crackle(root.transform, head, 15f, 0.5f);

                root.AddComponent<HandTorch>().Configure(fire.Flames, fire.Smoke, fire.Embers, light, audio);
                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                Debug.Log("[Torch] Torch prefab built: " + PrefabPath);
                return prefab;
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(preview);
            }
        }

        /// <summary>Static mesh, no embedded materials (URP ones are assigned by the prefab).</summary>
        static void ConfigureImporter()
        {
            if (!(AssetImporter.GetAtPath(ModelPath) is ModelImporter importer)) return;
            bool changed = false;
            if (importer.materialImportMode != ModelImporterMaterialImportMode.None) { importer.materialImportMode = ModelImporterMaterialImportMode.None; changed = true; }
            if (importer.importAnimation) { importer.importAnimation = false; changed = true; }
            if (importer.animationType != ModelImporterAnimationType.None) { importer.animationType = ModelImporterAnimationType.None; changed = true; }
            if (changed) importer.SaveAndReimport();
        }
    }
}
