// Claudius — copy of URP 17.3 Shaders/Terrain/TerrainLitPasses.hlsl.
// Changes from URP: the splat layers (albedo, normal, mask) are read once by
// SampleTerrainLayers, either hex-tiled (_HexTiling = 1, HexTiling.hlsl) or as URP does;
// SplatmapMix / NormalMapMix / ComputeMasks consume those reads. Splat UVs are
// world-continuous (TRANSFORM_SPLAT). On steep ground the layers are also read along world X
// and Z (triplanar, see "Cliff projection"), and the mixed albedo gets a large-scale variation
// and procedural strata (ApplyCliffColour). Everything else (lighting, GI, fog, GBuffer,
// shadow / depth passes, holes, instancing) is URP's code, unchanged.
#ifndef CLAUDIUS_TERRAIN_LIT_HEX_PASSES_INCLUDED
#define CLAUDIUS_TERRAIN_LIT_HEX_PASSES_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/GBufferOutput.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DBuffer.hlsl"
#include "HexTiling.hlsl"

struct Attributes
{
    float4 positionOS : POSITION;
    float3 normalOS : NORMAL;
    float2 texcoord : TEXCOORD0;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct Varyings
{
    float4 uvMainAndLM              : TEXCOORD0; // xy: control, zw: lightmap
    #ifndef TERRAIN_SPLAT_BASEPASS
        float4 uvSplat01                : TEXCOORD1; // xy: splat0, zw: splat1
        float4 uvSplat23                : TEXCOORD2; // xy: splat2, zw: splat3
    #endif

    #if defined(_NORMALMAP) && !defined(ENABLE_TERRAIN_PERPIXEL_NORMAL)
        half4 normal                    : TEXCOORD3;    // xyz: normal, w: viewDir.x
        half4 tangent                   : TEXCOORD4;    // xyz: tangent, w: viewDir.y
        half4 bitangent                 : TEXCOORD5;    // xyz: bitangent, w: viewDir.z
    #else
        half3 normal                    : TEXCOORD3;
        half3 vertexSH                  : TEXCOORD4; // SH
    #endif

    #ifdef _ADDITIONAL_LIGHTS_VERTEX
        half4 fogFactorAndVertexLight   : TEXCOORD6; // x: fogFactor, yzw: vertex light
    #else
        half  fogFactor                 : TEXCOORD6;
    #endif

    float3 positionWS               : TEXCOORD7;

    #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
        float4 shadowCoord              : TEXCOORD8;
    #endif

#if defined(DYNAMICLIGHTMAP_ON)
    float2 dynamicLightmapUV        : TEXCOORD9;
#endif

#ifdef USE_APV_PROBE_OCCLUSION
    float4 probeOcclusion           : TEXCOORD10;
#endif

    float4 clipPos                  : SV_POSITION;
    UNITY_VERTEX_OUTPUT_STEREO
};

void InitializeInputData(Varyings IN, half3 normalTS, out InputData inputData)
{
    inputData = (InputData)0;

    inputData.positionWS = IN.positionWS;
    inputData.positionCS = IN.clipPos;

    #if defined(_NORMALMAP) && !defined(ENABLE_TERRAIN_PERPIXEL_NORMAL)
        half3 viewDirWS = half3(IN.normal.w, IN.tangent.w, IN.bitangent.w);
        inputData.tangentToWorld = half3x3(-IN.tangent.xyz, IN.bitangent.xyz, IN.normal.xyz);
        inputData.normalWS = TransformTangentToWorld(normalTS, inputData.tangentToWorld);
        half3 SH = 0;
    #elif defined(ENABLE_TERRAIN_PERPIXEL_NORMAL)
        half3 viewDirWS = GetWorldSpaceNormalizeViewDir(IN.positionWS);
        float2 sampleCoords = (IN.uvMainAndLM.xy / _TerrainHeightmapRecipSize.zw + 0.5f) * _TerrainHeightmapRecipSize.xy;
        half3 normalWS = TransformObjectToWorldNormal(normalize(SAMPLE_TEXTURE2D(_TerrainNormalmapTexture, sampler_TerrainNormalmapTexture, sampleCoords).rgb * 2 - 1));
        half3 tangentWS = cross(GetObjectToWorldMatrix()._13_23_33, normalWS);
        inputData.normalWS = TransformTangentToWorld(normalTS, half3x3(-tangentWS, cross(normalWS, tangentWS), normalWS));
        half3 SH = IN.vertexSH;
    #else
        half3 viewDirWS = GetWorldSpaceNormalizeViewDir(IN.positionWS);
        inputData.normalWS = IN.normal;
        half3 SH = IN.vertexSH;
    #endif

    inputData.normalWS = NormalizeNormalPerPixel(inputData.normalWS);
    inputData.viewDirectionWS = viewDirWS;

    #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
        inputData.shadowCoord = IN.shadowCoord;
    #elif defined(MAIN_LIGHT_CALCULATE_SHADOWS)
        inputData.shadowCoord = TransformWorldToShadowCoord(inputData.positionWS);
    #else
        inputData.shadowCoord = float4(0, 0, 0, 0);
    #endif

    #ifdef _ADDITIONAL_LIGHTS_VERTEX
        inputData.fogCoord = InitializeInputDataFog(float4(IN.positionWS, 1.0), IN.fogFactorAndVertexLight.x);
        inputData.vertexLighting = IN.fogFactorAndVertexLight.yzw;
    #else
    inputData.fogCoord = InitializeInputDataFog(float4(IN.positionWS, 1.0), IN.fogFactor);
    #endif

    inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.clipPos);

    #if defined(DEBUG_DISPLAY)
    #if defined(DYNAMICLIGHTMAP_ON)
    inputData.dynamicLightmapUV = IN.dynamicLightmapUV;
    #endif
    #if defined(LIGHTMAP_ON)
    inputData.staticLightmapUV = IN.uvMainAndLM.zw;
    #else
    inputData.vertexSH = SH;
    #endif
    #if defined(USE_APV_PROBE_OCCLUSION)
    inputData.probeOcclusion = IN.probeOcclusion;
    #endif
    #endif
}

// Claudius: the terrain's geometric normal and the tangent frame InitializeInputData uses for
// the normal maps (its row 0 is -tangentWS), for the cliff projection.
void TerrainGeometricFrame(Varyings IN, out half3 normalWS, out half3 tangentWS, out half3 bitangentWS)
{
    #if defined(_NORMALMAP) && !defined(ENABLE_TERRAIN_PERPIXEL_NORMAL)
        normalWS = normalize(IN.normal.xyz);
        tangentWS = IN.tangent.xyz;
        bitangentWS = IN.bitangent.xyz;
    #elif defined(ENABLE_TERRAIN_PERPIXEL_NORMAL)
        float2 sampleCoords = (IN.uvMainAndLM.xy / _TerrainHeightmapRecipSize.zw + 0.5f) * _TerrainHeightmapRecipSize.xy;
        normalWS = TransformObjectToWorldNormal(normalize(SAMPLE_TEXTURE2D(_TerrainNormalmapTexture, sampler_TerrainNormalmapTexture, sampleCoords).rgb * 2 - 1));
        tangentWS = cross(GetObjectToWorldMatrix()._13_23_33, normalWS);
        bitangentWS = cross(normalWS, tangentWS);
    #else
        normalWS = normalize(IN.normal.xyz);
        tangentWS = normalize(cross(half3(0.0h, 0.0h, 1.0h), normalWS) + half3(1e-4h, 0.0h, 0.0h));
        bitangentWS = cross(normalWS, tangentWS);
    #endif
}

