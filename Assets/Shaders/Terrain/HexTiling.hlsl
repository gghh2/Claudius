#ifndef CLAUDIUS_HEX_TILING_INCLUDED
#define CLAUDIUS_HEX_TILING_INCLUDED

// =====================================================================================
// Hex-tiling — Morten S. Mikkelsen, "Practical Real-Time Hex-Tiling" (JCGT 2022).
//
// The UV plane is paved with a triangle grid. Every grid vertex (the centre of a hexagon)
// gets a random texture offset and a random rotation. A fragment reads the texture three
// times, once per vertex of its triangle, and blends the three reads by its barycentric
// weights raised to a high power (so one read wins almost everywhere), biased by each
// read's luminance (the brighter read wins the seam, which hides it in the grain) and
// re-contrasted. Normal maps are rotated back into the tile's frame.
//
// Port of the version used in DyingStar (scenes/planet/planet_surface.gdshader): PCG hash
// instead of fract(sin()), same defaults (exponent 7, luminance bias 0.6, rotation 0.5,
// contrast 0.75), and reads skipped when their weight is negligible (inside a hexagon one
// read carries nearly all the weight: most fragments fetch once, not three times).
//
// Requires Core.hlsl (SAMPLE_TEXTURE2D_GRAD, UnpackNormalScale, PI).
// =====================================================================================

// A read whose (pre-luminance) weight is below this is not fetched. The luminance bias can
// at most multiply a weight by 1 / (1 - falloffContrast) = 2.5 with the defaults: a skipped
// read would have weighed < 1 %, and the contrast gain shrinks it further.
#define HEX_SKIP_WEIGHT 0.003

static const float HEX_GRID_SCALE = 3.46410162; // 2 * sqrt(3)

struct HexParams
{
    float size;             // hexagon size, in texture repeats (1 = Mikkelsen's default)
    float rotation;         // 0 = offsets only, 1 = any angle in [-180, 180] degrees
    float falloffContrast;  // luminance bias of the blend (0 = none)
    float exponent;         // sharpness of the barycentric falloff
    float blendContrast;    // contrast gain of the final weights (0.5 = none)
};

struct HexGrid
{
    float2 uv[3];       // texture coordinates of the three reads
    float2 rot[3];      // (cos, sin) of each read's rotation
    float2 ddxUV[3];    // explicit gradients (the per-hex offsets break the implicit ones)
    float2 ddyUV[3];
    float3 weight;      // blend weights
    float3 read;        // 1 = this read is fetched
};

// PCG hash (Jarzynski & Olano 2020): exact for any integer, unlike fract(sin()).
uint HexPcg(uint v)
{
    uint state = v * 747796405u + 2891336453u;
    uint word = ((state >> ((state >> 28u) + 4u)) ^ state) * 277803737u;
    return (word >> 22u) ^ word;
}

// Three independent values in [0, 1) per grid vertex: xy = texture offset, z = rotation.
float3 HexHash3(int2 p)
{
    uint h1 = HexPcg(asuint(p.x) + HexPcg(asuint(p.y)));
    uint h2 = HexPcg(h1);
    uint h3 = HexPcg(h2);
    return float3(uint3(h1, h2, h3) >> 8u) * (1.0 / 16777216.0);
}

float2 HexRotate(float2 v, float2 cs)     { return float2(cs.x * v.x - cs.y * v.y, cs.y * v.x + cs.x * v.y); }
float2 HexRotateBack(float2 v, float2 cs) { return float2(cs.x * v.x + cs.y * v.y, -cs.y * v.x + cs.x * v.y); }

// Barycentric weights of st in the triangle grid, and the triangle's three vertices.
void HexTriangleGrid(float2 st, out float3 w, out int2 v1, out int2 v2, out int2 v3)
{
    st *= HEX_GRID_SCALE;
    float2 skewed = float2(st.x - 0.57735027 * st.y, 1.15470054 * st.y);
    int2 baseId = int2(floor(skewed));
    float3 temp = float3(frac(skewed), 0.0);
    temp.z = 1.0 - temp.x - temp.y;

    float s = step(0.0, -temp.z);
    float s2 = 2.0 * s - 1.0;
    w = float3(-temp.z * s2, s - temp.y * s2, s - temp.x * s2);

    int si = (int)s;
    v1 = baseId + int2(si, si);
    v2 = baseId + int2(si, 1 - si);
    v3 = baseId + int2(1 - si, si);
}

// Centre of grid vertex v, back in st space (inverse of the skew above).
float2 HexVertexCentre(int2 v)
{
    float2 fv = float2(v);
    return float2(fv.x + 0.5 * fv.y, 0.8660254 * fv.y) / HEX_GRID_SCALE;
}

