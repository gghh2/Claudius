using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Generates the creature footprint textures (albedo + normal map) and their
/// materials (URP decal + transparent URP Lit for quads), procedurally. Re-run safe: overwrites the PNGs and
/// updates the materials in place (GUIDs kept, prefab references survive).
///
/// Footprints are drawn as a LEFT foot, toes pointing up (+V) — the runtime
/// mirrors them for the right foot (see CreatureFootprints).
/// </summary>
public static class FootprintAssetGenerator
{
    const string Folder = "Assets/Textures/Creatures/Footprints";
    const string DecalShaderName = "Shader Graphs/Decal";
    const int Resolution = 256;

    const string LitShaderName = "Universal Render Pipeline/Lit";

    // Decal (DecalProjector) and quad (transparent URP Lit) materials per print shape.
    public const string TheropodMaterialPath = Folder + "/M_Footprint_Theropod.mat";
    public const string SauropodMaterialPath = Folder + "/M_Footprint_Sauropod.mat";
    public const string TheropodQuadMaterialPath = Folder + "/M_Footprint_Theropod_Quad.mat";
    public const string SauropodQuadMaterialPath = Folder + "/M_Footprint_Sauropod_Quad.mat";
    // Dromaeosaur (Velociraptor): functionally two-toed, the sickle claw (II) held off the ground.
    public const string RaptorMaterialPath = Folder + "/M_Footprint_Raptor.mat";
    public const string RaptorQuadMaterialPath = Folder + "/M_Footprint_Raptor_Quad.mat";
    // Sauropod front foot (manus): a horseshoe crescent, open to the rear, printed just ahead of the pes.
    public const string SauropodManusMaterialPath = Folder + "/M_Footprint_SauropodManus.mat";
    public const string SauropodManusQuadMaterialPath = Folder + "/M_Footprint_SauropodManus_Quad.mat";

    // Damp, compressed soil: a darker tint of the ground, never black (the hollow reads through the normal map).
    // Damp mud pressed by the foot (ref: dark, sharp-edged dents in reddish-brown mud).
    static readonly Color InnerColor = new Color(0.15f, 0.10f, 0.07f);
    static readonly Color RimColor = new Color(0.28f, 0.20f, 0.14f);
    /// <summary>Max opacity of the print: the ground stays visible through it (impression, not a drawing).</summary>
    const float MaxAlpha = 0.7f;
    /// <summary>The pushed-up rim lives in the normal map; only a trace of it in the alpha so its relief is lit.</summary>
    const float RimAlpha = 0.2f;
    const float NormalStrength = 4f;

    [MenuItem("Tools/Creatures/Generate Footprint Textures")]
    public static void GenerateAll()
    {
        Directory.CreateDirectory(Folder);
        // Small depth ramps: crisp-edged dents, not soft smudges.
        Generate("Theropod", TheropodShape, 0.02f, TheropodMaterialPath, TheropodQuadMaterialPath);
        Generate("Raptor", RaptorShape, 0.016f, RaptorMaterialPath, RaptorQuadMaterialPath);
        Generate("Sauropod", SauropodShape, 0.07f, SauropodMaterialPath, SauropodQuadMaterialPath);
        Generate("SauropodManus", SauropodManusShape, 0.05f, SauropodManusMaterialPath, SauropodManusQuadMaterialPath);
        AssetDatabase.SaveAssets();
        Debug.Log("[Creature] Footprint textures and decal materials generated in " + Folder);
    }

    // ---------------------------------------------------------------- shapes
    // Signed distance in UV units (negative inside). Second value: extra depth (claws).