void InitializeBakedGIData(Varyings IN, inout InputData inputData)
{
    #if defined(_NORMALMAP) && !defined(ENABLE_TERRAIN_PERPIXEL_NORMAL)
    half3 SH = 0;
    #else
    half3 SH = IN.vertexSH;
    #endif

#if defined(_SCREEN_SPACE_IRRADIANCE)
    inputData.bakedGI = SAMPLE_GI(_ScreenSpaceIrradiance, inputData.positionCS.xy);
#elif defined(DYNAMICLIGHTMAP_ON)
    inputData.bakedGI = SAMPLE_GI(IN.uvMainAndLM.zw, IN.dynamicLightmapUV, SH, inputData.normalWS);
    inputData.shadowMask = SAMPLE_SHADOWMASK(IN.uvMainAndLM.zw);
#elif !defined(LIGHTMAP_ON) && (defined(PROBE_VOLUMES_L1) || defined(PROBE_VOLUMES_L2))
    inputData.bakedGI = SAMPLE_GI(SH,
        GetAbsolutePositionWS(inputData.positionWS),
        inputData.normalWS,
        inputData.viewDirectionWS,
        inputData.positionCS.xy,
        IN.probeOcclusion,
        inputData.shadowMask);
#else
    inputData.bakedGI = SAMPLE_GI(IN.uvMainAndLM.zw, SH, inputData.normalWS);
    inputData.shadowMask = SAMPLE_SHADOWMASK(IN.uvMainAndLM.zw);
#endif
}

#ifndef TERRAIN_SPLAT_BASEPASS

// ---------------------------------------------------------------------------------------
// Layer reads (Claudius)
// ---------------------------------------------------------------------------------------

// Below this splat weight a layer is not read at all in hex mode (8-bit control map: 1/255
// is the smallest non-zero weight).
#define HEX_LAYER_MIN_WEIGHT 0.001

struct TerrainLayerSamples
{
    half4 albedo[4];    // diffuse RGB + alpha (smoothness or density)
    half4 mask[4];      // raw mask map (0.5 when there is none, as URP)
    half3 normal[4];    // unpacked, scaled tangent-space normal
};

HexParams TerrainHexParams()
{
    HexParams p;
    p.size = max(_HexSize, 0.05);
    p.rotation = _HexRotation;
    p.falloffContrast = _HexFalloffContrast;
    p.exponent = max(_HexBlendExponent, 1.0);
    p.blendContrast = clamp(_HexBlendContrast, 0.01, 0.99);
    return p;
}

// One layer, hex-tiled. albedoWeighted = false (depth-normals pass): the albedo is not read
// and the blend skips the luminance bias.
void HexSampleLayer(TEXTURE2D_PARAM(albedoTex, albedoSampler), TEXTURE2D_PARAM(normalTex, normalSampler),
    TEXTURE2D_PARAM(maskTex, maskSampler), float2 uv, float2 dUVdx, float2 dUVdy, half normalScale,
    HexParams p, bool albedoWeighted, out half4 albedo, out half4 mask, out half3 normal)
{
    HexGrid g;
    HexGridBuild(uv, dUVdx, dUVdy, p, g);

    albedo = half4(0.0h, 0.0h, 0.0h, 0.0h);
    if (albedoWeighted)
        albedo = HexSampleAlbedo(TEXTURE2D_ARGS(albedoTex, albedoSampler), g, p);
    else
        HexFinalizeWeights(g, float3(1.0, 1.0, 1.0), p);

    mask = half4(0.5h, 0.5h, 0.5h, 0.5h);
    #ifdef _MASKMAP
        if (albedoWeighted)
            mask = HexSample(TEXTURE2D_ARGS(maskTex, maskSampler), g);
    #endif

    normal = half3(0.0h, 0.0h, 1.0h);
    #ifdef _NORMALMAP
        normal = HexSampleNormal(TEXTURE2D_ARGS(normalTex, normalSampler), g, normalScale);
    #endif
}

// URP's reads (explicit gradients so both modes share the uniform-flow derivatives).
void PlainSampleLayer(TEXTURE2D_PARAM(albedoTex, albedoSampler), TEXTURE2D_PARAM(normalTex, normalSampler),
    TEXTURE2D_PARAM(maskTex, maskSampler), float2 uv, float2 dUVdx, float2 dUVdy, half normalScale,
    out half4 albedo, out half4 mask, out half3 normal)
{
    albedo = SAMPLE_TEXTURE2D_GRAD(albedoTex, albedoSampler, uv, dUVdx, dUVdy);

    mask = half4(0.5h, 0.5h, 0.5h, 0.5h);
    #ifdef _MASKMAP
        mask = SAMPLE_TEXTURE2D_GRAD(maskTex, maskSampler, uv, dUVdx, dUVdy);
    #endif

    normal = half3(0.0h, 0.0h, 1.0h);
    #ifdef _NORMALMAP
        normal = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(normalTex, normalSampler, uv, dUVdx, dUVdy), normalScale);
    #endif
}

#define TERRAIN_LAYER_TEXTURES(i) TEXTURE2D_ARGS(_Splat##i, sampler_Splat0), TEXTURE2D_ARGS(_Normal##i, sampler_Normal0), TEXTURE2D_ARGS(_Mask##i, sampler_Mask0)

// One read of a layer at uv, hex-tiled or plain.
void SampleLayerAt(TEXTURE2D_PARAM(albedoTex, albedoSampler), TEXTURE2D_PARAM(normalTex, normalSampler),
    TEXTURE2D_PARAM(maskTex, maskSampler), float2 uv, float2 dUVdx, float2 dUVdy, half normalScale,
    HexParams p, bool hex, bool albedoWeighted, out half4 albedo, out half4 mask, out half3 normal)
{
    UNITY_BRANCH
    if (hex)
        HexSampleLayer(TEXTURE2D_ARGS(albedoTex, albedoSampler), TEXTURE2D_ARGS(normalTex, normalSampler),
            TEXTURE2D_ARGS(maskTex, maskSampler), uv, dUVdx, dUVdy, normalScale, p, albedoWeighted, albedo, mask, normal);
    else
        PlainSampleLayer(TEXTURE2D_ARGS(albedoTex, albedoSampler), TEXTURE2D_ARGS(normalTex, normalSampler),
            TEXTURE2D_ARGS(maskTex, maskSampler), uv, dUVdx, dUVdy, normalScale, albedo, mask, normal);
}

// ---------------------------------------------------------------------------------------
// Cliff projection (Claudius)
// ---------------------------------------------------------------------------------------
// The splat UVs are a top-down projection: on a 60 degree face a texel stretches to twice
// its length, and on a cliff to a streak. Where the ground is steep the layers are also read
// along world X (uv = zy) and Z (uv = xy), hex-tiled like the top read, and blended by the
// geometric normal (triplanar). Each projection whose weight is below CLIFF_SKIP_WEIGHT is
// not read at all: flat and gentle ground (most of the screen) keeps its single top read,
// a face aligned with X or Z pays one extra read, only corners pay two.
// Needs the instancing data for the terrain size: without it the top read stays alone.
#define CLIFF_SKIP_WEIGHT 0.03

struct CliffProjection
{
    float3 weight;          // x: read along X, y: top read (splat UVs), z: read along Z
    float3 positionWS;
    float3 dPdx;            // screen derivatives of positionWS (uniform flow)
    float3 dPdy;
    float3 axisSign;        // side of the face, to un-mirror the side reads
    half3 normalWS;         // geometric normal
    half3 tangentWS;        // frame of the normal maps, as in InitializeInputData (row 0 = -tangentWS)
    half3 bitangentWS;
    float metresToSplat;    // 1 / terrain size: splat UV per metre = _SplatN_ST.x * this
    float flute;            // rib profile (1 nose, 0 groove, 0.5 none), set by ApplyCliffFlutes
};

