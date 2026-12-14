// Mise à jour de la texture de piétinement de l'herbe (GrassTrampleSystem.cs), en une passe :
// défilement (la texture suit la caméra), relèvement progressif (décroissance), puis tampons
// des pas / corps de la frame. r = intensité, gb = direction de poussée (0..1), a inutilisé.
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
            int _StampCount;
            float4 _Stamps[32];      // xy = centre UV, z = rayon UV, w = force

            float4 frag(v2f_img i) : SV_Target
            {
                float2 src = i.uv + _Scroll;
                float4 c = float4(0, 0.5, 0.5, 0);
                if (all(src >= 0.0) && all(src <= 1.0))
                    c = tex2D(_MainTex, src);
                c.r = max(c.r - _Decay, 0.0);

                for (int k = 0; k < _StampCount; k++)
                {
                    float4 s = _Stamps[k];
                    float2 d = i.uv - s.xy;
                    float dist = length(d) / max(s.z, 1e-5);
                    if (dist >= 1.0) continue;
                    float w = s.w * (1.0 - smoothstep(0.45, 1.0, dist));
                    float2 dir = dist > 0.02 ? normalize(d) : float2(0, 0);
                    c.r = max(c.r, w);
                    c.gb = lerp(c.gb, dir * 0.5 + 0.5, saturate(w));
                }
                return c;
            }
            ENDCG
        }
    }
}
