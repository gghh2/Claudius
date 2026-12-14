#ifndef CLAUDIUS_TERRAIN_BLEND_INCLUDED
#define CLAUDIUS_TERRAIN_BLEND_INCLUDED

// =====================================================================================
// Terrain blending for props (rocks, foundations...) — "Battlefront / Far Cry" style.
//
// TerrainBlendSystem.cs keeps, around the camera, a top-down capture of the terrain:
//   _TerrainBlendControl       RGBA = weights of the 4 terrain layers of the "palette"
//                              (the 4 layers that weigh most in the captured area)
//   _TerrainBlendNormalHeight  RGB = terrain geometric normal (world), A = world height
// and publishes the palette layers' textures and tiling. The object's fragment reads the
// capture at its world XZ, compares its height to the terrain's and, near the ground,
// fades its albedo / normal / smoothness to the terrain material.
//
// The palette layers are read at full resolution with the terrain's own world UVs and,
// when the terrain material hex-tiles, through the same hex grid (HexTiling.hlsl): at the
// contact line both surfaces show the same texels. Only the layer *weights* come from the
// capture (0.5 m / texel), like the terrain's own control map (~1-2 m / texel).
//
// Requires Core.hlsl and the Lit SurfaceData / InputData types (Lighting.hlsl).
// =====================================================================================

#include "../Terrain/HexTiling.hlsl"

// Samplers: every texture here reuses the Lit material's sampler_BaseMap (repeat, filtered).
// ps_4_0/ps_5_0 cap a shader at 16 sampler slots and the richest Lit variants (lightmaps,
// shadows, probes, cookies, SSAO, detail maps) already use them all: any new SAMPLER breaks
// the Windows build. The capture is sampled at LOD 0 and faded out before its edge, so the
// repeat wrap mode is harmless there.
TEXTURE2D(_TerrainBlendControl);
TEXTURE2D(_TerrainBlendNormalHeight);

TEXTURE2D(_TerrainBlendSplat0);
TEXTURE2D(_TerrainBlendSplat1);
TEXTURE2D(_TerrainBlendSplat2);
TEXTURE2D(_TerrainBlendSplat3);
TEXTURE2D(_TerrainBlendNormal0);
TEXTURE2D(_TerrainBlendNormal1);
TEXTURE2D(_TerrainBlendNormal2);
TEXTURE2D(_TerrainBlendNormal3);

// Globals (outside UnityPerMaterial: they do not break the SRP Batcher).
float4 _TerrainBlendBounds;         // xy: capture min world XZ, zw: 1 / capture size
float4 _TerrainBlendState;          // x: capture valid (0/1), y: edge fade (uv units), z: has normal maps (0/1)
float4 _TerrainBlendLayerST[4];     // xy: 1 / tile size, zw: tile offset / tile size
float4 _TerrainBlendLayerTint[4];   // rgb: diffuse remap, a: normal scale
float4 _TerrainBlendLayerSurface[4];// x: smoothness, y: metallic, z: diffuse alpha is smoothness (0/1)
float4 _TerrainBlendHex0;           // x: hex tiling on, y: size, z: rotation, w: luminance bias
float4 _TerrainBlendHex1;           // x: blend exponent, y: blend contrast

// --- Noise -------------------------------------------------------------------------

float TerrainBlendHash(float3 p)
{
    p = frac(p * 0.3183099 + 0.1);
    p *= 17.0;
    return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
}

float TerrainBlendValueNoise(float3 x)
{
    float3 i = floor(x);
    float3 f = frac(x);
    f = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(lerp(TerrainBlendHash(i + float3(0, 0, 0)), TerrainBlendHash(i + float3(1, 0, 0)), f.x),
                     lerp(TerrainBlendHash(i + float3(0, 1, 0)), TerrainBlendHash(i + float3(1, 1, 0)), f.x), f.y),
                lerp(lerp(TerrainBlendHash(i + float3(0, 0, 1)), TerrainBlendHash(i + float3(1, 0, 1)), f.x),
                     lerp(TerrainBlendHash(i + float3(0, 1, 1)), TerrainBlendHash(i + float3(1, 1, 1)), f.x), f.y), f.z);
}

// Two octaves, in [0, 1].
float TerrainBlendNoise(float3 p)
{
    return TerrainBlendValueNoise(p) * 0.65 + TerrainBlendValueNoise(p * 2.7 + 17.3) * 0.35;
}

// --- Terrain layers ------------------------------------------------------------------

HexParams TerrainBlendHexParams()
{
    HexParams p;
    p.size = max(_TerrainBlendHex0.y, 0.05);
    p.rotation = _TerrainBlendHex0.z;
    p.falloffContrast = _TerrainBlendHex0.w;
    p.exponent = max(_TerrainBlendHex1.x, 1.0);
    p.blendContrast = clamp(_TerrainBlendHex1.y, 0.01, 0.99);
    return p;
}