CliffProjection CliffProjectionNone()
{
    CliffProjection c = (CliffProjection)0;
    c.weight = float3(0.0, 1.0, 0.0);
    c.flute = 0.5;
    c.normalWS = half3(0.0h, 1.0h, 0.0h);
    return c;
}

CliffProjection BuildCliffProjection(float3 positionWS, half3 normalWS, half3 tangentWS, half3 bitangentWS)
{
    CliffProjection c = CliffProjectionNone();
    // Derivatives first, in uniform control flow.
    c.positionWS = positionWS;
    c.dPdx = ddx(positionWS);
    c.dPdy = ddy(positionWS);
    c.normalWS = normalWS;
    c.tangentWS = tangentWS;
    c.bitangentWS = bitangentWS;
#ifdef UNITY_INSTANCING_ENABLED
    if (_CliffProjection > 0.5)
    {
        float3 w = pow(abs((float3)normalWS), max(_CliffBlendSharpness, 1.0));
        w /= max(w.x + w.y + w.z, 1e-5);
        w *= step(CLIFF_SKIP_WEIGHT, w);
        c.weight = w / max(w.x + w.y + w.z, 1e-5);
        c.axisSign = step(0.0, (float3)normalWS) * 2.0 - 1.0;
        float2 terrainSize = _TerrainHeightmapScale.xz / _TerrainHeightmapRecipSize.zw;
        c.metresToSplat = 1.0 / terrainSize.x;
    }
#endif
    return c;
}

// A layer read through the cliff projection. splatScale = the layer's _SplatN_ST.x.
void CliffSampleLayer(TEXTURE2D_PARAM(albedoTex, albedoSampler), TEXTURE2D_PARAM(normalTex, normalSampler),
    TEXTURE2D_PARAM(maskTex, maskSampler), float2 uv, float2 dUVdx, float2 dUVdy, float splatScale, half normalScale,
    HexParams p, bool hex, bool albedoWeighted, CliffProjection c, out half4 albedo, out half4 mask, out half3 normal)
{
    half4 a, m;
    half3 n;
    albedo = half4(0.0h, 0.0h, 0.0h, 0.0h);
    mask = half4(0.0h, 0.0h, 0.0h, 0.0h);
    half3 topNormal = half3(0.0h, 0.0h, 1.0h);

    UNITY_BRANCH
    if (c.weight.y > 0.0)
    {
        SampleLayerAt(TEXTURE2D_ARGS(albedoTex, albedoSampler), TEXTURE2D_ARGS(normalTex, normalSampler),
            TEXTURE2D_ARGS(maskTex, maskSampler), uv, dUVdx, dUVdy, normalScale, p, hex, albedoWeighted, a, m, topNormal);
        albedo += a * (half)c.weight.y;
        mask += m * (half)c.weight.y;
    }

    normal = topNormal;
    UNITY_BRANCH
    if (c.weight.y < 1.0)
    {
        float s = splatScale * c.metresToSplat;
        half3 sideWS = half3(0.0h, 0.0h, 0.0h);

        // Side reads use Golus' triplanar normal blend ("whiteout"): uv.x and the normal's x
        // are mirrored on back faces so the texture is never seen inside out.
        UNITY_BRANCH
        if (c.weight.x > 0.0)
        {
            float2 k = float2(c.axisSign.x, 1.0) * s;
            SampleLayerAt(TEXTURE2D_ARGS(albedoTex, albedoSampler), TEXTURE2D_ARGS(normalTex, normalSampler),
                TEXTURE2D_ARGS(maskTex, maskSampler), c.positionWS.zy * k, c.dPdx.zy * k, c.dPdy.zy * k,
                normalScale, p, hex, albedoWeighted, a, m, n);
            albedo += a * (half)c.weight.x;
            mask += m * (half)c.weight.x;
            n.x *= (half)c.axisSign.x;
            n = half3(n.xy + c.normalWS.zy, abs(n.z) * c.normalWS.x);
            sideWS += n.zyx * (half)c.weight.x;
        }
        UNITY_BRANCH
        if (c.weight.z > 0.0)
        {
            float2 k = float2(-c.axisSign.z, 1.0) * s;
            SampleLayerAt(TEXTURE2D_ARGS(albedoTex, albedoSampler), TEXTURE2D_ARGS(normalTex, normalSampler),
                TEXTURE2D_ARGS(maskTex, maskSampler), c.positionWS.xy * k, c.dPdx.xy * k, c.dPdy.xy * k,
                normalScale, p, hex, albedoWeighted, a, m, n);
            albedo += a * (half)c.weight.z;
            mask += m * (half)c.weight.z;
            n.x *= (half)-c.axisSign.z;
            n = half3(n.xy + c.normalWS.xy, abs(n.z) * c.normalWS.z);
            sideWS += n.xyz * (half)c.weight.z;
        }

        // Side normals: world space -> the terrain's tangent frame, then blended with the top read.
        sideWS = SafeNormalize(sideWS);
        half3 sideTS = half3(dot(sideWS, -c.tangentWS), dot(sideWS, c.bitangentWS), dot(sideWS, c.normalWS));
        normal = topNormal * (half)c.weight.y + sideTS * (half)(c.weight.x + c.weight.z);
    }
}

// Reads the four layers of this pass. splatControl is the control map before any
// height / density blend (those only lower weights: a layer at 0 stays at 0).
void SampleTerrainLayers(float4 uvSplat01, float4 uvSplat23, half4 splatControl, bool albedoWeighted, CliffProjection cliff, out TerrainLayerSamples s)
{
    // Derivatives in uniform control flow, before any per-pixel branch.
    float4 dx01 = ddx(uvSplat01);
    float4 dy01 = ddy(uvSplat01);
    float4 dx23 = ddx(uvSplat23);
    float4 dy23 = ddy(uvSplat23);

    [unroll]
    for (int i = 0; i < 4; i++)
    {
        s.albedo[i] = half4(0.0h, 0.0h, 0.0h, 0.0h);
        s.mask[i] = half4(0.5h, 0.5h, 0.5h, 0.5h);
        s.normal[i] = half3(0.0h, 0.0h, 1.0h);
    }

    HexParams p = TerrainHexParams();
    bool hex = _HexTiling > 0.5;
    UNITY_BRANCH if (splatControl.r > HEX_LAYER_MIN_WEIGHT)
        CliffSampleLayer(TERRAIN_LAYER_TEXTURES(0), uvSplat01.xy, dx01.xy, dy01.xy, _Splat0_ST.x, _NormalScale0, p, hex, albedoWeighted, cliff, s.albedo[0], s.mask[0], s.normal[0]);
    UNITY_BRANCH if (splatControl.g > HEX_LAYER_MIN_WEIGHT)
        CliffSampleLayer(TERRAIN_LAYER_TEXTURES(1), uvSplat01.zw, dx01.zw, dy01.zw, _Splat1_ST.x, _NormalScale1, p, hex, albedoWeighted, cliff, s.albedo[1], s.mask[1], s.normal[1]);
    UNITY_BRANCH if (splatControl.b > HEX_LAYER_MIN_WEIGHT)
        CliffSampleLayer(TERRAIN_LAYER_TEXTURES(2), uvSplat23.xy, dx23.xy, dy23.xy, _Splat2_ST.x, _NormalScale2, p, hex, albedoWeighted, cliff, s.albedo[2], s.mask[2], s.normal[2]);
    UNITY_BRANCH if (splatControl.a > HEX_LAYER_MIN_WEIGHT)
        CliffSampleLayer(TERRAIN_LAYER_TEXTURES(3), uvSplat23.zw, dx23.zw, dy23.zw, _Splat3_ST.x, _NormalScale3, p, hex, albedoWeighted, cliff, s.albedo[3], s.mask[3], s.normal[3]);
}

