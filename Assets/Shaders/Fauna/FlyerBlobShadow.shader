// Soft ground shadow under a big flyer beyond the shadow-map distance (drawn instanced on a flat quad).
// Per instance: _BlobParams.x = opacity.
Shader "Claudius/Fauna/FlyerBlobShadow"
{
    Properties
    {
        _Color ("Shadow Colour", Color) = (0.02, 0.025, 0.03, 1)
        _Softness ("Edge Softness", Range(0.05, 1)) = 0.7
        [HideInInspector] _BlobParams ("Blob Params", Vector) = (0.5, 0, 0, 0)
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-10" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        Pass
        {
            Name "Blob"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            Offset -2, -2

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _Softness;
            CBUFFER_END

            UNITY_INSTANCING_BUFFER_START(BlobProps)
                UNITY_DEFINE_INSTANCED_PROP(float4, _BlobParams)
            UNITY_INSTANCING_BUFFER_END(BlobProps)

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half alpha : TEXCOORD1;
                half fog : TEXCOORD2;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv * 2.0 - 1.0;
                o.alpha = UNITY_ACCESS_INSTANCED_PROP(BlobProps, _BlobParams).x;
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half r = length(i.uv);
                half a = (1.0 - smoothstep(1.0 - _Softness, 1.0, r)) * i.alpha * _Color.a;
                a *= ComputeFogIntensity(i.fog);
                return half4(_Color.rgb, a);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