void TerrainBlendSampleLayer(TEXTURE2D_PARAM(albedoTex, albedoSampler), TEXTURE2D_PARAM(normalTex, normalSampler),
    float2 uv, float2 dx, float2 dy, half normalScale, out half4 albedo, out half3 normalTS)
{
    normalTS = half3(0.0h, 0.0h, 1.0h);
    UNITY_BRANCH
    if (_TerrainBlendHex0.x > 0.5)
    {
        HexParams p = TerrainBlendHexParams();
        HexGrid g;
        HexGridBuild(uv, dx, dy, p, g);
        albedo = HexSampleAlbedo(TEXTURE2D_ARGS(albedoTex, albedoSampler), g, p);
        UNITY_BRANCH
        if (_TerrainBlendState.z > 0.5)
            normalTS = HexSampleNormal(TEXTURE2D_ARGS(normalTex, normalSampler), g, normalScale);
    }
    else
    {
        albedo = SAMPLE_TEXTURE2D_GRAD(albedoTex, albedoSampler, uv, dx, dy);
        UNITY_BRANCH
        if (_TerrainBlendState.z > 0.5)
            normalTS = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(normalTex, normalSampler, uv, dx, dy), normalScale);
    }
}

// Projections of the layers on the object: "top" = the terrain's own (world XZ, exactly
// the terrain's texels); "side" = a vertical plane (world ZY or XY, by the dominant
// horizontal axis of the normal) for steep faces, where the top projection would smear.
struct TerrainBlendProjection
{
    float2 uvTop, dTopX, dTopY;
    float2 uvSide, dSideX, dSideY;
    half2 weight;       // x: top, y: side (sum 1)
};

