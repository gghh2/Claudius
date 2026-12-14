using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

/// <summary>
/// Terrain blending for props (shader Claudius/LitTerrainBlend, see TerrainBlend.hlsl).
///
/// Keeps, around a focus point (the camera), a top-down capture of the terrains:
///   - _TerrainBlendControl       weights of the 4 "palette" layers (the 4 terrain layers
///                                that weigh most around the focus), ARGB32
///   - _TerrainBlendNormalHeight  terrain normal (xyz) and world height (w), ARGBFloat
/// and publishes the palette layers (textures, tiling, hex-tiling settings) as shader
/// globals. Props using the blend shader fade to the terrain material near the ground.
///
/// The capture is a GPU bake (one quad per terrain, Hidden/Claudius/TerrainBlendBake) from
/// the terrains' own heightmaps and control maps — no camera, no extra render of the
/// terrain. It is redone only when the focus moves more than <see cref="RecaptureDistance"/>
/// or after <see cref="MarkDirty"/>; its origin snaps to the texel grid so the texels keep
/// the same world positions from one capture to the next (no swimming).
///
/// Driven by TerrainBlendCapture in play mode and by the editor (TerrainBlendEditorDriver)
/// in edit mode. Without a capture the shader renders exactly as URP Lit.
/// </summary>
public static class TerrainBlendSystem
{
    /// <summary>Captured square, in metres (centred on the focus).</summary>
    public static float CaptureSize = 256f;
    /// <summary>Capture resolution in texels (0.5 m / texel with the defaults).</summary>
    public static int Resolution = 512;
    /// <summary>The capture is redone when the focus has moved this far (metres).</summary>
    public static float RecaptureDistance = 16f;
    /// <summary>Width of the fade at the capture border, in capture units (0.1 = 10 %).</summary>
    public static float EdgeFade = 0.12f;
    /// <summary>Radius around the focus used to pick the 4 palette layers (metres).</summary>
    public static float PaletteRadius = 64f;

    const float TerrainMaxHeight = 32766f / 65535f; // Unity's kMaxHeight (heightmap packing)
    const int PaletteSize = 4;

    static readonly int ControlId = Shader.PropertyToID("_TerrainBlendControl");
    static readonly int NormalHeightId = Shader.PropertyToID("_TerrainBlendNormalHeight");
    static readonly int BoundsId = Shader.PropertyToID("_TerrainBlendBounds");
    static readonly int StateId = Shader.PropertyToID("_TerrainBlendState");
    static readonly int LayerStId = Shader.PropertyToID("_TerrainBlendLayerST");
    static readonly int LayerTintId = Shader.PropertyToID("_TerrainBlendLayerTint");
    static readonly int LayerSurfaceId = Shader.PropertyToID("_TerrainBlendLayerSurface");
    static readonly int Hex0Id = Shader.PropertyToID("_TerrainBlendHex0");
    static readonly int Hex1Id = Shader.PropertyToID("_TerrainBlendHex1");
    static readonly int[] SplatIds =
    {
        Shader.PropertyToID("_TerrainBlendSplat0"), Shader.PropertyToID("_TerrainBlendSplat1"),
        Shader.PropertyToID("_TerrainBlendSplat2"), Shader.PropertyToID("_TerrainBlendSplat3"),
    };
    static readonly int[] NormalIds =
    {
        Shader.PropertyToID("_TerrainBlendNormal0"), Shader.PropertyToID("_TerrainBlendNormal1"),
        Shader.PropertyToID("_TerrainBlendNormal2"), Shader.PropertyToID("_TerrainBlendNormal3"),
    };

    // Bake shader inputs
    static readonly int HeightmapId = Shader.PropertyToID("_Heightmap");
    static readonly int Control0Id = Shader.PropertyToID("_Control0");
    static readonly int Control1Id = Shader.PropertyToID("_Control1");
    static readonly int HasControl1Id = Shader.PropertyToID("_HasControl1");
    static readonly int TerrainRectId = Shader.PropertyToID("_TerrainRect");
    static readonly int TerrainHeightId = Shader.PropertyToID("_TerrainHeight");
    static readonly int ControlResId = Shader.PropertyToID("_ControlRes");
    static readonly int CaptureBoundsId = Shader.PropertyToID("_CaptureBounds");
    static readonly int Remap0Id = Shader.PropertyToID("_Remap0");
    static readonly int Remap1Id = Shader.PropertyToID("_Remap1");

