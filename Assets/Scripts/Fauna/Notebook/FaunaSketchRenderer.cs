using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Draws a creature as a field-journal sketch (ink, hatching, watercolour wash)
/// into a small transparent texture.
///
/// No scene camera: the creature's meshes (skinned ones baked in their current
/// pose) are drawn with an override material into an offscreen G-buffer, with
/// a fixed 3/4 profile orthographic view and a fixed artistic light. The result
/// is therefore independent of the time of day, fog, terrain or other
/// creatures. Used at runtime (observation) and by the editor baker (fallback
/// sketches per species).
/// </summary>
public static class FaunaSketchRenderer
{
    public const int Width = 640;
    public const int Height = 480;

    const string GBufferShaderName = "Hidden/Claudius/FaunaSketchGBuffer";
    const string CompositeShaderName = "Hidden/Claudius/FaunaSketchComposite";
    const string MaterialsResourcePath = "Fauna/Materials/";

    /// <summary>Camera azimuth from the creature's right flank towards its head (degrees).</summary>
    const float ProfileYaw = 28f;
    /// <summary>Camera elevation above the horizon (degrees).</summary>
    const float ProfilePitch = 12f;
    /// <summary>Empty margin around the creature, as a fraction of its size.</summary>
    const float FrameMargin = 0.03f;

    static Material gbufferMaterial;
    static Material compositeMaterial;

    static readonly int SketchM = Shader.PropertyToID("_SketchM");
    static readonly int SketchV = Shader.PropertyToID("_SketchV");
    static readonly int SketchP = Shader.PropertyToID("_SketchP");
    static readonly int SketchNear = Shader.PropertyToID("_SketchNear");
    static readonly int SketchFar = Shader.PropertyToID("_SketchFar");
    static readonly int BaseMap = Shader.PropertyToID("_BaseMap");
    static readonly int BaseMapSt = Shader.PropertyToID("_BaseMap_ST");
    static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
    static readonly int GTex = Shader.PropertyToID("_GTex");
    static readonly int ATex = Shader.PropertyToID("_ATex");
    static readonly int SketchTexel = Shader.PropertyToID("_SketchTexel");
    static readonly int SketchLight = Shader.PropertyToID("_SketchLight");
    static readonly int SketchSeed = Shader.PropertyToID("_SketchSeed");
    static readonly int SketchFlipY = Shader.PropertyToID("_SketchFlipY");

    /// <summary>One mesh to draw: baked meshes are owned (destroyed after use).</summary>
    struct DrawItem
    {
        public Mesh Mesh;
        public bool OwnsMesh;
        public Matrix4x4 LocalToWorld;
        public Material[] Materials;
    }

    /// <summary>
    /// Sketch of <paramref name="creatureRoot"/> in its current pose, or null
    /// if nothing could be drawn. The caller owns the returned texture.
    /// </summary>
    public static Texture2D Capture(GameObject creatureRoot, int seed)
    {
        if (creatureRoot == null || !EnsureMaterials()) return null;

        List<DrawItem> items = CollectDrawItems(creatureRoot);
        try
        {
            if (items.Count == 0) return null;
            return Render(creatureRoot.transform, items, seed);
        }
        finally
        {
            ReleaseDrawItems(items);
        }
    }

    /// <summary>
    /// Height and length (m) of the creature in its own frame (current pose),
    /// from the same meshes as the sketch. False if it has no mesh.
    /// </summary>
    public static bool Measure(GameObject creatureRoot, out float heightM, out float lengthM)
    {
        heightM = lengthM = 0f;
        if (creatureRoot == null) return false;
        List<DrawItem> items = CollectDrawItems(creatureRoot);
        try
        {
            if (items.Count == 0) return false;
            Transform root = creatureRoot.transform;
            Matrix4x4 worldToRoot = Matrix4x4.TRS(root.position, root.rotation, Vector3.one).inverse;
            Bounds local = BoundsIn(items, worldToRoot);
            heightM = local.size.y;
            lengthM = Mathf.Max(local.size.x, local.size.z);
            return true;
        }
        finally
        {
            ReleaseDrawItems(items);
        }
    }

    // ===== Setup =====

    static bool EnsureMaterials()
    {
        if (gbufferMaterial == null) gbufferMaterial = LoadMaterial("FaunaSketchGBuffer", GBufferShaderName);
        if (compositeMaterial == null) compositeMaterial = LoadMaterial("FaunaSketchComposite", CompositeShaderName);
        return gbufferMaterial != null && compositeMaterial != null;
    }