// Top read only (depth-normals pass).
void SampleTerrainLayers(float4 uvSplat01, float4 uvSplat23, half4 splatControl, bool albedoWeighted, out TerrainLayerSamples s)
{
    SampleTerrainLayers(uvSplat01, uvSplat23, splatControl, albedoWeighted, CliffProjectionNone(), s);
}

// ---------------------------------------------------------------------------------------
// Cliff colour (Claudius): large-scale variation and strata
// ---------------------------------------------------------------------------------------
// A rock layer tiles every few metres: from a few hundred metres a mountain face is one flat
// grey. Two procedural terms, computed from the world position (no texture, no sampler):
// - cliff tint: steep ground is multiplied by _CliffTint (warm rock faces);
// - macro variation: a two-octave value noise (_MacroScale metres) shifts brightness and
//   warmth, gently on gentle ground, fully on steep ground;
// - strata: on steep ground only, horizontal bands of different tone (_CliffStrataHeight
//   metres, plus a band 3.7 times thicker that stays readable from afar), bent by a noise so
//   they wave and dip, with a thin dark ledge at the base of each band. The thin bands fade
//   out when they get smaller than about two pixels (no shimmer at distance).

float CliffHash1(float n)
{
    return (HexPcg(asuint((int)n) + 0x9E3779B9u) >> 8) * (1.0 / 16777216.0);
}

float CliffHash2(int2 p)
{
    return (HexPcg(asuint(p.x) + HexPcg(asuint(p.y) ^ 0x68E31DA4u)) >> 8) * (1.0 / 16777216.0);
}

float CliffValueNoise(float2 x)
{
    float2 i = floor(x);
    float2 f = x - i;
    float2 u = f * f * (3.0 - 2.0 * f);
    int2 c = int2(i);
    float a = CliffHash2(c);
    float b = CliffHash2(c + int2(1, 0));
    float d = CliffHash2(c + int2(0, 1));
    float e = CliffHash2(c + int2(1, 1));
    return lerp(lerp(a, b, u.x), lerp(d, e, u.x), u.y);
}

// Moss patches on steep walls: value noise thresholded on its own grid gives axis-aligned
// rectangles (the "camouflage checker"). Warp the domain with a slow noise, then sum three
// octaves on grids rotated by different angles so no edge follows an axis. q in coarse cells.
float CliffPatchNoise(float2 q)
{
    float2 w = float2(CliffValueNoise(q * 0.35 + 17.0), CliffValueNoise(q * 0.35 + 61.0)) - 0.5;
    q += w * 1.2;
    float2 q1 = float2(q.x * 0.799 - q.y * 0.602, q.x * 0.602 + q.y * 0.799);
    float2 q2 = float2(q.x * 0.602 + q.y * 0.799, q.y * 0.602 - q.x * 0.799) * 2.6 + 5.3;
    float2 q3 = float2(q.x * 0.326 - q.y * 0.946, q.x * 0.946 + q.y * 0.326) * 7.0 + 11.7;
    return CliffValueNoise(q1) * 0.55 + CliffValueNoise(q2) * 0.3 + CliffValueNoise(q3) * 0.15;
}

// Tone of the band at height y (in band units): mostly flat inside a band, quick change at
// the top; dark ledge just above each boundary. Returns (tone 0..1, ledge 0..1).
float2 CliffBand(float y)
{
    float id = floor(y);
    float f = y - id;
    float tone = lerp(CliffHash1(id), CliffHash1(id + 1.0), smoothstep(0.82, 1.0, f));
    float ledge = 1.0 - smoothstep(0.0, 0.12, f);
    return float2(tone, ledge);
}

// Ko'olau fluting: dense knife-edge ribs running down the fall line, as a detail normal
// (no geometry, no sampler). The ribs are the ridges of a 3D value noise stretched 10x along
// world Y, so they follow the fall line on any face orientation (a per-axis 1D profile drew
// rings on curved bowls). Two scales, each fading out once it is sub-pixel. Returns the rib
// profile (1 on the nose, 0 in the groove) for the moss, and the world gradient of the rib
// height in gradWS.
float CliffHash3(int3 c)
{
    return CliffHash2(int2(c.x * 73 + c.y * 9277, c.z - c.y * 131));
}

// Value noise in [0, 1] with its analytic gradient (per unit of x).
float CliffValueNoise3(float3 x, out float3 grad)
{
    float3 i = floor(x);
    float3 f = x - i;
    float3 u = f * f * (3.0 - 2.0 * f);
    float3 du = 6.0 * f * (1.0 - f);
    int3 c = int3(i);
    float a = CliffHash3(c);
    float b = CliffHash3(c + int3(1, 0, 0));
    float cc = CliffHash3(c + int3(0, 1, 0));
    float d = CliffHash3(c + int3(1, 1, 0));
    float e = CliffHash3(c + int3(0, 0, 1));
    float ff = CliffHash3(c + int3(1, 0, 1));
    float g = CliffHash3(c + int3(0, 1, 1));
    float h = CliffHash3(c + int3(1, 1, 1));
    float k1 = b - a, k2 = cc - a, k3 = e - a;
    float k4 = a - b - cc + d, k5 = a - cc - e + g, k6 = a - b - e + ff;
    float k7 = -a + b + cc - d + e - ff - g + h;
    grad = du * float3(k1 + k4 * u.y + k6 * u.z + k7 * u.y * u.z,
                       k2 + k5 * u.z + k4 * u.x + k7 * u.z * u.x,
                       k3 + k6 * u.x + k5 * u.y + k7 * u.x * u.y);
    return a + k1 * u.x + k2 * u.y + k3 * u.z + k4 * u.x * u.y + k5 * u.y * u.z + k6 * u.z * u.x + k7 * u.x * u.y * u.z;
}

// One scale of ribs: ridged noise (cusp on the nose). dh = gradient of the 0..1 profile (per m).
float CliffFluteScale(float3 p, float spacing, float seed, float pixel, out float3 dh)
{
    float3 inv = float3(1.0 / spacing, 1.0 / (spacing * 10.0), 1.0 / spacing);
    float3 g;
    float n = CliffValueNoise3(p * inv + seed, g);
    float fade = saturate(1.0 - pixel / (spacing * 0.35));
    float s = 2.0 * n - 1.0;
    dh = -sign(s) * 2.0 * g * inv * fade;
    return lerp(0.5, 1.0 - abs(s), fade);
}

float CliffFlutes(CliffProjection c, out float3 gradWS)
{
    float pixel = max(length(c.dPdx), length(c.dPdy));
    float spacing = max(_CliffFluteSpacing, 0.5);
    float3 d1, d2;
    float f1 = CliffFluteScale(c.positionWS, spacing, 11.3, pixel, d1);
    float f2 = CliffFluteScale(c.positionWS, spacing * 2.8, 47.9, pixel, d2);
    // Rib height ~0.25 x its spacing at each scale.
    gradWS = d1 * (0.25 * spacing) + d2 * (0.25 * spacing * 2.8);
    return f1 * 0.6 + f2 * 0.4;
}