    static RenderTexture s_Control;
    static RenderTexture s_NormalHeight;
    static Material s_BakeMaterial;
    static Mesh s_Quad;
    static CommandBuffer s_Cmd;
    static readonly List<MaterialPropertyBlock> s_Blocks = new List<MaterialPropertyBlock>();
    static readonly Dictionary<TerrainLayer, float> s_LayerWeights = new Dictionary<TerrainLayer, float>();
    static readonly List<KeyValuePair<TerrainLayer, float>> s_SortedLayers = new List<KeyValuePair<TerrainLayer, float>>();
    static readonly TerrainLayer[] s_Palette = new TerrainLayer[PaletteSize];
    static readonly Vector4[] s_LayerSt = new Vector4[PaletteSize];
    static readonly Vector4[] s_LayerTint = new Vector4[PaletteSize];
    static readonly Vector4[] s_LayerSurface = new Vector4[PaletteSize];

    static Vector2 s_LastFocus;
    static bool s_HasCapture;
    static bool s_Dirty = true;
    static bool s_Enabled = true;

    /// <summary>False: no blend at all (the shader renders as URP Lit).</summary>
    public static bool Enabled
    {
        get => s_Enabled;
        set
        {
            if (s_Enabled == value) return;
            s_Enabled = value;
            if (!value) Disable();
            s_Dirty = true;
        }
    }

    public static bool HasCapture => s_HasCapture;

    /// <summary>Forces a new capture at the next <see cref="Tick"/> (terrain edited...).</summary>
    public static void MarkDirty() => s_Dirty = true;

    /// <summary>Recaptures if the focus moved past the threshold or the capture is stale.</summary>
    public static void Tick(Vector3 focus)
    {
        if (!s_Enabled) return;
        Vector2 focusXZ = new Vector2(focus.x, focus.z);
        if (!s_Dirty && s_HasCapture && (focusXZ - s_LastFocus).sqrMagnitude < RecaptureDistance * RecaptureDistance)
            return;
        Capture(focus);
    }

