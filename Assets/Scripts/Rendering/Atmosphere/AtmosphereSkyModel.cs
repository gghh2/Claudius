using UnityEngine;

/// <summary>
/// CPU mirror of Assets/Shaders/Atmosphere/AtmosphereCommon.hlsl (port of
/// Unity's Skybox/Procedural scattering). Used to know the sky colour on the
/// CPU: RenderSettings.fogColor, cloud ambient light, sun colour.
/// Keep in sync with the HLSL.
/// </summary>
public static class AtmosphereSkyModel
{
    public struct Params
    {
        public Vector3 skyTintGamma;   // _SkyTint as authored (gamma space)
        public Vector3 groundLinear;   // _GroundColor in linear space
        public float exposure;
        public float thickness;
        public float sunSize;
        public float sunSizeConvergence;

        public static Params Default => new Params
        {
            skyTintGamma = new Vector3(0.5f, 0.5f, 0.5f),
            groundLinear = (Vector4)new Color(0.369f, 0.349f, 0.341f).linear,
            exposure = 0.9f,
            thickness = 0.7f,
            sunSize = 0.04f,
            sunSizeConvergence = 5f,
        };

        /// <summary>Reads the parameters of a Skybox/Procedural material (or one with the same properties).</summary>
        public static Params FromMaterial(Material m)
        {
            Params p = Default;
            if (m == null) return p;
            if (m.HasProperty("_SkyTint")) { Color c = m.GetColor("_SkyTint"); p.skyTintGamma = new Vector3(c.r, c.g, c.b); }
            if (m.HasProperty("_GroundColor")) { Color c = m.GetColor("_GroundColor").linear; p.groundLinear = new Vector3(c.r, c.g, c.b); }
            if (m.HasProperty("_Exposure")) p.exposure = m.GetFloat("_Exposure");
            if (m.HasProperty("_AtmosphereThickness")) p.thickness = m.GetFloat("_AtmosphereThickness");
            if (m.HasProperty("_SunSize")) p.sunSize = m.GetFloat("_SunSize");
            if (m.HasProperty("_SunSizeConvergence")) p.sunSizeConvergence = m.GetFloat("_SunSizeConvergence");
            return p;
        }

        public Vector4 ShaderSkyParams => new Vector4(exposure, thickness, sunSize, sunSizeConvergence);
    }

    const float OuterRadius = 1.025f;
    const float OuterRadius2 = OuterRadius * OuterRadius;
    const float InnerRadius = 1f;
    const float InnerRadius2 = 1f;
    const float CameraHeight = 0.0001f;
    const float SunBrightness = 20f;
    const float MaxScatter = 50f;
    const float KmESun = 0.0010f * 20f;
    const float Km4PI = 0.0010f * 4f * Mathf.PI;
    const float Scale = 1f / (OuterRadius - 1f);
    const float ScaleDepth = 0.25f;
    const float ScaleOverScaleDepth = (1f / (OuterRadius - 1f)) / 0.25f;
    const float Samples = 2f;
    const float MieG = -0.990f;
    const float MieG2 = 0.9801f;
    const float SkyGroundThreshold = 0.02f;

    static float ScaleFn(float inCos)
    {
        float x = 1f - inCos;
        return 0.25f * Mathf.Exp(-0.00287f + x * (0.459f + x * (3.83f + x * (-6.80f + x * 5.25f))));
    }

    static Vector3 Mul(Vector3 a, Vector3 b) => new Vector3(a.x * b.x, a.y * b.y, a.z * b.z);
    static Vector3 Exp(Vector3 v) => new Vector3(Mathf.Exp(v.x), Mathf.Exp(v.y), Mathf.Exp(v.z));
    static Vector3 Saturate(Vector3 v) => new Vector3(Mathf.Clamp01(v.x), Mathf.Clamp01(v.y), Mathf.Clamp01(v.z));

