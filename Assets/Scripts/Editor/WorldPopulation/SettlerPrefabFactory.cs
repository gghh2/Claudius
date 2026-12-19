using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// Builds the settler hut and lantern prefabs from the Blender exports in
    /// Assets/Models/Buildings/Settler/&lt;Asset&gt;/ (FBX with _LOD0.._LOD2 meshes,
    /// DoorPoint / LightPoint empties, baked BaseColor / Normal / Emission).
    /// Houses get MeshColliders from LOD1 (body + NoStandSurface roof) and an NPCHome whose door is DoorPoint;
    /// the lantern gets a capsule, a warm point light at LightPoint and NightLight.
    /// Re-runnable: prefabs and materials are overwritten.
    /// </summary>
    public static class SettlerPrefabFactory
    {
        public const string ModelFolder = "Assets/Models/Buildings/Settler";
        public const string PrefabFolder = "Assets/Prefabs/Buildings/Settler";
        public static readonly string[] Houses = { "SettlerHut_Stilts", "SettlerShelter_Tin", "SettlerHut_Round" };
        public const string Lantern = "SettlerLanternPost";

        static readonly float[] LodHeights = { 0.1f, 0.035f, 0.008f };   // LOD1 drops the thatch thickness: keep LOD0 longer
        static readonly Color LanternGlow = new Color(1f, 0.72f, 0.42f);
        // Warm pool of light on the ground, ~5-7 m wide around the post (no shadows; NightLight cuts it beyond 150 m).
        public const float LanternRange = 12f;
        public const float LanternIntensity = 7f;
        public const float LanternEmission = 6f;

        public static string PrefabPath(string asset) => PrefabFolder + "/" + asset + ".prefab";

        [MenuItem("Tools/Claudius/World/Prefabs et réexports/Maisons de colons - construire les prefabs", priority = 300)]
        public static void BuildAll()
        {
            if (!AssetDatabase.IsValidFolder(PrefabFolder))
            {
                if (!AssetDatabase.IsValidFolder("Assets/Prefabs/Buildings")) AssetDatabase.CreateFolder("Assets/Prefabs", "Buildings");
                AssetDatabase.CreateFolder("Assets/Prefabs/Buildings", "Settler");
            }
            foreach (string house in Houses) Build(house, false);
            Build(Lantern, true);
            AssetDatabase.SaveAssets();
        }

        static void Build(string asset, bool lantern)
        {
            string dir = ModelFolder + "/" + asset;
            string fbx = dir + "/" + asset + ".fbx";
            var importer = AssetImporter.GetAtPath(fbx) as ModelImporter;
            if (importer == null) { Debug.LogError("[Settler] Missing model " + fbx); return; }
            if (importer.materialImportMode != ModelImporterMaterialImportMode.None)
            {
                importer.materialImportMode = ModelImporterMaterialImportMode.None;
                importer.SaveAndReimport();
            }
            SetNormalMap(dir + "/Textures/" + asset + "_Normal.png");
            Material mat = BuildMaterial(asset, dir, lantern);

            var model = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
            var root = new GameObject(asset);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(model, root.transform);
            instance.name = "Model";
            foreach (Renderer r in instance.GetComponentsInChildren<Renderer>(true))
            {
                r.sharedMaterial = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            }
            SetupLods(instance);

            if (lantern) SetupLantern(root, instance);
            else SetupHouse(root, instance, asset);

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath(asset));
            Object.DestroyImmediate(root);
            Debug.Log("[Settler] Prefab " + PrefabPath(asset));
        }

        internal static void SetNormalMap(string path)
        {
            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null || ti.textureType == TextureImporterType.NormalMap) return;
            ti.textureType = TextureImporterType.NormalMap;
            ti.SaveAndReimport();
        }

        internal static Material BuildMaterial(string asset, string dir, bool emissive, Color? glow = null, float glowIntensity = LanternEmission)
        {
            string path = dir + "/" + asset + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(mat, path);
            }
            var baseMap = AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "/Textures/" + asset + "_BaseColor.png");
            var normal = AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "/Textures/" + asset + "_Normal.png");
            mat.SetTexture("_BaseMap", baseMap);
            mat.SetTexture("_MainTex", baseMap);
            mat.SetColor("_BaseColor", Color.white);
            mat.SetTexture("_BumpMap", normal);
            mat.EnableKeyword("_NORMALMAP");
            mat.SetFloat("_Smoothness", 0.15f);
            mat.enableInstancing = true;
            if (emissive)
            {
                var em = AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "/Textures/" + asset + "_Emission.png");
                mat.SetTexture("_EmissionMap", em);
                mat.SetColor("_EmissionColor", (glow ?? LanternGlow) * glowIntensity);
                mat.EnableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        internal static void SetupLods(GameObject instance)
        {
            LODGroup group = instance.GetComponent<LODGroup>();
            if (group == null) return;
            LOD[] lods = group.GetLODs();
            for (int i = 0; i < lods.Length && i < LodHeights.Length; i++) lods[i].screenRelativeTransitionHeight = LodHeights[i];
            group.SetLODs(lods);
        }

        internal static Transform FindChild(Transform root, string name)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        static void SetupHouse(GameObject root, GameObject instance, string asset)
        {
            // Collision: LOD1 mesh (static, non-convex) split in two, on the LOD1 object so the transforms
            // match: the roof (upward faces above the eaves) gets a NoStandSurface so the player slides off
            // it instead of walking on it / getting stuck there (BUG-20261213-224843); the rest is the body.
            Transform lod1 = FindChild(instance.transform, asset + "_LOD1");
            var mf = lod1 != null ? lod1.GetComponent<MeshFilter>() : null;
            if (mf != null) AddColliders(lod1, mf.sharedMesh, instance.transform, asset);
            else Debug.LogWarning("[Settler] No LOD1 mesh for the collider of " + asset);

            Transform door = FindChild(instance.transform, "DoorPoint");
            if (door == null) Debug.LogWarning("[Settler] No DoorPoint in " + asset);
            root.AddComponent<NPCHome>().Setup(door, 2, null, "");
        }

        // Roof faces start at this height above the prefab pivot (m): a bit under the lowest eave.
        static float RoofFrom(string asset)
        {
            switch (asset)
            {
                case "SettlerHut_Stilts": return 3.3f;   // back eave 3.45, front eave 3.55 (porch roof)
                case "SettlerShelter_Tin": return 2.2f;  // wooden shelter (name kept for the GUIDs): porch eave underside ~2.3, back eave ~2.4
                case "SettlerHut_Round": return 2.4f;    // thatch skirt 2.5-2.62
                default: return float.MaxValue;
            }
        }

        static void AddColliders(Transform lod1, Mesh source, Transform root, string asset)
        {
            AddSplitColliders(lod1, source, root, RoofFrom(asset), ModelFolder + "/" + asset + "/" + asset + "_Collision.asset", asset);
        }

        // Static MeshCollider from the LOD1 mesh, split at 'from' (m above the root pivot): upward faces above it
        // go to a child "RoofCollider" tagged NoStandSurface, the rest is the body. Meshes saved at 'path'.
        internal static void AddSplitColliders(Transform lod1, Mesh source, Transform root, float from, string path, string asset)
        {
            Matrix4x4 toRoot = root.worldToLocalMatrix * lod1.localToWorldMatrix;
            Vector3[] v = source.vertices;
            int[] t = source.triangles;   // all submeshes
            var body = new System.Collections.Generic.List<int>();
            var roof = new System.Collections.Generic.List<int>();
            for (int i = 0; i < t.Length; i += 3)
            {
                Vector3 a = toRoot.MultiplyPoint3x4(v[t[i]]), b = toRoot.MultiplyPoint3x4(v[t[i + 1]]), c = toRoot.MultiplyPoint3x4(v[t[i + 2]]);
                Vector3 n = Vector3.Cross(b - a, c - a);
                bool up = n.sqrMagnitude > 1e-12f && n.normalized.y > 0.2f;
                bool high = Mathf.Min(a.y, Mathf.Min(b.y, c.y)) > from;
                (up && high ? roof : body).Add(t[i]);
                (up && high ? roof : body).Add(t[i + 1]);
                (up && high ? roof : body).Add(t[i + 2]);
            }

            AssetDatabase.DeleteAsset(path);
            Mesh bodyMesh = Part(source, v, body, asset + "_Body");
            Mesh roofMesh = Part(source, v, roof, asset + "_Roof");
            AssetDatabase.CreateAsset(bodyMesh, path);
            AssetDatabase.AddObjectToAsset(roofMesh, bodyMesh);
            EditorUtility.SetDirty(bodyMesh);

            lod1.gameObject.AddComponent<MeshCollider>().sharedMesh = bodyMesh;
            if (roof.Count == 0) return;
            var roofGo = new GameObject("RoofCollider");
            roofGo.transform.SetParent(lod1, false);
            roofGo.AddComponent<MeshCollider>().sharedMesh = roofMesh;
            roofGo.AddComponent<NoStandSurface>();
            Debug.LogFormat("[Settler] {0}: collision body {1} tris, roof {2} tris", asset, body.Count / 3, roof.Count / 3);
        }

        static Mesh Part(Mesh source, Vector3[] v, System.Collections.Generic.List<int> tris, string name)
        {
            var m = new Mesh { name = name };
            m.indexFormat = v.Length > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            m.vertices = v;
            m.triangles = tris.ToArray();
            m.RecalculateBounds();
            return m;
        }

        static void SetupLantern(GameObject root, GameObject instance)
        {
            var capsule = root.AddComponent<CapsuleCollider>();
            capsule.center = new Vector3(0f, 1.05f, 0f);
            capsule.radius = 0.12f;
            capsule.height = 2.6f;

            Transform point = FindChild(instance.transform, "LightPoint");
            var lightGo = new GameObject("Light");
            lightGo.transform.SetParent(root.transform, false);
            lightGo.transform.position = point != null ? point.position : new Vector3(0f, 1.86f, 0f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = LanternGlow;
            light.range = LanternRange;
            light.intensity = LanternIntensity;
            light.shadows = LightShadows.None;
            root.AddComponent<NightLight>();
        }
    }
}
