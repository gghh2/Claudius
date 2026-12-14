using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>How footprints are drawn.</summary>
public enum FootprintRenderMode
{
    /// <summary>
    /// Alpha-blended quad laid on the ground (URP Lit, transparent). Works on
    /// every surface shader — the default, because URP terrain decals only
    /// affect the first 4 terrain layers (the add pass has no DBuffer).
    /// </summary>
    Quad,
    /// <summary>URP DecalProjector: hugs the relief, needs the Decal renderer feature and a DBuffer-aware shader.</summary>
    Decal
}

/// <summary>One pooled footprint visual (decal or quad).</summary>
public interface IFootprintVisual
{
    /// <summary>
    /// Shows the print. <paramref name="rotation"/>: forward goes into the ground,
    /// up points to the toes. <paramref name="size"/> is in metres.
    /// </summary>
    void Show(Material material, Vector3 groundPoint, Quaternion rotation, Vector2 size, float depth, bool mirror);
    /// <summary>1 = fully visible, 0 = gone.</summary>
    void SetFade(float fade);
    /// <summary>Distance culling: hidden prints are not drawn but stay allocated.</summary>
    void SetVisible(bool visible);
    void Hide();
    bool IsAlive { get; }
}

/// <summary>Footprint drawn by a URP DecalProjector (fade through fadeFactor, mirroring through UVs).</summary>
public sealed class DecalFootprintVisual : IFootprintVisual
{
    readonly DecalProjector projector;

    public DecalFootprintVisual(Transform parent)
    {
        var go = FootprintVisualUtil.CreateHiddenChild(parent, "Footprint (Decal)");
        projector = go.AddComponent<DecalProjector>();
        projector.scaleMode = DecalScaleMode.ScaleInvariant;
        projector.drawDistance = 150f;
        projector.fadeScale = 0.9f;
        projector.pivot = Vector3.zero; // box centred on the ground point
    }

    public bool IsAlive => projector != null;

    public void Show(Material material, Vector3 groundPoint, Quaternion rotation, Vector2 size, float depth, bool mirror)
    {
        projector.material = material;
        projector.size = new Vector3(size.x, size.y, depth);
        projector.uvScale = mirror ? new Vector2(-1f, 1f) : Vector2.one;
        projector.uvBias = mirror ? new Vector2(1f, 0f) : Vector2.zero;
        projector.fadeFactor = 1f;
        projector.enabled = true;
        projector.transform.SetPositionAndRotation(groundPoint, rotation);
        projector.gameObject.SetActive(true);
    }

    public void SetFade(float fade) { projector.fadeFactor = fade; }

    public void SetVisible(bool visible) { projector.enabled = visible; }

    public void Hide() { if (projector != null) projector.gameObject.SetActive(false); }
}

/// <summary>
/// Footprint drawn as a small quad lifted just above the ground. Fade through a
/// MaterialPropertyBlock (_BaseColor alpha: the material stays shared),
/// mirroring through a negative X scale.
/// </summary>
public sealed class QuadFootprintVisual : IFootprintVisual
{
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static Mesh sharedQuad;

    readonly MeshRenderer meshRenderer;
    readonly MaterialPropertyBlock block = new MaterialPropertyBlock();

    /// <summary>Lift above the ground (fraction of the print length), against z-fighting.</summary>
    const float LiftFraction = 0.04f;

    public QuadFootprintVisual(Transform parent)
    {
        var go = FootprintVisualUtil.CreateHiddenChild(parent, "Footprint (Quad)");
        go.AddComponent<MeshFilter>().sharedMesh = GetQuad();
        meshRenderer = go.AddComponent<MeshRenderer>();
        meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
        meshRenderer.receiveShadows = true;
        meshRenderer.lightProbeUsage = LightProbeUsage.Off;
        meshRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        meshRenderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
    }

    public bool IsAlive => meshRenderer != null;

    public void Show(Material material, Vector3 groundPoint, Quaternion rotation, Vector2 size, float depth, bool mirror)
    {
        meshRenderer.sharedMaterial = material;
        Transform t = meshRenderer.transform;
        Vector3 up = rotation * Vector3.back; // rotation's forward goes into the ground
        t.SetPositionAndRotation(groundPoint + up * (size.y * LiftFraction), rotation);
        t.localScale = new Vector3(mirror ? -size.x : size.x, size.y, 1f);
        meshRenderer.enabled = true;
        SetFade(1f);
        meshRenderer.gameObject.SetActive(true);
    }

    public void SetFade(float fade)
    {
        block.SetColor(BaseColorId, new Color(1f, 1f, 1f, fade));
        meshRenderer.SetPropertyBlock(block);
    }

    public void SetVisible(bool visible) { meshRenderer.enabled = visible; }

    public void Hide() { if (meshRenderer != null) meshRenderer.gameObject.SetActive(false); }

    /// <summary>World matrix of a print laid like <see cref="Show"/> does (also used to redraw it highlighted).</summary>
    public static Matrix4x4 LaidMatrix(Vector3 groundPoint, Quaternion rotation, Vector2 size, bool mirror)
    {
        Vector3 up = rotation * Vector3.back;
        return Matrix4x4.TRS(groundPoint + up * (size.y * LiftFraction), rotation, new Vector3(mirror ? -size.x : size.x, size.y, 1f));
    }

    /// <summary>The unit quad shared by every print.</summary>
    public static Mesh SharedQuad => GetQuad();

    /// <summary>Unit quad in the XY plane, facing -Z (= up, once laid with forward into the ground).</summary>
    static Mesh GetQuad()
    {
        if (sharedQuad != null) return sharedQuad;
        sharedQuad = new Mesh { name = "FootprintQuad", hideFlags = HideFlags.DontSave };
        sharedQuad.vertices = new[]
        {
            new Vector3(-0.5f, -0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f),
            new Vector3(0.5f, 0.5f, 0f), new Vector3(0.5f, -0.5f, 0f)
        };
        sharedQuad.uv = new[] { new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) };
        Vector3 n = Vector3.back;
        sharedQuad.normals = new[] { n, n, n, n };
        // Bitangent = cross(normal, tangent) * w must point to +V (+Y): w = -1.
        Vector4 tangent = new Vector4(1f, 0f, 0f, -1f);
        sharedQuad.tangents = new[] { tangent, tangent, tangent, tangent };
        sharedQuad.triangles = new[] { 0, 1, 2, 0, 2, 3 }; // clockwise seen from -Z
        sharedQuad.RecalculateBounds();
        return sharedQuad;
    }
}

static class FootprintVisualUtil
{
    public static GameObject CreateHiddenChild(Transform parent, string name)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.SetActive(false);
        return go;
    }
}
