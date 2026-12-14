// Raymarched volumetric clouds, rendered at reduced resolution by
// AtmosphereRenderFeature. Pass 0 marches the cloud layer (jittered every
// frame), pass 1 accumulates it temporally with the previous frame.
Shader "Hidden/Claudius/Atmosphere/Clouds"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off Blend Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
        #include "AtmosphereCommon.hlsl"
        #include "AtmosphereClouds.hlsl"

        float4x4 _AtmoInvVP;
        float4x4 _AtmoPrevVP;
        float4 _AtmoCamPos;        // xyz camera position, w frame index
        float4 _CloudMarch;        // x: steps, y: light steps, z: light step length (m), w: aerial perspective density (1/m)
        float4 _CloudTemporal;     // x: blend of the new frame, y: history valid
        float4 _AtmoCloudLightDir; // xyz towards the light lighting the clouds (sun or moon)
        float4 _AtmoCloudLightColor;
        float4 _AtmoCloudAmbientTop;
        float4 _AtmoCloudAmbientBottom;

        float4 _CloudTexelSize;
        TEXTURE2D(_CloudHistoryTex);

        float3 ViewDirFromUV(float2 uv)
        {
            float3 farWS = ComputeWorldSpacePosition(uv, UNITY_RAW_FAR_CLIP_VALUE, _AtmoInvVP);
            return normalize(farWS - _AtmoCamPos.xyz);
        }

        float IGN(float2 pixel, float frame)
        {
            pixel += 5.588238 * fmod(frame, 64.0);
            return frac(52.9829189 * frac(0.06711056 * pixel.x + 0.00583715 * pixel.y));
        }

        float HenyeyGreenstein(float cosTheta, float g)
        {
            float g2 = g * g;
            return (1.0 - g2) / (4.0 * PI * pow(max(1.0 + g2 - 2.0 * g * cosTheta, 1.0e-4), 1.5));
        }

        float LightOpticalDepth(float3 p, float3 lightDir)
        {
            int steps = (int)_CloudMarch.y;
            float stepLen = _CloudMarch.z;
            float od = 0.0;
            float t = 0.0;
            for (int j = 0; j < steps; j++)
            {
                float len = stepLen * (1.0 + j * 0.6);
                t += len * 0.5;
                od += CloudDensity(p + lightDir * t, false) * len;
                t += len * 0.5;
            }
            return od * _CloudShape.y;
        }

        float4 FragMarch(Varyings input) : SV_Target
        {
            float2 uv = input.texcoord;
            float3 camPos = _AtmoCamPos.xyz;
            float3 dir = ViewDirFromUV(uv);

            float tMin, tMax;
            if (!CloudSlab(camPos, dir, tMin, tMax)) return float4(0, 0, 0, 1);

            // Path length inside the layer drives the step count (grazing rays are long).
            float pathLen = tMax - tMin;
            int steps = (int)lerp(_CloudMarch.x * 0.5, _CloudMarch.x, saturate(pathLen / 6000.0));
            float stepLen = pathLen / steps;
            float t = tMin + stepLen * IGN(input.positionCS.xy, _AtmoCamPos.w);

            float3 lightDir = _AtmoCloudLightDir.xyz;
            float cosTheta = dot(dir, lightDir);
            float phase = lerp(HenyeyGreenstein(cosTheta, -0.2), HenyeyGreenstein(cosTheta, 0.7), 0.55) * 4.0 * PI;
            phase = max(phase, 0.6);
            float extinction = _CloudShape.y;

            float transmittance = 1.0;
            float3 scattered = 0.0;
            float depthSum = 0.0;
            float weightSum = 0.0;

            [loop]
            for (int s = 0; s < steps; s++)
            {
                float3 p = camPos + dir * t;
                float density = CloudDensity(p, true);
                if (density > 0.002)
                {
                    float sigma = density * extinction;
                    float lightOD = LightOpticalDepth(p, lightDir);
                    // Beer + a softer multiple-scattering lobe, powder darkening on edges.
                    float beer = exp(-lightOD) + 0.35 * exp(-lightOD * 0.2);
                    float powder = 1.0 - 0.6 * exp(-sigma * 120.0);
                    float hf = CloudHeightFraction(p.y);
                    float3 ambient = lerp(_AtmoCloudAmbientBottom.rgb, _AtmoCloudAmbientTop.rgb, hf) * _CloudWeather.z;
                    float3 S = (_AtmoCloudLightColor.rgb * beer * phase * powder + ambient) * sigma;
                    float stepT = exp(-sigma * stepLen);
                    scattered += transmittance * (S - S * stepT) / max(sigma, 1.0e-7);
                    float w = transmittance * (1.0 - stepT);
                    depthSum += t * w;
                    weightSum += w;
                    transmittance *= stepT;
                    if (transmittance < 0.01) break;
                }
                t += stepLen;
            }

            if (transmittance < 0.01) transmittance = 0.0;

            // Aerial perspective: far clouds dissolve into the horizon colour.
            float dist = weightSum > 0.0 ? depthSum / weightSum : tMin;
            float fade = 1.0 - exp(-dist * _CloudMarch.w);
            float3 horizon = AtmoHorizonColor(dir);
            scattered = lerp(scattered, horizon * (1.0 - transmittance), fade);
            return float4(scattered, transmittance);
        }

        float4 FragTemporal(Varyings input) : SV_Target
        {
            float2 uv = input.texcoord;
            // The jittered march is spatially noisy (IGN pattern); accumulate a tent-filtered
            // version of it so a rejected or freshly reset history never shows the dither.
            float2 texel = _CloudTexelSize.xy;
            float4 current = 0.0;
            float4 mn = 1.0e5, mx = -1.0e5;
            [unroll]
            for (int y = -1; y <= 1; y++)
            {
                [unroll]
                for (int x = -1; x <= 1; x++)
                {
                    float4 c = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_PointClamp, uv + float2(x, y) * texel, 0);
                    current += c * ((2.0 - abs(x)) * (2.0 - abs(y)));
                    mn = min(mn, c);
                    mx = max(mx, c);
                }
            }
            current /= 16.0;
            if (_CloudTemporal.y < 0.5) return current;

            float3 camPos = _AtmoCamPos.xyz;
            float3 dir = ViewDirFromUV(uv);
            float tMin, tMax;
            if (!CloudSlab(camPos, dir, tMin, tMax)) return current;

            float3 wp = camPos + dir * (tMin + min(tMax - tMin, 600.0));
            float2 prevUV = ComputeNormalizedDeviceCoordinates(wp, _AtmoPrevVP);
            if (any(prevUV < 0.0) || any(prevUV > 1.0)) return current;

            float4 history = SAMPLE_TEXTURE2D_LOD(_CloudHistoryTex, sampler_LinearClamp, prevUV, 0);

            // Clamp the history to the raw neighbourhood range (limits ghosting).
            history = clamp(history, mn, mx);
            return lerp(history, current, _CloudTemporal.x);
        }
        ENDHLSL

        Pass
        {
            Name "CloudMarch"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragMarch
            ENDHLSL
        }

        Pass
        {
            Name "CloudTemporal"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragTemporal
            ENDHLSL
        }
    }
    Fallback Off
}
