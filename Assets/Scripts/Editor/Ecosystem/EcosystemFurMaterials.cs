using System.IO;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Ecosystem
{
    /// <summary>
    /// "Realistic" fur for the imported bear and rabbit (the Asset Store
    /// textures are cartoon): new albedo textures repainted from the originals
    /// and masks baked from the mesh (height, front, normal in UV space),
    /// plus a tiled fur detail (albedo x2 + normal). Writes copies only:
    /// Assets/Textures/Creatures/ and Assets/Materials/Creatures/; the Asset
    /// Store files are read, never modified. Then the Bear / Rabbit prefabs use
    /// the new materials.
    ///   - Bear: dark desaturated brown, darker legs and paws, lighter muzzle,
    ///     matte, dark eyes instead of the white cartoon sclera.
    ///   - Rabbit: wild agouti brown-grey (ticked hairs), lighter belly.
    /// </summary>
    public static class EcosystemFurMaterials
    {
        const string BearAlbedo = "Assets/AssetsStore/Blink/Art/Animals/Stylized/Bear/Bear_Textures/Stylized_Bear_Albedo4.png";
        const string BearNormal = "Assets/AssetsStore/Blink/Art/Animals/Stylized/Bear/Bear_Textures/Stylized_Bear_Normal.png";
        const string BearAO = "Assets/AssetsStore/Blink/Art/Animals/Stylized/Bear/Bear_Textures/Stylized_Bear_AO.png";
        const string BearModel = "Assets/AssetsStore/Blink/Art/Animals/Stylized/Bear/Bear_Meshes/Bear.fbx";
        const string RabbitAlbedo = "Assets/AssetsStore/Rabbits/Texture/Rabbit1.png";
        const string RabbitNormal = "Assets/AssetsStore/Rabbits/Texture/Rabbit_Normal.png";
        const string RabbitModel = "Assets/AssetsStore/Rabbits/Model/Rabbit.fbx";

        const string TextureFolder = "Assets/Textures/Creatures";
        const string MaterialFolder = "Assets/Materials/Creatures";
        public const string BearMaterialPath = MaterialFolder + "/Bear_Realistic.mat";
        public const string RabbitMaterialPath = MaterialFolder + "/Rabbit_Wild.mat";
        const string FurDetailAlbedo = TextureFolder + "/FurDetail_Albedo.png";
        const string FurDetailNormal = TextureFolder + "/FurDetail_Normal.png";

        const int MaskSize = 512;

        [MenuItem("Tools/Claudius/Ecosystem/Build Realistic Fur Materials")]
        public static void BuildAll()
        {
            EnsureFolder(TextureFolder);
            EnsureFolder(MaterialFolder);
            ConfigureTexture(FurDetailAlbedo, false, true);
            ConfigureTexture(FurDetailNormal, true, true);

            string bearTex = Repaint(BearAlbedo, BearModel, "Bear_Realistic_Albedo.png", BearPixel);
            string rabbitTex = Repaint(RabbitAlbedo, RabbitModel, "Rabbit_Wild_Albedo.png", RabbitPixel);

            Material bear = MakeMaterial(BearMaterialPath, bearTex, BearNormal, BearAO, 0.08f, 0.7f, 6f);
            Material rabbit = MakeMaterial(RabbitMaterialPath, rabbitTex, RabbitNormal, null, 0.1f, 0.5f, 10f);

            AssignToPrefab("Assets/Prefabs/Creatures/Bear.prefab", r => bear);
            AssignToPrefab("Assets/Prefabs/Creatures/Rabbit.prefab",
                r => r.name.IndexOf("eye", System.StringComparison.OrdinalIgnoreCase) >= 0 ? null : rabbit);
            AssetDatabase.SaveAssets();
            Debug.Log("[Ecosystem] Realistic fur materials built: " + BearMaterialPath + ", " + RabbitMaterialPath);
        }

        // ===== Repaint =====

        struct Masks
        {
            public float[] Height;  // 0 = feet, 1 = top of the body
            public float[] Front;   // 0 = back, 1 = nose
            public float[] Down;    // 1 = surface facing the ground (belly)
            public bool[] Covered;
        }

        delegate Color PixelPainter(Color original, float u, float v, float height, float front, float down, float noise);

        static string Repaint(string albedoPath, string modelPath, string outputName, PixelPainter painter)
        {
            var source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            source.LoadImage(File.ReadAllBytes(albedoPath)); // the asset itself stays untouched (not readable)
            Masks masks = BakeMasks(modelPath);

            int w = source.width, h = source.height;
            Color[] pixels = source.GetPixels();
            var rng = new System.Random(12345);
            for (int y = 0; y < h; y++)
            {
                float v = (y + 0.5f) / h;
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w;
                    int mi = MaskIndex(u, v);
                    float noise = (float)rng.NextDouble();
                    int i = y * w + x;
                    Color c = painter(pixels[i], u, v, masks.Height[mi], masks.Front[mi], masks.Down[mi], noise);
                    c.a = pixels[i].a;
                    pixels[i] = c;
                }
            }
            var output = new Texture2D(w, h, TextureFormat.RGBA32, false);
            output.SetPixels(pixels);
            output.Apply();
            string path = TextureFolder + "/" + outputName;
            File.WriteAllBytes(path, output.EncodeToPNG());
            Object.DestroyImmediate(source);
            Object.DestroyImmediate(output);
            AssetDatabase.ImportAsset(path);
            ConfigureTexture(path, false, false);
            return path;
        }

        static int MaskIndex(float u, float v)
        {
            int mx = Mathf.Clamp((int)(u * MaskSize), 0, MaskSize - 1);
            int my = Mathf.Clamp((int)(v * MaskSize), 0, MaskSize - 1);
            return my * MaskSize + mx;
        }

        /// <summary>Rasterises the mesh triangles in UV space: height / front / facing-down per texel.</summary>
        static Masks BakeMasks(string modelPath)
        {
            Mesh mesh = FindMesh(modelPath);
            int n = MaskSize * MaskSize;
            var m = new Masks { Height = new float[n], Front = new float[n], Down = new float[n], Covered = new bool[n] };
            for (int i = 0; i < n; i++) { m.Height[i] = 0.5f; m.Front[i] = 0.5f; }
            if (mesh == null) return m;

            Vector3[] verts = mesh.vertices;
            Vector3[] normals = mesh.normals;
            Vector2[] uvs = mesh.uv;
            int[] tris = mesh.triangles;
            Bounds b = mesh.bounds;
            // Model axes: the longest horizontal extent is the body (front = +Z or +X).
            bool alongZ = b.size.z >= b.size.x;

            for (int t = 0; t < tris.Length; t += 3)
            {
                int a = tris[t], c1 = tris[t + 1], c2 = tris[t + 2];
                Vector2 p0 = uvs[a] * MaskSize, p1 = uvs[c1] * MaskSize, p2 = uvs[c2] * MaskSize;
                int minX = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(p0.x, Mathf.Min(p1.x, p2.x))));
                int maxX = Mathf.Min(MaskSize - 1, Mathf.CeilToInt(Mathf.Max(p0.x, Mathf.Max(p1.x, p2.x))));
                int minY = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(p0.y, Mathf.Min(p1.y, p2.y))));
                int maxY = Mathf.Min(MaskSize - 1, Mathf.CeilToInt(Mathf.Max(p0.y, Mathf.Max(p1.y, p2.y))));
                float area = (p1.x - p0.x) * (p2.y - p0.y) - (p2.x - p0.x) * (p1.y - p0.y);
                if (Mathf.Abs(area) < 1e-6f) continue;

                for (int y = minY; y <= maxY; y++)
                    for (int x = minX; x <= maxX; x++)
                    {
                        var p = new Vector2(x + 0.5f, y + 0.5f);
                        float w0 = ((p1.x - p.x) * (p2.y - p.y) - (p2.x - p.x) * (p1.y - p.y)) / area;
                        float w1 = ((p2.x - p.x) * (p0.y - p.y) - (p0.x - p.x) * (p2.y - p.y)) / area;
                        float w2 = 1f - w0 - w1;
                        const float Pad = -0.02f; // a little over the edges (seams)
                        if (w0 < Pad || w1 < Pad || w2 < Pad) continue;
                        Vector3 pos = verts[a] * w0 + verts[c1] * w1 + verts[c2] * w2;
                        Vector3 nor = (normals.Length > 0 ? normals[a] * w0 + normals[c1] * w1 + normals[c2] * w2 : Vector3.up).normalized;
                        int i = y * MaskSize + x;
                        m.Height[i] = Mathf.InverseLerp(b.min.y, b.max.y, pos.y);
                        m.Front[i] = alongZ ? Mathf.InverseLerp(b.min.z, b.max.z, pos.z) : Mathf.InverseLerp(b.min.x, b.max.x, pos.x);
                        m.Down[i] = Mathf.Clamp01(-nor.y);
                        m.Covered[i] = true;
                    }
            }
            return m;
        }

        /// <summary>
        /// Body mesh in its rest pose, model space (Y up): skinned meshes are
        /// baked through their bones (some FBX store the mesh in another axis
        /// system and in centimetres).
        /// </summary>
        static Mesh FindMesh(string modelPath)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (model == null) return null;
            var instance = (GameObject)Object.Instantiate(model);
            try
            {
                foreach (SkinnedMeshRenderer smr in instance.GetComponentsInChildren<SkinnedMeshRenderer>())
                {
                    if (smr.name.IndexOf("eye", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    var baked = new Mesh();
                    smr.BakeMesh(baked, true);
                    // BakeMesh is in the renderer's space: bring it to the model root space.
                    Matrix4x4 toRoot = instance.transform.worldToLocalMatrix * smr.transform.localToWorldMatrix;
                    Vector3[] v = baked.vertices;
                    Vector3[] n = baked.normals;
                    for (int i = 0; i < v.Length; i++) v[i] = toRoot.MultiplyPoint3x4(v[i]);
                    for (int i = 0; i < n.Length; i++) n[i] = toRoot.MultiplyVector(n[i]).normalized;
                    baked.vertices = v;
                    baked.normals = n;
                    baked.RecalculateBounds();
                    return baked;
                }
                foreach (MeshFilter mf in instance.GetComponentsInChildren<MeshFilter>())
                    if (mf.sharedMesh != null) return mf.sharedMesh;
                return null;
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }

        // ===== Painters =====

        static float Luma(Color c) => c.r * 0.299f + c.g * 0.587f + c.b * 0.114f;

        static float Saturation(Color c)
        {
            float max = Mathf.Max(c.r, Mathf.Max(c.g, c.b)), min = Mathf.Min(c.r, Mathf.Min(c.g, c.b));
            return max <= 0.001f ? 0f : (max - min) / max;
        }

        static Color BearPixel(Color o, float u, float v, float height, float front, float down, float noise)
        {
            float l = Luma(o);
            float sat = Saturation(o);

            // Eyes (white cartoon sclera island): dark brown eye, the black pupil stays.
            if (u > 0.235f && u < 0.40f && v > 0.775f)
                return l > 0.5f ? new Color(0.10f, 0.065f, 0.04f) : new Color(l * 0.4f, l * 0.3f, l * 0.25f);

            // Tongue / mouth (pink, purple): kept, toned down.
            bool reddish = o.r > o.g * 1.25f && o.b > o.g * 0.9f;
            if (sat > 0.25f && reddish) return Color.Lerp(o, new Color(l, l * 0.85f, l * 0.8f), 0.45f) * 0.8f;

            // Teeth and claws (light, grey): ivory, a bit dull.
            if (l > 0.72f && sat < 0.12f) return new Color(0.70f, 0.64f, 0.54f) * Mathf.Lerp(0.85f, 1f, l);

            // Fur: dark desaturated brown following the original shading.
            float shade = Mathf.Pow(Mathf.Clamp01(l * 1.15f), 0.9f);
            Color dark = new Color(0.16f, 0.10f, 0.058f), light = new Color(0.52f, 0.35f, 0.21f);
            Color fur = Color.Lerp(dark, light, shade);
            fur = Color.Lerp(fur, new Color(l, l, l) * 0.5f, 0.05f); // a hint of grey hair

            // Darker legs and paws, lighter muzzle.
            float legs = 1f - Mathf.SmoothStep(0.10f, 0.34f, height);
            fur *= Mathf.Lerp(1f, 0.6f, legs);
            float muzzle = Mathf.SmoothStep(0.86f, 0.96f, front) * Mathf.SmoothStep(0.35f, 0.5f, height);
            fur = Color.Lerp(fur, new Color(0.56f, 0.43f, 0.30f) * Mathf.Lerp(0.75f, 1.1f, shade), muzzle * 0.6f);

            // Per-texel grain (individual hairs).
            fur *= Mathf.Lerp(0.92f, 1.06f, noise);
            return fur;
        }

        static Color RabbitPixel(Color o, float u, float v, float height, float front, float down, float noise)
        {
            float l = Luma(o);
            float sat = Saturation(o);

            if (l < 0.25f) return o;                       // eye
            if (sat > 0.22f)                               // inner ears, nose: less candy pink
                return Color.Lerp(o, new Color(0.55f, 0.42f, 0.36f) * Mathf.Lerp(0.8f, 1.05f, l), 0.8f);

            // Agouti: ticked hairs, dark base with lighter tips, brown-grey overall.
            Color baseFur = new Color(0.47f, 0.365f, 0.25f);
            Color tick = noise < 0.35f ? new Color(0.22f, 0.16f, 0.10f)
                       : noise > 0.85f ? new Color(0.70f, 0.60f, 0.45f)
                       : baseFur;
            Color fur = Color.Lerp(baseFur, tick, 0.55f);
            // Back slightly darker, belly / under the chin cream.
            fur *= Mathf.Lerp(1.05f, 0.85f, Mathf.SmoothStep(0.6f, 1f, height));
            float belly = Mathf.SmoothStep(0.25f, 0.7f, down) * (1f - Mathf.SmoothStep(0.55f, 0.8f, height));
            fur = Color.Lerp(fur, new Color(0.80f, 0.75f, 0.66f) * Mathf.Lerp(0.95f, 1.05f, noise), belly);
            return fur;
        }

        // ===== Assets =====

        static Material MakeMaterial(string path, string albedo, string normal, string occlusion, float smoothness, float detailNormalScale, float detailTiling)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(m, path);
            }
            m.shader = Shader.Find("Universal Render Pipeline/Lit");
            var keywords = new System.Collections.Generic.List<string>();
            Texture baseMap = AssetDatabase.LoadAssetAtPath<Texture>(albedo);
            m.SetTexture("_BaseMap", baseMap);
            m.SetTexture("_MainTex", baseMap);
            m.SetColor("_BaseColor", Color.white);
            m.SetFloat("_Metallic", 0f);
            m.SetFloat("_Smoothness", smoothness);
            m.SetFloat("_SpecularHighlights", 0f);
            m.SetFloat("_EnvironmentReflections", 0f);
            keywords.Add("_SPECULARHIGHLIGHTS_OFF");
            keywords.Add("_ENVIRONMENTREFLECTIONS_OFF");
            Texture n = AssetDatabase.LoadAssetAtPath<Texture>(normal);
            if (n != null) { m.SetTexture("_BumpMap", n); m.SetFloat("_BumpScale", 1f); keywords.Add("_NORMALMAP"); }
            Texture ao = occlusion != null ? AssetDatabase.LoadAssetAtPath<Texture>(occlusion) : null;
            if (ao != null) { m.SetTexture("_OcclusionMap", ao); m.SetFloat("_OcclusionStrength", 1f); keywords.Add("_OCCLUSIONMAP"); }

            // Fur detail (tiled): strands in the albedo (x2) and the normal.
            m.SetTexture("_DetailAlbedoMap", AssetDatabase.LoadAssetAtPath<Texture>(FurDetailAlbedo));
            m.SetTexture("_DetailNormalMap", AssetDatabase.LoadAssetAtPath<Texture>(FurDetailNormal));
            m.SetFloat("_DetailAlbedoMapScale", 1f);
            m.SetFloat("_DetailNormalMapScale", detailNormalScale);
            m.SetTextureScale("_DetailAlbedoMap", new Vector2(detailTiling, detailTiling));
            keywords.Add("_DETAIL_MULX2");

            m.SetColor("_EmissionColor", Color.black);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            m.shaderKeywords = keywords.ToArray();
            EditorUtility.SetDirty(m);
            return m;
        }

        static void AssignToPrefab(string prefabPath, System.Func<Renderer, Material> pick)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                {
                    Material m = pick(r);
                    if (m == null) continue;
                    var mats = r.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++) mats[i] = m;
                    r.sharedMaterials = mats;
                }
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        static void ConfigureTexture(string path, bool normalMap, bool repeat)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) return;
            importer.textureType = normalMap ? TextureImporterType.NormalMap : TextureImporterType.Default;
            importer.sRGBTexture = !normalMap;
            importer.wrapMode = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
            importer.mipmapEnabled = true;
            importer.SaveAndReimport();
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
