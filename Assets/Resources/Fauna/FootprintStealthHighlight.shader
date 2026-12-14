// Stealth mode highlight for creature footprints (StealthMode / StealthHighlightPass).
// Drawn with CommandBuffer.DrawMesh on the shared footprint quad, after the transparents,
// before the fauna rims. Additive soft glow shaped by the print texture alpha.
// Per draw (MaterialPropertyBlock): _MainTex (print texture), _Color (rgb = species colour,
// a = freshness: recent prints brighter). Per frame (material): _Intensity (mode fade) and
// _StealthCenterRadius (fade at the edge of the highlight radius).
// In Resources/ so it ships in builds (loaded with Resources.Load).
Shader "Hidden/Claudius/FootprintStealthHighlight"
{
    Properties
    {
        _MainTex ("Print (alpha = shape)", 2D) = "white" {}
        _Color ("Color (a = freshness)", Color) = (1, 0.78, 0.42, 1)
        _Intensity ("Intensity", Float) = 1
        _StealthCenterRadius ("Center (xyz) / radius (w)", Vector) = (0, 0, 0, 30)
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Overlay" }

        Pass
        {
            Name "Print"
            ZTest LEqual
            ZWrite Off
            Cull Off
            Offset -2, -2
            Blend One One

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _Color;
                float _Intensity;
                float4 _StealthCenterRadius;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
            };

            Varyings vert(Attributes input)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(input.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.uv = input.uv;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half shape = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).a;
                // Soft oval halo around the print, so even a faint print reads from afar.
                float2 c = i.uv * 2.0 - 1.0;
                half halo = (half)saturate(1.0 - dot(c, c)) * 0.25h;
                float d = distance(i.positionWS, _StealthCenterRadius.xyz);
                half fade = 1.0h - (half)smoothstep(_StealthCenterRadius.w * 0.7, _StealthCenterRadius.w, d);
                half k = (shape * 0.75h + halo) * _Color.a * fade * (half)_Intensity;
                return half4(_Color.rgb * k, 0.0h);
            }
            ENDHLSL
        }
    }
}
