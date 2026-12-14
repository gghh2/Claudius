// Forest light (AtmosphereRenderFeature): shadow-mapped volumetric in-scattering
// of the main light (sun by day, moon at night) in a ground haze that is dense
// under the canopy and thin over open ground.
//  Pass 0 (March)     : low-res raymarch, rgb = in-scattered light, a = transmittance.
//  Pass 1 (Temporal)  : reprojected history + neighbourhood clamp (hides the jitter).
//  Pass 2 (Composite) : upsampled onto the camera colour, "Blend One SrcAlpha".
// The canopy density / ground height map comes from ForestDensityMap (terrain trees).
// No keywords: the shadow map is sampled by hand (cascades, compare sampler).
Shader "Hidden/Claudius/Atmosphere/ForestLight"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

        float4x4 _AtmoInvVP;
        float4x4 _AtmoPrevVP;
        float4 _AtmoCamPos;          // xyz: camera, w: frame index

        float4 _ForestLightDir;      // xyz: towards the main light, w: shadow map available
        float4 _ForestLightColor;    // rgb: main light colour * strength
        float4 _ForestAmbient;       // rgb: ambient (sky) light scattered by the haze
        float4 _ForestMedium;        // x: base extinction (1/m), y: canopy extinction (1/m), z: 1 / haze height (1/m), w: lit fraction under canopy beyond the shadow map
        float4 _ForestMarch;         // x: steps, y: max distance (m), z: anisotropy g, w: forward lobe weight
        float4 _ForestTemporal;      // x: blend, y: history valid, z: min transmittance, w: unused
        float4 _ForestTexelSize;     // xy: 1 / low-res size, zw: low-res size

        float4 _AtmoForestMapST;     // uv = xz * xy + zw
        float4 _AtmoForestParams;    // x: map available

        TEXTURE2D(_AtmoForestMap);   // r: canopy density 0..1, g: ground height (m)
        TEXTURE2D(_ForestHistoryTex);

        float IGN(float2 pixel, float frame)
        {
            pixel += 5.588238 * fmod(frame, 64.0);
            return frac(52.9829189 * frac(0.06711056 * pixel.x + 0.00583715 * pixel.y));
        }

        float HG(float cosTheta, float g)
        {
            float g2 = g * g;
            return (1.0 - g2) / (4.0 * PI * pow(max(1.0 + g2 - 2.0 * g * cosTheta, 1.0e-4), 1.5));
        }

        // 1 = lit, 0 = shadowed, -1 = outside the shadow map.
        float MainShadow(float3 p)
        {
            float3 c0 = p - _CascadeShadowSplitSpheres0.xyz;
            float3 c1 = p - _CascadeShadowSplitSpheres1.xyz;
            float3 c2 = p - _CascadeShadowSplitSpheres2.xyz;
            float3 c3 = p - _CascadeShadowSplitSpheres3.xyz;
            float4 d2 = float4(dot(c0, c0), dot(c1, c1), dot(c2, c2), dot(c3, c3));
            float4 w = float4(d2 < _CascadeShadowSplitSphereRadii);
            w.yzw = saturate(w.yzw - w.xyz);
            int cascade = (int)(4.0 - dot(w, float4(4, 3, 2, 1)));
            if (cascade >= 4) return -1.0;
            float3 sc = mul(_MainLightWorldToShadow[cascade], float4(p, 1.0)).xyz;
            if (sc.z <= 0.0 || sc.z >= 1.0) return -1.0;
            return SAMPLE_TEXTURE2D_SHADOW(_MainLightShadowmapTexture, sampler_LinearClampCompare, sc);
        }

        float2 ForestAt(float3 p)
        {
            if (_AtmoForestParams.x < 0.5) return float2(0.0, 0.0);
            float2 uv = p.xz * _AtmoForestMapST.xy + _AtmoForestMapST.zw;
            return SAMPLE_TEXTURE2D_LOD(_AtmoForestMap, sampler_LinearClamp, uv, 0).rg;
        }

        float3 ViewDir(float2 uv)
        {
            float3 farWS = ComputeWorldSpacePosition(uv, UNITY_RAW_FAR_CLIP_VALUE, _AtmoInvVP);
            return normalize(farWS - _AtmoCamPos.xyz);
        }

        float RayLength(float2 uv, float3 camPos)
        {
            float rawDepth = SampleSceneDepth(uv);
        #if UNITY_REVERSED_Z
            bool sky = rawDepth <= 1.0e-6;
        #else
            bool sky = rawDepth >= 1.0 - 1.0e-6;
        #endif
            float maxDist = _ForestMarch.y;
            if (sky) return maxDist;
            float3 posWS = ComputeWorldSpacePosition(uv, rawDepth, _AtmoInvVP);
            return min(length(posWS - camPos), maxDist);
        }

        float4 FragMarch(Varyings input) : SV_Target
        {
            float2 uv = input.texcoord;
            float3 camPos = _AtmoCamPos.xyz;
            float3 dir = ViewDir(uv);
            float len = RayLength(uv, camPos);

            int steps = (int)_ForestMarch.x;
            float dt = len / steps;
            float t = dt * IGN(input.positionCS.xy, _AtmoCamPos.w);

            float cosTheta = dot(dir, _ForestLightDir.xyz);
            float phase = lerp(1.0 / (4.0 * PI), HG(cosTheta, _ForestMarch.z), _ForestMarch.w);
            float3 sunL = _ForestLightColor.rgb * phase;
            float3 ambL = _ForestAmbient.rgb / (4.0 * PI);
            bool useShadowMap = _ForestLightDir.w > 0.5;

            float3 scatter = 0.0;
            float trans = 1.0;
            [loop]
            for (int i = 0; i < steps; i++)
            {
                float3 p = camPos + dir * t;
                float2 forest = ForestAt(p);
                float h = max(p.y - forest.g, 0.0);
                float sigma = (_ForestMedium.x + _ForestMedium.y * forest.r) * exp(-h * _ForestMedium.z);

                if (sigma > 1.0e-6)
                {
                    float lit = useShadowMap ? MainShadow(p) : -1.0;
                    // Outside the shadow map: open ground is lit, canopy mostly shaded.
                    if (lit < 0.0) lit = lerp(1.0, _ForestMedium.w, forest.r);
                    float3 light = sunL * lit + ambL * (1.0 - 0.5 * forest.r);
                    float stepT = exp(-sigma * dt);
                    // Energy-conserving integration of the step (Hillaire 2015).
                    scatter += trans * light * (1.0 - stepT);
                    trans *= stepT;
                }
                t += dt;
            }
            // Opacity cap: scale the in-scattering with the transmittance it loses.
            float minTrans = _ForestTemporal.z;
            if (trans < minTrans)
            {
                scatter *= (1.0 - minTrans) / max(1.0 - trans, 1.0e-4);
                trans = minTrans;
            }
            return float4(scatter, trans);
        }

        // No history yet (first frame, or a one-off Camera.Render): a 3x3 tent blur
        // of the jittered march instead of the raw noise.
        float4 TentBlur(float2 uv, float2 texel)
        {
            float4 s = 0.0;
            [unroll]
            for (int y = -1; y <= 1; y++)
            {
                [unroll]
                for (int x = -1; x <= 1; x++)
                {
                    float w = (2.0 - abs(x)) * (2.0 - abs(y));
                    s += w * SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv + float2(x, y) * texel, 0);
                }
            }
            return s / 16.0;
        }

        float4 FragTemporal(Varyings input) : SV_Target
        {
            float2 uv = input.texcoord;
            float4 current = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv, 0);
            if (_ForestTemporal.y < 0.5) return TentBlur(uv, _ForestTexelSize.xy);

            float3 camPos = _AtmoCamPos.xyz;
            float3 wp = camPos + ViewDir(uv) * RayLength(uv, camPos);
            float2 prevUV = ComputeNormalizedDeviceCoordinates(wp, _AtmoPrevVP);
            if (any(prevUV < 0.0) || any(prevUV > 1.0)) return current;

            float4 history = SAMPLE_TEXTURE2D_LOD(_ForestHistoryTex, sampler_LinearClamp, prevUV, 0);
            float2 texel = _ForestTexelSize.xy;
            float4 mn = current, mx = current;
            [unroll]
            for (int y = -1; y <= 1; y++)
            {
                [unroll]
                for (int x = -1; x <= 1; x++)
                {
                    if (x == 0 && y == 0) continue;
                    float4 c = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_PointClamp, uv + float2(x, y) * texel, 0);
                    mn = min(mn, c);
                    mx = max(mx, c);
                }
            }
            history = clamp(history, mn, mx);
            return lerp(history, current, _ForestTemporal.x);
        }

        float4 FragComposite(Varyings input) : SV_Target
        {
            return SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, input.texcoord, 0);
        }
        ENDHLSL

        Pass
        {
            Name "ForestLightMarch"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FragMarch
            ENDHLSL
        }

        Pass
        {
            Name "ForestLightTemporal"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FragTemporal
            ENDHLSL
        }

        Pass
        {
            Name "ForestLightComposite"
            Blend One SrcAlpha
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FragComposite
            ENDHLSL
        }
    }
}