    /// <summary>Large theropod (T-rex): broad heel, three thick toes.</summary>
    static float TheropodShape(Vector2 p, out float clawDepth)
    {
        float d = Ellipse(p, new Vector2(0.5f, 0.25f), new Vector2(0.15f, 0.14f));
        clawDepth = 0f;

        // Middle toe (III), outer toe (IV, image left), inner toe (II, image right).
        d = SmoothMin(d, Toe(p, new Vector2(0.50f, 0.32f), new Vector2(0.50f, 0.84f), 0.095f, ref clawDepth), 0.05f);
        d = SmoothMin(d, Toe(p, new Vector2(0.44f, 0.32f), new Vector2(0.20f, 0.72f), 0.085f, ref clawDepth), 0.05f);
        d = SmoothMin(d, Toe(p, new Vector2(0.56f, 0.32f), new Vector2(0.80f, 0.67f), 0.085f, ref clawDepth), 0.05f);
        return d;
    }

    /// <summary>
    /// Velociraptor: long, slender and functionally two-toed (III and IV, nearly parallel); the sickle claw of
    /// toe II is held off the ground and leaves only a small pad mark near the heel.
    /// </summary>
    static float RaptorShape(Vector2 p, out float clawDepth)
    {
        float d = Ellipse(p, new Vector2(0.49f, 0.2f), new Vector2(0.07f, 0.09f));
        clawDepth = 0f;
        d = SmoothMin(d, Toe(p, new Vector2(0.50f, 0.24f), new Vector2(0.54f, 0.87f), 0.055f, ref clawDepth), 0.04f);   // III
        d = SmoothMin(d, Toe(p, new Vector2(0.46f, 0.24f), new Vector2(0.37f, 0.78f), 0.05f, ref clawDepth), 0.04f);    // IV (outer)
        d = SmoothMin(d, Ellipse(p, new Vector2(0.575f, 0.33f), new Vector2(0.03f, 0.04f)), 0.03f);                     // II pad
        return d;
    }

    static float Toe(Vector2 p, Vector2 from, Vector2 tip, float radius, ref float clawDepth)
    {
        // Tapered, slightly knobbly digit (phalanx pads).
        float t = SegmentParam(p, from, tip);
        float r = Mathf.Lerp(radius, radius * 0.45f, t) * (1f + 0.1f * Mathf.Sin(t * Mathf.PI * 3f));
        float d = Vector2.Distance(p, Vector2.Lerp(from, tip, t)) - r;

        // Claw: thin, deeper scratch beyond the tip.
        Vector2 dir = (tip - from).normalized;
        Vector2 clawEnd = tip + dir * 0.075f;
        float tc = SegmentParam(p, tip, clawEnd);
        float claw = Vector2.Distance(p, Vector2.Lerp(tip, clawEnd, tc)) - Mathf.Lerp(0.02f, 0.004f, tc);
        clawDepth = Mathf.Max(clawDepth, Smooth01(-claw / 0.012f) * 0.5f);
        return Mathf.Min(d, claw);
    }

    static float SauropodShape(Vector2 p, out float clawDepth)
    {
        // Egg-shaped pad, wider at the front.
        Vector2 c = new Vector2(0.5f, 0.46f);
        float widen = 1f + 0.14f * (p.y - c.y) / 0.4f;
        float d = Ellipse(p, c, new Vector2(0.33f * widen, 0.39f));
        clawDepth = 0f;

        // Three blunt claw marks along the inner front edge (image right).
        Vector2[] claws = { new Vector2(0.56f, 0.82f), new Vector2(0.69f, 0.76f), new Vector2(0.78f, 0.64f) };
        foreach (Vector2 claw in claws)
        {
            Vector2 outward = (claw - c).normalized;
            float m = Ellipse(Rotate(p - claw, outward) + claw, claw, new Vector2(0.035f, 0.06f));
            clawDepth = Mathf.Max(clawDepth, Smooth01(-m / 0.02f) * 0.6f);
            d = Mathf.Min(d, m);
        }
        return d;
    }

