// Claudius — writes the terrain-blend capture (TerrainBlendSystem.cs). One draw per
// terrain: a unit quad stretched over the terrain, placed in the capture's top-down
// orthographic frame; the rasteriser drops what falls outside the capture.
//   SV_Target0 (ARGB32)     palette layer weights (4 layers)
//   SV_Target1 (ARGBFloat)  xyz: world geometric normal, w: world height
// Kept under Resources/ so builds include it (loaded with Resources.Load).
Shader "Hidden/Claudius/TerrainBlendBake"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "Bake"
            ZTest Always
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_Heightmap);  SAMPLER(sampler_Heightmap);
            TEXTURE2D(_Control0);   SAMPLER(sampler_Control0);
            TEXTURE2D(_Control1);

            float4 _TerrainRect;        // xy: terrain min world XZ, zw: terrain size XZ
            float4 _TerrainHeight;      // x: terrain world Y, y: height scale (m per unpacked unit), z: heightmap resolution
            float4 _ControlRes;         // x: control map resolution
            float4 _CaptureBounds;      // xy: capture min world XZ, zw: 1 / capture size
            float4x4 _Remap0;           // palette weights += mul(_Remap0, control0)
            float4x4 _Remap1;           // palette weights += mul(_Remap1, control1)
            float _HasControl1;

            struct Attributes
            {
                float3 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 terrainUV  : TEXCOORD0;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                float2 terrainUV = v.positionOS.xy;
                float2 worldXZ = _TerrainRect.xy + terrainUV * _TerrainRect.zw;
                float2 captureUV = (worldXZ - _CaptureBounds.xy) * _CaptureBounds.zw;
                float2 ndc = captureUV * 2.0 - 1.0;
                #if UNITY_UV_STARTS_AT_TOP
                    ndc.y = -ndc.y;
                #endif
                o.positionCS = float4(ndc, 0.5, 1.0);
                o.terrainUV = terrainUV;
                return o;
            }

            float HeightAt(float2 vertexUV)
            {
                // vertexUV in [0, 1] over the heightmap's samples (vertex grid). Manual
                // bilinear with Load: the heightmap render texture may be point-filtered.
                int last = (int)_TerrainHeight.z - 1;
                float2 p = vertexUV * last;
                int2 i0 = min((int2)floor(p), int2(last, last));
                int2 i1 = min(i0 + 1, int2(last, last));
                float2 f = p - i0;
                float h00 = UnpackHeightmap(LOAD_TEXTURE2D(_Heightmap, int2(i0.x, i0.y)));
                float h10 = UnpackHeightmap(LOAD_TEXTURE2D(_Heightmap, int2(i1.x, i0.y)));
                float h01 = UnpackHeightmap(LOAD_TEXTURE2D(_Heightmap, int2(i0.x, i1.y)));
                float h11 = UnpackHeightmap(LOAD_TEXTURE2D(_Heightmap, int2(i1.x, i1.y)));
                float h = lerp(lerp(h00, h10, f.x), lerp(h01, h11, f.x), f.y);
                return _TerrainHeight.x + h * _TerrainHeight.y;
            }

            void Frag(Varyings i, out float4 outControl : SV_Target0, out float4 outNormalHeight : SV_Target1)
            {
                float2 uv = saturate(i.terrainUV);

                float res = _TerrainHeight.z;
                float2 step = 1.0 / (res - 1.0);
                float h = HeightAt(uv);
                float hL = HeightAt(saturate(uv - float2(step.x, 0.0)));
                float hR = HeightAt(saturate(uv + float2(step.x, 0.0)));
                float hD = HeightAt(saturate(uv - float2(0.0, step.y)));
                float hU = HeightAt(saturate(uv + float2(0.0, step.y)));
                float2 cell = _TerrainRect.zw * step;
                float3 n = normalize(float3(-(hR - hL) / (2.0 * cell.x), 1.0, -(hU - hD) / (2.0 * cell.y)));

                float cres = _ControlRes.x;
                float2 cuv = (uv * (cres - 1.0) + 0.5) / cres;
                float4 c0 = SAMPLE_TEXTURE2D_LOD(_Control0, sampler_Control0, cuv, 0);
                float4 w = mul(_Remap0, c0);
                if (_HasControl1 > 0.5)
                    w += mul(_Remap1, SAMPLE_TEXTURE2D_LOD(_Control1, sampler_Control0, cuv, 0));

                outControl = saturate(w);
                outNormalHeight = float4(n, h);
            }
            ENDHLSL
        }
    }
}