void ApplyCliffFlutes(inout half3 normalTS, inout CliffProjection c)
{
    half3 n = c.normalWS;
    // Only on faces over ~50 degrees, full from ~62.
    half wall = saturate((0.64h - n.y) / 0.17h) * (half)_CliffFlutes;
    float3 grad;
    c.flute = CliffFlutes(c, grad);
    float3 surfGrad = grad - n * dot(n, grad);
    float3 delta = normalize(n - surfGrad * wall) - n;
    half3 deltaTS = half3(dot(delta, -c.tangentWS), dot(delta, c.bitangentWS), dot(delta, n));
    normalTS = normalize(normalTS + deltaTS);
}

// Ko'olau-style cover: steep faces are mostly green (moss, ferns, shrubs); bare rock shows
// only in vertical streaks that follow the fall line, and more of it the closer the face is
// to vertical. The streaks are a value noise stretched along world Y, read on the plane the
// face is seen from (zy for faces along X, xy for faces along Z), so they run down the face.
// A per-pass lerp of the normalised colour: base and add passes stay consistent.
half3 ApplyCliffMoss(half3 rock, CliffProjection c)
{
    half3 n = c.normalWS;
    // Moss from ~37 degrees (gentler ground keeps its own grass layers), full from ~57.
    half zone = saturate((0.80h - n.y) / 0.25h);
    // 0 at ~60 degrees, 1 at ~85: how much the face is a wall.
    half wall = saturate((0.5h - n.y) / 0.42h);

    float3 p = c.positionWS;
    float2 side = float2(n.x * n.x, n.z * n.z);
    side /= max(side.x + side.y, 1e-4);
    float sx = CliffValueNoise(float2(p.z / 2.5, p.y / 30.0)) * 0.65 + CliffValueNoise(float2(p.z / 1.0 + 31.7, p.y / 12.0)) * 0.35;
    float sz = CliffValueNoise(float2(p.x / 2.5 + 57.1, p.y / 30.0)) * 0.65 + CliffValueNoise(float2(p.x / 1.0 + 13.9, p.y / 12.0)) * 0.35;
    float streak = sx * side.x + sz * side.y;
    // Bare rock runs down the flute grooves (water runnels), moss holds on the rib noses.
    streak += (0.5 - c.flute) * 0.35;

    // Far away the narrow streaks are sub-pixel: widen the transition towards their mean.
    float pixel = max(length(c.dPdx), length(c.dPdy));
    float blur = saturate(pixel / 4.0) * 0.3 + 0.06;
    float threshold = lerp(0.78, 0.78 - 0.5 * _CliffRockStreaks, wall);
    // Some faces are barer than others.
    threshold += (CliffValueNoise(p.xz / 180.0 + 71.3) - 0.5) * 0.16;
    half bare = (half)smoothstep(threshold - blur, threshold + blur, streak);
    // Narrow runnels: only the groove side of each rib stays bare (fades to half far away).
    bare *= (half)smoothstep(0.7, 0.4, c.flute);

    half cover = zone * (half)_CliffMoss * (1.0h - bare);
    // Moss and basalt keep the rock's light / dark detail, but none of its (sandy) hue.
    half lum = dot(rock, half3(0.299h, 0.587h, 0.114h));
    half detail = saturate(lum * 2.5h);
    half tone = (half)(CliffValueNoise(p.xz / 35.0 + float2(p.y / 25.0, 9.1)) * 0.7 + CliffValueNoise(p.xz / 7.0 + 3.3) * 0.3);
    half3 moss = lerp(_CliffMossColor.rgb, _CliffMossColor2.rgb, tone) * lerp(0.6h, 1.35h, detail);
    // The exposed face is dark grey-brown basalt, not the layers' tan.
    half3 basalt = _CliffBasaltColor.rgb * lerp(0.55h, 1.5h, detail);
    half3 face = lerp(rock, basalt, zone * (half)_CliffBasalt);

    // Steep walls (from ~52 degrees, full at ~70: the heightmap has no truly sheer faces): dark wet basalt dominates, moss and ferns
    // only hold in patches (ledges, cracks), as on waterfall walls. Faded out with distance
    // (metres per pixel) so far ridges keep their green cover.
    half sheerRaw = saturate((0.62h - n.y) / 0.28h);
    half sheer = sheerRaw * (half)_CliffSheerRock * (half)saturate(1.0 - (pixel - 0.3) / 0.5);
    UNITY_BRANCH
    if (sheer > 0.0h)
    {
        // One patch noise per projection side; a side with almost no weight is skipped.
        float patch = 0.0;
        if (side.x > 0.02) patch += CliffPatchNoise(float2(p.z / 9.0 + 7.0, p.y / 6.0)) * side.x;
        if (side.y > 0.02) patch += CliffPatchNoise(float2(p.x / 9.0 + 3.0, p.y / 6.0)) * side.y;
        patch /= max(side.x * (side.x > 0.02) + side.y * (side.y > 0.02), 1e-4);
        // Plants hold on the flute ridges (vertical strips), broken up by the noise; grooves stay
        // bare. Less steep: about half moss; steepest: about a third.
        float patchField = c.flute * 0.45 + patch * 0.55;
        float patchThreshold = lerp(0.42, 0.60, (float)sheerRaw);
        float patchBlur = blur * 1.6;
        half patchCover = (half)smoothstep(patchThreshold - patchBlur, patchThreshold + patchBlur, patchField);
        cover = lerp(cover, patchCover * zone, sheer);
        half3 wet = _CliffWetRockColor.rgb * lerp(0.6h, 1.45h, detail);
        face = lerp(face, wet, sheer);
        // Plants on a wet wall are the bright fern green, not the dull moss of the slopes.
        moss = lerp(moss, _CliffMossColor2.rgb * lerp(0.85h, 1.3h, detail), sheer * 0.3h);
    }
    return lerp(face, moss, cover);
}

half3 ApplyCliffColour(half3 albedo, CliffProjection c)
{
    // 0 below about 28 degrees, 1 above about 55.
    half steep = saturate((0.88h - c.normalWS.y) / 0.31h);

    // Cliff faces lean warm (ochre / brown-grey) instead of the rock layer's neutral grey.
    albedo *= lerp(half3(1.0h, 1.0h, 1.0h), _CliffTint.rgb, steep);

    UNITY_BRANCH
    if (_MacroVariation > 0.0)
    {
        float2 q = c.positionWS.xz / max(_MacroScale, 1.0);
        float n = CliffValueNoise(q) * 0.65 + CliffValueNoise(q * 3.7 + 17.3) * 0.35;
        half3 tint = lerp(half3(0.88h, 0.92h, 1.0h), half3(1.1h, 1.03h, 0.9h), (half)n) * lerp(0.8h, 1.15h, (half)n);
        albedo *= lerp(half3(1.0h, 1.0h, 1.0h), tint, (half)_MacroVariation * lerp(0.35h, 1.0h, steep));
    }

    UNITY_BRANCH
    if (_CliffStrata > 0.0 && steep > 0.0)
    {
        float h = max(_CliffStrataHeight, 0.1);
        // Strongly warped (three scales), so bands dip, bend and never ring a mountain evenly.
        float warp = CliffValueNoise(c.positionWS.xz / 320.0) * 6.0
                   + CliffValueNoise(c.positionWS.xz / 90.0) * 1.6
                   + CliffValueNoise(c.positionWS.xz / 23.0) * 0.3;
        float y = c.positionWS.y / h + warp;
        // Band size on screen, from the uniform-flow derivatives: thin bands fade out below
        // ~2 px; far away the whole effect drops to a third (no contour lines on distant ranges).
        float pixelsPerBand = 1.0 / max(max(abs(c.dPdx.y), abs(c.dPdy.y)) / h, 1e-4);
        float fineFade = saturate(pixelsPerBand * 0.5 - 1.0);
        float nearFade = lerp(0.35, 1.0, saturate(pixelsPerBand * 3.7 / 12.0));

        float2 fine = CliffBand(y);
        float2 coarse = CliffBand(y / 3.7 + 11.0);
        // Bands also fade laterally: a noise decides where a layer stands out.
        float presence = smoothstep(0.25, 0.7, CliffValueNoise(c.positionWS.xz / 140.0 + floor(y / 3.7) * 3.1));
        float tone = lerp(0.5, lerp(coarse.x, lerp(coarse.x, fine.x, 0.5), fineFade), presence);
        float ledge = max(fine.y * fineFade, coarse.y * saturate(pixelsPerBand * 3.7 * 0.5 - 1.0)) * presence;
        half3 band = lerp(half3(0.8h, 0.78h, 0.76h), half3(1.1h, 1.06h, 0.98h), (half)tone) * (1.0h - 0.22h * (half)ledge);
        albedo *= lerp(half3(1.0h, 1.0h, 1.0h), band, (half)(_CliffStrata * nearFade) * steep);
    }

    UNITY_BRANCH
    if (_CliffMoss > 0.0 && steep > 0.0)
        albedo = ApplyCliffMoss(albedo, c);
    return albedo;
}

