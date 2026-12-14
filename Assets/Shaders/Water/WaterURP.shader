// Claudius/WaterURP — natural lake / river water for URP 17 (forward).
//
// Needs, on the active URP asset: Depth Texture ON (shore depth, foam, fade)
// and Opaque Texture ON (refraction). Without the opaque texture the shader
// falls back to plain alpha transparency.
//
// Features: depth-based shallow -> deep colour and absorption, soft edge fade,
// refraction, two scrolling ripple normal maps + analytic sine-wave normals,
// shoreline foam (contact line + animated lapping bands broken up by noise),
// sun specular with main-light shadows, sky/probe reflection with Fresnel, fog.
// The water plane is very coarse (~70 m between vertices), so waves are done
// in the normals only — no vertex displacement.
Shader "Claudius/WaterURP"
{
    Properties
    {
        [Header(Colour)]
        _ShallowColor ("Shallow Color", Color) = (0.30, 0.42, 0.36, 1)
        _DeepColor ("Deep Color", Color) = (0.035, 0.085, 0.10, 1)
        _DepthMaxDistance ("Depth For Deep Color (m)", Float) = 5
        _AbsorptionDistance ("Visibility Through Water (m)", Float) = 2.2
        _ShallowTint ("Tint Of Seen-Through Ground", Range(0, 1)) = 0.35
        _EdgeFade ("Soft Edge Fade (m)", Float) = 0.12

        [Header(Ripples)]
        [NoScaleOffset] _RippleTex ("Ripple Normal Texture", 2D) = "bump" {}
        [Toggle] _RippleTexSRGB ("Texture Imported As sRGB Color", Float) = 1
        _RippleBias ("Texture Neutral Value (RG)", Vector) = (0.5, 0.5, 0, 0)
        _RippleTiling ("Ripple Size A / B (m)", Vector) = (6, 17, 0, 0)
        _RippleSpeed ("Ripple Speed A / B (m/s)", Vector) = (0.12, 0.07, 0, 0)
        _RippleStrength ("Ripple Strength", Range(0, 2)) = 0.45
        _RippleFadeDistance ("Ripple Fade Distance (m)", Float) = 250

        [Header(Waves)]
        _WaveAmplitude ("Wave Slope", Range(0, 0.3)) = 0.06
        _WaveLength ("Wave Length (m)", Float) = 7
        _WaveSpeed ("Wave Speed", Float) = 1.1
        _WaveDirection ("Wave Main Direction (XZ)", Vector) = (0.7, 0.3, 0, 0)

        [Header(Refraction)]
        _RefractionStrength ("Refraction Strength", Range(0, 0.15)) = 0.035

        [Header(Shore Foam)]
        _FoamColor ("Foam Color", Color) = (0.86, 0.88, 0.85, 1)
        _FoamDistance ("Foam Width (m of depth)", Float) = 0.55
        _FoamContact ("Contact Line Width (m)", Float) = 0.08
        _FoamBands ("Lapping Bands", Float) = 2.5
        _FoamSpeed ("Lapping Speed", Float) = 0.9
        _FoamNoiseScale ("Foam Noise Scale (1/m)", Float) = 1.6
        _FoamIntensity ("Foam Intensity", Range(0, 1)) = 0.5

        [Header(Lighting)]
        _Smoothness ("Smoothness", Range(0, 1)) = 0.93
        _SpecularIntensity ("Sun Specular", Range(0, 4)) = 0.6
        _ReflectionStrength ("Sky Reflection", Range(0, 1)) = 0.8
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent-10"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "WaterForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            TEXTURE2D(_RippleTex); SAMPLER(sampler_RippleTex);

            CBUFFER_START(UnityPerMaterial)
                half4 _ShallowColor;
                half4 _DeepColor;
                float _DepthMaxDistance;
                float _AbsorptionDistance;
                half _ShallowTint;
                float _EdgeFade;
                half _RippleTexSRGB;
                float4 _RippleBias;
                float4 _RippleTiling;
                float4 _RippleSpeed;
                half _RippleStrength;
                float _RippleFadeDistance;
                half _WaveAmplitude;
                float _WaveLength;
                float _WaveSpeed;
                float4 _WaveDirection;
                half _RefractionStrength;
                half4 _FoamColor;
                float _FoamDistance;
                float _FoamContact;
                float _FoamBands;
                float _FoamSpeed;
                float _FoamNoiseScale;
                half _FoamIntensity;
                half _Smoothness;
                half _SpecularIntensity;
                half _ReflectionStrength;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float4 screenPos  : TEXCOORD1;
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
                OUT.screenPos = ComputeScreenPos(p.positionCS);
                OUT.fogFactor = ComputeFogFactor(p.positionCS.z);
                return OUT;
            }

            // ---------- noise ----------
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

            // ---------- normals ----------
            half2 SampleRippleSlope(float2 uv)
            {
                half3 c = SAMPLE_TEXTURE2D(_RippleTex, sampler_RippleTex, uv).rgb;
                if (_RippleTexSRGB > 0.5)
                    c = LinearToSRGB(c);
                return (c.rg - (half2)_RippleBias.xy) * 2.0h;
            }

            // Sum of three directional sine waves; returns the surface slope (dh/dx, dh/dz).
            float2 WaveSlope(float2 xz, float t)
            {
                float2 mainDir = normalize(_WaveDirection.xy + 1e-4);
                float2 dirs[3] =
                {
                    mainDir,
                    normalize(mainDir + float2(-0.6, 0.5)),
                    normalize(mainDir + float2(0.5, -0.7))
                };
                float lens[3] = { 1.0, 0.61, 0.37 };
                float2 slope = 0;
                [unroll]
                for (int i = 0; i < 3; i++)
                {
                    float k = TWO_PI / (_WaveLength * lens[i]);
                    float w = sqrt(9.81 * k) * _WaveSpeed;
                    float phase = dot(dirs[i], xz) * k - w * t;
                    // slope amplitude stays roughly constant across wavelengths
                    slope += dirs[i] * cos(phase) * (_WaveAmplitude * lens[i]);
                }
                return slope;
            }

            half4 Frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float t = _Time.y;
                float3 posWS = IN.positionWS;
                float3 toCam = _WorldSpaceCameraPos - posWS;
                float camDist = length(toCam);
                half3 V = toCam / camDist;

                // ---------- depth ----------
                float2 screenUV = IN.screenPos.xy / IN.screenPos.w;
                float surfaceEye = IN.screenPos.w;
                float sceneEye = LinearEyeDepth(SampleSceneDepth(screenUV), _ZBufferParams);
                float viewDepth = max(sceneEye - surfaceEye, 0.0);
                // vertical water depth: reconstruct the ground point along the view ray
                float3 groundWS = _WorldSpaceCameraPos - toCam * (sceneEye / surfaceEye);
                float vertDepth = max(posWS.y - groundWS.y, 0.0);

                // ---------- normal ----------
                float distFade = saturate(1.0 - camDist / _RippleFadeDistance);
                float2 uvA = posWS.xz / _RippleTiling.x + float2(0.7, 0.3) * (_RippleSpeed.x / _RippleTiling.x) * t;
                float2 uvB = posWS.xz / _RippleTiling.y + float2(-0.4, 0.8) * (_RippleSpeed.y / _RippleTiling.y) * t;
                half2 ripple = (SampleRippleSlope(uvA) + SampleRippleSlope(uvB.yx)) * (0.5h * _RippleStrength);
                // calmer water right at the bank
                half shoreCalm = saturate(vertDepth / 0.6);
                float2 slope = (ripple * lerp(0.35h, 1.0h, distFade) + WaveSlope(posWS.xz, t) * lerp(0.4, 1.0, shoreCalm)) ;
                half3 N = normalize(half3(-slope.x, 1.0h, -slope.y));

                // ---------- refraction ----------
                half3 sceneColor = 0;
                float refrDepth = viewDepth;
                float refrVert = vertDepth;
                {
                    float2 offset = N.xz * _RefractionStrength * saturate(viewDepth * 0.5);
                    float2 refrUV = screenUV + offset;
                    float refrEye = LinearEyeDepth(SampleSceneDepth(refrUV), _ZBufferParams);
                    // object in front of the water at the refracted spot -> keep the straight UV
                    if (refrEye < surfaceEye)
                        refrUV = screenUV;
                    else
                    {
                        refrDepth = refrEye - surfaceEye;
                        refrVert = max(posWS.y - (_WorldSpaceCameraPos.y - toCam.y * (refrEye / surfaceEye)), 0.0);
                    }
                    sceneColor = SampleSceneColor(refrUV);
                }

                // ---------- lighting terms ----------
                float4 shadowCoord = TransformWorldToShadowCoord(posWS);
                Light mainLight = GetMainLight(shadowCoord);
                half shadow = mainLight.shadowAttenuation;
                half3 ambient = SampleSH(half3(0, 1, 0));
                half3 diffuseLight = ambient + mainLight.color * saturate(mainLight.direction.y) * lerp(0.6h, 1.0h, shadow);

                // ---------- body colour ----------
                half depth01 = saturate(refrVert / _DepthMaxDistance);
                half3 waterCol = lerp(_ShallowColor.rgb, _DeepColor.rgb, sqrt(depth01)) * diffuseLight;
                half transmittance = exp(-refrDepth / max(_AbsorptionDistance, 0.01));
                half3 seenGround = sceneColor * lerp(half3(1, 1, 1), _ShallowColor.rgb * 1.6h, _ShallowTint);
                half3 col = lerp(waterCol, seenGround, transmittance);

                // ---------- reflection ----------
                half NdotV = saturate(dot(N, V));
                half fresnel = 0.02h + 0.98h * pow(1.0h - NdotV, 5.0h);
                half perceptualRoughness = 1.0h - _Smoothness;
                half3 reflDir = reflect(-V, N);
                reflDir.y = abs(reflDir.y); // never reflect the ground below the horizon
                half3 refl = GlossyEnvironmentReflection(reflDir, perceptualRoughness, 1.0h);
                col = lerp(col, refl, fresnel * _ReflectionStrength);

                // ---------- sun specular ----------
                half3 H = normalize(mainLight.direction + V);
                half specPower = exp2(10.0h * _Smoothness + 1.0h);
                half spec = pow(saturate(dot(N, H)), specPower) * (specPower + 8.0h) / 25.0h;
                col += mainLight.color * spec * _SpecularIntensity * shadow * (0.2h + fresnel * 3.0h);

                // ---------- shore foam ----------
                float foamDepth = vertDepth / max(_FoamDistance, 0.01); // 0 at the bank, 1 at the foam limit
                float2 foamUV = posWS.xz * _FoamNoiseScale;
                float noise = ValueNoise(foamUV + float2(t * 0.15, t * 0.05)) * 0.65
                            + ValueNoise(foamUV * 2.7 - float2(t * 0.1, -t * 0.2)) * 0.35;
                // lapping bands travelling towards the bank
                float band = sin(foamDepth * _FoamBands * TWO_PI + t * _FoamSpeed * TWO_PI + noise * 3.0) * 0.5 + 0.5;
                band = smoothstep(0.68, 0.97, band) * (1.0 - smoothstep(0.3, 1.0, foamDepth));
                float bandFoam = band * smoothstep(0.42, 0.78, noise + 0.25 * (1.0 - foamDepth));
                // fine bubbly texture so the bands never read as solid lines
                float fine = ValueNoise(foamUV * 6.3 + float2(-t * 0.4, t * 0.25));
                bandFoam *= smoothstep(0.2, 0.75, fine);
                // thin, broken contact line where water meets ground
                float contact = 1.0 - saturate(vertDepth / max(_FoamContact, 0.001));
                contact = contact * contact * smoothstep(0.25, 0.65, noise + 0.2);
                float foam = saturate(max(contact, bandFoam)) * _FoamIntensity;
                foam *= lerp(0.5, 1.0, saturate(1.0 - camDist / 400.0)); // calmer from far away
                col = lerp(col, _FoamColor.rgb * diffuseLight, foam);

                // ---------- fog & edge fade ----------
                col = MixFog(col, IN.fogFactor);
                half alpha = saturate(viewDepth / max(_EdgeFade, 0.001));
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
