// Mise à jour de la texture de piétinement de l'herbe (GrassTrampleSystem.cs), en une passe :
// défilement (la texture suit la caméra), relèvement progressif (décroissance), puis tampons
// des pas / corps de la frame. r = intensité, gb = direction de poussée (0..1),
// a = frôlement (contact récent, retombe vite : feuillage qui s'écarte puis revient).
// Tampon de force négative = frôlement seul (n'écrase pas l'herbe).
// Dans Resources/ pour être inclus dans les builds (chargé par Resources.Load).
Shader "Hidden/Claudius/GrassTrampleUpdate"
{
    Properties
    {
        _MainTex ("Previous", 2D) = "black" {}
    }
    SubShader
    {
        ZTest Always ZWrite Off Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float2 _Scroll;          // décalage UV (nouvelle origine - ancienne) / taille
            float _Decay;            // intensité retirée à cette mise à jour
            float _BrushDecay;       // frôlement retiré à cette mise à jour
            int _StampCount;
            float4 _Stamps[32];      // xy = centre UV, z = rayon UV, w = force (< 0 : frôlement seul)
            float4 _StampDirs[32];   // xy = sens du mouvement (longueur 0..1 selon la vitesse), frôlement seul

            float4 frag(v2f_img i) : SV_Target
            {
                float2 src = i.uv + _Scroll;
                float4 c = float4(0, 0.5, 0.5, 0);
                if (all(src >= 0.0) && all(src <= 1.0))
                    c = tex2D(_MainTex, src);
                c.r = max(c.r - _Decay, 0.0);
                c.a = max(c.a - _BrushDecay, 0.0);

                for (int k = 0; k < _StampCount; k++)
                {
                    float4 s = _Stamps[k];
                    float2 d = i.uv - s.xy;
                    float dist = length(d) / max(s.z, 1e-5);
                    if (dist >= 1.0) continue;
                    float w = abs(s.w) * (1.0 - smoothstep(0.45, 1.0, dist));
                    float2 dir = dist > 0.02 ? normalize(d) : float2(0, 0);
                    // Frôlement : vers l'extérieur et vers l'avant du passage ; derrière le corps les deux
                    // s'annulent (la végétation se relève). Longueur <= 1 : elle dose la flexion.
                    if (s.w < 0.0)
                    {
                        dir = dir * 0.6 + _StampDirs[k].xy * 0.8;
                        float l = length(dir);
                        if (l > 1.0) dir /= l;
                    }
                    if (s.w > 0.0) c.r = max(c.r, w);
                    c.a = max(c.a, w);
                    // Frôlement seul : ne réoriente pas une herbe déjà couchée.
                    float turn = s.w > 0.0 ? w : w * (1.0 - c.r);
                    c.gb = lerp(c.gb, dir * 0.5 + 0.5, saturate(turn));
                }
                return c;
            }
            ENDCG
        }
    }
}
