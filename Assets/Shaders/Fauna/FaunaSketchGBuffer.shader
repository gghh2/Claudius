// Fauna notebook: offscreen "G-buffer" of a creature for the sketch composite.
// Driven only by FaunaSketchRenderer (CommandBuffer.DrawMesh with explicit
// matrices): no scene camera, no scene lighting, no URP includes.
//   Pass 0: view-space normal (xy, encoded) + linear depth + coverage.
//   Pass 1: albedo (base map * base color) + coverage.
Shader "Hidden/Claudius/FaunaSketchGBuffer"
{
    Properties
    {
        _BaseMap ("Base Map", 2D) = "white" {}
        _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        Cull Off
        ZWrite On
        ZTest LEqual

        HLSLINCLUDE
        float4x4 _SketchM;
        float4x4 _SketchV;
        float4x4 _SketchP;
        float _SketchNear;
        float _SketchFar;

        sampler2D _BaseMap;
        float4 _BaseMap_ST;
        float4 _BaseColor;

        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS : NORMAL;
            float2 uv : TEXCOORD0;
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float3 normalVS : TEXCOORD0;
            float depth : TEXCOORD1;
            float2 uv : TEXCOORD2;
        };

        Varyings Vert(Attributes input)
        {
            Varyings o;
            float4 positionWS = mul(_SketchM, float4(input.positionOS.xyz, 1.0));
            float4 positionVS = mul(_SketchV, positionWS);
            o.positionCS = mul(_SketchP, positionVS);
            o.normalVS = mul((float3x3)_SketchV, mul((float3x3)_SketchM, input.normalOS));
            o.depth = saturate((-positionVS.z - _SketchNear) / max(0.001, _SketchFar - _SketchNear));
            o.uv = input.uv * _BaseMap_ST.xy + _BaseMap_ST.zw;
            return o;
        }
        ENDHLSL

        Pass
        {
            Name "NormalDepth"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            float4 Frag(Varyings input) : SV_Target
            {
                float3 n = normalize(input.normalVS);
                // Back faces seen through holes of the mesh: face the viewer.
                if (n.z < 0.0) n = -n;
                return float4(n.xy * 0.5 + 0.5, input.depth, 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Albedo"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            float4 Frag(Varyings input) : SV_Target
            {
                float3 albedo = tex2D(_BaseMap, input.uv).rgb * _BaseColor.rgb;
                return float4(albedo, 1.0);
            }
            ENDHLSL
        }
    }
}