    /// <summary>Captures the terrains around focus now.</summary>
    public static void Capture(Vector3 focus)
    {
        s_Dirty = false;
        s_LastFocus = new Vector2(focus.x, focus.z);

        Terrain[] terrains = Terrain.activeTerrains;
        if (terrains == null || terrains.Length == 0 || !EnsureResources())
        {
            Disable();
            return;
        }

        // Capture square snapped to the texel grid.
        float texel = CaptureSize / Resolution;
        Vector2 min = new Vector2(Mathf.Floor((focus.x - CaptureSize * 0.5f) / texel) * texel,
                                  Mathf.Floor((focus.z - CaptureSize * 0.5f) / texel) * texel);
        Rect captureRect = new Rect(min, new Vector2(CaptureSize, CaptureSize));

        PickPalette(terrains, new Vector2(focus.x, focus.z));
        PublishPalette(terrains);

        Vector4 captureBounds = new Vector4(min.x, min.y, 1f / CaptureSize, 1f / CaptureSize);

        s_Cmd.Clear();
        s_Cmd.SetRenderTarget(new RenderTargetIdentifier[] { s_Control, s_NormalHeight }, s_Control.depthBuffer);
        // Outside any terrain: "infinitely" low ground, so nothing blends there.
        s_Cmd.ClearRenderTarget(false, true, new Color(0f, 1f, 0f, -100000f));

        int drawn = 0;
        foreach (Terrain terrain in terrains)
        {
            TerrainData data = terrain != null ? terrain.terrainData : null;
            if (data == null || data.heightmapTexture == null) continue;

            Vector3 pos = terrain.transform.position;
            Rect terrainRect = new Rect(pos.x, pos.z, data.size.x, data.size.z);
            if (!terrainRect.Overlaps(captureRect)) continue;

            while (s_Blocks.Count <= drawn) s_Blocks.Add(new MaterialPropertyBlock());
            MaterialPropertyBlock block = s_Blocks[drawn];
            block.Clear();

            int controlCount = data.alphamapTextureCount;
            Texture control0 = controlCount > 0 ? data.GetAlphamapTexture(0) : Texture2D.blackTexture;
            Texture control1 = controlCount > 1 ? data.GetAlphamapTexture(1) : Texture2D.blackTexture;
            BuildRemap(data, out Matrix4x4 remap0, out Matrix4x4 remap1);

            block.SetTexture(HeightmapId, data.heightmapTexture);
            block.SetTexture(Control0Id, control0);
            block.SetTexture(Control1Id, control1);
            block.SetFloat(HasControl1Id, controlCount > 1 ? 1f : 0f);
            block.SetVector(TerrainRectId, new Vector4(pos.x, pos.z, data.size.x, data.size.z));
            block.SetVector(TerrainHeightId, new Vector4(pos.y, data.size.y / TerrainMaxHeight, data.heightmapResolution, 0f));
            block.SetVector(ControlResId, new Vector4(data.alphamapResolution, 0f, 0f, 0f));
            block.SetVector(CaptureBoundsId, captureBounds);
            block.SetMatrix(Remap0Id, remap0);
            block.SetMatrix(Remap1Id, remap1);

            s_Cmd.DrawMesh(s_Quad, Matrix4x4.identity, s_BakeMaterial, 0, 0, block);
            drawn++;
        }

        if (drawn == 0)
        {
            Disable();
            return;
        }

        Graphics.ExecuteCommandBuffer(s_Cmd);

        Shader.SetGlobalTexture(ControlId, s_Control);
        Shader.SetGlobalTexture(NormalHeightId, s_NormalHeight);
        Shader.SetGlobalVector(BoundsId, captureBounds);
        Shader.SetGlobalVector(StateId, new Vector4(1f, EdgeFade, HasAnyNormalMap() ? 1f : 0f, 0f));
        s_HasCapture = true;
    }

    /// <summary>Turns the blend off (globals) without freeing the textures.</summary>
    public static void Disable()
    {
        s_HasCapture = false;
        Shader.SetGlobalVector(StateId, Vector4.zero);
    }

    /// <summary>Frees the capture textures and the bake resources.</summary>
    public static void Release()
    {
        Disable();
        if (s_Control != null) { s_Control.Release(); DestroyObject(s_Control); s_Control = null; }
        if (s_NormalHeight != null) { s_NormalHeight.Release(); DestroyObject(s_NormalHeight); s_NormalHeight = null; }
        if (s_BakeMaterial != null) { DestroyObject(s_BakeMaterial); s_BakeMaterial = null; }
        if (s_Quad != null) { DestroyObject(s_Quad); s_Quad = null; }
        s_Cmd?.Release();
        s_Cmd = null;
        s_Dirty = true;
    }

    // ---------------------------------------------------------------------------------