    /// <summary>
    /// Materials live in Resources so that the hidden shaders are in the build;
    /// Shader.Find is only a fallback (editor).
    /// </summary>
    static Material LoadMaterial(string resourceName, string shaderName)
    {
        Material asset = Resources.Load<Material>(MaterialsResourcePath + resourceName);
        if (asset != null) return asset;
        Shader shader = Shader.Find(shaderName);
        if (shader == null)
        {
            Debug.LogWarning($"[FaunaNotebook] Shader introuvable : {shaderName}");
            return null;
        }
        return new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
    }

    static List<DrawItem> CollectDrawItems(GameObject root)
    {
        var items = new List<DrawItem>();
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(false))
        {
            if (!r.enabled) continue;
            var skinned = r as SkinnedMeshRenderer;
            if (skinned != null)
            {
                if (skinned.sharedMesh == null) continue;
                var baked = new Mesh { hideFlags = HideFlags.HideAndDontSave };
                skinned.BakeMesh(baked, true);
                Transform t = skinned.transform;
                items.Add(new DrawItem
                {
                    Mesh = baked,
                    OwnsMesh = true,
                    LocalToWorld = Matrix4x4.TRS(t.position, t.rotation, Vector3.one),
                    Materials = skinned.sharedMaterials
                });
                continue;
            }
            if (r is MeshRenderer)
            {
                MeshFilter filter = r.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
                items.Add(new DrawItem
                {
                    Mesh = filter.sharedMesh,
                    OwnsMesh = false,
                    LocalToWorld = r.transform.localToWorldMatrix,
                    Materials = r.sharedMaterials
                });
            }
        }
        return items;
    }

    static void ReleaseDrawItems(List<DrawItem> items)
    {
        foreach (DrawItem item in items)
        {
            if (!item.OwnsMesh || item.Mesh == null) continue;
            if (Application.isPlaying) Object.Destroy(item.Mesh);
            else Object.DestroyImmediate(item.Mesh);
        }
        items.Clear();
    }

    /// <summary>Bounds of all draw items, expressed through <paramref name="toSpace"/>.</summary>
    static Bounds BoundsIn(List<DrawItem> items, Matrix4x4 toSpace)
    {
        bool any = false;
        var result = new Bounds();
        foreach (DrawItem item in items)
        {
            Bounds b = item.Mesh.bounds;
            Matrix4x4 m = toSpace * item.LocalToWorld;
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3(
                    (i & 1) == 0 ? b.min.x : b.max.x,
                    (i & 2) == 0 ? b.min.y : b.max.y,
                    (i & 4) == 0 ? b.min.z : b.max.z);
                Vector3 p = m.MultiplyPoint3x4(corner);
                if (!any) { result = new Bounds(p, Vector3.zero); any = true; }
                else result.Encapsulate(p);
            }
        }
        return result;
    }

    // ===== Rendering =====

    static Texture2D Render(Transform root, List<DrawItem> items, int seed)
    {
        // View: 3/4 profile from the right flank, slightly above.
        Bounds worldBounds = BoundsIn(items, Matrix4x4.identity);
        Vector3 flank = Quaternion.AngleAxis(-ProfileYaw, Vector3.up) * Flat(root.right);
        Vector3 toCamera = (flank + Vector3.up * Mathf.Tan(ProfilePitch * Mathf.Deg2Rad)).normalized;
        float distance = worldBounds.extents.magnitude * 3f + 1f;
        Vector3 cameraPos = worldBounds.center + toCamera * distance;
        Quaternion cameraRot = Quaternion.LookRotation(-toCamera, Vector3.up);
        Matrix4x4 view = Matrix4x4.TRS(cameraPos, cameraRot, new Vector3(1f, 1f, -1f)).inverse;

        // Tight orthographic frame around the projected meshes.
        Bounds viewBounds = BoundsIn(items, view);
        float aspect = (float)Width / Height;
        float w = viewBounds.size.x * (1f + FrameMargin * 2f);
        float h = viewBounds.size.y * (1f + FrameMargin * 2f);
        if (w / h > aspect) h = w / aspect; else w = h * aspect;
        Vector2 c = new Vector2(viewBounds.center.x, viewBounds.center.y);
        float near = Mathf.Max(0.01f, -viewBounds.max.z - 0.5f);
        float far = -viewBounds.min.z + 0.5f;
        Matrix4x4 projection = Matrix4x4.Ortho(c.x - w * 0.5f, c.x + w * 0.5f, c.y - h * 0.5f, c.y + h * 0.5f, near, far);
        Matrix4x4 gpuProjection = GL.GetGPUProjectionMatrix(projection, true);

        var gbuffer = RenderTexture.GetTemporary(Width, Height, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        var albedo = RenderTexture.GetTemporary(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        var output = RenderTexture.GetTemporary(Width, Height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        var cmd = new CommandBuffer { name = "FaunaSketch" };
        var block = new MaterialPropertyBlock();
        try
        {
            cmd.SetGlobalMatrix(SketchV, view);
            cmd.SetGlobalMatrix(SketchP, gpuProjection);
            cmd.SetGlobalFloat(SketchNear, near);
            cmd.SetGlobalFloat(SketchFar, far);

            cmd.SetRenderTarget(gbuffer);
            cmd.ClearRenderTarget(true, true, new Color(0.5f, 0.5f, 1f, 0f));
            DrawAll(cmd, items, block, 0);

            cmd.SetRenderTarget(albedo);
            cmd.ClearRenderTarget(true, true, Color.clear);
            DrawAll(cmd, items, block, 1);

            // Fixed light from the upper left, slightly towards the viewer (view space).
            Vector3 light = new Vector3(-0.45f, 0.65f, 0.6f).normalized;
            compositeMaterial.SetTexture(GTex, gbuffer);
            compositeMaterial.SetTexture(ATex, albedo);
            compositeMaterial.SetVector(SketchTexel, new Vector4(1f / Width, 1f / Height, Width, Height));
            compositeMaterial.SetVector(SketchLight, light);
            compositeMaterial.SetFloat(SketchSeed, (seed & 0xFFFF) * 0.0137f);
            compositeMaterial.SetFloat(SketchFlipY, SystemInfo.graphicsUVStartsAtTop ? 1f : 0f);
            cmd.SetRenderTarget(output);
            cmd.ClearRenderTarget(false, true, Color.clear);
            cmd.DrawProcedural(Matrix4x4.identity, compositeMaterial, 0, MeshTopology.Triangles, 3);

            Graphics.ExecuteCommandBuffer(cmd);

            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = output;
            var result = new Texture2D(Width, Height, TextureFormat.RGBA32, false, false)
            {
                name = "FaunaSketch_" + root.name,
                wrapMode = TextureWrapMode.Clamp
            };
            result.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
            result.Apply(false, false);
            RenderTexture.active = previous;
            return result;
        }
        finally
        {
            cmd.Release();
            RenderTexture.ReleaseTemporary(gbuffer);
            RenderTexture.ReleaseTemporary(albedo);
            RenderTexture.ReleaseTemporary(output);
        }
    }

    static void DrawAll(CommandBuffer cmd, List<DrawItem> items, MaterialPropertyBlock block, int pass)
    {
        foreach (DrawItem item in items)
        {
            int subMeshes = item.Mesh.subMeshCount;
            for (int sub = 0; sub < subMeshes; sub++)
            {
                Material source = item.Materials != null && item.Materials.Length > 0
                    ? item.Materials[Mathf.Min(sub, item.Materials.Length - 1)]
                    : null;
                block.Clear();
                block.SetMatrix(SketchM, item.LocalToWorld);
                SetAlbedo(block, source);
                cmd.DrawMesh(item.Mesh, Matrix4x4.identity, gbufferMaterial, sub, pass, block);
            }
        }
    }

    /// <summary>Base map and colour of the creature's own material (URP Lit or legacy names).</summary>
    static void SetAlbedo(MaterialPropertyBlock block, Material source)
    {
        Texture map = null;
        Vector4 st = new Vector4(1f, 1f, 0f, 0f);
        Color color = Color.white;
        if (source != null)
        {
            if (source.HasProperty(BaseMap)) { map = source.GetTexture(BaseMap); st = source.GetVector(BaseMapSt); }
            else if (source.HasProperty("_MainTex")) { map = source.GetTexture("_MainTex"); st = source.GetVector("_MainTex_ST"); }
            if (source.HasProperty(BaseColor)) color = source.GetColor(BaseColor);
            else if (source.HasProperty("_Color")) color = source.GetColor("_Color");
        }
        block.SetTexture(BaseMap, map != null ? map : Texture2D.whiteTexture);
        block.SetVector(BaseMapSt, st);
        block.SetColor(BaseColor, color);
    }

    static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.right;
    }
}
