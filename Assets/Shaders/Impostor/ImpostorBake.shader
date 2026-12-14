// Claudius — editor-only shader used by ImpostorBaker to capture one impostor frame.
// Drawn with CommandBuffer.DrawMesh outside of any camera: "world" space here is the
// prefab root space, _ImpostorBakeVP the orthographic view-projection of the frame.
// MRT 0: albedo (sRGB-encoded by hand: the target is linear) + coverage.
// MRT 1: RG = octahedral object-space normal, B = depth across the bounding sphere,
//        A = foliage mask (1 = Claudius/FoliageURP surface, 0 = bark / rock / Lit).
Shader "Hidden/Claudius/ImpostorBake"
{
    Properties
    {
        _BaseMap ("Albedo", 2D) = "white" {}
        _BaseColor ("Color", Color) = (1, 1, 1, 1)
        _Cutoff ("Cutoff", Float) = 0.5
        _ClipEnabled ("Alpha clip", Float) = 1
        _IsFoliage ("Foliage", Float) = 0
        _NormalUp ("Normal up", Float) = 0
        _RootDarken ("Root darken", Float) = 0
        _RootHeight ("Root height", Float) = 0.5
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        Pass
        {
            Cull Off
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
            #include "ImpostorCommon.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            float4 _BaseMap_ST;
            float4 _BaseColor;
            float _Cutoff;
            float _ClipEnabled;
            float _IsFoliage;
            float _NormalUp;
            float _RootDarken;
            float _RootHeight;

            float4x4 _ImpostorBakeVP;
            float4 _ImpostorBakeDir;          // xyz = frame direction (towards viewer)
            float4 _ImpostorBakeCenterRadius; // xyz = sphere center, w = radius

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float root : TEXCOORD3;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = mul(_ImpostorBakeVP, float4(o.positionWS, 1.0));
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = v.uv * _BaseMap_ST.xy + _BaseMap_ST.zw;
                // Same root darkening as FoliageURP (mesh space height).
                o.root = lerp(1.0 - _RootDarken, 1.0, saturate(v.positionOS.y / max(_RootHeight, 0.001)));
                return o;
            }

            void Frag(Varyings i, out float4 albedoOut : SV_Target0, out float4 dataOut : SV_Target1)
            {
                // Mip 0: a frame is only ~128-256 px, so automatic mips would pick tiny levels where
                // leaf colour is averaged with the (often white) transparent texels of the leaf
                // texture -> pale grey canopies. The atlas mips do the averaging afterwards.
                float4 tex = SAMPLE_TEXTURE2D_LOD(_BaseMap, sampler_BaseMap, i.uv, 0);
                float a = tex.a * _BaseColor.a;
                if (_ClipEnabled > 0.5) clip(a - _Cutoff);

                // Foliage: raw texture (FoliageURP tints per instance at runtime, the impostor too).
                float3 albedo = _IsFoliage > 0.5 ? tex.rgb * i.root : tex.rgb * _BaseColor.rgb;

                float3 dir = _ImpostorBakeDir.xyz;
                float3 n = normalize(i.normalWS);
                n = dot(n, dir) < 0.0 ? -n : n; // two-sided like FoliageURP (VFACE is unreliable here)
                if (_IsFoliage > 0.5) n = normalize(lerp(n, float3(0, 1, 0), _NormalUp));

                float depth = dot(i.positionWS - _ImpostorBakeCenterRadius.xyz, dir) / max(_ImpostorBakeCenterRadius.w, 1e-4);
                albedoOut = float4(LinearToSRGB(saturate(albedo)), 1.0);
                dataOut = float4(ImpostorOctEncodeNormal(n), saturate(depth * 0.5 + 0.5), _IsFoliage > 0.5 ? 1.0 : 0.0);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