    static void Scatter(Vector3 eyeRay, Vector3 lightDir, in Params p, out Vector3 cIn, out Vector3 cOut)
    {
        Vector3 lo = new Vector3(0.65f, 0.57f, 0.475f) - Vector3.one * 0.15f;
        Vector3 hi = new Vector3(0.65f, 0.57f, 0.475f) + Vector3.one * 0.15f;
        Vector3 t = Vector3.one - p.skyTintGamma;
        Vector3 wavelength = new Vector3(Mathf.Lerp(lo.x, hi.x, t.x), Mathf.Lerp(lo.y, hi.y, t.y), Mathf.Lerp(lo.z, hi.z, t.z));
        Vector3 invWavelength = new Vector3(1f / Mathf.Pow(wavelength.x, 4f), 1f / Mathf.Pow(wavelength.y, 4f), 1f / Mathf.Pow(wavelength.z, 4f));
        float rayleigh = Mathf.Lerp(0f, 0.0025f, Mathf.Pow(Mathf.Max(p.thickness, 0f), 2.5f));
        float krESun = rayleigh * SunBrightness;
        float kr4PI = rayleigh * 4f * Mathf.PI;
        Vector3 cameraPos = new Vector3(0f, InnerRadius + CameraHeight, 0f);
        Vector3 extinction = invWavelength * kr4PI + Vector3.one * Km4PI;

        if (eyeRay.y >= 0f)
        {
            float far = Mathf.Sqrt(OuterRadius2 + InnerRadius2 * eyeRay.y * eyeRay.y - InnerRadius2) - InnerRadius * eyeRay.y;
            float height = InnerRadius + CameraHeight;
            float depth = Mathf.Exp(ScaleOverScaleDepth * (-CameraHeight));
            float startAngle = Vector3.Dot(eyeRay, cameraPos) / height;
            float startOffset = depth * ScaleFn(startAngle);
            float sampleLength = far / Samples;
            float scaledLength = sampleLength * Scale;
            Vector3 sampleRay = eyeRay * sampleLength;
            Vector3 samplePoint = cameraPos + sampleRay * 0.5f;
            Vector3 front = Vector3.zero;
            for (int i = 0; i < 2; i++)
            {
                float h = samplePoint.magnitude;
                float d = Mathf.Exp(ScaleOverScaleDepth * (InnerRadius - h));
                float lightAngle = Vector3.Dot(lightDir, samplePoint) / h;
                float cameraAngle = Vector3.Dot(eyeRay, samplePoint) / h;
                float scatter = startOffset + d * (ScaleFn(lightAngle) - ScaleFn(cameraAngle));
                Vector3 attenuate = Exp(-Mathf.Clamp(scatter, 0f, MaxScatter) * extinction);
                front += attenuate * (d * scaledLength);
                samplePoint += sampleRay;
            }
            cIn = Mul(front, invWavelength * krESun);
            cOut = front * KmESun;
        }
        else
        {
            float far = (-CameraHeight) / Mathf.Min(-0.001f, eyeRay.y);
            Vector3 pos = cameraPos + far * eyeRay;
            float depth = Mathf.Exp((-CameraHeight) * (1f / ScaleDepth));
            float cameraAngle = Vector3.Dot(-eyeRay, pos);
            float lightAngle = Vector3.Dot(lightDir, pos);
            float cameraScale = ScaleFn(cameraAngle);
            float lightScale = ScaleFn(lightAngle);
            float cameraOffset = depth * cameraScale;
            float temp = lightScale + cameraScale;
            float scaledLength = far * Scale;
            Vector3 samplePoint = cameraPos + eyeRay * far * 0.5f;
            float h = samplePoint.magnitude;
            float d = Mathf.Exp(ScaleOverScaleDepth * (InnerRadius - h));
            float scatter = d * temp - cameraOffset;
            Vector3 attenuate = Exp(-Mathf.Clamp(scatter, 0f, MaxScatter) * extinction);
            Vector3 front = attenuate * (d * scaledLength);
            cIn = Mul(front, invWavelength * krESun + Vector3.one * KmESun);
            cOut = Saturate(attenuate);
        }
    }

