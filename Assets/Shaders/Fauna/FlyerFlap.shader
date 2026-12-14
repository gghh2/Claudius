// Flying fauna (birds, pterosaurs): static mesh whose wings are flapped in the vertex shader.
// Object space: +Z forward, +Y up, wings along +/-X (|x| > _ShoulderX bends, tips at _HalfSpan).
// Per instance (GPU instancing or MaterialPropertyBlock): _FlapParams = (phase rad, amplitude 0-1, fold 0-1, unused).
// Lit: main light + shadows, ambient SH, back-light translucency for the wing membranes, fog.
Shader "Claudius/Fauna/FlyerFlap"
{
    Properties
    {
        _BaseMap ("Base Map", 2D) = "white" {}
        _BaseColor ("Base Colour", Color) = (1, 1, 1, 1)
        [Toggle] _UseVertexColor ("Use Vertex Colour (placeholders)", Float) = 1
        _Translucency ("Membrane Translucency", Range(0, 1)) = 0.35
        _Smoothness ("Sheen", Range(0, 1)) = 0.15
        [Header(Wings)]
        _ShoulderX ("Shoulder |x| (m)", Float) = 0.035
        _HalfSpan ("Wing Tip |x| (m)", Float) = 0.35
        _FlapAngle ("Stroke Amplitude (deg)", Float) = 50
        _TipLag ("Tip Phase Lag (rad)", Float) = 0.7
        _BodyBob ("Body Bob (m)", Float) = 0.01
        _GlideDihedral ("Glide Dihedral (deg)", Float) = 4
        [HideInInspector] _FlapParams ("Flap Params", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half _UseVertexColor;
            half _Translucency;
            half _Smoothness;
            float _ShoulderX;
            float _HalfSpan;
            float _FlapAngle;
            float _TipLag;
            float _BodyBob;
            float _GlideDihedral;
        CBUFFER_END

        UNITY_INSTANCING_BUFFER_START(FlyerProps)
            UNITY_DEFINE_INSTANCED_PROP(float4, _FlapParams)
        UNITY_INSTANCING_BUFFER_END(FlyerProps)

        // Bends the wings: each wing vertex rotates about the body axis (Z) by an angle that grows
        // and lags towards the tip; folding shortens and sweeps the wings back along the body.
        void FlapVertex(inout float3 p, inout float3 n)
        {
            float4 fp = UNITY_ACCESS_INSTANCED_PROP(FlyerProps, _FlapParams);
            float side = p.x >= 0 ? 1.0 : -1.0;
            float d = max(abs(p.x) - _ShoulderX, 0.0);
            float span = max(_HalfSpan - _ShoulderX, 1e-3);
            float w = saturate(d / span);
            float fold = fp.z;

            float stroke = sin(fp.x - _TipLag * w) * fp.y * _FlapAngle * (0.55 + 0.45 * w);
            float ang = radians(_GlideDihedral * (1.0 - fold) - 18.0 * fold + stroke);
            float dFold = d * lerp(1.0, 0.3, fold);
            float c = cos(ang), s = sin(ang);

            p.z -= fold * d * 0.55;
            p.y += dFold * s;
            if (d > 0.0) p.x = side * (_ShoulderX + dFold * c);
            p.y -= sin(fp.x) * fp.y * _BodyBob * (1.0 - w);

            float a2 = side * ang * saturate(d / (0.1 * span));
            float ca = cos(a2), sa = sin(a2);
            n.xy = float2(n.x * ca - n.y * sa, n.x * sa + n.y * ca);
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                half4 color : TEXCOORD3;
                half fog : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings Vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                float3 p = v.positionOS.xyz;
                float3 n = v.normalOS;
                FlapVertex(p, n);
                o.positionWS = TransformObjectToWorld(p);
                o.normalWS = TransformObjectToWorldNormal(n);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                half3 vc = SRGBToLinear(v.color.rgb);
                o.color = half4(lerp(half3(1, 1, 1), vc, _UseVertexColor), 1);
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 Frag(Varyings i, bool front : SV_IsFrontFace) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                half3 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).rgb * _BaseColor.rgb * i.color.rgb;
                float3 N = normalize(i.normalWS) * (front ? 1.0 : -1.0);
                Light light = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half ndl = dot(N, light.direction);
                half atten = light.shadowAttenuation * light.distanceAttenuation;
                half diffuse = saturate(ndl);
                half transl = saturate(-ndl) * _Translucency;         // sun through the membrane
                float3 V = normalize(GetWorldSpaceViewDir(i.positionWS));
                half sheen = pow(saturate(dot(N, normalize(light.direction + V))), 24.0) * _Smoothness;
                half3 color = albedo * (light.color * (diffuse + transl) * atten + SampleSH(N)) + light.color * sheen * atten;
                color = MixFog(color, i.fog);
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
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float4 ShadowVert(Attributes v) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(v);
                float3 p = v.positionOS.xyz;
                float3 n = v.normalOS;
                FlapVertex(p, n);
                float3 positionWS = TransformObjectToWorld(p);
                float3 normalWS = TransformObjectToWorldNormal(n);
            #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                float3 lightDir = normalize(_LightPosition - positionWS);
            #else
                float3 lightDir = _LightDirection;
            #endif
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDir));
            #if UNITY_REVERSED_Z
                positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #else
                positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #endif
                return positionCS;
            }

            half4 ShadowFrag() : SV_Target { return 0; }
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

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float4 DepthVert(Attributes v) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(v);
                float3 p = v.positionOS.xyz;
                float3 n = v.normalOS;
                FlapVertex(p, n);
                return TransformObjectToHClip(p);
            }

            half DepthFrag() : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthNormalsVert
            #pragma fragment DepthNormalsFrag
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
            };

            Varyings DepthNormalsVert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                float3 p = v.positionOS.xyz;
                float3 n = v.normalOS;
                FlapVertex(p, n);
                o.positionCS = TransformObjectToHClip(p);
                o.normalWS = TransformObjectToWorldNormal(n);
                return o;
            }

            half4 DepthNormalsFrag(Varyings i) : SV_Target
            {
                return half4(NormalizeNormalPerPixel(i.normalWS), 0.0);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
