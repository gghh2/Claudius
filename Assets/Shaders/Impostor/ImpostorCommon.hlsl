// Claudius — octahedral impostors: shared math between the bake shader, the runtime shader
// and ImpostorMath.cs (C#). Any change here must be mirrored there.
//  - Frames cover the upper hemisphere with a hemi-octahedral grid of N x N views.
//  - Frame (ix, iy) looks at the object from direction HemiOctDecode((ix, iy) / (N - 1)).
//  - Each frame is an orthographic view of the bounding sphere (center, radius) with the
//    basis returned by ImpostorFrameBasis (right, up, dir), dir pointing towards the viewer.
#ifndef CLAUDIUS_IMPOSTOR_COMMON_INCLUDED
#define CLAUDIUS_IMPOSTOR_COMMON_INCLUDED

float3 ImpostorHemiOctDecode(float2 uv)
{
    float2 p = uv * 2.0 - 1.0;
    float x = (p.x + p.y) * 0.5;
    float z = (p.x - p.y) * 0.5;
    float y = 1.0 - abs(x) - abs(z);
    return normalize(float3(x, y, z));
}

float2 ImpostorHemiOctEncode(float3 d)
{
    d.y = max(d.y, 0.0);
    d /= max(abs(d.x) + abs(d.y) + abs(d.z), 1e-5);
    return float2(d.x + d.z, d.x - d.z) * 0.5 + 0.5;
}

void ImpostorFrameBasis(float3 dir, out float3 right, out float3 up)
{
    float3 up0 = abs(dir.y) > 0.999 ? float3(0, 0, 1) : float3(0, 1, 0);
    right = normalize(cross(up0, dir));
    up = cross(dir, right);
}

// Full-sphere octahedral encoding of unit normals (stored in the data atlas RG).
float2 ImpostorOctEncodeNormal(float3 n)
{
    n /= max(abs(n.x) + abs(n.y) + abs(n.z), 1e-5);
    float2 e = n.y >= 0.0 ? n.xz : (1.0 - abs(n.zx)) * (n.xz >= 0.0 ? 1.0 : -1.0);
    return e * 0.5 + 0.5;
}

float3 ImpostorOctDecodeNormal(float2 e)
{
    e = e * 2.0 - 1.0;
    float3 n = float3(e.x, 1.0 - abs(e.x) - abs(e.y), e.y);
    float t = saturate(-n.y);
    n.xz += n.xz >= 0.0 ? -t : t;
    return normalize(n);
}

#endif