// Raises contrast when r > 0.5, lowers it when r < 0.5 (Mikkelsen's Gain3).
float3 HexGain3(float3 x, float r)
{
    float k = log(1.0 - r) / log(0.5);
    float3 s = 2.0 * step(0.5, x);
    float3 m = 2.0 * (1.0 - s);
    float3 res = 0.5 * s + 0.25 * m * pow(max(0.0, s + x * m), k);
    return res / max(res.x + res.y + res.z, 1e-6);
}

// Builds the three reads around uv (texture coordinates) with their gradients.
void HexGridBuild(float2 uv, float2 dUVdx, float2 dUVdy, HexParams p, out HexGrid g)
{
    float3 w;
    int2 v[3];
    HexTriangleGrid(uv / p.size, w, v[0], v[1], v[2]);

    [unroll]
    for (int i = 0; i < 3; i++)
    {
        float3 h = HexHash3(v[i]);
        float angle = (h.z * 2.0 - 1.0) * PI * p.rotation;
        float sn, cn;
        sincos(angle, sn, cn);
        float2 cs = float2(cn, sn);
        float2 centre = HexVertexCentre(v[i]) * p.size;

        g.uv[i] = HexRotate(uv - centre, cs) + centre + h.xy;
        g.rot[i] = cs;
        g.ddxUV[i] = HexRotate(dUVdx, cs);
        g.ddyUV[i] = HexRotate(dUVdy, cs);
    }

    float3 wp = pow(max(w, 0.0), p.exponent);
    wp /= max(wp.x + wp.y + wp.z, 1e-6);
    g.read = step(HEX_SKIP_WEIGHT, wp);
    g.weight = wp * g.read;
}

// Final weights: luminance bias (lum = 1 for none), normalisation, contrast gain.
void HexFinalizeWeights(inout HexGrid g, float3 lum, HexParams p)
{
    float3 W = lerp(1.0, lum, p.falloffContrast) * g.weight;
    W /= max(W.x + W.y + W.z, 1e-6);
    if (p.blendContrast != 0.5)
        W = HexGain3(W, p.blendContrast);
    g.weight = W * g.read;
}

// Albedo: reads the three samples, then settles the final weights on their luminance.
half4 HexSampleAlbedo(TEXTURE2D_PARAM(tex, samp), inout HexGrid g, HexParams p)
{
    half4 c[3];
    [unroll]
    for (int i = 0; i < 3; i++)
    {
        c[i] = half4(0.0h, 0.0h, 0.0h, 0.0h);
        UNITY_BRANCH
        if (g.read[i] > 0.5)
            c[i] = SAMPLE_TEXTURE2D_GRAD(tex, samp, g.uv[i], g.ddxUV[i], g.ddyUV[i]);
    }
    const float3 Lw = float3(0.299, 0.587, 0.114);
    HexFinalizeWeights(g, float3(dot(c[0].rgb, Lw), dot(c[1].rgb, Lw), dot(c[2].rgb, Lw)), p);
    return c[0] * g.weight.x + c[1] * g.weight.y + c[2] * g.weight.z;
}

// Any other map, with the weights already settled (HexSampleAlbedo or HexFinalizeWeights).
half4 HexSample(TEXTURE2D_PARAM(tex, samp), HexGrid g)
{
    half4 c = half4(0.0h, 0.0h, 0.0h, 0.0h);
    [unroll]
    for (int i = 0; i < 3; i++)
    {
        UNITY_BRANCH
        if (g.read[i] > 0.5)
            c += SAMPLE_TEXTURE2D_GRAD(tex, samp, g.uv[i], g.ddxUV[i], g.ddyUV[i]) * g.weight[i];
    }
    return c;
}

// Tangent-space normal map: each read was rotated by its tile, its xy rotates back.
half3 HexSampleNormal(TEXTURE2D_PARAM(tex, samp), HexGrid g, half scale)
{
    half3 n = half3(0.0h, 0.0h, 0.0h);
    [unroll]
    for (int i = 0; i < 3; i++)
    {
        UNITY_BRANCH
        if (g.read[i] > 0.5)
        {
            half3 t = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(tex, samp, g.uv[i], g.ddxUV[i], g.ddyUV[i]), scale);
            t.xy = (half2)HexRotateBack(t.xy, g.rot[i]);
            n += t * (half)g.weight[i];
        }
    }
    return n;
}

#endif // CLAUDIUS_HEX_TILING_INCLUDED
