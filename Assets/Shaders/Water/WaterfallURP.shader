// Claudius/WaterfallURP — falling water sheet (URP 17, forward, transparent).
//
// Mesh contract (built by WaterfallSheetMesh):
//   uv0.x  0..1 across the strip,  uv0.y  0 at the lip .. 1 at the pool
//   uv1.x  across position in metres, uv1.y  travel time of the water from the lip (s)
//   color.a  extra alpha (fades the first and last rows)
// The streak noise is sampled at (across, travelTime - time): every feature moves
// exactly like the water, slow and short at the lip, fast and stretched lower down.
// Fully procedural: no texture, only the camera depth texture (soft intersections).
Shader "Claudius/WaterfallURP"
{
    Properties
    {
        [Header(Colour)]
        _WaterColor ("Water Color", Color) = (0.42, 0.56, 0.55, 1)
        _FoamColor ("Foam Color", Color) = (0.93, 0.95, 0.95, 1)
        _Opacity ("Opacity", Range(0, 1)) = 0.85
        _LipClarity ("Glassy Lip (less foam at the top)", Range(0, 1)) = 0.6

        [Header(Streaks)]
        _StreakAcross ("Streaks Per Metre (across)", Float) = 1.4
        _StreakAlong ("Streak Frequency Along (1/s)", Float) = 1.6
        _FlowSpeed ("Flow Speed Multiplier", Float) = 1
        _Breakup ("Bottom Breakup", Range(0, 1)) = 0.55
        _EdgeSoftness ("Edge Softness", Range(0.01, 0.5)) = 0.18

        [Header(Lighting)]
        _Translucency ("Back-Light Translucency", Range(0, 2)) = 0.7
        _SoftFade ("Soft Intersection (m)", Float) = 1.2
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "WaterfallForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _WaterColor;
                half4 _FoamColor;
                half _Opacity;
                half _LipClarity;
                float _StreakAcross;
                float _StreakAlong;
                float _FlowSpeed;
                half _Breakup;
                half _EdgeSoftness;
                half _Translucency;
                float _SoftFade;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv0        : TEXCOORD0;
                float2 uv1        : TEXCOORD1;
                half4  color      : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float4 uvs        : TEXCOORD2; // uv0.xy, uv1.xy
                float4 screenPos  : TEXCOORD3;
                half   alpha      : TEXCOORD4;
                float  fogFactor  : TEXCOORD5;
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
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.uvs = float4(IN.uv0, IN.uv1);
                OUT.screenPos = ComputeScreenPos(p.positionCS);
                OUT.alpha = IN.color.a;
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

            half4 Frag(Varyings IN, bool frontFace : SV_IsFrontFace) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float t = _Time.y * _FlowSpeed;
                float u = IN.uvs.x;
                float v = IN.uvs.y;
                float across = IN.uvs.z;
                float tau = IN.uvs.w;
                float flow = tau - t; // constant along the motion of the water

                // ---------- streaks (anisotropic noise moving with the water) ----------
                float2 p = float2(across * _StreakAcross, flow * _StreakAlong);
                float streak = ValueNoise(p) * 0.5
                             + ValueNoise(p * float2(2.1, 1.7) + 17.3) * 0.3
                             + ValueNoise(float2(across * _StreakAcross * 5.3, flow * _StreakAlong * 3.1) + 3.7) * 0.2;
                // big slow "pulses" of thicker water
                // (wide across: a narrow dark pulse band splits a big curtain in two seen from afar)
                float pulse = ValueNoise(float2(across * 0.07, flow * 0.45) + 41.0);
                // far away the fine streaks average out: the curtain must read as one white body
                float far = saturate((IN.screenPos.w - 60.0) / 240.0);

                // ---------- foam amount: glassy at the lip, white lower down ----------
                float foamRamp = saturate(v * 3.0);
                float foam = saturate((streak * 1.25 + pulse * 0.35 - 0.25) * lerp(1.0 - _LipClarity, 1.0, foamRamp));
                foam = max(foam, smoothstep(0.75, 1.0, v) * 0.8); // fully white where it hits the pool

                // ---------- shape: noisy edges, broken bottom ----------
                float edge = min(u, 1.0 - u) * 2.0;
                float edgeNoise = ValueNoise(float2(u * 4.0 + 7.1, flow * 0.9)) - 0.5;
                float spread = lerp(0.5, 1.0, v);
                // frayed edges: vertical fingers of water (noise in metres, moving with the flow) and a
                // falloff that widens with distance so the outline never reads as a ruler line
                float fingers = ValueNoise(float2(across * 0.9 + 11.0, flow * 0.3)) * 0.65
                              + ValueNoise(float2(across * 2.7 + 5.0, flow * 0.9)) * 0.35;
                float soft = _EdgeSoftness * spread * 2.0 * (1.0 + 1.5 * far);
                float edgeMask = smoothstep(0.0, soft, edge + edgeNoise * (0.15 + 0.45 * v) + (fingers - 0.5) * 0.8 * soft);
                edgeMask *= edgeMask; // translucent fringe, not a hard step
                float holes = smoothstep(_Breakup * v * 0.75, _Breakup * v * 0.75 + 0.2, streak + pulse * 0.25);
                // far away: fill the small holes but keep the streaks and some darker gaps
                holes = lerp(holes, saturate(holes + 0.5), far);
                foam = lerp(foam, max(foam, 0.45 + 0.5 * streak), far);
                // ragged lip: the water spills over unevenly, never along a ruler-straight line
                float lipNoise = ValueNoise(float2(across * 0.9 + 3.3, t * 0.15)) * 0.7 + ValueNoise(float2(across * 3.1, flow * 0.6)) * 0.3;
                float lipStart = lipNoise * 0.045;
                float lipMask = saturate((v - lipStart) / 0.025);
                // a thin white curl where it tips over
                foam = max(foam, (1.0 - saturate(abs(v - lipStart - 0.02) / 0.02)) * 0.55 * lipNoise);

                // ---------- lighting ----------
                float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                half shadow = lerp(0.45h, 1.0h, mainLight.shadowAttenuation);
                half3 N = normalize(IN.normalWS) * (frontFace ? 1.0 : -1.0);
                half3 V = normalize(_WorldSpaceCameraPos - IN.positionWS);
                half3 ambient = SampleSH(N) * 0.8h + SampleSH(half3(0, 1, 0)) * 0.4h;
                half wrap = saturate(dot(N, mainLight.direction) * 0.5h + 0.5h);
                half back = pow(saturate(dot(V, -mainLight.direction)), 4.0h) * _Translucency;
                half3 light = ambient + mainLight.color * (wrap * 0.85h + back) * shadow;

                half3 col = lerp(_WaterColor.rgb, _FoamColor.rgb, foam) * light;

                // ---------- alpha ----------
                half alpha = _Opacity * lerp(0.45, 1.0, foam) * edgeMask * holes * lipMask * IN.alpha;
                // far away the face behind must not show through (a dark groove would split the curtain)
                alpha = lerp(alpha, max(alpha, (0.5 + 0.4 * streak) * edgeMask * lipMask * IN.alpha), far);

                float2 screenUV = IN.screenPos.xy / IN.screenPos.w;
                float sceneEye = LinearEyeDepth(SampleSceneDepth(screenUV), _ZBufferParams);
                alpha *= saturate((sceneEye - IN.screenPos.w) / max(_SoftFade, 0.01));

                col = MixFog(col, IN.fogFactor);
                return half4(col, saturate(alpha));
            }
            ENDHLSL
        }
    }

    FallBack Off
}
