// Claudius/WaterSprayParticleURP — mist, spray and splash particles (URP 17).
// Alpha-blended, lit by the main light + ambient (so mist is not glowing at
// night), soft against the ground / water through the camera depth texture,
// with a forward-scattering boost when looking towards the sun.
// Samplers: _MainTex + the camera depth texture.
Shader "Claudius/WaterSprayParticleURP"
{
    Properties
    {
        _MainTex ("Particle Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _SoftFade ("Soft Particles (m)", Float) = 2
        _Scatter ("Sun Forward Scattering", Range(0, 3)) = 1
        _CameraFade ("Fade Near Camera (m)", Float) = 2
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent+10"
            "IgnoreProjector" = "True"
            "PreviewType" = "Plane"
        }

        Pass
        {
            Name "SprayForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _Color;
                float _SoftFade;
                half _Scatter;
                float _CameraFade;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4  color      : COLOR;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4  color      : COLOR;
                float2 uv         : TEXCOORD0;
                float4 screenPos  : TEXCOORD1;
                half3  light      : TEXCOORD2;
                float  fogFactor  : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                VertexPositionInputs p = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = p.positionCS;
                OUT.color = IN.color * _Color;
                OUT.uv = TRANSFORM_TEX(IN.uv, _MainTex);
                OUT.screenPos = ComputeScreenPos(p.positionCS);

                Light mainLight = GetMainLight();
                half3 V = normalize(_WorldSpaceCameraPos - p.positionWS);
                half sunUp = saturate(mainLight.direction.y * 2.0h + 0.15h);
                half scatter = pow(saturate(dot(V, -mainLight.direction)), 6.0h) * _Scatter;
                OUT.light = SampleSH(half3(0, 1, 0)) + mainLight.color * (0.55h * sunUp + scatter * sunUp);
                OUT.fogFactor = ComputeFogFactor(p.positionCS.z);
                return OUT;
            }

            half4 Frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);
                half4 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uv);
                half3 col = tex.rgb * IN.color.rgb * IN.light;
                half alpha = tex.a * IN.color.a;

                float2 screenUV = IN.screenPos.xy / IN.screenPos.w;
                float sceneEye = LinearEyeDepth(SampleSceneDepth(screenUV), _ZBufferParams);
                float eye = IN.screenPos.w;
                alpha *= saturate((sceneEye - eye) / max(_SoftFade, 0.01));
                alpha *= saturate((eye - _ProjectionParams.y) / max(_CameraFade, 0.01));

                col = MixFog(col, IN.fogFactor);
                return half4(col, saturate(alpha));
            }
            ENDHLSL
        }
    }

    FallBack Off
}
