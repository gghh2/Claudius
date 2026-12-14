// Claudius — octahedral impostor (far LOD of trees, rocks and cliffs), baked by
// Tools/Claudius/Rendering/Bake Impostors (ImpostorBaker.cs).
//  - The mesh is a quad (4 vertices, uv 0..1) at the prefab root; the vertex shader turns it
//    into a camera-facing billboard covering the bounding sphere.
//  - The 3 frames closest to the view direction (hemi-octahedral grid) are reprojected per
//    pixel onto the billboard and blended.
//  - Lighting mimics Claudius/FoliageURP on foliage texels (wrap, translucency, per-instance
//    hue / dry / brightness variation, saturation) and a simple Lambert on bark / rock.
//    Night darkness comes from the main light colour and the ambient probe, like FoliageURP.
//  - Alpha cutout, LOD cross-fade dithering, cheap shadow caster, depth passes, fog.
// Sampler budget (D3D11 max 16): one shared sampler for both atlases.
Shader "Claudius/Impostor"
{
    Properties
    {
        [NoScaleOffset] _AlbedoAtlas ("Albedo atlas (A = coverage)", 2D) = "black" {}
        [NoScaleOffset] _DataAtlas ("Data atlas (RG normal, B depth, A foliage)", 2D) = "black" {}
        _Frames ("Frames per side", Float) = 12
        _ImpostorCenterRadius ("Bounding sphere (object space)", Vector) = (0, 1, 0, 1)
        _Cutoff ("Alpha cutoff", Range(0, 1)) = 0.5
        // Screen-relative heights (Unity LOD convention). Start: read by the editor LOD wiring.
        // Cull: LODGroup cull height, and lower bound of the far forest instances.
        _ImpostorLodStart ("LOD: impostor starts below (screen height)", Range(0.001, 0.5)) = 0.04
        _ImpostorLodCull ("LOD: impostor culled below (screen height)", Range(0.0001, 0.05)) = 0.0015
        // Set by FarForestRenderer on its instanced copies (0 = plain LOD use): an instance is
        // drawn only once its screen height drops below _FarForestHandoff, where the terrain's
        // LODGroup culls the last mesh LOD. _ImpostorLodSize = LODGroup.size of the prefab.
        [HideInInspector] _FarForestHandoff ("Far forest handoff (screen height)", Float) = 0
        [HideInInspector] _ImpostorLodSize ("LODGroup size", Float) = 1
        // Far forest copies: billboards grow with distance (up to 1 + this at 2 km) so that
        // crowns close the canopy gaps seen from afar (rainforest = continuous canopy).
        [HideInInspector] _FarForestGrow ("Far forest crown growth", Float) = 0

        [Header(Foliage look (copied from the FoliageURP material))]
        [MainColor] _BaseColor ("Teinte saine", Color) = (1, 1, 1, 1)
        _DryColor ("Teinte sèche", Color) = (1.0, 0.9, 0.62, 1)
        _DryAmount ("Variation sèche", Range(0, 1)) = 0.35
        _VariationScale ("Taille des taches de variation (m)", Float) = 14
        _HueColor ("Teinte alternative", Color) = (0.82, 0.92, 0.9, 1)
        _HueAmount ("Variation de teinte par instance", Range(0, 1)) = 0.5
        _BrightnessVariation ("Variation de luminosité par instance", Range(0, 0.6)) = 0.25
        _Brightness ("Luminosité", Range(0.3, 2)) = 1
        _Saturation ("Saturation", Range(0, 1.5)) = 1
        _Wrap ("Wrap lighting", Range(0, 1)) = 0.5
        _Translucency ("Translucidité", Range(0, 2)) = 0.35
        _AmbientBoost ("Boost ambiant (feuillage)", Range(0, 3)) = 1.1

        [Header(Non foliage)]
        _SolidAmbient ("Ambient (bark / rock)", Range(0, 3)) = 1
        _SolidBrightness ("Brightness (bark / rock)", Range(0.3, 2)) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "TransparentCutout" "Queue" = "AlphaTest" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" "DisableBatching" = "True" }
        Cull Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "ImpostorCommon.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float _Frames;
            float4 _ImpostorCenterRadius;
            half _Cutoff;
            half4 _BaseColor;
            half4 _DryColor;
            half _DryAmount;
            float _VariationScale;
            half4 _HueColor;
            half _HueAmount;
            half _BrightnessVariation;
            half _Brightness;
            half _Saturation;
            half _Wrap;
            half _Translucency;
            half _AmbientBoost;
            half _SolidAmbient;
            half _SolidBrightness;
            float _ImpostorLodCull;
            float _FarForestHandoff;
            float _ImpostorLodSize;
            float _FarForestGrow;
        CBUFFER_END

        // QualitySettings.lodBias, published by FarForestRenderer.
        float _ClaudiusLodBias;

        TEXTURE2D(_AlbedoAtlas);
        SAMPLER(sampler_AlbedoAtlas);
        TEXTURE2D(_DataAtlas);

        struct ImpostorAttributes
        {
            float4 positionOS : POSITION;
            float2 uv : TEXCOORD0;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        // Frames: xy / zw = grid coords of frames 0 and 1, frame2 = frame 2; weights in xyz.
        struct ImpostorFrames
        {
            float4 frames01;
            float2 frame2;
            float3 weights;
        };

        // Selects the 3 frames around a view direction (object space, towards the viewer).
        ImpostorFrames ImpostorSelectFrames(float3 viewDirOS)
        {
            float n1 = max(_Frames - 1.0, 1.0);
            float2 g = ImpostorHemiOctEncode(viewDirOS) * n1;
            float2 base = min(floor(g), n1 - 1.0);
            float2 f = g - base;
            ImpostorFrames r;
            if (f.x >= f.y)
            {
                r.frames01 = float4(base, base + float2(1, 0));
                r.weights = float3(1.0 - f.x, f.x - f.y, f.y);
            }
            else
            {
                r.frames01 = float4(base, base + float2(0, 1));
                r.weights = float3(1.0 - f.y, f.y - f.x, f.x);
            }
            r.frame2 = base + 1.0;
            return r;
        }

        // Camera-facing quad covering the bounding sphere. Returns the object-space position.
        float3 ImpostorBillboard(float2 uv, float3 viewDirOS)
        {
            float3 right, up;
            ImpostorFrameBasis(viewDirOS, right, up);
            float2 c = uv * 2.0 - 1.0;
            return _ImpostorCenterRadius.xyz + (c.x * right + c.y * up) * _ImpostorCenterRadius.w;
        }

        // Atlas uv of the point hit by the ray (positionOS, rayDirOS) in frame `frame`;
        // z = 1 inside the frame, 0 outside.
        float3 ImpostorFrameUV(float2 frame, float3 positionOS, float3 rayDirOS)
        {
            float n1 = max(_Frames - 1.0, 1.0);
            float3 dir = ImpostorHemiOctDecode(frame / n1);
            float3 right, up;
            ImpostorFrameBasis(dir, right, up);
            float3 p = positionOS - _ImpostorCenterRadius.xyz;
            float denom = dot(rayDirOS, dir);
            float t = -dot(p, dir) / (abs(denom) > 1e-4 ? denom : 1e-4);
            float3 q = p + t * rayDirOS;
            float2 uv = float2(dot(q, right), dot(q, up)) / (2.0 * _ImpostorCenterRadius.w) + 0.5;
            float inside = all(uv >= 0.0) && all(uv <= 1.0) ? 1.0 : 0.0;
            return float3((frame + saturate(uv)) / _Frames, inside);
        }

        struct ImpostorSample
        {
            half4 albedo;  // rgb linear, a = coverage
            half3 normalOS;
            half foliage;
        };

        ImpostorSample ImpostorSampleFrames(float4 frames01, float2 frame2, float3 weights, float3 positionOS, float3 rayDirOS, bool needData)
        {
            float3 uv0 = ImpostorFrameUV(frames01.xy, positionOS, rayDirOS);
            float3 uv1 = ImpostorFrameUV(frames01.zw, positionOS, rayDirOS);
            float3 uv2 = ImpostorFrameUV(frame2, positionOS, rayDirOS);
            half4 a0 = SAMPLE_TEXTURE2D(_AlbedoAtlas, sampler_AlbedoAtlas, uv0.xy) * uv0.z;
            half4 a1 = SAMPLE_TEXTURE2D(_AlbedoAtlas, sampler_AlbedoAtlas, uv1.xy) * uv1.z;
            half4 a2 = SAMPLE_TEXTURE2D(_AlbedoAtlas, sampler_AlbedoAtlas, uv2.xy) * uv2.z;
            ImpostorSample s;
            s.albedo = a0 * weights.x + a1 * weights.y + a2 * weights.z;
            s.normalOS = half3(0, 1, 0);
            s.foliage = 0;
            if (needData)
            {
                half4 d0 = SAMPLE_TEXTURE2D(_DataAtlas, sampler_AlbedoAtlas, uv0.xy);
                half4 d1 = SAMPLE_TEXTURE2D(_DataAtlas, sampler_AlbedoAtlas, uv1.xy);
                half4 d2 = SAMPLE_TEXTURE2D(_DataAtlas, sampler_AlbedoAtlas, uv2.xy);
                // Weight by coverage so empty texels of a frame do not pull the normal.
                float3 w = weights * float3(a0.a, a1.a, a2.a) + 1e-4;
                w /= (w.x + w.y + w.z);
                s.normalOS = (half3)normalize(ImpostorOctDecodeNormal(d0.rg) * w.x + ImpostorOctDecodeNormal(d1.rg) * w.y + ImpostorOctDecodeNormal(d2.rg) * w.z);
                s.foliage = d0.a * w.x + d1.a * w.y + d2.a * w.z;
                // Colour weighted by coverage too (empty texels were dilated, but stay faint).
                s.albedo.rgb = a0.rgb * w.x + a1.rgb * w.y + a2.rgb * w.z;
            }
            return s;
        }

        // Same per-instance variation as FoliageURP (keep in sync).
        half ImpostorDryFactor(float3 originWS)
        {
            float2 p = originWS.xz / max(_VariationScale, 0.01);
            float n = sin(p.x * 1.7 + sin(p.y * 1.3)) + sin(p.y * 1.9 + p.x * 0.7) + 0.5 * sin((p.x + p.y) * 3.1);
            return (half)saturate(n * 0.2 + 0.5) * _DryAmount;
        }

        half2 ImpostorInstanceVariation(float3 originWS)
        {
            float3 p = floor(originWS * 4.0);
            float h1 = frac(sin(dot(p, float3(12.9898, 78.233, 37.719))) * 43758.5453);
            float h2 = frac(sin(dot(p, float3(39.346, 11.135, 83.155))) * 24634.6345);
            float2 q = originWS.xz / max(_VariationScale * 2.3, 0.01);
            float patch = sin(q.x * 1.3 + sin(q.y * 0.9)) * 0.5 + 0.5;
            half hue = (half)saturate(lerp(h1, patch, 0.5)) * _HueAmount;
            half bright = (half)(1.0 + (h2 * 2.0 - 1.0) * _BrightnessVariation);
            return half2(hue, bright);
        }

        float3 ImpostorCameraOS()
        {
            return TransformWorldToObject(_WorldSpaceCameraPos);
        }

        // Far forest copies: draw position of a billboard vertex, scaled around the sphere centre
        // (the atlas is still sampled with the unscaled position: the crown image is magnified).
        float3 ImpostorFarGrow(float3 positionOS)
        {
            if (_FarForestGrow <= 0.0) return positionOS;
            float d = distance(TransformObjectToWorld(float3(0, 0, 0)), _WorldSpaceCameraPos);
            float grow = 1.0 + _FarForestGrow * saturate(d / 2000.0);
            return _ImpostorCenterRadius.xyz + (positionOS - _ImpostorCenterRadius.xyz) * grow;
        }

        // Far forest copies: collapse (degenerate quad) the instances the terrain still draws as
        // meshes, and the sub-pixel ones. Same screen-height measure as Unity's LODGroup.
        float4 ImpostorFarCull(float4 positionCS)
        {
            float4 result = positionCS;
            if (_FarForestHandoff > 0.0)
            {
                float3 axisX = TransformObjectToWorldDir(float3(1, 0, 0), false);
                float3 axisY = TransformObjectToWorldDir(float3(0, 1, 0), false);
                float scale = max(length(axisX), length(axisY));
                float d = max(distance(TransformObjectToWorld(float3(0, 0, 0)), _WorldSpaceCameraPos), 0.01);
                float height = _ImpostorLodSize * scale * GetViewToHClipMatrix()._m11 / (2.0 * d);
                height *= _ClaudiusLodBias > 0.0 ? _ClaudiusLodBias : 1.0;
                // 3 % overlap with the terrain's last mesh LOD: no gap, the double draw is hidden.
                if (height >= _FarForestHandoff * 1.03 || height < _ImpostorLodCull) result = float4(0, 0, 0, 1);
            }
            return result;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            #pragma multi_compile _ LOD_FADE_CROSSFADE

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionOS : TEXCOORD0;
                float3 rayDirOS : TEXCOORD1;
                float4 frames01 : TEXCOORD2;
                float4 frame2Fog : TEXCOORD3;   // xy = frame 2, z = fog factor, w = dry factor
                float3 weights : TEXCOORD4;
                half2 variation : TEXCOORD5;
                float3 positionWS : TEXCOORD6;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(ImpostorAttributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float3 camOS = ImpostorCameraOS();
                float3 viewDir = normalize(camOS - _ImpostorCenterRadius.xyz);
                float3 positionOS = ImpostorBillboard(v.uv, viewDir);
                ImpostorFrames f = ImpostorSelectFrames(viewDir);

                o.positionOS = positionOS;
                o.rayDirOS = positionOS - camOS;
                o.frames01 = f.frames01;
                o.weights = f.weights;
                o.positionWS = TransformObjectToWorld(ImpostorFarGrow(positionOS));
                o.positionCS = ImpostorFarCull(TransformWorldToHClip(o.positionWS));
                float3 originWS = TransformObjectToWorld(float3(0, 0, 0));
                o.frame2Fog = float4(f.frame2, ComputeFogFactor(o.positionCS.z), ImpostorDryFactor(originWS));
                o.variation = ImpostorInstanceVariation(originWS);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                ImpostorSample s = ImpostorSampleFrames(i.frames01, i.frame2Fog.xy, i.weights, i.positionOS, i.rayDirOS, true);
                clip(s.albedo.a - _Cutoff);
            #ifdef LOD_FADE_CROSSFADE
                LODFadeCrossFade(i.positionCS);
            #endif

                // Foliage: FoliageURP colour pipeline. Bark / rock: baked albedo as is.
                half3 tint = lerp(_BaseColor.rgb, _HueColor.rgb * _BaseColor.rgb, i.variation.x);
                half3 leaf = s.albedo.rgb * lerp(tint, _DryColor.rgb, i.frame2Fog.w) * i.variation.y;
                leaf = lerp(dot(leaf, half3(0.299, 0.587, 0.114)).xxx, leaf, _Saturation) * _Brightness;
                half3 solid = s.albedo.rgb * _SolidBrightness;
                half foliage = saturate(s.foliage);
                half3 albedo = lerp(solid, leaf, foliage);

                half3 n = normalize(TransformObjectToWorldNormal(s.normalOS));
                float4 shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                Light light = GetMainLight(shadowCoord);
                half atten = light.shadowAttenuation * light.distanceAttenuation;

                half ndl = dot(n, light.direction);
                half wrapAmount = _Wrap * foliage;
                half diffuse = saturate((ndl + wrapAmount) / (1.0 + wrapAmount));
                half3 viewDir = SafeNormalize(GetWorldSpaceViewDir(i.positionWS));
                half back = pow(saturate(dot(-viewDir, light.direction)), 4.0) * _Translucency * foliage;

                half3 direct = light.color * atten * (diffuse + back);
                half3 ambient = SampleSH(n) * lerp(_SolidAmbient, _AmbientBoost, foliage);
                half3 color = albedo * (direct + ambient);
                color = MixFog(color, i.frame2Fog.z);
                return half4(color, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
            #pragma multi_compile _ LOD_FADE_CROSSFADE

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"

            float3 _LightDirection;

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionOS : TEXCOORD0;
                float3 rayDirOS : TEXCOORD1;
                float4 frames01 : TEXCOORD2;
                float2 frame2 : TEXCOORD3;
                float3 weights : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            // Directional light only (the sun): the billboard faces the light and the rays are
            // parallel. Point / spot lights do not get impostor shadows (they are close-range).
            Varyings ShadowVert(ImpostorAttributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                float3 lightOS = normalize(mul((float3x3)GetWorldToObjectMatrix(), _LightDirection));
                float3 positionOS = ImpostorBillboard(v.uv, lightOS);
                ImpostorFrames f = ImpostorSelectFrames(lightOS);
                o.positionOS = positionOS;
                o.rayDirOS = -lightOS;
                o.frames01 = f.frames01;
                o.frame2 = f.frame2;
                o.weights = f.weights;
                float3 positionWS = TransformObjectToWorld(positionOS);
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, _LightDirection, _LightDirection));
            #if UNITY_REVERSED_Z
                positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #else
                positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #endif
                o.positionCS = positionCS;
                return o;
            }

            half4 ShadowFrag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                ImpostorSample s = ImpostorSampleFrames(i.frames01, i.frame2, i.weights, i.positionOS, i.rayDirOS, false);
                clip(s.albedo.a - _Cutoff);
            #ifdef LOD_FADE_CROSSFADE
                LODFadeCrossFade(i.positionCS);
            #endif
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
            #pragma multi_compile _ LOD_FADE_CROSSFADE

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionOS : TEXCOORD0;
                float3 rayDirOS : TEXCOORD1;
                float4 frames01 : TEXCOORD2;
                float2 frame2 : TEXCOORD3;
                float3 weights : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings DepthVert(ImpostorAttributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 camOS = ImpostorCameraOS();
                float3 viewDir = normalize(camOS - _ImpostorCenterRadius.xyz);
                float3 positionOS = ImpostorBillboard(v.uv, viewDir);
                ImpostorFrames f = ImpostorSelectFrames(viewDir);
                o.positionOS = positionOS;
                o.rayDirOS = positionOS - camOS;
                o.frames01 = f.frames01;
                o.frame2 = f.frame2;
                o.weights = f.weights;
                o.positionCS = ImpostorFarCull(TransformObjectToHClip(ImpostorFarGrow(positionOS)));
                return o;
            }

            half DepthFrag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                ImpostorSample s = ImpostorSampleFrames(i.frames01, i.frame2, i.weights, i.positionOS, i.rayDirOS, false);
                clip(s.albedo.a - _Cutoff);
            #ifdef LOD_FADE_CROSSFADE
                LODFadeCrossFade(i.positionCS);
            #endif
                return i.positionCS.z;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormalsOnly"
            Tags { "LightMode" = "DepthNormalsOnly" }
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthNormalsVert
            #pragma fragment DepthNormalsFrag
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
            #pragma multi_compile _ LOD_FADE_CROSSFADE

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionOS : TEXCOORD0;
                float3 rayDirOS : TEXCOORD1;
                float4 frames01 : TEXCOORD2;
                float2 frame2 : TEXCOORD3;
                float3 weights : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings DepthNormalsVert(ImpostorAttributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 camOS = ImpostorCameraOS();
                float3 viewDir = normalize(camOS - _ImpostorCenterRadius.xyz);
                float3 positionOS = ImpostorBillboard(v.uv, viewDir);
                ImpostorFrames f = ImpostorSelectFrames(viewDir);
                o.positionOS = positionOS;
                o.rayDirOS = positionOS - camOS;
                o.frames01 = f.frames01;
                o.frame2 = f.frame2;
                o.weights = f.weights;
                o.positionCS = ImpostorFarCull(TransformObjectToHClip(ImpostorFarGrow(positionOS)));
                return o;
            }

            half4 DepthNormalsFrag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                ImpostorSample s = ImpostorSampleFrames(i.frames01, i.frame2, i.weights, i.positionOS, i.rayDirOS, true);
                clip(s.albedo.a - _Cutoff);
            #ifdef LOD_FADE_CROSSFADE
                LODFadeCrossFade(i.positionCS);
            #endif
                return half4(normalize(TransformObjectToWorldNormal(s.normalOS)), 0.0);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
