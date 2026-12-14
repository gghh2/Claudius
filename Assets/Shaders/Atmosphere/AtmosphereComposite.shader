// Full-screen atmosphere composite (AtmosphereRenderFeature), after
// transparents and before post-processing:
//  - height-based aerial perspective whose colour is the sky behind each pixel,
//  - volumetric clouds (upsampled from the low-resolution cloud buffer),
//  - soft cloud shadows on the ground,
//  - sun shafts (light scattered around the sun, occluded by terrain and clouds).
// Pass 0 is drawn with "Blend One SrcAlpha": rgb = light added, a = how much
// of the scene colour survives. Passes 1-2 build the sun shafts at low res.
Shader "Hidden/Claudius/Atmosphere/Composite"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
        #include "AtmosphereCommon.hlsl"
        #include "AtmosphereClouds.hlsl"

        float4x4 _AtmoInvVP;
        float4 _AtmoCamPos;
        float4 _AtmoFogParams;  // x: extinction at base height (1/m), y: 1 / height falloff (1/m), z: base height (m), w: enabled
        float4 _AtmoFogFar;     // x: forced-fade start (m), y: forced-fade end (m), z: max fog opacity
        float4 _AtmoComposite;  // x: clouds enabled, y: cloud shadow strength, z: shafts enabled, w: daylight
        float4 _AtmoShafts;     // xy: sun screen uv, z: intensity, w: sun visible (on-screen factor)
        float4 _AtmoShaftParams;// x: decay, y: sample spread, z: sun radius in uv, w: aspect
        float4 _AtmoCloudLightDir;

        TEXTURE2D(_AtmoCloudTex);
        TEXTURE2D(_AtmoShaftTex);

        bool IsSkyDepth(float rawDepth)
        {
        #if UNITY_REVERSED_Z
            return rawDepth <= 1.0e-6;
        #else
            return rawDepth >= 1.0 - 1.0e-6;
        #endif
        }

        // Optical depth of exponential height fog between the camera and p.
        float FogOpticalDepth(float3 camPos, float3 p, float dist)
        {
            float invH = _AtmoFogParams.y;
            float h0 = _AtmoFogParams.z;
            float camH = max(camPos.y - h0, -200.0);
            float k = (p.y - camPos.y) * invH;
            float integral = abs(k) > 1.0e-3 ? (1.0 - exp(-k)) / k : 1.0 - 0.5 * k;
            return _AtmoFogParams.x * exp(-camH * invH) * dist * integral;
        }

        float4 FragComposite(Varyings input) : SV_Target
        {
            float2 uv = input.texcoord;
            float rawDepth = SampleSceneDepth(uv);
            float3 camPos = _AtmoCamPos.xyz;
            bool sky = IsSkyDepth(rawDepth);
            float3 farWS = ComputeWorldSpacePosition(uv, UNITY_RAW_FAR_CLIP_VALUE, _AtmoInvVP);
            float3 dir = normalize(farWS - camPos);

            float3 add = 0.0;
            float keep = 1.0;
            float dist = 1.0e7;

            if (!sky)
            {
                float3 posWS = ComputeWorldSpacePosition(uv, rawDepth, _AtmoInvVP);
                float3 toP = posWS - camPos;
                dist = length(toP);

                // Cloud shadow: coverage where the light ray crosses the middle of the layer.
                float shadow = 1.0;
                if (_AtmoComposite.x > 0.5 && _AtmoComposite.y > 0.0 && _AtmoCloudLightDir.y > 0.02)
                {
                    float midY = lerp(_CloudLayer.x, _CloudLayer.y, 0.35);
                    float3 q = posWS + _AtmoCloudLightDir.xyz * ((midY - posWS.y) / _AtmoCloudLightDir.y);
                    float dens = CloudDensity(q, false);
                    float thickness = (_CloudLayer.y - _CloudLayer.x) * 0.5;
                    float od = dens * _CloudShape.y * thickness * 0.15;
                    shadow = lerp(1.0, exp(-od), _AtmoComposite.y * saturate(_AtmoComposite.w));
                }

                float fog = 0.0;
                if (_AtmoFogParams.w > 0.5)
                {
                    fog = 1.0 - exp(-FogOpticalDepth(camPos, posWS, dist));
                    fog = max(fog, smoothstep(_AtmoFogFar.x, _AtmoFogFar.y, dist));
                    fog = min(fog, _AtmoFogFar.z);
                }
                // Blue-grey haze, reaching the horizon colour only where the forced far
                // fade makes the terrain meet the sky.
                float farBlend = smoothstep(_AtmoFogFar.x, _AtmoFogFar.y, dist);
                float3 fogColor = lerp(AtmoAerialColor(dir), AtmoHorizonColor(dir), farBlend);
                add = fogColor * fog;
                keep = shadow * (1.0 - fog);
            }

            if (_AtmoComposite.x > 0.5)
            {
                // Clouds are in front of the pixel only if the ray enters the layer before it.
                float tMin, tMax;
                if (CloudSlab(camPos, dir, tMin, tMax) && tMin < dist)
                {
                    float4 clouds = SAMPLE_TEXTURE2D_LOD(_AtmoCloudTex, sampler_LinearClamp, uv, 0);
                    add = add * clouds.a + clouds.rgb;
                    keep *= clouds.a;
                }
            }

            if (_AtmoComposite.z > 0.5)
            {
                float3 shafts = SAMPLE_TEXTURE2D_LOD(_AtmoShaftTex, sampler_LinearClamp, uv, 0).rgb;
                add += shafts * _AtmoShafts.z * _AtmoShafts.w;
            }

            return float4(add, keep);
        }

        // Shaft source: sky light near the sun that is not blocked by terrain or clouds.
        float4 FragShaftMask(Varyings input) : SV_Target
        {
            float2 uv = input.texcoord;
            float rawDepth = SampleSceneDepth(uv);
            if (!IsSkyDepth(rawDepth)) return 0.0;
            float transmittance = 1.0;
            if (_AtmoComposite.x > 0.5)
                transmittance = SAMPLE_TEXTURE2D_LOD(_AtmoCloudTex, sampler_LinearClamp, uv, 0).a;
            float2 d = (uv - _AtmoShafts.xy) * float2(_AtmoShaftParams.w, 1.0);
            float falloff = saturate(1.0 - length(d) / _AtmoShaftParams.z);
            falloff *= falloff;
            return float4(_AtmoSunColor.rgb * falloff * transmittance, 1.0);
        }

        // Radial blur towards the sun.
        float4 FragShaftBlur(Varyings input) : SV_Target
        {
            const int kSamples = 24;
            float2 uv = input.texcoord;
            float2 delta = (_AtmoShafts.xy - uv) * (_AtmoShaftParams.y / kSamples);
            float jitter = frac(52.9829189 * frac(dot(input.positionCS.xy, float2(0.06711056, 0.00583715))));
            uv += delta * jitter;
            float3 sum = 0.0;
            float weight = 1.0;
            float total = 0.0;
            [unroll]
            for (int i = 0; i < kSamples; i++)
            {
                sum += SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv, 0).rgb * weight;
                total += weight;
                weight *= _AtmoShaftParams.x;
                uv += delta;
            }
            return float4(sum / max(total, 1.0e-4), 1.0);
        }
        ENDHLSL

        Pass
        {
            Name "AtmosphereComposite"
            Blend One SrcAlpha, Zero One
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragComposite
            ENDHLSL
        }

        Pass
        {
            Name "ShaftMask"
            Blend Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragShaftMask
            ENDHLSL
        }

        Pass
        {
            Name "ShaftBlur"
            Blend Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragShaftBlur
            ENDHLSL
        }
    }
    Fallback Off
}
