// Claudius/WaterFoamPatchURP — white-water foam lying on the water surface
// (plunge pools, rapids around river rocks). One quad per patch, drawn just
// after the water (queue Transparent-5), fully procedural (no texture).
//
// Radial = 1: foam pushed outwards from the quad centre (plunge pool).
// Radial = 0: foam carried along the quad's local +Z (rapids, outflow).
// The quad's uv (0..1) gives the patch shape: an ellipse filling the quad.
Shader "Claudius/WaterFoamPatchURP"
{
    Properties
    {
        _FoamColor ("Foam Color", Color) = (0.9, 0.93, 0.93, 1)
        _Intensity ("Intensity", Range(0, 1)) = 0.85
        _Coverage ("Coverage", Range(0, 1)) = 0.55
        _NoiseScale ("Foam Cells Per Metre", Float) = 0.9
        _FlowSpeed ("Flow Speed (m/s)", Float) = 1.2
        [Toggle] _Radial ("Radial Outflow (pool)", Float) = 1
        _EdgeFalloff ("Edge Falloff", Range(0.05, 1)) = 0.45
        _SoftFade ("Soft Contact With Rocks (m)", Float) = 0.25
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent-5"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "FoamForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _FoamColor;
                half _Intensity;
                half _Coverage;
                float _NoiseScale;
                float _FlowSpeed;
                half _Radial;
                half _EdgeFalloff;
                float _SoftFade;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float2 uv         : TEXCOORD1;
                float4 screenPos  : TEXCOORD2;
                float4 flow       : TEXCOORD3; // xy: object +Z on the ground plane, zw: object centre xz
                float  fogFactor  : TEXCOORD4;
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
                OUT.uv = IN.uv;
                OUT.screenPos = ComputeScreenPos(p.positionCS);
                float3 fwd = TransformObjectToWorldDir(float3(0, 0, 1));
                float3 centre = TransformObjectToWorld(float3(0, 0, 0));
                OUT.flow = float4(normalize(fwd.xz + 1e-5), centre.xz);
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

            // Foam carried by a flow field: two phases blended so the texture never stretches.
            float FlowFoam(float2 xz, float2 dir, float t)
            {
                float cycle = 4.0;
                float ph0 = frac(t / cycle);
                float ph1 = frac(t / cycle + 0.5);
                float w = abs(ph0 * 2.0 - 1.0); // 1 when phase 0 restarts -> use phase 1
                float2 s = xz * _NoiseScale;
                float2 o0 = dir * ph0 * cycle * _FlowSpeed * _NoiseScale;
                float2 o1 = dir * ph1 * cycle * _FlowSpeed * _NoiseScale;
                float n0 = ValueNoise(s - o0) * 0.6 + ValueNoise((s - o0) * 2.6 + 9.1) * 0.4;
                float n1 = ValueNoise(s - o1 + 31.7) * 0.6 + ValueNoise((s - o1) * 2.6 + 54.3) * 0.4;
                return lerp(n0, n1, w);
            }

            half4 Frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);
                float t = _Time.y;

                float2 c = IN.uv * 2.0 - 1.0;
                float r = length(c);
                float2 radialDir = normalize(IN.positionWS.xz - IN.flow.zw + 1e-4);
                float2 dir = lerp(IN.flow.xy, radialDir, _Radial);

                float n = FlowFoam(IN.positionWS.xz, dir, t);
                float fine = ValueNoise(IN.positionWS.xz * _NoiseScale * 7.0 + dir * t * 3.0);

                // ellipse mask, ragged edge
                float mask = 1.0 - smoothstep(1.0 - _EdgeFalloff, 1.0, r + (n - 0.5) * 0.35);
                float threshold = lerp(0.85, 0.2, _Coverage * mask);
                float foam = smoothstep(threshold, threshold + 0.18, n) * mask;
                foam *= lerp(0.55, 1.0, fine);
                foam = max(foam, mask * mask * 0.18 * _Coverage); // milky water between the cells

                float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                half3 light = SampleSH(half3(0, 1, 0)) + mainLight.color * saturate(mainLight.direction.y)
                            * lerp(0.5h, 1.0h, mainLight.shadowAttenuation);
                half3 col = _FoamColor.rgb * light;

                float2 screenUV = IN.screenPos.xy / IN.screenPos.w;
                float sceneEye = LinearEyeDepth(SampleSceneDepth(screenUV), _ZBufferParams);
                half soft = saturate((sceneEye - IN.screenPos.w) / max(_SoftFade, 0.01));

                col = MixFog(col, IN.fogFactor);
                return half4(col, saturate(foam * _Intensity * soft));
            }
            ENDHLSL
        }
    }

    FallBack Off
}