void NormalMapMix(TerrainLayerSamples s, inout half4 splatControl, inout half3 mixedNormal)
{
    #if defined(_NORMALMAP)
        half3 nrm = half(0.0);
        nrm += splatControl.r * s.normal[0];
        nrm += splatControl.g * s.normal[1];
        nrm += splatControl.b * s.normal[2];
        nrm += splatControl.a * s.normal[3];

        // avoid risk of NaN when normalizing.
        #if !HALF_IS_FLOAT
            nrm.z += half(0.01);
        #else
            nrm.z += 1e-5f;
        #endif

        mixedNormal = normalize(nrm.xyz);
    #endif
}

void SplatmapMix(TerrainLayerSamples s, inout half4 splatControl, out half weight, out half4 mixedDiffuse, out half4 defaultSmoothness, inout half3 mixedNormal)
{
    half4 diffAlbedo[4];

    diffAlbedo[0] = s.albedo[0];
    diffAlbedo[1] = s.albedo[1];
    diffAlbedo[2] = s.albedo[2];
    diffAlbedo[3] = s.albedo[3];

    // This might be a bit of a gamble -- the assumption here is that if the diffuseMap has no
    // alpha channel, then diffAlbedo[n].a = 1.0 (and _DiffuseHasAlphaN = 0.0)
    // Prior to coming in, _SmoothnessN is actually set to max(_DiffuseHasAlphaN, _SmoothnessN)
    // This means that if we have an alpha channel, _SmoothnessN is locked to 1.0 and
    // otherwise, the true slider value is passed down and diffAlbedo[n].a == 1.0.
    defaultSmoothness = half4(diffAlbedo[0].a, diffAlbedo[1].a, diffAlbedo[2].a, diffAlbedo[3].a);
    defaultSmoothness *= half4(_Smoothness0, _Smoothness1, _Smoothness2, _Smoothness3);

#ifndef _TERRAIN_BLEND_HEIGHT // density blending
    if(_NumLayersCount <= 4)
    {
        // 20.0 is the number of steps in inputAlphaMask (Density mask. We decided 20 empirically)
        half4 opacityAsDensity = saturate((half4(diffAlbedo[0].a, diffAlbedo[1].a, diffAlbedo[2].a, diffAlbedo[3].a) - (1 - splatControl)) * 20.0);
        opacityAsDensity += 0.001h * splatControl;      // if all weights are zero, default to what the blend mask says
        half4 useOpacityAsDensityParam = { _DiffuseRemapScale0.w, _DiffuseRemapScale1.w, _DiffuseRemapScale2.w, _DiffuseRemapScale3.w }; // 1 is off
        splatControl = lerp(opacityAsDensity, splatControl, useOpacityAsDensityParam);
    }
#endif

    // Now that splatControl has changed, we can compute the final weight and normalize
    weight = dot(splatControl, 1.0h);

#ifdef TERRAIN_SPLAT_ADDPASS
    clip(weight <= 0.005h ? -1.0h : 1.0h);
#endif

#ifndef _TERRAIN_BASEMAP_GEN
    // Normalize weights before lighting and restore weights in final modifier functions so that the overal
    // lighting result can be correctly weighted.
    splatControl /= (weight + HALF_MIN);
#endif

    mixedDiffuse = 0.0h;
    mixedDiffuse += diffAlbedo[0] * half4(_DiffuseRemapScale0.rgb * splatControl.rrr, 1.0h);
    mixedDiffuse += diffAlbedo[1] * half4(_DiffuseRemapScale1.rgb * splatControl.ggg, 1.0h);
    mixedDiffuse += diffAlbedo[2] * half4(_DiffuseRemapScale2.rgb * splatControl.bbb, 1.0h);
    mixedDiffuse += diffAlbedo[3] * half4(_DiffuseRemapScale3.rgb * splatControl.aaa, 1.0h);

    NormalMapMix(s, splatControl, mixedNormal);
}

#endif

#ifdef _TERRAIN_BLEND_HEIGHT
void HeightBasedSplatModify(inout half4 splatControl, in half4 masks[4])
{
    // heights are in mask blue channel, we multiply by the splat Control weights to get combined height
    half4 splatHeight = half4(masks[0].b, masks[1].b, masks[2].b, masks[3].b) * splatControl.rgba;
    half maxHeight = max(splatHeight.r, max(splatHeight.g, max(splatHeight.b, splatHeight.a)));

    // Ensure that the transition height is not zero.
    half transition = max(_HeightTransition, 1e-5);

    // This sets the highest splat to "transition", and everything else to a lower value relative to that, clamping to zero
    // Then we clamp this to zero and normalize everything
    half4 weightedHeights = splatHeight + transition - maxHeight.xxxx;
    weightedHeights = max(0, weightedHeights);

    // We need to add an epsilon here for active layers (hence the blendMask again)
    // so that at least a layer shows up if everything's too low.
    weightedHeights = (weightedHeights + 1e-6) * splatControl;

    // Normalize (and clamp to epsilon to keep from dividing by zero)
    half sumHeight = max(dot(weightedHeights, half4(1, 1, 1, 1)), 1e-6);
    splatControl = weightedHeights / sumHeight.xxxx;
}
#endif

void SplatmapFinalColor(inout half4 color, half fogCoord)
{
    color.rgb *= color.a;

    #ifndef TERRAIN_GBUFFER // Technically we don't need fogCoord, but it is still passed from the vertex shader.

    #ifdef TERRAIN_SPLAT_ADDPASS
        color.rgb = MixFogColor(color.rgb, half3(0,0,0), fogCoord);
    #else
        color.rgb = MixFog(color.rgb, fogCoord);
    #endif

    #endif
}