    static bool EnsureResources()
    {
        if (s_BakeMaterial == null)
        {
            Shader shader = Resources.Load<Shader>("TerrainBlendBake");
            if (shader == null || !shader.isSupported)
            {
                Debug.LogWarning("[TerrainBlend] Bake shader 'Resources/TerrainBlendBake' missing or unsupported: terrain blend disabled.");
                s_Enabled = false;
                return false;
            }
            s_BakeMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        }

        if (s_Control == null || s_Control.width != Resolution || !s_Control.IsCreated())
        {
            if (s_Control != null) { s_Control.Release(); DestroyObject(s_Control); }
            if (s_NormalHeight != null) { s_NormalHeight.Release(); DestroyObject(s_NormalHeight); }
            s_Control = CreateTarget("TerrainBlendControl", GraphicsFormat.R8G8B8A8_UNorm);
            s_NormalHeight = CreateTarget("TerrainBlendNormalHeight", GraphicsFormat.R32G32B32A32_SFloat);
        }

        if (s_Quad == null)
        {
            s_Quad = new Mesh { name = "TerrainBlendQuad", hideFlags = HideFlags.HideAndDontSave };
            s_Quad.vertices = new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0), new Vector3(1, 1, 0) };
            s_Quad.triangles = new[] { 0, 2, 1, 1, 2, 3 };
            s_Quad.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
        }

        if (s_Cmd == null)
            s_Cmd = new CommandBuffer { name = "TerrainBlend Capture" };

        return true;
    }

    static RenderTexture CreateTarget(string name, GraphicsFormat format)
    {
        var desc = new RenderTextureDescriptor(Resolution, Resolution, format, 0)
        {
            useMipMap = false,
            autoGenerateMips = false,
            msaaSamples = 1,
        };
        var rt = new RenderTexture(desc)
        {
            name = name,
            hideFlags = HideFlags.HideAndDontSave,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };
        rt.Create();
        return rt;
    }

    // The 4 layers weighing most within PaletteRadius of the focus (all terrains together).
    static void PickPalette(Terrain[] terrains, Vector2 focus)
    {
        s_LayerWeights.Clear();
        Rect area = new Rect(focus - Vector2.one * PaletteRadius, Vector2.one * (PaletteRadius * 2f));

        foreach (Terrain terrain in terrains)
        {
            TerrainData data = terrain != null ? terrain.terrainData : null;
            if (data == null) continue;
            TerrainLayer[] layers = data.terrainLayers;
            if (layers == null || layers.Length == 0) continue;

            Vector3 pos = terrain.transform.position;
            int res = data.alphamapResolution;
            float scaleX = res / data.size.x;
            float scaleZ = res / data.size.z;
            int x0 = Mathf.Clamp(Mathf.FloorToInt((area.xMin - pos.x) * scaleX), 0, res);
            int x1 = Mathf.Clamp(Mathf.CeilToInt((area.xMax - pos.x) * scaleX), 0, res);
            int z0 = Mathf.Clamp(Mathf.FloorToInt((area.yMin - pos.z) * scaleZ), 0, res);
            int z1 = Mathf.Clamp(Mathf.CeilToInt((area.yMax - pos.z) * scaleZ), 0, res);
            if (x1 <= x0 || z1 <= z0) continue;

            float[,,] maps = data.GetAlphamaps(x0, z0, x1 - x0, z1 - z0);
            int h = maps.GetLength(0), w = maps.GetLength(1), n = Mathf.Min(maps.GetLength(2), layers.Length);
            for (int l = 0; l < n; l++)
            {
                if (layers[l] == null) continue;
                float sum = 0f;
                for (int z = 0; z < h; z++)
                    for (int x = 0; x < w; x++)
                        sum += maps[z, x, l];
                s_LayerWeights.TryGetValue(layers[l], out float previous);
                s_LayerWeights[layers[l]] = previous + sum;
            }
        }

        s_SortedLayers.Clear();
        s_SortedLayers.AddRange(s_LayerWeights);
        s_SortedLayers.Sort((a, b) => b.Value.CompareTo(a.Value));
        for (int i = 0; i < PaletteSize; i++)
            s_Palette[i] = i < s_SortedLayers.Count && s_SortedLayers[i].Value > 0f ? s_SortedLayers[i].Key : null;
    }

    static void PublishPalette(Terrain[] terrains)
    {
        for (int i = 0; i < PaletteSize; i++)
        {
            TerrainLayer layer = s_Palette[i];
            if (layer == null)
            {
                Shader.SetGlobalTexture(SplatIds[i], Texture2D.grayTexture);
                Shader.SetGlobalTexture(NormalIds[i], Texture2D.normalTexture);
                s_LayerSt[i] = new Vector4(1f, 1f, 0f, 0f);
                s_LayerTint[i] = new Vector4(1f, 1f, 1f, 1f);
                s_LayerSurface[i] = Vector4.zero;
                continue;
            }

            Vector2 tile = new Vector2(Mathf.Max(layer.tileSize.x, 1e-3f), Mathf.Max(layer.tileSize.y, 1e-3f));
            Shader.SetGlobalTexture(SplatIds[i], layer.diffuseTexture != null ? layer.diffuseTexture : Texture2D.grayTexture);
            Shader.SetGlobalTexture(NormalIds[i], layer.normalMapTexture != null ? layer.normalMapTexture : Texture2D.normalTexture);
            // Same world-continuous UVs as the terrain shader (TRANSFORM_SPLAT).
            s_LayerSt[i] = new Vector4(1f / tile.x, 1f / tile.y, layer.tileOffset.x / tile.x, layer.tileOffset.y / tile.y);
            Vector4 remap = layer.diffuseRemapMax;
            s_LayerTint[i] = new Vector4(remap.x, remap.y, remap.z, layer.normalScale);

            bool hasMask = layer.maskMapTexture != null;
            float smoothness = hasMask
                ? Mathf.Lerp(layer.maskMapRemapMin.w, layer.maskMapRemapMax.w, 0.5f)
                : layer.smoothness;
            float metallic = layer.metallic;
            bool alphaIsSmoothness = !hasMask && layer.diffuseTexture != null
                                     && GraphicsFormatUtility.HasAlphaChannel(layer.diffuseTexture.graphicsFormat);
            s_LayerSurface[i] = new Vector4(smoothness, metallic, alphaIsSmoothness ? 1f : 0f, 0f);
        }

        Shader.SetGlobalVectorArray(LayerStId, s_LayerSt);
        Shader.SetGlobalVectorArray(LayerTintId, s_LayerTint);
        Shader.SetGlobalVectorArray(LayerSurfaceId, s_LayerSurface);

        // Hex-tiling settings of the terrain material (Claudius/TerrainLitHexTiled).
        Material terrainMaterial = null;
        foreach (Terrain t in terrains)
            if (t != null && t.materialTemplate != null) { terrainMaterial = t.materialTemplate; break; }
        bool hex = terrainMaterial != null && terrainMaterial.HasProperty("_HexTiling") && terrainMaterial.GetFloat("_HexTiling") > 0.5f;
        if (hex)
        {
            Shader.SetGlobalVector(Hex0Id, new Vector4(1f, terrainMaterial.GetFloat("_HexSize"),
                terrainMaterial.GetFloat("_HexRotation"), terrainMaterial.GetFloat("_HexFalloffContrast")));
            Shader.SetGlobalVector(Hex1Id, new Vector4(terrainMaterial.GetFloat("_HexBlendExponent"),
                terrainMaterial.GetFloat("_HexBlendContrast"), 0f, 0f));
        }
        else
        {
            Shader.SetGlobalVector(Hex0Id, Vector4.zero);
            Shader.SetGlobalVector(Hex1Id, new Vector4(7f, 0.75f, 0f, 0f));
        }
    }

    static bool HasAnyNormalMap()
    {
        foreach (TerrainLayer layer in s_Palette)
            if (layer != null && layer.normalMapTexture != null) return true;
        return false;
    }

    // Terrain layer index l lives in control map l / 4, channel l % 4. Palette weights =
    // mul(remap0, control0) + mul(remap1, control1); layers outside the palette drop out
    // (the shader renormalises the 4 weights).
    static void BuildRemap(TerrainData data, out Matrix4x4 remap0, out Matrix4x4 remap1)
    {
        remap0 = Matrix4x4.zero;
        remap1 = Matrix4x4.zero;
        TerrainLayer[] layers = data.terrainLayers;
        for (int l = 0; l < layers.Length && l < 8; l++)
        {
            int p = System.Array.IndexOf(s_Palette, layers[l]);
            if (p < 0 || layers[l] == null) continue;
            if (l < 4) remap0[p, l] = 1f;
            else remap1[p, l - 4] = 1f;
        }
    }

    static void DestroyObject(Object o)
    {
        if (o == null) return;
        if (Application.isPlaying) Object.Destroy(o);
        else Object.DestroyImmediate(o);
    }
}