    static float MiePhase(float eyeCos, float eyeCos2, float sunSize)
    {
        float temp = 1f + MieG2 - 2f * MieG * eyeCos;
        temp = Mathf.Pow(Mathf.Max(temp, 1e-6f), Mathf.Pow(Mathf.Max(sunSize, 1e-4f), 0.65f) * 10f);
        temp = Mathf.Max(temp, 1e-4f);
        return 1.5f * ((1f - MieG2) / (2f + MieG2)) * (1f + eyeCos2) / temp;
    }

    /// <summary>Same as AtmoProceduralSky in HLSL.</summary>
    public static Vector3 ProceduralSky(Vector3 eyeRay, Vector3 lightDir, Vector3 lightColor, float maxSunAttenuation, in Params p)
    {
        Scatter(eyeRay, lightDir, p, out Vector3 cIn, out Vector3 cOut);
        Vector3 ground = p.exposure * (cIn + Mul(p.groundLinear, cOut));
        float eyeCos = Vector3.Dot(lightDir, eyeRay);
        Vector3 sky = p.exposure * (cIn * (0.75f + 0.75f * eyeCos * eyeCos));
        Vector3 col = Vector3.Lerp(sky, ground, Mathf.Clamp01(-eyeRay.y / SkyGroundThreshold));
        if (eyeRay.y > 0f && maxSunAttenuation > 0f)
        {
            float lightIntensity = Mathf.Clamp(lightColor.magnitude, 0.25f, 1f);
            Vector3 sunColor = Mul(Saturate(cOut), lightColor) * (15f / lightIntensity);
            float focused = Mathf.Pow(Mathf.Clamp01(Vector3.Dot(lightDir, eyeRay)), p.sunSizeConvergence);
            float att = Mathf.Min(MiePhase(-focused, focused * focused, p.sunSize), maxSunAttenuation);
            col += sunColor * att;
        }
        return col;
    }

    /// <summary>Same as AtmoSky in HLSL (sun + moonlit sky).</summary>
    public static Vector3 Sky(Vector3 eyeRay, Vector3 sunDir, Vector3 sunColor, Vector3 moonDir, Vector3 moonSky, float maxSunAttenuation, in Params p)
    {
        Vector3 col = ProceduralSky(eyeRay, sunDir, sunColor, maxSunAttenuation, p);
        col += Mul(ProceduralSky(eyeRay, moonDir, Vector3.zero, 0f, p), moonSky);
        return col;
    }

    /// <summary>Same as AtmoHorizonColor in HLSL.</summary>
    public static Vector3 Horizon(Vector3 dir, Vector3 sunDir, Vector3 sunColor, Vector3 moonDir, Vector3 moonSky, in Params p)
    {
        Vector3 h = new Vector3(dir.x, Mathf.Max(dir.y, 0.02f), dir.z).normalized;
        return Sky(h, sunDir, sunColor, moonDir, moonSky, 1.5f, p);
    }

    /// <summary>
    /// Colour of direct sunlight after crossing the atmosphere (1 = white at the
    /// zenith, orange then red towards the horizon). Kasten-Young air mass.
    /// </summary>
    public static Color SunTransmittance(float elevationDegrees)
    {
        float e = Mathf.Max(elevationDegrees, -0.5f);
        float airMass = 1f / (Mathf.Sin(e * Mathf.Deg2Rad) + 0.50572f * Mathf.Pow(e + 6.07995f, -1.6364f));
        // Rayleigh + a little aerosol, per channel (relative to the zenith).
        Vector3 beta = new Vector3(0.05f, 0.11f, 0.24f);
        Vector3 t = Exp(-beta * (airMass - 1f));
        return new Color(t.x, t.y, t.z, 1f);
    }

    public static Color ToColor(Vector3 v) => new Color(v.x, v.y, v.z, 1f);
}