void SetupTerrainDebugTextureData(inout InputData inputData, float2 uv)
{
    #if defined(DEBUG_DISPLAY)
        #if defined(TERRAIN_SPLAT_ADDPASS)
            if (_DebugMipInfoMode != DEBUGMIPINFOMODE_NONE)
            {
                discard; // Layer 4 & beyond are done additively, doesn't make sense for the mipmap streaming debug views -> stop.
            }
        #endif

        switch (_DebugMipMapTerrainTextureMode)
        {
            case DEBUGMIPMAPMODETERRAINTEXTURE_CONTROL:
                SETUP_DEBUG_TEXTURE_DATA_FOR_TEX(inputData, TRANSFORM_TEX(uv, _Control), _Control);
                break;
            case DEBUGMIPMAPMODETERRAINTEXTURE_LAYER0:
                SETUP_DEBUG_TEXTURE_DATA_FOR_TEX(inputData, TRANSFORM_TEX(uv, _Splat0), _Splat0);
                break;
            case DEBUGMIPMAPMODETERRAINTEXTURE_LAYER1:
                SETUP_DEBUG_TEXTURE_DATA_FOR_TEX(inputData, TRANSFORM_TEX(uv, _Splat1), _Splat1);
                break;
            case DEBUGMIPMAPMODETERRAINTEXTURE_LAYER2:
                SETUP_DEBUG_TEXTURE_DATA_FOR_TEX(inputData, TRANSFORM_TEX(uv, _Splat2), _Splat2);
                break;
            case DEBUGMIPMAPMODETERRAINTEXTURE_LAYER3:
                SETUP_DEBUG_TEXTURE_DATA_FOR_TEX(inputData, TRANSFORM_TEX(uv, _Splat3), _Splat3);
                break;
            default:
                break;
        }

        // TERRAIN_STREAM_INFO: no streamInfo will have been set (no MeshRenderer); set status to "6" to reflect in the debug status that this is a terrain
        // also, set the per-material status to "4" to indicate warnings
        inputData.streamInfo = TERRAIN_STREAM_INFO;
    #endif
}

///////////////////////////////////////////////////////////////////////////////
//                  Vertex and Fragment functions                            //
///////////////////////////////////////////////////////////////////////////////

// Used in Standard Terrain shader
Varyings SplatmapVert(Attributes v)
{
    Varyings o = (Varyings)0;

    UNITY_SETUP_INSTANCE_ID(v);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
    TerrainInstancing(v.positionOS, v.normalOS, v.texcoord);

    VertexPositionInputs Attributes = GetVertexPositionInputs(v.positionOS.xyz);

    o.uvMainAndLM.xy = v.texcoord;
    o.uvMainAndLM.zw = v.texcoord * unity_LightmapST.xy + unity_LightmapST.zw;

    #ifndef TERRAIN_SPLAT_BASEPASS
        o.uvSplat01.xy = TRANSFORM_SPLAT(v.texcoord, _Splat0);
        o.uvSplat01.zw = TRANSFORM_SPLAT(v.texcoord, _Splat1);
        o.uvSplat23.xy = TRANSFORM_SPLAT(v.texcoord, _Splat2);
        o.uvSplat23.zw = TRANSFORM_SPLAT(v.texcoord, _Splat3);
    #endif

#if defined(DYNAMICLIGHTMAP_ON)
    o.dynamicLightmapUV = v.texcoord * unity_DynamicLightmapST.xy + unity_DynamicLightmapST.zw;
#endif

    #if defined(_NORMALMAP) && !defined(ENABLE_TERRAIN_PERPIXEL_NORMAL)
        half3 viewDirWS = GetWorldSpaceNormalizeViewDir(Attributes.positionWS);
        float4 vertexTangent = float4(cross(float3(0, 0, 1), v.normalOS), 1.0);
        VertexNormalInputs normalInput = GetVertexNormalInputs(v.normalOS, vertexTangent);

        o.normal = half4(normalInput.normalWS, viewDirWS.x);
        o.tangent = half4(normalInput.tangentWS, viewDirWS.y);
        o.bitangent = half4(normalInput.bitangentWS, viewDirWS.z);
    #else
        o.normal = TransformObjectToWorldNormal(v.normalOS);
        OUTPUT_SH4(Attributes.positionWS, o.normal.xyz, GetWorldSpaceNormalizeViewDir(Attributes.positionWS), o.vertexSH, o.probeOcclusion);
    #endif

    half fogFactor = 0;
    #if !defined(_FOG_FRAGMENT)
        fogFactor = ComputeFogFactor(Attributes.positionCS.z);
    #endif

    #ifdef _ADDITIONAL_LIGHTS_VERTEX
        o.fogFactorAndVertexLight.x = fogFactor;
        o.fogFactorAndVertexLight.yzw = VertexLighting(Attributes.positionWS, o.normal.xyz);
    #else
        o.fogFactor = fogFactor;
    #endif

    o.positionWS = Attributes.positionWS;
    o.clipPos = Attributes.positionCS;

    #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
        o.shadowCoord = GetShadowCoord(Attributes);
    #endif

    return o;
}

#ifndef TERRAIN_SPLAT_BASEPASS
void ComputeMasks(out half4 masks[4], half4 hasMask, TerrainLayerSamples s)
{
    masks[0] = 0.5h;
    masks[1] = 0.5h;
    masks[2] = 0.5h;
    masks[3] = 0.5h;

#ifdef _MASKMAP
    masks[0] = lerp(masks[0], s.mask[0], hasMask.x);
    masks[1] = lerp(masks[1], s.mask[1], hasMask.y);
    masks[2] = lerp(masks[2], s.mask[2], hasMask.z);
    masks[3] = lerp(masks[3], s.mask[3], hasMask.w);
#endif

    masks[0] *= _MaskMapRemapScale0.rgba;
    masks[0] += _MaskMapRemapOffset0.rgba;
    masks[1] *= _MaskMapRemapScale1.rgba;
    masks[1] += _MaskMapRemapOffset1.rgba;
    masks[2] *= _MaskMapRemapScale2.rgba;
    masks[2] += _MaskMapRemapOffset2.rgba;
    masks[3] *= _MaskMapRemapScale3.rgba;
    masks[3] += _MaskMapRemapOffset3.rgba;
}
#endif // !TERRAIN_SPLAT_BASEPASS

// Used in Standard Terrain shader
#ifdef TERRAIN_GBUFFER
GBufferFragOutput SplatmapFragment(Varyings IN)
#else
void SplatmapFragment(
    Varyings IN
    , out half4 outColor : SV_Target0
#ifdef _WRITE_RENDERING_LAYERS
    , out uint outRenderingLayers : SV_Target1
#endif
    )
#endif
{
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);
#ifdef _ALPHATEST_ON
    ClipHoles(IN.uvMainAndLM.xy);
#endif

    half3 normalTS = half3(0.0h, 0.0h, 1.0h);
#ifdef TERRAIN_SPLAT_BASEPASS
    half3 albedo = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uvMainAndLM.xy).rgb;
    half smoothness = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uvMainAndLM.xy).a;
    half metallic = SAMPLE_TEXTURE2D(_MetallicTex, sampler_MetallicTex, IN.uvMainAndLM.xy).r;
    half alpha = 1;
    half occlusion = 1;
#else

    float2 splatUV = (IN.uvMainAndLM.xy * (_Control_TexelSize.zw - 1.0f) + 0.5f) * _Control_TexelSize.xy;
    half4 splatControl = SAMPLE_TEXTURE2D(_Control, sampler_Control, splatUV);

    // Claudius: all layer reads at once (hex-tiled or not, triplanar on cliffs), then URP's
    // blending on them.
    half3 geoNormalWS, geoTangentWS, geoBitangentWS;
    TerrainGeometricFrame(IN, geoNormalWS, geoTangentWS, geoBitangentWS);
    CliffProjection cliff = BuildCliffProjection(IN.positionWS, geoNormalWS, geoTangentWS, geoBitangentWS);
    TerrainLayerSamples layerSamples;
    SampleTerrainLayers(IN.uvSplat01, IN.uvSplat23, splatControl, true, cliff, layerSamples);

    half4 hasMask = half4(_LayerHasMask0, _LayerHasMask1, _LayerHasMask2, _LayerHasMask3);
    half4 masks[4];
    ComputeMasks(masks, hasMask, layerSamples);

    half alpha = dot(splatControl, 1.0h);