    /// <summary>Sauropod manus: U-shaped crescent (columnar digits, no pads), convex forward, open to the rear.</summary>
    static float SauropodManusShape(Vector2 p, out float clawDepth)
    {
        clawDepth = 0f;
        float outer = Ellipse(p, new Vector2(0.5f, 0.5f), new Vector2(0.38f, 0.25f));
        float inner = Ellipse(p, new Vector2(0.5f, 0.36f), new Vector2(0.24f, 0.17f));
        float d = Mathf.Max(outer, -inner);
        // Thumb claw (digit I): a small deeper mark at the inner front edge (image right).
        float thumb = Ellipse(p, new Vector2(0.74f, 0.62f), new Vector2(0.035f, 0.05f));
        clawDepth = Smooth01(-thumb / 0.02f) * 0.5f;
        return Mathf.Min(d, thumb);
    }

    // ------------------------------------------------------------ generation

    static void Generate(string name, ShapeFunc shape, float depthRamp, string decalMaterialPath, string quadMaterialPath)
    {
        int n = Resolution;
        var height = new float[n * n];
        var albedo = new Color[n * n];
        var rng = new System.Random(name.GetHashCode());
        float noiseSeed = (float)rng.NextDouble() * 100f;

        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            Vector2 p = new Vector2((x + 0.5f) / n, (y + 0.5f) / n);
            float d = shape(p, out float clawDepth);

            float noise = Mathf.PerlinNoise(noiseSeed + p.x * 18f, noiseSeed + p.y * 18f);
            float depth = Smooth01(-d / depthRamp) * (0.85f + 0.3f * noise) + clawDepth;
            float rim = 0.35f * Mathf.Exp(-Sqr((d - 0.022f) / 0.018f)) * (0.6f + 0.8f * noise);

            float border = Smooth01(Mathf.Min(Mathf.Min(p.x, 1f - p.x), Mathf.Min(p.y, 1f - p.y)) / 0.04f);
            height[y * n + x] = (rim - depth) * border;

            float alpha = Mathf.Clamp01(Mathf.Min(depth, 1f) * MaxAlpha + rim * RimAlpha) * border;
            alpha = Mathf.Min(alpha, MaxAlpha);
            Color c = Color.Lerp(RimColor, InnerColor, Mathf.Clamp01(depth));
            c.a = alpha;
            albedo[y * n + x] = c;
        }

        string albedoPath = $"{Folder}/T_Footprint_{name}_Albedo.png";
        string normalPath = $"{Folder}/T_Footprint_{name}_Normal.png";
        WritePng(albedoPath, albedo, n);
        WritePng(normalPath, NormalsFromHeight(height, n, NormalStrength), n);

        ConfigureImporter(albedoPath, normalMap: false);
        ConfigureImporter(normalPath, normalMap: true);

