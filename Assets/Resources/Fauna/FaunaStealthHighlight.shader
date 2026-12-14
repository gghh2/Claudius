// Stealth mode highlight for nearby fauna (StealthMode / StealthHighlightPass).
// Drawn per creature renderer with CommandBuffer.DrawRenderer, after the transparents:
//  pass 0 "Rim"      : soft fresnel rim on the visible parts; marks them in stencil bit 64.
//  pass 1 "Occluded" : translucent silhouette where the creature is hidden by the scene
//                      (ZTest Greater), never over its own visible parts (stencil != 64),
//                      and each pixel once (stencil replace, no double blending).
// Faded out at the edge of the highlight radius (_StealthCenterRadius, set per material).
// In Resources/ so it ships in builds (loaded with Resources.Load).
Shader "Hidden/Claudius/FaunaStealthHighlight"
{
    Properties
    {
        _Color ("Color", Color) = (1, 0.78, 0.42, 1)
        _Intensity ("Intensity", Float) = 1
        _StealthCenterRadius ("Center (xyz) / radius (w)", Vector) = (0, 0, 0, 30)
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Overlay" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _Color;
            float _Intensity;
            float4 _StealthCenterRadius;
        CBUFFER_END

        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS   : NORMAL;
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float3 normalWS   : TEXCOORD0;
            float3 positionWS : TEXCOORD1;
        };

        Varyings vert(Attributes input)
        {
            Varyings o;
            VertexPositionInputs p = GetVertexPositionInputs(input.positionOS.xyz);
            o.positionCS = p.positionCS;
            o.positionWS = p.positionWS;
            o.normalWS = TransformObjectToWorldNormal(input.normalOS);
            return o;
        }

        half DistanceFade(float3 positionWS)
        {
            float d = distance(positionWS, _StealthCenterRadius.xyz);
            return 1.0h - (half)smoothstep(_StealthCenterRadius.w * 0.7, _StealthCenterRadius.w, d);
        }

        half Fresnel(Varyings i)
        {
            float3 v = normalize(_WorldSpaceCameraPos - i.positionWS);
            half ndv = (half)saturate(abs(dot(normalize(i.normalWS), v)));
            return pow(1.0h - ndv, 2.5h);
        }
        ENDHLSL

        Pass
        {
            Name "Rim"
            ZTest LEqual
            ZWrite Off
            Cull Back
            Offset -1, -1
            Blend One One
            Stencil { Ref 64 ReadMask 64 WriteMask 64 Comp Always Pass Replace }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            half4 frag(Varyings i) : SV_Target
            {
                half f = Fresnel(i) * DistanceFade(i.positionWS) * (half)_Intensity;
                return half4(_Color.rgb * f * 0.9h, 0.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Occluded"
            ZTest Greater
            ZWrite Off
            Cull Back
            Blend SrcAlpha OneMinusSrcAlpha
            Stencil { Ref 64 ReadMask 64 WriteMask 64 Comp NotEqual Pass Replace }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            half4 frag(Varyings i) : SV_Target
            {
                half a = (0.2h + 0.55h * Fresnel(i)) * DistanceFade(i.positionWS) * (half)_Intensity;
                return half4(_Color.rgb, saturate(a));
            }
            ENDHLSL
        }
    }
}
