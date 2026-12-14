#ifndef CLAUDIUS_ATMOSPHERE_CLOUDS_INCLUDED
#define CLAUDIUS_ATMOSPHERE_CLOUDS_INCLUDED

// Cloud density field shared by the raymarcher (VolumetricClouds.shader) and
// the cloud shadows of the composite (AtmosphereComposite.shader).
// Parameters are set per frame by AtmosphereRenderFeature.

TEXTURE3D(_CloudShapeTex);  SAMPLER(sampler_CloudShapeTex);
TEXTURE3D(_CloudDetailTex); SAMPLER(sampler_CloudDetailTex);
TEXTURE2D(_CloudWeatherTex); SAMPLER(sampler_CloudWeatherTex);

float4 _CloudLayer;     // x: bottom (m), y: top (m), z: 1 / thickness, w: max ray distance (m)
float4 _CloudShape;     // x: coverage 0..1, y: extinction per metre, z: 1 / shape tile (m), w: 1 / detail tile (m)
float4 _CloudWeather;   // x: 1 / weather tile (m), y: detail erosion, z: ambient strength, w: light scale
float4 _CloudOffsets;   // xy: weather uv offset, z: shape offset (uvw, along wind), w: detail offset
float4 _CloudWindDir;   // xz: wind direction (normalised)

float CloudRemap(float v, float l0, float h0, float l1, float h1)
{
    return l1 + (v - l0) * (h1 - l1) / (h0 - l0);
}

float CloudHeightFraction(float y)
{
    return saturate((y - _CloudLayer.x) * _CloudLayer.z);
}

// Large-scale coverage at a world position (0 = clear sky).
float CloudCoverageAt(float3 p, out float cloudType)
{
    float2 uv = p.xz * _CloudWeather.x + _CloudOffsets.xy;
    float2 w = SAMPLE_TEXTURE2D_LOD(_CloudWeatherTex, sampler_CloudWeatherTex, uv, 0).rg;
    cloudType = w.g;
    float cov = _CloudShape.x;
    return smoothstep(1.0 - cov - 0.12, 1.0 - cov + 0.38, w.r);
}

float CloudHeightGradient(float hf, float cloudType)
{
    float bottom = saturate(CloudRemap(hf, 0.0, 0.08, 0.0, 1.0));
    float topStart = lerp(0.35, 0.8, cloudType);
    float top = saturate(CloudRemap(hf, topStart, 1.0, 1.0, 0.0));
    return bottom * top;
}

// Normalised density 0..1. detail = false skips the erosion texture (light rays, shadows).
float CloudDensity(float3 p, bool detail)
{
    float hf = CloudHeightFraction(p.y);
    if (hf <= 0.0 || hf >= 1.0) return 0.0;

    float cloudType;
    float coverage = CloudCoverageAt(p, cloudType);
    if (coverage <= 0.001) return 0.0;

    float3 windDir = float3(_CloudWindDir.x, 0.0, _CloudWindDir.z);
    float3 uvw = p * _CloudShape.z + windDir * _CloudOffsets.z;
    float4 shape = SAMPLE_TEXTURE3D_LOD(_CloudShapeTex, sampler_CloudShapeTex, uvw, 0);
    float lowFbm = shape.g * 0.625 + shape.b * 0.25 + shape.a * 0.125;
    float base = saturate(CloudRemap(shape.r, -(1.0 - lowFbm), 1.0, 0.0, 1.0));
    base *= CloudHeightGradient(hf, cloudType);
    base = saturate(CloudRemap(base, 1.0 - coverage, 1.0, 0.0, 1.0)) * coverage;
    if (!detail || base <= 0.0) return base;

    float3 duvw = p * _CloudShape.w + (windDir + float3(0, 0.3, 0)) * _CloudOffsets.w;
    float3 d = SAMPLE_TEXTURE3D_LOD(_CloudDetailTex, sampler_CloudDetailTex, duvw, 0).rgb;
    float detailFbm = d.r * 0.625 + d.g * 0.25 + d.b * 0.125;
    float erosion = lerp(detailFbm, 1.0 - detailFbm, saturate(hf * 8.0));
    return saturate(CloudRemap(base, erosion * _CloudWeather.y, 1.0, 0.0, 1.0));
}

// Ray / cloud slab intersection. Returns false if the ray misses the layer.
bool CloudSlab(float3 origin, float3 dir, out float tMin, out float tMax)
{
    float bottom = _CloudLayer.x;
    float top = _CloudLayer.y;
    tMin = 0.0;
    tMax = 0.0;
    if (abs(dir.y) < 1.0e-4)
    {
        if (origin.y < bottom || origin.y > top) return false;
        tMax = _CloudLayer.w;
        return true;
    }
    float t0 = (bottom - origin.y) / dir.y;
    float t1 = (top - origin.y) / dir.y;
    tMin = max(min(t0, t1), 0.0);
    tMax = max(t0, t1);
    if (tMax <= 0.0) return false;
    tMax = min(tMax, _CloudLayer.w);
    return tMax > tMin;
}

#endif