#ifdef _TERRAIN_BLEND_HEIGHT
    // disable Height Based blend when there are more than 4 layers (multi-pass breaks the normalization)
    if (_NumLayersCount <= 4)
        HeightBasedSplatModify(splatControl, masks);
#endif

    half weight;
    half4 mixedDiffuse;
    half4 defaultSmoothness;
    SplatmapMix(layerSamples, splatControl, weight, mixedDiffuse, defaultSmoothness, normalTS);
#ifdef UNITY_INSTANCING_ENABLED
    if (_CliffProjection > 0.5 && _CliffFlutes > 0.0)
        ApplyCliffFlutes(normalTS, cliff);
#endif
    // A multiplier on the normalised mix: the base and add passes apply the same factor, so
    // their additive sum stays consistent.
    half3 albedo = ApplyCliffColour(mixedDiffuse.rgb, cliff);

    half4 defaultMetallic = half4(_Metallic0, _Metallic1, _Metallic2, _Metallic3);
    half4 defaultOcclusion = half4(_MaskMapRemapScale0.g, _MaskMapRemapScale1.g, _MaskMapRemapScale2.g, _MaskMapRemapScale3.g) +
                            half4(_MaskMapRemapOffset0.g, _MaskMapRemapOffset1.g, _MaskMapRemapOffset2.g, _MaskMapRemapOffset3.g);

    half4 maskSmoothness = half4(masks[0].a, masks[1].a, masks[2].a, masks[3].a);
    defaultSmoothness = lerp(defaultSmoothness, maskSmoothness, hasMask);
    half smoothness = dot(splatControl, defaultSmoothness);

    half4 maskMetallic = half4(masks[0].r, masks[1].r, masks[2].r, masks[3].r);
    defaultMetallic = lerp(defaultMetallic, maskMetallic, hasMask);
    half metallic = dot(splatControl, defaultMetallic);

    half4 maskOcclusion = half4(masks[0].g, masks[1].g, masks[2].g, masks[3].g);
    defaultOcclusion = lerp(defaultOcclusion, maskOcclusion, hasMask);
    half occlusion = dot(splatControl, defaultOcclusion);
#endif

    InputData inputData;
    InitializeInputData(IN, normalTS, inputData);
    SetupTerrainDebugTextureData(inputData, IN.uvMainAndLM.xy);

#if defined(_DBUFFER)
    half3 specular = half3(0.0h, 0.0h, 0.0h);
    ApplyDecal(IN.clipPos,
        albedo,
        specular,
        inputData.normalWS,
        metallic,
        occlusion,
        smoothness);
#endif

    InitializeBakedGIData(IN, inputData);

#ifdef TERRAIN_GBUFFER

    BRDFData brdfData;
    InitializeBRDFData(albedo, metallic, /* specular */ half3(0.0h, 0.0h, 0.0h), smoothness, alpha, brdfData);

    // Baked lighting.
    half4 color;
    Light mainLight = GetMainLight(inputData.shadowCoord, inputData.positionWS, inputData.shadowMask);
    MixRealtimeAndBakedGI(mainLight, inputData.normalWS, inputData.bakedGI, inputData.shadowMask);
    color.rgb = GlobalIllumination(brdfData, (BRDFData)0, 0, inputData.bakedGI, occlusion, inputData.positionWS,
                                   inputData.normalWS, inputData.viewDirectionWS, inputData.normalizedScreenSpaceUV);
    color.a = alpha;
    SplatmapFinalColor(color, inputData.fogCoord);

    // Dynamic lighting: emulate SplatmapFinalColor() by scaling gbuffer material properties. This will not give the same results
    // as forward renderer because we apply blending pre-lighting instead of post-lighting.
    // Blending of smoothness and normals is also not correct but close enough?
    brdfData.albedo.rgb *= alpha;
    brdfData.diffuse.rgb *= alpha;
    brdfData.specular.rgb *= alpha;
    brdfData.reflectivity *= alpha;
    inputData.normalWS = inputData.normalWS * alpha;
    smoothness *= alpha;

    return PackGBuffersBRDFData(brdfData, inputData, smoothness, color.rgb, occlusion);
#else

    half4 color = UniversalFragmentPBR(inputData, albedo, metallic, /* specular */ half3(0.0h, 0.0h, 0.0h), smoothness, occlusion, /* emission */ half3(0, 0, 0), alpha);

    SplatmapFinalColor(color, inputData.fogCoord);

    outColor = half4(color.rgb, 1.0h);

#ifdef _WRITE_RENDERING_LAYERS
    outRenderingLayers = EncodeMeshRenderingLayer();
#endif
#endif
}

// Shadow pass

// Shadow Casting Light geometric parameters. These variables are used when applying the shadow Normal Bias and are set by UnityEngine.Rendering.Universal.ShadowUtils.SetupShadowCasterConstantBuffer in com.unity.render-pipelines.universal/Runtime/ShadowUtils.cs
// For Directional lights, _LightDirection is used when applying shadow Normal Bias.
// For Spot lights and Point lights, _LightPosition is used to compute the actual light direction because it is different at each shadow caster geometry vertex.
float3 _LightDirection;
float3 _LightPosition;

struct AttributesLean
{
    float4 position     : POSITION;
    float3 normalOS       : NORMAL;
    float2 texcoord     : TEXCOORD0;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct VaryingsLean
{
    float4 clipPos      : SV_POSITION;
    float2 texcoord     : TEXCOORD0;
    UNITY_VERTEX_OUTPUT_STEREO
};

VaryingsLean ShadowPassVertex(AttributesLean v)
{
    VaryingsLean o = (VaryingsLean)0;
    UNITY_SETUP_INSTANCE_ID(v);
    TerrainInstancing(v.position, v.normalOS, v.texcoord);

    float3 positionWS = TransformObjectToWorld(v.position.xyz);
    float3 normalWS = TransformObjectToWorldNormal(v.normalOS);

#if _CASTING_PUNCTUAL_LIGHT_SHADOW
    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
#else
    float3 lightDirectionWS = _LightDirection;
#endif

    float4 clipPos = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));

#if UNITY_REVERSED_Z
    clipPos.z = min(clipPos.z, UNITY_NEAR_CLIP_VALUE);
#else
    clipPos.z = max(clipPos.z, UNITY_NEAR_CLIP_VALUE);
#endif

    o.clipPos = clipPos;

    o.texcoord = v.texcoord;

    return o;
}

half4 ShadowPassFragment(VaryingsLean IN) : SV_TARGET
{
#ifdef _ALPHATEST_ON
    ClipHoles(IN.texcoord);
#endif
    return 0;
}

// Depth pass

VaryingsLean DepthOnlyVertex(AttributesLean v)
{
    VaryingsLean o = (VaryingsLean)0;
    UNITY_SETUP_INSTANCE_ID(v);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
    TerrainInstancing(v.position, v.normalOS);
    o.clipPos = TransformObjectToHClip(v.position.xyz);
    o.texcoord = v.texcoord;
    return o;
}

half4 DepthOnlyFragment(VaryingsLean IN) : SV_TARGET
{
#ifdef _ALPHATEST_ON
    ClipHoles(IN.texcoord);
#endif
#ifdef SCENESELECTIONPASS
    // We use depth prepass for scene selection in the editor, this code allow to output the outline correctly
    return half4(_ObjectId, _PassValue, 1.0, 1.0);
#endif
    return IN.clipPos.z;
}

#endif
