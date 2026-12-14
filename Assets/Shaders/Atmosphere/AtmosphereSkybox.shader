// Runtime skybox (assigned by AtmosphereController). Same scattering as
// Unity's Skybox/Procedural, but driven by explicit sun / moon directions
// (not by the main light, which is the moon at night), plus a moonlit night
// sky, stars and a small moon disc.
Shader "Claudius/Atmosphere/Skybox"
{
    Properties
    {
        _StarDensity ("Star density", Range(0, 1)) = 0.35
        _StarBrightness ("Star brightness", Range(0, 10)) = 2.5
        _MoonSize ("Moon angular radius (deg)", Range(0.1, 3)) = 0.55
        _MoonBrightness ("Moon disc brightness", Range(0, 10)) = 2.2
        _MoonColor ("Moon disc colour", Color) = (0.85, 0.9, 1, 1)
        _ZenithLift ("Daytime zenith lift (paler humid zenith)", Range(0, 1)) = 0.6
    }
    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" "RenderPipeline" = "UniversalPipeline" }
        Cull Off ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "AtmosphereCommon.hlsl"

            float _StarDensity;
            float _StarBrightness;
            float _MoonSize;
            float _MoonBrightness;
            float4 _MoonColor;
            float _ZenithLift;
            float4 _AtmoNight; // x: night amount (0 day .. 1 night)

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 dirWS : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.dirWS = mul((float3x3)UNITY_MATRIX_M, v.positionOS.xyz);
                return o;
            }

            float Hash31(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.zyx + 31.32);
                return frac((p.x + p.y) * p.z);
            }

            float3 Stars(float3 dir)
            {
                float3 q = dir * 220.0;
                float3 cell = floor(q);
                float h = Hash31(cell);
                float threshold = 1.0 - 0.02 * _StarDensity;
                if (h < threshold) return 0.0;
                float3 jitter = float3(Hash31(cell + 17.1), Hash31(cell + 41.7), Hash31(cell + 73.3)) - 0.5;
                float d = length(frac(q) - 0.5 - jitter * 0.5);
                float b = smoothstep(0.16, 0.0, d) * (0.3 + 0.7 * frac(h * 157.3));
                float tint = frac(h * 91.7);
                float3 col = lerp(float3(0.75, 0.85, 1.0), float3(1.0, 0.9, 0.75), tint);
                // Extinction near the horizon.
                return col * b * smoothstep(0.0, 0.25, dir.y);
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float3 dir = normalize(i.dirWS);
                float3 col = AtmoSky(dir, 1.0e5);
                float night = saturate(_AtmoNight.x);

                // Humid tropical sky: the procedural zenith is too deep a blue. Above ~20 deg,
                // lift it toward one reference colour, the sky at 20 deg opposite the sun
                // (a single colour, so no seam at the zenith). Only brightens: the sun
                // disc and halo are kept. Daytime only.
                float zenith = smoothstep(0.34, 0.95, dir.y) * _ZenithLift * (1.0 - night);
                if (zenith > 0.001)
                {
                    float2 anti = dot(_AtmoSunDir.xz, _AtmoSunDir.xz) > 1.0e-6 ? -normalize(_AtmoSunDir.xz) : float2(1.0, 0.0);
                    float3 reference = AtmoSky(float3(anti.x * 0.94, 0.34, anti.y * 0.94), 1.5);
                    col += max(reference - AtmoSky(dir, 1.5), 0.0) * zenith;
                }

                if (night > 0.001 && dir.y > 0.0)
                {
                    col += Stars(dir) * _StarBrightness * night * 0.2;

                    float3 moonDir = _AtmoMoonDir.xyz;
                    float cosMoon = dot(dir, moonDir);
                    float radius = radians(_MoonSize);
                    float angle = acos(clamp(cosMoon, -1.0, 1.0));
                    float disc = smoothstep(radius, radius * 0.85, angle);
                    // Faint craters: cheap 3D hash shading on the disc.
                    float3 local = (dir - moonDir) / radius;
                    float maria = 0.82 + 0.18 * Hash31(floor(local * 5.0 + 11.0));
                    float glow = exp(-angle / (radius * 4.0)) * 0.04;
                    col += _MoonColor.rgb * (disc * maria * _MoonBrightness + glow) * night;
                }
                return half4(col, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
