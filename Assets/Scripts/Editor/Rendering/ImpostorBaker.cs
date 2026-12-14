using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Claudius.EditorTools.Rendering
{
    /// <summary>
    /// Bakes octahedral impostors (hemisphere, N x N frames) of prefabs into
    /// Assets/Rendering/Impostors/&lt;Prefab&gt;/ : albedo atlas, data atlas (normal, depth,
    /// foliage mask), quad mesh and Claudius/Impostor material, then appends the impostor
    /// as the last LOD of the prefab (ImpostorLODWiring).
    /// Rendering goes through a CommandBuffer with a dedicated bake shader: no camera,
    /// no scene object, independent from the URP renderer and its features.
    /// </summary>
    public static class ImpostorBaker
    {
        private const string BakeShaderName = "Hidden/Claudius/ImpostorBake";
        private const string RuntimeShaderName = "Claudius/Impostor";
        private const string FoliageShaderName = "Claudius/FoliageURP";

        public struct Settings
        {
            public int frames;
            public int atlasSize;
            public float lodStart;
            public float lodCull;
            public bool wirePrefab;
            // Terrain tree prototype: impostor drawn by FarForestRenderer, not as a LOD.
            public bool farForest;

            public static Settings ForSize(float size)
            {
                // Big trees and cliffs get more frames; small rocks fewer, smaller atlases.
                return new Settings
                {
                    frames = size >= 12f ? 12 : 8,
                    atlasSize = size >= 12f ? 2048 : 1024,
                    lodStart = ImpostorLODWiring.DefaultStartHeight,
                    lodCull = ImpostorLODWiring.DefaultCullHeight,
                    wirePrefab = true,
                };
            }
        }

        /// <summary>
        /// Jungle trees: terrain prototypes used as is (not rebuilt by the vegetation tool).
        /// Cliffs and rocks are terrain prototypes rebuilt as Generated/*_TR: see FindGeneratedTargets.
        /// </summary>
        public static readonly string[] DefaultTargets =
        {
            "Assets/Prefabs/Vegetation/Jungle/JungleGiant.prefab",
            "Assets/Prefabs/Vegetation/Jungle/JunglePalm.prefab",
            "Assets/Prefabs/Vegetation/Jungle/JungleTreeFern.prefab",
        };

        /// <summary>
        /// Source prefabs placed as GameObjects (RockObjectPlacer) without a _TR bake: impostor as
        /// last LOD. Empty for now (the Blender Cliff_* walls were dropped for photoscanned
        /// rocks, which go through the _TR bake: see FindGeneratedTargets).
        /// </summary>
        public static readonly string[] DefaultObjectTargets = { };

        // Terrain trees: screen height where the terrain stops drawing meshes and
        // FarForestRenderer takes over with instanced impostors.
        public const float FarForestHandoffHeight = 0.05f;

        // Generated terrain prototypes (_TR) smaller than this are culled before an impostor would pay off.
        public const float MinGeneratedSize = 6f;

        [MenuItem("Tools/Claudius/Rendering/Bake Impostors (selected prefabs)", priority = 100)]
        private static void BakeSelectedMenu()
        {
            var paths = new List<string>();
            foreach (var obj in Selection.objects)
            {
                string path = AssetDatabase.GetAssetPath(obj);
                if (path.EndsWith(".prefab")) paths.Add(path);
            }
            if (paths.Count == 0) { Debug.LogWarning("[Impostor] Select one or more prefab assets in the Project window."); return; }
            BakeAll(paths);
        }

        [MenuItem("Tools/Claudius/Rendering/Bake Impostors (selected prefabs)", true)]
        private static bool BakeSelectedValidate()
        {
            foreach (var obj in Selection.objects)
                if (AssetDatabase.GetAssetPath(obj).EndsWith(".prefab")) return true;
            return false;
        }

        [MenuItem("Tools/Claudius/Rendering/Bake Impostors (jungle trees, cliffs, big _TR)", priority = 101)]
        public static void BakeDefaultTargetsMenu()
        {
            var paths = new List<string>(DefaultTargets);
            paths.AddRange(DefaultObjectTargets);
            paths.AddRange(FindGeneratedTargets());
            BakeAll(paths);
        }

        [MenuItem("Tools/Claudius/Rendering/Remove Impostor LODs (selected prefabs)", priority = 120)]
        private static void UnwireSelectedMenu()
        {
            int n = 0;
            foreach (var obj in Selection.objects)
            {
                string path = AssetDatabase.GetAssetPath(obj);
                if (path.EndsWith(".prefab") && ImpostorLODWiring.UnwirePrefab(path)) n++;
            }
            ImpostorLODWiring.RefreshTerrains();
            Debug.Log("[Impostor] Impostor LOD removed from " + n + " prefab(s). Baked assets kept in " + ImpostorLODWiring.RootFolder + ".");
        }

        /// <summary>Generated terrain prototypes (Tree kind, with a LODGroup) big enough for an impostor.</summary>
        public static List<string> FindGeneratedTargets()
        {
            var result = new List<string>();
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Prefabs/Vegetation/Generated" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (go == null || !go.name.EndsWith("_TR")) continue;
                var lod = go.GetComponent<LODGroup>();
                if (lod != null && lod.size >= MinGeneratedSize) result.Add(path);
            }
            return result;
        }

        public static void BakeAll(List<string> prefabPaths)
        {
            int done = 0;
            try
            {
                for (int i = 0; i < prefabPaths.Count; i++)
                {
                    string path = prefabPaths[i];
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (prefab == null) { Debug.LogWarning("[Impostor] Prefab not found: " + path); continue; }
                    EditorUtility.DisplayProgressBar("Bake Impostors", prefab.name, (float)i / prefabPaths.Count);
                    var lod = prefab.GetComponent<LODGroup>();
                    var settings = Settings.ForSize(lod != null ? lod.size : 10f);
                    settings.farForest = System.Array.IndexOf(DefaultTargets, path) >= 0 || ImpostorLODWiring.IsFarForestImpostor(prefab);
                    if (settings.farForest) settings.lodStart = FarForestHandoffHeight;
                    if (Bake(prefab, settings)) done++;
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
            AssetDatabase.SaveAssets();
            ImpostorLODWiring.RefreshTerrains();
            Debug.Log("[Impostor] " + done + "/" + prefabPaths.Count + " impostor(s) baked into " + ImpostorLODWiring.RootFolder + ".");
        }

        private struct Part
        {
            public Mesh mesh;
            public int subMesh;
            public Matrix4x4 matrix;
            public Material material;
        }

        public static bool Bake(GameObject prefab, Settings settings)
        {
            var bakeShader = Shader.Find(BakeShaderName);
            var runtimeShader = Shader.Find(RuntimeShaderName);
            if (bakeShader == null || runtimeShader == null)
            {
                Debug.LogError("[Impostor] Shaders " + BakeShaderName + " / " + RuntimeShaderName + " not found.");
                return false;
            }

            string key = prefab.name;
            var parts = CollectParts(prefab);
            if (parts.Count == 0) { Debug.LogWarning("[Impostor] No mesh to bake in " + key); return false; }

            Vector3 center;
            float radius;
            ComputeSphere(parts, out center, out radius);

            int frames = Mathf.Clamp(settings.frames, 2, 32);
            int frameSize = settings.atlasSize / frames;
            int atlasSize = frameSize * frames;

            var bakeMaterial = new Material(bakeShader) { hideFlags = HideFlags.HideAndDontSave };
            var albedoAtlas = new Texture2D(atlasSize, atlasSize, TextureFormat.RGBA32, false, true);
            var dataAtlas = new Texture2D(atlasSize, atlasSize, TextureFormat.RGBA32, false, true);
            var albedoRT = RenderTexture.GetTemporary(new RenderTextureDescriptor(frameSize, frameSize, RenderTextureFormat.ARGB32, 0) { sRGB = false });
            var dataRT = RenderTexture.GetTemporary(new RenderTextureDescriptor(frameSize, frameSize, RenderTextureFormat.ARGB32, 0) { sRGB = false });
            var depthRT = RenderTexture.GetTemporary(new RenderTextureDescriptor(frameSize, frameSize, RenderTextureFormat.Depth, 24));
            var blocks = new List<MaterialPropertyBlock>();
            foreach (var part in parts) blocks.Add(BakeProperties(part.material));

            var previousActive = RenderTexture.active;
            var cmd = new CommandBuffer { name = "Impostor bake" };
            try
            {
                var colors = new RenderTargetIdentifier[] { albedoRT, dataRT };
                for (int iy = 0; iy < frames; iy++)
                    for (int ix = 0; ix < frames; ix++)
                    {
                        Vector3 dir = ImpostorMath.FrameDirection(ix, iy, frames);
                        var view = ImpostorMath.FrameView(center, radius, dir);
                        var proj = Matrix4x4.Ortho(-radius, radius, -radius, radius, 0.01f * radius, 4f * radius);
                        var vp = GL.GetGPUProjectionMatrix(proj, true) * view;

                        cmd.Clear();
                        // Otherwise the editor draws the cyan placeholder while the variant compiles.
                        ShaderUtil.SetAsyncCompilation(cmd, false);
                        cmd.SetRenderTarget(colors, depthRT);
                        cmd.ClearRenderTarget(true, true, Color.clear);
                        cmd.SetGlobalMatrix("_ImpostorBakeVP", vp);
                        cmd.SetGlobalVector("_ImpostorBakeDir", dir);
                        cmd.SetGlobalVector("_ImpostorBakeCenterRadius", new Vector4(center.x, center.y, center.z, radius));
                        for (int p = 0; p < parts.Count; p++)
                            cmd.DrawMesh(parts[p].mesh, parts[p].matrix, bakeMaterial, parts[p].subMesh, 0, blocks[p]);
                        ShaderUtil.RestoreAsyncCompilation(cmd);
                        Graphics.ExecuteCommandBuffer(cmd);

                        RenderTexture.active = albedoRT;
                        albedoAtlas.ReadPixels(new Rect(0, 0, frameSize, frameSize), ix * frameSize, iy * frameSize, false);
                        RenderTexture.active = dataRT;
                        dataAtlas.ReadPixels(new Rect(0, 0, frameSize, frameSize), ix * frameSize, iy * frameSize, false);
                    }
            }
            finally
            {
                RenderTexture.active = previousActive;
                cmd.Release();
                RenderTexture.ReleaseTemporary(albedoRT);
                RenderTexture.ReleaseTemporary(dataRT);
                RenderTexture.ReleaseTemporary(depthRT);
                Object.DestroyImmediate(bakeMaterial);
            }

            var albedoPixels = albedoAtlas.GetPixels32();
            var dataPixels = dataAtlas.GetPixels32();
            Dilate(albedoPixels, dataPixels, atlasSize, Mathf.Max(4, frameSize / 8));
            albedoAtlas.SetPixels32(albedoPixels);
            dataAtlas.SetPixels32(dataPixels);

            string folder = ImpostorLODWiring.Folder(key);
            EnsureFolder(folder);
            string albedoPath = folder + "/" + key + "_ImpostorAlbedo.png";
            string dataPath = folder + "/" + key + "_ImpostorData.png";
            File.WriteAllBytes(albedoPath, albedoAtlas.EncodeToPNG());
            File.WriteAllBytes(dataPath, dataAtlas.EncodeToPNG());
            Object.DestroyImmediate(albedoAtlas);
            Object.DestroyImmediate(dataAtlas);
            ImportAtlas(albedoPath, true, atlasSize);
            ImportAtlas(dataPath, false, atlasSize);

            SaveQuadMesh(key, center, radius);
            SaveMaterial(key, runtimeShader, parts, frames, center, radius, settings,
                AssetDatabase.LoadAssetAtPath<Texture2D>(albedoPath), AssetDatabase.LoadAssetAtPath<Texture2D>(dataPath));

            if (settings.wirePrefab)
            {
                string prefabPath = AssetDatabase.GetAssetPath(prefab);
                if (!ImpostorLODWiring.WirePrefab(prefabPath, key, settings.farForest))
                    Debug.LogWarning("[Impostor] " + key + " has no LODGroup: impostor baked but not wired.");
            }
            return true;
        }

        /// <summary>Meshes of the most detailed LOD (or all mesh renderers), in prefab root space.</summary>
        private static List<Part> CollectParts(GameObject prefab)
        {
            var renderers = new List<Renderer>();
            var lodGroup = prefab.GetComponent<LODGroup>();
            if (lodGroup != null && lodGroup.lodCount > 0)
                renderers.AddRange(lodGroup.GetLODs()[0].renderers);
            else
                renderers.AddRange(prefab.GetComponentsInChildren<MeshRenderer>(false));

            var toRoot = prefab.transform.worldToLocalMatrix;
            var parts = new List<Part>();
            foreach (var r in renderers)
            {
                if (r == null || r.name == ImpostorLODWiring.ChildName || !(r is MeshRenderer)) continue;
                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                var materials = r.sharedMaterials;
                for (int s = 0; s < mf.sharedMesh.subMeshCount; s++)
                {
                    var mat = s < materials.Length ? materials[s] : (materials.Length > 0 ? materials[materials.Length - 1] : null);
                    if (mat == null) continue;
                    parts.Add(new Part { mesh = mf.sharedMesh, subMesh = s, matrix = toRoot * r.transform.localToWorldMatrix, material = mat });
                }
            }
            return parts;
        }

        private static void ComputeSphere(List<Part> parts, out Vector3 center, out float radius)
        {
            var bounds = new Bounds();
            bool first = true;
            var cache = new Dictionary<Mesh, Vector3[]>();
            foreach (var part in parts)
            {
                Vector3[] verts;
                if (!cache.TryGetValue(part.mesh, out verts)) cache[part.mesh] = verts = part.mesh.vertices;
                foreach (var v in verts)
                {
                    var p = part.matrix.MultiplyPoint3x4(v);
                    if (first) { bounds = new Bounds(p, Vector3.zero); first = false; }
                    else bounds.Encapsulate(p);
                }
            }
            center = bounds.center;
            float r2 = 0f;
            foreach (var part in parts)
                foreach (var v in cache[part.mesh])
                    r2 = Mathf.Max(r2, (part.matrix.MultiplyPoint3x4(v) - center).sqrMagnitude);
            radius = Mathf.Max(0.01f, Mathf.Sqrt(r2) * 1.02f);
        }

        private static MaterialPropertyBlock BakeProperties(Material mat)
        {
            var block = new MaterialPropertyBlock();
            bool foliage = mat.shader != null && mat.shader.name == FoliageShaderName;
            string texName = mat.HasProperty("_BaseMap") ? "_BaseMap" : (mat.HasProperty("_MainTex") ? "_MainTex" : null);
            Texture tex = texName != null ? mat.GetTexture(texName) : null;
            block.SetTexture("_BaseMap", tex != null ? tex : Texture2D.whiteTexture);
            if (texName != null)
            {
                Vector2 scale = mat.GetTextureScale(texName), offset = mat.GetTextureOffset(texName);
                block.SetVector("_BaseMap_ST", new Vector4(scale.x, scale.y, offset.x, offset.y));
            }
            else block.SetVector("_BaseMap_ST", new Vector4(1, 1, 0, 0));

            Color color = mat.HasProperty("_BaseColor") ? mat.GetColor("_BaseColor") : (mat.HasProperty("_Color") ? mat.GetColor("_Color") : Color.white);
            block.SetColor("_BaseColor", color);
            bool clip = foliage || mat.IsKeywordEnabled("_ALPHATEST_ON") || (mat.HasProperty("_AlphaClip") && mat.GetFloat("_AlphaClip") > 0.5f);
            block.SetFloat("_ClipEnabled", clip ? 1f : 0f);
            block.SetFloat("_Cutoff", mat.HasProperty("_Cutoff") ? mat.GetFloat("_Cutoff") : 0.5f);
            block.SetFloat("_IsFoliage", foliage ? 1f : 0f);
            block.SetFloat("_NormalUp", foliage && mat.HasProperty("_NormalUp") ? mat.GetFloat("_NormalUp") : 0f);
            block.SetFloat("_RootDarken", foliage && mat.HasProperty("_RootDarken") ? mat.GetFloat("_RootDarken") : 0f);
            block.SetFloat("_RootHeight", foliage && mat.HasProperty("_RootHeight") ? mat.GetFloat("_RootHeight") : 0.5f);
            return block;
        }

        /// <summary>
        /// Pushes colour (and data) into empty texels so that bilinear filtering and mipmaps do
        /// not bleed black around the silhouettes. Coverage (albedo alpha) is left untouched.
        /// </summary>
        private static void Dilate(Color32[] albedo, Color32[] data, int size, int iterations)
        {
            var filled = new bool[albedo.Length];
            for (int i = 0; i < albedo.Length; i++) filled[i] = albedo[i].a > 0;
            var next = new List<int>();
            for (int it = 0; it < iterations; it++)
            {
                next.Clear();
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        int i = y * size + x;
                        if (filled[i]) continue;
                        int r = 0, g = 0, b = 0, dr = 0, dg = 0, db = 0, da = 0, n = 0;
                        for (int k = 0; k < 4; k++)
                        {
                            int nx = x + (k == 0 ? 1 : k == 1 ? -1 : 0);
                            int ny = y + (k == 2 ? 1 : k == 3 ? -1 : 0);
                            if (nx < 0 || ny < 0 || nx >= size || ny >= size) continue;
                            int j = ny * size + nx;
                            if (!filled[j]) continue;
                            r += albedo[j].r; g += albedo[j].g; b += albedo[j].b;
                            dr += data[j].r; dg += data[j].g; db += data[j].b; da += data[j].a;
                            n++;
                        }
                        if (n == 0) continue;
                        albedo[i] = new Color32((byte)(r / n), (byte)(g / n), (byte)(b / n), 0);
                        data[i] = new Color32((byte)(dr / n), (byte)(dg / n), (byte)(db / n), (byte)(da / n));
                        next.Add(i);
                    }
                if (next.Count == 0) break;
                foreach (int i in next) filled[i] = true;
            }
        }

        private static void ImportAtlas(string path, bool isAlbedo, int size)
        {
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = isAlbedo;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = false;
            importer.mipmapEnabled = true;
            importer.mipmapFilter = TextureImporterMipFilter.BoxFilter;
            importer.mipMapsPreserveCoverage = isAlbedo;
            importer.alphaTestReferenceValue = 0.5f;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.anisoLevel = 1;
            importer.maxTextureSize = size;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.SaveAndReimport();
        }

        private static void SaveQuadMesh(string key, Vector3 center, float radius)
        {
            var mesh = new Mesh { name = key + "_ImpostorQuad" };
            // Positions are rebuilt by the vertex shader (camera-facing billboard); the bounds
            // must enclose the bounding sphere for culling and LOD size.
            mesh.vertices = new[]
            {
                center + new Vector3(-radius, -radius, 0f), center + new Vector3(radius, -radius, 0f),
                center + new Vector3(-radius, radius, 0f), center + new Vector3(radius, radius, 0f),
            };
            mesh.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) };
            mesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            mesh.triangles = new[] { 0, 2, 1, 1, 2, 3 };
            mesh.bounds = new Bounds(center, Vector3.one * (2f * radius));

            string path = ImpostorLODWiring.MeshPath(key);
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null)
            {
                EditorUtility.CopySerialized(mesh, existing);
                Object.DestroyImmediate(mesh);
                EditorUtility.SetDirty(existing);
            }
            else AssetDatabase.CreateAsset(mesh, path);
        }

        private static readonly string[] FoliageLookProperties =
        {
            "_BaseColor", "_DryColor", "_DryAmount", "_VariationScale", "_HueColor", "_HueAmount",
            "_BrightnessVariation", "_Brightness", "_Saturation", "_Wrap", "_Translucency", "_AmbientBoost",
        };

        private static void SaveMaterial(string key, Shader shader, List<Part> parts, int frames, Vector3 center, float radius,
            Settings settings, Texture2D albedo, Texture2D data)
        {
            string path = ImpostorLODWiring.MaterialPath(key);
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            bool created = mat == null;
            if (created) mat = new Material(shader) { name = key + "_Impostor" };
            else mat.shader = shader;

            mat.SetTexture("_AlbedoAtlas", albedo);
            mat.SetTexture("_DataAtlas", data);
            mat.SetFloat("_Frames", frames);
            mat.SetVector("_ImpostorCenterRadius", new Vector4(center.x, center.y, center.z, radius));
            mat.SetFloat("_ImpostorLodStart", settings.lodStart);
            mat.SetFloat("_ImpostorLodCull", settings.lodCull);

            // Same look as the source foliage material (first FoliageURP one found).
            foreach (var part in parts)
            {
                if (part.material.shader == null || part.material.shader.name != FoliageShaderName) continue;
                foreach (var prop in FoliageLookProperties)
                {
                    if (!part.material.HasProperty(prop)) continue;
                    if (prop.EndsWith("Color")) mat.SetColor(prop, part.material.GetColor(prop));
                    else mat.SetFloat(prop, part.material.GetFloat(prop));
                }
                break;
            }
            mat.enableInstancing = true;

            if (created) AssetDatabase.CreateAsset(mat, path);
            else EditorUtility.SetDirty(mat);
        }

        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;
            string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }
    }
}
