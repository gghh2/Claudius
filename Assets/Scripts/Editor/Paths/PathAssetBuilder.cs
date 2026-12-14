using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Claudius.EditorTools.Paths
{
    /// <summary>
    /// Turns the Blender exports of ArtSource/Props/Paths (path_props.py) into Unity assets:
    /// FBX import settings, URP Lit materials (BaseColor / Normal / AO, instanced), prefabs with a
    /// LODGroup (Assets/Prefabs/Props/Paths), the PathEarth terrain layer and the meadow track decal.
    /// Idempotent: re-run after re-exporting from Blender.
    /// </summary>
    public static class PathAssetBuilder
    {
        public const string ModelRoot = "Assets/Models/Props/Paths";
        public const string PrefabRoot = "Assets/Prefabs/Props/Paths";
        public const string EarthRoot = "Assets/Textures/Terrain/PathEarth";
        public const string EarthLayerPath = EarthRoot + "/PathEarth_TerrainLayer.terrainlayer";
        public const string TrackDecalPath = EarthRoot + "/PathTrack_Decal.mat";
        public const string TreeFernPath = "Assets/Prefabs/Vegetation/Jungle/JungleTreeFern.prefab";
        const string JunglePrefabs = "Assets/Prefabs/Vegetation/Jungle/";
        const string NaturePrefabs = "Assets/Prefabs/Props/Nature/";

        enum Kind { Step, Flag, Paving, Litter }

        static readonly (string name, Kind kind)[] Assets =
        {
            ("PathStep_A", Kind.Step), ("PathStep_B", Kind.Step), ("PathStep_C", Kind.Step),
            ("PathFlag_A", Kind.Flag), ("PathFlag_B", Kind.Flag), ("PathFlag_C", Kind.Flag),
            ("PathPaving_A", Kind.Paving), ("PathLeafLitter_A", Kind.Litter),
        };

        public static string BuildAll()
        {
            var report = new System.Text.StringBuilder("[Paths] Build Path Assets\n");
            EnsureFolder(PrefabRoot);
            foreach (var (name, kind) in Assets)
                report.AppendLine("  " + BuildProp(name, kind));
            report.AppendLine("  " + BuildEarthLayer());
            report.AppendLine("  " + BuildTrackDecal());
            AssetDatabase.SaveAssets();

            PathDressingSettings s = PathDressingSettings.LoadOrCreate();
            AssignDefaults(s);
            EditorUtility.SetDirty(s);
            AssetDatabase.SaveAssets();
            return report.ToString();
        }

        static string BuildProp(string name, Kind kind)
        {
            string dir = ModelRoot + "/" + name;
            string fbx = dir + "/" + name + ".fbx";
            var importer = AssetImporter.GetAtPath(fbx) as ModelImporter;
            if (importer == null) return name + ": FBX missing (" + fbx + ")";
            bool dirty = importer.materialImportMode != ModelImporterMaterialImportMode.None || importer.addCollider
                         || importer.importAnimation || importer.animationType != ModelImporterAnimationType.None;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.addCollider = false;
            importer.importAnimation = false;
            importer.animationType = ModelImporterAnimationType.None;
            importer.importCameras = false;
            importer.importLights = false;
            if (dirty) importer.SaveAndReimport();

            Texture2D baseMap = Texture(dir + "/Textures/" + name + "_BaseColor.png", false, true);
            Texture2D normal = Texture(dir + "/Textures/" + name + "_Normal.png", true, false);
            Texture2D ao = Texture(dir + "/Textures/" + name + "_AO.png", false, false);

            string matPath = dir + "/" + name + ".mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(mat, matPath);
            }
            mat.SetTexture("_BaseMap", baseMap);
            mat.SetTexture("_MainTex", baseMap);
            mat.SetColor("_BaseColor", Color.white);
            mat.SetTexture("_BumpMap", normal);
            mat.SetFloat("_BumpScale", 1f);
            mat.EnableKeyword("_NORMALMAP");
            mat.SetTexture("_OcclusionMap", ao);
            mat.SetFloat("_OcclusionStrength", 1f);
            mat.EnableKeyword("_OCCLUSIONMAP");
            // Smoothness (wet joints, polished footfall, dry moss) is baked into the BaseColor alpha.
            mat.SetFloat("_SmoothnessTextureChannel", 1f);
            mat.EnableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
            mat.SetFloat("_Smoothness", 1f);
            mat.SetFloat("_Metallic", 0f);
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);

            Mesh[] lods = AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<Mesh>().OrderBy(m => m.name).ToArray();
            if (lods.Length == 0) return name + ": no mesh in FBX";

            var root = new GameObject(name);
            var renderers = new List<Renderer>();
            for (int i = 0; i < lods.Length; i++)
            {
                var child = new GameObject(lods[i].name);
                child.transform.SetParent(root.transform, false);
                child.AddComponent<MeshFilter>().sharedMesh = lods[i];
                var mr = child.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                // Shadow culling: only the LOD0 of the steps (real relief) casts; flat stones / leaves never.
                mr.shadowCastingMode = kind == Kind.Step && i == 0 ? ShadowCastingMode.On : ShadowCastingMode.Off;
                mr.receiveShadows = true;
                mr.lightProbeUsage = LightProbeUsage.BlendProbes;
                mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                renderers.Add(mr);
            }
            float[] heights = kind == Kind.Paving ? new[] { 0.3f, 0.1f, 0.02f }
                            : kind == Kind.Step ? new[] { 0.25f, 0.08f, 0.02f }
                            : kind == Kind.Flag ? new[] { 0.2f, 0.07f, 0.025f }
                            : new[] { 0.15f, 0.06f, 0.03f };
            var group = root.AddComponent<LODGroup>();
            var lodArray = new LOD[renderers.Count];
            for (int i = 0; i < renderers.Count; i++)
                lodArray[i] = new LOD(heights[Mathf.Min(i, heights.Length - 1)], new[] { renderers[i] });
            group.SetLODs(lodArray);
            group.fadeMode = LODFadeMode.None;
            group.RecalculateBounds();

            if (kind == Kind.Step)
            {
                // Walkable steps: a box over the visible top part only (the buried body never collides).
                Bounds b = lods[0].bounds;
                var box = root.AddComponent<BoxCollider>();
                float h = 0.25f;
                box.center = new Vector3(b.center.x, b.max.y - h * 0.5f, b.center.z);
                box.size = new Vector3(b.size.x * 0.9f, h, b.size.z * 0.85f);
            }

            string prefabPath = PrefabRoot + "/" + name + ".prefab";
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Object.DestroyImmediate(root);
            Bounds lb = lods[0].bounds;
            return string.Format("{0}: prefab ok, {1} LODs, LOD0 {2} tris, bounds {3} (top y {4:0.000})", name, lods.Length,
                                 lods[0].triangles.Length / 3, lb.size, lb.max.y);
        }

        static string BuildEarthLayer()
        {
            Texture2D col = Texture(EarthRoot + "/PathEarth_BaseColor.png", false, true);
            Texture2D nrm = Texture(EarthRoot + "/PathEarth_Normal.png", true, false);
            Texture2D mask = Texture(EarthRoot + "/PathEarth_Mask.png", false, false);
            if (col == null) return "PathEarth textures missing";
            var layer = AssetDatabase.LoadAssetAtPath<TerrainLayer>(EarthLayerPath);
            if (layer == null)
            {
                layer = new TerrainLayer();
                AssetDatabase.CreateAsset(layer, EarthLayerPath);
            }
            layer.diffuseTexture = col;
            layer.normalMapTexture = nrm;
            layer.maskMapTexture = mask;
            layer.normalScale = 1f;
            layer.tileSize = new Vector2(2.2f, 2.2f);
            layer.tileOffset = Vector2.zero;
            layer.metallic = 0f;
            layer.smoothness = 0.2f;
            layer.diffuseRemapMin = Vector4.zero;
            layer.diffuseRemapMax = Vector4.one;
            layer.maskMapRemapMin = Vector4.zero;
            layer.maskMapRemapMax = Vector4.one;
            EditorUtility.SetDirty(layer);
            return "PathEarth_TerrainLayer ok (2.2 m tile)";
        }

        static string BuildTrackDecal()
        {
            string texPath = EarthRoot + "/PathTrack_Decal.png";
            var imp = AssetImporter.GetAtPath(texPath) as TextureImporter;
            if (imp == null) return "PathTrack_Decal.png missing";
            if (imp.wrapModeU != TextureWrapMode.Clamp || !imp.alphaIsTransparency)
            {
                imp.alphaIsTransparency = true;
                imp.wrapModeU = TextureWrapMode.Clamp;
                imp.wrapModeV = TextureWrapMode.Repeat;
                imp.SaveAndReimport();
            }
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            var mat = AssetDatabase.LoadAssetAtPath<Material>(TrackDecalPath);
            if (mat == null)
            {
                Shader sh = Shader.Find("Shader Graphs/Decal");
                if (sh == null) return "URP decal shader not found";
                mat = new Material(sh);
                AssetDatabase.CreateAsset(mat, TrackDecalPath);
            }
            mat.SetTexture("Base_Map", tex);
            mat.SetFloat("Normal_Blend", 0f);
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return "PathTrack_Decal material ok";
        }

        static Texture2D Texture(string path, bool normal, bool srgb)
        {
            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            if (imp == null) return null;
            bool change = false;
            if (normal && imp.textureType != TextureImporterType.NormalMap) { imp.textureType = TextureImporterType.NormalMap; change = true; }
            if (!normal && imp.sRGBTexture != srgb) { imp.sRGBTexture = srgb; change = true; }
            if (!normal && srgb && (imp.alphaSource != TextureImporterAlphaSource.FromInput || imp.alphaIsTransparency))
            {
                imp.alphaSource = TextureImporterAlphaSource.FromInput;   // smoothness, not transparency
                imp.alphaIsTransparency = false;
                change = true;
            }
            if (imp.mipmapEnabled == false) { imp.mipmapEnabled = true; change = true; }
            if (change) imp.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>Default prefab lists: path props of this folder + the jungle ferns / broad-leaf plants.</summary>
        public static void AssignDefaults(PathDressingSettings s)
        {
            // PathStep_A (thin wedge) reads as a paper-thin triangle once widened on a slope: not used as a step.
            s.stepPrefabs = Load("PathStep_B", "PathStep_C");
            s.flagstonePrefabs = Load("PathFlag_A", "PathFlag_B", "PathFlag_C");
            s.pavingPrefab = Load("PathPaving_A").FirstOrDefault();
            s.leafLitterPrefab = Load("PathLeafLitter_A").FirstOrDefault();
            s.pathEarthLayer = AssetDatabase.LoadAssetAtPath<TerrainLayer>(EarthLayerPath);
            s.meadowTrackDecal = AssetDatabase.LoadAssetAtPath<Material>(TrackDecalPath);
            if (s.edgePlants == null || s.edgePlants.Count == 0 || s.edgePlants.Any(e => e.prefab == null))
                s.edgePlants = new List<PathDressingSettings.WeightedPrefab>
                {
                    Plant("JungleFernLow", 3f, 0.7f, 1.1f),
                    Plant("JungleFernBlue", 1.5f, 0.7f, 1.0f),
                    Plant("JungleFernTall", 1.5f, 0.65f, 0.95f),
                    Plant("JungleFiddlehead", 1.5f, 0.8f, 1.3f),
                    Plant("JungleMossClump", 1.2f, 0.8f, 1.3f),
                    Plant("JungleGunnera", 0.7f, 0.45f, 0.7f),
                    Plant("JungleBush", 0.5f, 0.45f, 0.7f),
                };
            AssignDebrisDefaults(s);
        }

        /// <summary>Realistic edge stones and sticks (imported CGTrader royalty-free props), if not set yet.</summary>
        public static void AssignDebrisDefaults(PathDressingSettings s)
        {
            if (s.edgeStones == null || s.edgeStones.Count == 0 || s.edgeStones.Any(e => e.prefab == null))
                s.edgeStones = new List<PathDressingSettings.WeightedPrefab>
                {
                    Plant("RealStone_1", 0.8f, 0.15f, 0.32f, NaturePrefabs),   // pointy base
                    Plant("RealStone_2", 0.7f, 0.12f, 0.26f, NaturePrefabs),   // 2.6 m block
                    Plant("RealStone_3", 0.8f, 0.15f, 0.30f, NaturePrefabs),   // pointy base
                    Plant("RealStone_4", 1.6f, 0.18f, 0.42f, NaturePrefabs),   // flat
                    Plant("RealStone_5", 1.4f, 0.18f, 0.40f, NaturePrefabs),   // mossy top
                    Plant("RealStone_6", 0.4f, 0.12f, 0.20f, NaturePrefabs),   // big mossy slab
                };
            if (s.sticks == null || s.sticks.Count == 0 || s.sticks.Any(e => e.prefab == null))
            {
                s.sticks = new List<PathDressingSettings.WeightedPrefab>();
                for (int i = 1; i <= 9; i++) s.sticks.Add(Plant("RealStick_" + i, 1f, 0.8f, 1.6f, NaturePrefabs));
                s.sticks.Add(Plant("RealStickPile", 1.2f, 0.8f, 1.2f, NaturePrefabs));
            }
            if (s.treeFern == null) s.treeFern = AssetDatabase.LoadAssetAtPath<GameObject>(TreeFernPath);
        }

        static PathDressingSettings.WeightedPrefab Plant(string name, float weight, float min, float max, string folder = JunglePrefabs)
        {
            return new PathDressingSettings.WeightedPrefab
            {
                prefab = AssetDatabase.LoadAssetAtPath<GameObject>(folder + name + ".prefab"),
                weight = weight,
                scale = new Vector2(min, max)
            };
        }

        static List<GameObject> Load(params string[] names)
        {
            var list = new List<GameObject>();
            foreach (string n in names)
            {
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabRoot + "/" + n + ".prefab");
                if (go != null) list.Add(go);
            }
            return list;
        }

        public static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