        var albedoTex = AssetDatabase.LoadAssetAtPath<Texture2D>(albedoPath);
        var normalTex = AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath);
        CreateOrUpdateDecalMaterial(decalMaterialPath, albedoTex, normalTex);
        CreateOrUpdateQuadMaterial(quadMaterialPath, albedoTex, normalTex);
    }

    static Color[] NormalsFromHeight(float[] height, int n, float strength)
    {
        var normals = new Color[n * n];
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float dx = height[y * n + Mathf.Min(x + 1, n - 1)] - height[y * n + Mathf.Max(x - 1, 0)];
            float dy = height[Mathf.Min(y + 1, n - 1) * n + x] - height[Mathf.Max(y - 1, 0) * n + x];
            Vector3 normal = new Vector3(-dx * strength * n / 64f, -dy * strength * n / 64f, 1f).normalized;
            normals[y * n + x] = new Color(normal.x * 0.5f + 0.5f, normal.y * 0.5f + 0.5f, normal.z * 0.5f + 0.5f, 1f);
        }
        return normals;
    }

    static void WritePng(string path, Color[] pixels, int n)
    {
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false, true);
        tex.SetPixels(pixels);
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
    }

    static void ConfigureImporter(string path, bool normalMap)
    {
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType = normalMap ? TextureImporterType.NormalMap : TextureImporterType.Default;
        importer.sRGBTexture = !normalMap;
        importer.alphaIsTransparency = !normalMap;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.mipmapEnabled = true;
        importer.maxTextureSize = Resolution;
        importer.textureCompression = TextureImporterCompression.Compressed;
        importer.SaveAndReimport();
    }

    static void CreateOrUpdateDecalMaterial(string path, Texture2D albedo, Texture2D normal)
    {
        Material material = LoadOrCreateMaterial(path, DecalShaderName);
        if (material == null) return;
        material.SetTexture("Base_Map", albedo);
        material.SetTexture("Normal_Map", normal);
        material.SetFloat("Normal_Blend", 0.9f);
        material.enableInstancing = true;
        EditorUtility.SetDirty(material);
    }

    /// <summary>Transparent (alpha-blended) URP Lit: lit like the ground, normal map for the hollow.</summary>
    static void CreateOrUpdateQuadMaterial(string path, Texture2D albedo, Texture2D normal)
    {
        Material material = LoadOrCreateMaterial(path, LitShaderName);
        if (material == null) return;
        material.SetTexture("_BaseMap", albedo);
        material.SetColor("_BaseColor", Color.white);
        material.SetTexture("_BumpMap", normal);
        material.SetFloat("_BumpScale", 1f);
        material.SetFloat("_Smoothness", 0.15f);
        material.SetFloat("_Metallic", 0f);
        material.SetFloat("_Surface", 1f);       // Transparent
        material.SetFloat("_Blend", 0f);         // Alpha
        // Straight alpha for the lighting too: with "preserve specular" on, URP adds the ambient glossy colour
        // (_GlossyEnvironmentColor, even with reflections off) over the whole quad -> a pale square around the print.
        material.SetFloat("_BlendModePreserveSpecular", 0f);
        material.SetFloat("_Cull", 2f);          // Back (negative-scale mirroring flips it correctly)
        material.SetFloat("_ReceiveShadows", 1f);
        material.SetFloat("_EnvironmentReflections", 0f);
        material.SetFloat("_SpecularHighlights", 0f);
        BaseShaderGUI.SetupMaterialBlendMode(material);
        BaseShaderGUI.SetMaterialKeywords(material, null, null);
        material.enableInstancing = true;
        EditorUtility.SetDirty(material);
    }

    static Material LoadOrCreateMaterial(string path, string shaderName)
    {
        Shader shader = Shader.Find(shaderName);
        if (shader == null)
        {
            Debug.LogError($"[Creature] Shader '{shaderName}' not found (URP missing?) — material {path} not created.");
            return null;
        }

        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, path);
        }
        material.shader = shader;
        return material;
    }

    // --------------------------------------------------------------- helpers

    delegate float ShapeFunc(Vector2 p, out float clawDepth);

    static float Ellipse(Vector2 p, Vector2 center, Vector2 radii)
    {
        Vector2 q = new Vector2((p.x - center.x) / radii.x, (p.y - center.y) / radii.y);
        return (q.magnitude - 1f) * Mathf.Min(radii.x, radii.y);
    }

    /// <summary>Rotates <paramref name="v"/> so that <paramref name="axis"/> maps onto +Y.</summary>
    static Vector2 Rotate(Vector2 v, Vector2 axis)
    {
        return new Vector2(v.x * axis.y - v.y * axis.x, v.x * axis.x + v.y * axis.y);
    }

    static float SegmentParam(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        return Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
    }

    static float SmoothMin(float a, float b, float k)
    {
        float h = Mathf.Clamp01(0.5f + 0.5f * (b - a) / k);
        return Mathf.Lerp(b, a, h) - k * h * (1f - h);
    }

    static float Smooth01(float x) => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(x));

    static float Sqr(float x) => x * x;
}
