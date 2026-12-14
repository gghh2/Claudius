// Claudius/WetRockStreakURP — darkens the cliff behind and around a waterfall
// (wet rock, with a mossy green fringe on the edges). Multiplicative blend on a
// ribbon laid just off the face (same mesh contract as Claudius/WaterfallURP:
// uv0.x across 0..1, uv0.y lip 0 .. pool 1). Procedural, no texture, no sampler.
Shader "Claudius/WetRockStreakURP"
{
    Properties
    {
        _WetColor ("Wet Rock Multiplier", Color) = (0.42, 0.42, 0.40, 1)
        _MossColor ("Moss Fringe Multiplier", Color) = (0.55, 0.75, 0.38, 1)
        _MossWidth ("Moss Fringe Width", Range(0, 0.5)) = 0.22
        _NoiseScale ("Noise Scale (1/m)", Float) = 0.35
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent-20"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "WetForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend DstColor Zero
            ZWrite Off
            Cull Off
            Offset -2, -2

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _WetColor;
                half4 _MossColor;
                half _MossWidth;
                float _NoiseScale;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv0        : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float2 uv         : TEXCOORD1;
                float  fogFactor  : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                VertexPositionInputs p = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = p.positionCS;
                OUT.positionWS = p.positionWS;
                OUT.uv = IN.uv0;
                OUT.fogFactor = ComputeFogFactor(p.positionCS.z);
                return OUT;
            }

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float ValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i);
                float b = Hash21(i + float2(1, 0));
                float c = Hash21(i + float2(0, 1));
                float d = Hash21(i + float2(1, 1));
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            half4 Frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);
                float3 w = IN.positionWS * _NoiseScale;
                float n = ValueNoise(w.xy + w.z * 0.7) * 0.6 + ValueNoise(w.zy * 2.7 + 13.1) * 0.4;

                float edge = min(IN.uv.x, 1.0 - IN.uv.x) * 2.0;     // 0 on the sides, 1 in the middle
                edge += (n - 0.5) * 0.5;
                float top = smoothstep(0.0, 0.06, IN.uv.y);
                float wet = smoothstep(0.0, 0.35, edge) * top;
                float moss = smoothstep(0.0, _MossWidth, edge) * (1.0 - smoothstep(_MossWidth, _MossWidth * 2.2, edge)) * top;

                half3 mul = lerp(half3(1, 1, 1), _WetColor.rgb, wet);
                mul = lerp(mul, _MossColor.rgb, moss * 0.8);
                // fog: no darkening far away (the fogged colour must stay as it is)
                #if defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2)
                    mul = lerp(half3(1, 1, 1), mul, ComputeFogIntensity(IN.fogFactor));
                #endif
                return half4(mul, 1);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
