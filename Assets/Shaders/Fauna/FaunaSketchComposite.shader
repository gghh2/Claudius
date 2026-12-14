// Fauna notebook: turns the creature G-buffer into a field-journal drawing
// (sepia ink contours, pencil hatching, light watercolour wash) on a
// TRANSPARENT background: the paper is drawn by the UI, not baked.
// Output values are meant as sRGB (stored as-is in a PNG).
// Drawn as a procedural fullscreen triangle (no matrices needed).
Shader "Hidden/Claudius/FaunaSketchComposite"
{
    Properties
    {
        _InkColor ("Ink Color", Color) = (0.22, 0.14, 0.08, 1)
        _WashStrength ("Wash Strength", Range(0, 1)) = 0.6
        _HatchSpacing ("Hatch Spacing (px)", Float) = 5
        _LineWidth ("Line Width (px)", Float) = 1.4
        _NormalEdge ("Normal Edge Threshold", Float) = 0.55
        _DepthEdge ("Depth Edge Threshold", Float) = 0.02
    }

    SubShader
    {
        Cull Off
        ZWrite Off
        ZTest Always

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            sampler2D _GTex;      // rg: normal.xy, b: depth, a: coverage
            sampler2D _ATex;      // rgb: albedo (linear), a: coverage
            float4 _SketchTexel;  // 1/w, 1/h, w, h
            float3 _SketchLight;  // view space, normalized
            float _SketchSeed;
            float _SketchFlipY;

            float4 _InkColor;
            float _WashStrength;
            float _HatchSpacing;
            float _LineWidth;
            float _NormalEdge;
            float _DepthEdge;

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(uint id : SV_VertexID)
            {
                Varyings o;
                float2 uv = float2((id << 1) & 2, id & 2);
                o.positionCS = float4(uv * 2.0 - 1.0, 0.0, 1.0);
                o.uv = float2(uv.x, lerp(uv.y, 1.0 - uv.y, _SketchFlipY));
                return o;
            }

            float Hash(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float ValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = Hash(i);
                float b = Hash(i + float2(1, 0));
                float c = Hash(i + float2(0, 1));
                float d = Hash(i + float2(1, 1));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            // Thin line pattern along a direction, slightly wobbly (hand drawn).
            float HatchLines(float2 px, float angle, float spacing, float width)
            {
                float2 dir = float2(cos(angle), sin(angle));
                float d = dot(px, dir) + (ValueNoise(px * 0.045 + _SketchSeed) - 0.5) * 3.0;
                float f = abs(frac(d / spacing) - 0.5) * spacing; // distance to line centre, px
                return 1.0 - smoothstep(width * 0.5, width * 0.5 + 0.9, f);
            }

            float3 LinearToSRGB(float3 c)
            {
                return pow(max(c, 0.0), 1.0 / 2.2);
            }

            float4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.uv;
                float2 px = uv * _SketchTexel.zw;
                float2 texel = _SketchTexel.xy;

                // Hand wobble of the whole drawing (low frequency).
                float2 wobble = (float2(ValueNoise(px * 0.015 + _SketchSeed),
                                        ValueNoise(px * 0.015 + _SketchSeed + 17.0)) - 0.5) * 3.0 * texel;
                float2 uvw = uv + wobble;

                float4 g = tex2D(_GTex, uvw);
                float coverage = g.a;

                // ---- Ink contours: silhouette (coverage), creases (normals), overlaps (depth)
                float silhouette = 0.0;
                float normalEdge = 0.0;
                float depthEdge = 0.0;
                const float2 offsets[8] = {
                    float2(1, 0), float2(-1, 0), float2(0, 1), float2(0, -1),
                    float2(0.7, 0.7), float2(-0.7, 0.7), float2(0.7, -0.7), float2(-0.7, -0.7) };
                [unroll]
                for (int i = 0; i < 8; i++)
                {
                    float4 s = tex2D(_GTex, uvw + offsets[i] * texel * _LineWidth);
                    float4 sw = tex2D(_GTex, uvw + offsets[i] * texel * _LineWidth * 1.8);
                    silhouette += abs(sw.a - coverage);
                    float both = s.a * coverage;
                    normalEdge += length(s.xy - g.xy) * both;
                    depthEdge += abs(s.z - g.z) * both;
                }
                silhouette = saturate(silhouette * 0.35);
                normalEdge = smoothstep(_NormalEdge, _NormalEdge * 1.8, normalEdge);
                depthEdge = smoothstep(_DepthEdge, _DepthEdge * 2.5, depthEdge);

                // Pen pressure and small gaps along the strokes.
                float pressure = 0.55 + 0.45 * ValueNoise(px * 0.02 + _SketchSeed * 3.1);
                float gaps = smoothstep(0.08, 0.22, ValueNoise(px * 0.06 + _SketchSeed * 1.7));
                float contour = saturate(silhouette * 1.1 + normalEdge * 0.55 + depthEdge * 0.85) * pressure * lerp(0.6, 1.0, gaps);

                // ---- Tone from a fixed artistic light + albedo luminance
                float3 n;
                n.xy = g.xy * 2.0 - 1.0;
                n.z = sqrt(saturate(1.0 - dot(n.xy, n.xy)));
                float ndl = saturate(dot(n, _SketchLight));
                float4 albedo = tex2D(_ATex, uvw);
                float lum = dot(albedo.rgb, float3(0.299, 0.587, 0.114));
                float tone = saturate(0.18 + ndl * 0.82);
                tone *= lerp(1.0, saturate(0.45 + lum * 1.6), 0.45);

                // ---- Hatching (three layers, darker = more layers), patchy like a quick sketch
                float spacing = _HatchSpacing;
                float hatch = HatchLines(px, 0.785, spacing, 0.9) * (1.0 - smoothstep(0.42, 0.62, tone));
                hatch += HatchLines(px, -0.785, spacing, 0.8) * (1.0 - smoothstep(0.24, 0.40, tone));
                hatch += HatchLines(px, 0.17, spacing * 0.8, 0.7) * (1.0 - smoothstep(0.10, 0.22, tone));
                float patch = smoothstep(0.25, 0.65, ValueNoise(px * 0.012 + _SketchSeed * 5.3));
                hatch = saturate(hatch) * coverage * lerp(0.35, 0.8, patch);

                // ---- Watercolour wash: blurred, off-register, desaturated, pigment at the edges
                float2 washUv = uv + float2(2.5, -2.0) * texel;
                float3 washSum = 0.0;
                float washCov = 0.0;
                [unroll]
                for (int j = 0; j < 8; j++)
                {
                    float4 a = tex2D(_ATex, washUv + offsets[j] * texel * 3.5);
                    washSum += a.rgb * a.a;
                    washCov += a.a;
                }
                float4 aC = tex2D(_ATex, washUv);
                washSum += aC.rgb * aC.a * 2.0;
                washCov += aC.a * 2.0;
                float3 washLin = washSum / max(washCov, 0.001);
                washCov /= 10.0;
                float washLum = dot(washLin, float3(0.299, 0.587, 0.114));
                washLin = lerp(washLin, washLum.xxx, 0.15) * float3(1.08, 0.98, 0.85);
                float3 washColor = LinearToSRGB(washLin) * lerp(0.82, 1.0, tone);
                float bleed = 0.75 + 0.25 * ValueNoise(px * 0.03 + _SketchSeed * 9.0);
                float edgePigment = saturate(washCov * (1.0 - washCov) * 4.0) * 0.35;
                float washAlpha = saturate(washCov * _WashStrength * bleed + edgePigment * washCov);
                // The wash fades out towards the lower part, like an unfinished study.
                washAlpha *= lerp(0.55, 1.0, smoothstep(0.05, 0.45, uv.y + (ValueNoise(px * 0.01) - 0.5) * 0.3));

                // ---- Compose (straight alpha)
                float ink = saturate(contour + hatch);
                float3 color = lerp(washColor, _InkColor.rgb, ink);
                float alpha = saturate(max(washAlpha, ink));
                return float4(color, alpha);
            }
            ENDHLSL
        }
    }
}
