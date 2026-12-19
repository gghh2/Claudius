// Feuillage URP léger : détails / buissons du terrain (herbes, fougères, plantes) et feuillage
// des prefabs Jungle. Remplace le shader graph HDRP « TerrainGrass » qui rend sombre sous URP.
//  - Alpha test, double face, normales tirées vers le haut (pas de faces noires), normal map option.
//  - Éclairage « wrap » + translucidité + ambiant SH, ombres reçues, brouillard.
//  - Variation sain / sec par instance (bruit sur la position monde de l'instance),
//    car le rendu instancié des détails n'applique pas healthyColor / dryColor.
//  - Vent global (VegetationWind.cs) : flexion selon la hauteur, rafales, frémissement.
//  - Piétinement (GrassTrampleSystem.cs) : texture globale autour de la caméra, l'herbe se
//    couche dans le sens de l'impact puis se relève.
//  - Apparition sans « pop » : fondu tramé à distance (détails) et LOD cross-fade (arbres).
//  - Transparence d'occlusion (CameraOcclusionFader.cs) : le feuillage entre la caméra et le
//    joueur est tramé (cylindre évasé autour du segment caméra -> joueur, globales shader).
// Compatible SRP Batcher et GPU instancing (détails de terrain « useInstancing »).
Shader "Claudius/FoliageURP"
{
    Properties
    {
        [MainTexture] _BaseMap ("Albedo (A = découpe)", 2D) = "white" {}
        [MainColor] _BaseColor ("Teinte saine", Color) = (1, 1, 1, 1)
        _DryColor ("Teinte sèche", Color) = (1.0, 0.9, 0.62, 1)
        _DryAmount ("Variation sèche", Range(0, 1)) = 0.35
        _VariationScale ("Taille des taches de variation (m)", Float) = 14
        _HueColor ("Teinte alternative (bleu-vert / jaune-vert)", Color) = (0.82, 0.92, 0.9, 1)
        _HueAmount ("Variation de teinte par instance", Range(0, 1)) = 0.5
        _BrightnessVariation ("Variation de luminosité par instance", Range(0, 0.6)) = 0.25
        _Brightness ("Luminosité", Range(0.3, 2)) = 1
        _Saturation ("Saturation", Range(0, 1.5)) = 1
        _Cutoff ("Seuil alpha", Range(0, 1)) = 0.45
        _NormalUp ("Normales vers le haut", Range(0, 1)) = 0.65
        _Wrap ("Wrap lighting", Range(0, 1)) = 0.5
        _Translucency ("Translucidité", Range(0, 2)) = 0.35
        _AmbientBoost ("Boost ambiant", Range(0, 3)) = 1.1
        _RootDarken ("Assombrissement au pied", Range(0, 1)) = 0.35
        _RootHeight ("Hauteur du pied (unités objet)", Float) = 0.5
        [Normal][NoScaleOffset] _BumpMap ("Normal map (optionnelle)", 2D) = "bump" {}
        _WindStrength ("Vent : flexion (par unité de hauteur)", Range(0, 0.3)) = 0.06
        _WindSpeed ("Vent : vitesse du balancement", Float) = 1.3
        _Flutter ("Vent : frémissement des feuilles (m)", Range(0, 0.2)) = 0.015
        _FlutterSpeed ("Vent : vitesse du frémissement", Float) = 6
        [Toggle] _DistanceFade ("Fondu à distance (détails de terrain)", Float) = 0
        _Trample ("Sensibilité au piétinement", Range(0, 1)) = 0
        _Brush ("Frôlement : écartement au passage", Range(0, 1)) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "TransparentCutout" "Queue" = "AlphaTest" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Cull Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Random.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half4 _DryColor;
            half _DryAmount;
            float _VariationScale;
            half4 _HueColor;
            half _HueAmount;
            half _BrightnessVariation;
            half _Brightness;
            half _Saturation;
            half _Cutoff;
            half _NormalUp;
            half _Wrap;
            half _Translucency;
            half _AmbientBoost;
            half _RootDarken;
            float _RootHeight;
            half _WindStrength;
            float _WindSpeed;
            half _Flutter;
            float _FlutterSpeed;
            half _DistanceFade;
            half _Trample;
            half _Brush;
        CBUFFER_END

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);
        TEXTURE2D(_BumpMap);
        SAMPLER(sampler_BumpMap);

        // Vent global (VegetationWind.cs) : xy = direction, z = force, w = 1 si renseigné.
        float4 _ClaudiusWind;
        // x = force des rafales, y = longueur d'onde (m), z = vitesse.
        float4 _ClaudiusWindGust;
        // Fondu des détails (TerrainTreeRendering.cs) : x = début, y = fin (m). 0 = valeurs par défaut.
        float4 _ClaudiusDetailFade;
        // Piétinement (GrassTrampleSystem.cs) : xy = coin monde (x,z), z = taille (m), w = 1 si actif.
        float4 _ClaudiusTrampleParams;
        TEXTURE2D(_ClaudiusTrampleTex);
        SAMPLER(sampler_ClaudiusTrampleTex);
        // Occlusion caméra -> joueur (CameraOcclusionFader.cs) : xyz = extrémités du segment,
        // w = rayon à cette extrémité (m). Force 0 = désactivé (valeur par défaut d'une globale).
        float4 _ClaudiusOcclusionStart;
        float4 _ClaudiusOcclusionEnd;
        float _ClaudiusOcclusionStrength;

        float FoliageHash(float2 p) { return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }

        float2 FoliageRotate(float2 v, float a)
        {
            float c = cos(a), s = sin(a);
            return float2(v.x * c - v.y * s, v.x * s + v.y * c);
        }

        // Herbe couchée : r = intensité, gb = direction de poussée (encodée 0..1).
        float3 FoliageTrample(float3 positionWS)
        {
            if (_Trample <= 0.0 || _ClaudiusTrampleParams.w < 0.5) return positionWS;
            float3 rootWS = TransformObjectToWorld(float3(0, 0, 0));
            float2 uv = (rootWS.xz - _ClaudiusTrampleParams.xy) / max(_ClaudiusTrampleParams.z, 1.0);
            if (any(uv < 0.0) || any(uv > 1.0)) return positionWS;
            float4 t = SAMPLE_TEXTURE2D_LOD(_ClaudiusTrampleTex, sampler_ClaudiusTrampleTex, uv, 0);
            // Chaque touffe se couche plus ou moins et un peu de biais : pas de disque uniforme.
            float n = FoliageHash(rootWS.xz);
            float s = saturate(t.r) * _Trample * lerp(0.5, 1.0, n);
            float h = max(positionWS.y - rootWS.y, 0.0);
            float2 dir = FoliageRotate(t.gb * 2.0 - 1.0, (n - 0.5) * 1.0);
            positionWS.xz += dir * h * s * 0.9;
            positionWS.y = rootWS.y + h * lerp(1.0, 0.2, s);
            return positionWS;
        }

        // Flexion proportionnelle à la hauteur du sommet (le pied reste planté), poussée par des
        // rafales qui traversent le paysage, plus un frémissement haute fréquence des feuilles.
        float3 FoliageWind(float3 positionOS, float3 positionWS)
        {
            float4 wind = _ClaudiusWind;
            float4 gust = _ClaudiusWindGust;
            if (wind.w < 0.5) { wind = float4(0.96, 0.28, 1.0, 1.0); gust = float4(0.6, 40.0, 1.2, 0.0); }
            float2 dir = normalize(wind.xy + float2(1e-4, 0.0));
            float2 side = float2(-dir.y, dir.x);

            float h = max(positionOS.y, 0.0);
            float t = _Time.y;
            float gustWave = sin(dot(positionWS.xz, dir) * (6.2832 / max(gust.y, 1.0)) - t * gust.z) * 0.5 + 0.5;
            gustWave *= sin(dot(positionWS.xz, side) * (6.2832 / max(gust.y * 1.7, 1.0)) + t * 0.37) * 0.25 + 0.75;
            float phase = dot(positionWS.xz, float2(0.21, 0.13)) + t * _WindSpeed;

            float bend = _WindStrength * wind.z * h;
            float2 offset = dir * bend * (0.3 + gust.x * gustWave + 0.25 * sin(phase))
                          + side * bend * 0.15 * sin(phase * 0.77 + 1.3);
            positionWS.xz += offset;
            positionWS.y -= 0.25 * dot(offset, offset) / max(h, 0.05); // garde la longueur des brins

            float flutter = _Flutter * wind.z * saturate(h / max(_RootHeight, 0.001)) * (0.5 + gustWave);
            positionWS += flutter * sin(t * _FlutterSpeed + dot(positionWS, float3(1.7, 2.3, 1.1))) * float3(0.6, 0.4, 0.6);
            return positionWS;
        }

        // Frôlement : a = contact récent (retombe en ~1 s), gb = sens du passage (vers l'extérieur et
        // vers l'avant du mouvement ; sa longueur dose la flexion). Lu au sommet : seule la feuille
        // touchée plie. Flexion = rotation autour du pied (le brin garde sa longueur), d'amplitude
        // variable par touffe et par feuille (bruit), limitée aux 2,5 premiers mètres.
        // Retour élastique : oscillation amortie qui culmine à mi-retour.
        float3 FoliageBrush(float3 positionWS)
        {
            if (_Brush <= 0.0 || _ClaudiusTrampleParams.w < 0.5) return positionWS;
            float2 uv = (positionWS.xz - _ClaudiusTrampleParams.xy) / max(_ClaudiusTrampleParams.z, 1.0);
            if (any(uv < 0.0) || any(uv > 1.0)) return positionWS;
            float4 t = SAMPLE_TEXTURE2D_LOD(_ClaudiusTrampleTex, sampler_ClaudiusTrampleTex, uv, 0);
            float b = saturate(t.a) * _Brush;
            if (b <= 0.001) return positionWS;
            float2 dir = t.gb * 2.0 - 1.0;
            float len = length(dir);
            if (len < 0.02) return positionWS;
            float3 rootWS = TransformObjectToWorld(float3(0, 0, 0));
            float h = max(positionWS.y - rootWS.y, 0.0);
            float n1 = FoliageHash(rootWS.xz);                                         // par touffe
            float n2 = sin(positionWS.x * 4.1 + positionWS.z * 3.3) * 0.5 + 0.5;       // par feuille (lisse)
            float amp = lerp(0.4, 1.0, n1 * 0.6 + n2 * 0.4);
            float wobble = sin(_Time.y * 9.0 + n1 * 6.2832) * b * (1.0 - b) * 1.5;
            float angle = (b * saturate(len) + wobble * 0.3) * amp * 0.5;             // rad, ~30° au plus
            angle *= lerp(1.0, 0.5, saturate(h * 0.5)) * (1.0 - smoothstep(1.8, 2.5, h));
            float2 d = FoliageRotate(dir / len, (n2 - 0.5) * 0.8);
            positionWS.xz += d * h * sin(angle);
            positionWS.y -= h * (1.0 - cos(angle));
            return positionWS;
        }

        float3 FoliageDeform(float3 positionOS)
        {
            float3 positionWS = TransformObjectToWorld(positionOS);
            return FoliageWind(positionOS, FoliageBrush(FoliageTrample(positionWS)));
        }

        // 0 = visible, 1 = complètement fondu (au-delà de la distance d'affichage des détails).
        half DistanceFadeFactor()
        {
            if (_DistanceFade < 0.5) return 0;
            float2 range = _ClaudiusDetailFade.y > 0.0 ? _ClaudiusDetailFade.xy : float2(52.0, 68.0);
            float d = distance(TransformObjectToWorld(float3(0, 0, 0)), _WorldSpaceCameraPos);
            return (half)saturate((d - range.x) / max(range.y - range.x, 0.01));
        }

        // 0 = opaque, jusqu'à _ClaudiusOcclusionStrength au centre du cylindre évasé qui va de la
        // caméra (rayon start.w) jusque devant le joueur (rayon end.w). Hors du segment : 0.
        half OcclusionFadeFactor(float3 positionWS)
        {
            if (_ClaudiusOcclusionStrength <= 0.0) return 0;
            float3 a = _ClaudiusOcclusionStart.xyz;
            float3 ab = _ClaudiusOcclusionEnd.xyz - a;
            float t = dot(positionWS - a, ab) / max(dot(ab, ab), 1e-4);
            if (t <= 0.0 || t >= 1.0) return 0;
            float r = lerp(_ClaudiusOcclusionStart.w, _ClaudiusOcclusionEnd.w, t);
            float d = distance(positionWS, a + ab * t);
            // Seulement les grands feuillages : un pixel à moins de ~1 m au-dessus du pied de sa plante
            // (herbes, petites fougères, bas des buissons) reste opaque.
            float above = positionWS.y - TransformObjectToWorld(float3(0, 0, 0)).y;
            half tall = (half)smoothstep(0.9, 1.3, above);
            if (tall <= 0.0) return 0;
            half inside = tall * (half)(1.0 - smoothstep(r * 0.5, r, d));
            inside *= (half)saturate((1.0 - t) * 6.0); // pas de coupure nette au bout du segment
            return inside * (half)_ClaudiusOcclusionStrength;
        }

        // Tramage écran : élimine progressivement les pixels quand fade monte vers 1.
        void ClipDistanceFade(half fade, float4 positionCS)
        {
            if (fade > 0.0)
                clip(InterleavedGradientNoise(positionCS.xy, 0) - fade);
        }

        // Bruit lisse peu coûteux, évalué une fois par sommet sur l'origine de l'instance.
        half DryFactor(float3 originWS)
        {
            float2 p = originWS.xz / max(_VariationScale, 0.01);
            float n = sin(p.x * 1.7 + sin(p.y * 1.3)) + sin(p.y * 1.9 + p.x * 0.7) + 0.5 * sin((p.x + p.y) * 3.1);
            return (half)saturate(n * 0.2 + 0.5) * _DryAmount;
        }

        // Variation propre à chaque instance (hash de sa position) mêlée à des taches lentes :
        // x = part de la teinte alternative, y = multiplicateur de luminosité.
        half2 InstanceVariation(float3 originWS)
        {
            float3 p = floor(originWS * 4.0);
            float h1 = frac(sin(dot(p, float3(12.9898, 78.233, 37.719))) * 43758.5453);
            float h2 = frac(sin(dot(p, float3(39.346, 11.135, 83.155))) * 24634.6345);
            float2 q = originWS.xz / max(_VariationScale * 2.3, 0.01);
            float patch = sin(q.x * 1.3 + sin(q.y * 0.9)) * 0.5 + 0.5;
            half hue = (half)saturate(lerp(h1, patch, 0.5)) * _HueAmount;
            half bright = (half)(1.0 + (h2 * 2.0 - 1.0) * _BrightnessVariation);
            return half2(hue, bright);
        }

        half AlphaClipBase(float2 uv)
        {
            half a = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv).a * _BaseColor.a;
            clip(a - _Cutoff);
            return a;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma shader_feature_local _NORMALMAP
            // Point/spot lights (player torch, campfires...): per-object loop in Forward, clustered in Forward+.
            // No additional-light shadows or cookies: no extra sampler.
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"

            // Foliage light response: wrapped diffuse plus back-lit translucency (light behind the leaf).
            half3 FoliageLight(Light light, half3 n, half3 viewDir)
            {
                half ndl = dot(n, light.direction);
                half wrap = saturate((ndl + _Wrap) / (1.0 + _Wrap));
                half back = pow(saturate(dot(-viewDir, light.direction)), 4.0) * _Translucency;
                return light.color * (light.shadowAttenuation * light.distanceAttenuation) * (wrap + back);
            }

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                half3 normalWS : TEXCOORD2;
                half4 extra : TEXCOORD3; // x = occlusion pied, y = sécheresse, z = brouillard, w = fondu distance
                half2 variation : TEXCOORD5;
            #ifdef _NORMALMAP
                half4 tangentWS : TEXCOORD4;
            #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float3 positionWS = FoliageDeform(v.positionOS.xyz);
                o.positionWS = positionWS;
                o.positionCS = TransformWorldToHClip(positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
            #ifdef _NORMALMAP
                o.tangentWS = half4(TransformObjectToWorldDir(v.tangentOS.xyz), v.tangentOS.w * GetOddNegativeScale());
            #endif
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);

                half root = saturate(v.positionOS.y / max(_RootHeight, 0.001));
                o.extra.x = lerp(1.0 - _RootDarken, 1.0, root);
                float3 originWS = TransformObjectToWorld(float3(0, 0, 0));
                o.extra.y = DryFactor(originWS);
                o.variation = InstanceVariation(originWS);
                o.extra.z = ComputeFogFactor(o.positionCS.z);
                o.extra.w = DistanceFadeFactor();
                return o;
            }

            half4 Frag(Varyings i, FRONT_FACE_TYPE facing : FRONT_FACE_SEMANTIC) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv);
                clip(tex.a * _BaseColor.a - _Cutoff);
                ClipDistanceFade(max(i.extra.w, OcclusionFadeFactor(i.positionWS)), i.positionCS);
            #ifdef LOD_FADE_CROSSFADE
                LODFadeCrossFade(i.positionCS);
            #endif

                half3 tint = lerp(_BaseColor.rgb, _HueColor.rgb * _BaseColor.rgb, i.variation.x);
                half3 albedo = tex.rgb * lerp(tint, _DryColor.rgb, i.extra.y) * i.variation.y;
                albedo = lerp(dot(albedo, half3(0.299, 0.587, 0.114)).xxx, albedo, _Saturation) * _Brightness;

                half3 n = normalize(i.normalWS);
            #ifdef _NORMALMAP
                half3 tg = normalize(i.tangentWS.xyz);
                half3 bt = cross(n, tg) * i.tangentWS.w;
                half3 nTS = UnpackNormal(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, i.uv));
                n = normalize(mul(nTS, half3x3(tg, bt, n)));
            #endif
                n = IS_FRONT_VFACE(facing, n, -n);
                n = normalize(lerp(n, half3(0, 1, 0), _NormalUp));

                float4 shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                half3 viewDir = SafeNormalize(GetWorldSpaceViewDir(i.positionWS));
                half3 direct = FoliageLight(GetMainLight(shadowCoord), n, viewDir);

            #if defined(_ADDITIONAL_LIGHTS) || defined(_ADDITIONAL_LIGHTS_VERTEX)
                // InputData is read by the Forward+ cluster iterator (LIGHT_LOOP_BEGIN).
                InputData inputData = (InputData)0;
                inputData.positionWS = i.positionWS;
                inputData.normalWS = n;
                inputData.viewDirectionWS = viewDir;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                uint pixelLightCount = GetAdditionalLightsCount();
            #if USE_CLUSTER_LIGHT_LOOP
                // Forward+: directional lights other than the main one are listed first.
                [loop] for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
                {
                    CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK
                    direct += FoliageLight(GetAdditionalLight(lightIndex, i.positionWS), n, viewDir);
                }
            #endif
                LIGHT_LOOP_BEGIN(pixelLightCount)
                    direct += FoliageLight(GetAdditionalLight(lightIndex, i.positionWS), n, viewDir);
                LIGHT_LOOP_END
            #endif

                half3 ambient = SampleSH(n) * _AmbientBoost;
                half3 color = albedo * (direct + ambient) * i.extra.x;
                color = MixFog(color, i.extra.z);
                return half4(color, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma multi_compile _ LOD_FADE_CROSSFADE

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings ShadowVert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                float3 positionWS = FoliageDeform(v.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(v.normalOS);
            #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                float3 lightDir = normalize(_LightPosition - positionWS);
            #else
                float3 lightDir = _LightDirection;
            #endif
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDir));
            #if UNITY_REVERSED_Z
                positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #else
                positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #endif
                o.positionCS = positionCS;
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                return o;
            }

            half4 ShadowFrag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                AlphaClipBase(i.uv);
            #ifdef LOD_FADE_CROSSFADE
                LODFadeCrossFade(i.positionCS);
            #endif
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #pragma multi_compile_instancing
            #pragma multi_compile _ LOD_FADE_CROSSFADE

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half fade : TEXCOORD1;
                float3 positionWS : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings DepthVert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionWS = FoliageDeform(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                o.fade = DistanceFadeFactor();
                return o;
            }

            half DepthFrag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                AlphaClipBase(i.uv);
                ClipDistanceFade(max(i.fade, OcclusionFadeFactor(i.positionWS)), i.positionCS);
            #ifdef LOD_FADE_CROSSFADE
                LODFadeCrossFade(i.positionCS);
            #endif
                return i.positionCS.z;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormalsOnly"
            Tags { "LightMode" = "DepthNormalsOnly" }
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthNormalsVert
            #pragma fragment DepthNormalsFrag
            #pragma multi_compile_instancing
            #pragma multi_compile _ LOD_FADE_CROSSFADE

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half fade : TEXCOORD2;
                float3 positionWS : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings DepthNormalsVert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionWS = FoliageDeform(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = normalize(lerp(TransformObjectToWorldNormal(v.normalOS), half3(0, 1, 0), _NormalUp));
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                o.fade = DistanceFadeFactor();
                return o;
            }

            half4 DepthNormalsFrag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                AlphaClipBase(i.uv);
                ClipDistanceFade(max(i.fade, OcclusionFadeFactor(i.positionWS)), i.positionCS);
            #ifdef LOD_FADE_CROSSFADE
                LODFadeCrossFade(i.positionCS);
            #endif
                return half4(NormalizeNormalPerPixel(i.normalWS), 0.0);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