#define TERRAIN_BLEND_PROJECT(i, uvName, dxName, dyName, projWeight) \
    UNITY_BRANCH if (projWeight > 0.01h) \
    { \
        half4 pa; half3 pn; \
        TerrainBlendSampleLayer(TEXTURE2D_ARGS(_TerrainBlendSplat##i, sampler_BaseMap), \
            TEXTURE2D_ARGS(_TerrainBlendNormal##i, sampler_BaseMap), \
            proj.uvName * _TerrainBlendLayerST[i].xy + _TerrainBlendLayerST[i].zw, \
            proj.dxName * _TerrainBlendLayerST[i].xy, proj.dyName * _TerrainBlendLayerST[i].xy, \
            (half)_TerrainBlendLayerTint[i].a, pa, pn); \
        la += pa * projWeight; \
        ln += pn * projWeight; \
    }

#define TERRAIN_BLEND_LAYER(i, w) \
    UNITY_BRANCH if (w > 0.004h) \
    { \
        half4 la = 0.0h; half3 ln = 0.0h; \
        TERRAIN_BLEND_PROJECT(i, uvTop, dTopX, dTopY, proj.weight.x) \
        TERRAIN_BLEND_PROJECT(i, uvSide, dSideX, dSideY, proj.weight.y) \
        albedo += la.rgb * (half3)_TerrainBlendLayerTint[i].rgb * w; \
        normalTS += ln * w; \
        half sm = _TerrainBlendLayerSurface[i].z > 0.5 ? la.a : (half)_TerrainBlendLayerSurface[i].x; \
        smoothness += sm * w; \
        metallic += (half)_TerrainBlendLayerSurface[i].y * w; \
    }

// Terrain material (albedo, tangent-space normal, smoothness, metallic) on the object.
void TerrainBlendSampleTerrain(TerrainBlendProjection proj, half4 weights,
    out half3 albedo, out half3 normalTS, out half smoothness, out half metallic)
{
    albedo = 0.0h;
    normalTS = 0.0h;
    smoothness = 0.0h;
    metallic = 0.0h;

    weights /= max(dot(weights, 1.0h), 1e-3h);

    TERRAIN_BLEND_LAYER(0, weights.r)
    TERRAIN_BLEND_LAYER(1, weights.g)
    TERRAIN_BLEND_LAYER(2, weights.b)
    TERRAIN_BLEND_LAYER(3, weights.a)

    normalTS.z += 1e-3h;
    normalTS = normalize(normalTS);
}

// Tangent-space normal around n, in the terrain's frame (tangent along +X, bitangent +Z).
half3 TerrainBlendTangentToWorld(half3 normalTS, half3 n)
{
    half3 t = cross(n, half3(0.0h, 0.0h, 1.0h));
    t = dot(t, t) > 1e-4h ? normalize(t) : half3(1.0h, 0.0h, 0.0h);
    half3 b = cross(t, n);
    return normalize(t * normalTS.x + b * normalTS.y + n * normalTS.z);
}

// --- Entry point -------------------------------------------------------------------

// Fades the surface to the terrain material near the ground (and, optionally, on upward
// faces). Call after InitializeInputData (needs the per-pixel world normal) and before
// lighting / GI. vertexNormalWS (interpolated, not normal-mapped) picks the projection.
void ApplyTerrainBlend(float3 positionWS, half3 vertexNormalWS, inout SurfaceData surface, inout InputData inputData)
{
    // Derivatives in uniform control flow, before any branch.
    float2 worldXZ = positionWS.xz;
    float3 dPdx = ddx(positionWS);
    float3 dPdy = ddy(positionWS);

    UNITY_BRANCH
    if (_TerrainBlendState.x < 0.5)
        return;

    float2 captureUV = (worldXZ - _TerrainBlendBounds.xy) * _TerrainBlendBounds.zw;
    float2 edge2 = min(captureUV, 1.0 - captureUV);
    float edge = saturate(min(edge2.x, edge2.y) / max(_TerrainBlendState.y, 1e-4));

    UNITY_BRANCH
    if (edge <= 0.0)
        return;

    float4 normalHeight = SAMPLE_TEXTURE2D_LOD(_TerrainBlendNormalHeight, sampler_BaseMap, captureUV, 0);
    half3 terrainNormal = normalize((half3)normalHeight.xyz);
    float aboveTerrain = positionWS.y - normalHeight.w;

    float noise = TerrainBlendNoise(positionWS * _TerrainBlendNoiseScale);

    // Height blend: 1 at (and under) the terrain, 0 at _TerrainBlendHeight above it.
    float h = max((float)_TerrainBlendHeight, 1e-3);
    float x = aboveTerrain / h + (noise - 0.5) * 2.0 * _TerrainBlendNoise;
    float heightBlend = saturate(1.0 - x);
    heightBlend = saturate((heightBlend - 0.5) * max((float)_TerrainBlendContrast, 0.01) + 0.5);
    heightBlend = smoothstep(0.0, 1.0, heightBlend);

    // Floor protection: upward faces standing above the ground (building floors, steps) keep
    // their material; the walls / foundations still blend.
    half3 vn = normalize(vertexNormalWS);
    half floorFace = saturate((vn.y - 0.6h) / 0.25h) * saturate((half)(aboveTerrain / 0.05));
    heightBlend *= 1.0 - floorFace * _TerrainBlendFloorProtect;

    // Top coverage: upward faces take the terrain material, broken by the same noise.
    half up = inputData.normalWS.y;
    half topRange = max(1.0h - _TerrainBlendTopThreshold, 1e-3h);
    half top = saturate((up - _TerrainBlendTopThreshold) / topRange);
    top = saturate(top * 1.5h - (1.0h - (half)noise)) * _TerrainBlendTopCoverage;

    half blend = (half)max(heightBlend, top) * (half)edge;

    UNITY_BRANCH
    if (blend <= 0.002h)
        return;

    half4 weights = SAMPLE_TEXTURE2D_LOD(_TerrainBlendControl, sampler_BaseMap, captureUV, 0);

    half3 terrainAlbedo;
    half3 terrainNormalTS;
    half terrainSmoothness;
    half terrainMetallic;
    TerrainBlendProjection proj;
    proj.uvTop = worldXZ;
    proj.dTopX = dPdx.xz;
    proj.dTopY = dPdy.xz;
    bool facesX = abs(vn.x) > abs(vn.z);
    proj.uvSide = facesX ? positionWS.zy : positionWS.xy;
    proj.dSideX = facesX ? dPdx.zy : dPdx.xy;
    proj.dSideY = facesX ? dPdy.zy : dPdy.xy;
    half topWeight = saturate((abs(vn.y) - 0.45h) / 0.3h);
    proj.weight = half2(topWeight, 1.0h - topWeight);

    TerrainBlendSampleTerrain(proj, weights, terrainAlbedo, terrainNormalTS, terrainSmoothness, terrainMetallic);

    // Near the ground the normal follows the terrain's (lighting continuity across the
    // contact line); on top-covered faces the layer detail rides on the object's own normal.
    half3 groundNormal = TerrainBlendTangentToWorld(terrainNormalTS, terrainNormal);
    half3 coverNormal = TerrainBlendTangentToWorld(terrainNormalTS, inputData.normalWS);
    half groundShare = saturate((half)heightBlend / max(blend, 1e-3h));
    half3 targetNormal = normalize(lerp(coverNormal, groundNormal, groundShare));

    surface.albedo = lerp(surface.albedo, terrainAlbedo, blend);
    surface.smoothness = lerp(surface.smoothness, terrainSmoothness, blend);
#if defined(_SPECULAR_SETUP)
    surface.specular = lerp(surface.specular, half3(0.04h, 0.04h, 0.04h), blend);
#else
    surface.metallic = lerp(surface.metallic, terrainMetallic, blend);
#endif
    surface.occlusion = lerp(surface.occlusion, 1.0h, blend * 0.5h);
    surface.emission = lerp(surface.emission, half3(0.0h, 0.0h, 0.0h), blend);
    inputData.normalWS = normalize(lerp(inputData.normalWS, targetNormal, blend * _TerrainBlendNormalStrength));
}

#endif // CLAUDIUS_TERRAIN_BLEND_INCLUDED
